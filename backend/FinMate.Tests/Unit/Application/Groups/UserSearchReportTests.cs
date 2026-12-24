using System.Reflection;
using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Groups.Invitations;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Groups;

public class UserSearchReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> ThrottleCases => UnitReportCaseData.Ids("Function333", typeof(UserSearchReportTests).FullName!);
    public static IEnumerable<object[]> MaskCases => UnitReportCaseData.Ids("Function334", typeof(UserSearchReportTests).FullName!);

    private sealed class MemoryCache : ICacheService
    {
        public readonly Dictionary<string, (object Value, TimeSpan Ttl)> Items = new();
        public Task<T?> GetAsync<T>(string key, CancellationToken ct = default) => Task.FromResult(Items.TryGetValue(key, out var v) ? (T?)v.Value : default);
        public Task SetAsync<T>(string key, T value, TimeSpan ttl, CancellationToken ct = default) { Items[key] = (value!, ttl); return Task.CompletedTask; }
        public Task RemoveAsync(string key, CancellationToken ct = default) { Items.Remove(key); return Task.CompletedTask; }
        public Task<bool> SetIfNotExistsAsync(string key, string value, TimeSpan ttl, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<string?> GetDeleteAsync(string key, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private static readonly Type WindowType = typeof(UserSearchThrottle).GetNestedType("Window", BindingFlags.NonPublic)!;

    private static int CountOf(object window) => (int)WindowType.GetProperty("Count")!.GetValue(window)!;

    [Theory, MemberData(nameof(ThrottleCases))]
    public async Task Consume_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks
        {
            Document = new SystemConfigDocument
            {
                Groups = new GroupSettings { UserSearchLimit = d.Input.GetProperty("limit").GetInt32(), UserSearchWindowMinutes = d.Input.GetProperty("windowMinutes").GetInt32() },
            },
        };
        var cache = new MemoryCache();
        var key = $"user-search:{UserId}";
        var age = d.Input.GetProperty("windowAgeMinutes");
        if (age.ValueKind == System.Text.Json.JsonValueKind.Number)
            cache.Items[key] = (Activator.CreateInstance(WindowType, d.Input.GetProperty("priorCount").GetInt32(), DateTimeOffset.UtcNow.AddMinutes(-age.GetInt32()))!, TimeSpan.FromHours(1));

        var act = () => new UserSearchThrottle(cache, c.M<ISystemConfigProvider>().Object).ConsumeAsync(UserId);
        if (d.ExpectedString("outcome") != "Success")
        {
            await AssertErrorAsync(act, d);
            return;
        }
        await act();
        CountOf(cache.Items[key].Value).Should().Be(d.Expected.GetProperty("storedCount").GetInt32());
        cache.Items[key].Ttl.TotalMinutes.Should().BeApproximately(d.Expected.GetProperty("ttlMinutes").GetInt32(), 1);
    }

    [Theory, MemberData(nameof(MaskCases))]
    public void Mask_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        UserSearchService.MaskEmail(d.InputString("email")).Should().Be(d.ExpectedString("masked"));
    }
}
