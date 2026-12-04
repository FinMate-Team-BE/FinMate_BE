using FinMate.Application.Common.Interfaces;
using FinMate.Application.Common.Models;
using FinMate.Application.Transactions;
using FinMate.Application.Transactions.Commands;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace FinMate.Tests.Unit.Application.Transactions;

/// <summary>
/// Review Phase 107: app hiểu mọi <c>operation</c> lạ của lệnh chat là "đổi số tiền mục vừa tạo" (ví dụ "tạm dừng khoản Netflix" ngay sau khi tạo một
/// khoản định kỳ đặt số tiền khoản đó thành 0). Backend chỉ chuyển xuống app các cặp kind / operation có trong <see cref="ChatItemOperations"/>; lệnh lạ
/// thành câu trả lời cố định, và log chỉ có loại và operation, không có tin nhắn.
/// </summary>
public class ChatItemOperationGuardTests
{
    private const string Secret = "NoiDungTinNhan-8812";

    private readonly Guid _userId = Guid.NewGuid();
    private readonly Mock<IAIServiceClient> _ai = new();
    private readonly ListLogger _log = new();

    private sealed class ListLogger : ILogger<ChatCommandHandler>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Entries.Add((logLevel, formatter(state, exception)));
    }

    private ChatCommandHandler Handler() => new(
        _ai.Object, Mock.Of<ICreateManualTransactionCommandHandler>(), Mock.Of<IFinancialAccountRepository>(), Mock.Of<ICategoryRepository>(),
        Mock.Of<IReportRepository>(), Mock.Of<ITransactionRepository>(), new ChatCommandValidator(), logger: _log);

    private async Task<ChatResultDto> AskAsync(string kind, string operation)
    {
        _ai.Setup(a => a.ParseChatAsync(It.IsAny<ChatParseRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatParseResponse("create_item", $"Đã {Secret}", null, null, 5,
                Item: new ChatParseItem(kind, 0, Secret, null, null, null, null, null, operation)));
        return await Handler().HandleAsync(new ChatCommand(_userId, $"tạm dừng {Secret}", null));
    }

    [Theory]
    [InlineData("recurring", "archive_named")]      // operation lạ trên loại đã biết
    [InlineData("goal", "pause_named")]             // operation có thật nhưng không thuộc loại này
    [InlineData("wallet", "update_named")]          // loại lạ
    [InlineData("budget_total", "delete_named")]
    public async Task AnUnknownCommand_NeverReachesTheApp_AndBecomesAFixedReply(string kind, string operation)
    {
        var result = await AskAsync(kind, operation);

        result.Action.Should().Be(ChatActions.Reply);
        result.Item.Should().BeNull("app không biết lệnh này thì không được nhận nó");
        result.ReplyText.Should().Be(ChatItemOperations.UnsupportedReply, "câu của ai-service có thể nói như thể việc đã làm");
        var entry = _log.Entries.Should().ContainSingle(e => e.Level == LogLevel.Warning).Subject;
        entry.Message.Should().Contain(operation).And.NotContain(Secret);
    }

    [Fact]
    public async Task ALoggedOperationIsSanitised()
    {
        await AskAsync("recurring", "drop table; " + Secret);

        _log.Entries.Single().Message.Should().NotContain(Secret).And.NotContain(";").And.NotContain(" table");
    }

    [Theory]
    [InlineData("budget", "create")] [InlineData("budget", "update")] [InlineData("budget", "add")] [InlineData("budget", "delete")]
    [InlineData("budget", "update_named")] [InlineData("budget", "delete_named")]
    [InlineData("budget_total", "create")] [InlineData("budget_total", "update")] [InlineData("budget_total", "add")] [InlineData("budget_total", "delete")]
    [InlineData("recurring", "create")] [InlineData("recurring", "update")] [InlineData("recurring", "add")] [InlineData("recurring", "delete")]
    [InlineData("recurring", "update_named")] [InlineData("recurring", "delete_named")] [InlineData("recurring", "pause_named")] [InlineData("recurring", "resume_named")]
    [InlineData("loan", "create")] [InlineData("loan", "update")] [InlineData("loan", "add")] [InlineData("loan", "delete")]
    [InlineData("loan", "update_named")] [InlineData("loan", "delete_named")]
    [InlineData("any", "update_named")] [InlineData("any", "delete_named")]
    [InlineData("goal", "contribute_named")] [InlineData("goal", "update_named")] [InlineData("goal", "reschedule_named")] [InlineData("goal", "delete_named")]
    [InlineData("transaction", "update_named")] [InlineData("transaction", "recategorize_named")] [InlineData("transaction", "delete_named")]
    [InlineData("transfer", "transfer")]
    public async Task EveryCommandTheAiServiceProduces_StillReachesTheApp(string kind, string operation)
    {
        var result = await AskAsync(kind, operation);

        result.Action.Should().Be(ChatActions.Item);
        (result.Item!.Kind, result.Item.Operation).Should().Be((kind, operation));
        _log.Entries.Should().BeEmpty();
    }
}
