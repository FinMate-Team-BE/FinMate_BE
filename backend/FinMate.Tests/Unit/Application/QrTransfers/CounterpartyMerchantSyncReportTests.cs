using FinMate.Application.Common.Interfaces;
using FinMate.Application.QrTransfers;
using FinMate.Domain.Entities;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.QrTransfers;

public class CounterpartyMerchantSyncReportTests(ITestOutputHelper output)
{
    private static readonly Guid CategoryId = Guid.Parse("44444444-4444-4444-4444-444444444444");

    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function350", typeof(CounterpartyMerchantSyncReportTests).FullName!);

    [Theory, MemberData(nameof(Cases))]
    public async Task Upsert_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var repo = new Mock<IMerchantCategoryOverrideRepository>();
        var logger = new Mock<ILogger>();
        var existing = new MerchantCategoryOverride { UserId = UserId, MerchantKey = "highlands coffee", CategoryId = Guid.NewGuid(), UpdatedAt = Now.AddDays(-9) };
        var get = repo.Setup(r => r.GetAsync(UserId, It.IsAny<string>(), It.IsAny<CancellationToken>()));
        if (d.InputBool("repositoryFails")) get.ThrowsAsync(new InvalidOperationException("db down"));
        else get.ReturnsAsync(d.InputBool("overrideExists") ? existing : null);
        MerchantCategoryOverride? added = null;
        repo.Setup(r => r.AddAsync(It.IsAny<MerchantCategoryOverride>(), It.IsAny<CancellationToken>())).Callback<MerchantCategoryOverride, CancellationToken>((o, _) => added = o);
        var name = d.InputString("displayName");

        var act = () => CounterpartyMerchantSync.UpsertAsync(repo.Object, logger.Object, UserId, name == "null" ? null : name, CategoryId, Now, default);

        await act.Should().NotThrowAsync();
        var action = d.ExpectedString("action");
        repo.Verify(r => r.AddAsync(It.IsAny<MerchantCategoryOverride>(), It.IsAny<CancellationToken>()), action == "add" ? Times.Once() : Times.Never());
        repo.Verify(r => r.UpdateAsync(existing, It.IsAny<CancellationToken>()), action == "update" ? Times.Once() : Times.Never());
        if (action == "add") { added!.MerchantKey.Should().Be(d.ExpectedString("merchantKey")); added.CategoryId.Should().Be(CategoryId); }
        if (action == "update") { existing.CategoryId.Should().Be(CategoryId); existing.UpdatedAt.Should().Be(Now); }
        if (action == "none") repo.Verify(r => r.GetAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), d.InputBool("repositoryFails") ? Times.Once() : Times.Never());
        logger.Verify(l => l.Log(LogLevel.Warning, It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(), It.IsAny<Exception?>(), It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            d.InputBool("repositoryFails") ? Times.Once() : Times.Never());
    }
}
