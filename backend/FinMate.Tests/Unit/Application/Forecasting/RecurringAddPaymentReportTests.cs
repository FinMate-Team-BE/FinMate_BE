using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Forecasting;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Forecasting;

public class RecurringAddPaymentReportTests(ITestOutputHelper output)
{
    private static readonly Guid UserId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid ItemId = Guid.Parse("77777777-7777-7777-7777-777777777777");
    private static readonly Guid TransactionId = Guid.Parse("88888888-8888-8888-8888-888888888888");

    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function240", typeof(RecurringAddPaymentReportTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task AddPaymentAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        Mock<IRecurringItemRepository> items = new();
        Mock<ITransactionRepository> transactions = new();
        Mock<ICacheService> cache = new();
        items.Setup(r => r.RunWithUserLockedAsync<It.IsAnyType>(It.IsAny<Guid>(), It.IsAny<Func<Task<It.IsAnyType>>>(), It.IsAny<CancellationToken>()))
            .Returns(new InvocationFunc(i => ((Delegate)i.Arguments[1]!).DynamicInvoke()!));
        RecurringItem item = new()
        {
            Id = ItemId,
            UserId = UserId,
            Name = "Trả góp",
            Status = Enum.Parse<RecurringStatus>(d.InputString("status")),
            TotalOccurrences = 12,
            LivePaymentCount = (int)d.Input.GetProperty("livePaymentsBefore").GetInt64(),
            Direction = RecurringDirection.Outflow,
            Cadence = RecurringCadence.Monthly,
            AnchorDay = 5,
            AmountCents = 1_200_000,
            NextDueDate = new DateOnly(2027, 1, 5),
        };
        items.Setup(r => r.GetAsync(ItemId, UserId, It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("itemExists") ? item : null);
        string mode = d.InputString("transactionMode");
        Transaction? transaction = mode switch
        {
            "confirmedDebit" or "linked" => new Transaction { Id = TransactionId, Status = TransactionStatus.Confirmed, TransactionType = TransactionType.Debit },
            "draftDebit" => new Transaction { Id = TransactionId, Status = TransactionStatus.Draft, TransactionType = TransactionType.Debit },
            "confirmedCredit" => new Transaction { Id = TransactionId, Status = TransactionStatus.Confirmed, TransactionType = TransactionType.Credit },
            _ => null,
        };
        transactions.Setup(r => r.GetByIdAsync(TransactionId, UserId, It.IsAny<CancellationToken>())).ReturnsAsync(transaction);
        items.Setup(r => r.FindLivePaymentByTransactionAsync(UserId, TransactionId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(mode == "linked" ? new RecurringItemPayment() : null);
        RecurringInstallmentService service = new(items.Object, transactions.Object, cache.Object);
        Guid? transactionId = mode == "none" ? null : TransactionId;

        Func<Task<RecurringPaymentResultDto>> act = () => service.AddPaymentAsync(UserId, ItemId, transactionId);
        string outcome = d.ExpectedString("outcome");
        if (outcome != "Success")
        {
            switch (outcome)
            {
                case "NotFoundException":
                    await act.Should().ThrowAsync<NotFoundException>();
                    break;
                case "ConflictException":
                    (await act.Should().ThrowAsync<ConflictException>()).Which.ErrorCode.Should().Be(d.ExpectedString("errorCode"));
                    break;
                default:
                    (await act.Should().ThrowAsync<BusinessRuleException>()).Which.ErrorCode.Should().Be(d.ExpectedString("errorCode"));
                    break;
            }

            items.Verify(r => r.AddPayment(It.IsAny<RecurringItemPayment>()), Times.Never);
            items.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
            return;
        }

        RecurringPaymentResultDto result = await act();
        result.Payment.TransactionId.Should().Be(transactionId);
        result.Payment.DueDate.Should().Be(new DateOnly(2027, 1, 5));
        item.NextDueDate.Should().Be(new DateOnly(2027, 2, 5));
        item.LivePaymentCount.Should().Be(d.Expected.GetProperty("livePaymentsAfter").GetInt32());
        item.Status.Should().Be(Enum.Parse<RecurringStatus>(d.ExpectedString("status")));
        items.Verify(r => r.AddPayment(It.Is<RecurringItemPayment>(p => p.Kind == RecurringPaymentKind.Manual)), Times.Once);
        items.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        cache.Verify(c => c.RemoveAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
    }
}
