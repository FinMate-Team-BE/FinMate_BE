using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Subscriptions;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Subscriptions;

public class SubscriptionSettlementReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> IpnCases => UnitReportCaseData.Ids("Function360", typeof(SubscriptionSettlementReportTests).FullName!);
    public static IEnumerable<object[]> ReconcileCases => UnitReportCaseData.Ids("Function361", typeof(SubscriptionSettlementReportTests).FullName!);
    public static IEnumerable<object[]> ReminderCases => UnitReportCaseData.Ids("Function362", typeof(SubscriptionSettlementReportTests).FullName!);

    private static string? Opt(string s) => s == "null" ? null : s;

    private static SubscriptionSettlementService Build(ReportServiceMocks c)
        => new(c.M<ISubscriptionRepository>().Object, c.M<ISePayClient>().Object, c.M<ISecretVault>().Object, c.M<IPushNotificationService>().Object,
            c.M<IAuditLogService>().Object, c.M<ISystemConfigProvider>().Object, NullLogger<SubscriptionSettlementService>.Instance);

    [Theory, MemberData(nameof(IpnCases))]
    public async Task IsValidIpnKey_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        c.M<ISecretVault>().Setup(v => v.GetAsync(BackendSecrets.SepayIpnSecretKey, It.IsAny<CancellationToken>())).ReturnsAsync(Opt(d.InputString("storedKey")));

        var result = await Build(c).IsValidIpnKeyAsync(Opt(d.InputString("providedKey")));

        result.Should().Be(d.Expected.GetProperty("valid").GetBoolean());
    }

    [Theory, MemberData(nameof(ReconcileCases))]
    public async Task Reconcile_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        var count = (int)d.Input.GetProperty("orderCount").GetInt64();
        var remote = d.InputString("remote");
        var expiresAt = d.InputBool("expired") ? Now.AddMinutes(-1) : Now.AddHours(1);
        var orders = Enumerable.Range(1, count).Select(i => new SubscriptionOrder
        {
            Id = Guid.NewGuid(), InvoiceNumber = $"FM{i}", UserId = UserId, PlanName = "Pro", PlanCode = "pro", AmountCents = 99000,
            Status = remote == "paid" ? SubscriptionOrderStatus.Paid : SubscriptionOrderStatus.Pending, CreatedAt = Now.AddHours(-2), ExpiresAt = expiresAt,
        }).ToList();
        var repo = c.M<ISubscriptionRepository>();
        repo.Setup(r => r.ListOrdersDueForCheckAsync(Now, It.IsAny<DateTimeOffset>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(orders);
        foreach (var o in orders) repo.Setup(r => r.GetOrderByInvoiceAsync(o.InvoiceNumber, It.IsAny<CancellationToken>())).ReturnsAsync(o);
        repo.Setup(r => r.RecordPaymentAsync(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(PaymentOutcome.Granted);
        var sepay = c.M<ISePayClient>().Setup(s => s.GetOrderAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()));
        switch (remote)
        {
            case "unavailable": sepay.ThrowsAsync(new SePayUnavailableException()); break;
            case "captured": sepay.ReturnsAsync(new SePayOrderInfo(SePayOrderInfo.StatusCaptured, 99000, "VND", "T1")); break;
            case "mismatch": sepay.ReturnsAsync(new SePayOrderInfo(SePayOrderInfo.StatusCaptured, 1000, "VND", "T1")); break;
            default: sepay.ReturnsAsync(new SePayOrderInfo("PENDING", null, null, null)); break;
        }

        var settled = await Build(c).ReconcileAsync(Now);

        settled.Should().Be((int)d.Expected.GetProperty("settled").GetInt64());
        repo.Verify(r => r.SetNextCheckAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Exactly((int)d.Expected.GetProperty("rescheduled").GetInt64()));
        repo.Verify(r => r.MarkPendingAsync(It.IsAny<Guid>(), SubscriptionOrderStatus.Expired, It.IsAny<CancellationToken>()), Times.Exactly((int)d.Expected.GetProperty("expiredMarks").GetInt64()));
    }

    [Theory, MemberData(nameof(ReminderCases))]
    public async Task SendExpiryReminders_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks { Document = new SystemConfigDocument { Features = new FeatureSettings { Subscriptions = d.InputBool("enabled") } } };
        var earlier = Now.AddDays(-6);
        var periods = Enumerable.Range(0, (int)d.Input.GetProperty("periodCount").GetInt64()).Select(_ => new UserSubscriptionPeriod
        {
            Id = Guid.NewGuid(), UserId = UserId, PlanName = "Pro", EndsAt = Now.AddHours(d.Input.GetProperty("endsInHours").GetInt64()),
            Reminded7dAt = d.InputBool("alreadyReminded7d") ? earlier : null,
        }).ToList();
        c.M<ISubscriptionRepository>().Setup(r => r.ListExpiringWithoutRenewalAsync(Now, It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(periods);

        var sent = await Build(c).SendExpiryRemindersAsync(Now);

        sent.Should().Be((int)d.Expected.GetProperty("sent").GetInt64());
        c.M<IPushNotificationService>().Verify(p => p.NotifyAsync(UserId, It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IReadOnlyDictionary<string, string>?>(), It.IsAny<CancellationToken>()), Times.Exactly(sent));
        foreach (var p in periods)
        {
            p.Reminded7dAt.Should().Be(d.ExpectedString("reminded7d") switch { "earlier" => earlier, "null" => (DateTimeOffset?)null, _ => Now });
            (p.Reminded1dAt is not null).Should().Be(d.Expected.GetProperty("reminded1d").GetBoolean());
        }
    }
}
