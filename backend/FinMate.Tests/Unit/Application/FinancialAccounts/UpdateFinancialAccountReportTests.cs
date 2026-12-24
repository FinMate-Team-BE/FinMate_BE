using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.FinancialAccounts.Commands;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using FluentValidation;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.FinancialAccounts;

public class UpdateFinancialAccountReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function181", typeof(UpdateFinancialAccountReportTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task HandleAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        Guid userId = Guid.Parse(d.InputString("userId")); Guid accountId = Guid.Parse(d.InputString("accountId"));
        FinancialAccount account = new() { Id = accountId, UserId = userId, AccountType = AccountType.Cash, AccountName = "Old account" };
        Mock<IFinancialAccountRepository> repository = new();
        repository.Setup(x => x.GetByIdAsync(accountId, userId, It.IsAny<CancellationToken>())).ReturnsAsync(account);
        repository.Setup(x => x.UpdateAsync(account, It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        UpdateFinancialAccountCommandHandler handler = new(repository.Object, new UpdateFinancialAccountCommandValidator());
        Func<Task<FinMate.Application.Common.Models.FinancialAccountDto>> act = () => handler.HandleAsync(new UpdateFinancialAccountCommand(userId, accountId, d.InputString("accountName")));
        DateTimeOffset before = DateTimeOffset.UtcNow;
        if (d.ExpectedString("outcome") == "Success")
        {
            var dto = await act();
            account.AccountName.Should().Be(d.ExpectedString("accountName"));
            dto.AccountName.Should().Be(d.ExpectedString("accountName"));
            account.UpdatedAt.Should().BeOnOrAfter(before).And.BeOnOrBefore(DateTimeOffset.UtcNow);
            repository.Verify(x => x.GetByIdAsync(accountId, userId, It.IsAny<CancellationToken>()), Times.Once);
            repository.Verify(x => x.UpdateAsync(account, It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            var error = await act.Should().ThrowAsync<ValidationException>();
            error.Which.Errors.Should().Contain(x => x.PropertyName == "AccountName");
            repository.Verify(x => x.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
            repository.Verify(x => x.UpdateAsync(It.IsAny<FinancialAccount>(), It.IsAny<CancellationToken>()), Times.Never);
        }
        repository.VerifyNoOtherCalls();
    }
}
