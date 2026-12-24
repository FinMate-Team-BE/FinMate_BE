using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Common.Models;
using FinMate.Application.Transactions.Commands;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Transactions;

public class VoiceChatReplayReportTests(ITestOutputHelper output)
{
    private const string LeasePrefix = "client-request:voice:";

    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function192", typeof(VoiceChatReplayReportTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task HandleAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        Guid userId = Guid.Parse(d.InputString("userId"));
        Guid requestId = Guid.Parse(d.InputString("clientRequestId"));
        Transaction? saved = d.InputBool("alreadySaved") ? new Transaction
        {
            Id = Guid.NewGuid(), UserId = userId, Description = d.InputNullableString("savedDescription"), MerchantName = d.InputNullableString("savedMerchant"),
            AmountCents = 40_000, TransactionType = TransactionType.Debit, ClientRequestId = requestId,
        } : null;
        Mock<ITransactionRepository> transactions = new();
        transactions.Setup(t => t.GetByClientRequestIdAsync(userId, requestId, It.IsAny<CancellationToken>())).ReturnsAsync(saved);
        Mock<ICacheService> cache = new();
        cache.Setup(c => c.SetIfNotExistsAsync(It.IsAny<string>(), "1", It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("leaseFree"));
        Mock<ISttServiceClient> stt = new();
        stt.Setup(s => s.IsConfigured).Returns(true);
        stt.Setup(s => s.TranscribeAsync(It.IsAny<SttRequest>(), It.IsAny<CancellationToken>())).ReturnsAsync(new SttResponse("an pho 40k", 1000));
        ChatResultDto chatResult = new(ChatActions.Reply, "greet", "ok", null, null, null);
        Mock<IChatCommandHandler> chat = new();
        chat.Setup(c => c.HandleAsync(It.IsAny<ChatCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(chatResult);
        VoiceChatCommandHandler handler = new(stt.Object, chat.Object, new ClientRequestReplay(transactions.Object, cache.Object));
        Func<Task<VoiceChatResultDto>> act = () => handler.HandleAsync(new VoiceChatCommand(userId, [1, 2, 3], "voice.m4a", "audio/mp4", null, requestId));
        string outcome = d.ExpectedString("outcome");
        if (outcome == nameof(ConflictException))
        {
            await act.Should().ThrowAsync<ConflictException>();
            stt.Verify(s => s.TranscribeAsync(It.IsAny<SttRequest>(), It.IsAny<CancellationToken>()), Times.Never);
            return;
        }
        VoiceChatResultDto result = await act();
        result.Transcript.Should().Be(d.ExpectedString("transcript"));
        if (outcome == "Replayed")
        {
            result.Chat.Action.Should().Be(ChatActions.Saved);
            result.Chat.Intent.Should().Be(ClientRequestReplay.ReplayIntent);
            result.Chat.Transaction!.Id.Should().Be(saved!.Id);
            result.Chat.ReceivedAt.Should().NotBeNull().And.Be(result.Chat.RespondedAt);
            stt.Verify(s => s.TranscribeAsync(It.IsAny<SttRequest>(), It.IsAny<CancellationToken>()), Times.Never);
            chat.Verify(c => c.HandleAsync(It.IsAny<ChatCommand>(), It.IsAny<CancellationToken>()), Times.Never);
            return;
        }
        result.Chat.Should().BeSameAs(chatResult);
        chat.Verify(c => c.HandleAsync(It.Is<ChatCommand>(x => x.UserId == userId && x.Text == "an pho 40k" && x.ClientRequestId == requestId), It.IsAny<CancellationToken>()), Times.Once);
        cache.Verify(c => c.RemoveAsync(It.Is<string>(k => k.StartsWith(LeasePrefix)), It.IsAny<CancellationToken>()), Times.Once);
    }
}
