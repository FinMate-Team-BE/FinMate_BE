using System.Text.Json;
using FinMate.Application.Admin.FinanceCatalog;
using FinMate.Application.Common;
using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Admin;

public class FinanceCatalogAdminReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> UpdateCases => UnitReportCaseData.Ids("Function401", typeof(FinanceCatalogAdminReportTests).FullName!);
    public static IEnumerable<object[]> LinkCases => UnitReportCaseData.Ids("Function402", typeof(FinanceCatalogAdminReportTests).FullName!);
    public static IEnumerable<object[]> QuestionCases => UnitReportCaseData.Ids("Function403", typeof(FinanceCatalogAdminReportTests).FullName!);
    public static IEnumerable<object[]> TemplateCases => UnitReportCaseData.Ids("Function404", typeof(FinanceCatalogAdminReportTests).FullName!);
    public static IEnumerable<object[]> ThrowCases => UnitReportCaseData.Ids("Function405", typeof(FinanceCatalogAdminReportTests).FullName!);

    private static long? NLong(UnitReportCaseData d, string k)
    {
        var e = d.Input.GetProperty(k);
        return e.ValueKind == JsonValueKind.Number ? e.GetInt64() : null;
    }

    private static string? NStr(UnitReportCaseData d, string k)
    {
        var e = d.Input.GetProperty(k);
        return e.ValueKind != JsonValueKind.String || e.GetString() == "null" ? null : e.GetString();
    }

    private static JsonElement Json(string raw) => JsonDocument.Parse(raw).RootElement.Clone();

    private static string Param(string key, long value, long min, long max) =>
        $"{{\"key\":\"{key}\",\"label\":\"{key}\",\"type\":\"percent\",\"default\":{value},\"min\":{min},\"max\":{max},\"userEditable\":true}}";

    private static string ParamDefs(string kind) => kind switch
    {
        "thresholds" => $"[{Param("t1_pct", 70, 1, 98)},{Param("t2_pct", 90, 2, 99)}]",
        "t1Only" => $"[{Param("t1_pct", 70, 1, 98)}]",
        "notArray" => "{}",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    private static void AssertNoWrite(ReportServiceMocks c) =>
        c.M<IAuditLogService>().Verify(a => a.LogAsync(It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<string?>(), It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Never);

    private static void AssertAudit(ReportServiceMocks c, string evt) =>
        c.M<IAuditLogService>().Verify(a => a.LogAsync(evt, UserId, null, It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Once);

    [Theory, MemberData(nameof(UpdateCases))]
    public async Task UpdateMethod_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        var method = new FinanceMethod { Id = EntityId, Code = "rule_50_30_20", Name = "Quy tắc cũ", Version = 3, SortOrder = 1 };
        c.M<IFinanceMethodRepository>().Setup(r => r.GetMethodByIdAsync(EntityId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(d.InputBool("missing") ? null : method);
        c.M<IFinanceMethodRepository>().Setup(r => r.CountActiveUsersAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new Dictionary<Guid, int>());
        c.M<ICategoryRepository>().Setup(r => r.GetSystemListAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        var nameLength = NLong(d, "nameLength");
        var steps = NLong(d, "starterSteps");
        var role = NLong(d, "role");
        var sort = NLong(d, "sortOrder");
        var defs = NStr(d, "paramDefs");
        var request = new UpdateFinanceMethodRequest(
            NStr(d, "code"),
            nameLength is { } n ? new string('a', (int)n) : NStr(d, "name"),
            null,
            role is { } r ? (FinanceMethodRole)r : null,
            null,
            defs is null ? null : Json(ParamDefs(defs)),
            null, null,
            steps is { } s ? Json("[" + string.Join(",", Enumerable.Range(1, (int)s).Select(i => $"\"Step {i}\"")) + "]") : null,
            sort is { } o ? (int)o : null);

        var act = () => c.Create<AdminFinanceCatalogService>().UpdateMethodAsync(UserId, null, EntityId, request);

        if (d.ExpectedString("outcome") == "Success")
        {
            await act();
            var version = (int)d.Expected.GetProperty("version").GetInt64();
            method.Version.Should().Be(version);
            if (version == 4)
            {
                c.M<IFinanceMethodRepository>().Verify(m => m.UpdateMethodAsync(method, It.IsAny<CancellationToken>()), Times.Once);
                AssertAudit(c, AuditEvents.AdminFinanceMethodUpdated);
            }
            else
            {
                c.M<IFinanceMethodRepository>().Verify(m => m.UpdateMethodAsync(It.IsAny<FinanceMethod>(), It.IsAny<CancellationToken>()), Times.Never);
                AssertNoWrite(c);
            }
        }
        else
        {
            await AssertErrorAsync(act, d);
            c.M<IFinanceMethodRepository>().Verify(m => m.UpdateMethodAsync(It.IsAny<FinanceMethod>(), It.IsAny<CancellationToken>()), Times.Never);
            AssertNoWrite(c);
        }
    }

    private static string? Conditions(string kind) => kind switch
    {
        "null" => null,
        "excludes" => "{\"excludes\":[\"has_debt\"]}",
        "array" => "[]",
        "badSignal" => "{\"excludes\":[\"Bad Signal\"]}",
        "otherKey" => "{\"requires\":[\"has_debt\"]}",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    [Theory, MemberData(nameof(LinkCases))]
    public async Task ReplaceMethodTemplates_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        var repo = c.M<IFinanceMethodRepository>();
        repo.Setup(r => r.GetMethodByIdAsync(EntityId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(d.InputBool("missing") ? null : new FinanceMethod { Id = EntityId, Code = "rule_50_30_20" });
        var templates = new List<GoalTemplate>
        {
            new() { Id = Guid.NewGuid(), Code = "emergency_fund" },
            new() { Id = Guid.NewGuid(), Code = "pay_debt" },
        };
        repo.Setup(r => r.GetTemplatesAsync(true, It.IsAny<CancellationToken>())).ReturnsAsync(templates);
        List<MethodGoalTemplate>? saved = null;
        repo.Setup(r => r.ReplaceLinksAsync(EntityId, It.IsAny<IReadOnlyList<MethodGoalTemplate>>(), It.IsAny<CancellationToken>()))
            .Callback<Guid, IReadOnlyList<MethodGoalTemplate>, CancellationToken>((_, l, _) => saved = l.ToList());
        repo.Setup(r => r.GetLinksForMethodsAsync(It.IsAny<IEnumerable<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => saved ?? []);

        var links = new List<MethodTemplateLinkRequest>();
        var count = (int)d.Input.GetProperty("links").GetInt64();
        var cond = Conditions(d.InputString("conditions"));
        for (var i = 0; i < count; i++)
        {
            var code = i == 0 ? d.InputString("templateCode") : d.InputBool("duplicate") ? d.InputString("templateCode") : "pay_debt";
            links.Add(new MethodTemplateLinkRequest(code, cond is null ? null : Json(cond), i == 0 ? (int)d.Input.GetProperty("sortOrder").GetInt64() : i));
        }

        var act = () => c.Create<AdminFinanceCatalogService>().ReplaceMethodTemplatesAsync(UserId, null, EntityId, links);

        if (d.ExpectedString("outcome") == "Success")
        {
            var result = await act();
            result.Should().HaveCount((int)d.Expected.GetProperty("count").GetInt64());
            saved.Should().NotBeNull();
            AssertAudit(c, AuditEvents.AdminMethodGoalTemplatesReplaced);
        }
        else
        {
            await AssertErrorAsync(act, d);
            saved.Should().BeNull();
            AssertNoWrite(c);
        }
    }

    [Theory, MemberData(nameof(QuestionCases))]
    public async Task CreateQuestion_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        var code = d.InputString("code");
        c.M<ISurveyRepository>().Setup(r => r.GetQuestionsAsync(true, It.IsAny<CancellationToken>()))
            .ReturnsAsync(d.InputBool("codeTaken") ? [new SurveyQuestion { Id = Guid.NewGuid(), Code = code, SortOrder = 0 }] : []);
        c.M<ICategoryRepository>().Setup(r => r.GetSystemListAsync(false, It.IsAny<CancellationToken>()))
            .ReturnsAsync([new Category { Slug = "food" }]);
        SurveyQuestion? added = null;
        c.M<ISurveyRepository>().Setup(r => r.AddQuestionAsync(It.IsAny<SurveyQuestion>(), It.IsAny<IReadOnlyList<SurveyOption>>(), It.IsAny<CancellationToken>()))
            .Callback<SurveyQuestion, IReadOnlyList<SurveyOption>, CancellationToken>((q, _, _) => added = q);

        var share = NLong(d, "shareMin");
        var options = Enumerable.Range(1, (int)d.Input.GetProperty("options").GetInt64())
            .Select(i => new CreateSurveyOptionRequest(
                d.InputBool("duplicateOption") ? "A" : $"O{i}", $"Option {i}", Json("{\"saver\":2}"), i,
                share is { } m ? (int)m : null, null))
            .ToList();
        var showIf = NStr(d, "showIf");
        var request = new CreateSurveyQuestionRequest(
            code, d.InputString("groupCode"), new string('a', (int)d.Input.GetProperty("textLength").GetInt64()),
            showIf is null ? null : Json(showIf), (int)d.Input.GetProperty("sortOrder").GetInt64(), options,
            NStr(d, "answerType"), NStr(d, "categorySlug"), NStr(d, "planRole"));

        var act = () => c.Create<AdminFinanceCatalogService>().CreateQuestionAsync(UserId, null, request);

        if (d.ExpectedString("outcome") == "Success")
        {
            var dto = await act();
            added.Should().NotBeNull();
            added!.IsActive.Should().BeTrue();
            added.AnswerType.Should().Be(d.ExpectedString("answerType"));
            dto.Options.Should().HaveCount((int)d.Expected.GetProperty("optionCount").GetInt64());
            AssertAudit(c, AuditEvents.AdminSurveyQuestionCreated);
        }
        else
        {
            await AssertErrorAsync(act, d);
            added.Should().BeNull();
            AssertNoWrite(c);
        }
    }

    private static string DefaultParams(string kind) => kind switch
    {
        "integers" => "{\"target_months\":6,\"label\":\"x\"}",
        "empty" => "{}",
        "decimal" => "{\"target_months\":6.5}",
        "array" => "[]",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    [Theory, MemberData(nameof(TemplateCases))]
    public async Task CreateTemplate_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        var code = d.InputString("code");
        c.M<IFinanceMethodRepository>().Setup(r => r.GetTemplateByCodeAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(d.InputBool("codeTaken") ? new GoalTemplate { Code = code } : null);
        GoalTemplate? added = null;
        c.M<IFinanceMethodRepository>().Setup(r => r.AddTemplateAsync(It.IsAny<GoalTemplate>(), It.IsAny<CancellationToken>()))
            .Callback<GoalTemplate, CancellationToken>((t, _) => added = t);
        var request = new CreateGoalTemplateRequest(
            code, new string('a', (int)d.Input.GetProperty("nameLength").GetInt64()),
            new string('b', (int)d.Input.GetProperty("descriptionLength").GetInt64()), Json(DefaultParams(d.InputString("defaultParams"))));

        var act = () => c.Create<AdminFinanceCatalogService>().CreateTemplateAsync(UserId, null, request);

        if (d.ExpectedString("outcome") == "Success")
        {
            await act();
            added.Should().NotBeNull();
            added!.Code.Should().Be(code);
            added.IsActive.Should().BeTrue();
            AssertAudit(c, AuditEvents.AdminGoalTemplateCreated);
        }
        else
        {
            await AssertErrorAsync(act, d);
            added.Should().BeNull();
            AssertNoWrite(c);
        }
    }

    [Theory, MemberData(nameof(ThrowCases))]
    public void ThrowIfInvalid_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var v = new FinanceCatalogValidation();
        var failures = (int)d.Input.GetProperty("failures").GetInt64();
        for (var i = 0; i < failures; i++)
        {
            v.Add($"field{i}", "Invalid.");
        }

        var act = () => v.ThrowIfInvalid();

        if (d.ExpectedString("outcome") == "Success")
        {
            act.Should().NotThrow();
        }
        else
        {
            act.Should().Throw<FluentValidation.ValidationException>()
                .Which.Errors.Should().HaveCount((int)d.Expected.GetProperty("errorCount").GetInt64());
        }
    }
}
