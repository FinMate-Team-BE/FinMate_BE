using FinMate.Application.Common;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Forecasting;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using FluentValidation;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Forecasting;

public class RecurringItemRulesReportTests(ITestOutputHelper output)
{
    private const string Success = "Success";
    private static readonly Guid UserId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid ItemId = Guid.Parse("77777777-7777-7777-7777-777777777777");

    private readonly Mock<IRecurringItemRepository> _items = new();
    private readonly Mock<ICacheService> _cache = new();

    public static IEnumerable<object[]> CreateCases => UnitReportCaseData.Ids("Function241", typeof(RecurringItemRulesReportTests).FullName!);
    public static IEnumerable<object[]> UpdateCases => UnitReportCaseData.Ids("Function242", typeof(RecurringItemRulesReportTests).FullName!);
    public static IEnumerable<object[]> ConfirmCases => UnitReportCaseData.Ids("Function243", typeof(RecurringItemRulesReportTests).FullName!);
    public static IEnumerable<object[]> DueDateCases => UnitReportCaseData.Ids("Function244", typeof(RecurringItemRulesReportTests).FullName!);
    public static IEnumerable<object[]> ApplyCases => UnitReportCaseData.Ids("Function245", typeof(RecurringItemRulesReportTests).FullName!);
    public static IEnumerable<object[]> CreatableCases => UnitReportCaseData.Ids("Function246", typeof(RecurringItemRulesReportTests).FullName!);

    [Theory]
    [MemberData(nameof(CreateCases))]
    public async Task CreateAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        DateOnly today = VietnamTime.Today();
        string existingStatus = d.InputString("existingStatus");
        RecurringItem? existing = existingStatus == "none" ? null
            : new RecurringItem { Id = ItemId, UserId = UserId, CounterpartyKey = "netflix", Status = Enum.Parse<RecurringStatus>(existingStatus) };
        _items.Setup(r => r.FindByCounterpartyAsync(UserId, RecurringDirection.Outflow, It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(existing);
        CreateRecurringItemCommand command = new(
            UserId,
            RecurringDirection.Outflow,
            Text(d, "name", "nameLength"),
            "Netflix",
            d.Input.GetProperty("amountCents").GetInt64(),
            Enum.Parse<RecurringCadence>(d.InputString("cadence")),
            today.AddDays((int)d.Input.GetProperty("dueOffsetDays").GetInt64()),
            null,
            null,
            Installment(d, today));

        Func<Task<RecurringItemDto>> act = () => Service().CreateAsync(command);
        string outcome = d.ExpectedString("outcome");
        if (outcome != Success)
        {
            await AssertFailure(act, outcome, d);
            _items.Verify(r => r.AddAsync(It.IsAny<RecurringItem>(), It.IsAny<CancellationToken>()), Times.Never);
            return;
        }

        RecurringItemDto result = await act();
        result.Status.Should().Be("active");
        _items.Verify(r => r.AddAsync(It.IsAny<RecurringItem>(), It.IsAny<CancellationToken>()), existing is null ? Times.Once() : Times.Never());
        _items.Verify(r => r.UpdateAsync(It.IsAny<RecurringItem>(), It.IsAny<CancellationToken>()), existing is null ? Times.Never() : Times.Once());
        _cache.Verify(c => c.RemoveAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [MemberData(nameof(UpdateCases))]
    public async Task UpdateAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        DateOnly today = VietnamTime.Today();
        RecurringItem item = Stored(d, today);
        long? amount = d.InputNullableLong("amountCents");
        string? cadence = d.InputNullableString("cadence");
        string? status = d.InputNullableString("statusChange");
        UpdateRecurringItemCommand command = new(
            UserId, ItemId, d.InputNullableString("name"), amount, cadence is null ? null : Enum.Parse<RecurringCadence>(cadence),
            d.InputNullableLong("dueOffsetDays") is { } due ? today.AddDays((int)due) : null, null, null,
            Installment(d, today), d.InputBool("clearEnd"), status is null ? null : Enum.Parse<RecurringStatus>(status));

        Func<Task<RecurringItemDto>> act = () => Service().UpdateAsync(command);
        string outcome = d.ExpectedString("outcome");
        if (outcome != Success)
        {
            await AssertFailure(act, outcome, d);
            _items.Verify(r => r.UpdateAsync(It.IsAny<RecurringItem>(), It.IsAny<CancellationToken>()), Times.Never);
            return;
        }

        await act();
        item.Name.Should().Be(d.ExpectedString("name"));
        item.Status.Should().Be(Enum.Parse<RecurringStatus>(d.ExpectedString("status")));
        item.AnchorDay.Should().Be(Anchor(d, item));
        _items.Verify(r => r.UpdateAsync(item, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [MemberData(nameof(ConfirmCases))]
    public async Task ConfirmAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        DateOnly today = VietnamTime.Today();
        RecurringItem item = Stored(d, today);

        Func<Task<RecurringItemDto>> act = () => Service().ConfirmAsync(UserId, ItemId, Installment(d, today));
        string outcome = d.ExpectedString("outcome");
        if (outcome != Success)
        {
            await AssertFailure(act, outcome, d);
            _items.Verify(r => r.UpdateAsync(It.IsAny<RecurringItem>(), It.IsAny<CancellationToken>()), Times.Never);
            return;
        }

        await act();
        item.Status.Should().Be(Enum.Parse<RecurringStatus>(d.ExpectedString("status")));
        item.TotalOccurrences.Should().Be((int?)d.InputNullableLong("totalOccurrences"));
        _items.Verify(r => r.UpdateAsync(item, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [MemberData(nameof(DueDateCases))]
    public void DueDateInRange_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        DateOnly date = VietnamTime.Today().AddDays((int)d.Input.GetProperty("dueOffsetDays").GetInt64());

        RecurringItemRules.DueDateInRange(date).Should().Be(d.Expected.GetProperty("inRange").GetBoolean());
    }

    [Theory]
    [MemberData(nameof(ApplyCases))]
    public void InstallmentApply_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        DateOnly today = VietnamTime.Today();
        RecurringItem item = Entity(d, today);
        Action act = () => InstallmentRules.Apply(item, Installment(d, today), d.InputBool("clearEnd"), d.InputBool("nextDueChanged"));

        if (d.ExpectedString("outcome") == "ValidationException")
        {
            act.Should().Throw<ValidationException>();
            return;
        }

        act();
        item.TotalOccurrences.Should().Be(NullableInt(d, "total"));
        (item.EndDate is not null).Should().Be(d.Expected.GetProperty("hasEnd").GetBoolean());
        item.PrepaidOccurrences.Should().Be(d.Expected.GetProperty("prepaid").GetInt32());
        item.AnchorDay.Should().Be(Anchor(d, item));
    }

    [Theory]
    [MemberData(nameof(CreatableCases))]
    public void EnsureCreatable_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        DateOnly today = VietnamTime.Today();
        RecurringItem item = Entity(d, today);
        InstallmentFields? fields = Installment(d, today);
        item.TotalOccurrences = fields?.TotalOccurrences ?? item.TotalOccurrences;
        item.PrepaidOccurrences = fields?.PrepaidOccurrences ?? item.PrepaidOccurrences;
        Action act = () => InstallmentRules.EnsureCreatable(item, fields);

        if (d.ExpectedString("outcome") == "ValidationException")
        {
            act.Should().Throw<ValidationException>().Which.Errors.Should().ContainSingle(e => e.PropertyName == d.ExpectedString("field"));
        }
        else
        {
            act.Should().NotThrow();
        }
    }

    private RecurringItemService Service()
        => new(_items.Object, Mock.Of<ICategoryRepository>(), Mock.Of<IFinancialAccountRepository>(), _cache.Object,
            new CreateRecurringItemCommandValidator(), new UpdateRecurringItemCommandValidator());

    private RecurringItem Stored(UnitReportCaseData d, DateOnly today)
    {
        RecurringItem item = Entity(d, today);
        _items.Setup(r => r.GetAsync(ItemId, UserId, It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("itemExists") ? item : null);
        return item;
    }

    private static RecurringItem Entity(UnitReportCaseData d, DateOnly today)
    {
        RecurringStatus status = Enum.Parse<RecurringStatus>(d.InputString("storedStatus"));
        return new RecurringItem
        {
            Id = ItemId,
            UserId = UserId,
            Name = "Netflix",
            CounterpartyKey = "netflix",
            Direction = RecurringDirection.Outflow,
            AmountCents = 260_000,
            Cadence = Enum.Parse<RecurringCadence>(d.InputString("storedCadence")),
            NextDueDate = today.AddDays(10),
            AnchorDay = 7,
            TotalOccurrences = (int?)d.InputNullableLong("storedTotal"),
            PrepaidOccurrences = (int)d.Input.GetProperty("storedPrepaid").GetInt64(),
            LivePaymentCount = (int)d.Input.GetProperty("livePayments").GetInt64(),
            EndDate = d.InputBool("storedHasEnd") ? today.AddDays(300) : null,
            Status = status,
            SettledEarly = d.InputBool("storedSettledEarly"),
            CompletedAt = status == RecurringStatus.Completed ? DateTimeOffset.UtcNow.AddDays(-1) : null,
        };
    }

    private static InstallmentFields? Installment(UnitReportCaseData d, DateOnly today)
    {
        int? total = (int?)d.InputNullableLong("totalOccurrences");
        long? end = d.InputNullableLong("endOffsetDays");
        int? anchor = (int?)d.InputNullableLong("anchorDay");
        int? prepaid = (int?)d.InputNullableLong("prepaidOccurrences");
        return total is null && end is null && anchor is null && prepaid is null
            ? null
            : new InstallmentFields(total, end is { } e ? today.AddDays((int)e) : null, anchor, prepaid);
    }

    private static string Text(UnitReportCaseData d, string key, string lengthKey)
    {
        int length = (int)d.Input.GetProperty(lengthKey).GetInt64();
        return length > 0 ? new string('n', length) : d.InputString(key);
    }

    private static int? Anchor(UnitReportCaseData d, RecurringItem item)
        => NullableInt(d, "anchorDay") is -1 ? item.NextDueDate.Day : NullableInt(d, "anchorDay");

    private static int? NullableInt(UnitReportCaseData d, string key)
        => d.Expected.GetProperty(key).ValueKind == System.Text.Json.JsonValueKind.Null ? null : d.Expected.GetProperty(key).GetInt32();

    private static async Task AssertFailure(Func<Task<RecurringItemDto>> act, string outcome, UnitReportCaseData d)
    {
        switch (outcome)
        {
            case "ValidationException":
                await act.Should().ThrowAsync<ValidationException>();
                break;
            case "NotFoundException":
                await act.Should().ThrowAsync<NotFoundException>();
                break;
            default:
                (await act.Should().ThrowAsync<ConflictException>()).Which.ErrorCode.Should().Be(d.ExpectedString("errorCode"));
                break;
        }
    }
}
