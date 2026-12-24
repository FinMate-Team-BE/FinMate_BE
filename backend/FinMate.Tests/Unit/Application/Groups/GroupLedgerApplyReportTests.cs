using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Budgets;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Groups;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Groups;

public class GroupLedgerApplyReportTests(ITestOutputHelper output)
{
    private static readonly Guid CategoryId = Guid.Parse("44444444-4444-4444-4444-444444444444");

    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function323", typeof(GroupLedgerApplyReportTests).FullName!);

    private static long L(UnitReportCaseData d, string k) => d.Input.GetProperty(k).GetInt64();

    [Theory, MemberData(nameof(Cases))]
    public async Task Apply_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks { Document = new SystemConfigDocument { Features = new FeatureSettings { Groups = d.InputBool("groupsEnabled") } } };
        var kind = d.InputString("category");
        var category = new Category
        {
            Id = CategoryId, IsSystem = kind != "personal", Slug = kind == "loan" ? Category.LoanSlug : "food", Name = "Ăn uống",
        };
        var transaction = new Transaction
        {
            Id = Guid.NewGuid(), UserId = UserId, GroupId = d.InputBool("shared") ? EntityId : null,
            TransactionType = Enum.Parse<TransactionType>(d.InputString("type")), AmountCents = L(d, "amountCents"),
            Relation = d.InputString("relation") == "Refund" ? TransactionRelation.Refund : null,
            Status = Enum.Parse<TransactionStatus>(d.InputString("status")), TransactedAt = Now,
        };
        var budgets = Enumerable.Range(0, (int)L(d, "matchingBudgets")).Select(_ => new Budget { Id = Guid.NewGuid(), GroupId = EntityId, LimitCents = 1_000_000 }).ToList();
        Guid? expectedSystemId = kind == "personal" ? null : CategoryId;
        c.M<IGroupFinanceRepository>().Setup(r => r.GetMatchingBudgetsAsync(EntityId, expectedSystemId, null, It.IsAny<CancellationToken>())).ReturnsAsync(budgets);
        var periods = new List<BudgetPeriod>();
        c.M<IBudgetRepository>().Setup(r => r.GetPeriodAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, DateTimeOffset _, CancellationToken _) =>
            {
                if (!d.InputBool("periodExists")) return null;
                var p = new BudgetPeriod { BudgetId = id, LimitCents = 1_000_000, SpentCents = L(d, "startSpentCents") };
                periods.Add(p);
                return p;
            });
        c.M<IBudgetRepository>().Setup(r => r.AddPeriod(It.IsAny<BudgetPeriod>())).Callback<BudgetPeriod>(periods.Add);
        c.M<IGroupAlertNotifier>().Setup(r => r.EvaluateAndMarkAsync(It.IsAny<Budget>(), It.IsAny<BudgetPeriod>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Budget b, BudgetPeriod p, DateTimeOffset _, CancellationToken _) =>
                new GroupBudgetAlert(EntityId, b.Id, p.LimitCents, p.PeriodStart, new BudgetAlert(Guid.Empty, 70, "T", "B", BudgetAlertLevel.T1)));

        var alerts = await c.Create<GroupLedger>().ApplyAsync(transaction, category, (int)L(d, "sign"));

        alerts.Should().HaveCount(d.Expected.GetProperty("alertCount").GetInt32());
        periods.Should().HaveCount(d.Expected.GetProperty("periodsTouched").GetInt32());
        if (periods.Count > 0) periods.Should().OnlyContain(p => p.SpentCents == d.Expected.GetProperty("periodSpentCents").GetInt64());
        c.M<IBudgetRepository>().Verify(r => r.AddPeriod(It.IsAny<BudgetPeriod>()), Times.Exactly(d.Expected.GetProperty("periodsCreated").GetInt32()));
    }
}
