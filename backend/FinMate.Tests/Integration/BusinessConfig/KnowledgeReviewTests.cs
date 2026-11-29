using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FinMate.Application.Common;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Ops;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Infrastructure.Persistence;
using FinMate.Tests.Integration.Controllers;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace FinMate.Tests.Integration.BusinessConfig;

/// <summary>
/// Phase 95 §8 + S3: backend ghi người gửi tài liệu tri thức (AI Service không nhận id), người duyệt / từ chối khác người gửi, quyền duyệt đọc từ DB,
/// tài liệu mới không có dòng ghi thì không duyệt được, và ghi hỏng sau khi AI Service đã nhận thì tài liệu bị gỡ và người gửi nhận lỗi.
/// AI Service là bản giả trả lời theo đường dẫn.
/// </summary>
[Collection("Integration")]
public class KnowledgeReviewTests : IClassFixture<AuthApiFactory>
{
    private const string Base = "/api/v1/admin/knowledge";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private sealed class FakeAi : IAiRulesAdminClient
    {
        public List<AiRulesRequest> Calls { get; } = [];

        /// <summary>id tài liệu → created_at mà <c>GET documents/{id}</c> trả về.</summary>
        public Dictionary<Guid, DateTimeOffset> CreatedAt { get; } = [];

        /// <summary>Trạng thái từng tài liệu như AI Service giữ; tài liệu chưa biết là Draft. Chuyển trạng thái theo đúng luật của ai-service (store.TRANSITIONS).</summary>
        public Dictionary<Guid, string> Status { get; } = [];

        public Guid NextId { get; set; } = Guid.NewGuid();

        /// <summary>Chạy ngay sau khi AI Service đổi trạng thái (để mô phỏng backend hỏng SAU khi AI Service đã làm).</summary>
        public Action<AiRulesRequest>? AfterTransition { get; set; }

        /// <summary>Lượt đổi trạng thái kế tiếp không tới được AI Service (mạng / timeout), tài liệu giữ nguyên.</summary>
        public bool FailNextTransition { get; set; }

        private string StatusOf(Guid id) => Status.TryGetValue(id, out var status) ? status : "Draft";

        public Task<JsonElement?> SendAsync(AiRulesRequest request, CancellationToken ct = default)
        {
            lock (Calls)
            {
                Calls.Add(request);
            }

            string json;
            var segments = request.Path.Split('/');
            if (request.Method == HttpMethod.Post && request.Path == "documents")
            {
                Status[NextId] = "Draft";
                json = $$"""{"id":"{{NextId}}","status":"Draft","chunks":2}""";
            }
            else if (request.Method == HttpMethod.Get && request.Path == "documents")
            {
                var items = string.Join(",", CreatedAt.Keys.Select(id => $$"""{"id":"{{id}}","title":"t","status":"{{StatusOf(id)}}"}"""));
                json = $$"""{"total":{{CreatedAt.Count}},"items":[{{items}}]}""";
            }
            else if (request.Method == HttpMethod.Get && segments is ["documents", var idText])
            {
                var id = Guid.Parse(idText);
                var created = CreatedAt.TryGetValue(id, out var at) ? $$""","created_at":"{{at:O}}" """ : string.Empty;
                json = $$"""{"id":"{{id}}","status":"{{StatusOf(id)}}"{{created}}}""";
            }
            else if (request.Method == HttpMethod.Post && segments is ["documents", var docText, var action])
            {
                var id = Guid.Parse(docText);
                if (FailNextTransition)
                {
                    FailNextTransition = false;
                    throw new AIServiceUnavailableException("AI Service không phản hồi.");
                }

                var from = StatusOf(id);
                var to = (action, from) switch
                {
                    ("approve", "Draft") => "Approved",
                    ("reject", "Draft") => "Retired",
                    ("retire", "Draft" or "Approved") => "Retired",
                    _ => throw new AiRuleException(409, "AI_RULE_ERROR", "AI Service từ chối yêu cầu."),
                };
                Status[id] = to;
                AfterTransition?.Invoke(request);
                json = $$"""{"id":"{{id}}","status":"{{to}}"}""";
            }
            else
            {
                json = """{"ok":true}""";
            }

            return Task.FromResult<JsonElement?>(JsonDocument.Parse(json).RootElement.Clone());
        }
    }

    /// <summary>Kho ghi người gửi hỏng ở lần thêm: mô phỏng DB lỗi ngay sau khi AI Service đã nhận tài liệu.</summary>
    private sealed class FailingReviews(IKnowledgeReviewRepository inner) : IKnowledgeReviewRepository
    {
        public Task<KnowledgeReview?> GetAsync(Guid documentId, CancellationToken ct = default) => inner.GetAsync(documentId, ct);
        public Task<IReadOnlyDictionary<Guid, KnowledgeReview>> GetManyAsync(IReadOnlyCollection<Guid> documentIds, CancellationToken ct = default) => inner.GetManyAsync(documentIds, ct);
        public Task AddAsync(KnowledgeReview review, CancellationToken ct = default) => throw new DbUpdateException("giả lập DB lỗi");
        public Task SaveChangesAsync(CancellationToken ct = default) => inner.SaveChangesAsync(ct);
        public Task<DateTimeOffset?> GetTrackedSinceAsync(CancellationToken ct = default) => inner.GetTrackedSinceAsync(ct);
        public Task RunInTransactionAsync(Func<Task> work, CancellationToken ct = default) => inner.RunInTransactionAsync(work, ct);
    }

    /// <summary>Lần lưu kế tiếp hỏng khi <paramref name="fail"/> trả true: mô phỏng DB lỗi khi hoàn tất, sau khi AI Service đã đổi trạng thái.</summary>
    private sealed class FlakyCompletionReviews(IKnowledgeReviewRepository inner, Func<bool> fail, Func<Task>? onGet = null) : IKnowledgeReviewRepository
    {
        public async Task<KnowledgeReview?> GetAsync(Guid documentId, CancellationToken ct = default)
        {
            var found = await inner.GetAsync(documentId, ct);
            if (onGet is not null)
            {
                await onGet();
            }

            return found;
        }

        public Task RunInTransactionAsync(Func<Task> work, CancellationToken ct = default) => inner.RunInTransactionAsync(work, ct);
        public Task<IReadOnlyDictionary<Guid, KnowledgeReview>> GetManyAsync(IReadOnlyCollection<Guid> documentIds, CancellationToken ct = default) => inner.GetManyAsync(documentIds, ct);
        public Task AddAsync(KnowledgeReview review, CancellationToken ct = default) => inner.AddAsync(review, ct);
        public Task SaveChangesAsync(CancellationToken ct = default) => fail() ? throw new DbUpdateException("giả lập DB lỗi khi hoàn tất") : inner.SaveChangesAsync(ct);
        public Task<DateTimeOffset?> GetTrackedSinceAsync(CancellationToken ct = default) => inner.GetTrackedSinceAsync(ct);
    }

    /// <summary>Ghi audit thật rồi ném lỗi khi <paramref name="fail"/> trả true: dòng audit chỉ còn nếu nó KHÔNG nằm cùng giao dịch với dòng review.</summary>
    private sealed class FlakyAudit(IAuditLogService inner, Func<string, bool> fail) : IAuditLogService
    {
        public async Task LogAsync(string eventType, Guid? userId, string? ipAddress = null, object? metadata = null, CancellationToken ct = default)
        {
            await inner.LogAsync(eventType, userId, ipAddress, metadata, ct);
            if (fail(eventType))
            {
                throw new DbUpdateException("giả lập ghi audit lỗi");
            }
        }
    }

    private readonly AuthApiFactory _base;
    private readonly FakeAi _ai = new();

    public KnowledgeReviewTests(AuthApiFactory factory)
    {
        _base = factory;
    }

    private WebApplicationFactory<FinMate.API.Program> Factory(bool failingReviews = false)
        => Factory(failingReviews ? inner => new FailingReviews(inner) : null);

    private WebApplicationFactory<FinMate.API.Program> Factory(
        Func<IKnowledgeReviewRepository, IKnowledgeReviewRepository>? wrap, Func<string, bool>? failAudit = null)
        => _base.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IAiRulesAdminClient>();
            services.AddSingleton<IAiRulesAdminClient>(_ai);
            if (failAudit is not null)
            {
                services.AddScoped<FinMate.Infrastructure.ExternalServices.AuditLogService>();
                services.RemoveAll<IAuditLogService>();
                services.AddScoped<IAuditLogService>(sp => new FlakyAudit(sp.GetRequiredService<FinMate.Infrastructure.ExternalServices.AuditLogService>(), failAudit));
            }

            if (wrap is not null)
            {
                services.AddScoped<FinMate.Infrastructure.Persistence.Repositories.KnowledgeReviewRepository>();
                services.RemoveAll<IKnowledgeReviewRepository>();
                services.AddScoped<IKnowledgeReviewRepository>(sp => wrap(sp.GetRequiredService<FinMate.Infrastructure.Persistence.Repositories.KnowledgeReviewRepository>()));
            }
        }));

    /// <summary>Factory mà lần lưu ngay sau khi AI Service đổi trạng thái sẽ hỏng (một lần).</summary>
    private WebApplicationFactory<FinMate.API.Program> FactoryFailingNextCompletion()
    {
        var failNext = false;
        _ai.AfterTransition = _ => failNext = true;
        return Factory(inner => new FlakyCompletionReviews(inner, () =>
        {
            var fail = failNext;
            failNext = false;
            return fail;
        }));
    }

    private static async Task AgeIntentAsync(WebApplicationFactory<FinMate.API.Program> factory, Guid documentId)
    {
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<FinMateDbContext>().Database
            .ExecuteSqlInterpolatedAsync($"UPDATE knowledge_reviews SET pending_at = now() - interval '1 hour' WHERE document_id = {documentId}");
    }

    private static async Task<List<AuditLog>> AuditsAsync(WebApplicationFactory<FinMate.API.Program> factory, string eventType, Guid documentId)
    {
        using var scope = factory.Services.CreateScope();
        var all = await scope.ServiceProvider.GetRequiredService<FinMateDbContext>().AuditLogs.AsNoTracking().Where(a => a.EventType == eventType).ToListAsync();
        return all.Where(a => a.Metadata != null && a.Metadata.Contains(documentId.ToString())).ToList();
    }

    private int CallsTo(string path)
    {
        lock (_ai.Calls)
        {
            return _ai.Calls.Count(c => c.Method == HttpMethod.Post && c.Path == path);
        }
    }

    private static async Task<(Guid Id, string Token)> AccountAsync(WebApplicationFactory<FinMate.API.Program> factory, UserRole role)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinMateDbContext>();
        var now = DateTimeOffset.UtcNow;
        var user = new User { Id = Guid.NewGuid(), Email = $"kb{Guid.NewGuid():N}@finmate.local", DisplayName = "Nhân sự", Role = role, CreatedAt = now, UpdatedAt = now };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return (user.Id, scope.ServiceProvider.GetRequiredService<ITokenService>().GenerateAccessToken(user));
    }

    private static Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string url, string token, object? payload = null)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (payload is not null)
        {
            request.Content = JsonContent.Create(payload, options: JsonOptions);
        }

        return client.SendAsync(request);
    }

    private static async Task<string> ErrorCodeAsync(HttpResponseMessage response)
        => JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("error").GetProperty("code").GetString()!;

    private static async Task<KnowledgeReview?> ReviewAsync(WebApplicationFactory<FinMate.API.Program> factory, Guid documentId)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<FinMateDbContext>().KnowledgeReviews.AsNoTracking().SingleOrDefaultAsync(r => r.DocumentId == documentId);
    }

    private async Task<Guid> SubmitAsync(HttpClient client, string token)
    {
        _ai.NextId = Guid.NewGuid();
        var response = await SendAsync(client, HttpMethod.Post, $"{Base}/documents", token, new { title = "Quy tắc 50/30/20", source_name = "FinMate", as_of = "2026-11-01", effective_from = "2026-11-01", text = "Nội dung" });
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return _ai.NextId;
    }

    [Fact]
    public async Task TheAuthorIsRecorded_AndOnlySomeoneElseWithTheCapabilityDecides()
    {
        var factory = Factory();
        var client = factory.CreateClient();
        var manager = await AccountAsync(factory, UserRole.OpsManager);
        var staff = await AccountAsync(factory, UserRole.Staff);

        var id = await SubmitAsync(client, manager.Token);
        (await ReviewAsync(factory, id))!.SubmittedBy.Should().Be(manager.Id);

        var own = await SendAsync(client, HttpMethod.Post, $"{Base}/documents/{id}/approve", manager.Token);
        own.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await ErrorCodeAsync(own)).Should().Be("KNOWLEDGE_OWN_DRAFT");
        (await SendAsync(client, HttpMethod.Post, $"{Base}/documents/{id}/approve", staff.Token)).StatusCode.Should().Be(HttpStatusCode.Forbidden, "Staff không duyệt");

        var other = await AccountAsync(factory, UserRole.Admin);
        (await SendAsync(client, HttpMethod.Post, $"{Base}/documents/{id}/approve", other.Token)).StatusCode.Should().Be(HttpStatusCode.OK, "S5: Admin duyệt bản của người khác");
        var review = await ReviewAsync(factory, id);
        review!.Status.Should().Be(KnowledgeReviewStatus.Approved);
        review.DecidedBy.Should().Be(other.Id);
    }

    [Fact]
    public async Task RejectingNeedsANote_RetiresTheDraftAtTheAiService_AndKeepsTheNoteOutOfTheAudit()
    {
        var factory = Factory();
        var client = factory.CreateClient();
        var staff = await AccountAsync(factory, UserRole.Staff);
        var manager = await AccountAsync(factory, UserRole.OpsManager);
        var id = await SubmitAsync(client, staff.Token);

        (await SendAsync(client, HttpMethod.Post, $"{Base}/documents/{id}/reject", manager.Token, new { note = "" })).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        var rejected = await SendAsync(client, HttpMethod.Post, $"{Base}/documents/{id}/reject", manager.Token, new { note = "nguồn chưa đủ tin cậy" });

        rejected.StatusCode.Should().Be(HttpStatusCode.OK, await rejected.Content.ReadAsStringAsync());
        lock (_ai.Calls)
        {
            _ai.Calls.Should().Contain(c => c.Method == HttpMethod.Post && c.Path == $"documents/{id}/reject", "từ chối dùng route chỉ nhận bản nháp");
        }

        var review = await ReviewAsync(factory, id);
        review!.Status.Should().Be(KnowledgeReviewStatus.Rejected);
        review.DecisionNote.Should().Be("nguồn chưa đủ tin cậy");
        using var scope = factory.Services.CreateScope();
        var audit = await scope.ServiceProvider.GetRequiredService<FinMateDbContext>().AuditLogs.AsNoTracking()
            .Where(a => a.UserId == manager.Id && a.EventType == "Admin.Knowledge.Rejected").ToListAsync();
        audit.Should().ContainSingle().Which.Metadata.Should().NotContain("nguồn chưa đủ tin cậy");
    }

    [Fact]
    public async Task S3_ADocumentCreatedAfterTheCutoverWithoutARecordCannotBeApproved_AnOlderOneCan()
    {
        var factory = Factory();
        var client = factory.CreateClient();
        var manager = await AccountAsync(factory, UserRole.OpsManager);
        var fresh = Guid.NewGuid();
        var legacy = Guid.NewGuid();
        _ai.CreatedAt[fresh] = DateTimeOffset.UtcNow.AddMinutes(1);
        _ai.CreatedAt[legacy] = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);

        var missing = await SendAsync(client, HttpMethod.Post, $"{Base}/documents/{fresh}/approve", manager.Token);
        missing.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await ErrorCodeAsync(missing)).Should().Be("KNOWLEDGE_REVIEW_MISSING");
        (await ReviewAsync(factory, fresh)).Should().BeNull();

        (await SendAsync(client, HttpMethod.Post, $"{Base}/documents/{legacy}/approve", manager.Token)).StatusCode.Should().Be(HttpStatusCode.OK);
        var recorded = await ReviewAsync(factory, legacy);
        recorded!.SubmittedBy.Should().BeNull("tài liệu cũ không biết người gửi");
        recorded.Status.Should().Be(KnowledgeReviewStatus.Approved);
        recorded.DecidedBy.Should().Be(manager.Id);
    }

    [Fact]
    public async Task S3_AFailedRecordAfterTheAiAcceptedRetiresTheDocument_AndTellsTheAuthorToRetry()
    {
        var factory = Factory(failingReviews: true);
        var client = factory.CreateClient();
        var staff = await AccountAsync(factory, UserRole.Staff);
        _ai.NextId = Guid.NewGuid();

        var response = await SendAsync(client, HttpMethod.Post, $"{Base}/documents", staff.Token, new { title = "x", source_name = "y", as_of = "2026-11-01", effective_from = "2026-11-01", text = "z" });

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        (await ErrorCodeAsync(response)).Should().Be("KNOWLEDGE_SUBMIT_FAILED");
        lock (_ai.Calls)
        {
            _ai.Calls.Should().Contain(c => c.Method == HttpMethod.Post && c.Path == $"documents/{_ai.NextId}/retire", "tài liệu mồ côi được gỡ ngay");
        }
    }

    [Fact]
    public async Task TheListShowsWhoSubmittedAndTheReviewStatus()
    {
        var factory = Factory();
        var client = factory.CreateClient();
        var staff = await AccountAsync(factory, UserRole.Staff);
        var id = await SubmitAsync(client, staff.Token);
        _ai.CreatedAt[id] = DateTimeOffset.UtcNow;

        var list = JsonDocument.Parse(await (await SendAsync(client, HttpMethod.Get, $"{Base}/documents", staff.Token)).Content.ReadAsStringAsync())
            .RootElement.GetProperty("data").GetProperty("items");

        var item = list.EnumerateArray().Single(i => i.GetProperty("id").GetString() == id.ToString());
        item.GetProperty("submitted_by").GetString().Should().Be(staff.Id.ToString());
        item.GetProperty("review_status").GetString().Should().Be("draft");
    }

    [Fact]
    public async Task RemovingTheCapabilityStopsTheSameTokenAtOnce()
    {
        var factory = Factory();
        var client = factory.CreateClient();
        var staff = await AccountAsync(factory, UserRole.Staff);
        var manager = await AccountAsync(factory, UserRole.OpsManager);
        var admin = await AccountAsync(factory, UserRole.Admin);
        var id = await SubmitAsync(client, staff.Token);
        var defaults = OpsPermissions.Names(OpsPermissions.For(UserRole.OpsManager));
        (await SendAsync(client, HttpMethod.Put, "/api/v1/admin/role-permissions/OpsManager", admin.Token,
            new { capabilities = defaults.Where(c => c != nameof(OpsCapability.ApproveAgentContent)).ToList(), reason = "kiểm thử" })).StatusCode.Should().Be(HttpStatusCode.OK);
        try
        {
            (await SendAsync(client, HttpMethod.Post, $"{Base}/documents/{id}/approve", manager.Token)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }
        finally
        {
            await SendAsync(client, HttpMethod.Put, "/api/v1/admin/role-permissions/OpsManager", admin.Token, new { capabilities = defaults, reason = "trả lại" });
        }
    }
    /// <summary>Greptile #44: từ chối mở từ trang cũ sau khi người khác đã duyệt thì không được gỡ tài liệu, không đè người duyệt.</summary>
    [Fact]
    public async Task RejectingADocumentSomeoneAlreadyApproved_IsAConflict_AndTheApprovalStands()
    {
        var factory = Factory();
        var client = factory.CreateClient();
        var staff = await AccountAsync(factory, UserRole.Staff);
        var approver = await AccountAsync(factory, UserRole.OpsManager);
        var lateRejecter = await AccountAsync(factory, UserRole.OpsManager);
        var id = await SubmitAsync(client, staff.Token);
        (await SendAsync(client, HttpMethod.Post, $"{Base}/documents/{id}/approve", approver.Token)).StatusCode.Should().Be(HttpStatusCode.OK);

        var late = await SendAsync(client, HttpMethod.Post, $"{Base}/documents/{id}/reject", lateRejecter.Token, new { note = "nguồn chưa đủ tin cậy" });

        late.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await ErrorCodeAsync(late)).Should().Be("KNOWLEDGE_NOT_DRAFT");
        _ai.Status[id].Should().Be("Approved");
        lock (_ai.Calls)
        {
            _ai.Calls.Should().NotContain(c => c.Path == $"documents/{id}/retire" || c.Path == $"documents/{id}/reject");
        }

        var review = await ReviewAsync(factory, id);
        review!.Status.Should().Be(KnowledgeReviewStatus.Approved);
        review.DecidedBy.Should().Be(approver.Id);
        review.DecisionNote.Should().BeNull();
    }

    /// <summary>Dòng ở backend còn ghi Draft nhưng AI Service đã duyệt (vd. đua giữa hai lượt): route reject của AI Service vẫn chặn, không gỡ tài liệu.</summary>
    [Fact]
    public async Task RejectingWhenTheAiServiceAlreadyApproved_IsRefusedByTheAiService()
    {
        var factory = Factory();
        var client = factory.CreateClient();
        var staff = await AccountAsync(factory, UserRole.Staff);
        var manager = await AccountAsync(factory, UserRole.OpsManager);
        var id = await SubmitAsync(client, staff.Token);
        _ai.Status[id] = "Approved";

        var response = await SendAsync(client, HttpMethod.Post, $"{Base}/documents/{id}/reject", manager.Token, new { note = "nguồn chưa đủ tin cậy" });

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        _ai.Status[id].Should().Be("Approved");
        var review = await ReviewAsync(factory, id);
        review!.DecisionNote.Should().BeNull();
        review.PendingStatus.Should().BeNull("AI Service đã từ chối hẳn: không để lại ý định chặn người sau");
        review.DecidedBy.Should().BeNull();
    }
    /// <summary>S2: timeout của client AI Service và ngưỡng ý định cũ đọc cùng một cấu hình.</summary>
    [Fact]
    public void TheAiClientTimeoutComesFromTheSharedOptions()
    {
        using var scope = _base.Services.CreateScope();
        var options = scope.ServiceProvider.GetRequiredService<AiRulesClientOptions>();
        var http = scope.ServiceProvider.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(IAiRulesAdminClient));

        http.Timeout.Should().Be(options.Timeout);
    }

    /// <summary>Greptile #44 (lỗi 4): AI Service đã duyệt mà backend ghi hỏng thì ý định còn lại; thử lại sau ngưỡng hoàn tất được thay vì bị AI Service từ chối.</summary>
    [Fact]
    public async Task AFailedCompletionAfterTheAiApproved_LeavesADurableIntent_AndARetryFinishesIt()
    {
        var factory = FactoryFailingNextCompletion();
        try
        {
            var client = factory.CreateClient();
            var staff = await AccountAsync(factory, UserRole.Staff);
            var manager = await AccountAsync(factory, UserRole.OpsManager);
            var second = await AccountAsync(factory, UserRole.OpsManager);
            var id = await SubmitAsync(client, staff.Token);

            var approved = await SendAsync(client, HttpMethod.Post, $"{Base}/documents/{id}/approve", manager.Token);

            approved.StatusCode.Should().Be(HttpStatusCode.OK, "AI Service đã duyệt: quyết định đã có hiệu lực, phần ghi ở backend được hoàn tất sau");
            var pending = await ReviewAsync(factory, id);
            pending!.Status.Should().Be(KnowledgeReviewStatus.Draft);
            pending.PendingStatus.Should().Be(KnowledgeReviewStatus.Approved);
            pending.PendingBy.Should().Be(manager.Id);
            pending.DecidedBy.Should().BeNull("người quyết chỉ được ghi khi AI Service đã xác nhận và backend hoàn tất");

            var tooSoon = await SendAsync(client, HttpMethod.Post, $"{Base}/documents/{id}/approve", second.Token);
            tooSoon.StatusCode.Should().Be(HttpStatusCode.Conflict);
            (await ErrorCodeAsync(tooSoon)).Should().Be("KNOWLEDGE_DECISION_IN_PROGRESS");

            await AgeIntentAsync(factory, id);
            var retried = await SendAsync(client, HttpMethod.Post, $"{Base}/documents/{id}/approve", second.Token);

            retried.StatusCode.Should().Be(HttpStatusCode.OK, await retried.Content.ReadAsStringAsync());
            var done = await ReviewAsync(factory, id);
            done!.Status.Should().Be(KnowledgeReviewStatus.Approved);
            done.PendingStatus.Should().BeNull();
            done.DecidedBy.Should().Be(manager.Id, "người quyết là người ghi ý định, không phải người bấm lại");
            CallsTo($"documents/{id}/approve").Should().Be(1, "không gửi duyệt lần hai tới AI Service");
            var audit = (await AuditsAsync(factory, "Admin.Knowledge.Approved", id)).Should().ContainSingle().Subject;
            audit.UserId.Should().Be(manager.Id);
            audit.Metadata.Should().Contain("system_reconcile");

            var late = await SendAsync(client, HttpMethod.Post, $"{Base}/documents/{id}/reject", second.Token, new { note = "muộn rồi" });
            late.StatusCode.Should().Be(HttpStatusCode.Conflict);
            (await ErrorCodeAsync(late)).Should().Be("KNOWLEDGE_NOT_DRAFT");
        }
        finally
        {
            _ai.AfterTransition = null;
        }
    }

    /// <summary>S3: đọc danh sách tự hoàn tất ý định cũ đã xong ở AI Service, và ghi audit như đường thường với người quyết của ý định.</summary>
    [Fact]
    public async Task TheListFinishesAStaleIntent_AndAuditsItAsTheOriginalDecider()
    {
        var factory = FactoryFailingNextCompletion();
        try
        {
            var client = factory.CreateClient();
            var staff = await AccountAsync(factory, UserRole.Staff);
            var manager = await AccountAsync(factory, UserRole.OpsManager);
            var id = await SubmitAsync(client, staff.Token);
            _ai.CreatedAt[id] = DateTimeOffset.UtcNow;
            (await SendAsync(client, HttpMethod.Post, $"{Base}/documents/{id}/reject", manager.Token, new { note = "nguồn chưa đủ tin cậy" })).StatusCode.Should().Be(HttpStatusCode.OK);

            async Task<string?> ListedStatusAsync()
            {
                var items = JsonDocument.Parse(await (await SendAsync(client, HttpMethod.Get, $"{Base}/documents", manager.Token)).Content.ReadAsStringAsync())
                    .RootElement.GetProperty("data").GetProperty("items");
                return items.EnumerateArray().Single(i => i.GetProperty("id").GetString() == id.ToString()).GetProperty("review_status").GetString();
            }

            (await ListedStatusAsync()).Should().Be("draft", "ý định còn mới: có thể lượt quyết vẫn đang chạy, danh sách không chen vào");
            await AgeIntentAsync(factory, id);
            (await ListedStatusAsync()).Should().Be("rejected");

            var done = await ReviewAsync(factory, id);
            done!.Status.Should().Be(KnowledgeReviewStatus.Rejected);
            done.PendingStatus.Should().BeNull();
            done.DecisionNote.Should().Be("nguồn chưa đủ tin cậy");
            var audit = (await AuditsAsync(factory, "Admin.Knowledge.Rejected", id)).Should().ContainSingle().Subject;
            audit.UserId.Should().Be(manager.Id);
            audit.Metadata.Should().Contain("system_reconcile").And.NotContain("nguồn chưa đủ tin cậy");
        }
        finally
        {
            _ai.AfterTransition = null;
        }
    }

    /// <summary>S4: "Gỡ" khi một lượt quyết còn đang chạy thì 409 và giữ nguyên ý định; ý định đã cũ thì gỡ như thường.</summary>
    [Fact]
    public async Task RetiringWhileADecisionIsInFlight_IsAConflict_AndKeepsTheIntent()
    {
        var factory = FactoryFailingNextCompletion();
        try
        {
            var client = factory.CreateClient();
            var staff = await AccountAsync(factory, UserRole.Staff);
            var manager = await AccountAsync(factory, UserRole.OpsManager);
            var admin = await AccountAsync(factory, UserRole.Admin);
            var id = await SubmitAsync(client, staff.Token);
            (await SendAsync(client, HttpMethod.Post, $"{Base}/documents/{id}/approve", manager.Token)).StatusCode.Should().Be(HttpStatusCode.OK);

            var blocked = await SendAsync(client, HttpMethod.Post, $"{Base}/documents/{id}/retire", admin.Token);

            blocked.StatusCode.Should().Be(HttpStatusCode.Conflict);
            (await ErrorCodeAsync(blocked)).Should().Be("KNOWLEDGE_DECISION_IN_PROGRESS");
            CallsTo($"documents/{id}/retire").Should().Be(0);
            (await ReviewAsync(factory, id))!.PendingStatus.Should().Be(KnowledgeReviewStatus.Approved);

            _ai.AfterTransition = null; // chỉ lần hoàn tất đầu hỏng; lượt gỡ sau đó lưu bình thường
            await AgeIntentAsync(factory, id);
            (await SendAsync(client, HttpMethod.Post, $"{Base}/documents/{id}/retire", admin.Token)).StatusCode.Should().Be(HttpStatusCode.OK);
            var retired = await ReviewAsync(factory, id);
            retired!.Status.Should().Be(KnowledgeReviewStatus.Retired);
            retired.PendingStatus.Should().BeNull();
        }
        finally
        {
            _ai.AfterTransition = null;
        }
    }

    /// <summary>Lượt quyết không tới được AI Service: ý định ở lại; sau ngưỡng, AI Service vẫn Draft nên lượt quyết mới thay ý định cũ.</summary>
    [Fact]
    public async Task AnIntentThatNeverReachedTheAiService_IsReplacedByTheNextDecision()
    {
        var factory = Factory();
        var client = factory.CreateClient();
        var staff = await AccountAsync(factory, UserRole.Staff);
        var first = await AccountAsync(factory, UserRole.OpsManager);
        var second = await AccountAsync(factory, UserRole.OpsManager);
        var id = await SubmitAsync(client, staff.Token);
        _ai.FailNextTransition = true;

        (await SendAsync(client, HttpMethod.Post, $"{Base}/documents/{id}/approve", first.Token)).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        (await ReviewAsync(factory, id))!.PendingStatus.Should().Be(KnowledgeReviewStatus.Approved, "không biết AI Service đã làm chưa: giữ ý định để đối chiếu");

        await AgeIntentAsync(factory, id);
        var rejected = await SendAsync(client, HttpMethod.Post, $"{Base}/documents/{id}/reject", second.Token, new { note = "nguồn chưa đủ tin cậy" });

        rejected.StatusCode.Should().Be(HttpStatusCode.OK, await rejected.Content.ReadAsStringAsync());
        _ai.Status[id].Should().Be("Retired");
        var review = await ReviewAsync(factory, id);
        review!.Status.Should().Be(KnowledgeReviewStatus.Rejected);
        review.DecidedBy.Should().Be(second.Id);
        review.PendingStatus.Should().BeNull();
    }
    /// <summary>Fix #45 (1): audit lỗi thì dòng review cũng không được lưu — ý định còn, và lần hoàn tất sau ghi đúng MỘT dòng audit.</summary>
    [Fact]
    public async Task AFailedAuditRollsTheCompletionBack_AndTheRetryAuditsExactlyOnce()
    {
        var failOnce = true;
        var factory = Factory(null, eventType =>
        {
            var fail = failOnce && eventType == "Admin.Knowledge.Approved";
            failOnce &= !fail;
            return fail;
        });
        var client = factory.CreateClient();
        var staff = await AccountAsync(factory, UserRole.Staff);
        var manager = await AccountAsync(factory, UserRole.OpsManager);
        var id = await SubmitAsync(client, staff.Token);

        (await SendAsync(client, HttpMethod.Post, $"{Base}/documents/{id}/approve", manager.Token)).StatusCode.Should().Be(HttpStatusCode.OK);

        var pending = await ReviewAsync(factory, id);
        pending!.PendingStatus.Should().Be(KnowledgeReviewStatus.Approved, "audit lỗi thì phần hoàn tất bị huỷ cả, ý định còn để hoàn tất lại");
        pending.Status.Should().Be(KnowledgeReviewStatus.Draft);
        (await AuditsAsync(factory, "Admin.Knowledge.Approved", id)).Should().BeEmpty();

        await AgeIntentAsync(factory, id);
        (await SendAsync(client, HttpMethod.Post, $"{Base}/documents/{id}/approve", manager.Token)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await ReviewAsync(factory, id))!.Status.Should().Be(KnowledgeReviewStatus.Approved);
        (await AuditsAsync(factory, "Admin.Knowledge.Approved", id)).Should().ContainSingle();
    }

    /// <summary>Fix #45 (1): tự hoàn tất từ danh sách cũng lưu review và audit trong một giao dịch.</summary>
    [Fact]
    public async Task AFailedAuditDuringListReconcileLeavesTheIntent_AndTheNextListFinishesItOnce()
    {
        var failListAudit = false;
        var failNext = false;
        _ai.AfterTransition = _ => failNext = true;
        var factory = Factory(
            inner => new FlakyCompletionReviews(inner, () =>
            {
                var fail = failNext;
                failNext = false;
                return fail;
            }),
            eventType =>
            {
                var fail = failListAudit;
                failListAudit = false;
                return fail;
            });
        try
        {
            var client = factory.CreateClient();
            var staff = await AccountAsync(factory, UserRole.Staff);
            var manager = await AccountAsync(factory, UserRole.OpsManager);
            var id = await SubmitAsync(client, staff.Token);
            _ai.CreatedAt[id] = DateTimeOffset.UtcNow;
            (await SendAsync(client, HttpMethod.Post, $"{Base}/documents/{id}/approve", manager.Token)).StatusCode.Should().Be(HttpStatusCode.OK);
            await AgeIntentAsync(factory, id);

            failListAudit = true;
            (await SendAsync(client, HttpMethod.Get, $"{Base}/documents", manager.Token)).StatusCode.Should().Be(HttpStatusCode.OK, "lỗi tự hoàn tất không làm hỏng danh sách");
            (await ReviewAsync(factory, id))!.PendingStatus.Should().Be(KnowledgeReviewStatus.Approved);
            (await AuditsAsync(factory, "Admin.Knowledge.Approved", id)).Should().BeEmpty();

            (await SendAsync(client, HttpMethod.Get, $"{Base}/documents", manager.Token)).StatusCode.Should().Be(HttpStatusCode.OK);
            (await ReviewAsync(factory, id))!.Status.Should().Be(KnowledgeReviewStatus.Approved);
            (await AuditsAsync(factory, "Admin.Knowledge.Approved", id)).Should().ContainSingle();
        }
        finally
        {
            _ai.AfterTransition = null;
        }
    }

    /// <summary>Fix #45 (2a): gỡ đã đọc dòng, rồi một lượt duyệt hoàn tất chen vào: gỡ 409, AI Service không nhận retire, hai bên vẫn khớp.</summary>
    [Fact]
    public async Task ARetireThatReadTheRowBeforeAnApprovalCompleted_IsAConflict_AndNeverReachesTheAiService()
    {
        var staffAndClient = (Token: string.Empty, Client: (HttpClient?)null);
        Guid id = default;
        string approverToken = string.Empty;
        var armed = false;
        var factory = Factory(inner => new FlakyCompletionReviews(inner, () => false, async () =>
        {
            if (!armed)
            {
                return;
            }

            armed = false;
            (await SendAsync(staffAndClient.Client!, HttpMethod.Post, $"{Base}/documents/{id}/approve", approverToken)).StatusCode.Should().Be(HttpStatusCode.OK);
        }));
        var client = factory.CreateClient();
        staffAndClient = ((await AccountAsync(factory, UserRole.Staff)).Token, client);
        approverToken = (await AccountAsync(factory, UserRole.OpsManager)).Token;
        var admin = await AccountAsync(factory, UserRole.Admin);
        id = await SubmitAsync(client, staffAndClient.Token);

        armed = true;
        var retire = await SendAsync(client, HttpMethod.Post, $"{Base}/documents/{id}/retire", admin.Token);

        retire.StatusCode.Should().Be(HttpStatusCode.Conflict, await retire.Content.ReadAsStringAsync());
        CallsTo($"documents/{id}/retire").Should().Be(0);
        _ai.Status[id].Should().Be("Approved");
        var review = await ReviewAsync(factory, id);
        review!.Status.Should().Be(KnowledgeReviewStatus.Approved);
        review.PendingStatus.Should().BeNull();
    }

    /// <summary>Fix #45 (2b): ý định duyệt cũ đã thành công ở AI Service; gỡ hoàn tất lượt duyệt (audit duyệt) rồi mới gỡ (audit gỡ).</summary>
    [Fact]
    public async Task RetiringAfterAStaleApprovalThatSucceeded_AuditsTheApprovalThenTheRetirement()
    {
        var factory = FactoryFailingNextCompletion();
        try
        {
            var client = factory.CreateClient();
            var staff = await AccountAsync(factory, UserRole.Staff);
            var manager = await AccountAsync(factory, UserRole.OpsManager);
            var admin = await AccountAsync(factory, UserRole.Admin);
            var id = await SubmitAsync(client, staff.Token);
            (await SendAsync(client, HttpMethod.Post, $"{Base}/documents/{id}/approve", manager.Token)).StatusCode.Should().Be(HttpStatusCode.OK);
            _ai.AfterTransition = null;
            await AgeIntentAsync(factory, id);

            (await SendAsync(client, HttpMethod.Post, $"{Base}/documents/{id}/retire", admin.Token)).StatusCode.Should().Be(HttpStatusCode.OK);

            var approval = (await AuditsAsync(factory, "Admin.Knowledge.Approved", id)).Should().ContainSingle().Subject;
            approval.UserId.Should().Be(manager.Id);
            var retirement = (await AuditsAsync(factory, "Admin.Knowledge.Retired", id)).Should().ContainSingle().Subject;
            retirement.UserId.Should().Be(admin.Id);
            retirement.CreatedAt.Should().BeOnOrAfter(approval.CreatedAt);
            var review = await ReviewAsync(factory, id);
            review!.Status.Should().Be(KnowledgeReviewStatus.Retired);
            review.PendingStatus.Should().BeNull();
            _ai.Status[id].Should().Be("Retired");
        }
        finally
        {
            _ai.AfterTransition = null;
        }
    }

    /// <summary>Fix #45 (2c): gỡ hỏng sau khi AI Service đã Retired thì còn ý định; thử lại (tài liệu 1) hoặc mở danh sách (tài liệu 2) thì hoàn tất.</summary>
    [Fact]
    public async Task ARetireThatFailedAfterTheAiServiceRetired_IsFinishedByARetryOrTheList()
    {
        var factory = FactoryFailingNextCompletion();
        try
        {
            var client = factory.CreateClient();
            var staff = await AccountAsync(factory, UserRole.Staff);
            var admin = await AccountAsync(factory, UserRole.Admin);
            var retried = await SubmitAsync(client, staff.Token);
            var listed = await SubmitAsync(client, staff.Token);
            _ai.CreatedAt[listed] = DateTimeOffset.UtcNow;

            foreach (var id in new[] { retried, listed })
            {
                (await SendAsync(client, HttpMethod.Post, $"{Base}/documents/{id}/retire", admin.Token)).StatusCode.Should().Be(HttpStatusCode.OK);
                (await ReviewAsync(factory, id))!.PendingStatus.Should().Be(KnowledgeReviewStatus.Retired);
                await AgeIntentAsync(factory, id);
            }

            _ai.AfterTransition = null;
            (await SendAsync(client, HttpMethod.Post, $"{Base}/documents/{retried}/retire", admin.Token)).StatusCode.Should().Be(HttpStatusCode.OK);
            (await SendAsync(client, HttpMethod.Get, $"{Base}/documents", admin.Token)).StatusCode.Should().Be(HttpStatusCode.OK);

            foreach (var id in new[] { retried, listed })
            {
                var review = await ReviewAsync(factory, id);
                review!.Status.Should().Be(KnowledgeReviewStatus.Retired);
                review.PendingStatus.Should().BeNull();
                CallsTo($"documents/{id}/retire").Should().Be(1, "không gửi gỡ lần hai tới AI Service");
                (await AuditsAsync(factory, "Admin.Knowledge.Retired", id)).Should().ContainSingle().Which.Metadata.Should().Contain("system_reconcile");
            }
        }
        finally
        {
            _ai.AfterTransition = null;
        }
    }
}
