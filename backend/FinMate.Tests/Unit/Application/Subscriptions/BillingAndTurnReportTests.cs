using FinMate.Application.Common.Interfaces;
using FinMate.Application.Subscriptions;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Subscriptions;

public class BillingAndTurnReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> HandoffCases => UnitReportCaseData.Ids("Function353", typeof(BillingAndTurnReportTests).FullName!);
    public static IEnumerable<object[]> SpendCases => UnitReportCaseData.Ids("Function354", typeof(BillingAndTurnReportTests).FullName!);
    public static IEnumerable<object[]> ReleaseCases => UnitReportCaseData.Ids("Function355", typeof(BillingAndTurnReportTests).FullName!);

    private sealed class MemoryCache : ICacheService
    {
        public readonly Dictionary<string, string> Items = new();
        public int Reads;
        public Task<T?> GetAsync<T>(string key, CancellationToken ct = default) => throw new NotSupportedException();
        public Task SetAsync<T>(string key, T value, TimeSpan ttl, CancellationToken ct = default) => throw new NotSupportedException();
        public Task RemoveAsync(string key, CancellationToken ct = default) { Items.Remove(key); return Task.CompletedTask; }
        public Task<bool> SetIfNotExistsAsync(string key, string value, TimeSpan ttl, CancellationToken ct = default) => Task.FromResult(Items.TryAdd(key, value));
        public Task<string?> GetDeleteAsync(string key, CancellationToken ct = default)
        {
            Reads++;
            return Task.FromResult(Items.Remove(key, out var v) ? v : null);
        }
    }

    [Theory, MemberData(nameof(HandoffCases))]
    public async Task ConsumeHandoff_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var cache = new MemoryCache();
        var store = new BillingWebSessionStore(cache);
        var issued = await store.IssueHandoffAsync(UserId);
        var code = d.InputString("code") switch
        {
            "issued" => issued,
            "upper" => issued.ToUpperInvariant(),
            "unknown" => new string('a', 64),
            "blank" => "   ",
            _ => "",
        };
        for (var i = 1; i < d.Input.GetProperty("useNumber").GetInt32(); i++) await store.ConsumeHandoffAsync(code);
        var readsBefore = cache.Reads;

        var user = await store.ConsumeHandoffAsync(code);

        (user?.ToString() ?? "null").Should().Be(d.ExpectedString("userId"));
        (cache.Reads > readsBefore).Should().Be(d.Expected.GetProperty("cacheRead").GetBoolean());
    }

    private static FeatureTurn Turn(UnitReportCaseData d, Func<Task> release)
    {
        var turn = new FeatureTurn();
        var state = d.InputString("state");
        if (state is "Held" or "None") turn.Hold(release);
        if (state == "None") turn.MarkNone();
        return turn;
    }

    [Theory, MemberData(nameof(SpendCases))]
    public void Spend_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var turn = Turn(d, () => Task.CompletedTask);
        var act = () => turn.Spend();
        if (d.ExpectedString("outcome") != "Success")
        {
            act.Should().Throw<FinMate.Application.Common.Exceptions.BusinessRuleException>().Which.ErrorCode.Should().Be(d.ExpectedString("errorCode"));
            turn.Spent.Should().BeFalse();
            return;
        }
        act();
        turn.Spent.Should().BeTrue();
        turn.State.ToString().Should().Be(d.InputString("state"));
    }

    [Theory, MemberData(nameof(ReleaseCases))]
    public async Task ReleaseUnspent_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var released = 0;
        var turn = Turn(d, () => { Interlocked.Increment(ref released); return Task.CompletedTask; });
        if (d.InputBool("spentBefore")) turn.Spend();
        var calls = d.Input.GetProperty("releaseCalls").GetInt32();
        if (d.InputBool("concurrent")) await Task.WhenAll(Enumerable.Range(0, calls).Select(_ => Task.Run(turn.ReleaseUnspentAsync)));
        else for (var i = 0; i < calls; i++) await turn.ReleaseUnspentAsync();

        released.Should().Be(d.Expected.GetProperty("released").GetInt32());
    }
}
