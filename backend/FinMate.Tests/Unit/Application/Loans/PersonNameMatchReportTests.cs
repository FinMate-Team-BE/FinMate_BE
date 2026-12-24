using FinMate.Application.Loans;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Xunit;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Loans;

public class PersonNameMatchReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function349", typeof(PersonNameMatchReportTests).FullName!);

    [Theory, MemberData(nameof(Cases))]
    public void SameName_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var sentence = d.InputString("sentence");
        PersonNameMatch.SameName(d.InputString("loanName").Trim(), d.InputString("saidName"), sentence == "null" ? null : sentence)
            .Should().Be(d.Expected.GetProperty("same").GetBoolean());
    }
}
