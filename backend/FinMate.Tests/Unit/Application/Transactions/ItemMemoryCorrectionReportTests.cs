using FinMate.Application.Common.Interfaces;
using FinMate.Application.Transactions;
using FinMate.Domain.Entities;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Transactions;

public class ItemMemoryCorrectionReportTests(ITestOutputHelper output)
{
    private const string Group = "food";

    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function196", typeof(ItemMemoryCorrectionReportTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task LearnFromCorrectionAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        Guid userId = Guid.Parse(d.InputString("userId"));
        Guid transactionId = Guid.Parse(d.InputString("transactionId"));
        Guid scanId = Guid.Parse(d.InputString("scanId"));
        int itemCount = d.Input.GetProperty("itemCount").GetInt32();
        Mock<IReceiptScanRepository> scans = new();
        scans.Setup(r => r.GetLinkedGroupAsync(transactionId, userId, It.IsAny<CancellationToken>())).ReturnsAsync((scanId, Group));
        scans.Setup(r => r.IsSplitAsync(scanId, userId, It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("split"));
        scans.Setup(r => r.GetGroupItemsAsync(scanId, userId, Group, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Enumerable.Range(0, itemCount).Select(i => new ReceiptScanItem { Position = i, Name = "Item " + i, CategorySlug = Group }).ToList());
        Mock<IAIServiceClient> ai = new();
        if (d.InputBool("aiFails"))
            ai.Setup(a => a.LearnItemsAsync(It.IsAny<LearnItemsRequest>(), It.IsAny<CancellationToken>())).ThrowsAsync(new HttpRequestException("down"));
        Category? category = d.InputNullableString("categorySlug") is { } slug
            ? new Category { Id = Guid.NewGuid(), Slug = slug, Name = slug, Kind = d.InputString("categoryKind") }
            : null;
        ItemMemoryService service = new(scans.Object, ai.Object, NullLogger<ItemMemoryService>.Instance);
        Func<Task> act = () => service.LearnFromCorrectionAsync(userId, transactionId, category);
        await act.Should().NotThrowAsync();
        int sent = d.Expected.GetProperty("sentItems").GetInt32();
        if (sent == 0)
        {
            ai.Verify(a => a.LearnItemsAsync(It.IsAny<LearnItemsRequest>(), It.IsAny<CancellationToken>()), Times.Never);
            return;
        }
        ai.Verify(a => a.LearnItemsAsync(It.Is<LearnItemsRequest>(r => r.UserId == userId && r.Items.Count == sent
            && r.Items.All(i => i.CategoryId == category!.Id && i.Kind == ItemMemoryKinds.Corrected)
            && r.Items[0].Name == "Item 0" && r.Items[sent - 1].Name == "Item " + (sent - 1)), It.IsAny<CancellationToken>()), Times.Once);
    }
}
