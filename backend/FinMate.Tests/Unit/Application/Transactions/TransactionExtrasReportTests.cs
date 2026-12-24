using System.Text.Json;
using FinMate.Application.Common;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Common.Models;
using FinMate.Application.Forecasting;
using FinMate.Application.Transactions;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Transactions;

public class TransactionExtrasReportTests(ITestOutputHelper output)
{
    private const string Success = "Success";
    private static readonly Guid UserId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid TransactionId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid GoalId = Guid.Parse("33333333-3333-3333-3333-333333333333");

    public static IEnumerable<object[]> GoalCases => UnitReportCaseData.Ids("Function200", typeof(TransactionExtrasReportTests).FullName!);
    public static IEnumerable<object[]> ShareCases => UnitReportCaseData.Ids("Function201", typeof(TransactionExtrasReportTests).FullName!);
    public static IEnumerable<object[]> RecurringCases => UnitReportCaseData.Ids("Function202", typeof(TransactionExtrasReportTests).FullName!);

    [Theory]
    [MemberData(nameof(GoalCases))]
    public async Task AttachGoalAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        (Mock<ITransactionRepository> transactions, Transaction? row) = Repository(d);
        Mock<ISavingGoalRepository> goals = new();
        SavingGoal? goal = d.InputBool("goalOwned") ? new SavingGoal { Id = GoalId, UserId = UserId, Name = "Mua xe" } : null;
        goals.Setup(g => g.GetByIdAsync(GoalId, UserId, It.IsAny<CancellationToken>())).ReturnsAsync(goal);
        TransactionExtrasService service = new(transactions.Object, goals.Object, new Mock<IRecurringItemService>().Object);
        DateTimeOffset before = DateTimeOffset.UtcNow;
        Func<Task<TransactionDto>> act = () => service.AttachGoalAsync(UserId, TransactionId, GoalId);
        string outcome = d.ExpectedString("outcome");
        if (outcome == Success)
        {
            TransactionDto dto = await act();
            row!.SavingGoalId.Should().Be(GoalId);
            row.SavingGoal.Should().BeSameAs(goal);
            row.UpdatedAt.Should().BeOnOrAfter(before).And.BeOnOrBefore(DateTimeOffset.UtcNow);
            dto.Id.Should().Be(TransactionId);
            transactions.Verify(t => t.UpdateAsync(row, It.IsAny<CancellationToken>()), Times.Once);
            return;
        }
        if (outcome == nameof(BusinessRuleException))
            (await act.Should().ThrowAsync<BusinessRuleException>()).Which.ErrorCode.Should().Be(TransactionErrorCodes.GoalLinkNotAllowed);
        else await act.Should().ThrowAsync<NotFoundException>();
        transactions.Verify(t => t.UpdateAsync(It.IsAny<Transaction>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [MemberData(nameof(ShareCases))]
    public async Task ShareReceiptAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        (Mock<ITransactionRepository> transactions, Transaction? row) = Repository(d);
        TransactionExtrasService service = new(transactions.Object, new Mock<ISavingGoalRepository>().Object, new Mock<IRecurringItemService>().Object);
        Func<Task<ShareReceiptDto>> act = () => service.ShareReceiptAsync(UserId, TransactionId);
        if (d.ExpectedString("outcome") != Success)
        {
            await act.Should().ThrowAsync<NotFoundException>();
            return;
        }
        ShareReceiptDto dto = await act();
        dto.Title.Should().Be(d.ExpectedString("title"));
        dto.Text.Should().Be(string.Join("\n", d.Expected.GetProperty("lines").EnumerateArray().Select(l => l.GetString())));
        transactions.Verify(t => t.UpdateAsync(It.IsAny<Transaction>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [MemberData(nameof(RecurringCases))]
    public async Task CreateRecurringAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        (Mock<ITransactionRepository> transactions, Transaction? row) = Repository(d);
        CreateRecurringItemCommand? sent = null;
        Mock<IRecurringItemService> recurring = new();
        recurring.Setup(r => r.CreateAsync(It.IsAny<CreateRecurringItemCommand>(), It.IsAny<CancellationToken>()))
            .Callback<CreateRecurringItemCommand, CancellationToken>((c, _) => sent = c)
            .ReturnsAsync((RecurringItemDto)null!);
        TransactionExtrasService service = new(transactions.Object, new Mock<ISavingGoalRepository>().Object, recurring.Object);
        RecurringCadence? cadence = d.InputNullableString("cadence") is { } c ? Enum.Parse<RecurringCadence>(c) : null;
        Func<Task<RecurringItemDto>> act = () => service.CreateRecurringAsync(UserId, TransactionId, cadence);
        string outcome = d.ExpectedString("outcome");
        if (outcome != Success)
        {
            if (outcome == nameof(BusinessRuleException))
                (await act.Should().ThrowAsync<BusinessRuleException>()).Which.ErrorCode.Should().Be(TransactionErrorCodes.RecurringNotAllowed);
            else await act.Should().ThrowAsync<NotFoundException>();
            recurring.Verify(r => r.CreateAsync(It.IsAny<CreateRecurringItemCommand>(), It.IsAny<CancellationToken>()), Times.Never);
            return;
        }
        await act();
        DateOnly today = VietnamTime.Today();
        RecurringCadence step = Enum.Parse<RecurringCadence>(d.ExpectedString("cadence"));
        sent.Should().NotBeNull();
        sent!.UserId.Should().Be(UserId);
        sent.Direction.Should().Be(Enum.Parse<RecurringDirection>(d.ExpectedString("direction")));
        sent.Name.Should().Be(d.ExpectedString("name"));
        sent.CounterpartyName.Should().Be(row!.MerchantName);
        sent.AmountCents.Should().Be(row.AmountCents);
        sent.Cadence.Should().Be(step);
        sent.CategoryId.Should().Be(row.CategoryId);
        sent.FinancialAccountId.Should().Be(row.FinancialAccountId);
        sent.NextDueDate.Should().BeAfter(today);
        DateOnly limit = step switch { RecurringCadence.Weekly => today.AddDays(7), RecurringCadence.Monthly => today.AddMonths(1), _ => today.AddYears(1) };
        sent.NextDueDate.Should().BeOnOrBefore(limit);
        JsonElement anchor = d.Expected.GetProperty("anchorDay");
        if (anchor.ValueKind == JsonValueKind.Null) sent.Installment.Should().BeNull();
        else sent.Installment!.AnchorDay.Should().Be(anchor.GetInt32());
        recurring.Verify(r => r.CreateAsync(It.IsAny<CreateRecurringItemCommand>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    private static (Mock<ITransactionRepository>, Transaction?) Repository(UnitReportCaseData d)
    {
        Transaction? row = null;
        if (d.InputBool("transactionExists"))
        {
            row = new Transaction
            {
                Id = TransactionId, UserId = UserId, FinancialAccountId = Guid.NewGuid(), CategoryId = Guid.NewGuid(),
                TransactionType = Enum.Parse<TransactionType>(d.InputString("transactionType")),
                Status = Enum.Parse<TransactionStatus>(d.InputString("status")),
                AmountCents = d.Input.GetProperty("amountCents").GetInt64(),
                MerchantName = d.InputNullableString("merchantName"), Description = d.InputNullableString("description"),
                TransactedAt = DateTimeOffset.Parse(d.InputString("transactedAt"), System.Globalization.CultureInfo.InvariantCulture),
                Category = d.InputNullableString("categoryName") is { } category ? new Category { Name = category } : null,
                FinancialAccount = d.InputNullableString("accountName") is { } account ? new FinancialAccount { AccountName = account } : null,
            };
        }
        Mock<ITransactionRepository> transactions = new();
        transactions.Setup(t => t.GetByIdAsync(TransactionId, UserId, It.IsAny<CancellationToken>())).ReturnsAsync(row);
        return (transactions, row);
    }
}
