using FinMate.Application.Auth.Commands;
using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Entities;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Auth;

public class LogoutCommandHandlerReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function171", typeof(LogoutCommandHandlerReportTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task HandleAsync_ReportCase(string caseId)
    {
        UnitReportCaseData data = UnitReportCaseData.Load(caseId);
        data.Record(output);
        using CancellationTokenSource cancellation = new();
        CancellationToken ct = cancellation.Token;
        Mock<IRefreshTokenRepository> repository = new();
        Mock<ITokenService> tokens = new();
        string raw = data.InputString("refreshToken");
        string hash = data.InputString("tokenHash");
        RefreshToken token = new()
        {
            Id = Guid.Parse("22222222-2222-2222-2222-222222222222"), TokenHash = hash,
            RevokedAt = data.InputBool("alreadyRevoked") ? DateTimeOffset.Parse("2026-12-01T00:00:00Z") : null,
        };
        List<string> calls = [];
        tokens.Setup(x => x.HashToken(raw)).Returns(hash);
        repository.Setup(x => x.GetByTokenHashAsync(hash, ct)).ReturnsAsync(data.InputBool("tokenExists") ? token : null);
        repository.Setup(x => x.RevokeAsync(token, null, ct)).Callback(() => calls.Add("revoke")).Returns(Task.CompletedTask);
        repository.Setup(x => x.SaveChangesAsync(ct)).Callback(() => calls.Add("save")).Returns(Task.CompletedTask);
        LogoutCommandHandler handler = new(repository.Object, tokens.Object);
        Func<Task> act = () => handler.HandleAsync(new LogoutCommand(raw), ct);
        await act.Should().NotThrowAsync();
        tokens.Verify(x => x.HashToken(raw), Times.Once);
        repository.Verify(x => x.GetByTokenHashAsync(hash, ct), Times.Once);
        int expectedWrites = data.Expected.GetProperty("revokeCalls").GetInt32();
        repository.Verify(x => x.RevokeAsync(token, null, ct), Times.Exactly(expectedWrites));
        repository.Verify(x => x.SaveChangesAsync(ct), Times.Exactly(expectedWrites));
        calls.Should().Equal(data.Expected.GetProperty("calls").EnumerateArray().Select(x => x.GetString()!));
        repository.VerifyNoOtherCalls();
        tokens.VerifyNoOtherCalls();
    }
}
