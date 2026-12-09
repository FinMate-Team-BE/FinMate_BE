using FinMate.Application.Agent;
using FinMate.Application.Auth.Commands;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Support;
using FluentAssertions;
using Moq;
using Xunit;

namespace FinMate.Tests.Unit.Application.Agent;

/// <summary>Trợ lý ticket chỉ gợi ý: ghi chú nội bộ không bao giờ đến mô hình, nội dung bị cắt theo hợp đồng, LLM sập thì nhân sự vẫn làm việc bình thường,
/// và nội dung của khách chỉ đến mô hình khi khách đang đồng ý xử lý bằng AI.</summary>
public class TicketAssistServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 7, 9, 0, 0, TimeSpan.FromHours(7));
    private static readonly Guid Actor = Guid.NewGuid();
    private static readonly Guid TicketId = Guid.NewGuid();
    private static readonly Guid Requester = Guid.NewGuid();

    private static OpsMessageDto Msg(string kind, string body, int minute)
        => new(Guid.NewGuid(), kind, null, null, body, Now.AddMinutes(minute), []);

    private static OpsTicketDetailDto Detail(string subject, params OpsMessageDto[] messages)
        => new(new OpsTicketDto(TicketId, Requester, null, null, null, null, "billing", "normal", "open", subject, Now, Now, null, false, false, null, Now, Now, null, null), messages);

    private static (TicketAssistService Service, Mock<IAgentAiClient> Ai) Make(OpsTicketDetailDto detail, bool consented = true)
    {
        var (service, ai, _) = MakeWithConsent(detail, consented);
        return (service, ai);
    }

    private static (TicketAssistService Service, Mock<IAgentAiClient> Ai, Mock<IAiConsentReader> Consent) MakeWithConsent(OpsTicketDetailDto detail, bool consented = true)
    {
        var tickets = new Mock<IOpsTicketService>();
        tickets.Setup(t => t.GetAsync(Actor, TicketId, It.IsAny<CancellationToken>())).ReturnsAsync(detail);
        var ai = new Mock<IAgentAiClient>();
        var consent = new Mock<IAiConsentReader>();
        consent.Setup(c => c.HasAiConsentAsync(Requester, It.IsAny<CancellationToken>())).ReturnsAsync(consented);
        return (new TicketAssistService(tickets.Object, ai.Object, consent.Object), ai, consent);
    }

    private static void AnswersOk(Mock<IAgentAiClient> ai)
        => ai.Setup(a => a.TicketAssistAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IReadOnlyList<TicketAssistMessage>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TicketAssistResult("tóm tắt", "nháp", true, null));

    [Fact]
    public async Task internal_notes_are_never_sent_and_staff_messages_become_the_staff_role()
    {
        var (service, ai) = Make(Detail("Trừ tiền sai",
            Msg("Customer", "Tôi bị trừ hai lần", 0), Msg("InternalNote", "khách này hay khiếu nại", 1), Msg("Staff", "Chúng tôi đang kiểm tra", 2), Msg("Customer", "Bao giờ xong?", 3)));
        IReadOnlyList<TicketAssistMessage>? sent = null;
        string? sentBody = null;
        ai.Setup(a => a.TicketAssistAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IReadOnlyList<TicketAssistMessage>>(), It.IsAny<CancellationToken>()))
            .Callback<string, string, IReadOnlyList<TicketAssistMessage>, CancellationToken>((_, b, h, _) => { sentBody = b; sent = h; })
            .ReturnsAsync(new TicketAssistResult("Khách bị trừ hai lần", "Xin lỗi, đang xử lý", true, null));

        var dto = await service.AssistAsync(Actor, TicketId);

        dto.Should().Be(new TicketAssistDto(true, "Khách bị trừ hai lần", "Xin lỗi, đang xử lý", true));
        sentBody.Should().Be("Tôi bị trừ hai lần");
        sent!.Select(m => (m.Role, m.Text)).Should().Equal(("staff", "Chúng tôi đang kiểm tra"), ("user", "Bao giờ xong?"));
    }

    [Fact]
    public async Task long_text_is_clipped_to_the_contract_limits()
    {
        var (service, ai) = Make(Detail(new string('s', 500), Msg("Customer", new string('x', 5000), 0)));
        string? subject = null;
        string? body = null;
        ai.Setup(a => a.TicketAssistAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IReadOnlyList<TicketAssistMessage>>(), It.IsAny<CancellationToken>()))
            .Callback<string, string, IReadOnlyList<TicketAssistMessage>, CancellationToken>((s, b, _, _) => { subject = s; body = b; })
            .ReturnsAsync(new TicketAssistResult("ok", null, true, null));

        await service.AssistAsync(Actor, TicketId);

        subject!.Length.Should().Be(120);
        body!.Length.Should().Be(2000);
    }

    [Fact]
    public async Task an_unavailable_ai_service_answers_available_false_instead_of_failing()
    {
        var (service, ai) = Make(Detail("x", Msg("Customer", "hi", 0)));
        ai.Setup(a => a.TicketAssistAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IReadOnlyList<TicketAssistMessage>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new AIServiceUnavailableException("down"));

        (await service.AssistAsync(Actor, TicketId)).Should().Be(new TicketAssistDto(false, null, null, false, TicketAssistUnavailableReasons.AiUnavailable));
    }

    [Fact]
    public async Task no_answer_from_the_ai_service_is_reported_as_ai_unavailable()
    {
        var (service, ai) = Make(Detail("x", Msg("Customer", "hi", 0)));
        ai.Setup(a => a.TicketAssistAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IReadOnlyList<TicketAssistMessage>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((TicketAssistResult?)null);

        (await service.AssistAsync(Actor, TicketId)).Should().Be(new TicketAssistDto(false, null, null, false, TicketAssistUnavailableReasons.AiUnavailable));
    }

    [Fact]
    public async Task a_customer_without_ai_consent_never_has_their_ticket_sent_to_the_model()
    {
        var (service, ai, consent) = MakeWithConsent(Detail("Trừ tiền sai", Msg("Customer", "Số tài khoản của tôi là 0123456789", 0)), consented: false);

        var dto = await service.AssistAsync(Actor, TicketId);

        dto.Should().Be(new TicketAssistDto(false, null, null, false, TicketAssistUnavailableReasons.NoAiConsent));
        consent.Verify(c => c.HasAiConsentAsync(Requester, It.IsAny<CancellationToken>()), Times.Once);
        ai.Verify(a => a.TicketAssistAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IReadOnlyList<TicketAssistMessage>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task consent_is_read_again_on_every_call_so_a_withdrawal_takes_effect_at_once()
    {
        var (service, ai, consent) = MakeWithConsent(Detail("x", Msg("Customer", "hi", 0)));
        consent.SetupSequence(c => c.HasAiConsentAsync(Requester, It.IsAny<CancellationToken>())).ReturnsAsync(true).ReturnsAsync(false);
        AnswersOk(ai);

        (await service.AssistAsync(Actor, TicketId)).Available.Should().BeTrue();
        (await service.AssistAsync(Actor, TicketId)).UnavailableReason.Should().Be(TicketAssistUnavailableReasons.NoAiConsent);

        ai.Verify(a => a.TicketAssistAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IReadOnlyList<TicketAssistMessage>>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task a_staff_member_who_cannot_open_the_ticket_learns_nothing_about_the_customers_consent()
    {
        var tickets = new Mock<IOpsTicketService>();
        tickets.Setup(t => t.GetAsync(Actor, TicketId, It.IsAny<CancellationToken>())).ThrowsAsync(new ForbiddenException("not assignee"));
        var consent = new Mock<IAiConsentReader>();
        var service = new TicketAssistService(tickets.Object, new Mock<IAgentAiClient>().Object, consent.Object);

        await service.Invoking(s => s.AssistAsync(Actor, TicketId)).Should().ThrowAsync<ForbiddenException>();
        consent.Verify(c => c.HasAiConsentAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task a_customer_removed_after_the_ticket_was_opened_is_treated_exactly_like_one_without_consent()
    {
        // Xoá cứng dọn luôn ticket (FK cascade) nên ca này chỉ xảy ra khi khách biến mất giữa lúc đọc ticket và lúc đọc đồng ý,
        // hoặc khi khách đang chờ xoá (bị lọc khỏi GetByIdAsync). Dùng AiConsentReader thật để khoá cả phần "không tìm thấy là không đồng ý".
        var tickets = new Mock<IOpsTicketService>();
        tickets.Setup(t => t.GetAsync(Actor, TicketId, It.IsAny<CancellationToken>())).ReturnsAsync(Detail("x", Msg("Customer", "hi", 0)));
        var users = new Mock<IUserRepository>();
        users.Setup(u => u.GetByIdAsync(Requester, It.IsAny<CancellationToken>())).ReturnsAsync((FinMate.Domain.Entities.User?)null);
        var ai = new Mock<IAgentAiClient>();
        var service = new TicketAssistService(tickets.Object, ai.Object, new AiConsentReader(users.Object));

        (await service.AssistAsync(Actor, TicketId)).Should().Be(new TicketAssistDto(false, null, null, false, TicketAssistUnavailableReasons.NoAiConsent));
        ai.VerifyNoOtherCalls();
    }
}
