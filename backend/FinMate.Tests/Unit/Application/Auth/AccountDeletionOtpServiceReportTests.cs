using FinMate.Application.Auth;
using FinMate.Application.Auth.Otp;
using FinMate.Application.Common.Exceptions;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Auth;

public class AccountDeletionOtpServiceReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function168", typeof(AccountDeletionOtpServiceReportTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task SendAsync_ReportCase(string caseId)
    {
        UnitReportCaseData data = UnitReportCaseData.Load(caseId);
        data.Record(output);
        using CancellationTokenSource cancellation = new();
        CancellationToken ct = cancellation.Token;
        AuthOtpDeliveryReportSetup setup = new(data, OtpPurpose.AccountDeletion, ct);
        AccountDeletionOtpService service = new(setup.Users.Object, setup.Otp.Object, setup.Email.Object);
        Func<Task> act = () => service.SendAsync(setup.User.Id, ct);
        switch (data.ExpectedString("outcome"))
        {
            case "Success": await act.Should().NotThrowAsync(); break;
            case "NotFoundException": await act.Should().ThrowAsync<NotFoundException>(); break;
            case "BusinessRuleException":
                var error = await act.Should().ThrowAsync<BusinessRuleException>();
                error.Which.ErrorCode.Should().Be(data.ExpectedString("errorCode"));
                break;
            default: throw new InvalidOperationException("Unsupported account-deletion OTP expectation.");
        }
        setup.Users.Verify(x => x.GetByIdAsync(setup.User.Id, ct), Times.Once);
        setup.Users.VerifyNoOtherCalls();
        setup.AssertDelivery();
    }
}
