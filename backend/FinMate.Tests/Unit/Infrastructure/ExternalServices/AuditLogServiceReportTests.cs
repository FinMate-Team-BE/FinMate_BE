using System.Text.Json;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Infrastructure.ExternalServices;
using FinMate.Infrastructure.Persistence;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Infrastructure.ExternalServices;

public class AuditLogServiceReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function462", typeof(AuditLogServiceReportTests).FullName!);

    // Ghi nhận thay vì chạm DB: chỉ cần thấy dòng được thêm và lệnh lưu được gọi.
    private sealed class CapturingContext() : FinMateDbContext(new DbContextOptionsBuilder<FinMateDbContext>().UseNpgsql("Host=unused").Options)
    {
        public int Saves { get; private set; }
        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) { Saves++; return Task.FromResult(1); }
    }

    private static string? Text(UnitReportCaseData d, string k) => d.InputString(k) is "null" ? null : d.InputString(k);

    [Theory, MemberData(nameof(Cases))]
    public async Task Log_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        using var context = new CapturingContext();
        var user = Text(d, "userId") is { } u ? Guid.Parse(u) : (Guid?)null;
        object? metadata = d.InputString("metadata") switch
        {
            "enum" => new { PeriodType = BudgetPeriodType.Monthly, AmountCents = 1500L },
            "text" => new { Note = "Ăn trưa" },
            _ => null,
        };
        var before = DateTimeOffset.UtcNow;

        await new AuditLogService(context).LogAsync(d.InputString("eventType"), user, Text(d, "ip"), metadata);

        var log = context.ChangeTracker.Entries<AuditLog>().Single().Entity;
        log.EventType.Should().Be(d.InputString("eventType"));
        log.UserId.Should().Be(user);
        log.IpAddress.Should().Be(Text(d, "ip"));
        (log.Metadata is null ? "null" : System.Text.RegularExpressions.Regex.Unescape(log.Metadata)).Should().Be(d.ExpectedString("metadata"));
        log.CreatedAt.Should().BeOnOrAfter(before);
        context.Saves.Should().Be(1);
    }
}
