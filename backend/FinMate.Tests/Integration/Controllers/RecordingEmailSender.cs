using System.Collections.Concurrent;
using FinMate.Application.Common.Interfaces;

namespace FinMate.Tests.Integration.Controllers;

/// <summary>Ghi lại mọi email (không chỉ email cuối mỗi địa chỉ); bật <see cref="Fail"/> để giả lập gửi lỗi.</summary>
public sealed class RecordingEmailSender : IEmailSender
{
    public ConcurrentQueue<(string To, string Subject, string Body)> Sent { get; } = new();

    public bool Fail { get; set; }

    /// <summary>Các địa chỉ luôn gửi lỗi (giả lập hộp thư hỏng vĩnh viễn).</summary>
    public HashSet<string> FailFor { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Giả lập worker bị dừng giữa lượt: lần gửi kế tiếp ném <see cref="OperationCanceledException"/> (không bị nuốt như lỗi gửi thường).</summary>
    public bool StopOnNextSend { get; set; }

    public Task<bool> SendAsync(string toEmail, string subject, string body, CancellationToken ct = default)
    {
        if (StopOnNextSend)
        {
            StopOnNextSend = false;
            throw new OperationCanceledException("worker stopped");
        }

        if (Fail || FailFor.Contains(toEmail))
        {
            return Task.FromResult(false);
        }

        Sent.Enqueue((toEmail.ToLowerInvariant(), subject, body));
        return Task.FromResult(true);
    }

    public IReadOnlyList<(string To, string Subject, string Body)> To(string email)
        => Sent.Where(s => s.To == email.ToLowerInvariant()).ToList();
}
