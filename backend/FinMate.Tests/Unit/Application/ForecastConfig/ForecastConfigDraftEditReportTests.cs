using System.Text.Json;
using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common;
using FinMate.Application.Common.Exceptions;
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

public class ForecastConfigDraftEditReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> CreateCases => UnitReportCaseData.Ids("Function538", typeof(ForecastConfigDraftEditReportTests).FullName!);
    public static IEnumerable<object[]> UpdateCases => UnitReportCaseData.Ids("Function539", typeof(ForecastConfigDraftEditReportTests).FullName!);

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private static readonly ForecastConfigSections Defaults = ForecastConfigSections.Of(new SystemConfigDocument());

    private static JsonElement? Json(string? text) => text is null ? null : JsonDocument.Parse(text).RootElement;

    private static ReportServiceMocks Arrange(UnitReportCaseData d)
    {
        var c = new ReportServiceMocks();
        var access = c.M<IOpsAccessService>().Setup(r => r.RequireAsync(UserId, OpsCapability.DraftForecastConfig, It.IsAny<CancellationToken>()));
        if (d.InputBool("allowed")) access.ReturnsAsync(new User { Id = UserId, Role = UserRole.Staff });
        else access.ThrowsAsync(new ForbiddenException("no"));
        return c;
    }

    private static string Paths(ForecastConfigDraftDto dto) => string.Join(",", dto.Diff.Select(x => x.Path));

    [Theory, MemberData(nameof(CreateCases))]
    public async Task Create_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = Arrange(d);
        var fromVersion = d.InputNullableLong("fromVersion") is { } v ? (int)v : (int?)null;
        Guid? fromDraft = d.InputString("fromDraft") == "none" ? null : EntityId;
        var history = new SystemConfigVersion
        {
            Id = OtherId, Name = SystemConfigNames.App, Status = SystemConfigStatus.Archived, Version = 2,
            Content = JsonSerializer.Serialize(new SystemConfigDocument { Forecast = new ForecastSettings { LowBalanceHorizonDays = 21 } }, Web),
        };
        c.M<ISystemConfigRepository>().Setup(r => r.GetVersionAsync(SystemConfigNames.App, 2, It.IsAny<CancellationToken>())).ReturnsAsync(history);
        if (d.InputString("fromDraft") == "fresh")
        {
            c.M<ISystemConfigRepository>().Setup(r => r.GetDraftAsync(SystemConfigNames.App, EntityId, It.IsAny<CancellationToken>())).ReturnsAsync(new SystemConfigVersion
            {
                Id = EntityId, Name = SystemConfigNames.App, Status = SystemConfigStatus.Draft, BaseVersion = 0, CreatedBy = UserId, Content = Defaults.Serialize(),
            });
        }

        SystemConfigVersion? added = null;
        c.M<ISystemConfigRepository>().Setup(r => r.AddDraftAsync(It.IsAny<SystemConfigVersion>(), It.IsAny<CancellationToken>()))
            .Callback<SystemConfigVersion, CancellationToken>((row, _) => added = row);
        var command = new CreateForecastConfigDraft(Json(d.InputNullableString("changes")), fromDraft, fromVersion, d.InputNullableString("reason"));

        var act = () => c.Create<ForecastConfigDraftService>().CreateAsync(UserId, command, "127.0.0.1");

        if (d.ExpectedString("outcome") != "Success")
        {
            await AssertErrorAsync(act, d);
            added.Should().BeNull();
            return;
        }

        var dto = await act();
        dto.Status.Should().Be("draft");
        Paths(dto).Should().Be(d.ExpectedString("changedPaths"));
        added!.CreatedBy.Should().Be(UserId);
        added.Note.Should().Be(d.InputNullableString("reason")!.Trim());
        added.BaseVersion.Should().Be(0);
        c.M<IAuditLogService>().Verify(r => r.LogAsync(AuditEvents.OpsForecastConfigDraftCreated, UserId, "127.0.0.1", It.IsAny<object>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory, MemberData(nameof(UpdateCases))]
    public async Task Update_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = Arrange(d);
        var row = new SystemConfigVersion
        {
            Id = EntityId, Name = SystemConfigNames.App, Status = Enum.Parse<SystemConfigStatus>(d.InputString("status")), BaseVersion = 0,
            CreatedBy = d.InputBool("authorIsActor") ? UserId : OtherId, Note = "Old reason", Content = Defaults.Serialize(), CreatedAt = Now, UpdatedAt = Now,
        };
        c.M<ISystemConfigRepository>().Setup(r => r.GetDraftAsync(SystemConfigNames.App, EntityId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(d.InputBool("draftExists") ? row : null);
        c.M<ISystemConfigRepository>().Setup(r => r.TrySaveDraftChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        DateTimeOffset? expected = d.InputString("expectedUpdatedAt") switch { "same" => Now, "older" => Now.AddMinutes(-1), _ => null };
        var command = new UpdateForecastConfigDraft(Json(d.InputString("changes"))!.Value, d.InputNullableString("reason"), expected);

        var act = () => c.Create<ForecastConfigDraftService>().UpdateAsync(UserId, EntityId, command, "127.0.0.1");

        if (d.ExpectedString("outcome") != "Success")
        {
            await AssertErrorAsync(act, d);
            // The reason is checked after the new content is assigned to the tracked row, so only that case leaves the in-memory row changed; nothing is saved either way.
            if (d.ExpectedString("outcome") != "BusinessRuleException") row.Content.Should().Be(Defaults.Serialize());
            c.M<ISystemConfigRepository>().Verify(r => r.TrySaveDraftChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
            return;
        }

        var dto = await act();
        Paths(dto).Should().Be(d.ExpectedString("changedPaths"));
        row.Note.Should().Be(d.ExpectedString("note"));
        row.UpdatedAt.Should().BeAfter(Now);
        c.M<ISystemConfigRepository>().Verify(r => r.TrySaveDraftChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        c.M<IAuditLogService>().Verify(r => r.LogAsync(AuditEvents.OpsForecastConfigDraftUpdated, UserId, "127.0.0.1", It.IsAny<object>(), It.IsAny<CancellationToken>()), Times.Once);
    }
}
