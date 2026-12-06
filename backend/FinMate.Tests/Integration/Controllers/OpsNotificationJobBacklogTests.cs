using System.Data.Common;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Ops;
using FinMate.Application.Support;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FinMate.Tests.Integration.Controllers;

/// <summary>
/// Review dev/tuan 2026-12-04: hai job <c>support-overdue</c> và <c>ops-approval-expiry</c> từng lấy 200 bản quá hạn CŨ NHẤT rồi lọc bản đã báo từng
/// bản một. Ca trễ còn mở và đề xuất hết hạn (vẫn Pending, hết hạn là suy ra) không bao giờ rời danh sách, nên khi tồn quá 200 bản đã báo thì bản mới
/// không bao giờ được báo, và mỗi lượt tốn tới 200 truy vấn. Nay truy vấn chỉ trả bản chưa báo.
/// </summary>
[Collection("Integration")]
public class OpsNotificationJobBacklogTests : IClassFixture<AuthApiFactory>
{
    private const int Backlog = 250;

    private readonly WebApplicationFactory<FinMate.API.Program> _factory;
    private readonly CommandCounter _counter = new();

    public OpsNotificationJobBacklogTests(AuthApiFactory factory)
    {
        _factory = factory.WithWebHostBuilder(b => b.ConfigureServices(s =>
            s.ConfigureDbContext<FinMateDbContext>(o => o.AddInterceptors(_counter))));
    }

    private async Task<User> UserAsync(FinMateDbContext db, UserRole role)
    {
        var now = DateTimeOffset.UtcNow;
        var user = new User { Id = Guid.NewGuid(), Email = $"{Guid.NewGuid():N}@finmate.local", DisplayName = "Người", Role = role, CreatedAt = now, UpdatedAt = now };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    [Fact]
    public async Task AnOverdueTicketBehindTwoHundredFiftyAlreadyReportedOnes_IsReported_AndAQuietRunIsOneQuery()
    {
        var now = DateTimeOffset.UtcNow;
        Guid fresh;
        Guid assigneeId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FinMateDbContext>();
            var customer = await UserAsync(db, UserRole.User);
            var assignee = await UserAsync(db, UserRole.Staff);
            assigneeId = assignee.Id;
            SupportTicket Ticket(DateTimeOffset due) => new()
            {
                Id = Guid.NewGuid(), RequesterUserId = customer.Id, AssigneeUserId = assignee.Id, Category = SupportTicketCategory.Account,
                Priority = SupportTicketPriority.P3, Status = SupportTicketStatus.InProgress, Subject = "Ca",
                FirstResponseDueAt = due, ResolveDueAt = now.AddDays(5), CreatedAt = due.AddHours(-1), UpdatedAt = due.AddHours(-1),
            };

            for (var i = 0; i < Backlog; i++)
            {
                // Hạn sớm hơn mọi ca khác của bộ test, để cách cũ ("200 cũ nhất") chắc chắn chọn đúng các ca này.
                var ticket = Ticket(now.AddYears(-5).AddMinutes(i));
                db.SupportTickets.Add(ticket);
                db.OpsNotificationMarks.Add(new OpsNotificationMark { Kind = OpsNotificationMarkKinds.TicketOverdue, EntityId = ticket.Id, MarkedAt = ticket.FirstResponseDueAt.AddMinutes(10) });
            }

            var newOne = Ticket(now.AddMinutes(-1));
            fresh = newOne.Id;
            db.SupportTickets.Add(newOne);
            await db.SaveChangesAsync();
        }

        await RunAsync(sp => sp.GetRequiredService<ISupportOverdueNotifier>().NotifyAsync(now));
        await RunAsync(sp => sp.GetRequiredService<ISupportOverdueNotifier>().NotifyAsync(now));   // các ca khác của bộ test cũng đã được báo

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FinMateDbContext>();
            (await db.OpsNotifications.CountAsync(n => n.Type == OpsNotificationType.TicketOverdue && n.RelatedEntityId == fresh && n.UserId == assigneeId))
                .Should().Be(1, "ca mới được báo đúng một lần dù đứng sau 250 ca đã báo");
        }

        var (sent, commands) = await RunAsync(sp => sp.GetRequiredService<ISupportOverdueNotifier>().NotifyAsync(now));
        sent.Should().Be(0);
        commands.Should().Be(1, "lượt không có gì mới chỉ chạy một truy vấn, không phụ thuộc số ca tồn");
    }

    [Fact]
    public async Task AnExpiredApprovalBehindTwoHundredFiftyAlreadyReportedOnes_IsReported_AndAQuietRunIsOneQuery()
    {
        var now = DateTimeOffset.UtcNow;
        Guid fresh;
        Guid proposerId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FinMateDbContext>();
            var proposer = await UserAsync(db, UserRole.Staff);
            proposerId = proposer.Id;
            OpsApprovalRequest Approval(DateTimeOffset expires) => new()
            {
                Id = Guid.NewGuid(), Type = OpsApprovalType.UnlockUser, TargetId = Guid.NewGuid(), Reason = "Thử", RequestedByUserId = proposer.Id,
                Status = OpsApprovalStatus.Pending, ExpiresAt = expires, CreatedAt = expires.AddDays(-7),
            };

            for (var i = 0; i < Backlog; i++)
            {
                var approval = Approval(now.AddYears(-5).AddMinutes(i));
                db.OpsApprovalRequests.Add(approval);
                db.OpsNotificationMarks.Add(new OpsNotificationMark { Kind = OpsNotificationMarkKinds.ApprovalExpired, EntityId = approval.Id, MarkedAt = approval.ExpiresAt.AddMinutes(10) });
            }

            var newOne = Approval(now.AddMinutes(-1));
            fresh = newOne.Id;
            db.OpsApprovalRequests.Add(newOne);
            await db.SaveChangesAsync();
        }

        await RunAsync(sp => sp.GetRequiredService<IOpsApprovalExpiryNotifier>().NotifyAsync(now));
        await RunAsync(sp => sp.GetRequiredService<IOpsApprovalExpiryNotifier>().NotifyAsync(now));

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FinMateDbContext>();
            (await db.OpsNotifications.CountAsync(n => n.Type == OpsNotificationType.ApprovalProblem && n.RelatedEntityId == fresh && n.UserId == proposerId))
                .Should().Be(1, "đề xuất mới được báo đúng một lần dù đứng sau 250 đề xuất đã báo");
        }

        var (sent, commands) = await RunAsync(sp => sp.GetRequiredService<IOpsApprovalExpiryNotifier>().NotifyAsync(now));
        sent.Should().Be(0);
        commands.Should().Be(1, "lượt không có gì mới chỉ chạy một truy vấn, không phụ thuộc số đề xuất tồn");
    }

    /// <summary>
    /// Dịch vụ chuông không thêm dòng khi người nhận còn thông báo trễ hạn chưa đọc của cùng ca. Nếu "đã báo" dựa vào hộp thư, ca vừa quá hạn giải quyết
    /// (sau khi đã báo trễ phản hồi đầu, chưa đọc) sẽ bị chọn lại ở mọi lượt. Dấu riêng thì lượt sau im lặng.
    /// </summary>
    [Fact]
    public async Task ATicketWhoseAssigneeHasAnUnreadOverdueNotification_IsNotPickedAgainEveryRun()
    {
        var now = DateTimeOffset.UtcNow;
        Guid ticketId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FinMateDbContext>();
            var customer = await UserAsync(db, UserRole.User);
            var assignee = await UserAsync(db, UserRole.Staff);
            var ticket = new SupportTicket
            {
                Id = Guid.NewGuid(), RequesterUserId = customer.Id, AssigneeUserId = assignee.Id, Category = SupportTicketCategory.Account,
                Priority = SupportTicketPriority.P3, Status = SupportTicketStatus.InProgress, Subject = "Ca",
                FirstResponseDueAt = now.AddHours(-3), ResolveDueAt = now.AddMinutes(-1), CreatedAt = now.AddHours(-4), UpdatedAt = now.AddHours(-4),
            };
            ticketId = ticket.Id;
            db.SupportTickets.Add(ticket);
            // Lần báo trễ phản hồi đầu hai giờ trước, người phụ trách chưa đọc.
            db.OpsNotifications.Add(new OpsNotification
            {
                Id = Guid.NewGuid(), UserId = assignee.Id, Type = OpsNotificationType.TicketOverdue, Title = "Ca hỗ trợ trễ hạn phản hồi đầu", Body = "x",
                RelatedEntityType = "SupportTicket", RelatedEntityId = ticket.Id, CreatedAt = now.AddHours(-2),
            });
            db.OpsNotificationMarks.Add(new OpsNotificationMark { Kind = OpsNotificationMarkKinds.TicketOverdue, EntityId = ticket.Id, MarkedAt = now.AddHours(-2) });
            await db.SaveChangesAsync();
        }

        await RunAsync(sp => sp.GetRequiredService<ISupportOverdueNotifier>().NotifyAsync(now));

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FinMateDbContext>();
            (await db.OpsNotificationMarks.SingleAsync(m => m.Kind == OpsNotificationMarkKinds.TicketOverdue && m.EntityId == ticketId)).MarkedAt
                .Should().BeOnOrAfter(now.AddMinutes(-1), "mốc hạn giải quyết đã được ghi là đã báo dù chuông gộp vào dòng chưa đọc");
        }

        var (sent, _) = await RunAsync(sp => sp.GetRequiredService<ISupportOverdueNotifier>().NotifyAsync(now));
        sent.Should().Be(0);
    }

    /// <summary>
    /// Review độc lập PR #61 (P2-4): người phụ trách đã bị khóa hoặc hạ quyền thì dịch vụ chuông bỏ qua họ (không còn là nhân sự hoạt động), nhưng job vẫn ghi dấu
    /// "đã báo", nên ca trễ không đến được ai. Nay ca đó được báo cho người điều phối như ca chưa giao.
    /// </summary>
    [Theory]
    [InlineData(true, UserRole.Staff)]
    [InlineData(false, UserRole.User)]
    public async Task AnOverdueTicketWhoseAssigneeWasLockedOrDemoted_GoesToTheDispatchers(bool locked, UserRole roleNow)
    {
        var now = DateTimeOffset.UtcNow;
        Guid ticketId;
        Guid assigneeId;
        Guid dispatcherId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FinMateDbContext>();
            var customer = await UserAsync(db, UserRole.User);
            var assignee = await UserAsync(db, roleNow);
            assignee.IsLocked = locked;
            assigneeId = assignee.Id;
            dispatcherId = (await UserAsync(db, UserRole.OpsManager)).Id;
            var ticket = new SupportTicket
            {
                Id = Guid.NewGuid(), RequesterUserId = customer.Id, AssigneeUserId = assignee.Id, Category = SupportTicketCategory.Account,
                Priority = SupportTicketPriority.P3, Status = SupportTicketStatus.InProgress, Subject = "Ca",
                FirstResponseDueAt = now.AddMinutes(-5), ResolveDueAt = now.AddDays(2), CreatedAt = now.AddHours(-1), UpdatedAt = now.AddHours(-1),
            };
            ticketId = ticket.Id;
            db.SupportTickets.Add(ticket);
            await db.SaveChangesAsync();
        }

        await RunAsync(sp => sp.GetRequiredService<ISupportOverdueNotifier>().NotifyAsync(now));

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FinMateDbContext>();
            var sentTo = await db.OpsNotifications.Where(n => n.Type == OpsNotificationType.TicketOverdue && n.RelatedEntityId == ticketId).Select(n => n.UserId).ToListAsync();
            sentTo.Should().Contain(dispatcherId, "người phụ trách không còn nhận được, nên người điều phối phải biết");
            sentTo.Should().NotContain(assigneeId);
            (await db.OpsNotificationMarks.AnyAsync(m => m.Kind == OpsNotificationMarkKinds.TicketOverdue && m.EntityId == ticketId)).Should().BeTrue();
        }
    }

    /// <summary>Review độc lập PR #61 (P2-6): hai lượt job chạy chồng cùng giành một ca: đúng một lượt được báo.</summary>
    [Fact]
    public async Task TwoOverlappingRunsClaimingTheSameTicket_OnlyOneWins()
    {
        var entity = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var due = now.AddMinutes(-5);

        async Task<bool> ClaimAsync()
        {
            using var scope = _factory.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<IOpsNotificationRepository>().TryMarkAsync(OpsNotificationMarkKinds.TicketOverdue, entity, due, now);
        }

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(ClaimAsync)));

        results.Count(r => r).Should().Be(1, "ON CONFLICT … WHERE marked_at < hạn: chỉ một lượt chèn hoặc cập nhật được dòng dấu");
        (await ClaimAsync()).Should().BeFalse("đã báo cho mốc này");
        using var check = _factory.Services.CreateScope();
        (await check.ServiceProvider.GetRequiredService<IOpsNotificationRepository>().TryMarkAsync(OpsNotificationMarkKinds.TicketOverdue, entity, now.AddMinutes(1), now.AddMinutes(2)))
            .Should().BeTrue("mốc mới (hạn giải quyết) sau dấu cũ thì được báo lần nữa");
    }

    private async Task<(int Sent, int Commands)> RunAsync(Func<IServiceProvider, Task<int>> run)
    {
        using var scope = _factory.Services.CreateScope();
        _counter.Start();
        try
        {
            var sent = await run(scope.ServiceProvider);
            return (sent, _counter.Count);
        }
        finally
        {
            _counter.Stop();
        }
    }

    /// <summary>Đếm lệnh SQL gửi đi trong lúc đang bật.</summary>
    private sealed class CommandCounter : DbCommandInterceptor
    {
        private int _count;
        private volatile bool _on;

        public int Count => _count;

        public void Start()
        {
            _count = 0;
            _on = true;
        }

        public void Stop() => _on = false;

        private void Hit()
        {
            if (_on)
            {
                Interlocked.Increment(ref _count);
            }
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Hit();
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
        {
            Hit();
            return base.ScalarExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Hit();
            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
}
