using FinMate.Application.Exports;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Exports;

public class TransactionCsvBuilderReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> BuildCases => UnitReportCaseData.Ids("Function444", typeof(TransactionCsvBuilderReportTests).FullName!);
    public static IEnumerable<object[]> FormulaCases => UnitReportCaseData.Ids("Function445", typeof(TransactionCsvBuilderReportTests).FullName!);

    private static readonly Guid Wallet = Guid.Parse("77777777-7777-7777-7777-777777777777");
    private static readonly Guid Savings = Guid.Parse("88888888-8888-8888-8888-888888888888");

    [Theory, MemberData(nameof(BuildCases))]
    public void Build_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var rows = new List<Transaction>();
        if (d.InputString("type") != "none")
        {
            rows.Add(new Transaction
            {
                TransactionType = Enum.Parse<TransactionType>(d.InputString("type")),
                AmountCents = d.Input.GetProperty("amount").GetInt64(),
                TransactedAt = Now.AddHours(3),
                FinancialAccountId = d.InputBool("walletDeleted") ? Guid.NewGuid() : Wallet,
                CounterAccountId = d.InputString("type") == "Transfer" ? Savings : null,
                Category = d.InputString("category") == "null" ? null : new Category { Name = d.InputString("category") },
                MerchantName = d.InputString("merchant"),
                Description = d.InputString("description"),
            });
        }

        var delimiter = TransactionCsvBuilder.DelimiterOf(d.InputString("delimiter"));
        var csv = TransactionCsvBuilder.Build(rows, new Dictionary<Guid, string> { [Wallet] = "Vi chinh", [Savings] = "Tiet kiem" }, delimiter);

        csv.Should().StartWith("\uFEFF");
        var lines = csv[1..].Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        lines.Should().HaveCount(rows.Count + 1);
        lines[0].Should().StartWith("Ngày giờ" + delimiter);
        if (rows.Count > 0)
        {
            lines[1].Should().Be(d.ExpectedString("line"));
        }
    }

    [Theory, MemberData(nameof(FormulaCases))]
    public void NeutralizeFormula_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var value = d.InputString("value").Replace("\\t", "\t").Replace("\\r", "\r");
        TransactionCsvBuilder.NeutralizeFormula(value).Should().Be(d.ExpectedString("result").Replace("\\t", "\t").Replace("\\r", "\r"));
    }
}
