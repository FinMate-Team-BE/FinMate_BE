using System.Collections.Concurrent;
using FinMate.Application.Common.Interfaces;

namespace FinMate.Tests.Integration.Controllers;

/// <summary>Ghi lại mọi email (không chỉ email cuối mỗi địa chỉ); bật <see cref="Fail"/> để giả lập gửi lỗi.</summary>
public sealed class RecordingEmailSender : IEmailSender
{
    public ConcurrentQueue<(string To, string Subject, string Body)> Sent { get; } = new();

    public bool Fail { get; set; }

    public Task<bool> SendAsync(string toEmail, string subject, string body, CancellationToken ct = default)
    {
        if (Fail)
        {
            return Task.FromResult(false);
        }

        Sent.Enqueue((toEmail.ToLowerInvariant(), subject, body));
        return Task.FromResult(true);
    }

    public IReadOnlyList<(string To, string Subject, string Body)> To(string email)
        => Sent.Where(s => s.To == email.ToLowerInvariant()).ToList();
}
