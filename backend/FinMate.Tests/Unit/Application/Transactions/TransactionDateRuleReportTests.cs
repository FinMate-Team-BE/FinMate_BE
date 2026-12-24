using FinMate.Application.Transactions;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using FluentValidation;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Transactions;

public class TransactionDateRuleReportTests(ITestOutputHelper output)
{
    private const string Field = "TransactedAt";

    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function199", typeof(TransactionDateRuleReportTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public void Ensure_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        DateTimeOffset value = DateTimeOffset.Parse(d.InputString("value"), System.Globalization.CultureInfo.InvariantCulture);
        DateTimeOffset now = DateTimeOffset.Parse(d.InputString("now"), System.Globalization.CultureInfo.InvariantCulture);
        Action act = () => TransactionDateRule.Ensure(value, now);
        if (d.ExpectedString("outcome") == "Success")
        {
            act.Should().NotThrow();
            return;
        }
        act.Should().Throw<ValidationException>().Which.Errors.Should().ContainSingle()
            .Which.Should().Match<FluentValidation.Results.ValidationFailure>(e => e.PropertyName == Field && e.ErrorMessage == TransactionDateRule.Message);
    }
}
