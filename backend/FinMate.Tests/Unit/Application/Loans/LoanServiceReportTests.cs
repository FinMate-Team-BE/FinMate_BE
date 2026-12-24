using FinMate.Application.Common.Interfaces;
using FinMate.Application.Loans;
using FinMate.Application.Transactions.Refunds;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Loans;

public class LoanServiceReportTests(ITestOutputHelper output)
{
    private static readonly Guid LoanId = Guid.Parse("66666666-6666-6666-6666-666666666666");
    private static readonly Guid AccountId = Guid.Parse("55555555-5555-5555-5555-555555555555");
    private static readonly Guid TransactionId = Guid.Parse("77777777-7777-7777-7777-777777777777");
    private static readonly Guid RequestId = Guid.Parse("88888888-8888-8888-8888-888888888888");
    private const long StartBalance = 5_000_000;

    public static IEnumerable<object[]> CreateCases => UnitReportCaseData.Ids("Function339", typeof(LoanServiceReportTests).FullName!);
    public static IEnumerable<object[]> UpdateCases => UnitReportCaseData.Ids("Function340", typeof(LoanServiceReportTests).FullName!);
    public static IEnumerable<object[]> DeleteCases => UnitReportCaseData.Ids("Function341", typeof(LoanServiceReportTests).FullName!);
    public static IEnumerable<object[]> RepayCases => UnitReportCaseData.Ids("Function342", typeof(LoanServiceReportTests).FullName!);
    public static IEnumerable<object[]> PrincipalCases => UnitReportCaseData.Ids("Function343", typeof(LoanServiceReportTests).FullName!);
    public static IEnumerable<object[]> LinkCases => UnitReportCaseData.Ids("Function344", typeof(LoanServiceReportTests).FullName!);
    public static IEnumerable<object[]> WriteOffCases => UnitReportCaseData.Ids("Function345", typeof(LoanServiceReportTests).FullName!);

    private sealed class Ctx
    {
        public readonly ReportServiceMocks C = new();
        public readonly FinancialAccount Account = new() { Id = AccountId, UserId = UserId, BalanceCents = StartBalance };
        public readonly Category LoanCategory = new() { Id = Guid.NewGuid(), Slug = Category.LoanSlug, IsSystem = true };
        public readonly List<Transaction> Tracked = [];
        public Loan? Loan;
        public Transaction? Existing;
    }

    private static long L(UnitReportCaseData d, string k) => d.Input.GetProperty(k).GetInt64();
    private static long E(UnitReportCaseData d, string k) => d.Expected.GetProperty(k).GetInt64();
    private static bool Has(UnitReportCaseData d, string k) => d.Input.TryGetProperty(k, out _);
    private static long? OptLong(UnitReportCaseData d, string k)
        => Has(d, k) && d.Input.GetProperty(k).ValueKind == System.Text.Json.JsonValueKind.Number ? d.Input.GetProperty(k).GetInt64() : null;

    private static Ctx Arrange(UnitReportCaseData d)
    {
        var x = new Ctx();
        if (!Has(d, "loanExists") || d.InputBool("loanExists"))
        {
            var principal = Has(d, "principalCents") ? L(d, "principalCents") : 1_000_000;
            x.Loan = new Loan
            {
                Id = LoanId, UserId = UserId, Direction = Has(d, "direction") ? Enum.Parse<LoanDirection>(d.InputString("direction")) : LoanDirection.Borrow,
                Title = "Vay anh Nam", Counterparty = "Nam", PrincipalCents = principal, RepaidCents = Has(d, "repaidCents") ? L(d, "repaidCents") : 0,
                InterestRatePercentYear = Has(d, "ratePercentYear") ? L(d, "ratePercentYear") : 0, StartDate = FinMate.Application.Common.VietnamTime.DateOf(Now),
                Status = Has(d, "status") ? Enum.Parse<LoanStatus>(d.InputString("status")) : LoanStatus.Open,
            };
            x.Loan.Repayments.Add(new LoanRepayment
            {
                Id = Guid.NewGuid(), LoanId = LoanId, Kind = LoanEntryKind.Principal, AmountCents = principal, PaidAt = Now,
                TransactionId = Has(d, "firstLinked") && d.InputBool("firstLinked") ? Guid.NewGuid() : null,
            });
            if (x.Loan.RepaidCents > 0)
                x.Loan.Repayments.Add(new LoanRepayment { Id = Guid.NewGuid(), LoanId = LoanId, Kind = LoanEntryKind.Repayment, AmountCents = x.Loan.RepaidCents, PaidAt = Now });
        }

        var c = x.C;
        c.M<ILoanRepository>().Setup(r => r.GetOwnedAsync(LoanId, UserId, It.IsAny<CancellationToken>())).ReturnsAsync(() => x.Loan);
        c.M<ILoanRepository>().Setup(r => r.Track(It.IsAny<Transaction>())).Callback<Transaction>(x.Tracked.Add);
        var repeat = Has(d, "clientRequestRepeat") && d.InputBool("clientRequestRepeat");
        c.M<ILoanRepository>().Setup(r => r.EntryClientRequestExistsAsync(LoanId, RequestId, It.IsAny<CancellationToken>())).ReturnsAsync(repeat);
        c.M<ILoanRepository>().Setup(r => r.GetByClientRequestAsync(UserId, RequestId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(repeat ? new Loan { Id = LoanId, UserId = UserId, Title = "Cũ", Counterparty = "Nam", PrincipalCents = 777, StartDate = new DateOnly(2026, 1, 1) } : null);
        c.M<ILoanRepository>().Setup(r => r.IsTransactionLinkedAsync(UserId, TransactionId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Has(d, "alreadyLinked") && d.InputBool("alreadyLinked"));
        c.M<ICategoryRepository>().Setup(r => r.GetSystemBySlugAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string slug, CancellationToken _) => slug == Category.LoanSlug ? x.LoanCategory : new Category { Id = Guid.NewGuid(), Slug = slug, IsSystem = true });
        c.M<IFinancialAccountRepository>().Setup(r => r.GetByIdAsync(AccountId, UserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Has(d, "accountExists") && !d.InputBool("accountExists") ? null : x.Account);
        c.M<IRefundLedger>().Setup(r => r.RecomputeAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<Transaction>>(), It.IsAny<IReadOnlyCollection<RefundScopeSnapshot>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(RefundEffects.None);
        if (Has(d, "transactionType"))
        {
            x.Existing = new Transaction
            {
                Id = TransactionId, UserId = UserId, FinancialAccountId = AccountId, AmountCents = L(d, "transactionCents"), TransactedAt = Now.AddDays(-1),
                TransactionType = Enum.Parse<TransactionType>(d.InputString("transactionType")), Status = TransactionStatus.Confirmed,
                GroupId = Has(d, "sharedToGroup") && d.InputBool("sharedToGroup") ? EntityId : null,
            };
            c.M<ITransactionRepository>().Setup(r => r.RunWithTransactionsLockedAsync<It.IsAnyType>(UserId, It.IsAny<IReadOnlyCollection<Guid>>(),
                    It.IsAny<Func<IReadOnlyDictionary<Guid, Transaction>, Task<It.IsAnyType>>>(), It.IsAny<CancellationToken>()))
                .Returns(new InvocationFunc(i => ((Delegate)i.Arguments[2]!).DynamicInvoke(new Dictionary<Guid, Transaction> { [TransactionId] = x.Existing })!));
        }
        return x;
    }

    private static LoanService Service(Ctx x)
    {
        var c = x.C;
        var link = new LoanTransactionLink(c.M<IRefundLedger>().Object);
        return new LoanService(new LoanServiceDependencies(c.M<ILoanRepository>().Object, c.M<ICategoryRepository>().Object, c.M<ITransactionRepository>().Object,
            c.M<IFinancialAccountRepository>().Object, link), () => Now);
    }

    private static async Task<bool> ErrorAsync(Func<Task> act, UnitReportCaseData d, Ctx x)
    {
        if (d.ExpectedString("outcome") == "Success") return false;
        await AssertErrorAsync(act, d);
        x.C.M<ILoanRepository>().Verify(r => r.SaveAsync(It.IsAny<CancellationToken>()), Times.Never);
        x.Account.BalanceCents.Should().Be(StartBalance);
        return true;
    }

    private static string Text(UnitReportCaseData d, string key, string lengthKey)
        => Has(d, lengthKey) ? new string('t', d.Input.GetProperty(lengthKey).GetInt32()) : d.InputString(key);

    private static LoanInput Input(UnitReportCaseData d, string mode)
        => new(Enum.Parse<LoanDirection>(d.InputString("direction")), Text(d, "title", "titleLength"), d.InputString("counterparty"), L(d, "newPrincipalCents"),
            L(d, "inputRatePercentYear"), null, null, Has(d, "noteLength") ? new string('n', d.Input.GetProperty("noteLength").GetInt32()) : null,
            Has(d, "useClientRequestId") && d.InputBool("useClientRequestId") ? RequestId : null,
            mode is "wallet" or "both" ? new NewLoanTransaction(AccountId) : null, mode is "existing" or "both" ? TransactionId : null);

    [Theory, MemberData(nameof(CreateCases))]
    public async Task Create_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output); var x = Arrange(d);
        var act = () => Service(x).CreateAsync(UserId, Input(d, d.InputString("mode")));
        if (await ErrorAsync(act, d, x)) return;
        var result = await act();
        result.AlreadyExisted.Should().Be(d.Expected.GetProperty("alreadyExisted").GetBoolean());
        result.Loan.PrincipalCents.Should().Be(E(d, "principalCents"));
        x.Account.BalanceCents.Should().Be(E(d, "balanceCents"));
    }

    [Theory, MemberData(nameof(UpdateCases))]
    public async Task Update_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output); var x = Arrange(d);
        var act = () => Service(x).UpdateAsync(UserId, LoanId, Input(d, "none"));
        if (await ErrorAsync(act, d, x)) return;
        var dto = await act();
        dto.PrincipalCents.Should().Be(E(d, "principalCents"));
        x.Loan!.Live(LoanEntryKind.Principal).First().AmountCents.Should().Be(E(d, "firstEntryCents"));
        x.Loan.Title.Should().Be(d.ExpectedString("title"));
        x.C.M<ILoanRepository>().Verify(r => r.SaveAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory, MemberData(nameof(DeleteCases))]
    public async Task Delete_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output); var x = Arrange(d);
        var act = () => Service(x).DeleteAsync(UserId, LoanId);
        if (await ErrorAsync(act, d, x)) return;
        await act();
        x.Loan!.DeletedAt.Should().Be(Now);
        x.Loan.Repayments.Should().HaveCount((int)E(d, "entriesReleased")).And.OnlyContain(r => r.DeletedAt != null);
        x.C.M<ILoanRepository>().Verify(r => r.SaveAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    private static LoanEntryInput EntryInput(UnitReportCaseData d)
        => new(L(d, "amountCents"), d.InputBool("withWallet") ? AccountId : null,
            Has(d, "daysFromNow") ? Now.AddDays(L(d, "daysFromNow")) : null,
            Has(d, "useClientRequestId") && d.InputBool("useClientRequestId") ? RequestId : null, OptLong(d, "interestCents"));

    private void AssertEntry(UnitReportCaseData d, Ctx x, LoanWriteResult result)
    {
        result.AlreadyExisted.Should().Be(d.Expected.GetProperty("alreadyExisted").GetBoolean());
        x.Loan!.PrincipalCents.Should().Be(E(d, "principalCents"));
        x.Loan.RepaidCents.Should().Be(E(d, "repaidCents"));
        x.Account.BalanceCents.Should().Be(E(d, "balanceCents"));
        x.Tracked.Should().HaveCount((int)E(d, "transactionsCreated"));
    }

    [Theory, MemberData(nameof(RepayCases))]
    public async Task Repay_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output); var x = Arrange(d);
        var act = () => Service(x).RepayAsync(UserId, LoanId, EntryInput(d));
        if (await ErrorAsync(act, d, x)) return;
        AssertEntry(d, x, await act());
    }

    [Theory, MemberData(nameof(PrincipalCases))]
    public async Task AddPrincipal_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output); var x = Arrange(d);
        var act = () => Service(x).AddPrincipalAsync(UserId, LoanId, EntryInput(d));
        if (await ErrorAsync(act, d, x)) return;
        AssertEntry(d, x, await act());
    }

    [Theory, MemberData(nameof(LinkCases))]
    public async Task Link_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output); var x = Arrange(d);
        var act = () => Service(x).LinkAsync(UserId, LoanId, TransactionId, Enum.Parse<LoanEntryKind>(d.InputString("kind")), default, OptLong(d, "interestCents"));
        if (await ErrorAsync(act, d, x)) return;
        await act();
        x.Loan!.PrincipalCents.Should().Be(E(d, "principalCents"));
        x.Loan.RepaidCents.Should().Be(E(d, "repaidCents"));
        x.Existing!.AmountCents.Should().Be(E(d, "transactionCentsAfter"));
        x.Existing.CategoryId.Should().Be(x.LoanCategory.Id);
        x.Tracked.Sum(t => t.AmountCents).Should().Be(E(d, "interestCents"));
        x.Account.BalanceCents.Should().Be(StartBalance);
    }

    [Theory, MemberData(nameof(WriteOffCases))]
    public async Task WriteOff_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output); var x = Arrange(d);
        var act = () => Service(x).WriteOffAsync(UserId, LoanId);
        if (await ErrorAsync(act, d, x)) return;
        var dto = await act();
        x.Loan!.Status.ToString().Should().Be(d.ExpectedString("status"));
        x.C.M<ILoanRepository>().Verify(r => r.SaveAsync(It.IsAny<CancellationToken>()), d.Expected.GetProperty("saved").GetBoolean() ? Times.Once() : Times.Never());
    }
}
