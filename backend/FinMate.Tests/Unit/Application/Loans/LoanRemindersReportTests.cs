using FinMate.Application.Common;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Forecasting;
using FinMate.Application.Loans;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Loans;

public class LoanRemindersReportTests(ITestOutputHelper output)
{
    private static readonly Guid LoanId = Guid.Parse("66666666-6666-6666-6666-666666666666");
    private static readonly DateOnly Today = VietnamTime.DateOf(Now);

    public static IEnumerable<object[]> RunCases => UnitReportCaseData.Ids("Function337", typeof(LoanRemindersReportTests).FullName!);
    public static IEnumerable<object[]> GateCases => UnitReportCaseData.Ids("Function338", typeof(LoanRemindersReportTests).FullName!);

    [Theory, MemberData(nameof(RunCases))]
    public async Task RunForUser_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        var due = d.Input.GetProperty("daysUntilDue");
        var loan = new Loan
        {
            Id = LoanId, UserId = UserId, Status = Enum.Parse<LoanStatus>(d.InputString("status")), PrincipalCents = 1_000_000,
            RepaidCents = d.InputBool("fullyRepaid") ? 1_000_000 : 200_000,
            DueDate = due.ValueKind == System.Text.Json.JsonValueKind.Number ? Today.AddDays(due.GetInt32()) : null,
        };
        c.M<ILoanRepository>().Setup(r => r.ListOpenAsync(UserId, It.IsAny<CancellationToken>())).ReturnsAsync([loan]);
        var requests = new List<ForecastAlertRequest>();
        c.M<IForecastAlertDispatcher>().Setup(r => r.RaiseAsync(It.IsAny<ForecastAlertRequest>(), It.IsAny<CancellationToken>()))
            .Callback<ForecastAlertRequest, CancellationToken>((r, _) => requests.Add(r))
            .ReturnsAsync(d.InputBool("dispatcherCreates") ? new ForecastAlert() : null);

        var raised = await c.Create<LoanReminderService>().RunForUserAsync(UserId, Now);

        raised.Should().Be(d.Expected.GetProperty("raised").GetInt32());
        var key = d.ExpectedString("dedupKeySuffix");
        if (key == "none") { requests.Should().BeEmpty(); return; }
        var request = requests.Should().ContainSingle().Subject;
        request.DedupKey.Should().Be($"{LoanReminderSchedule.Prefix(LoanId, loan.DueDate!.Value)}:{key}");
        request.Kind.Should().Be(ForecastAlertKind.LoanDue);
        request.Body.Should().NotContain("Nam").And.NotContain("1000000");
        request.HonorQuietHours.Should().BeTrue();
    }

    [Theory, MemberData(nameof(GateCases))]
    public async Task StillRelevant_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        var due = Today.AddDays(3);
        var state = d.InputString("loan");
        var loan = new Loan
        {
            Id = LoanId, UserId = UserId, Status = state == "settled" ? LoanStatus.Settled : state == "writtenOff" ? LoanStatus.WrittenOff : LoanStatus.Open,
            DueDate = state == "noDueDate" ? null : state == "dueChanged" ? due.AddDays(10) : due,
        };
        c.M<ILoanRepository>().Setup(r => r.GetOwnedAsync(LoanId, UserId, It.IsAny<CancellationToken>())).ReturnsAsync(state == "missing" ? null : loan);
        var alert = new ForecastAlert
        {
            UserId = UserId, Kind = Enum.Parse<ForecastAlertKind>(d.InputString("kind")), DedupKey = $"{LoanReminderSchedule.Prefix(LoanId, due)}:before",
        };
        var raw = d.InputString("loanIdData");
        var data = new Dictionary<string, string>();
        if (raw == "valid") data["loanId"] = LoanId.ToString();
        if (raw == "garbage") data["loanId"] = "abc";

        var relevant = await c.Create<LoanReminderGate>().StillRelevantAsync(alert, data);

        relevant.Should().Be(d.Expected.GetProperty("relevant").GetBoolean());
    }
}
