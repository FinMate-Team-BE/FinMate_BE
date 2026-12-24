using FinMate.Application.Auth.Commands;
using FinMate.Application.Common;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Entities;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Auth;

public class UpdateNotificationPrefsCommandHandlerReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function173", typeof(UpdateNotificationPrefsCommandHandlerReportTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task HandleAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        Guid id = Guid.Parse(d.InputString("userId"));
        User user = new() { Id = id };
        user.NotificationPrefs.ListenerHealthAlertsEnabled = d.InputBool("initialListenerHealth");
        user.NotificationPrefs.LoanRemindersEnabled = d.InputBool("initialLoanReminders");
        Mock<IUserRepository> users = new(); Mock<ICacheService> cache = new();
        List<string> order = [];
        users.Setup(x => x.GetByIdAsync(id, It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("userExists") ? user : null);
        users.Setup(x => x.UpdateAsync(user, It.IsAny<CancellationToken>())).Callback(() => order.Add("save")).Returns(Task.CompletedTask);
        cache.Setup(x => x.RemoveAsync(CacheKeys.UserProfile(id), It.IsAny<CancellationToken>())).Returns(() =>
        {
            order.Add("cache");
            return d.InputBool("cacheFails") ? Task.FromException(new InvalidOperationException("Cache unavailable")) : Task.CompletedTask;
        });
        bool? NullableBool(string key) => d.Input.GetProperty(key).ValueKind == System.Text.Json.JsonValueKind.Null ? null : d.InputBool(key);
        UpdateNotificationPrefsCommand command = new(id, d.InputBool("pushEnabled"), d.InputBool("budgetAlertsEnabled"),
            NullableBool("listenerHealthAlertsEnabled"), NullableBool("loanRemindersEnabled"));
        UpdateNotificationPrefsCommandHandler handler = new(users.Object, cache.Object);
        Func<Task> act = () => handler.HandleAsync(command);
        DateTimeOffset before = DateTimeOffset.UtcNow;
        if (d.ExpectedString("outcome") == "Success")
        {
            await act.Should().NotThrowAsync();
            user.NotificationPrefs.PushEnabled.Should().Be(d.Expected.GetProperty("pushEnabled").GetBoolean());
            user.NotificationPrefs.BudgetAlertsEnabled.Should().Be(d.Expected.GetProperty("budgetAlertsEnabled").GetBoolean());
            user.NotificationPrefs.ListenerHealthAlertsEnabled.Should().Be(d.Expected.GetProperty("listenerHealth").GetBoolean());
            user.NotificationPrefs.LoanRemindersEnabled.Should().Be(d.Expected.GetProperty("loanReminders").GetBoolean());
            user.UpdatedAt.Should().BeOnOrAfter(before).And.BeOnOrBefore(DateTimeOffset.UtcNow);
        }
        else await act.Should().ThrowAsync<NotFoundException>();
        order.Should().Equal(d.Expected.GetProperty("calls").EnumerateArray().Select(x => x.GetString()!));
        int writes = d.Expected.GetProperty("writes").GetInt32();
        users.Verify(x => x.GetByIdAsync(id, It.IsAny<CancellationToken>()), Times.Once);
        users.Verify(x => x.UpdateAsync(user, It.IsAny<CancellationToken>()), Times.Exactly(writes));
        cache.Verify(x => x.RemoveAsync(CacheKeys.UserProfile(id), It.IsAny<CancellationToken>()), Times.Exactly(writes));
        users.VerifyNoOtherCalls(); cache.VerifyNoOtherCalls();
    }
}
