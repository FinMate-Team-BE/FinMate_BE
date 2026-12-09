using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.FinanceMethods;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.FinanceMethods;

public class SurveyServiceReportTests(ITestOutputHelper output)
{
    private const string GoalCode = "goal";
    private const string IncomeCode = "income";
    private const string DetailCode = "detail";
    private const string UnknownCode = "unknown";
    private static readonly Guid UserId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid GoalId = Guid.Parse("a1111111-1111-1111-1111-111111111111");
    private static readonly Guid IncomeId = Guid.Parse("a2222222-2222-2222-2222-222222222222");
    private static readonly Guid DetailId = Guid.Parse("a3333333-3333-3333-3333-333333333333");

    private readonly Mock<ISurveyRepository> _surveys = new();
    private readonly Mock<IUserRepository> _users = new();
    private readonly Mock<IUserMethodRepository> _userMethods = new();
    private readonly Mock<ICacheService> _cache = new();
    private List<UserSurveyAnswer>? _replaced;

    public static IEnumerable<object[]> SubmitCases => UnitReportCaseData.Ids("Function219", typeof(SurveyServiceReportTests).FullName!);
    public static IEnumerable<object[]> SkipCases => UnitReportCaseData.Ids("Function220", typeof(SurveyServiceReportTests).FullName!);

    [Theory]
    [MemberData(nameof(SubmitCases))]
    public async Task SubmitAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        User? user = Arrange(d.InputBool("userExists"), OnboardingStatus.Pending);
        List<SurveyAnswerDto> answers = [];
        string? goal = d.InputNullableString("goalOption");
        if (goal is not null)
        {
            answers.Add(new SurveyAnswerDto(GoalCode, goal, d.InputNullableLong("goalAmount")));
            if (d.InputBool("duplicateGoal"))
            {
                answers.Add(new SurveyAnswerDto(GoalCode, goal));
            }
        }

        long? income = d.InputNullableLong("incomeAmount");
        if (income is not null)
        {
            answers.Add(new SurveyAnswerDto(IncomeCode, null, income));
        }

        string? detail = d.InputNullableString("detailOption");
        if (detail is not null)
        {
            answers.Add(new SurveyAnswerDto(DetailCode, detail));
        }

        if (d.InputBool("unknownQuestion"))
        {
            answers.Add(new SurveyAnswerDto(UnknownCode, "x"));
        }

        SurveyService service = Service();
        string outcome = d.ExpectedString("outcome");
        Func<Task<SurveyDto>> act = () => service.SubmitAsync(UserId, answers);
        if (outcome == "NotFoundException")
        {
            await act.Should().ThrowAsync<NotFoundException>();
            return;
        }

        if (outcome == "BusinessRuleException")
        {
            (await act.Should().ThrowAsync<BusinessRuleException>()).Which.ErrorCode.Should().Be(FinanceErrorCodes.SurveyAnswerInvalid);
            _surveys.Verify(s => s.ReplaceAnswersAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyList<UserSurveyAnswer>>(), It.IsAny<CancellationToken>()), Times.Never);
            _users.Verify(u => u.UpdateAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Never);
            return;
        }

        SurveyDto result = await act();
        result.Status.Should().Be("completed");
        _replaced.Should().NotBeNull();
        _replaced!.Select(a => a.QuestionCode).Should().Equal(d.ExpectedString("keptCodes").Split(','));
        user!.OnboardingStatus.Should().Be(OnboardingStatus.Completed);
        user.MonthlyIncomeCents.Should().Be(d.Expected.GetProperty("monthlyIncome").ValueKind == System.Text.Json.JsonValueKind.Null ? null : d.Expected.GetProperty("monthlyIncome").GetInt64());
        _users.Verify(u => u.UpdateAsync(user, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [MemberData(nameof(SkipCases))]
    public async Task SkipAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        User? user = Arrange(d.InputBool("userExists"), Enum.Parse<OnboardingStatus>(d.InputString("onboardingStatus")));
        SurveyService service = Service();
        string outcome = d.ExpectedString("outcome");
        Func<Task<SurveyDto>> act = () => service.SkipAsync(UserId);
        if (outcome == "NotFoundException")
        {
            await act.Should().ThrowAsync<NotFoundException>();
            return;
        }

        if (outcome == "ConflictException")
        {
            (await act.Should().ThrowAsync<ConflictException>()).Which.ErrorCode.Should().Be(FinanceErrorCodes.OnboardingAlreadyDecided);
            _users.Verify(u => u.UpdateAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Never);
            return;
        }

        SurveyDto result = await act();
        result.Status.Should().Be("skipped");
        user!.OnboardingStatus.Should().Be(OnboardingStatus.Skipped);
        user.OnboardingCompletedAt.Should().NotBeNull();
        _users.Verify(u => u.UpdateAsync(user, It.IsAny<CancellationToken>()), Times.Once);
    }

    private SurveyService Service() => new(_surveys.Object, _userMethods.Object, _users.Object, _cache.Object);

    private User? Arrange(bool userExists, OnboardingStatus status)
    {
        User? user = userExists ? new User { Id = UserId, OnboardingStatus = status, MonthlyIncomeCents = 1_000 } : null;
        _users.Setup(u => u.GetByIdAsync(UserId, It.IsAny<CancellationToken>())).ReturnsAsync(user);
        _surveys.Setup(s => s.GetQuestionsAsync(false, It.IsAny<CancellationToken>())).ReturnsAsync([
            new SurveyQuestion { Id = GoalId, Code = GoalCode, AnswerType = SurveyAnswerTypes.Choice, SortOrder = 1 },
            new SurveyQuestion { Id = IncomeId, Code = IncomeCode, AnswerType = SurveyAnswerTypes.Amount, PlanRole = SurveyPlanRoles.Income, SortOrder = 2 },
            new SurveyQuestion { Id = DetailId, Code = DetailCode, AnswerType = SurveyAnswerTypes.Choice, SortOrder = 3, ShowIf = """{"all":[{"question":"goal","in":["saving"]}]}""" },
        ]);
        _surveys.Setup(s => s.GetOptionsAsync(false, It.IsAny<CancellationToken>())).ReturnsAsync([
            new SurveyOption { QuestionId = GoalId, Code = "saving" },
            new SurveyOption { QuestionId = GoalId, Code = "spending" },
            new SurveyOption { QuestionId = DetailId, Code = "a" },
        ]);
        _surveys.Setup(s => s.GetAnswersAsync(UserId, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _surveys.Setup(s => s.ReplaceAnswersAsync(UserId, It.IsAny<IReadOnlyList<UserSurveyAnswer>>(), It.IsAny<CancellationToken>()))
            .Callback<Guid, IReadOnlyList<UserSurveyAnswer>, CancellationToken>((_, list, _) => _replaced = list.ToList());
        return user;
    }
}
