using FinMate.Application.Auth.Otp;
using FinMate.Application.Common;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Ops;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Ops;

public class OpsTwoFactorReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> SendCases => UnitReportCaseData.Ids("Function415", typeof(OpsTwoFactorReportTests).FullName!);
    public static IEnumerable<object[]> VerifyCases => UnitReportCaseData.Ids("Function416", typeof(OpsTwoFactorReportTests).FullName!);

    private const string Email = "staff@finmate.test";

    private static ReportServiceMocks Mocks(UnitReportCaseData d)
    {
        var c = new ReportServiceMocks();
        c.M<IOpsAccessService>().Setup(a => a.RequireInternalAsync(UserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => d.InputBool("internal") ? new User { Id = UserId, Email = Email, Role = UserRole.Staff } : throw new ForbiddenException("no"));
        return c;
    }

    [Theory, MemberData(nameof(SendCases))]
    public async Task SendCode_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = Mocks(d);
        var issued = d.InputBool("issued");
        c.M<IOtpService>().Setup(o => o.IssueAsync(Email, OtpPurpose.OpsLogin, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OtpIssueResult(issued, issued ? "123456" : null));
        c.M<IEmailSender>().Setup(e => e.SendAsync(Email, It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(d.InputBool("emailSent"));

        var act = () => c.Create<OpsTwoFactorService>().SendCodeAsync(UserId);

        if (d.ExpectedString("outcome") == "Success")
        {
            await act();
        }
        else
        {
            await AssertErrorAsync(act, d);
        }

        c.M<IEmailSender>().Verify(e => e.SendAsync(Email, It.IsAny<string>(), It.Is<string>(b => b.Contains("123456")), It.IsAny<CancellationToken>()),
            d.Expected.GetProperty("emailed").GetBoolean() ? Times.Once() : Times.Never());
        c.M<IOtpService>().Verify(o => o.ClearCooldownAsync(Email, OtpPurpose.OpsLogin, It.IsAny<CancellationToken>()),
            d.Expected.GetProperty("cooldownCleared").GetBoolean() ? Times.Once() : Times.Never());
    }

    [Theory, MemberData(nameof(VerifyCases))]
    public async Task Verify_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = Mocks(d);
        var session = d.InputString("session");
        var token = d.InputString("refreshToken");
        c.M<ITokenService>().Setup(t => t.HashToken(It.IsAny<string>())).Returns<string>(t => "hash-" + t);
        c.M<ITokenService>().Setup(t => t.GenerateAccessToken(It.IsAny<User>(), true)).Returns("access-verified");
        var row = session switch
        {
            "active" => new RefreshToken { UserId = UserId, TokenHash = "hash-rt", ExpiresAt = DateTimeOffset.UtcNow.AddDays(10) },
            "otherUser" => new RefreshToken { UserId = OtherId, TokenHash = "hash-rt", ExpiresAt = DateTimeOffset.UtcNow.AddDays(10) },
            "revoked" => new RefreshToken { UserId = UserId, TokenHash = "hash-rt", ExpiresAt = DateTimeOffset.UtcNow.AddDays(10), RevokedAt = DateTimeOffset.UtcNow.AddMinutes(-5) },
            "expired" => new RefreshToken { UserId = UserId, TokenHash = "hash-rt", ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-1) },
            _ => null,
        };
        c.M<IRefreshTokenRepository>().Setup(r => r.GetByTokenHashAsync("hash-rt", It.IsAny<CancellationToken>())).ReturnsAsync(row);
        c.M<IOtpService>().Setup(o => o.VerifyAsync(Email, OtpPurpose.OpsLogin, It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Enum.Parse<OtpVerifyResult>(d.InputString("otp")));

        var act = () => c.Create<OpsTwoFactorService>().VerifyAsync(UserId, NStr(d.InputString("code")), NStr(token), null);

        if (d.ExpectedString("outcome") == "Success")
        {
            var result = await act();
            result.AccessToken.Should().Be("access-verified");
            result.RefreshToken.Should().Be(token);
            c.M<IRefreshTokenRepository>().Verify(r => r.MarkOpsVerifiedAsync(row!, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Once);
            c.M<IAuditLogService>().Verify(a => a.LogAsync(AuditEvents.OpsTwoFactorVerified, UserId, null, It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            await AssertErrorAsync(act, d);
            c.M<IRefreshTokenRepository>().Verify(r => r.MarkOpsVerifiedAsync(It.IsAny<RefreshToken>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
            c.M<IAuditLogService>().Verify(a => a.LogAsync(AuditEvents.OpsTwoFactorFailed, UserId, null, It.IsAny<object?>(), It.IsAny<CancellationToken>()),
                d.Expected.GetProperty("failedAudit").GetBoolean() ? Times.Once() : Times.Never());
        }
    }

    private static string? NStr(string v) => v == "null" ? null : v;
}
