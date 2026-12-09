using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.DataExport;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.DataExport;

public class ExportAccessReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> RateCases => UnitReportCaseData.Ids("Function438", typeof(ExportAccessReportTests).FullName!);
    public static IEnumerable<object[]> LinkCases => UnitReportCaseData.Ids("Function439", typeof(ExportAccessReportTests).FullName!);
    public static IEnumerable<object[]> DownloadCases => UnitReportCaseData.Ids("Function440", typeof(ExportAccessReportTests).FullName!);

    [Theory, MemberData(nameof(RateCases))]
    public async Task EnsureAllowed_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        var stamps = d.InputString("minutesAgo").Split('|', StringSplitOptions.RemoveEmptyEntries)
            .Select(m => Now.AddMinutes(-double.Parse(m)).ToUnixTimeMilliseconds()).ToArray();
        c.M<ICacheService>().Setup(x => x.GetAsync<long[]>($"export-csv:{UserId:N}", It.IsAny<CancellationToken>())).ReturnsAsync(stamps.Length == 0 ? null : stamps);

        var act = () => c.Create<CsvExportRateLimiter>().EnsureAllowedAsync(UserId, (int)d.Input.GetProperty("perHour").GetInt64());

        if (d.ExpectedString("outcome") == "Success")
        {
            await act.Should().NotThrowAsync();
        }
        else
        {
            var ex = (await act.Should().ThrowAsync<TooManyRequestsException>()).Which;
            ex.ErrorCode.Should().Be(d.ExpectedString("errorCode"));
            ex.RetryAt.Should().Be(Now.AddMinutes(60 - d.Expected.GetProperty("oldestMinutesAgo").GetDouble()));
        }
    }

    private static ReportServiceMocks ExportMocks(UnitReportCaseData d, out PersonalDataExport? export)
    {
        var c = new ReportServiceMocks { Document = new SystemConfigDocument { Features = new FeatureSettings { DataExport = d.InputBool("enabled") } } };
        var status = d.InputString("status");
        export = status == "missing" ? null : new PersonalDataExport
        {
            Id = EntityId, UserId = UserId, Status = Enum.Parse<PersonalDataExportStatus>(status),
            ReadyAt = Now.AddHours(-1),
            ExpiresAt = Now.AddMinutes(d.Input.GetProperty("expiresInMinutes").GetDouble()),
        };
        c.M<IPersonalDataExportRepository>().Setup(r => r.GetAsync(UserId, EntityId, It.IsAny<CancellationToken>())).ReturnsAsync(export);
        return c;
    }

    [Theory, MemberData(nameof(LinkCases))]
    public async Task IssueLink_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = ExportMocks(d, out _);
        DateTimeOffset? linkExpiry = null;
        c.M<IPersonalDataExportRepository>().Setup(r => r.SetDownloadTokenAsync(UserId, EntityId, It.IsAny<string>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Callback<Guid, Guid, string, DateTimeOffset, CancellationToken>((_, _, _, at, _) => linkExpiry = at)
            .ReturnsAsync(d.InputBool("tokenStored"));

        var act = () => c.Create<PersonalDataDownloadService>().IssueLinkAsync(UserId, EntityId, null);

        if (d.ExpectedString("outcome") == "Success")
        {
            var link = await act();
            link.Url.Should().StartWith($"/api/v1/exports/personal-data/{EntityId}/download?token=");
            link.ExpiresAt.Should().Be(Now.AddMinutes(d.Expected.GetProperty("linkMinutes").GetDouble()));
            c.M<IAuditLogService>().Verify(a => a.LogAsync(AuditEvents.DataExportLinkIssued, UserId, null, It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            await AssertErrorAsync(act, d);
            c.M<IAuditLogService>().Verify(a => a.LogAsync(It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<string?>(), It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Never);
        }
    }

    [Theory, MemberData(nameof(DownloadCases))]
    public async Task Download_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = ExportMocks(d, out _);
        c.M<IPersonalDataExportRepository>().Setup(r => r.TryConsumeDownloadTokenAsync(UserId, EntityId, It.IsAny<string>(), Now, It.IsAny<CancellationToken>()))
            .ReturnsAsync(d.InputBool("tokenValid"));
        var archive = d.InputString("archive");
        c.M<IPersonalDataExportRepository>().Setup(r => r.GetArchiveAsync(EntityId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(archive == "missing" ? null : new PersonalDataExportArchive { ExportId = EntityId, Data = [1], Nonce = [2] });
        c.M<IExportArchiveProtector>().Setup(p => p.Unprotect(EntityId, It.IsAny<byte[]>(), It.IsAny<byte[]>()))
            .Returns(archive == "corrupt" ? null : new byte[] { 0x50, 0x4B });
        var token = d.InputString("token");

        var act = () => c.Create<PersonalDataDownloadService>().DownloadAsync(UserId, EntityId, token == "null" ? null : token, null);

        if (d.ExpectedString("outcome") == "Success")
        {
            var file = await act();
            file.Content.Should().Equal(0x50, 0x4B);
            file.FileName.Should().Be(d.ExpectedString("fileName"));
            c.M<IAuditLogService>().Verify(a => a.LogAsync(AuditEvents.DataExportDownloaded, UserId, null, It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            await AssertErrorAsync(act, d);
            c.M<IAuditLogService>().Verify(a => a.LogAsync(It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<string?>(), It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
