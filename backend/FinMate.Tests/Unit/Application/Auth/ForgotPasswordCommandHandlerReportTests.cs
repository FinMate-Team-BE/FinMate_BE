using FinMate.Application.Auth.Commands;
using FinMate.Application.Auth.Otp;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Auth;

public class ForgotPasswordCommandHandlerReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function169", typeof(ForgotPasswordCommandHandlerReportTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task HandleAsync_ReportCase(string caseId)
    {
        UnitReportCaseData data = UnitReportCaseData.Load(caseId);
        data.Record(output);
        using CancellationTokenSource cancellation = new();
        CancellationToken ct = cancellation.Token;
        AuthOtpDeliveryReportSetup setup = new(data, OtpPurpose.ResetPassword, ct);
        ForgotPasswordCommandHandler handler = new(setup.Users.Object, setup.Otp.Object, setup.Email.Object);
        Func<Task> act = () => handler.HandleAsync(new ForgotPasswordCommand(setup.User.Email), ct);
        await act.Should().NotThrowAsync();
        setup.Users.Verify(x => x.GetByEmailAsync(setup.User.Email, ct), Times.Once);
        setup.Users.VerifyNoOtherCalls();
        setup.AssertDelivery();
    }
}
