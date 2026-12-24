using System.Text.Json;
using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.ForecastConfig;
using FinMate.Application.Ops;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.ForecastConfig;

public class ForecastConfigLifecycleReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> SubmitCases => UnitReportCaseData.Ids("Function149", typeof(ForecastConfigLifecycleReportTests).FullName!);
    public static IEnumerable<object[]> ApproveCases => UnitReportCaseData.Ids("Function150", typeof(ForecastConfigLifecycleReportTests).FullName!);
    public static IEnumerable<object[]> RejectCases => UnitReportCaseData.Ids("Function151", typeof(ForecastConfigLifecycleReportTests).FullName!);
    public static IEnumerable<object[]> WithdrawCases => UnitReportCaseData.Ids("Function152", typeof(ForecastConfigLifecycleReportTests).FullName!);
    public static IEnumerable<object[]> CancelCases => UnitReportCaseData.Ids("Function153", typeof(ForecastConfigLifecycleReportTests).FullName!);

    private static (ReportServiceMocks C, SystemConfigVersion Row) Arrange(UnitReportCaseData d)
    {
        var c = new ReportServiceMocks(); var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var row = new SystemConfigVersion { Id = EntityId, Name = SystemConfigNames.App, Status = Enum.Parse<SystemConfigStatus>(d.InputString("status")),
            CreatedBy = d.InputBool("authorIsActor") ? UserId : OtherId, BaseVersion = 0, Note = "Tune forecast",
            Content = JsonSerializer.Serialize(ForecastConfigSections.Of(c.Document), json), SubmittedAt = Now };
        c.M<ISystemConfigRepository>().Setup(r => r.GetDraftAsync(SystemConfigNames.App, EntityId, It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("draftExists") ? row : null);
        c.M<ISystemConfigRepository>().Setup(r => r.TrySaveDraftChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        c.M<ISystemConfigRepository>().Setup(r => r.TryActivateDraftAsync(row, It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback(() => { row.Status = SystemConfigStatus.Active; row.Version = 1; row.Content = JsonSerializer.Serialize(c.Document, json); }).ReturnsAsync(true);
        c.M<IOpsAccessService>().Setup(r => r.RequireAsync(UserId, It.IsAny<OpsCapability>(), It.IsAny<CancellationToken>())).ReturnsAsync(new User { Id = UserId, Role = UserRole.OpsManager });
        if (d.InputBool("stale")) row.BaseVersion = 1;
        return (c, row);
    }

    private async Task Run(string id, Func<ForecastConfigDraftService, Task<ForecastConfigDraftDto>> call)
    {
        var d = UnitReportCaseData.Load(id); d.Record(output); var (c, row) = Arrange(d);
        var act = () => call(c.Create<ForecastConfigDraftService>());
        if (d.ExpectedString("outcome") != "Success") { await AssertErrorAsync(act, d); return; }
        var result = await act(); result.Status.Should().Be(d.ExpectedString("status"));
        row.Status.Should().Be(Enum.Parse<SystemConfigStatus>(d.ExpectedString("entityStatus")));
        if (row.Status == SystemConfigStatus.Active) c.M<ISystemConfigProvider>().Verify(r => r.Invalidate(), Times.Once);
        else c.M<ISystemConfigRepository>().Verify(r => r.TrySaveDraftChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory, MemberData(nameof(SubmitCases))]
    public Task Submit_ReportCase(string caseId) => Run(caseId, s => s.SubmitAsync(UserId, EntityId, null));
    [Theory, MemberData(nameof(ApproveCases))]
    public Task Approve_ReportCase(string caseId) => Run(caseId, s => s.ApproveAsync(UserId, EntityId, "Reviewed", null));
    [Theory, MemberData(nameof(RejectCases))]
    public Task Reject_ReportCase(string caseId) => Run(caseId, s => s.RejectAsync(UserId, EntityId, UnitReportCaseData.Load(caseId).InputNullableString("note"), null));
    [Theory, MemberData(nameof(WithdrawCases))]
    public Task Withdraw_ReportCase(string caseId) => Run(caseId, s => s.WithdrawAsync(UserId, EntityId, null));
    [Theory, MemberData(nameof(CancelCases))]
    public Task Cancel_ReportCase(string caseId) => Run(caseId, s => s.CancelAsync(UserId, EntityId, null));
}
