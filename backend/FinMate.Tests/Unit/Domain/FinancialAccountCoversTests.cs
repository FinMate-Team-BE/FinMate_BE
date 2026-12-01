using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FluentAssertions;
using Xunit;

namespace FinMate.Tests.Unit.Domain;

/// <summary>
/// Review 2026-12-01, vị từ "số ngân hàng đã gồm": <see cref="FinancialAccount.Covers"/> so khoá sự kiện (thời điểm ngân hàng, lúc nhận) với mốc dạng
/// cặp của ví; trùng thời điểm thì phân định theo lúc nhận (Quyết định 2); thời điểm là của ngân hàng, không phải ngày người dùng đã sửa (G4); khác
/// package thì không thể đã gồm (G5).
/// </summary>
public class FinancialAccountCoversTests
{
    private static readonly DateTimeOffset Ten = new(2026, 11, 20, 3, 0, 0, TimeSpan.Zero);

    private static FinancialAccount Wallet(string? package = "com.VCB") => new() { Id = Guid.NewGuid(), BalanceCents = 1_000_000, PackageName = package };

    private static Transaction Bank(FinancialAccount w, DateTimeOffset bankAt, DateTimeOffset? receivedAt, long balanceAfter, string? package = "com.VCB")
        => new()
        {
            Id = Guid.NewGuid(), FinancialAccountId = w.Id, Source = TransactionSource.Notification, TransactionType = TransactionType.Debit,
            TransactedAt = bankAt, BankTransactedAt = bankAt, BankReceivedAt = receivedAt, BankPackageName = package, BalanceAfterCents = balanceAfter,
        };

    [Fact]
    public void T1_SameBankTime_TheEarlierReceivedIsCoveredByTheLaterAnchor()
    {
        var w = Wallet();
        var n1 = Bank(w, Ten, Ten.AddSeconds(5), 900_000);
        var n2 = Bank(w, Ten, Ten.AddSeconds(40), 850_000);

        w.Adopt(n2, 850_000);

        w.BalanceCents.Should().Be(850_000);
        w.Covers(n1).Should().BeTrue("N1 nhận trước N2 nên số 850.000 đã gồm nó");
        w.Covers(n2).Should().BeTrue("giao dịch tạo mốc nằm trong chính số đó");
    }

    [Fact]
    public void T2_SameBankTime_TheLaterReceivedIsNotCoveredByTheEarlierAnchor()
    {
        var w = Wallet();
        var n1 = Bank(w, Ten, Ten.AddSeconds(5), 900_000);
        var n2 = Bank(w, Ten, Ten.AddSeconds(40), 850_000);

        w.Adopt(n1, 900_000);

        w.Covers(n2).Should().BeFalse();
    }

    [Fact]
    public void T3_AnOldRowWithoutAReceivedTime_FallsBackToTheStrictComparison()
    {
        var w = Wallet();
        w.Adopt(Bank(w, Ten, Ten.AddSeconds(40), 850_000), 850_000);

        w.Covers(Bank(w, Ten, receivedAt: null, 900_000)).Should().BeFalse("cùng thời điểm mà không có lúc nhận thì không biết trước sau");
        w.Covers(Bank(w, Ten.AddMinutes(-1), receivedAt: null, 900_000)).Should().BeTrue();
    }

    [Fact]
    public void T4_AHandEnteredRow_IsNeverCovered()
    {
        var w = Wallet();
        w.Adopt(Bank(w, Ten, Ten, 800_000), 800_000);
        var manual = new Transaction { Id = Guid.NewGuid(), FinancialAccountId = w.Id, Source = TransactionSource.Manual, TransactedAt = Ten.AddHours(-1) };

        w.Covers(manual).Should().BeFalse("ngân hàng không xác nhận khoản nhập tay (Quyết định 1)");
    }

    [Fact]
    public void T5_TheBankTimeCounts_NotTheEditedDate()
    {
        var w = Wallet();
        var n1 = Bank(w, Ten, Ten.AddSeconds(5), 900_000);
        w.Adopt(Bank(w, Ten.AddHours(1), Ten.AddHours(1), 850_000), 850_000);

        n1.TransactedAt = Ten.AddHours(2);   // người dùng sửa ngày hiển thị

        w.Covers(n1).Should().BeTrue();
    }

    [Fact]
    public void T6_AnotherBanksEvent_IsNotCovered()
    {
        var b = Wallet("com.tcb");
        b.Adopt(Bank(b, Ten.AddHours(2), Ten.AddHours(2), 1_000_000, "com.tcb"), 1_000_000);

        var moved = Bank(b, Ten.AddHours(1), Ten.AddHours(1), 900_000, "com.VCB");

        b.Covers(moved).Should().BeFalse("số dư của ngân hàng khác không thể gồm sự kiện này");
    }

    [Fact]
    public void T7_TheSameBank_IsCovered_AMissingPackageOnEitherSide_IsNot()
    {
        var b = Wallet("com.VCB");
        b.Adopt(Bank(b, Ten.AddHours(2), Ten.AddHours(2), 1_000_000), 1_000_000);

        b.Covers(Bank(b, Ten.AddHours(1), Ten.AddHours(1), 900_000)).Should().BeTrue();
        b.Covers(Bank(b, Ten.AddHours(1), Ten.AddHours(1), 900_000, package: null)).Should().BeFalse("khoá không có package: không biết là của ví nào");
        var noPackage = Wallet(package: null);
        noPackage.Adopt(Bank(noPackage, Ten.AddHours(2), Ten.AddHours(2), 1_000_000), 1_000_000);
        noPackage.Covers(Bank(noPackage, Ten.AddHours(1), Ten.AddHours(1), 900_000)).Should().BeFalse("ví không có package: không có ngân hàng nào báo cho nó");
    }

    [Fact]
    public void ASplitInterestRow_WithTheKeyOfTheAnchor_IsCovered()
    {
        var w = Wallet();
        var principal = Bank(w, Ten, Ten.AddSeconds(5), 7_940_000);
        w.Adopt(principal, 7_940_000);
        var interest = Bank(w, Ten, Ten.AddSeconds(5), 0);
        interest.BalanceAfterCents = null;

        w.Covers(interest).Should().BeTrue("cùng khoá sự kiện với giao dịch tạo mốc");
    }

    [Fact]
    public void AnotherWalletsRow_OrNoAnchor_IsNeverCovered()
    {
        var w = Wallet();
        var other = Wallet();
        w.Covers(Bank(w, Ten, Ten, 1)).Should().BeFalse("chưa có mốc");
        w.Adopt(Bank(w, Ten.AddHours(1), Ten.AddHours(1), 1), 1);
        w.Covers(Bank(other, Ten, Ten, 1)).Should().BeFalse();
    }

    [Fact]
    public void ClearingTheAnchor_StopsCovering()
    {
        var w = Wallet();
        var n = Bank(w, Ten, Ten, 900_000);
        w.Adopt(n, 900_000);

        w.ClearBankAnchor();

        w.Covers(n).Should().BeFalse();
        w.BalanceCents.Should().Be(900_000, "xoá mốc không đổi số dư");
    }

    /// <summary>
    /// PR #55 (Greptile, BankEvent.In bỏ TransactionType): một quy tắc thay cho chốt chặn theo loại: KHÔNG có khoá sự kiện thì KHÔNG BAO GIỜ "đã gồm",
    /// bất kể loại giao dịch hay nguồn, kể cả khi ngày cũ hơn mốc.
    /// </summary>
    [Theory]
    [InlineData(TransactionType.Debit, null)]
    [InlineData(TransactionType.Credit, TransactionRelation.Refund)]
    [InlineData(TransactionType.Transfer, null)]
    public void ABankReportedRowWithoutAKey_IsNeverCovered(TransactionType type, TransactionRelation? relation)
    {
        var w = Wallet();
        w.Adopt(Bank(w, Ten.AddHours(2), Ten.AddHours(2), 1_000_000), 1_000_000);
        var keyless = new Transaction
        {
            Id = Guid.NewGuid(), FinancialAccountId = w.Id, Source = TransactionSource.Notification, TransactionType = type, Relation = relation,
            TransactedAt = Ten, MergedSources = ["notification"],
        };

        keyless.IsBankReported.Should().BeTrue();
        w.Covers(keyless).Should().BeFalse();
    }

    /// <summary>
    /// PR #55: vế ĐÍCH của một Transfer được hỏi như vế nguồn, nhưng chỉ "đã gồm" khi package của khoá có giá trị và trùng package của ví (mỗi user
    /// một ví sống cho mỗi package, uq_financial_accounts_user_package): khoá của thông báo tiền vào chỉ có thể thuộc đúng ví nhận.
    /// </summary>
    [Fact]
    public void TheCounterLeg_IsCovered_OnlyByTheSamePackage()
    {
        var momo = Wallet("com.mservice.momotransfer");
        var credit = Bank(momo, Ten, Ten, 200_000, "com.mservice.momotransfer");
        momo.Adopt(credit, 200_000);
        Transaction Transfer(string? package) => new()
        {
            Id = Guid.NewGuid(), FinancialAccountId = Guid.NewGuid(), CounterAccountId = momo.Id, TransactionType = TransactionType.Transfer,
            Source = TransactionSource.Manual, MergedSources = ["notification"], TransactedAt = Ten,
            BankTransactedAt = Ten, BankReceivedAt = Ten, BankPackageName = package,
        };

        momo.Covers(Transfer("com.mservice.momotransfer")).Should().BeTrue("khoá của thông báo tiền vào MoMo, trước hoặc bằng mốc MoMo");
        momo.Covers(Transfer("com.VCB")).Should().BeFalse("khoá của chiều tiền ra VCB không nói gì về số MoMo");
        momo.Covers(Transfer(null)).Should().BeFalse("vế đích không có package thì không đoán");
    }

    /// <summary>F3: mốc do điều chỉnh tay không có id giao dịch; nhánh "t là giao dịch tạo mốc" không được khớp nhầm, chỉ còn so thời điểm.</summary>
    [Fact]
    public void AnAdjustmentAnchor_HasNoTransaction_AndOnlyTheTimeComparisonApplies()
    {
        var w = Wallet();
        w.AnchorAtAdjustment(Ten);

        w.Covers(Bank(w, Ten.AddMinutes(-1), Ten.AddMinutes(-1), 1)).Should().BeTrue("trước điều chỉnh");
        w.Covers(Bank(w, Ten, Ten, 1)).Should().BeTrue("cùng thời điểm và lúc nhận: không sau điều chỉnh");
        w.Covers(Bank(w, Ten.AddMinutes(1), Ten.AddMinutes(1), 1)).Should().BeFalse("sau điều chỉnh");
        w.Covers(new Transaction { Id = Guid.Empty, FinancialAccountId = w.Id, Source = TransactionSource.Notification, BankPackageName = "com.VCB",
            BankTransactedAt = Ten.AddMinutes(1), BankReceivedAt = Ten.AddMinutes(1), TransactedAt = Ten.AddMinutes(1) })
            .Should().BeFalse("id rỗng không khớp với mốc không có id");
    }
}
