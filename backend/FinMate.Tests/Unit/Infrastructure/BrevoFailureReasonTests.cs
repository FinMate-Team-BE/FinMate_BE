using FinMate.Infrastructure.ExternalServices;
using FluentAssertions;
using Xunit;

namespace FinMate.Tests.Unit.Infrastructure;

/// <summary>
/// Lỗi thật gặp phải khi cắm Brevo là tài khoản chặn theo IP, mà log chỉ ghi "HTTP 401" nên
/// phải gọi tay sang Brevo mới biết. Bóc lý do ra là để lần sau đọc log là đủ — nhưng KHÔNG
/// được đổi lấy việc nội dung email lọt vào log.
/// </summary>
public class BrevoFailureReasonTests
{
    [Fact]
    public void TheRealRejectionReadsAsItself()
    {
        const string body = """
            {"code":"unauthorized","message":"We have detected you are using an unrecognised IP address 42.112.230.30."}
            """;

        BrevoEmailSender.DescribeFailure(body)
            .Should().StartWith("unauthorized: ")
            .And.Contain("unrecognised IP address");
    }

    [Fact]
    public void NothingOutsideCodeAndMessageIsEverRepeated()
    {
        // Điểm cốt tử. Nếu Brevo đổi và dội payload kèm cả trong phản hồi lỗi, cách bóc theo
        // TÊN TRƯỜNG vẫn không để mã OTP lọt ra — ghi nguyên body thì có.
        const string body = """
            {"code":"bad_request","message":"nope","textContent":"Mã của bạn là: 123456","to":[{"email":"a@b.c"}]}
            """;

        var described = BrevoEmailSender.DescribeFailure(body);

        described.Should().Be("bad_request: nope");
        described.Should().NotContain("123456").And.NotContain("a@b.c");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("{}")]
    public void AnEmptyOrSilentResponseSaysSoPlainly(string? body)
    {
        BrevoEmailSender.DescribeFailure(body).Should().Be("(no detail)");
    }

    [Fact]
    public void AResponseThatIsNotJsonIsNeverEchoed()
    {
        // Một trang lỗi HTML từ proxy chẳng hạn: không đoán, và không ghi nguyên văn.
        BrevoEmailSender.DescribeFailure("<html>502 Bad Gateway</html>")
            .Should().Be("(unparseable response)");
    }

    [Fact]
    public void OnlyOneOfTheTwoFieldsStillReadsWell()
    {
        BrevoEmailSender.DescribeFailure("""{"code":"unauthorized"}""").Should().Be("unauthorized");
        BrevoEmailSender.DescribeFailure("""{"message":"khong ro"}""").Should().Be("khong ro");
    }

    [Fact]
    public void AnAddressEchoedInTheMessageIsRedacted()
    {
        // Review độc lập PR #60 (P2-4): người nhận có thể là người được mời vào nhóm, chưa đồng ý gì; địa chỉ của họ không vào log.
        BrevoEmailSender.DescribeFailure("""{"code":"invalid_parameter","message":"email is not valid: ban.be@finmate.test"}""")
            .Should().Be("invalid_parameter: email is not valid: [email]");
    }

    [Theory]
    [InlineData("""{"code":"invalid_parameter","message":"email is not valid: BAN.BE@FINMATE.TEST"}""", "invalid_parameter: email is not valid: [email]")]
    [InlineData("""{"message":"{\"to\":[{\"email\":\"ban.be@finmate.test\"}]}"}""", """{"to":[{"email":"[email]"}]}""")]
    [InlineData("""{"message":"to: ban.be@finmate.test"}""", "to: [email]")]
    [InlineData("""{"message":"to=ban.be%40finmate.test"}""", "[email]")]
    [InlineData("""{"message":"to ban.be%2540finmate.test"}""", "to [email]")]
    public void EveryFormOfAnEchoedAddressIsRedacted(string body, string expected)
    {
        // Review lượt 2 PR #60 (F3): viết hoa, nằm trong JSON (kể cả escape @), mã hoá URL một và hai lớp.
        BrevoEmailSender.DescribeFailure(body).Should().Be(expected);
    }

    [Fact]
    public void AVeryLongReasonWithoutAnAddressStaysFast()
    {
        var reason = new string('a', 2_000_000);

        var watch = System.Diagnostics.Stopwatch.StartNew();
        BrevoEmailSender.DescribeFailure($$"""{"message":"{{reason}}"}""").Should().Be(reason);
        watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5));
    }

    private sealed class ListLogger : Microsoft.Extensions.Logging.ILogger<BrevoEmailSender>
    {
        public List<string> Messages { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;
        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Messages.Add(formatter(state, exception));
    }

    private sealed class Answer(Func<HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(respond());
    }

    private sealed class Fail : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => throw new HttpRequestException("connection refused");
    }

    [Fact]
    public async Task NeitherARefusalNorAFailedRequestLogsTheRecipient()
    {
        const string to = "nguoi.duoc.moi@finmate.test";
        var refusedLogger = new ListLogger();
        var refused = new BrevoEmailSender(new HttpClient(new Answer(() => new HttpResponseMessage(System.Net.HttpStatusCode.BadRequest)
        {
            Content = new StringContent("""{"code":"invalid_parameter","message":"bad"}"""),
        })) { BaseAddress = new Uri("https://api.brevo.test/") }, "noreply@finmate.test", "FinMate", refusedLogger);
        var brokenLogger = new ListLogger();
        var broken = new BrevoEmailSender(new HttpClient(new Fail()) { BaseAddress = new Uri("https://api.brevo.test/") }, "noreply@finmate.test", "FinMate", brokenLogger);

        (await refused.SendAsync(to, "Tiêu đề", "Nội dung")).Should().BeFalse();
        (await broken.SendAsync(to, "Tiêu đề", "Nội dung")).Should().BeFalse();

        refusedLogger.Messages.Should().ContainSingle().Which.Should().Contain("400").And.Contain("invalid_parameter").And.NotContain(to);
        brokenLogger.Messages.Should().ContainSingle().Which.Should().NotContain(to);
    }
}
