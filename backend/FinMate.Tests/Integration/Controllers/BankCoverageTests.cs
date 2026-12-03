using System.Net;
using FinMate.API.Controllers;
using FinMate.Domain.Enums;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FinMate.Tests.Integration.Controllers;

/// <summary>
/// Review 2026-12-01, bước 4: vị từ "số ngân hàng đã gồm" trên từng đường (bảng trong <c>docs/superpowers/plans/2026-12-01-transactions-review.md</c>).
/// Quyết định 1: sự kiện do ngân hàng báo mà số dư lấy từ ngân hàng đã gồm thì không thao tác nào đổi số dư ví theo nó nữa. Ngân sách không đổi luật.
/// T10, T18, T23, T24, T25 bảo vệ hành vi đúng sẵn có: phải xanh cả trước lẫn sau khi áp vị từ.
/// </summary>
[Collection("Integration")]
public class BankCoverageTests : IClassFixture<RefundApiFactory>
{
    private readonly BankBalanceApi _api;
    private readonly DateTimeOffset _t0 = DateTimeOffset.UtcNow.AddHours(-3);

    public BankCoverageTests(RefundApiFactory factory)
    {
        _api = new BankBalanceApi(factory);
    }

    private RefundApi Base => _api.Base;

    // ---- thao tác ----

    private async Task<Guid> SpendAsync(TransferApi.Wallets w, Guid account, long amount, DateTimeOffset at)
    {
        var response = await Base.SendAsync(HttpMethod.Post, "/api/v1/transactions", w.S.Token,
            new CreateManualTransactionRequest(account, w.S.Shopping, amount, TransactionType.Debit, at, "Ghi tay", null));
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await RefundApi.DataAsync(response)).Id;
    }

    private async Task DeleteAsync(TransferApi.Wallets w, Guid id)
        => (await Base.SendAsync(HttpMethod.Delete, $"/api/v1/transactions/{id}", w.S.Token)).StatusCode.Should().Be(HttpStatusCode.NoContent);

    private async Task PatchAsync(TransferApi.Wallets w, Guid id, long? amount = null, TransactionType? type = null, DateTimeOffset? at = null, Guid? account = null)
    {
        var row = await _api.RowAsync(id);
        var newType = type ?? row.TransactionType;
        var response = await Base.SendAsync(HttpMethod.Patch, $"/api/v1/transactions/{id}", w.S.Token, new UpdateTransactionRequest(
            account ?? row.FinancialAccountId, null, newType == TransactionType.Credit ? w.S.Income : row.CategoryId, amount ?? row.AmountCents, newType,
            at ?? row.TransactedAt, row.MerchantName, row.Description));
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private async Task MergeAsync(TransferApi.Wallets w, Guid a, Guid b)
    {
        var response = await _api.Transfer.Dup.MergeAsync(w.S, a, b);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
    }

    private Task<long> Vcb(TransferApi.Wallets w) => _api.BalanceAsync(w.Vcb);

    // ---- xác nhận ----

    [Fact]
    public async Task T1_SameBankTime_ConfirmedInReverse_KeepsTheLaterBalance()
    {
        var w = await _api.StartAsync();
        var n1 = await _api.NotifyAsync(w, 100_000, _t0, _t0.AddSeconds(5), 900_000);
        var n2 = await _api.NotifyAsync(w, 50_000, _t0, _t0.AddSeconds(40), 850_000);

        await _api.ConfirmAsync(w, n2);
        (await Vcb(w)).Should().Be(850_000);
        await _api.ConfirmAsync(w, n1);

        (await Vcb(w)).Should().Be(850_000, "N1 nhận trước N2 nên số 850.000 đã gồm nó");
    }

    [Fact]
    public async Task T2_SameBankTime_ConfirmedInOrder_FollowsTheBank()
    {
        var w = await _api.StartAsync();
        var n1 = await _api.NotifyAsync(w, 100_000, _t0, _t0.AddSeconds(5), 900_000);
        var n2 = await _api.NotifyAsync(w, 50_000, _t0, _t0.AddSeconds(40), 850_000);

        await _api.ConfirmAsync(w, n1);
        (await Vcb(w)).Should().Be(900_000);
        await _api.ConfirmAsync(w, n2);

        (await Vcb(w)).Should().Be(850_000);
    }

    [Fact]
    public async Task T4_AnOlderHandEntry_AfterABankBalance_IsStillApplied()
    {
        var w = await _api.StartAsync();
        await _api.ConfirmAsync(w, await _api.NotifyAsync(w, 200_000, _t0, _t0, 800_000));

        await SpendAsync(w, w.Vcb, 100_000, _t0.AddHours(-1));

        (await Vcb(w)).Should().Be(700_000, "ngân hàng không xác nhận khoản nhập tay (Quyết định 1)");
    }

    [Fact]
    public async Task T5_EditingTheDateOfAnOlderDraft_DoesNotMakeItsBalanceNewer()
    {
        var w = await _api.StartAsync();
        var n1 = await _api.NotifyAsync(w, 100_000, _t0, _t0.AddSeconds(5), 900_000);
        await _api.ConfirmAsync(w, await _api.NotifyAsync(w, 50_000, _t0.AddHours(1), _t0.AddHours(1), 850_000));

        await PatchAsync(w, n1, at: _t0.AddHours(2));
        await _api.ConfirmAsync(w, n1);

        (await Vcb(w)).Should().Be(850_000);
    }

    [Fact]
    public async Task T6_ADraftMovedToAnotherBanksWallet_IsApplied()
    {
        var w = await _api.StartAsync(vcb: 1_000_000, momo: 0);
        await _api.ConfirmAsync(w, await _api.NotifyAsync(w, 300_000, _t0.AddHours(2), _t0.AddHours(2), 300_000, type: "credit", package: BankBalanceApi.Momo));
        var draft = await _api.NotifyAsync(w, 100_000, _t0.AddHours(1), _t0.AddHours(1), 900_000);

        await PatchAsync(w, draft, account: w.Momo);
        await _api.ConfirmAsync(w, draft);

        (await _api.BalanceAsync(w.Momo)).Should().Be(200_000, "số dư MoMo không thể gồm sự kiện VCB báo");
    }

    // T7 (cùng package, ví khác) không dựng được: uq_financial_accounts_user_package cho mỗi người một ví cho mỗi app ngân hàng. Nhánh thiếu package
    // của vị từ có ở unit test FinancialAccountCoversTests.T7.

    // ---- xoá ----

    /// <summary>T8/T13–T17 dùng chung: N10 (10:00, chi 200.000, còn 800.000) tạo mốc; N955 (09:55, chi 100.000) đến trễ, đã gồm.</summary>
    private async Task<(TransferApi.Wallets W, Guid N10, Guid N955)> AnchoredAsync()
    {
        var w = await _api.StartAsync();
        var n10 = await _api.NotifyAsync(w, 200_000, _t0, _t0.AddSeconds(1), 800_000);
        await _api.ConfirmAsync(w, n10);
        var n955 = await _api.NotifyAsync(w, 100_000, _t0.AddMinutes(-5), _t0.AddMinutes(2), 900_000);
        await _api.ConfirmAsync(w, n955);
        (await Vcb(w)).Should().Be(800_000);
        return (w, n10, n955);
    }

    [Fact]
    public async Task T8_DeletingACoveredTransaction_LeavesTheBankBalance()
    {
        var (w, _, n955) = await AnchoredAsync();

        await DeleteAsync(w, n955);

        (await Vcb(w)).Should().Be(800_000);
    }

    [Fact]
    public async Task T9_DeletingTheAnchoringTransaction_LeavesTheBankBalanceAndTheAnchor()
    {
        var (w, n10, _) = await AnchoredAsync();

        await DeleteAsync(w, n10);

        (await Vcb(w)).Should().Be(800_000);
        (await _api.WalletAsync(w.Vcb)).Covers(await _api.RowAsync(n10)).Should().BeTrue("mốc giữ nguyên");
    }

    /// <summary>T10/T18: thông báo xác nhận khi đã có giao dịch mới hơn → cộng/trừ thường, không mốc.</summary>
    private async Task<(TransferApi.Wallets W, Guid N)> UnanchoredAsync()
    {
        var w = await _api.StartAsync();
        await SpendAsync(w, w.Vcb, 50_000, _t0.AddHours(1));
        var n = await _api.NotifyAsync(w, 100_000, _t0, _t0, 900_000);
        await _api.ConfirmAsync(w, n);
        (await Vcb(w)).Should().Be(850_000);
        return (w, n);
    }

    [Fact]
    public async Task T10_DeletingAnUncoveredBankTransaction_ReversesIt()
    {
        var (w, n) = await UnanchoredAsync();

        await DeleteAsync(w, n);

        (await Vcb(w)).Should().Be(950_000);
    }

    [Fact]
    public async Task T11_DeletingACoveredRefund_LeavesTheBankBalance()
    {
        var w = await _api.StartAsync();
        var shoes = await SpendAsync(w, w.Vcb, 300_000, _t0.AddHours(-1));
        var refund = await _api.NotifyAsync(w, 300_000, _t0, _t0, 1_000_000, type: "credit");
        await _api.ConfirmAsync(w, refund, new { relatedTransactionId = shoes, relation = "Refund" });
        (await Vcb(w)).Should().Be(1_000_000);

        await DeleteAsync(w, refund);

        (await Vcb(w)).Should().Be(1_000_000);
    }

    [Fact]
    public async Task T12_DeletingTheSplitInterestOfACoveredRepayment_LeavesTheBankBalance()
    {
        var w = await _api.StartAsync(vcb: 10_000_000);
        var loan = await _api.BorrowAsync(w);
        var repay = await _api.NotifyAsync(w, 2_060_000, _t0, _t0, 7_940_000, hint: "debt_repayment");
        await _api.ConfirmAsync(w, repay, new { loanId = loan });
        (await Vcb(w)).Should().Be(7_940_000);

        await DeleteAsync(w, await _api.InterestOfAsync(repay));

        (await Vcb(w)).Should().Be(7_940_000);
    }

    // ---- sửa ----

    [Fact]
    public async Task T13_ChangingTheAmountOfACoveredTransaction_LeavesTheBankBalanceAndItsBankNumber()
    {
        var (w, _, n955) = await AnchoredAsync();

        await PatchAsync(w, n955, amount: 90_000);

        (await Vcb(w)).Should().Be(800_000);
        (await _api.RowAsync(n955)).BalanceAfterCents.Should().Be(900_000, "số ngân hàng báo trên dòng không bị ghi đè");
    }

    [Fact]
    public async Task T14_ChangingTheDirectionOfACoveredTransaction_LeavesTheBankBalance()
    {
        var (w, _, n955) = await AnchoredAsync();

        await PatchAsync(w, n955, type: TransactionType.Credit);

        (await Vcb(w)).Should().Be(800_000);
    }

    [Fact]
    public async Task T15_ChangingTheDateOfACoveredTransaction_LeavesTheBankBalance()
    {
        var (w, _, n955) = await AnchoredAsync();

        await PatchAsync(w, n955, at: _t0.AddHours(2));

        (await Vcb(w)).Should().Be(800_000);
    }

    [Fact]
    public async Task T16_MovingACoveredTransactionToCash_LeavesTheBankAndChargesTheCash()
    {
        var (w, _, n955) = await AnchoredAsync();
        var cash = await _api.BalanceAsync(w.Cash);

        await PatchAsync(w, n955, account: w.Cash);

        (await Vcb(w)).Should().Be(800_000);
        (await _api.BalanceAsync(w.Cash)).Should().Be(cash - 100_000);
    }

    [Fact]
    public async Task T17_MovingTheAnchoringTransaction_LeavesTheBankAndDropsItsAnchor()
    {
        var (w, n10, n955) = await AnchoredAsync();
        var cash = await _api.BalanceAsync(w.Cash);

        await PatchAsync(w, n10, account: w.Cash);

        (await Vcb(w)).Should().Be(800_000);
        (await _api.WalletAsync(w.Vcb)).Covers(await _api.RowAsync(n955)).Should().BeFalse("mốc của ví cũ đã bị xoá");
        (await _api.BalanceAsync(w.Cash)).Should().Be(cash - 200_000);
    }

    [Fact]
    public async Task T18_EditingAnUncoveredBankTransaction_RevertsAndApplies()
    {
        var (w, n) = await UnanchoredAsync();

        await PatchAsync(w, n, amount: 120_000);

        (await Vcb(w)).Should().Be(830_000);
    }

    // ---- thứ tự sự kiện ngân hàng khi lấy số (Greptile PR #55, nhận xét 4759660272) ----

    private static readonly TimeSpan Vn = TimeSpan.FromHours(7);

    /// <summary>Hôm qua, giờ Việt Nam: giờ ngân hàng cố định để đúng độ chính xác (giây / chỉ ngày) mà không rơi vào tương lai.</summary>
    private static DateTimeOffset YesterdayVn(int hour, int minute, int second)
    {
        var today = DateTimeOffset.UtcNow.ToOffset(Vn);
        return new DateTimeOffset(today.Year, today.Month, today.Day, hour, minute, second, Vn).AddDays(-1);
    }

    [Fact]
    public async Task T27_ADateOnlyNoticeReceivedAfterAConfirmedOne_IsAppliedAndAdoptsTheNewBankBalance()
    {
        var w = await _api.StartAsync();
        var first = await _api.NotifyAsync(w, 100_000, YesterdayVn(10, 0, 30), YesterdayVn(10, 1, 0), 900_000);
        await _api.ConfirmAsync(w, first);
        var dateOnly = await _api.NotifyAsync(w, 50_000, YesterdayVn(0, 0, 0), YesterdayVn(11, 0, 0), 800_000);

        await _api.ConfirmAsync(w, dateOnly);

        (await Vcb(w)).Should().Be(800_000, "chỉ ghi ngày, nhận sau: là sự kiện mới hơn, nên lấy số ngân hàng mới");
        (await _api.WalletAsync(w.Vcb)).BankBalanceTransactionId.Should().Be(dateOnly, "mốc chuyển sang thông báo mới");
    }

    [Fact]
    public async Task T28_AGenuinelyOlderNotice_AfterANewerConfirmedEntry_IsAppliedButDoesNotAdopt()
    {
        var w = await _api.StartAsync();
        await SpendAsync(w, w.Vcb, 30_000, YesterdayVn(10, 0, 30));   // nhập tay mới hơn, ví chưa có mốc
        var older = await _api.NotifyAsync(w, 100_000, YesterdayVn(9, 0, 15), YesterdayVn(9, 1, 0), 900_000);

        await _api.ConfirmAsync(w, older);

        (await Vcb(w)).Should().Be(870_000, "khoảng của thông báo kết thúc trước khoản đã xác nhận: không lấy số cũ, chỉ trừ tiền");
        (await _api.WalletAsync(w.Vcb)).BankBalanceAsOf.Should().BeNull();
    }

    // ---- gộp ----

    [Fact]
    public async Task T19_MergingACashEntryWithACoveredBankDraft_DoesNotChargeTheBankAgain()
    {
        var w = await _api.StartAsync();
        var cash = await _api.BalanceAsync(w.Cash);
        var manual = await SpendAsync(w, w.Cash, 100_000, _t0.AddMinutes(-10));
        var notice = await _api.NotifyAsync(w, 100_000, _t0.AddMinutes(-10), _t0.AddMinutes(-9), 900_000);
        await _api.ConfirmAsync(w, await _api.NotifyAsync(w, 50_000, _t0, _t0, 850_000));   // mốc mới hơn đã gồm khoản 100.000

        await MergeAsync(w, manual, notice);

        (await _api.BalanceAsync(w.Cash)).Should().Be(cash, "khoản nhập nhầm vào tiền mặt được trả lại");
        (await Vcb(w)).Should().Be(850_000, "số ngân hàng đã gồm khoản này");
    }

    [Fact]
    public async Task T20_MergingAnEntryAfterTheBankBalanceWithItsCoveredNotice_EndsAtTheBankBalance()
    {
        var w = await _api.StartAsync();
        await _api.ConfirmAsync(w, await _api.NotifyAsync(w, 200_000, _t0, _t0, 800_000));
        var manual = await SpendAsync(w, w.Vcb, 100_000, _t0.AddMinutes(-10));
        var notice = await _api.NotifyAsync(w, 100_000, _t0.AddMinutes(-10), _t0.AddMinutes(1), 900_000);
        await _api.ConfirmAsync(w, notice);
        (await Vcb(w)).Should().Be(700_000);

        await MergeAsync(w, manual, notice);

        (await Vcb(w)).Should().Be(800_000);
    }

    [Fact]
    public async Task T21_MergingWithALoanRowThatSplitInterest_GivesBackTheFullAmount()
    {
        var w = await _api.StartAsync();
        var loan = await _api.BorrowAsync(w, principal: 100_000);
        var first = await _api.NotifyAsync(w, 110_000, _t0, _t0, balanceAfter: null);
        await _api.ConfirmAsync(w, first);
        var second = await _api.NotifyAsync(w, 110_000, _t0.AddMinutes(1), _t0.AddMinutes(1), balanceAfter: null, hint: "debt_repayment");
        // Người dùng nói "không trùng" để gắn được khoản vay, rồi sau đó lại gộp hai dòng (G15).
        (await _api.Transfer.Dup.NotDuplicateAsync(w.S, second)).StatusCode.Should().Be(HttpStatusCode.OK);
        await _api.ConfirmAsync(w, second, new { loanId = loan });
        (await Vcb(w)).Should().Be(780_000);

        await MergeAsync(w, first, second);

        (await Vcb(w)).Should().Be(890_000, "một sự kiện ngân hàng 110.000 = gốc 100.000 + lãi 10.000");
    }

    // ---- gộp vào chuyển ví ----

    [Fact]
    public async Task T22_MergingAnAdoptedNoticeIntoAHandTransfer_KeepsTheBankBalance()
    {
        var w = await _api.StartAsync(vcb: 1_000_000, momo: 0);
        var transfer = await _api.Transfer.ManualTransferAsync(w, w.Vcb, w.Momo, 500_000, _t0.AddMinutes(-10));
        var notice = await _api.NotifyAsync(w, 510_000, _t0, _t0, 490_000);
        await _api.ConfirmAsync(w, notice);
        (await Vcb(w)).Should().Be(490_000);

        await MergeAsync(w, transfer, notice);

        (await Vcb(w)).Should().Be(490_000);
        (await _api.BalanceAsync(w.Momo)).Should().Be(500_000);
        (await FeesAsync(w)).Should().Be(1, "phí vẫn là chi tiêu thật, chỉ không trừ ví lần nữa vì số ngân hàng đã gồm nó");
    }

    [Fact]
    public async Task T22b_TheFeeRowOfACoveredNotice_IsCoveredToo_DeletingOrEditingItLeavesTheBank()
    {
        var w = await _api.StartAsync(vcb: 1_000_000, momo: 0);
        var transfer = await _api.Transfer.ManualTransferAsync(w, w.Vcb, w.Momo, 500_000, _t0.AddMinutes(-10));
        var notice = await _api.NotifyAsync(w, 510_000, _t0, _t0, 490_000);
        await _api.ConfirmAsync(w, notice);
        await MergeAsync(w, transfer, notice);
        var fee = await Base.WithDbAsync(db => db.Transactions.Where(t => t.UserId == w.UserId && t.Description == "Phí giao dịch").Select(t => t.Id).SingleAsync());
        (await Vcb(w)).Should().Be(490_000);

        await PatchAsync(w, fee, amount: 7_000);
        (await Vcb(w)).Should().Be(490_000, "sửa số tiền phí đã gồm trong số ngân hàng không đổi ví");

        await DeleteAsync(w, fee);
        (await Vcb(w)).Should().Be(490_000, "xoá phí đã gồm trong số ngân hàng không đổi ví");
    }

    [Fact]
    public async Task T23_MergingAnUnadoptedConfirmedNotice_ChargesTheFee()
    {
        var w = await _api.StartAsync(vcb: 1_000_000, momo: 0);
        var transfer = await _api.Transfer.ManualTransferAsync(w, w.Vcb, w.Momo, 500_000, _t0.AddMinutes(10));
        var notice = await _api.NotifyAsync(w, 510_000, _t0, _t0, 490_000);
        await _api.ConfirmAsync(w, notice);
        (await Vcb(w)).Should().Be(-10_000);

        await MergeAsync(w, transfer, notice);

        (await Vcb(w)).Should().Be(490_000);
        (await FeesAsync(w)).Should().Be(1);
    }

    [Fact]
    public async Task T24_MergingAnUncoveredDraftNotice_ChargesTheFee()
    {
        var w = await _api.StartAsync(vcb: 1_000_000, momo: 0);
        var transfer = await _api.Transfer.ManualTransferAsync(w, w.Vcb, w.Momo, 500_000, _t0.AddMinutes(-10));
        var notice = await _api.NotifyAsync(w, 510_000, _t0, _t0, 490_000);

        await MergeAsync(w, transfer, notice);

        (await Vcb(w)).Should().Be(490_000);
        (await FeesAsync(w)).Should().Be(1);
    }

    private Task<int> FeesAsync(TransferApi.Wallets w)
        => Base.WithDbAsync(db => db.Transactions.CountAsync(t => t.UserId == w.UserId && t.Description == "Phí giao dịch"));

    // ---- chuyển đổi, khoản vay ----

    [Fact]
    public async Task T25_ConvertingACoveredDebitWithACreditDraft_LeavesTheSourceAndCreditsTheTarget()
    {
        var w = await _api.StartAsync(vcb: 1_000_000, momo: 0);
        var debit = await _api.NotifyAsync(w, 200_000, _t0, _t0, 800_000, hint: "transfer");
        await _api.ConfirmAsync(w, debit);
        var credit = await _api.NotifyAsync(w, 200_000, _t0, _t0.AddSeconds(30), 200_000, type: "credit", package: BankBalanceApi.Momo, hint: "transfer");

        (await _api.Transfer.ConvertAsync(w.S, debit, w.Momo, credit)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await Vcb(w)).Should().Be(800_000);
        (await _api.BalanceAsync(w.Momo)).Should().Be(200_000);
    }

    /// <summary>Greptile PR #55: chuyển khoản luôn mang khoá của thông báo TIỀN RA ở vế nguồn, dù dòng nào được giữ lại.</summary>
    [Fact]
    public async Task ConvertingWhenTheEarlierCreditSurvives_TheTransferCarriesTheDebitsKey()
    {
        var w = await _api.StartAsync(vcb: 1_000_000, momo: 0);
        var credit = await _api.NotifyAsync(w, 200_000, _t0, _t0, 200_000, type: "credit", package: BankBalanceApi.Momo, hint: "transfer");
        await _api.ConfirmAsync(w, credit);
        var debit = await _api.NotifyAsync(w, 200_000, _t0, _t0.AddSeconds(30), 800_000, hint: "transfer");
        await _api.ConfirmAsync(w, debit);
        await _api.ConfirmAsync(w, await _api.NotifyAsync(w, 50_000, _t0.AddHours(1), _t0.AddHours(1), 750_000));   // mốc VCB mới hơn: đã gồm khoản 200.000
        (await Vcb(w)).Should().Be(750_000);

        var response = await _api.Transfer.ConvertAsync(w.S, debit, w.Momo, credit);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var transfer = (await TransferApi.ConversionAsync(response)).Transfer.Id;
        transfer.Should().Be(credit, "bên tiền vào tạo trước, cả hai đã xác nhận: nó được giữ");

        await DeleteAsync(w, transfer);

        (await Vcb(w)).Should().Be(750_000, "số VCB đã gồm khoản chuyển đi");
    }

    [Fact]
    public async Task AHandTransferMergedWithTheCreditNoticeFirst_TakesTheDebitsKeyFromTheLaterDebitNotice()
    {
        var w = await _api.StartAsync(vcb: 1_000_000, momo: 0);
        var transfer = await _api.Transfer.ManualTransferAsync(w, w.Vcb, w.Momo, 200_000, _t0.AddMinutes(-10));
        var credit = await _api.NotifyAsync(w, 200_000, _t0, _t0, 200_000, type: "credit", package: BankBalanceApi.Momo);
        await MergeAsync(w, transfer, credit);
        var debit = await _api.NotifyAsync(w, 200_000, _t0, _t0.AddSeconds(30), 800_000);
        await MergeAsync(w, transfer, debit);
        await _api.ConfirmAsync(w, await _api.NotifyAsync(w, 50_000, _t0.AddHours(1), _t0.AddHours(1), 750_000));
        (await Vcb(w)).Should().Be(750_000);

        await DeleteAsync(w, transfer);

        (await Vcb(w)).Should().Be(750_000, "số VCB đã gồm khoản chuyển đi");
    }

    /// <summary>
    /// PR #55 (Greptile): chuyển khoản tay chỉ gộp thông báo tiền vào thì vế nguồn không có khoá sự kiện. Chuyển vế nguồn sang một ví ngân hàng khác
    /// có mốc muộn hơn: ví cũ được hoàn, ví mới bị trừ đúng số tiền (không có khoá thì không bao giờ "đã gồm").
    /// </summary>
    [Fact]
    public async Task MovingTheSourceOfAKeylessTransfer_ToAnAnchoredWallet_ChargesTheNewWallet()
    {
        var w = await _api.StartAsync(vcb: 1_000_000, momo: 0);
        var zalo = await _api.Transfer.AccountAsync(w.S, "ZaloPay", AccountType.EWallet, "zalopay", 0);
        var transfer = await _api.Transfer.ManualTransferAsync(w, w.Vcb, w.Momo, 200_000, _t0.AddMinutes(-10));
        await MergeAsync(w, transfer, await _api.NotifyAsync(w, 200_000, _t0, _t0, 200_000, type: "credit", package: BankBalanceApi.Momo));
        await _api.ConfirmAsync(w, await _api.NotifyAsync(w, 300_000, _t0.AddHours(1), _t0.AddHours(1), 300_000, type: "credit", package: "vn.com.vng.zalopay"));
        (await Vcb(w)).Should().Be(800_000);
        (await _api.BalanceAsync(zalo)).Should().Be(300_000);

        var row = await _api.RowAsync(transfer);
        var response = await Base.SendAsync(HttpMethod.Patch, $"/api/v1/transactions/{transfer}", w.S.Token, new UpdateTransactionRequest(
            zalo, w.Momo, null, row.AmountCents, TransactionType.Transfer, row.TransactedAt, row.MerchantName, row.Description));
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());

        (await Vcb(w)).Should().Be(1_000_000, "ví nguồn cũ được hoàn");
        (await _api.BalanceAsync(zalo)).Should().Be(100_000, "ví nguồn mới bị trừ: số ZaloPay không thể gồm khoản chuyển này");
    }

    /// <summary>
    /// PR #55 (MergeTransactionsCommand: hỏi Covers cho cả hai dòng thay vì tự chọn "bên ngân hàng" bằng IsBankReported). Hai thông báo của cùng một
    /// sự kiện, đều là nháp và đều do ngân hàng báo: bên giữ lại (tạo trước) có khoá MUỘN hơn mốc, bên bị gộp có khoá SỚM hơn mốc. Sự kiện đã nằm trong
    /// số dư lấy từ ngân hàng (qua bên bị gộp), nên gộp không được trừ ví lần nữa. Chọn theo IsBankReported thì lấy bên giữ lại và trừ thêm.
    /// </summary>
    [Fact]
    public async Task MergingTwoBankRows_OneCoveredOneNot_DoesNotChargeTheCoveredEventAgain()
    {
        var w = await _api.StartAsync();
        var later = await _api.NotifyAsync(w, 100_000, _t0.AddHours(2), _t0.AddHours(2), balanceAfter: null);   // tạo trước → bên giữ lại
        var earlier = await _api.NotifyAsync(w, 100_000, _t0, _t0, balanceAfter: null);
        await _api.ConfirmAsync(w, await _api.NotifyAsync(w, 100_000 + 1, _t0.AddHours(1), _t0.AddHours(1), 900_000));   // mốc giữa hai khoá
        (await Vcb(w)).Should().Be(900_000);
        (await _api.RowAsync(later)).CreatedAt.Should().BeBefore((await _api.RowAsync(earlier)).CreatedAt);

        await MergeAsync(w, later, earlier);

        (await _api.RowAsync(later)).DeletedAt.Should().BeNull("bên tạo trước được giữ lại");
        (await Vcb(w)).Should().Be(900_000, "sự kiện đã nằm trong số 900.000 qua thông báo có khoá sớm hơn mốc");

        // Greptile PR #55: bên giữ lại phải mang khoá đã làm gộp không trừ ví; nếu không, xoá nó cộng lại 100.000.
        await DeleteAsync(w, later);
        (await Vcb(w)).Should().Be(900_000, "bên giữ lại mang khoá đã gồm của bên bị gộp, nên xoá nó không đổi ví");
    }

    /// <summary>
    /// Đường ① (gộp thông báo tiền vào vào chuyển ví tay, không mang khoá): ví ĐÍCH đã lấy số ngân hàng từ chính thông báo đó (nó là giao dịch tạo mốc
    /// của MoMo). Sau khi gộp, sửa số tiền hay xoá chuyển ví thì số MoMo ngân hàng báo vẫn là sự thật, nên ví đích không được tính lại.
    /// Chuyển ví mang khoá của thông báo tiền vào (CopyKey); vị từ phân biệt vế bằng package (mỗi user một ví sống cho mỗi package).
    /// </summary>
    private async Task<(TransferApi.Wallets W, Guid Transfer)> TransferWhoseCreditAnchorsTheTargetAsync()
    {
        var w = await _api.StartAsync(vcb: 1_000_000, momo: 0);
        var transfer = await _api.Transfer.ManualTransferAsync(w, w.Vcb, w.Momo, 200_000, _t0.AddMinutes(-10));
        var credit = await _api.NotifyAsync(w, 200_000, _t0, _t0, 200_000, type: "credit", package: BankBalanceApi.Momo);
        await _api.ConfirmAsync(w, credit);
        (await _api.WalletAsync(w.Momo)).Covers(await _api.RowAsync(credit)).Should().BeTrue("thông báo tiền vào tạo mốc của MoMo");
        await MergeAsync(w, transfer, credit);
        (await _api.BalanceAsync(w.Momo)).Should().Be(200_000);
        (await Vcb(w)).Should().Be(800_000);
        return (w, transfer);
    }

    [Fact]
    public async Task Path1_EditingTheAmountOfATransferWhoseCreditAnchorsTheTarget_LeavesTheTarget()
    {
        var (w, transfer) = await TransferWhoseCreditAnchorsTheTargetAsync();
        var row = await _api.RowAsync(transfer);

        var response = await Base.SendAsync(HttpMethod.Patch, $"/api/v1/transactions/{transfer}", w.S.Token, new UpdateTransactionRequest(
            w.Vcb, w.Momo, null, 150_000, TransactionType.Transfer, row.TransactedAt, row.MerchantName, row.Description));
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());

        (await _api.BalanceAsync(w.Momo)).Should().Be(200_000, "số MoMo ngân hàng đã báo gồm khoản 200.000 thật");
        (await Vcb(w)).Should().Be(850_000, "VCB chưa có thông báo nào: áp chênh lệch 200.000 → 150.000");
    }

    [Fact]
    public async Task Path1_DeletingATransferWhoseCreditAnchorsTheTarget_LeavesTheTarget()
    {
        var (w, transfer) = await TransferWhoseCreditAnchorsTheTargetAsync();

        await DeleteAsync(w, transfer);

        (await _api.BalanceAsync(w.Momo)).Should().Be(200_000, "số MoMo ngân hàng đã báo gồm khoản 200.000 thật");
        (await Vcb(w)).Should().Be(1_000_000, "VCB chưa có thông báo nào: được hoàn");
    }

    /// <summary>
    /// Chuyển đổi CẶP (có cả thông báo tiền ra VCB lẫn tiền vào MoMo, MoMo đã lấy số từ thông báo tiền vào): Transfer chỉ mang MỘT khoá (của chiều tiền
    /// ra), nên vế đích MoMo không được nhận ra là "đã gồm" khi sửa số tiền hay xoá.
    /// </summary>
    private async Task<(TransferApi.Wallets W, Guid Transfer)> PairConversionWithAnchoredTargetAsync()
    {
        var w = await _api.StartAsync(vcb: 1_000_000, momo: 0);
        var credit = await _api.NotifyAsync(w, 200_000, _t0, _t0, 200_000, type: "credit", package: BankBalanceApi.Momo, hint: "transfer");
        await _api.ConfirmAsync(w, credit);
        var debit = await _api.NotifyAsync(w, 200_000, _t0, _t0.AddSeconds(30), 800_000, hint: "transfer");
        await _api.ConfirmAsync(w, debit);
        var response = await _api.Transfer.ConvertAsync(w.S, debit, w.Momo, credit);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        (await Vcb(w)).Should().Be(800_000);
        (await _api.BalanceAsync(w.Momo)).Should().Be(200_000);
        return (w, (await TransferApi.ConversionAsync(response)).Transfer.Id);
    }

    private const string OneKeyForTwoLegs = "Một khoá cho hai vế: Transfer chỉ mang khoá của chiều tiền ra, vế đích đã lấy số từ thông báo tiền vào không được nhận ra. Xử lý ở PR riêng (khoá thứ hai).";

    [Fact(Skip = OneKeyForTwoLegs)]
    public async Task PairConversion_EditingTheAmount_LeavesBothAnchoredWallets()
    {
        var (w, transfer) = await PairConversionWithAnchoredTargetAsync();
        var row = await _api.RowAsync(transfer);

        var response = await Base.SendAsync(HttpMethod.Patch, $"/api/v1/transactions/{transfer}", w.S.Token, new UpdateTransactionRequest(
            w.Vcb, w.Momo, null, 150_000, TransactionType.Transfer, row.TransactedAt, row.MerchantName, row.Description));
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());

        (await Vcb(w)).Should().Be(800_000);
        (await _api.BalanceAsync(w.Momo)).Should().Be(200_000);
    }

    [Fact(Skip = OneKeyForTwoLegs)]
    public async Task PairConversion_Deleting_LeavesBothAnchoredWallets()
    {
        var (w, transfer) = await PairConversionWithAnchoredTargetAsync();

        await DeleteAsync(w, transfer);

        (await Vcb(w)).Should().Be(800_000);
        (await _api.BalanceAsync(w.Momo)).Should().Be(200_000);
    }

    /// <summary>
    /// PR #55, có chủ đích: dòng notification CŨ không có log được migration điền khoá nhưng KHÔNG điền package (dòng có thể đã đổi ví; điền package
    /// từ ví hiện tại có thể biến nó thành "đã gồm" nhầm). Thiếu package thì không bao giờ "đã gồm", nên sửa số tiền vẫn áp chênh lệch như trước PR,
    /// kể cả khi ví có mốc muộn hơn.
    /// </summary>
    [Fact]
    public async Task ALegacyNotificationRowWithoutAPackage_IsNeverCovered_EditingItAppliesTheDifference()
    {
        var w = await _api.StartAsync();
        var legacy = await Base.WithDbAsync(async db =>
        {
            var row = new FinMate.Domain.Entities.Transaction
            {
                Id = Guid.NewGuid(), UserId = w.UserId, FinancialAccountId = w.Vcb, CategoryId = w.S.Shopping, AmountCents = 100_000,
                TransactionType = TransactionType.Debit, Source = TransactionSource.Notification, Status = TransactionStatus.Confirmed,
                TransactedAt = _t0, CreatedAt = _t0, UpdatedAt = _t0,
            }.WithLegacyBankEventKey();
            db.Transactions.Add(row);
            await db.SaveChangesAsync();
            return row.Id;
        });
        await _api.Transfer.ApplyAsync(w.Vcb, -100_000);
        await _api.ConfirmAsync(w, await _api.NotifyAsync(w, 50_000, _t0.AddHours(1), _t0.AddHours(1), 850_000));   // mốc VCB muộn hơn dòng cũ
        (await Vcb(w)).Should().Be(850_000);
        (await _api.RowAsync(legacy)).BankPackageName.Should().BeNull();

        await PatchAsync(w, legacy, amount: 120_000);

        (await Vcb(w)).Should().Be(830_000, "dòng cũ không có package không bao giờ 'đã gồm': áp chênh lệch −20.000 như trước PR");
    }

    [Fact]
    public async Task T26_ConfirmingACoveredRepaymentWithALoan_LeavesTheWallet_AndItsInterestIsCovered()
    {
        var w = await _api.StartAsync(vcb: 10_000_000);
        var loan = await _api.BorrowAsync(w);
        await _api.ConfirmAsync(w, await _api.NotifyAsync(w, 50_000, _t0.AddHours(1), _t0.AddHours(1), 9_950_000));
        var repay = await _api.NotifyAsync(w, 2_060_000, _t0, _t0, 7_940_000, hint: "debt_repayment");

        await _api.ConfirmAsync(w, repay, new { loanId = loan });
        (await Vcb(w)).Should().Be(9_950_000);

        await DeleteAsync(w, await _api.InterestOfAsync(repay));
        (await Vcb(w)).Should().Be(9_950_000);
    }
}
