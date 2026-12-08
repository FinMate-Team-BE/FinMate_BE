using FinMate.Application.Auth.Commands;
using FinMate.Application.Auth.Otp;
using FinMate.Application.Common.Exceptions;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Auth;

public class OtpFailureMappingReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function175", typeof(OtpFailureMappingReportTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public void Failure_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        OtpVerifyResult status = (OtpVerifyResult)d.Input.GetProperty("status").GetInt32();
        BusinessRuleException error = VerifyEmailCommandHandler.Failure(status);
        error.ErrorCode.Should().Be(d.ExpectedString("errorCode"));
        error.Message.Should().Be(d.ExpectedString("message"));
    }
}
