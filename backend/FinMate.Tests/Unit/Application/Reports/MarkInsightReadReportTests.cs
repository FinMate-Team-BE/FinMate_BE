using FinMate.Application.Common.Interfaces;
using FinMate.Application.Reports.Commands;
using FinMate.Domain.Entities;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Reports;

public class MarkInsightReadReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function450", typeof(MarkInsightReadReportTests).FullName!);

    [Theory, MemberData(nameof(Cases))]
    public async Task MarkRead_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        var insight = new SpendingInsight { Id = EntityId, UserId = UserId, IsRead = d.InputBool("alreadyRead") };
        var state = d.InputString("insight");
        c.M<IReportRepository>().Setup(r => r.GetInsightAsync(EntityId, UserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(state == "own" ? insight : null);
        var caller = state == "foreign" ? OtherId : UserId;

        var act = () => c.Create<MarkInsightReadCommandHandler>().HandleAsync(new MarkInsightReadCommand(caller, EntityId));

        if (d.ExpectedString("outcome") == "Success")
        {
            await act();
            insight.IsRead.Should().BeTrue();
            c.M<IReportRepository>().Verify(r => r.UpdateInsightAsync(insight, It.IsAny<CancellationToken>()),
                d.Expected.GetProperty("updated").GetBoolean() ? Times.Once() : Times.Never());
        }
        else
        {
            await AssertErrorAsync(act, d);
            c.M<IReportRepository>().Verify(r => r.UpdateInsightAsync(It.IsAny<SpendingInsight>(), It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
