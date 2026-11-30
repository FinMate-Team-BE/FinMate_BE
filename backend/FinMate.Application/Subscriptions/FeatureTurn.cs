using FinMate.Application.Common.Exceptions;

namespace FinMate.Application.Subscriptions;

public enum FeatureTurnState
{
    /// <summary>Không đếm lượt: cờ <c>features.subscriptions</c> tắt, hoặc handler chạy ngoài filter (test dựng tay).</summary>
    Unmetered,

    /// <summary>Request đang giữ một lượt.</summary>
    Held,

    /// <summary>Đã hết lượt. Handler chỉ còn được trả lại giao dịch đã lưu; muốn gọi STT / AI thì 422 hết lượt.</summary>
    None,
}

/// <summary>
/// Lượt của một request (scoped), do <c>[RequireSubscriptionFeature]</c> giữ và handler chat / voice tiêu. Quy tắc duy nhất (Greptile PR #47): STT / AI chỉ
/// chạy khi request đang giữ một lượt. Handler gọi <see cref="Spend"/> NGAY trước STT / AI; filter gọi <see cref="ReleaseUnspentAsync"/> khi xong, nên lượt
/// được trả lại khi handler trả giao dịch đã lưu hoặc lỗi trước lúc gọi STT / AI (kể cả bị huỷ), và giữ lại khi STT / AI đã được gọi.
/// </summary>
public sealed class FeatureTurn
{
    private Func<Task>? _release;
    private int _released;

    public FeatureTurnState State { get; private set; } = FeatureTurnState.Unmetered;

    /// <summary>STT / AI đã (hoặc sắp) được gọi: lượt không còn được trả lại.</summary>
    public bool Spent { get; private set; }

    public void Hold(Func<Task> release)
    {
        _release = release;
        State = FeatureTurnState.Held;
    }

    public void MarkNone() => State = FeatureTurnState.None;

    /// <summary>Gọi ngay trước STT / AI. Không có lượt thì 422 hết lượt và STT / AI không chạy.</summary>
    public void Spend()
    {
        if (State == FeatureTurnState.None)
        {
            throw new BusinessRuleException(SubscriptionErrorCodes.LimitReached, "Bạn đã dùng hết lượt của chức năng này trong tháng.");
        }

        Spent = true;
    }

    /// <summary>Trả lại lượt nếu đang giữ và chưa tiêu. Nguyên tử, tối đa một lần dù được gọi bao nhiêu lần.</summary>
    public async Task ReleaseUnspentAsync()
    {
        if (State == FeatureTurnState.Held && !Spent && _release is { } release && Interlocked.Exchange(ref _released, 1) == 0)
        {
            await release();
        }
    }
}
