using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Transactions.Commands;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Transactions;

public class ChatAnalyzeVoiceReportTests(ITestOutputHelper output)
{
    private const string Success = "Success";

    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function188", typeof(ChatAnalyzeVoiceReportTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task AnalyzeVoiceAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        Guid userId = Guid.Parse(d.InputString("userId"));
        byte[] audio = new byte[d.Input.GetProperty("audioBytes").GetInt32()];
        ChatParseResponse parsed = new("add_expense", null, null, null, 1, [], TotalAmount: 40_000, TotalMismatch: false, Skipped: []);
        Mock<IAIServiceClient> ai = new();
        ai.Setup(a => a.ParseChatAsync(It.IsAny<ChatParseRequest>(), It.IsAny<CancellationToken>())).ReturnsAsync(parsed);
        Mock<ISttServiceClient> stt = new();
        stt.Setup(s => s.IsConfigured).Returns(d.InputBool("sttConfigured"));
        stt.Setup(s => s.TranscribeAsync(It.IsAny<SttRequest>(), It.IsAny<CancellationToken>())).ReturnsAsync(new SttResponse(d.InputString("transcript"), 1000));
        ChatAnalyzeCommandHandler handler = new(ai.Object, stt.Object, new ChatCommandValidator());
        Func<Task<VoiceAnalyzeDto>> act = () => handler.AnalyzeVoiceAsync(userId, audio, "voice.m4a", d.InputString("contentType"));
        string outcome = d.ExpectedString("outcome");
        if (outcome == Success)
        {
            VoiceAnalyzeDto result = await act();
            result.Transcript.Should().Be(d.ExpectedString("transcript"));
            result.Parse.Should().BeSameAs(parsed);
            stt.Verify(s => s.TranscribeAsync(It.Is<SttRequest>(r => r.UserId == userId && r.Audio.Length == audio.Length && r.ContentType == d.ExpectedString("sttContentType")), It.IsAny<CancellationToken>()), Times.Once);
            ai.Verify(a => a.ParseChatAsync(It.Is<ChatParseRequest>(r => r.UserId == userId && r.Text == d.ExpectedString("transcript")), It.IsAny<CancellationToken>()), Times.Once);
            return;
        }
        if (outcome == nameof(AIServiceUnavailableException)) await act.Should().ThrowAsync<AIServiceUnavailableException>();
        else (await act.Should().ThrowAsync<BusinessRuleException>()).Which.ErrorCode.Should().Be(d.ExpectedString("errorCode"));
        stt.Verify(s => s.TranscribeAsync(It.IsAny<SttRequest>(), It.IsAny<CancellationToken>()), Times.Never);
        ai.Verify(a => a.ParseChatAsync(It.IsAny<ChatParseRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
