using FinMate.Application.Auth.Commands;
using FinMate.Application.Auth.Otp;
using FinMate.Application.Common;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Entities;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Auth;

public class VerifyEmailCommandHandlerTests(ITestOutputHelper output)
{
    private readonly Mock<IUserRepository> _users = new();
    private readonly Mock<IOtpService> _otp = new();
    private readonly Mock<IAuditLogService> _audit = new();

    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function7", typeof(VerifyEmailCommandHandlerTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task HandleAsync_ReportCase(string caseId)
    {
        UnitReportCaseData data = UnitReportCaseData.Load(caseId);
        data.Record(output);
        DateTimeOffset? existing = data.InputBool("alreadyVerified") ? new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero) : null;
        User user = new() { Id = Guid.NewGuid(), Email = data.InputString("email"), DisplayName = "Test User", EmailVerifiedAt = existing };
        List<string> order = [];
        _otp.Setup(o => o.VerifyAsync(user.Email, OtpPurpose.VerifyEmail, data.InputString("code"), It.IsAny<CancellationToken>()))
            .Callback(() => order.Add("otp")).ReturnsAsync(Enum.Parse<OtpVerifyResult>(data.InputString("otpResult")));
        _users.Setup(r => r.GetByEmailAsync(user.Email, It.IsAny<CancellationToken>()))
            .Callback(() => order.Add("lookup")).ReturnsAsync(data.InputBool("userExists") ? user : null);
        VerifyEmailCommandHandler handler = new(_users.Object, _otp.Object, _audit.Object);
        Func<Task> act = () => handler.HandleAsync(new VerifyEmailCommand(user.Email, data.InputString("code")));
        if (data.ExpectedString("outcome") == "Success")
            await AssertSuccessAsync(act, user, existing);
        else
        {
            var error = await act.Should().ThrowAsync<BusinessRuleException>();
            error.Which.ErrorCode.Should().Be(data.ExpectedString("errorCode"));
            _users.Verify(r => r.UpdateAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Never);
            _audit.VerifyNoOtherCalls();
        }
        if (data.InputString("otpResult") == "Valid") order.Should().Equal("otp", "lookup");
        else order.Should().Equal("otp");
    }

    private async Task AssertSuccessAsync(Func<Task> act, User user, DateTimeOffset? existing)
    {
        DateTimeOffset before = DateTimeOffset.UtcNow;
        await act.Should().NotThrowAsync();
        if (existing is not null)
        {
            user.EmailVerifiedAt.Should().Be(existing);
            _users.Verify(r => r.UpdateAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Never);
            _audit.VerifyNoOtherCalls();
            return;
        }
        user.EmailVerifiedAt!.Value.Should().BeOnOrAfter(before).And.BeOnOrBefore(DateTimeOffset.UtcNow);
        user.UpdatedAt.Should().Be(user.EmailVerifiedAt.Value);
        _users.Verify(r => r.UpdateAsync(user, It.IsAny<CancellationToken>()), Times.Once);
        _audit.Verify(a => a.LogAsync(AuditEvents.EmailVerified, user.Id, null, null, It.IsAny<CancellationToken>()), Times.Once);
    }
}
