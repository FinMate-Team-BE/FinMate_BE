using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Support;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Support;

public class SupportTicketCustomerReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> CreateCases => UnitReportCaseData.Ids("Function428", typeof(SupportTicketCustomerReportTests).FullName!);
    public static IEnumerable<object[]> ReplyCases => UnitReportCaseData.Ids("Function429", typeof(SupportTicketCustomerReportTests).FullName!);
    public static IEnumerable<object[]> AttachCases => UnitReportCaseData.Ids("Function430", typeof(SupportTicketCustomerReportTests).FullName!);
    public static IEnumerable<object[]> CloseCases => UnitReportCaseData.Ids("Function431", typeof(SupportTicketCustomerReportTests).FullName!);

    private static readonly Guid TicketId = Guid.Parse("55555555-5555-5555-5555-555555555555");
    private static readonly Guid MessageId = Guid.Parse("66666666-6666-6666-6666-666666666666");

    private static (ReportServiceMocks C, SupportTicket? Ticket) Mocks(UnitReportCaseData d)
    {
        var c = new ReportServiceMocks { Document = new SystemConfigDocument { Features = new FeatureSettings { Support = d.InputBool("supportOn") } } };
        SupportTicket? ticket = null;
        if (d.Input.TryGetProperty("status", out var s) && s.GetString() != "missing")
        {
            ticket = new SupportTicket
            {
                Id = TicketId, RequesterUserId = UserId, Status = Enum.Parse<SupportTicketStatus>(s.GetString()!),
                AssigneeUserId = d.Input.TryGetProperty("assigned", out var a) && a.GetBoolean() ? OtherId : null,
                ResolvedAt = s.GetString() == "Resolved" ? Now : null,
            };
        }

        c.M<ISupportRepository>().Setup(r => r.GetForRequesterAsync(TicketId, UserId, It.IsAny<CancellationToken>())).ReturnsAsync(ticket);
        c.M<ISupportRepository>().Setup(r => r.ListMessagesAsync(It.IsAny<Guid>(), false, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        c.M<ISupportRepository>().Setup(r => r.ListAttachmentsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        return (c, ticket);
    }

    private static string? Text(UnitReportCaseData d, string key)
    {
        var len = (int)d.Input.GetProperty(key + "Length").GetInt64();
        return len < 0 ? null : " " + new string('t', len) + " ";
    }

    [Theory, MemberData(nameof(CreateCases))]
    public async Task Create_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var (c, _) = Mocks(d);
        c.M<ISupportRepository>().Setup(r => r.CountOpenForRequesterAsync(UserId, It.IsAny<CancellationToken>())).ReturnsAsync((int)d.Input.GetProperty("openTickets").GetInt64());
        SupportTicket? added = null;
        SupportTicketMessage? message = null;
        c.M<ISupportRepository>().Setup(r => r.AddTicket(It.IsAny<SupportTicket>())).Callback<SupportTicket>(t => added = t);
        c.M<ISupportRepository>().Setup(r => r.AddMessage(It.IsAny<SupportTicketMessage>())).Callback<SupportTicketMessage>(m => message = m);

        var act = () => c.Create<SupportTicketService>().CreateAsync(UserId, (SupportTicketCategory)d.Input.GetProperty("category").GetInt64(), Text(d, "subject"), Text(d, "body"));

        if (d.ExpectedString("outcome") == "Success")
        {
            await act();
            added!.Status.Should().Be(SupportTicketStatus.New);
            added.Priority.ToString().Should().Be(d.ExpectedString("priority"));
            added.FirstResponseDueAt.Should().BeAfter(added.CreatedAt);
            message!.Kind.Should().Be(SupportMessageKind.Customer);
            c.M<ISupportRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            await AssertErrorAsync(act, d);
            added.Should().BeNull();
        }
    }

    [Theory, MemberData(nameof(ReplyCases))]
    public async Task Reply_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var (c, ticket) = Mocks(d);
        SupportTicketMessage? message = null;
        c.M<ISupportRepository>().Setup(r => r.AddMessage(It.IsAny<SupportTicketMessage>())).Callback<SupportTicketMessage>(m => message = m);

        var act = () => c.Create<SupportTicketService>().ReplyAsync(UserId, TicketId, Text(d, "body"));

        if (d.ExpectedString("outcome") == "Success")
        {
            await act();
            message!.Kind.Should().Be(SupportMessageKind.Customer);
            ticket!.Status.ToString().Should().Be(d.ExpectedString("status"));
            if (ticket.Status != SupportTicketStatus.Resolved) { ticket.ResolvedAt.Should().BeNull(); }
            c.M<ISupportRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            await AssertErrorAsync(act, d);
            message.Should().BeNull();
        }
    }

    private static byte[] Image(string kind, long size) => kind switch
    {
        "png" => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. new byte[Math.Max(0, size - 8)]],
        "pdf" => [.. "%PDF-1.7"u8, .. new byte[Math.Max(0, size - 8)]],
        _ => [],
    };

    [Theory, MemberData(nameof(AttachCases))]
    public async Task AddAttachment_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var (c, _) = Mocks(d);
        var msg = d.InputString("message");
        c.M<ISupportRepository>().Setup(r => r.GetMessageAsync(TicketId, MessageId, It.IsAny<CancellationToken>())).ReturnsAsync(msg switch
        {
            "own" => new SupportTicketMessage { Id = MessageId, TicketId = TicketId, AuthorUserId = UserId, Kind = SupportMessageKind.Customer },
            "staff" => new SupportTicketMessage { Id = MessageId, TicketId = TicketId, AuthorUserId = OtherId, Kind = SupportMessageKind.Staff },
            _ => null,
        });
        c.M<IAttachmentProtector>().SetupGet(p => p.Available).Returns(d.InputBool("protectorAvailable"));
        c.M<IAttachmentProtector>().Setup(p => p.Protect(It.IsAny<Guid>(), It.IsAny<byte[]>())).Returns(([1, 2, 3], [9]));
        c.M<ISupportRepository>().Setup(r => r.CountAttachmentsAsync(MessageId, It.IsAny<CancellationToken>())).ReturnsAsync((int)d.Input.GetProperty("existing").GetInt64());
        SupportTicketAttachment? added = null;
        c.M<ISupportRepository>().Setup(r => r.AddAttachment(It.IsAny<SupportTicketAttachment>())).Callback<SupportTicketAttachment>(a => added = a);
        var content = Image(d.InputString("kind"), d.Input.GetProperty("size").GetInt64());

        var act = () => c.Create<SupportTicketService>().AddAttachmentAsync(UserId, TicketId, MessageId, content);

        if (d.ExpectedString("outcome") == "Success")
        {
            var dto = await act();
            dto.ContentType.Should().Be("image/png");
            dto.SizeBytes.Should().Be(content.Length);
            added!.Data.Should().Equal(1, 2, 3);
        }
        else
        {
            await AssertErrorAsync(act, d);
            added.Should().BeNull();
        }
    }

    [Theory, MemberData(nameof(CloseCases))]
    public async Task Close_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var (c, ticket) = Mocks(d);

        var act = () => c.Create<SupportTicketService>().CloseAsync(UserId, TicketId);

        if (d.ExpectedString("outcome") == "Success")
        {
            await act();
            c.M<ISupportRepository>().Verify(r => r.CloseTicketAsync(ticket!, It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()),
                d.Expected.GetProperty("closed").GetBoolean() ? Times.Once() : Times.Never());
        }
        else
        {
            await AssertErrorAsync(act, d);
            c.M<ISupportRepository>().Verify(r => r.CloseTicketAsync(It.IsAny<SupportTicket>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
