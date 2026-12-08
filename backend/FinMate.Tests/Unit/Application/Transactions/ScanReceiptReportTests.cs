using FinMate.Application.Common.Interfaces;
using FinMate.Application.Common.Models;
using FinMate.Application.Transactions;
using FinMate.Application.Transactions.Commands;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Transactions;

public class ScanReceiptReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function191", typeof(ScanReceiptReportTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task HandleAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        Guid userId = Guid.Parse(d.InputString("userId"));
        Mock<IAIServiceClient> ai = new();
        ai.Setup(c => c.ScanReceiptAsync(It.IsAny<ScanReceiptRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ScanReceiptResponse("success", new ExtractionResult(110_000, "debit", "WINMART+", "WINMART+", null, null, 0.8),
                new CategorizationResult("shopping", 0.8), 42));
        Mock<IOcrServiceClient> ocr = new();
        ocr.Setup(c => c.IsConfigured).Returns(false);
        ScanReceiptCommandHandler handler = new(ai.Object, ocr.Object, new Mock<IReceiptScanRepository>().Object, new ReceiptOptions(false),
            new Mock<IUserRepository>().Object, new Mock<ITransactionRepository>().Object, NullLogger<ScanReceiptCommandHandler>.Instance);
        int size = d.Input.GetProperty("imageBytes").GetInt32();
        ScannedReceiptDto scanned = await handler.HandleAsync(new ScanReceiptCommand(userId, new byte[size], "hoa-don.jpg", d.InputString("contentType")));
        scanned.OcrResult.Should().Be("success");
        scanned.AmountCents.Should().Be(110_000);
        scanned.MerchantName.Should().Be("WINMART+");
        scanned.CategorySlug.Should().Be("shopping");
        ai.Verify(c => c.ScanReceiptAsync(It.Is<ScanReceiptRequest>(r => r.UserId == userId && r.Image.Length == size), It.IsAny<CancellationToken>()), Times.Once);
    }
}
