using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Transactions.Commands;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FluentAssertions;
using FluentValidation;
using Moq;
using Xunit;
using FinMate.Tests.Fixtures.UnitReport;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Transactions;

public class CreateTransferCommandHandlerTests
{
    private readonly Mock<ITransactionRepository> _transactionRepository = new();
    private readonly Mock<IFinancialAccountRepository> _financialAccountRepository = new();
    private readonly CreateTransferCommandHandler _handler;
    private readonly ITestOutputHelper _output;

    public CreateTransferCommandHandlerTests(ITestOutputHelper output)
    {
        _output = output;
        _handler = new CreateTransferCommandHandler(
            _transactionRepository.Object,
            _financialAccountRepository.Object,
            new CreateTransferCommandValidator());
    }

    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function22", typeof(CreateTransferCommandHandlerTests).FullName!);

    [Theory, MemberData(nameof(Cases))]
    public async Task HandleAsync_ReportCase(string caseId)
    {
        UnitReportCaseData data = UnitReportCaseData.Load(caseId); data.Record(_output);
        long balance = data.Input.GetProperty("fromBalanceCents").GetInt64();
        var (userId, from, to) = Arrange(balance);
        if (!data.InputBool("sourceExists")) _financialAccountRepository.Setup(r => r.GetByIdAsync(from.Id, userId, It.IsAny<CancellationToken>())).ReturnsAsync((FinancialAccount?)null);
        long amount = data.Input.GetProperty("amountCents").GetInt64();
        Func<Task> act = () => _handler.HandleAsync(new CreateTransferCommand(userId, from.Id, to.Id, amount, DateTimeOffset.UtcNow, null));
        if (data.ExpectedString("outcome") == "Success")
        {
            await act(); from.BalanceCents.Should().Be(0); to.BalanceCents.Should().Be(amount);
            _transactionRepository.Verify(r => r.AddAsync(It.IsAny<Transaction>(), It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            await TransactionHandlerReportContext.AssertErrorAsync(act, data);
            from.BalanceCents.Should().Be(balance); to.BalanceCents.Should().Be(0);
            _transactionRepository.Verify(r => r.AddAsync(It.IsAny<Transaction>(), It.IsAny<CancellationToken>()), Times.Never);
        }
    }

    private (Guid UserId, FinancialAccount From, FinancialAccount To) Arrange(
        long fromBalance = 5_000_000,
        long toBalance = 0)
    {
        var userId = Guid.NewGuid();
        var from = new FinancialAccount { Id = Guid.NewGuid(), UserId = userId, BalanceCents = fromBalance };
        var to = new FinancialAccount { Id = Guid.NewGuid(), UserId = userId, BalanceCents = toBalance };

        _financialAccountRepository.Setup(r => r.GetByIdAsync(from.Id, userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(from);
        _financialAccountRepository.Setup(r => r.GetByIdAsync(to.Id, userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(to);

        return (userId, from, to);
    }

    [Fact]
    public async Task HandleAsync_MovesMoneyBetweenBothAccounts()
    {
        var (userId, from, to) = Arrange(fromBalance: 5_000_000, toBalance: 200_000);
        Transaction? saved = null;
        _transactionRepository.Setup(r => r.AddAsync(It.IsAny<Transaction>(), It.IsAny<CancellationToken>()))
            .Callback<Transaction, CancellationToken>((t, _) => saved = t);

        await _handler.HandleAsync(new CreateTransferCommand(
            userId, from.Id, to.Id, 1_000_000, DateTimeOffset.UtcNow, "ATM withdrawal"));

        from.BalanceCents.Should().Be(4_000_000);
        to.BalanceCents.Should().Be(1_200_000);

        // Tổng tài sản không đổi — đó là toàn bộ điểm khác biệt của transfer so với debit.
        (from.BalanceCents + to.BalanceCents).Should().Be(5_200_000);
        saved.Should().NotBeNull();
        saved!.TransactionType.Should().Be(TransactionType.Transfer);
        saved.FinancialAccountId.Should().Be(from.Id);
        saved.CounterAccountId.Should().Be(to.Id);
        saved.CategoryId.Should().BeNull();
        saved.Status.Should().Be(TransactionStatus.Confirmed);
        saved.BalanceAfterCents.Should().Be(from.BalanceCents);
    }

    [Fact]
    public async Task HandleAsync_AmountAboveSourceBalance_ThrowsAndChangesNothing()
    {
        var (userId, from, to) = Arrange(fromBalance: 700_000, toBalance: 25_000_000);

        var act = () => _handler.HandleAsync(new CreateTransferCommand(
            userId, from.Id, to.Id, 99_999_999, DateTimeOffset.UtcNow, null));

        (await act.Should().ThrowAsync<BusinessRuleException>())
            .Which.ErrorCode.Should().Be(TransactionErrorCodes.TransferInsufficientFunds);
        from.BalanceCents.Should().Be(700_000);
        to.BalanceCents.Should().Be(25_000_000);
        _transactionRepository.Verify(r => r.AddAsync(It.IsAny<Transaction>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task HandleAsync_AmountEqualToSourceBalance_IsAllowed()
    {
        var (userId, from, to) = Arrange(fromBalance: 700_000);

        await _handler.HandleAsync(new CreateTransferCommand(
            userId, from.Id, to.Id, 700_000, DateTimeOffset.UtcNow, null));

        from.BalanceCents.Should().Be(0);
        to.BalanceCents.Should().Be(700_000);
    }

    [Fact]
    public async Task HandleAsync_SameAccountBothSides_Throws()
    {
        var (userId, from, _) = Arrange();

        var act = () => _handler.HandleAsync(new CreateTransferCommand(
            userId, from.Id, from.Id, 100_000, DateTimeOffset.UtcNow, null));

        (await act.Should().ThrowAsync<BusinessRuleException>())
            .Which.ErrorCode.Should().Be(TransactionErrorCodes.TransferSameAccount);
    }

    [Fact]
    public async Task HandleAsync_DestinationBelongsToAnotherUser_ThrowsNotFound()
    {
        var (userId, from, _) = Arrange();
        var foreignAccountId = Guid.NewGuid();

        // Ví của user khác: repository lọc theo userId nên trả null, không phải trả ví đó.
        _financialAccountRepository.Setup(r => r.GetByIdAsync(foreignAccountId, userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((FinancialAccount?)null);

        var act = () => _handler.HandleAsync(new CreateTransferCommand(
            userId, from.Id, foreignAccountId, 100_000, DateTimeOffset.UtcNow, null));

        await act.Should().ThrowAsync<NotFoundException>();
        from.BalanceCents.Should().Be(5_000_000);
    }
}
