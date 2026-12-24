using FinMate.Application.Auth.Otp;
using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Entities;
using FluentAssertions;
using Moq;

namespace FinMate.Tests.Fixtures.UnitReport;

internal sealed class AuthOtpDeliveryReportSetup
{
    internal readonly Mock<IUserRepository> Users = new();
    internal readonly Mock<IOtpService> Otp = new();
    internal readonly Mock<IEmailSender> Email = new();
    internal readonly User User;
    internal readonly List<string> Calls = [];
    private readonly UnitReportCaseData _data;
    private readonly OtpPurpose _purpose;
    private readonly CancellationToken _ct;

    internal AuthOtpDeliveryReportSetup(UnitReportCaseData data, OtpPurpose purpose, CancellationToken ct)
    {
        _data = data;
        _purpose = purpose;
        _ct = ct;
        User = new User
        {
            Id = Guid.Parse(data.InputString("userId")),
            Email = data.InputString("email"),
            DisplayName = "Test User",
            PasswordHash = data.InputNullableString("passwordHash"),
            EmailVerifiedAt = data.InputBool("emailVerified") ? DateTimeOffset.Parse("2026-12-01T00:00:00Z") : null,
        };
        User? found = data.InputBool("userExists") ? User : null;
        Users.Setup(x => x.GetByIdAsync(User.Id, ct)).ReturnsAsync(found);
        Users.Setup(x => x.GetByEmailAsync(User.Email, ct)).ReturnsAsync(found);
        Otp.Setup(x => x.IssueAsync(User.Email, purpose, ct))
            .Callback(() => Calls.Add("issue"))
            .ReturnsAsync(new OtpIssueResult(data.InputBool("otpIssued"), data.InputString("otpCode")));
        Email.Setup(x => x.SendAsync(User.Email, It.IsAny<string>(), It.IsAny<string>(), ct))
            .Callback(() => Calls.Add("email"))
            .ReturnsAsync(data.InputBool("emailSendSucceeds"));
        Otp.Setup(x => x.ClearCooldownAsync(User.Email, purpose, ct))
            .Callback(() => Calls.Add("clear-cooldown")).Returns(Task.CompletedTask);
    }

    internal void AssertDelivery()
    {
        int issueCalls = _data.Expected.GetProperty("issueCalls").GetInt32();
        int emailCalls = _data.Expected.GetProperty("emailCalls").GetInt32();
        int clearCalls = _data.Expected.GetProperty("clearCalls").GetInt32();
        Otp.Verify(x => x.IssueAsync(User.Email, _purpose, _ct), Times.Exactly(issueCalls));
        Otp.Verify(x => x.ClearCooldownAsync(User.Email, _purpose, _ct), Times.Exactly(clearCalls));
        Email.Verify(x => x.SendAsync(User.Email,
            _data.ExpectedString("emailSubject"),
            It.Is<string>(body => body.Contains(_data.InputString("otpCode"))), _ct), Times.Exactly(emailCalls));
        Calls.Should().Equal(_data.Expected.GetProperty("calls").EnumerateArray().Select(x => x.GetString()!));
        Otp.VerifyNoOtherCalls();
        Email.VerifyNoOtherCalls();
    }
}
