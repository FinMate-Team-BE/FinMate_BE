namespace FinMate.Infrastructure.Persistence;

/// <summary>
/// Việc phải chạy SAU khi transaction khoá dòng của <see cref="Repositories.TransactionRepository"/> commit (ultrareview PR #55, F4). Hiện chỉ dùng
/// cho việc chốt lại <c>daily_summaries</c>: chạy bên trong transaction thì một lệnh lỗi làm hỏng cả transaction (25P02) và rollback thao tác tiền.
/// Một hàng đợi cho mỗi <see cref="FinMateDbContext"/> (scoped). Chỉ người sở hữu transaction bật / chạy / bỏ nó; ngoài lúc đó việc chạy ngay.
/// </summary>
public sealed class AfterCommitQueue
{
    private readonly List<Func<CancellationToken, Task>> _pending = [];

    /// <summary>Đang ở trong một transaction khoá dòng: việc được hoãn tới sau commit.</summary>
    public bool IsArmed { get; private set; }

    public void Arm() => IsArmed = true;

    public void Enqueue(Func<CancellationToken, Task> work) => _pending.Add(work);

    /// <summary>Sau commit: chạy mọi việc đã hoãn, theo thứ tự. Mỗi việc tự nuốt lỗi của nó.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        IsArmed = false;
        var work = _pending.ToList();
        _pending.Clear();
        foreach (var item in work)
        {
            await item(ct);
        }
    }

    /// <summary>Rollback hoặc lỗi: bỏ mọi việc đã hoãn (lượt thử lại tự hoãn lại việc của nó).</summary>
    public void Discard()
    {
        IsArmed = false;
        _pending.Clear();
    }
}
