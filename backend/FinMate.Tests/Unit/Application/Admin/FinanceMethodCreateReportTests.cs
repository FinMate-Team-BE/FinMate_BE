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

public class FinanceMethodCreateReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function400", typeof(FinanceMethodCreateReportTests).FullName!);

    private static JsonElement Json(string raw) => JsonDocument.Parse(raw).RootElement.Clone();

    private static string Param(string key, long value, long min, long max) =>
        $"{{\"key\":\"{key}\",\"label\":\"{key}\",\"type\":\"percent\",\"default\":{value},\"min\":{min},\"max\":{max},\"userEditable\":true}}";

    private static string ParamDefs(string kind) => kind switch
    {
        "empty" => "[]",
        "thresholds" => $"[{Param("t1_pct", 70, 1, 98)},{Param("t2_pct", 90, 2, 99)}]",
        "t1Only" => $"[{Param("t1_pct", 70, 1, 98)}]",
        "t1AboveT2" => $"[{Param("t1_pct", 90, 1, 98)},{Param("t2_pct", 70, 2, 99)}]",
        "badRange" => $"[{Param("savings_pct", 50, 60, 80)}]",
        "duplicateKey" => $"[{Param("savings_pct", 20, 0, 50)},{Param("savings_pct", 20, 0, 50)}]",
        "notArray" => "{}",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    private static string Text(UnitReportCaseData d, string key, string fallback)
        => d.Input.TryGetProperty(key + "Length", out var len) ? new string('a', len.GetInt32()) : fallback;

    [Theory, MemberData(nameof(Cases))]
    public async Task CreateMethod_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        c.M<IFinanceMethodRepository>().Setup(r => r.GetMethodByCodeAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(d.InputBool("codeTaken") ? new FinanceMethod { Code = d.InputString("code") } : null);
        FinanceMethod? added = null;
        c.M<IFinanceMethodRepository>().Setup(r => r.AddMethodAsync(It.IsAny<FinanceMethod>(), It.IsAny<CancellationToken>())).Callback<FinanceMethod, CancellationToken>((m, _) => added = m);
        var steps = "[" + string.Join(",", Enumerable.Range(1, (int)d.Input.GetProperty("starterSteps").GetInt64()).Select(i => $"\"Bước {i}\"")) + "]";
        var layout = d.InputString("homeLayout");
        var request = new CreateFinanceMethodRequest(
            d.InputString("code"), Text(d, "name", " Quy tắc 50/30/20 "), Text(d, "summary", "Chia thu nhập thành ba phần."),
            (FinanceMethodRole)d.Input.GetProperty("role").GetInt32(), (GoalMode)d.Input.GetProperty("goalMode").GetInt32(),
            Json(ParamDefs(d.InputString("paramDefs"))), Json("{}"), Text(d, "whyText", "Dễ bắt đầu."), Json(steps), (int)d.Input.GetProperty("sortOrder").GetInt64(),
            layout == "null" ? null : Json(layout));

        var act = () => c.Create<AdminFinanceCatalogService>().CreateMethodAsync(UserId, null, request);

        if (d.ExpectedString("outcome") == "Success")
        {
            var dto = await act();
            added.Should().NotBeNull();
            added!.IsActive.Should().BeTrue();
            added.Version.Should().Be(1);
            added.Name.Should().Be(d.ExpectedString("name"));
            added.Allocation.Should().Be("[]");
            added.HomeLayout.Should().Be(FinanceHomeBlocks.DefaultLayout);
            c.M<IAuditLogService>().Verify(a => a.LogAsync(AuditEvents.AdminFinanceMethodCreated, UserId, null, It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            await AssertErrorAsync(act, d);
            added.Should().BeNull();
            c.M<IAuditLogService>().Verify(a => a.LogAsync(It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<string?>(), It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
