using FinMate.Application.FinanceMethods;
using FinMate.Domain.Entities;
using FluentAssertions;
using Xunit;

namespace FinMate.Tests.Unit.Application.FinanceMethods;

public class SurveySignalsTests
{
    [Fact]
    public void FromAnswers_InactiveDefinitionsStillContribute_AndWeightsAreCapped()
    {
        var question = new SurveyQuestion { Id = Guid.NewGuid(), Code = "goal", IsActive = false };
        var second = new SurveyQuestion { Id = Guid.NewGuid(), Code = "habit" };
        var option = new SurveyOption { QuestionId = question.Id, Code = "A", IsActive = false, Signals = "{\"saving\":30}" };
        var other = new SurveyOption { QuestionId = second.Id, Code = "B", Signals = "{\"saving\":30}" };
        UserSurveyAnswer[] answers = [new() { QuestionCode = "goal", OptionCode = "A" }, new() { QuestionCode = "habit", OptionCode = "B" }];

        SurveySignals.FromAnswers(answers, [question, second], [option, other]).Should().Equal(new Dictionary<string, int> { ["saving"] = 50 });
    }

    [Fact]
    public void FromAnswers_UnmatchedQuestionAndOption_AreIgnored()
    {
        var question = new SurveyQuestion { Id = Guid.NewGuid(), Code = "goal" };
        var option = new SurveyOption { QuestionId = question.Id, Code = "A", Signals = "{\"saving\":3}" };
        UserSurveyAnswer[] answers = [new() { QuestionCode = "missing", OptionCode = "A" }, new() { QuestionCode = "goal", OptionCode = "B" }];

        SurveySignals.FromAnswers(answers, [question], [option]).Should().BeEmpty();
    }

    [Fact]
    public void FromAnswers_EmptyAnswers_ReturnEmptySignals()
        => SurveySignals.FromAnswers([], [], []).Should().BeEmpty();
}
