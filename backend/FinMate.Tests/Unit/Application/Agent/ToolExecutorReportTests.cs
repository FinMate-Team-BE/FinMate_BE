using System.Text.Json;
using System.Text.Json.Nodes;
using FinMate.Application.Agent;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Xunit;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Agent;

public class ToolExecutorReportTests(ITestOutputHelper output)
{
    private sealed class CountingTool : IAgentTool
    {
        public int Runs { get; private set; }

        public ToolSpec Spec { get; } = new("forecast_goal", "Dự báo mục tiêu.", [new ToolArg("price_vnd", "int", true, 1_000, 1_000_000_000_000), new ToolArg("horizon_months", "int", true, 1, 600)]);

        public Task<ToolResult> RunAsync(ToolContext context, JsonElement args, CancellationToken ct = default)
        {
            Runs++;
            return Task.FromResult(ToolResult.Ok([]));
        }
    }

    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function265", typeof(ToolExecutorReportTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ExecuteAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        var args = new JsonObject();
        foreach (var name in new[] { "price_vnd", "horizon_months", "user_id" })
        {
            if (d.Input.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null)
            {
                args[name] = JsonNode.Parse(value.GetRawText());
            }
        }

        var tool = new CountingTool();
        var executor = new ToolExecutor(new ToolRegistry([tool]));

        var result = await executor.ExecuteAsync(new ToolContext(Guid.NewGuid(), DateTimeOffset.UtcNow), d.InputString("toolName"), JsonSerializer.SerializeToElement(args));

        result.Status.ToString().Should().Be(d.ExpectedString("status"));
        (result.Code ?? "").Should().Be(d.ExpectedString("code").Trim());
        tool.Runs.Should().Be(d.ExpectedString("status") == "Ok" ? 1 : 0);
    }
}
