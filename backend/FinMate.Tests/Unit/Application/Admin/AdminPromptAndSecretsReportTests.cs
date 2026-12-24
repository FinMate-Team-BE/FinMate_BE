using System.Text.Json;
using FinMate.Application.Admin.Commands;
using FinMate.Application.Common;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Admin;

public class AdminPromptAndSecretsReportTests(ITestOutputHelper output)
{
    private const string AiKey = "gemini_api_key";

    public static IEnumerable<object[]> PromptCases => UnitReportCaseData.Ids("Function386", typeof(AdminPromptAndSecretsReportTests).FullName!);
    public static IEnumerable<object[]> TestCases => UnitReportCaseData.Ids("Function387", typeof(AdminPromptAndSecretsReportTests).FullName!);
    public static IEnumerable<object[]> SetCases => UnitReportCaseData.Ids("Function388", typeof(AdminPromptAndSecretsReportTests).FullName!);
    public static IEnumerable<object[]> DeleteCases => UnitReportCaseData.Ids("Function389", typeof(AdminPromptAndSecretsReportTests).FullName!);

    private static JsonElement Json(string raw) => JsonDocument.Parse(raw).RootElement.Clone();
    private static string? Opt(string s) => s == "null" ? null : s;
    private static string KeyName(UnitReportCaseData d) => d.InputString("owner") == "backend" ? BackendSecrets.BrevoApiKey : AiKey;
    private static readonly SecretStatus Status = new(BackendSecrets.BrevoApiKey, "Brevo", "db", true, "abcd", Now);

    private static (ReportServiceMocks c, List<string> audits) Track()
    {
        var c = new ReportServiceMocks();
        var audits = new List<string>();
        c.M<IAuditLogService>().Setup(a => a.LogAsync(It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<string?>(), It.IsAny<object?>(), It.IsAny<CancellationToken>()))
            .Callback<string, Guid?, string?, object?, CancellationToken>((e, _, _, m, _) => audits.Add(e + " " + JsonSerializer.Serialize(m)))
            .Returns(Task.CompletedTask);
        return (c, audits);
    }

    private static void SetupAi(ReportServiceMocks c, string mode, string json = "{\"ok\":true}")
    {
        var setup = c.M<IAiRulesAdminClient>().Setup(x => x.SendAsync(It.IsAny<AiRulesRequest>(), It.IsAny<CancellationToken>()));
        if (mode == "rejected") setup.ThrowsAsync(new AiRuleException(422, "AI_RULE_INVALID", "bad"));
        else if (mode == "unavailable") setup.ThrowsAsync(new AIServiceUnavailableException("down"));
        else setup.ReturnsAsync(Json(json));
    }

    [Theory, MemberData(nameof(PromptCases))]
    public async Task CreatePrompt_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var (c, audits) = Track();
        var ai = d.InputString("aiResult");
        SetupAi(c, ai, ai switch
        {
            "activated" => "{\"prompt_version\":\"method-select-v2\",\"is_active\":true}",
            "inactive" => "{\"prompt_version\":\"method-select-v2\",\"is_active\":false}",
            _ => "{}",
        });
        var svc = new AdminMethodPromptService(c.M<IAiRulesAdminClient>().Object, c.M<IAuditLogService>().Object);

        var act = () => svc.CreateAsync(new AdminMethodPromptCreate(UserId, Json("{\"prompt_version\":\"method-select-v2\",\"instruction_text\":\"secret text\"}"), "10.0.0.1"));

        if (d.ExpectedString("outcome") == "Success")
        {
            await act();
            audits.Should().ContainSingle().Which.Should().Be(d.ExpectedString("audit"));
            c.M<IAiRulesAdminClient>().Verify(x => x.SendAsync(It.Is<AiRulesRequest>(r => r.Method == HttpMethod.Post && r.Area == AiRulesRequest.MethodPromptsArea && r.ActorId == UserId), It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            await AssertErrorAsync(act, d);
            audits.Should().BeEmpty();
        }
    }

    [Theory, MemberData(nameof(TestCases))]
    public async Task TestSecret_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var (c, audits) = Track();
        SetupAi(c, d.InputString("aiMode"), "{\"ok\":false,\"detail\":\"401\"}");
        c.M<ISecretTester>().Setup(t => t.TestAsync(BackendSecrets.BrevoApiKey, It.IsAny<CancellationToken>())).ReturnsAsync(new SecretTestResult(d.InputBool("testerOk"), "detail"));

        var act = () => c.Create<AdminSecretsService>().TestAsync(KeyName(d));

        if (d.ExpectedString("outcome") == "Success")
        {
            var json = await act();
            json!.Value.GetProperty("ok").GetBoolean().Should().Be(d.Expected.GetProperty("ok").GetBoolean());
            c.M<IAiRulesAdminClient>().Verify(x => x.SendAsync(It.IsAny<AiRulesRequest>(), It.IsAny<CancellationToken>()), d.Expected.GetProperty("aiCalled").GetBoolean() ? Times.Once() : Times.Never());
        }
        else
        {
            await AssertErrorAsync(act, d);
        }

        audits.Should().BeEmpty();
    }

    [Theory, MemberData(nameof(SetCases))]
    public async Task SetSecret_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var (c, audits) = Track();
        SetupAi(c, d.InputString("aiMode"));
        c.M<ISecretVault>().Setup(v => v.SaveAsync(BackendSecrets.BrevoApiKey, It.IsAny<string>(), UserId, It.IsAny<CancellationToken>())).ReturnsAsync(Status);
        var body = new Dictionary<string, string?>();
        if (Opt(d.InputString("value")) is { } value) body["value"] = value;
        if (Opt(d.InputString("reason")) is { } reason) body["reason"] = reason;

        var act = () => c.Create<AdminSecretsService>().SetAsync(UserId, "10.0.0.1", KeyName(d), JsonSerializer.SerializeToElement(body));

        if (d.ExpectedString("outcome") == "Success")
        {
            await act();
            c.M<ISecretVault>().Verify(v => v.SaveAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), d.Expected.GetProperty("savedInBackend").GetBoolean() ? Times.Once() : Times.Never());
            audits.Should().ContainSingle().Which.Should().Be(d.ExpectedString("audit"));
            audits[0].Should().NotContain("sk-");
        }
        else
        {
            await AssertErrorAsync(act, d);
            audits.Should().BeEmpty();
            c.M<ISecretVault>().Verify(v => v.SaveAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        }
    }

    [Theory, MemberData(nameof(DeleteCases))]
    public async Task DeleteSecret_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var (c, audits) = Track();
        SetupAi(c, d.InputString("aiMode"));
        c.M<ISecretVault>().Setup(v => v.DeleteAsync(BackendSecrets.BrevoApiKey, It.IsAny<CancellationToken>())).ReturnsAsync(Status with { Source = "env" });
        var reason = Opt(d.InputString("reason"));

        var act = () => c.Create<AdminSecretsService>().DeleteAsync(UserId, null, KeyName(d), reason);

        if (d.ExpectedString("outcome") == "Success")
        {
            await act();
            c.M<ISecretVault>().Verify(v => v.DeleteAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), d.InputString("owner") == "backend" ? Times.Once() : Times.Never());
            c.M<IAiRulesAdminClient>().Verify(x => x.SendAsync(It.Is<AiRulesRequest>(r => r.Method == HttpMethod.Delete && (reason == null ? r.Query == null : r.Query!["reason"] == reason)), It.IsAny<CancellationToken>()),
                d.InputString("owner") == "ai" ? Times.Once() : Times.Never());
            audits.Should().ContainSingle().Which.Should().Be(d.ExpectedString("audit"));
        }
        else
        {
            await AssertErrorAsync(act, d);
            audits.Should().BeEmpty();
        }
    }
}
