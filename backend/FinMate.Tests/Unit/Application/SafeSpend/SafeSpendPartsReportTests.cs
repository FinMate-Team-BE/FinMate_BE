using FinMate.Application.Common.Interfaces;
using FinMate.Application.Forecasting;
using FinMate.Application.SafeSpend;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using FluentValidation;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.SafeSpend;

public class SafeSpendPartsReportTests(ITestOutputHelper output)
{
    private const int GraceDays = 5;
    private static readonly Guid UserId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid InstallmentId = Guid.Parse("77777777-7777-7777-7777-777777777777");
    private static readonly DateOnly DueDate = new(2026, 11, 22);

    public static IEnumerable<object[]> DeclarationCases => UnitReportCaseData.Ids("Function248", typeof(SafeSpendPartsReportTests).FullName!);
    public static IEnumerable<object[]> PayableCases => UnitReportCaseData.Ids("Function249", typeof(SafeSpendPartsReportTests).FullName!);
    public static IEnumerable<object[]> SavingCases => UnitReportCaseData.Ids("Function250", typeof(SafeSpendPartsReportTests).FullName!);

    [Theory]
    [MemberData(nameof(DeclarationCases))]
    public async Task CostDeclarationSetAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        UserCostDeclaration? saved = null;
        Mock<ICostDeclarationRepository> declarations = new();
        declarations.Setup(r => r.SaveAsync(It.IsAny<UserCostDeclaration>(), It.IsAny<CancellationToken>()))
            .Callback((UserCostDeclaration x, CancellationToken _) => saved = x);
        Mock<ISafeSpendService> safeSpend = new();
        safeSpend.Setup(s => s.GetAsync(UserId, It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("read-back not needed"));
        CostDeclarationService service = new(declarations.Object, safeSpend.Object);
        string groupsText = d.InputString("confirmedGroups");
        string[] groups = groupsText.Length == 0 ? [] : groupsText.Split(',');
        long? amount = d.InputNullableLong("savingAmountCents");

        Func<Task> act = () => service.SetAsync(UserId, groups, amount);

        if (d.ExpectedString("outcome") == "ValidationException")
        {
            await act.Should().ThrowAsync<ValidationException>();
            saved.Should().BeNull();
            return;
        }

        await act.Should().ThrowAsync<InvalidOperationException>();
        saved.Should().NotBeNull();
        (saved!.DebtConfirmed, saved.FixedConfirmed, saved.IrregularConfirmed, saved.SavingConfirmed)
            .Should().Be((groups.Contains(CostGroups.Debt), groups.Contains(CostGroups.Fixed), groups.Contains(CostGroups.Irregular), groups.Contains(CostGroups.Saving)));
        saved.SavingAmountCents.Should().Be(amount);
    }

    [Theory]
    [MemberData(nameof(PayableCases))]
    public void PayableBeforeIncome_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        List<CashflowEvent> events = [];
        long bill = d.Input.GetProperty("billOutflowCents").GetInt64();
        if (bill > 0)
        {
            events.Add(new CashflowEvent(DueDate, -bill, "Tiền điện", CashflowEventKinds.RecurringOutflow, Guid.NewGuid()));
        }

        long inflow = d.Input.GetProperty("inflowCents").GetInt64();
        if (inflow > 0)
        {
            events.Add(new CashflowEvent(DueDate, inflow, "Lương", CashflowEventKinds.RecurringInflow, Guid.NewGuid()));
        }

        long installment = d.Input.GetProperty("installmentCents").GetInt64();
        List<RecurringItem> items = [];
        if (installment > 0)
        {
            events.Add(new CashflowEvent(DueDate, -installment, "Trả góp", CashflowEventKinds.RecurringOutflow, InstallmentId, DueDate: DueDate));
            items.Add(new RecurringItem { Id = InstallmentId, UserId = UserId, TotalOccurrences = 12, Cadence = RecurringCadence.Monthly, NextDueDate = DueDate, AmountCents = installment });
        }

        long loan = d.Input.GetProperty("loanCents").GetInt64();
        List<SpendableLoanDto> loans = loan > 0
            ? [new SpendableLoanDto(Guid.NewGuid(), DueDate.AddDays((int)d.Input.GetProperty("loanDueOffsetDays").GetInt64()), "Trả nợ", loan)]
            : [];

        long payable = SafeSpendComponents.PayableBeforeIncome(events, items, loans, GraceDays);

        payable.Should().Be(d.Expected.GetProperty("payable").GetInt64());
    }

    [Theory]
    [MemberData(nameof(SavingCases))]
    public void Saving_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);

        long saving = SafeSpendComponents.Saving(
            d.Input.GetProperty("goalsRequiredPerMonth").GetInt64(),
            d.Input.GetProperty("income").GetInt64(),
            d.Input.GetProperty("methodPercent").GetInt64(),
            d.Input.GetProperty("depositedThisMonth").GetInt64(),
            d.Input.GetProperty("declaredAmount").GetInt64());

        saving.Should().Be(d.Expected.GetProperty("saving").GetInt64());
    }
}
