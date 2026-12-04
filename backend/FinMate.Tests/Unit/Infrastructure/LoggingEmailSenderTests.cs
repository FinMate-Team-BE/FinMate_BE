using FinMate.Infrastructure.ExternalServices;
using FluentAssertions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Xunit;

namespace FinMate.Tests.Unit.Infrastructure;

/// <summary>
/// Review PR #48 (TP5): ngoài Development, thiếu key Brevo thì mọi email rơi vào bản log-only, và bản này từng in NGUYÊN nội dung (kèm mã đặt
/// lại mật khẩu, mã 2FA nội bộ) ra log rồi trả "đã gửi". Ai đọc được log là đặt lại được mật khẩu bất kỳ ai.
/// </summary>
public class LoggingEmailSenderTests
{
    private const string Body = "Mã đặt lại mật khẩu FinMate của bạn là: 482913";

    private sealed class ListLogger : ILogger<LoggingEmailSender>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Messages.Add(formatter(state, exception));
    }

    private sealed class Env(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "FinMate.API";
        public string ContentRootPath { get; set; } = "/";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public async Task OutsideDevelopmentTheBodyIsNeverLoggedAndTheSendReportsFailure(string environment)
    {
        var logger = new ListLogger();
        var sender = new LoggingEmailSender(logger, new Env(environment));

        var sent = await sender.SendAsync("nguoi.dung@finmate.test", "FinMate — Mã đặt lại mật khẩu", Body);

        sent.Should().BeFalse("không có kênh gửi thật thì không được báo là đã gửi");
        logger.Messages.Should().NotContain(m => m.Contains("482913"));
        logger.Messages.Should().NotContain(m => m.Contains("nguoi.dung@finmate.test"));
        logger.Messages.Should().NotContain(m => m.Contains("Mã đặt lại mật khẩu"), "Phase 106 (G5): tiêu đề cũng không vào log, nó từng mang tên nhóm");
        logger.Messages.Should().ContainSingle(m => m.Contains("no email provider is configured"), "vẫn biết vì sao không ai nhận được thư");
    }

    [Fact]
    public async Task OutsideDevelopmentAGroupInvitationLeavesNoGroupNameInTheLog()
    {
        // Phase 106 (G5): chưa cấu hình email, gửi lời mời nhóm. Tên nhóm có thể nói lên hoàn cảnh riêng ("Nợ chữa bệnh mẹ").
        var logger = new ListLogger();
        var sender = new LoggingEmailSender(logger, new Env("Production"));

        await sender.SendAsync("ban.be@finmate.test", "Lời mời tham gia nhóm \"Nợ chữa bệnh mẹ\" trên FinMate", "Bạn được mời tham gia nhóm \"Nợ chữa bệnh mẹ\".");

        logger.Messages.Should().NotContain(m => m.Contains("Nợ chữa bệnh mẹ"));
    }

    [Fact]
    public async Task InDevelopmentTheCodeStillReachesTheLog()
    {
        // Máy dev và bộ test không có Brevo: đây là cách duy nhất lấy được mã.
        var logger = new ListLogger();
        var sender = new LoggingEmailSender(logger, new Env("Development"));

        (await sender.SendAsync("dev@finmate.test", "FinMate — Mã đặt lại mật khẩu", Body)).Should().BeTrue();
        logger.Messages.Should().Contain(m => m.Contains("482913"));
    }

    [Fact]
    public async Task WithoutABrevoKeyOutsideDevelopmentTheMonitorSeesNotConfiguredAndNothingIsSent()
    {
        var vault = new Moq.Mock<FinMate.Application.Common.Interfaces.ISecretVault>();
        var tracker = new FinMate.Application.Monitoring.ProviderFailureTracker();
        var logger = new ListLogger();
        var sender = new SwitchingEmailSender(
            vault.Object, new Moq.Mock<IHttpClientFactory>().Object,
            new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build(), LoggerFactory.Create(_ => { }),
            new LoggingEmailSender(logger, new Env("Production")), tracker);

        (await sender.SendAsync("nguoi.dung@finmate.test", "FinMate — Mã đặt lại mật khẩu", Body)).Should().BeFalse();

        tracker.Get(FinMate.Application.Monitoring.MonitoredServices.Brevo.Key).NotConfigured.Should().BeTrue();
        logger.Messages.Should().NotContain(m => m.Contains("482913"));
    }
}
