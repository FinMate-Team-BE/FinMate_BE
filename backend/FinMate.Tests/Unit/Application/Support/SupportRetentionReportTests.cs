using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Support;
using FinMate.Domain.Entities;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Support;

public class SupportRetentionReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function425", typeof(SupportRetentionReportTests).FullName!);

    [Theory, MemberData(nameof(Cases))]
    public async Task Run_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var autoClose = (int)d.Input.GetProperty("autoCloseDays").GetInt64();
        var retention = (int)d.Input.GetProperty("retentionDays").GetInt64();
        var c = new ReportServiceMocks { Document = new SystemConfigDocument { Support = new SupportSettings { AutoCloseResolvedDays = autoClose, AttachmentRetentionDays = retention } } };
        var stale = Enumerable.Range(0, (int)d.Input.GetProperty("staleTickets").GetInt64()).Select(_ => new SupportTicket { Id = Guid.NewGuid() }).ToList();
        DateTimeOffset? cutoff = null;
        int? batch = null;
        c.M<ISupportRepository>().Setup(r => r.ListResolvedBeforeAsync(It.IsAny<DateTimeOffset>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .Callback<DateTimeOffset, int, CancellationToken>((at, size, _) => { cutoff = at; batch = size; })
            .ReturnsAsync(stale);
        c.M<ISupportRepository>().Setup(r => r.DeleteExpiredAttachmentsAsync(Now, It.IsAny<CancellationToken>()))
            .ReturnsAsync((int)d.Input.GetProperty("expiredAttachments").GetInt64());

        var (closed, deleted) = await c.Create<SupportRetentionService>().RunAsync(Now);

        closed.Should().Be((int)d.Expected.GetProperty("closed").GetInt64());
        deleted.Should().Be((int)d.Expected.GetProperty("deleted").GetInt64());
        cutoff.Should().Be(Now.AddDays(-autoClose));
        batch.Should().Be(200);
        foreach (var ticket in stale)
        {
            c.M<ISupportRepository>().Verify(r => r.CloseTicketAsync(ticket, Now, Now.AddDays(retention), It.IsAny<CancellationToken>()), Times.Once);
        }
    }
}
