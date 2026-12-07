using FinMate.Application.Common.Interfaces;
using FinMate.Application.QrTransfers;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.QrTransfers;

public class QrTransferServiceReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> FindCases => UnitReportCaseData.Ids("Function147", typeof(QrTransferServiceReportTests).FullName!);
    public static IEnumerable<object[]> CancelCases => UnitReportCaseData.Ids("Function148", typeof(QrTransferServiceReportTests).FullName!);

    [Theory, MemberData(nameof(FindCases))]
    public async Task Find_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output); var c = new ReportServiceMocks();
        c.M<IQrTransferRepository>().Setup(r => r.GetBankBinByPackageAsync("bank.package", It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("knownPackage") ? "970436" : null);
        var intent = new QrTransferIntent { Id = EntityId };
        c.M<IQrTransferRepository>().Setup(r => r.FindPendingAsync(UserId, "970436", 100_000, It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(d.InputBool("pendingExists") ? intent : null);
        var result = await c.Create<QrTransferLinker>().FindMatchAsync(UserId, "bank.package", Now, 100_000);
        result.Should().Be(d.InputBool("knownPackage") && d.InputBool("pendingExists") ? intent : null);
        if (d.InputBool("knownPackage")) c.M<IQrTransferRepository>().Verify(r => r.FindPendingAsync(UserId, "970436", 100_000,
            Now.AddMinutes(-c.Document.QrTransfer.MatchWindowMinutes), Now.AddMinutes(c.Document.QrTransfer.ClockSkewMinutes), It.IsAny<CancellationToken>()), Times.Once);
        else c.M<IQrTransferRepository>().Verify(r => r.FindPendingAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<long>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory, MemberData(nameof(CancelCases))]
    public async Task Cancel_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output); var c = new ReportServiceMocks();
        var intent = new QrTransferIntent { Id = EntityId, UserId = UserId, Status = Enum.Parse<QrTransferStatus>(d.InputString("status")), CreatedAt = Now };
        c.M<IQrTransferRepository>().Setup(r => r.GetIntentAsync(EntityId, UserId, It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("intentExists") ? intent : null);
        c.M<IQrTransferRepository>().Setup(r => r.GetActiveBanksAsync(It.IsAny<CancellationToken>())).ReturnsAsync([]);
        c.M<ICategoryRepository>().Setup(r => r.GetListForUserAsync(UserId, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        var act = () => c.Create<QrTransferService>().CancelAsync(UserId, EntityId);
        if (d.ExpectedString("outcome") != "Success") { await AssertErrorAsync(act, d); return; }
        await act(); intent.Status.Should().Be(QrTransferStatus.Cancelled);
        c.M<IQrTransferRepository>().Verify(r => r.UpdateIntentAsync(intent, It.IsAny<CancellationToken>()), Times.Exactly(d.InputString("status") == "Pending" ? 1 : 0));
    }
}
