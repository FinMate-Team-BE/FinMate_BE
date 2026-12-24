using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Ops;
using FinMate.Application.Subscriptions;
using FinMate.Domain.Entities;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Subscriptions;

public class OpsSubscriptionPlanReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> CreateCases => UnitReportCaseData.Ids("Function356", typeof(OpsSubscriptionPlanReportTests).FullName!);
    public static IEnumerable<object[]> UpdateCases => UnitReportCaseData.Ids("Function357", typeof(OpsSubscriptionPlanReportTests).FullName!);

    private static long? Price(string s) => s == "null" ? null : long.Parse(s);
    private static string? Opt(string s) => s == "null" ? null : s;

    private static (ReportServiceMocks c, OpsSubscriptionService svc) Arrange(UnitReportCaseData d)
    {
        var c = new ReportServiceMocks();
        var access = c.M<IOpsAccessService>().Setup(r => r.RequireAsync(UserId, OpsCapability.ManageSubscriptionPlans, It.IsAny<CancellationToken>()));
        if (d.InputBool("allowed")) access.ReturnsAsync(new User { Id = UserId });
        else access.ThrowsAsync(new ForbiddenException("no"));
        var svc = new OpsSubscriptionService(c.M<IOpsAccessService>().Object, c.M<ISubscriptionRepository>().Object, c.M<IAuditLogService>().Object,
            new CreatePlanInputValidator(), new UpdatePlanInputValidator());
        return (c, svc);
    }

    [Theory, MemberData(nameof(CreateCases))]
    public async Task CreatePlan_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var (c, svc) = Arrange(d);
        c.M<ISubscriptionRepository>().Setup(r => r.PlanCodeExistsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("codeTaken"));
        var name = d.InputString("name");
        if (d.Input.TryGetProperty("nameLength", out var len)) name = new string('a', len.GetInt32());
        var input = new CreatePlanInput(d.InputString("code"), name, null, Price(d.InputString("monthly")), Price(d.InputString("yearly")));

        var act = () => svc.CreatePlanAsync(UserId, input, null);

        if (d.ExpectedString("outcome") == "Success")
        {
            var dto = await act();
            dto.Code.Should().Be(input.Code);
            dto.Name.Should().Be(d.ExpectedString("name"));
            dto.IsActive.Should().BeFalse();
            c.M<ISubscriptionRepository>().Verify(r => r.AddPlan(It.IsAny<SubscriptionPlan>()), Times.Once);
            c.M<ISubscriptionRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            await AssertErrorAsync(act, d);
            c.M<ISubscriptionRepository>().Verify(r => r.AddPlan(It.IsAny<SubscriptionPlan>()), Times.Never);
        }
    }

    [Theory, MemberData(nameof(UpdateCases))]
    public async Task UpdatePlan_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var (c, svc) = Arrange(d);
        var plan = d.InputBool("exists") ? new SubscriptionPlan
        {
            Id = EntityId, Code = "pro", Name = "Pro", IsDefaultFree = d.InputBool("isFree"), IsActive = d.InputBool("currentActive"),
            MonthlyPriceCents = Price(d.InputString("currentMonthly")), YearlyPriceCents = null,
            Features = d.InputBool("hasFeature") ? [new SubscriptionPlanFeature { PlanId = EntityId, FeatureKey = "chat", Enabled = true }] : [],
        } : null;
        c.M<ISubscriptionRepository>().Setup(r => r.GetPlanForUpdateAsync(EntityId, It.IsAny<CancellationToken>())).ReturnsAsync(plan);
        var active = d.InputString("isActive");
        var input = new UpdatePlanInput(Opt(d.InputString("name")), null, Price(d.InputString("monthly")), null,
            RemoveMonthlyPrice: d.InputBool("removeMonthly"), IsActive: active == "keep" ? null : bool.Parse(active));

        var act = () => svc.UpdatePlanAsync(UserId, EntityId, input, null);

        if (d.ExpectedString("outcome") == "Success")
        {
            var dto = await act();
            dto.Name.Should().Be(d.ExpectedString("name"));
            dto.IsActive.Should().Be(d.Expected.GetProperty("isActive").GetBoolean());
            Price(d.ExpectedString("monthly")).Should().Be(plan!.MonthlyPriceCents);
            c.M<ISubscriptionRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            await AssertErrorAsync(act, d);
            c.M<ISubscriptionRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
