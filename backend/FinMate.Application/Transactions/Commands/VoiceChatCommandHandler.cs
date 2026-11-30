using FinMate.Application.Transactions;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Common.Models;

namespace FinMate.Application.Transactions.Commands;

public record VoiceChatCommand(Guid UserId, byte[] Audio, string FileName, string ContentType,
    Guid? FinancialAccountId, Guid? ClientRequestId);

/// <param name="Transcript">Chữ STT nghe được; client hiện lại cho người dùng kiểm tra.</param>
/// <param name="Chat">Kết quả y hệt gõ chữ vào chat (ghi, nháp nhiều khoản, hỏi tổng...).</param>
public record VoiceChatResultDto(string Transcript, ChatResultDto Chat);

public interface IVoiceChatCommandHandler
{
    Task<VoiceChatResultDto> HandleAsync(VoiceChatCommand command, CancellationToken ct = default);
}

/// <summary>
/// Giọng nói → chữ (stt-service) → đúng luồng chat có sẵn. Không có luật hiểu riêng cho voice: danh mục, nhiều khoản, ngày,
/// trùng lặp và xác nhận đều do <see cref="IChatCommandHandler"/> quyết như câu gõ tay. Audio không được lưu.
/// </summary>
public class VoiceChatCommandHandler(ISttServiceClient stt, IChatCommandHandler chat, ClientRequestReplay? replay = null, Subscriptions.FeatureTurn? turn = null) : IVoiceChatCommandHandler
{
    public const int MaxAudioBytes = 10 * 1024 * 1024;

    private static readonly HashSet<string> AudioTypes =
        ["audio/wav", "audio/x-wav", "audio/mpeg", "audio/mp4", "audio/aac", "audio/ogg", "audio/webm", "audio/flac"];

    private const string ReplayChannel = "voice";

    /// <summary>Review SePay G1/G4: gửi lại một <c>clientRequestId</c> đã có giao dịch thì trả giao dịch đó trước cả STT; song song cùng id chỉ một cái gọi STT.</summary>
    public async Task<VoiceChatResultDto> HandleAsync(VoiceChatCommand command, CancellationToken ct = default)
    {
        var type = ValidatedType(command.Audio, command.ContentType);
        if (replay is null || command.ClientRequestId is not { } requestId)
        {
            return await TranscribeAndChatAsync(command, type, ct);
        }

        var (saved, lease) = await replay.BeginAsync(ReplayChannel, command.UserId, requestId, ct);
        if (saved is not null)
        {
            var now = DateTimeOffset.UtcNow;
            return new VoiceChatResultDto(saved.Description ?? saved.MerchantName ?? string.Empty, ClientRequestReplay.Replayed(saved) with { ReceivedAt = now, RespondedAt = now });
        }

        await using (lease)
        {
            return await TranscribeAndChatAsync(command, type, ct);
        }
    }

    private async Task<VoiceChatResultDto> TranscribeAndChatAsync(VoiceChatCommand command, string type, CancellationToken ct)
    {
        if (!stt.IsConfigured) throw new AIServiceUnavailableException("STT service chưa được cấu hình (STT_SERVICE_URL).");

        // Chỉ gọi STT khi đang giữ một lượt (Greptile PR #47): hết lượt thì 422 ở đây; từ đây lượt không còn được trả lại.
        turn?.Spend();
        var heard = await stt.TranscribeAsync(new SttRequest(command.UserId, command.Audio, command.FileName, type), ct);
        var text = heard.Text.Trim();
        if (text.Length == 0)
        {
            throw new BusinessRuleException(TransactionErrorCodes.VoiceNoSpeech, "Không nghe rõ nội dung. Hãy ghi âm lại hoặc gõ tay.");
        }

        var result = await chat.HandleAsync(new ChatCommand(command.UserId, text, command.FinancialAccountId, command.ClientRequestId), ct);
        var voice = DraftInsights.Voice;
        if (result.Draft is not null || result.Drafts is not null)
        {
            result = result with
            {
                Draft = result.Draft is null ? null : result.Draft with { SourceDetail = voice },
                Drafts = result.Drafts?.Select(d => d with { SourceDetail = voice }).ToList(),
            };
        }
        return new VoiceChatResultDto(text, result);
    }

    /// <summary>Kiểu âm thanh đã chuẩn hóa; ném <see cref="TransactionErrorCodes.VoiceAudioInvalid"/> khi tệp rỗng, quá lớn hoặc sai định dạng.</summary>
    public static string ValidatedType(byte[] audio, string contentType)
    {
        var type = NormalizeType(contentType);
        if (audio.Length is 0 or > MaxAudioBytes || !AudioTypes.Contains(type))
        {
            throw new BusinessRuleException(TransactionErrorCodes.VoiceAudioInvalid,
                "Âm thanh phải có từ 1 byte đến 10 MiB và đúng định dạng (m4a, wav, mp3, ogg, webm, flac).");
        }

        return type;
    }

    // m4a của iOS/Android khai là audio/m4a hoặc audio/x-m4a, nhưng stt-service chỉ nhận audio/mp4 (cùng container).
    private static string NormalizeType(string type)
    {
        var t = type.Split(';', 2)[0].Trim().ToLowerInvariant();
        return t is "audio/m4a" or "audio/x-m4a" ? "audio/mp4" : t;
    }
}
