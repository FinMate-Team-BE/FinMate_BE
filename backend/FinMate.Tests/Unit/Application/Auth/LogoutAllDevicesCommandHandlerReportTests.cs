using FinMate.Application.Auth.Commands;
using FinMate.Application.Common;
using FinMate.Application.Common.Interfaces;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Auth;

public class LogoutAllDevicesCommandHandlerReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function170", typeof(LogoutAllDevicesCommandHandlerReportTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task HandleAsync_ReportCase(string caseId)
    {
        UnitReportCaseData data = UnitReportCaseData.Load(caseId);
        data.Record(output);
        using CancellationTokenSource cancellation = new();
        CancellationToken ct = cancellation.Token;
        Guid userId = Guid.Parse(data.InputString("userId"));
        Mock<IRefreshTokenRepository> refresh = new();
        Mock<IAccessTokenRevocationStore> access = new();
        Mock<IAuditLogService> audit = new();
        List<string> calls = [];
        refresh.Setup(x => x.RevokeAllForUserAsync(userId, ct)).Returns(() =>
        {
            calls.Add("refresh");
            return data.InputBool("refreshFails") ? Task.FromException(new InvalidOperationException("Refresh revocation failed")) : Task.CompletedTask;
        });
        access.Setup(x => x.RevokeAllAsync(userId, ct)).Returns(() =>
        {
            calls.Add("access");
            return data.InputBool("accessFails") ? Task.FromException(new InvalidOperationException("Access revocation failed")) : Task.CompletedTask;
        });
        audit.Setup(x => x.LogAsync(AuditEvents.LogoutAllDevices, userId, null, null, ct))
            .Callback(() => calls.Add("audit")).Returns(Task.CompletedTask);
        LogoutAllDevicesCommandHandler handler = new(refresh.Object, audit.Object,
            data.InputBool("accessStoreConfigured") ? access.Object : null);
        Func<Task> act = () => handler.HandleAsync(new LogoutAllDevicesCommand(userId), ct);
        if (data.ExpectedString("outcome") == "Success") await act.Should().NotThrowAsync();
        else await act.Should().ThrowAsync<InvalidOperationException>().WithMessage(data.ExpectedString("exceptionMessage"));
        calls.Should().Equal(data.Expected.GetProperty("calls").EnumerateArray().Select(x => x.GetString()!));
        refresh.Verify(x => x.RevokeAllForUserAsync(userId, ct), Times.Once);
        access.Verify(x => x.RevokeAllAsync(userId, ct), Times.Exactly(data.Expected.GetProperty("accessCalls").GetInt32()));
        audit.Verify(x => x.LogAsync(AuditEvents.LogoutAllDevices, userId, null, null, ct), Times.Exactly(data.Expected.GetProperty("auditCalls").GetInt32()));
        refresh.VerifyNoOtherCalls(); access.VerifyNoOtherCalls(); audit.VerifyNoOtherCalls();
    }
}
