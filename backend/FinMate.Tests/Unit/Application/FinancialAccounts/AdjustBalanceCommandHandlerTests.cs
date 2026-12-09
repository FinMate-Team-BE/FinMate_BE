using FinMate.Application.Common;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Common.Models;
using FinMate.Application.FinancialAccounts.Commands;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using FluentValidation;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.FinancialAccounts;

public class AdjustBalanceCommandHandlerTests(ITestOutputHelper output)
{
    private readonly Mock<IFinancialAccountRepository> _accounts = new();
    private readonly Mock<IAuditLogService> _audit = new();
    private readonly Mock<IForecastAlertTrigger> _alerts = new();

    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function14", typeof(AdjustBalanceCommandHandlerTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task HandleAsync_ReportCase(string caseId)
    {
        UnitReportCaseData data = UnitReportCaseData.Load(caseId);
        data.Record(output);
        FinancialAccount account = new() { Id = Guid.Parse("22222222-2222-2222-2222-222222222222"), UserId = Guid.Parse("11111111-1111-1111-1111-111111111111"), AccountName = "Cash wallet", AccountType = AccountType.Cash, BalanceCents = 100_000, BankBalanceTransactionId = Guid.NewGuid() };
        _accounts.Setup(r => r.GetByIdAsync(account.Id, account.UserId, It.IsAny<CancellationToken>())).ReturnsAsync(data.InputBool("accountExists") ? account : null);
        object? metadata = null;
        _audit.Setup(a => a.LogAsync(AuditEvents.FinancialAccountBalanceAdjusted, account.UserId, null, It.IsAny<object?>(), It.IsAny<CancellationToken>()))
            .Callback<string, Guid?, string?, object?, CancellationToken>((_, _, _, value, _) => metadata = value).Returns(Task.CompletedTask);
        AdjustBalanceCommandHandler handler = new(_accounts.Object, _audit.Object, new AdjustBalanceCommandValidator(), data.InputBool("forecastAlertsConfigured") ? _alerts.Object : null);
        Func<Task<FinancialAccountDto>> act = () => handler.HandleAsync(new AdjustBalanceCommand(account.UserId, account.Id, data.InputNullableLong("targetBalanceCents")));
        if (data.ExpectedString("outcome") == "Success")
            await AssertSuccessAsync(act, data, account, () => metadata);
        else
        {
            if (data.ExpectedString("outcome") == "NotFoundException") await act.Should().ThrowAsync<NotFoundException>();
            else
            {
                var error = await act.Should().ThrowAsync<ValidationException>();
                error.Which.Errors.Should().Contain(e => e.PropertyName == nameof(AdjustBalanceCommand.TargetBalanceCents));
                _accounts.Verify(r => r.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
            }
            account.BalanceCents.Should().Be(100_000);
            _audit.VerifyNoOtherCalls();
            _alerts.VerifyNoOtherCalls();
        }
        _accounts.Verify(r => r.UpdateAsync(It.IsAny<FinancialAccount>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private async Task AssertSuccessAsync(Func<Task<FinancialAccountDto>> act, UnitReportCaseData data, FinancialAccount account, Func<object?> metadata)
    {
        DateTimeOffset before = DateTimeOffset.UtcNow;
        FinancialAccountDto dto = await act();
        account.BalanceCents.Should().Be(data.InputNullableLong("targetBalanceCents")!.Value);
        dto.BalanceCents.Should().Be(account.BalanceCents);
        account.BankBalanceAsOf.Should().NotBeNull();
        account.BankBalanceAsOf!.Value.Should().BeOnOrAfter(before);
        account.BankBalanceReceivedAt.Should().Be(account.BankBalanceAsOf);
        account.BankBalanceTransactionId.Should().BeNull();
        account.UpdatedAt.Should().BeOnOrAfter(before).And.BeOnOrBefore(DateTimeOffset.UtcNow);
        metadata().Should().BeEquivalentTo(new { accountId = account.Id, oldBalanceCents = 100_000L, newBalanceCents = account.BalanceCents });
        _audit.Verify(a => a.LogAsync(AuditEvents.FinancialAccountBalanceAdjusted, account.UserId, null, It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Once);
        _alerts.Verify(a => a.UserChangedAsync(account.UserId, It.IsAny<CancellationToken>()), data.InputBool("forecastAlertsConfigured") ? Times.Once() : Times.Never());
    }
}
