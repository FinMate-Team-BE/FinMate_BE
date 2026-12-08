using FinMate.Application.Auth.Commands;
using FinMate.Application.Common;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Common.Models;
using FinMate.Application.Legal;
using FinMate.Domain.Entities;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using FluentValidation;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Auth;

public class UpdateUserProfileCommandHandlerReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function174", typeof(UpdateUserProfileCommandHandlerReportTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task HandleAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        Guid id = Guid.Parse(d.InputString("userId"));
        User user = new() { Id = id, Email = "user@finmate.local", DisplayName = "Before Update", MonthlyIncomeCents = d.InputNullableLong("initialIncome"), TermsVersion = 4 };
        Mock<IUserRepository> users = new(); Mock<ICacheService> cache = new(); Mock<ILegalVersionProvider> legal = new();
        List<string> order = [];
        users.Setup(x => x.GetByIdAsync(id, It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("userExists") ? user : null);
        users.Setup(x => x.UpdateAsync(user, It.IsAny<CancellationToken>())).Callback(() => order.Add("save")).Returns(Task.CompletedTask);
        cache.Setup(x => x.RemoveAsync(CacheKeys.UserProfile(id), It.IsAny<CancellationToken>())).Returns(() =>
        {
            order.Add("cache");
            return d.InputBool("cacheFails") ? Task.FromException(new InvalidOperationException("Cache unavailable")) : Task.CompletedTask;
        });
        legal.Setup(x => x.CurrentTermsVersionAsync(It.IsAny<CancellationToken>())).Callback(() => order.Add("legal")).ReturnsAsync(4);
        UpdateUserProfileCommandHandler handler = new(users.Object, cache.Object, new UpdateUserProfileCommandValidator(), legal.Object);
        UpdateUserProfileCommand command = new(id, d.InputString("displayName"), d.InputNullableLong("monthlyIncomeCents"));
        Func<Task<UserProfileDto>> act = () => handler.HandleAsync(command);
        DateTimeOffset before = DateTimeOffset.UtcNow;
        switch (d.ExpectedString("outcome"))
        {
            case "Success":
                UserProfileDto result = await act();
                AssertSavedProfile(d, user, result, before);
                break;
            case "ValidationException":
                var validation = await act.Should().ThrowAsync<ValidationException>();
                validation.Which.Errors.Should().Contain(x => x.PropertyName == d.ExpectedString("validationField"));
                break;
            case "NotFoundException": await act.Should().ThrowAsync<NotFoundException>(); break;
            default: throw new InvalidOperationException("Unsupported profile expectation.");
        }
        order.Should().Equal(d.Expected.GetProperty("calls").EnumerateArray().Select(x => x.GetString()!));
        users.Verify(x => x.GetByIdAsync(id, It.IsAny<CancellationToken>()), Times.Exactly(d.Expected.GetProperty("lookupCalls").GetInt32()));
        int writes = d.Expected.GetProperty("writes").GetInt32();
        users.Verify(x => x.UpdateAsync(user, It.IsAny<CancellationToken>()), Times.Exactly(writes));
        cache.Verify(x => x.RemoveAsync(CacheKeys.UserProfile(id), It.IsAny<CancellationToken>()), Times.Exactly(writes));
        legal.Verify(x => x.CurrentTermsVersionAsync(It.IsAny<CancellationToken>()), Times.Exactly(writes));
        users.VerifyNoOtherCalls(); cache.VerifyNoOtherCalls(); legal.VerifyNoOtherCalls();
    }

    private static void AssertSavedProfile(UnitReportCaseData d, User user, UserProfileDto result, DateTimeOffset before)
    {
        long? expectedIncome = d.Expected.GetProperty("income").ValueKind == System.Text.Json.JsonValueKind.Null ? null : d.Expected.GetProperty("income").GetInt64();
        user.DisplayName.Should().Be(d.InputString("displayName"));
        user.MonthlyIncomeCents.Should().Be(expectedIncome);
        user.UpdatedAt.Should().BeOnOrAfter(before).And.BeOnOrBefore(DateTimeOffset.UtcNow);
        result.Id.Should().Be(user.Id);
        result.DisplayName.Should().Be(d.InputString("displayName"));
        result.MonthlyIncomeCents.Should().Be(expectedIncome);
        result.TermsAccepted.Should().BeTrue();
    }
}
