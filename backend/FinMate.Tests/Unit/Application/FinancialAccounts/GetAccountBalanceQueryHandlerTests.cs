using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.FinancialAccounts.Queries;
using FinMate.Domain.Entities;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.FinancialAccounts;

public class GetAccountBalanceQueryHandlerTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function182", typeof(GetAccountBalanceQueryHandlerTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task HandleAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        using CancellationTokenSource cancellation = new();
        Guid userId = Guid.Parse(d.InputString("userId")); Guid accountId = Guid.Parse(d.InputString("accountId"));
        FinancialAccount? account = d.InputBool("accountExists") ? new FinancialAccount
        {
            Id = accountId, UserId = userId, BalanceCents = d.Input.GetProperty("storedBalance").GetInt64(),
            UpdatedAt = DateTimeOffset.Parse(d.InputString("updatedAt")),
        } : null;
        Mock<IFinancialAccountRepository> repository = new();
        repository.Setup(x => x.GetByIdAsync(accountId, userId, cancellation.Token)).ReturnsAsync(account);
        GetAccountBalanceQueryHandler handler = new(repository.Object);
        Func<Task<FinMate.Application.Common.Models.AccountBalanceDto>> act = () => handler.HandleAsync(new GetAccountBalanceQuery(userId, accountId), cancellation.Token);
        if (d.ExpectedString("outcome") == "Success")
        {
            var dto = await act();
            dto.AccountId.Should().Be(accountId);
            dto.BalanceCents.Should().Be(d.Input.GetProperty("storedBalance").GetInt64());
            dto.AsOf.Should().Be(DateTimeOffset.Parse(d.InputString("updatedAt")));
        }
        else await act.Should().ThrowAsync<NotFoundException>();
        repository.Verify(x => x.GetByIdAsync(accountId, userId, cancellation.Token), Times.Once);
        repository.VerifyNoOtherCalls();
    }
}
