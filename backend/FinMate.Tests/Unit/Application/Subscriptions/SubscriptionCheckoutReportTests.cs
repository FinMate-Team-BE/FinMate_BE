using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common;
using FinMate.Application.Common.Exceptions;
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

public class SubscriptionCheckoutReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> ExchangeCases => UnitReportCaseData.Ids("Function358", typeof(SubscriptionCheckoutReportTests).FullName!);
    public static IEnumerable<object[]> CheckoutCases => UnitReportCaseData.Ids("Function359", typeof(SubscriptionCheckoutReportTests).FullName!);

    private static long? Price(string s) => s == "null" ? null : long.Parse(s);

    private static (ReportServiceMocks c, SubscriptionCheckoutService svc) Arrange(UnitReportCaseData d, bool optionsComplete = true)
    {
        var c = new ReportServiceMocks { Document = new SystemConfigDocument { Features = new FeatureSettings { Subscriptions = d.InputBool("enabled") } } };
        User? user = d.InputString("user") switch
        {
            "active" => new User { Id = UserId },
            "locked" => new User { Id = UserId, IsLocked = true },
            "deleted" => new User { Id = UserId, DeletedAt = Now },
            _ => null,
        };
        c.M<IUserRepository>().Setup(r => r.GetByIdAsync(UserId, It.IsAny<CancellationToken>())).ReturnsAsync(user);
        var options = optionsComplete
            ? new SubscriptionOptions("M1", "https://pay.test/checkout", "https://api.test", "https://web.test/")
            : new SubscriptionOptions(null, "https://pay.test/checkout", "https://api.test", "https://web.test/");
        var svc = new SubscriptionCheckoutService(c.M<ISubscriptionRepository>().Object, c.M<IBillingWebSessionStore>().Object, c.M<IUserRepository>().Object,
            c.M<ISystemConfigProvider>().Object, c.M<ISecretVault>().Object, c.M<IAuditLogService>().Object, options);
        return (c, svc);
    }

    [Theory, MemberData(nameof(ExchangeCases))]
    public async Task ExchangeCode_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var (c, svc) = Arrange(d);
        c.M<IBillingWebSessionStore>().Setup(s => s.ConsumeHandoffAsync("code-1", It.IsAny<CancellationToken>())).ReturnsAsync(UserId);
        c.M<IBillingWebSessionStore>().Setup(s => s.IssueSessionAsync(UserId, It.IsAny<CancellationToken>())).ReturnsAsync("session-1");

        var act = () => svc.ExchangeCodeAsync(d.InputString("code"));

        if (d.ExpectedString("outcome") == "Success")
        {
            var dto = await act();
            dto.SessionToken.Should().Be(d.ExpectedString("sessionToken"));
            dto.ExpiresAt.Should().BeAfter(DateTimeOffset.UtcNow);
        }
        else
        {
            await AssertErrorAsync(act, d);
            c.M<IBillingWebSessionStore>().Verify(s => s.IssueSessionAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        }
    }

    [Theory, MemberData(nameof(CheckoutCases))]
    public async Task Checkout_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var (c, svc) = Arrange(d, d.InputBool("optionsComplete"));
        c.M<ISecretVault>().Setup(v => v.GetAsync(BackendSecrets.SepaySecretKey, It.IsAny<CancellationToken>())).ReturnsAsync(d.InputString("secret") == "null" ? null : d.InputString("secret"));
        c.M<ISubscriptionRepository>().Setup(r => r.CountPendingOrdersAsync(UserId, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync((int)d.Input.GetProperty("pendingOrders").GetInt64());
        var planState = d.InputString("plan");
        var plan = planState == "missing" ? null : new SubscriptionPlan
        {
            Id = EntityId, Code = "pro", Name = "Pro", IsActive = planState != "inactive", IsDefaultFree = planState == "free",
            MonthlyPriceCents = Price(d.InputString("monthlyPrice")), YearlyPriceCents = Price(d.InputString("yearlyPrice")),
        };
        c.M<ISubscriptionRepository>().Setup(r => r.GetPlanAsync(EntityId, It.IsAny<CancellationToken>())).ReturnsAsync(plan);
        var cycle = Enum.Parse<SubscriptionCycle>(d.InputString("cycle"));

        var act = () => svc.CheckoutAsync(UserId, EntityId, cycle);

        if (d.ExpectedString("outcome") == "Success")
        {
            var form = await act();
            form.AmountCents.Should().Be(d.Expected.GetProperty("amountCents").GetInt64());
            form.Fields["order_amount"].Should().Be(form.AmountCents.ToString());
            form.Fields["order_description"].Should().Be(d.ExpectedString("description"));
            form.Fields.Should().ContainKey(SePaySignature.FieldName);
            form.InvoiceNumber.Should().StartWith("FM");
            c.M<ISubscriptionRepository>().Verify(r => r.AddOrder(It.Is<SubscriptionOrder>(o => o.Status == SubscriptionOrderStatus.Pending && o.AmountCents == form.AmountCents)), Times.Once);
        }
        else
        {
            await AssertErrorAsync(act, d);
            c.M<ISubscriptionRepository>().Verify(r => r.AddOrder(It.IsAny<SubscriptionOrder>()), Times.Never);
        }
    }
}
