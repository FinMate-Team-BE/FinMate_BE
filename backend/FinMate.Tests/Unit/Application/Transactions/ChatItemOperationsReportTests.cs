using FinMate.Application.Transactions;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Transactions;

public class ChatItemOperationsReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function187", typeof(ChatItemOperationsReportTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public void IsAllowed_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        bool allowed = ChatItemOperations.IsAllowed(d.InputNullableString("kind"), d.InputNullableString("operation"));
        allowed.Should().Be(d.Expected.GetProperty("allowed").GetBoolean());
    }
}
