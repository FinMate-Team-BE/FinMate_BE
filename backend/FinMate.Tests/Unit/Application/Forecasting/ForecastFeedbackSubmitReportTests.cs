using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Forecasting;
using FinMate.Application.Ops;
using FinMate.Domain.Entities;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Forecasting;

public class ForecastFeedbackSubmitReportTests(ITestOutputHelper output)
{
    private static readonly Guid UserId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid SnapshotId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid ExistingId = Guid.Parse("44444444-4444-4444-4444-444444444444");

    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function228", typeof(ForecastFeedbackSubmitReportTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task SubmitAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        Mock<IForecastAccuracyRepository> repository = new();
        repository.Setup(r => r.GetLatestForUserAsync(UserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(d.InputBool("hasSnapshot") ? new ForecastSnapshot { Id = SnapshotId, UserId = UserId } : null);
        repository.Setup(r => r.GetNewFeedbackForSnapshotAsync(UserId, SnapshotId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(d.InputBool("hasOpenFeedback") ? new ForecastFeedback { Id = ExistingId, UserId = UserId, Status = ForecastFeedbackStatuses.New } : null);
        ForecastFeedback? added = null;
        repository.Setup(r => r.AddFeedbackAsync(It.IsAny<ForecastFeedback>(), It.IsAny<CancellationToken>()))
            .Callback<ForecastFeedback, CancellationToken>((f, _) => added = f).Returns(Task.CompletedTask);
        ForecastFeedbackService service = new(repository.Object, Mock.Of<IOpsAccessService>(), Mock.Of<IAuditLogService>());
        int noteLength = (int)d.Input.GetProperty("noteLength").GetInt64();
        string? note = noteLength > 0 ? new string('a', noteLength) : d.InputNullableString("note");
        string? expectedNote = noteLength > 0 ? note : d.InputNullableString("expectedNote");
        SubmitForecastFeedbackCommand command = new(UserId, d.InputString("reason"), note);

        Func<Task<SubmittedForecastFeedbackDto>> act = () => service.SubmitAsync(command);
        string outcome = d.ExpectedString("outcome");
        if (outcome == "BusinessRuleException")
        {
            (await act.Should().ThrowAsync<BusinessRuleException>()).Which.ErrorCode.Should().Be(ForecastFeedbackErrorCodes.Invalid);
            repository.Verify(r => r.AddFeedbackAsync(It.IsAny<ForecastFeedback>(), It.IsAny<CancellationToken>()), Times.Never);
            return;
        }

        SubmittedForecastFeedbackDto result = await act();
        result.Status.Should().Be(ForecastFeedbackStatuses.New);
        if (outcome == "Existing")
        {
            result.Id.Should().Be(ExistingId);
            repository.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
            return;
        }

        added.Should().NotBeNull();
        result.Id.Should().Be(added!.Id);
        added.Reason.Should().Be(command.Reason);
        added.Note.Should().Be(expectedNote);
        added.SnapshotId.Should().Be(d.InputBool("hasSnapshot") ? SnapshotId : null);
        repository.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }
}
