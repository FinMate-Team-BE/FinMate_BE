using FinMate.Application.SafeSpend;
using System.Text.Json;
using FinMate.Application.Budgets;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.FinanceMethods;
using FinMate.Domain.Entities;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.FinanceMethods;

public class JarServiceReportTests(ITestOutputHelper output)
{
    private const string JarKey = "needs";
    private const string JarSlug = "food";
    private static readonly Guid UserId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid MethodId = Guid.Parse("66666666-6666-6666-6666-666666666666");
    private static readonly Guid UserMethodId = Guid.Parse("77777777-7777-7777-7777-777777777777");
    private static readonly Guid FoodCategoryId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid OtherCategoryId = Guid.Parse("88888888-8888-8888-8888-888888888888");

    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function214", typeof(JarServiceReportTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task GetMineAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        long income = d.Input.GetProperty("incomeCents").GetInt64();
        long overridePct = d.Input.GetProperty("overridePct").GetInt64();
        string layout = d.InputBool("hasJarsBlock")
            ? $"[{{\"type\":\"{FinanceHomeBlocks.Jars}\",\"title\":\"Hũ\",\"jars\":[{{\"key\":\"{JarKey}\",\"categories\":[\"{JarSlug}\"]}}]}}]"
            : $"[{{\"type\":\"{FinanceHomeBlocks.Spendable}\"}}]";
        FinanceMethod method = new()
        {
            Id = MethodId,
            Code = "six_jars",
            Name = "Sáu hũ",
            ParamDefs = $"[{{\"key\":\"{JarKey}\",\"label\":\"Thiết yếu\",\"type\":\"percent\",\"default\":50,\"min\":0,\"max\":100,\"userEditable\":true}}]",
            HomeLayout = layout,
        };
        UserMethod userMethod = new()
        {
            Id = UserMethodId,
            UserId = UserId,
            MethodId = MethodId,
            Params = overridePct > 0 ? $"{{\"{JarKey}\":{overridePct}}}" : "{}",
        };

        Mock<IUserMethodRepository> userMethods = new();
        userMethods.Setup(r => r.GetActiveAsync(UserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(d.InputBool("hasActiveMethod") ? [userMethod] : []);
        Mock<IFinanceMethodRepository> methods = new();
        methods.Setup(r => r.GetMethodsByIdsAsync(It.IsAny<IEnumerable<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync([method]);
        Mock<IUserRepository> users = new();
        users.Setup(r => r.GetByIdAsync(UserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(d.InputBool("userExists") ? new User { Id = UserId, MonthlyIncomeCents = income > 0 ? income : null } : null);
        Mock<IReportRepository> reports = new();
        reports.Setup(r => r.GetCategorySpendAsync(UserId, It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([
                new CategorySpend(FoodCategoryId, "Ăn uống", JarSlug, d.Input.GetProperty("jarSpentCents").GetInt64()),
                new CategorySpend(OtherCategoryId, "Khác", "other", d.Input.GetProperty("otherSpentCents").GetInt64()),
            ]);
        Mock<ICategoryRepository> categories = new();
        categories.Setup(r => r.GetSystemListAsync(true, It.IsAny<CancellationToken>()))
            .ReturnsAsync([new Category { Id = FoodCategoryId, Slug = JarSlug, Name = "Ăn uống" }, new Category { Id = OtherCategoryId, Slug = "other", Name = "Khác" }]);
        Mock<IAlertThresholdProvider> thresholds = new();
        thresholds.Setup(t => t.ResolveAsync(UserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AlertThresholdResolution(new AlertThresholds(70, 90), AlertThresholdSource.Personal));

        JarService service = new(methods.Object, userMethods.Object, users.Object, reports.Object, categories.Object, thresholds.Object, SharedIncome(d.InputBool("userExists"), income));
        string outcome = d.ExpectedString("outcome");
        if (outcome == "NotFoundException")
        {
            Func<Task> act = () => service.GetMineAsync(UserId);
            await act.Should().ThrowAsync<NotFoundException>();
            return;
        }

        IReadOnlyList<JarSetDto> result = await service.GetMineAsync(UserId);
        result.Should().HaveCount(d.Expected.GetProperty("setCount").GetInt32());
        if (result.Count == 0)
        {
            users.Verify(r => r.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
            return;
        }

        JarSetDto set = result[0];
        set.UserMethodId.Should().Be(UserMethodId);
        set.IncomeCents.Should().Be(NullableLong(d.Expected.GetProperty("income")));
        set.UnassignedSpentCents.Should().Be(d.Expected.GetProperty("unassigned").GetInt64());
        JarDto jar = set.Jars.Should().ContainSingle().Subject;
        jar.Label.Should().Be("Thiết yếu");
        jar.AllocationPct.Should().Be(d.Expected.GetProperty("pct").GetInt32());
        jar.AllocatedCents.Should().Be(NullableLong(d.Expected.GetProperty("allocated")));
        jar.SpentCents.Should().Be(d.Expected.GetProperty("spent").GetInt64());
        jar.RemainingCents.Should().Be(NullableLong(d.Expected.GetProperty("remaining")));
        jar.UsedPct.Should().Be((int?)NullableLong(d.Expected.GetProperty("usedPct")));
        jar.Level.Should().Be(d.Expected.GetProperty("level").GetString());
    }

    /// <summary>Thu nhập của hũ lấy chung với chi an toàn (<see cref="ISafeSpendService.GetIncomeAsync"/>); người dùng không tồn tại thì nó ném NotFound.</summary>
    private static ISafeSpendService SharedIncome(bool userExists, long income)
    {
        Mock<ISafeSpendService> safeSpend = new();
        safeSpend.Setup(s => s.GetIncomeAsync(UserId, It.IsAny<CancellationToken>()))
            .Returns(userExists ? Task.FromResult(income) : Task.FromException<long>(new NotFoundException("User", UserId)));
        return safeSpend.Object;
    }

    private static long? NullableLong(JsonElement value) => value.ValueKind == JsonValueKind.Null ? null : value.GetInt64();
}
