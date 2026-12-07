using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FinMate.API.Controllers;
using FinMate.API.Controllers.Admin;
using FinMate.Domain.Enums;
using FluentAssertions;
using Xunit;

namespace FinMate.Tests.Integration.Controllers;

[Collection("Integration")]
public class AdminControllersTests : IClassFixture<AuthApiFactory>
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _client;
    private readonly AuthApiFactory _factory;

    public AdminControllersTests(AuthApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    private record AuthResultBody(bool Success, AuthResultData Data);
    private record AuthResultData(string AccessToken, string RefreshToken);
    private record RegisteredUser(string Email, string AccessToken, string RefreshToken);
    private record ErrorBody(bool Success, ErrorData Error);
    private record ErrorData(string Code);

    private record ProviderConfigData(
        Guid Id, string ProviderKey, string DisplayName, string PackageName, bool IsActive);
    private record ProviderConfigBody(bool Success, ProviderConfigData Data);
    private record ProviderConfigListBody(bool Success, List<ProviderConfigData> Data);

    private record CategoryData(Guid Id, string Name, string Slug, bool IsActive, string Kind = "expense", Guid? ParentCategoryId = null);
    private record CategoryBody(bool Success, CategoryData Data);
    private record CategoryListBody(bool Success, List<CategoryData> Data);
    private record UserCategoryData(Guid Id, string Name, string Slug, bool IsSystem);
    private record UserCategoryListBody(bool Success, List<UserCategoryData> Data);

    private record AdminUserData(
        Guid Id, string Email, string DisplayName, string Role, bool IsLocked, DateTimeOffset? DeletedAt);
    private record AdminUserListBody(bool Success, List<AdminUserData> Data);
    private record AdminUserBody(bool Success, AdminUserData Data);

    private record AiStatsProduction(int TotalAnalyzed, double? CategoryCorrectionRate);
    private record AiStatsData(AiStatsProduction Production, object? AiService, string? AiServiceError);
    private record AiStatsBody(bool Success, AiStatsData Data);

    private async Task<string> AdminTokenAsync()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(AuthApiFactory.AdminEmail, AuthApiFactory.AdminPassword));
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<AuthResultBody>(JsonOptions);
        return body!.Data.AccessToken;
    }

    private async Task<RegisteredUser> RegisterAndLoginAsync()
    {
        var email = $"{Guid.NewGuid():N}@finmate.local";
        const string password = "Password123!";

        await _client.PostAsJsonAsync("/api/v1/auth/register",
            new RegisterRequest(email, password, "Admin Test User"));

        var response = await _client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, password));
        var body = await response.Content.ReadFromJsonAsync<AuthResultBody>(JsonOptions);
        return new RegisteredUser(email, body!.Data.AccessToken, body.Data.RefreshToken);
    }

    private HttpRequestMessage Request(HttpMethod method, string url, string token, object? payload = null)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (payload is not null)
        {
            request.Content = JsonContent.Create(payload, options: JsonOptions);
        }

        return request;
    }

    // ---------------------------------------------------------------- policy

    public static TheoryData<string, string> AdminEndpoints => new()
    {
        { "GET", "/api/v1/admin/users" },
        { "GET", "/api/v1/admin/provider-configs" },
        { "GET", "/api/v1/admin/categories" },
        { "GET", "/api/v1/admin/audit-logs" },
        { "GET", "/api/v1/admin/data-deletion-requests" },
    };

    [Theory]
    [MemberData(nameof(AdminEndpoints))]
    public async Task EveryAdminEndpointRejectsAnOrdinaryUser(string method, string url)
    {
        // Đây là test quan trọng nhất của Phase 8. Quên [Authorize(Policy = AdminOnly)] trên một
        // controller thì nó rơi về FallbackPolicy — bất kỳ ai đã đăng nhập cũng gọi được, và
        // response vẫn 200 nên không có gì báo động.
        var user = await RegisterAndLoginAsync();

        var response = await _client.SendAsync(Request(new HttpMethod(method), url, user.AccessToken));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Theory]
    [MemberData(nameof(AdminEndpoints))]
    public async Task EveryAdminEndpointRejectsAnonymousRequests(string method, string url)
    {
        var response = await _client.SendAsync(new HttpRequestMessage(new HttpMethod(method), url));

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ------------------------------------------------------- provider configs

    [Fact]
    public async Task ProviderConfigLifecycle()
    {
        var token = await AdminTokenAsync();
        var key = $"bank_{Guid.NewGuid():N}"[..20];
        var package = $"com.test.{Guid.NewGuid():N}";

        var created = await _client.SendAsync(Request(HttpMethod.Post, "/api/v1/admin/provider-configs", token,
            new CreateProviderConfigRequest(key, "Ngân hàng thử", package, AccountType.Bank)));
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        var config = (await created.Content.ReadFromJsonAsync<ProviderConfigBody>(JsonOptions))!.Data;

        var duplicate = await _client.SendAsync(Request(HttpMethod.Post, "/api/v1/admin/provider-configs", token,
            new CreateProviderConfigRequest(key, "Trùng key", $"com.other.{Guid.NewGuid():N}", AccountType.Bank)));
        duplicate.StatusCode.Should().Be(HttpStatusCode.Conflict);

        var renamed = await _client.SendAsync(Request(HttpMethod.Patch, $"/api/v1/admin/provider-configs/{config.Id}", token,
            new UpdateProviderConfigRequest(null, "Tên mới", null, null)));
        renamed.StatusCode.Should().Be(HttpStatusCode.OK);
        (await renamed.Content.ReadFromJsonAsync<ProviderConfigBody>(JsonOptions))!.Data.DisplayName
            .Should().Be("Tên mới");

        var keyChange = await _client.SendAsync(Request(HttpMethod.Patch, $"/api/v1/admin/provider-configs/{config.Id}", token,
            new UpdateProviderConfigRequest("doi_key", null, null, null)));
        keyChange.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await keyChange.Content.ReadFromJsonAsync<ErrorBody>(JsonOptions))!.Error.Code
            .Should().Be("ADMIN_IMMUTABLE_FIELD");

        var deactivated = await _client.SendAsync(Request(HttpMethod.Patch, $"/api/v1/admin/provider-configs/{config.Id}/activation", token,
            new SetActivationRequest(false)));
        deactivated.StatusCode.Should().Be(HttpStatusCode.OK);

        var active = await _client.SendAsync(Request(HttpMethod.Get, "/api/v1/admin/provider-configs", token));
        var activeList = await active.Content.ReadFromJsonAsync<ProviderConfigListBody>(JsonOptions);
        activeList!.Data.Should().NotContain(x => x.Id == config.Id);

        var all = await _client.SendAsync(Request(HttpMethod.Get, "/api/v1/admin/provider-configs?includeInactive=true&limit=100", token));   // danh sách phân trang: mặc định 20 dòng
        var allList = await all.Content.ReadFromJsonAsync<ProviderConfigListBody>(JsonOptions);
        allList!.Data.Should().Contain(x => x.Id == config.Id && !x.IsActive);
    }

    // ---------------------------------------------------------- system categories

    [Fact]
    public async Task DeactivatingASystemCategoryHidesItFromUsersButKeepsItForAdmins()
    {
        var token = await AdminTokenAsync();
        var slug = $"thu_nghiem_{Guid.NewGuid():N}"[..24];

        var created = await _client.SendAsync(Request(HttpMethod.Post, "/api/v1/admin/categories", token,
            new CreateSystemCategoryRequest("Danh mục thử", slug, "science")));
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        var category = (await created.Content.ReadFromJsonAsync<CategoryBody>(JsonOptions))!.Data;

        var user = await RegisterAndLoginAsync();
        var beforeResponse = await _client.SendAsync(Request(HttpMethod.Get, "/api/v1/categories", user.AccessToken));
        var before = await beforeResponse.Content.ReadFromJsonAsync<UserCategoryListBody>(JsonOptions);
        before!.Data.Should().Contain(x => x.Slug == slug);

        await _client.SendAsync(Request(HttpMethod.Patch, $"/api/v1/admin/categories/{category.Id}/activation", token,
            new SetActivationRequest(false)));

        var afterResponse = await _client.SendAsync(Request(HttpMethod.Get, "/api/v1/categories", user.AccessToken));
        var after = await afterResponse.Content.ReadFromJsonAsync<UserCategoryListBody>(JsonOptions);
        after!.Data.Should().NotContain(x => x.Slug == slug, "tắt danh mục là ngừng cho chọn mới");

        // Admin vẫn thấy nó — nó chưa bị xóa, chỉ là không còn chọn được.
        var adminView = await _client.SendAsync(Request(HttpMethod.Get, "/api/v1/admin/categories?includeInactive=true", token));
        var adminList = await adminView.Content.ReadFromJsonAsync<CategoryListBody>(JsonOptions);
        adminList!.Data.Should().Contain(x => x.Id == category.Id && !x.IsActive);
    }

    [Fact]
    public async Task AdminBuildsACategoryTree_ParentThenChildren_AndTheRulesHold()
    {
        await _factory.SetFeaturesAsync(categoryHierarchy: true);   // Phase 108: cây danh mục nằm sau cờ, mặc định tắt
        try
        {
            await BuildCategoryTreeAsync();
        }
        finally
        {
            await _factory.SetFeaturesAsync(categoryHierarchy: false);
        }
    }

    // Phase 108: cờ features.categoryHierarchy tắt (mặc định) thì không đặt được danh mục cha; tạo danh mục chỉ có loại vẫn được.
    [Fact]
    public async Task WithTheHierarchyFlagOff_AParentIsRefused_ButAKindAloneIsFine()
    {
        var token = await AdminTokenAsync();
        string Slug() => $"tat_{Guid.NewGuid():N}"[..20];
        async Task<HttpResponseMessage> Post(object body) => await _client.SendAsync(Request(HttpMethod.Post, "/api/v1/admin/categories", token, body));

        var parentResponse = await Post(new CreateSystemCategoryRequest("Cha thu", Slug(), null, "income"));
        parentResponse.StatusCode.Should().Be(HttpStatusCode.Created);
        var parent = (await parentResponse.Content.ReadFromJsonAsync<CategoryBody>(JsonOptions))!.Data;

        var child = await Post(new CreateSystemCategoryRequest("Con thu", Slug(), null, null, parent.Id));
        child.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await child.Content.ReadFromJsonAsync<ErrorBody>(JsonOptions))!.Error.Code.Should().Be("ADMIN_CATEGORY_HIERARCHY_DISABLED");

        var move = await _client.SendAsync(Request(HttpMethod.Patch, $"/api/v1/admin/categories/{parent.Id}", token, new UpdateSystemCategoryRequest(null, null, null, null, parent.Id)));
        (await move.Content.ReadFromJsonAsync<ErrorBody>(JsonOptions))!.Error.Code.Should().Be("ADMIN_CATEGORY_HIERARCHY_DISABLED");
    }

    // Phase 108: danh mục được bảo vệ (income, loan, other) không đổi loại ở kênh admin nữa, như ở kênh ops.
    [Fact]
    public async Task AdminCannotChangeTheKindOfAProtectedCategory()
    {
        var token = await AdminTokenAsync();
        var list = (await (await _client.SendAsync(Request(HttpMethod.Get, "/api/v1/admin/categories", token))).Content.ReadFromJsonAsync<CategoryListBody>(JsonOptions))!.Data;
        var income = list.First(c => c.Slug == "income");

        var response = await _client.SendAsync(Request(HttpMethod.Patch, $"/api/v1/admin/categories/{income.Id}", token, new UpdateSystemCategoryRequest(null, null, null, "expense")));

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await response.Content.ReadFromJsonAsync<ErrorBody>(JsonOptions))!.Error.Code.Should().Be("PROTECTED_CATEGORY");
    }

    [Fact]
    public async Task AdminCannotChangeTheKindOfAnySystemCategory()
    {
        var token = await AdminTokenAsync();
        var list = (await (await _client.SendAsync(Request(HttpMethod.Get, "/api/v1/admin/categories", token))).Content.ReadFromJsonAsync<CategoryListBody>(JsonOptions))!.Data;
        var food = list.First(c => c.Slug == "food");

        var response = await _client.SendAsync(Request(HttpMethod.Patch, $"/api/v1/admin/categories/{food.Id}", token, new UpdateSystemCategoryRequest(null, null, null, "income")));

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await response.Content.ReadFromJsonAsync<ErrorBody>(JsonOptions))!.Error.Code.Should().Be("ADMIN_IMMUTABLE_FIELD");
    }

    private async Task BuildCategoryTreeAsync()
    {
        var token = await AdminTokenAsync();
        string Slug() => $"cay_{Guid.NewGuid():N}"[..20];
        async Task<HttpResponseMessage> Post(object body) => await _client.SendAsync(Request(HttpMethod.Post, "/api/v1/admin/categories", token, body));

        var parent = (await (await Post(new CreateSystemCategoryRequest("Cha thu", Slug(), null, "income"))).Content.ReadFromJsonAsync<CategoryBody>(JsonOptions))!.Data;
        parent.Kind.Should().Be("income");

        // Con không nói loại thì theo cha.
        var childResponse = await Post(new CreateSystemCategoryRequest("Con thu", Slug(), null, null, parent.Id));
        childResponse.StatusCode.Should().Be(HttpStatusCode.Created);
        var child = (await childResponse.Content.ReadFromJsonAsync<CategoryBody>(JsonOptions))!.Data;
        child.ParentCategoryId.Should().Be(parent.Id);
        child.Kind.Should().Be("income");

        // Con khác loại với cha, cháu (3 cấp) và con của "Cho vay / Mượn" đều bị từ chối.
        (await Post(new CreateSystemCategoryRequest("Sai loại", Slug(), null, "expense", parent.Id))).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await Post(new CreateSystemCategoryRequest("Cháu", Slug(), null, null, child.Id))).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        var loan = (await (await _client.SendAsync(Request(HttpMethod.Get, "/api/v1/admin/categories", token))).Content.ReadFromJsonAsync<CategoryListBody>(JsonOptions))!.Data.First(c => c.Slug == "loan");
        (await Post(new CreateSystemCategoryRequest("Con vay", Slug(), null, null, loan.Id))).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // Cha đang có con thì không thành con của nhóm khác; gỡ con ra khỏi cha thì được.
        var other = (await (await Post(new CreateSystemCategoryRequest("Cha khác", Slug(), null, "income"))).Content.ReadFromJsonAsync<CategoryBody>(JsonOptions))!.Data;
        (await _client.SendAsync(Request(HttpMethod.Patch, $"/api/v1/admin/categories/{parent.Id}", token, new UpdateSystemCategoryRequest(null, null, null, null, other.Id)))).StatusCode
            .Should().Be(HttpStatusCode.UnprocessableEntity);
        var moved = await _client.SendAsync(Request(HttpMethod.Patch, $"/api/v1/admin/categories/{child.Id}", token, new UpdateSystemCategoryRequest(null, null, null, null, other.Id)));
        moved.StatusCode.Should().Be(HttpStatusCode.OK);
        (await moved.Content.ReadFromJsonAsync<CategoryBody>(JsonOptions))!.Data.ParentCategoryId.Should().Be(other.Id);
        var cleared = await _client.SendAsync(Request(HttpMethod.Patch, $"/api/v1/admin/categories/{child.Id}", token, new UpdateSystemCategoryRequest(null, null, null, null, null, true)));
        (await cleared.Content.ReadFromJsonAsync<CategoryBody>(JsonOptions))!.Data.ParentCategoryId.Should().BeNull();
    }

    [Fact]
    public async Task DuplicateSystemCategorySlugIsRejected()
    {
        var token = await AdminTokenAsync();

        var response = await _client.SendAsync(Request(HttpMethod.Post, "/api/v1/admin/categories", token,
            new CreateSystemCategoryRequest("Ăn uống lần hai", "food", null)));

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await response.Content.ReadFromJsonAsync<ErrorBody>(JsonOptions))!.Error.Code
            .Should().Be("ADMIN_SYSTEM_CATEGORY_SLUG_DUPLICATE");
    }

    // ----------------------------------------------------------------- users

    [Fact]
    public async Task UserListCarriesNoFinancialFields()
    {
        await RegisterAndLoginAsync();
        var token = await AdminTokenAsync();

        var response = await _client.SendAsync(Request(HttpMethod.Get, "/api/v1/admin/users?limit=5", token));
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        // Đọc thô để bắt được cả trường mà DTO của test không khai báo — ARCHITECTURE.md §7.3
        // cấm admin đọc số tiền của người dùng cụ thể.
        var raw = await response.Content.ReadAsStringAsync();
        raw.Should().NotContainAny(
            "amountCents", "balanceCents", "totalSpent", "passwordHash", "refreshToken");
    }

    [Fact]
    public async Task LockingAUserStopsThemFromRefreshingTheirSession()
    {
        var user = await RegisterAndLoginAsync();
        var token = await AdminTokenAsync();

        // Tra theo email chứ không lấy "user chưa khoá đầu tiên": các test khác trong cùng
        // collection cũng đăng ký user, nên "đầu tiên" có thể là người khác và bài test sẽ
        // hỏng theo thứ tự chạy chứ không theo hành vi.
        var list = await _client.SendAsync(
            Request(HttpMethod.Get, $"/api/v1/admin/users?limit=100&search={Uri.EscapeDataString(user.Email)}", token));
        var users = await list.Content.ReadFromJsonAsync<AdminUserListBody>(JsonOptions);
        var target = users!.Data.Single(u => u.Email == user.Email);

        var locked = await _client.SendAsync(Request(HttpMethod.Patch, $"/api/v1/admin/users/{target.Id}/lock", token,
            new SetUserLockRequest(true, "vi phạm điều khoản")));
        locked.StatusCode.Should().Be(HttpStatusCode.OK);
        (await locked.Content.ReadFromJsonAsync<AdminUserBody>(JsonOptions))!.Data.IsLocked.Should().BeTrue();

        // Refresh token của CHÍNH user bị khóa phải hết tác dụng; access token cũ cũng bị thu hồi
        // (xem LockingAUserRejectsTheirLiveAccessToken).
        var refresh = await _client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest(user.RefreshToken));
        refresh.StatusCode.Should().NotBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task LockingAUserRejectsTheirLiveAccessToken()
    {
        var user = await RegisterAndLoginAsync();
        var token = await AdminTokenAsync();

        var before = await _client.SendAsync(Request(HttpMethod.Get, "/api/v1/users/me", user.AccessToken));
        before.StatusCode.Should().Be(HttpStatusCode.OK);

        var list = await _client.SendAsync(
            Request(HttpMethod.Get, $"/api/v1/admin/users?limit=100&search={Uri.EscapeDataString(user.Email)}", token));
        var target = (await list.Content.ReadFromJsonAsync<AdminUserListBody>(JsonOptions))!.Data.Single(u => u.Email == user.Email);
        (await _client.SendAsync(Request(HttpMethod.Patch, $"/api/v1/admin/users/{target.Id}/lock", token,
            new SetUserLockRequest(true, "khóa khẩn cấp")))).StatusCode.Should().Be(HttpStatusCode.OK);

        var after = await _client.SendAsync(Request(HttpMethod.Get, "/api/v1/users/me", user.AccessToken));
        after.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task AnAdminCannotLockThemselves()
    {
        var token = await AdminTokenAsync();
        var list = await _client.SendAsync(Request(HttpMethod.Get, "/api/v1/admin/users?role=Admin&limit=10", token));
        var users = await list.Content.ReadFromJsonAsync<AdminUserListBody>(JsonOptions);
        var admin = users!.Data.First(u => u.Email == AuthApiFactory.AdminEmail);

        var response = await _client.SendAsync(Request(HttpMethod.Patch, $"/api/v1/admin/users/{admin.Id}/lock", token,
            new SetUserLockRequest(true, null)));

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await response.Content.ReadFromJsonAsync<ErrorBody>(JsonOptions))!.Error.Code
            .Should().Be("ADMIN_CANNOT_LOCK_SELF");
    }

    // -------------------------------------------------------------- ai-stats

    [Fact]
    public async Task AiStatsStillAnswersWhenTheAiServiceIsDown()
    {
        // FakeAIServiceClient luôn ném AIServiceUnavailableException — đúng tình huống AI
        // Service đang restart. Màn hình quản trị không được sập theo.
        var token = await AdminTokenAsync();

        var response = await _client.SendAsync(Request(HttpMethod.Get, "/api/v1/ops/ai-stats", token));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<AiStatsBody>(JsonOptions);
        body!.Data.AiService.Should().BeNull();
        body.Data.AiServiceError.Should().NotBeNullOrEmpty();
        body.Data.Production.Should().NotBeNull();
    }
}
