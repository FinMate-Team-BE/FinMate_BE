using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Auth.Otp;
using FinMate.Application.Common;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.DataExport;
using FinMate.Application.DataRequests;
using FinMate.Domain.Entities;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.DataExport;

public class PersonalDataExportReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> OtpCases => UnitReportCaseData.Ids("Function441", typeof(PersonalDataExportReportTests).FullName!);
    public static IEnumerable<object[]> RequestCases => UnitReportCaseData.Ids("Function442", typeof(PersonalDataExportReportTests).FullName!);

    private const string Email = "an.nguyen@gmail.com";

    private static ReportServiceMocks Mocks(UnitReportCaseData d)
    {
        var c = new ReportServiceMocks { Document = new SystemConfigDocument { Features = new FeatureSettings { DataExport = d.InputBool("enabled") } } };
        c.M<IExportArchiveProtector>().SetupGet(p => p.Available).Returns(d.InputBool("protectorAvailable"));
        c.M<IPersonalDataExportRepository>().Setup(r => r.HasActiveAsync(UserId, It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("active"));
        var recent = Enumerable.Range(0, (int)d.Input.GetProperty("recentRequests").GetInt64()).Select(i => Now.AddHours(-20 + i)).ToList();
        c.M<IPersonalDataExportRepository>().Setup(r => r.CountedRequestTimesSinceAsync(UserId, Now.AddHours(-24), It.IsAny<CancellationToken>())).ReturnsAsync(recent);
        c.M<IUserRepository>().Setup(r => r.GetByIdAsync(UserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(d.InputBool("userExists") ? new User { Id = UserId, Email = Email } : null);
        return c;
    }

    [Theory, MemberData(nameof(OtpCases))]
    public async Task SendOtp_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = Mocks(d);
        var issued = d.InputBool("issued");
        c.M<IOtpService>().Setup(o => o.IssueAsync(Email, OtpPurpose.DataExport, It.IsAny<CancellationToken>())).ReturnsAsync(new OtpIssueResult(issued, issued ? "654321" : null));
        c.M<IEmailSender>().Setup(e => e.SendAsync(Email, It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("emailSent"));

        var act = () => c.Create<PersonalDataExportService>().SendOtpAsync(UserId);

        if (d.ExpectedString("outcome") == "Success") { await act(); } else { await AssertErrorAsync(act, d); }
        c.M<IEmailSender>().Verify(e => e.SendAsync(Email, It.IsAny<string>(), It.Is<string>(b => b.Contains("654321")), It.IsAny<CancellationToken>()),
            d.Expected.GetProperty("emailed").GetBoolean() ? Times.Once() : Times.Never());
        c.M<IOtpService>().Verify(o => o.ClearCooldownAsync(Email, OtpPurpose.DataExport, It.IsAny<CancellationToken>()),
            d.Expected.GetProperty("cooldownCleared").GetBoolean() ? Times.Once() : Times.Never());
    }

    [Theory, MemberData(nameof(RequestCases))]
    public async Task Request_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = Mocks(d);
        c.M<IOtpService>().Setup(o => o.VerifyAsync(Email, OtpPurpose.DataExport, "123456", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Enum.Parse<OtpVerifyResult>(d.InputString("otp")));
        PersonalDataExport? added = null;
        c.M<IPersonalDataExportRepository>().Setup(r => r.TryAddAsync(It.IsAny<PersonalDataExport>(), It.IsAny<CancellationToken>()))
            .Callback<PersonalDataExport, CancellationToken>((e, _) => added = e).ReturnsAsync(d.InputBool("addWins"));
        var code = d.InputString("code");

        var act = () => c.Create<PersonalDataExportService>().RequestAsync(UserId, code == "null" ? null : code, null);

        if (d.ExpectedString("outcome") == "Success")
        {
            var dto = await act();
            added!.RequestedAt.Should().Be(Now);
            c.M<IDataSubjectRequestLedger>().Verify(l => l.RecordExportAsync(added, It.IsAny<CancellationToken>()), Times.Once);
            c.M<IPersonalDataExportQueue>().Verify(q => q.Enqueue(added.Id), Times.Once);
            c.M<IAuditLogService>().Verify(a => a.LogAsync(AuditEvents.DataExportRequested, UserId, null, It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            await AssertErrorAsync(act, d);
            c.M<IPersonalDataExportQueue>().Verify(q => q.Enqueue(It.IsAny<Guid>()), Times.Never);
        }
    }
}
