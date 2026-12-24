using FinMate.Application.Common.Interfaces;
using FinMate.Application.Subscriptions;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Subscriptions;

public class SubscriptionServicesReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> ReserveCases => UnitReportCaseData.Ids("Function154", typeof(SubscriptionServicesReportTests).FullName!);
    public static IEnumerable<object[]> ReleaseCases => UnitReportCaseData.Ids("Function155", typeof(SubscriptionServicesReportTests).FullName!);
    public static IEnumerable<object[]> SettleCases => UnitReportCaseData.Ids("Function156", typeof(SubscriptionServicesReportTests).FullName!);
    public static IEnumerable<object[]> VoidCases => UnitReportCaseData.Ids("Function157", typeof(SubscriptionServicesReportTests).FullName!);

    [Theory, MemberData(nameof(ReserveCases))]
    public async Task Reserve_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output); var c = new ReportServiceMocks();
        c.Document = c.Document with { Features = c.Document.Features with { Subscriptions = d.InputBool("subscriptionsEnabled") } };
        c.M<ISubscriptionRepository>().Setup(r => r.ListCurrentAndUpcomingPeriodsAsync(UserId, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        var limit = (int?)d.InputNullableLong("monthlyLimit");
        c.M<ISubscriptionRepository>().Setup(r => r.GetDefaultFreePlanAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SubscriptionPlan {
            Features = [new SubscriptionPlanFeature { FeatureKey = "ai_chat", Enabled = d.InputBool("featureEnabled"), MonthlyLimit = limit }] });
        c.M<ISubscriptionRepository>().Setup(r => r.TryConsumeAsync(UserId, "ai_chat", It.IsAny<DateOnly>(), limit ?? int.MaxValue, It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("capacityAvailable"));
        var act = () => c.Create<SubscriptionEntitlementService>().ReserveAsync(UserId, "ai_chat");
        if (d.ExpectedString("outcome") != "Success") { await AssertErrorAsync(act, d); return; }
        var result = await act();
        if (!d.InputBool("subscriptionsEnabled")) { result.Should().BeNull(); return; }
        result!.UserId.Should().Be(UserId); result.FeatureKey.Should().Be("ai_chat");
        c.M<ISubscriptionRepository>().Verify(r => r.TryConsumeAsync(UserId, "ai_chat", result.Month, limit ?? int.MaxValue, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory, MemberData(nameof(ReleaseCases))]
    public async Task Release_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output); var c = new ReportServiceMocks();
        var month = DateOnly.Parse(d.InputString("month"));
        await c.Create<SubscriptionEntitlementService>().ReleaseAsync(new(UserId, d.InputString("feature"), month));
        c.M<ISubscriptionRepository>().Verify(r => r.ReleaseAsync(UserId, d.InputString("feature"), month, It.IsAny<CancellationToken>()), Times.Once);
    }

    private static (ReportServiceMocks C, SubscriptionOrder Order) Settlement(UnitReportCaseData d)
    {
        var c = new ReportServiceMocks();
        var order = new SubscriptionOrder { Id = EntityId, UserId = UserId, InvoiceNumber = "UT-INVOICE", AmountCents = 100_000,
            Status = Enum.Parse<SubscriptionOrderStatus>(d.InputString("status")) };
        c.M<ISubscriptionRepository>().Setup(r => r.GetOrderByInvoiceAsync("UT-INVOICE", It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("orderExists") ? order : null);
        return (c, order);
    }

    [Theory, MemberData(nameof(SettleCases))]
    public async Task Settle_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output); var (c, order) = Settlement(d);
        c.M<ISePayClient>().Setup(r => r.GetOrderAsync("UT-INVOICE", It.IsAny<CancellationToken>())).ReturnsAsync(new SePayOrderInfo(
            d.InputString("remoteStatus"), d.Input.GetProperty("remoteAmount").GetInt64(), d.InputString("currency"), "tx-1"));
        c.M<ISubscriptionRepository>().Setup(r => r.RecordPaymentAsync(EntityId, "tx-1", It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Enum.Parse<PaymentOutcome>(d.InputString("paymentOutcome")));
        var result = await c.Create<SubscriptionSettlementService>().SettleOrderAsync("UT-INVOICE");
        result.Should().Be(Enum.Parse<SettlementResult>(d.ExpectedString("result")));
        c.M<ISubscriptionRepository>().Verify(r => r.MarkNeedsReviewAsync(EntityId, SubscriptionSettlementService.ReasonAmountMismatch, It.IsAny<CancellationToken>()),
            Times.Exactly(d.Input.GetProperty("remoteAmount").GetInt64() != 100_000 || d.InputString("currency") != "VND" ? 1 : 0));
        c.M<ISubscriptionRepository>().Verify(r => r.RecordPaymentAsync(EntityId, "tx-1", It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()),
            Times.Exactly(d.Expected.GetProperty("recordPayment").GetBoolean() ? 1 : 0));
    }

    [Theory, MemberData(nameof(VoidCases))]
    public async Task Void_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output); var (c, _) = Settlement(d);
        c.M<ISubscriptionRepository>().Setup(r => r.ApplyVoidAsync(EntityId, "tx-1", It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Enum.Parse<VoidOutcome>(d.InputString("repositoryOutcome")));
        var result = await c.Create<SubscriptionSettlementService>().VoidOrderAsync("UT-INVOICE", "tx-1");
        result.Should().Be(d.Expected.GetProperty("result").GetBoolean());
        c.M<ISubscriptionRepository>().Verify(r => r.ApplyVoidAsync(EntityId, "tx-1", It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()),
            Times.Exactly(d.InputBool("orderExists") ? 1 : 0));
    }
}
