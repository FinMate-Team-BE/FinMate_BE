using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Kpi;
using FinMate.Application.Ops;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Kpi;

public class KpiSummaryReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function449", typeof(KpiSummaryReportTests).FullName!);

    private static DateOnly? Date(UnitReportCaseData d, string key) => d.InputString(key) is "null" ? null : DateOnly.Parse(d.InputString(key));

    [Theory, MemberData(nameof(Cases))]
    public async Task GetSummary_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks { Document = new SystemConfigDocument { Kpi = new KpiSettings { MinCellSize = (int)d.Input.GetProperty("minCellSize").GetInt64() } } };
        c.M<IOpsAccessService>().Setup(a => a.RequireAsync(UserId, OpsCapability.ViewProductKpi, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => d.InputBool("allowed") ? new User { Id = UserId, Role = UserRole.OpsManager } : throw new ForbiddenException("no"));
        var cached = new KpiSummaryDto("day", 5, new KpiFeatureUsersDto(9, 9, 9, 9, Now), new KpiNotesDto(true), []);
        c.M<ICacheService>().Setup(x => x.GetAsync<KpiSummaryDto>(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(d.InputBool("cached") ? cached : null);
        var day = Date(d, "from") ?? new DateOnly(2026, 11, 2);
        var manual = d.Input.GetProperty("manualTx").GetInt64();
        c.M<IKpiRepository>().Setup(r => r.GetDailyCountsAsync(It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([
                new KpiDailyRow(day, KpiMetrics.Signups, null, 3),
                new KpiDailyRow(day, KpiMetrics.Transactions, "manual", manual),
                new KpiDailyRow(day, KpiMetrics.Transactions, "notification", 10),
                new KpiDailyRow(day, KpiMetrics.Notifications, "pending", 8),
                new KpiDailyRow(day, KpiMetrics.Notifications, "ignored", 1),
                new KpiDailyRow(day, KpiMetrics.Notifications, "duplicate", 1),
                new KpiDailyRow(day, KpiMetrics.NotificationsConverted, null, 4),
            ]);
        c.M<IKpiRepository>().Setup(r => r.CountTransactingUsersAsync(It.IsAny<IReadOnlyList<KpiTimeWindow>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyList<KpiTimeWindow> w, CancellationToken _) => w.Select(_ => 2L).ToList());
        c.M<IKpiRepository>().Setup(r => r.CountPayingAsync(It.IsAny<IReadOnlyList<DateTimeOffset>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyList<DateTimeOffset> i, CancellationToken _) => i.Select(_ => new KpiPayingSnapshot(1, new Dictionary<string, long> { ["pro"] = 1 })).ToList());
        c.M<IKpiRepository>().Setup(r => r.CountFeatureUsersAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new KpiFeatureUserCounts(1, 2, 3, 4));
        var g = d.InputString("granularity") is "null" ? null : d.InputString("granularity");

        var act = () => c.Create<KpiSummaryService>().GetSummaryAsync(UserId, Date(d, "from"), Date(d, "to"), g);

        if (d.ExpectedString("outcome") == "Success")
        {
            var r = await act();
            if (d.InputBool("cached"))
            {
                r.Should().BeSameAs(cached);
                c.M<IKpiRepository>().Verify(x => x.GetDailyCountsAsync(It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
                return;
            }
            r.Granularity.Should().Be(d.ExpectedString("granularity"));
            r.Periods.Count.Should().Be((int)d.Expected.GetProperty("periods").GetInt64());
            var first = r.Periods[0];
            first.Signups.Should().Be(3);
            first.Transactions.Total.Should().Be(manual + 10);
            first.Transactions.BySource["manual"].ToString().Should().Be(d.ExpectedString("manualCell"));
            first.Subscriptions.PayingByPlan["pro"].ToString().Should().Be(d.ExpectedString("proCell"));
            first.Notifications.ConversionRate.Should().Be(0.5);
            r.FeatureUsers.Groups.Should().Be(4);
            c.M<ICacheService>().Verify(x => x.SetAsync(It.IsAny<string>(), r, TimeSpan.FromMinutes(10), It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            await AssertErrorAsync(act, d);
            c.M<IKpiRepository>().Verify(x => x.GetDailyCountsAsync(It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
