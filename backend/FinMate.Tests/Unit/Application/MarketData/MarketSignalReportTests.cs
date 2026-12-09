using System.Text.Json;
using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.MarketData;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.MarketData;

public class MarketSignalReportTests(ITestOutputHelper output)
{
    private const string Article = "Từ ngày 11/10, giá điện bán lẻ bình quân tăng 4,80% so với trước. Giá xăng giữ nguyên.";
    private static readonly IReadOnlyCollection<string> Topics = ["electricity", "fuel", "other"];
    private static readonly Guid AdminId = Guid.Parse("33333333-3333-3333-3333-333333333333");

    public static IEnumerable<object[]> ValidateCases => UnitReportCaseData.Ids("Function283", typeof(MarketSignalReportTests).FullName!);

    public static IEnumerable<object[]> ProcessCases => UnitReportCaseData.Ids("Function284", typeof(MarketSignalReportTests).FullName!);

    public static IEnumerable<object[]> ApproveCases => UnitReportCaseData.Ids("Function285", typeof(MarketSignalReportTests).FullName!);

    private static string? Text(UnitReportCaseData d, string key)
    {
        var value = d.InputString(key);
        return value == "null" ? null : value;
    }

    private static MarketAiSignal Signal(UnitReportCaseData d)
    {
        var percent = d.Input.GetProperty("changePercent");
        return new MarketAiSignal(Text(d, "topic"), Text(d, "direction"), Text(d, "factStatus"),
            percent.ValueKind == JsonValueKind.Null ? null : percent.GetDecimal(), Text(d, "effectiveDate"), Text(d, "evidence"));
    }

    [Theory]
    [MemberData(nameof(ValidateCases))]
    public void Validate_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);

        var valid = MarketSignalValidator.Validate(Signal(d), Article, Topics);

        (valid is not null).Should().Be(d.Expected.GetProperty("valid").GetBoolean());
        if (valid is not null)
        {
            (valid.EffectiveDate?.ToString("yyyy-MM-dd") ?? "null").Should().Be(d.ExpectedString("effectiveDate"));
        }
    }

    [Theory]
    [MemberData(nameof(ProcessCases))]
    public async Task ProcessAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        var repository = new Mock<IMarketDataRepository>();
        repository.Setup(r => r.ListActualSignalSourcesAsync(It.IsAny<string>(), It.IsAny<MarketDirection>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<(string SourceUrl, DateTimeOffset SeenAt)>());
        var ai = new Mock<IMarketAiClient>();
        var status = Enum.Parse<MarketAiStatus>(d.InputString("aiStatus"));
        ai.Setup(a => a.ExtractAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DateTimeOffset?>(), It.IsAny<IReadOnlyList<MarketAiTopic>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MarketAiResult(status, status == MarketAiStatus.Ok ? [Signal(d)] : []));
        var document = new MarketDocument { Id = Guid.NewGuid(), Title = "Giá điện", AiFailures = (int)d.Input.GetProperty("priorFailures").GetInt64(), Status = MarketDocumentStatus.PendingAi };

        var result = await new MarketSignalProcessor(repository.Object, ai.Object).ProcessAsync(document, Article, new MarketDataSettings());

        result.ToString().Should().Be(d.ExpectedString("result"));
        document.Status.ToString().Should().Be(d.ExpectedString("documentStatus"));
        document.AiFailures.Should().Be((int)d.Expected.GetProperty("aiFailures").GetInt64());
        repository.Verify(r => r.AddSignal(It.IsAny<MarketSignal>()), Times.Exactly((int)d.Expected.GetProperty("signalsAdded").GetInt64()));
    }

    [Theory]
    [MemberData(nameof(ApproveCases))]
    public async Task ApproveAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        var id = Guid.NewGuid();
        var repository = new Mock<IMarketDataRepository>();
        var audit = new Mock<IAuditLogService>();
        var trigger = new Mock<IMarketAlertTrigger>();
        var state = d.InputString("eventState");
        repository.Setup(r => r.TryReviewEventAsync(id, MarketEventStatus.Approved, AdminId, It.IsAny<string?>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(state == "Pending");
        repository.Setup(r => r.GetEventAsync(id, It.IsAny<CancellationToken>())).ReturnsAsync(state == "Missing" ? null
            : new MarketEvent { Id = id, Topic = "electricity", Direction = MarketDirection.Up, Status = MarketEventStatus.Approved, FirstSeenAt = DateTimeOffset.UtcNow });
        repository.Setup(r => r.ListEventSignalsAsync(It.IsAny<string>(), It.IsAny<MarketDirection>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        var note = new string('n', (int)d.Input.GetProperty("noteLength").GetInt64());

        var act = () => new MarketEventService(repository.Object, audit.Object, trigger.Object).ApproveAsync(AdminId, "127.0.0.1", id, note);

        switch (d.ExpectedString("outcome"))
        {
            case "Success":
                (await act()).Status.Should().Be("approved");
                audit.Verify(a => a.LogAsync(It.IsAny<string>(), AdminId, "127.0.0.1", It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Once);
                trigger.Verify(t => t.Enqueue(), Times.Once);
                return;
            case "NotFoundException":
                await act.Should().ThrowAsync<NotFoundException>();
                break;
            case "ConflictException":
                (await act.Should().ThrowAsync<ConflictException>()).Which.ErrorCode.Should().Be("MARKET_EVENT_NOT_PENDING");
                break;
            default:
                (await act.Should().ThrowAsync<BusinessRuleException>()).Which.ErrorCode.Should().Be("MARKET_EVENT_NOTE_TOO_LONG");
                break;
        }

        trigger.Verify(t => t.Enqueue(), Times.Never);
    }
}
