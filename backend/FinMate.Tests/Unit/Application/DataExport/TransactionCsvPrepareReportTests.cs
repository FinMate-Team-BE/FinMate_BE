using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common;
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

public class TransactionCsvPrepareReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function443", typeof(TransactionCsvPrepareReportTests).FullName!);

    private static readonly Guid AccountId = Guid.Parse("77777777-7777-7777-7777-777777777777");
    private static readonly Guid CategoryId = Guid.Parse("88888888-8888-8888-8888-888888888888");

    private static DateOnly? Date(UnitReportCaseData d, string key) => d.InputString(key) is "null" ? null : DateOnly.Parse(d.InputString(key));
    private static string? Str(UnitReportCaseData d, string key) => d.InputString(key) is "null" ? null : d.InputString(key);

    [Theory, MemberData(nameof(Cases))]
    public async Task Prepare_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks { Document = new SystemConfigDocument { Features = new FeatureSettings { DataExport = d.InputBool("enabled") } } };
        var stamps = Enumerable.Range(1, (int)d.Input.GetProperty("recentExports").GetInt64()).Select(i => Now.AddMinutes(-i).ToUnixTimeMilliseconds()).ToArray();
        c.M<ICacheService>().Setup(x => x.GetAsync<long[]>(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(stamps);
        c.M<IDataExportRepository>().Setup(r => r.CountTransactionsAsync(UserId, It.IsAny<TransactionExportFilter>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((int)d.Input.GetProperty("rows").GetInt64());
        var account = d.InputString("account");
        c.M<IFinancialAccountRepository>().Setup(r => r.GetByIdAsync(AccountId, UserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(account == "own" ? new FinancialAccount { Id = AccountId, UserId = UserId } : null);
        var category = d.InputString("category");
        c.M<ICategoryRepository>().Setup(r => r.GetByIdAsync(CategoryId, It.IsAny<CancellationToken>())).ReturnsAsync(category switch
        {
            "system" => new Category { Id = CategoryId },
            "own" => new Category { Id = CategoryId, UserId = UserId },
            "foreign" => new Category { Id = CategoryId, UserId = OtherId },
            _ => null,
        });
        var request = new TransactionCsvRequest(Date(d, "from"), Date(d, "to"), account == "none" ? null : AccountId, category == "none" ? null : CategoryId,
            Str(d, "status"), Str(d, "delimiter"));

        var act = () => c.Create<TransactionCsvExportService>().PrepareAsync(UserId, request, null);

        if (d.ExpectedString("outcome") == "Success")
        {
            var plan = await act();
            plan.FileName.Should().Be(d.ExpectedString("fileName"));
            plan.Delimiter.ToString().Should().Be(d.ExpectedString("delimiter"));
            string.Join("|", plan.Filter.Statuses).Should().Be(d.ExpectedString("statuses"));
            c.M<ICacheService>().Verify(x => x.SetAsync(It.IsAny<string>(), It.IsAny<long[]>(), TimeSpan.FromHours(1), It.IsAny<CancellationToken>()), Times.Once);
            c.M<IAuditLogService>().Verify(a => a.LogAsync(AuditEvents.DataExportTransactionsCsv, UserId, null, It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            await AssertErrorAsync(act, d);
            c.M<ICacheService>().Verify(x => x.SetAsync(It.IsAny<string>(), It.IsAny<long[]>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
