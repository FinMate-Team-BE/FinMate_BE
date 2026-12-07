using System.Net;
using System.Net.Http.Json;
using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Entities;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace FinMate.Tests.Integration.Controllers;

/// <summary>
/// Test tích hợp cho vị từ "số ngân hàng đã gồm" (review 2026-12-01): thông báo đi qua đúng <c>POST /notifications/analyze</c> (AI giả), để nháp
/// mang khoá sự kiện như ngoài đời; đọc ví và giao dịch thẳng từ DB.
/// </summary>
internal sealed class BankBalanceApi
{
    public const string Vcb = "com.VCB";
    public const string Momo = "com.mservice.momotransfer";

    public BankBalanceApi(RefundApiFactory factory)
    {
        Transfer = new TransferApi(factory);
    }

    public TransferApi Transfer { get; }

    public RefundApi Base => Transfer.Base;

    private record Analysis(Guid NotificationLogId, string Status, Guid? DraftTransactionId);

    public Task<TransferApi.Wallets> StartAsync(long vcb = 1_000_000, long momo = 0) => Transfer.StartAsync(vcb, momo);

    /// <summary>Một thông báo ngân hàng; trả id nháp. <paramref name="bankAt"/> null: AI không đọc được thời điểm (lùi về lúc nhận).</summary>
    public async Task<Guid> NotifyAsync(
        TransferApi.Wallets w, long amount, DateTimeOffset? bankAt, DateTimeOffset receivedAt, long? balanceAfter, string type = "debit", string package = Vcb,
        string category = "shopping", string? hint = null, string? merchant = "Cửa hàng", string description = "Giao dịch")
    {
        FakeAIServiceClient.SetScenario(package, new AnalyzeResponse(
            "financial",
            new ClassifierResult("financial", 0.97),
            new ExtractionResult(amount, type, merchant, description, bankAt, balanceAfter, 0.95, hint),
            new CategorizationResult(type == "debit" ? category : "income", 0.95),
            new DuplicateResult(false, null),
            new ModelVersions("1", "1", "1"),
            10));
        var response = await Base.SendAsync(HttpMethod.Post, "/api/v1/notifications/analyze", w.S.Token, new
        {
            packageName = package,
            notificationTitle = package,
            notificationBody = $"So tien {amount} {Guid.NewGuid():N}",
            receivedAt,
        });
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var analysis = (await response.Content.ReadFromJsonAsync<RefundApi.Envelope<Analysis>>(RefundApi.JsonOptions))!.Data;
        analysis.DraftTransactionId.Should().NotBeNull($"thông báo phải tạo nháp (trạng thái {analysis.Status})");
        return analysis.DraftTransactionId!.Value;
    }

    public async Task ConfirmAsync(TransferApi.Wallets w, Guid draft, object? body = null)
    {
        var response = await Base.ConfirmAsync(w.S, draft, body);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
    }

    public Task<Transaction> RowAsync(Guid id)
        => Base.WithDbAsync(db => db.Transactions.IgnoreQueryFilters().AsNoTracking().SingleAsync(t => t.Id == id));

    public Task<FinancialAccount> WalletAsync(Guid id)
        => Base.WithDbAsync(db => db.FinancialAccounts.AsNoTracking().SingleAsync(a => a.Id == id));

    public Task<long> BalanceAsync(Guid id) => Base.BalanceAsync(id);

    /// <summary>Khoản vay 2.000.000, lãi 12%/năm, bắt đầu 90 ngày trước: trả 2.060.000 hôm nay thì tách 60.000 tiền lãi.</summary>
    public async Task<Guid> BorrowAsync(TransferApi.Wallets w, long principal = 2_000_000)
    {
        var response = await Base.SendAsync(HttpMethod.Post, "/api/v1/loans", w.S.Token, new
        {
            direction = "borrow", title = "Vay", counterparty = "Nam", principalCents = principal, interestRatePercentYear = 12,
            startDate = FinMate.Application.Common.VietnamTime.Today().AddDays(-90),
        });
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var body = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>(RefundApi.JsonOptions);
        return body.GetProperty("data").GetProperty("id").GetGuid();
    }

    /// <summary>Giao dịch lãi đã tách ra khỏi <paramref name="principal"/> khi gắn khoản vay.</summary>
    public Task<Guid> InterestOfAsync(Guid principal)
        => Base.WithDbAsync(db => db.LoanRepayments.Where(r => r.TransactionId == principal).Select(r => r.InterestTransactionId!.Value).SingleAsync());
}
