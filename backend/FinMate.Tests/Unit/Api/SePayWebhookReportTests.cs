using FinMate.API.Controllers;
using FinMate.Application.Subscriptions;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Api;

public class SePayWebhookReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function464", typeof(SePayWebhookReportTests).FullName!);

    private static string? Text(UnitReportCaseData d, string k) => d.InputString(k) is "null" ? null : d.InputString(k);

    [Theory, MemberData(nameof(Cases))]
    public async Task Ipn_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var settlement = new Mock<ISubscriptionSettlementService>();
        settlement.Setup(s => s.IsValidIpnKeyAsync("good-key", It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var controller = new SePayWebhookController(settlement.Object, NullLogger<SePayWebhookController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
        if (Text(d, "key") is { } key) controller.Request.Headers["X-Secret-Key"] = key;
        var body = d.InputString("body") == "none" ? null
            : new SePayIpnRequest(Text(d, "type"), new SePayIpnOrder(Text(d, "invoice")), new SePayIpnTransaction(Text(d, "transactionId")));

        var result = await controller.Ipn(body, CancellationToken.None);

        var action = d.ExpectedString("action");
        if (action == "unauthorized")
        {
            result.Should().BeOfType<UnauthorizedResult>();
        }
        else
        {
            result.Should().BeOfType<OkObjectResult>().Which.Value!.ToString().Should().Contain("success = True");
        }
        settlement.Verify(s => s.SettleOrderAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), action == "settle" ? Times.Once() : Times.Never());
        if (action == "settle") settlement.Verify(s => s.SettleOrderAsync(Text(d, "invoice")!, It.IsAny<CancellationToken>()));
        settlement.Verify(s => s.VoidOrderAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), action == "void" ? Times.Once() : Times.Never());
        if (action == "void") settlement.Verify(s => s.VoidOrderAsync(Text(d, "invoice")!, Text(d, "transactionId"), It.IsAny<CancellationToken>()));
    }
}
