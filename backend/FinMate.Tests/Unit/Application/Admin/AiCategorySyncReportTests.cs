using System.Text.Json;
using FinMate.Application.Admin.Commands;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Entities;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Admin;

public class AiCategorySyncReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function390", typeof(AiCategorySyncReportTests).FullName!);

    private static string Letters(int i)
    {
        var s = string.Empty;
        do { s = (char)('a' + i % 26) + s; i /= 26; } while (i > 0);
        return "cat_" + s;
    }

    [Theory, MemberData(nameof(Cases))]
    public async Task Sync_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        var categories = Enumerable.Range(0, (int)d.Input.GetProperty("validCount").GetInt64())
            .Select(i => new Category { Slug = Letters(i), Name = " Danh mục " + i + " ", IsActive = i % 2 == 0 }).ToList();
        if (d.InputBool("withIncome")) categories.Add(new Category { Slug = "income", Name = "Thu nhập", IsActive = true });
        if (d.InputBool("withLoan")) categories.Add(new Category { Slug = Category.LoanSlug, Name = "Cho vay", IsActive = true });
        if (d.InputBool("withBadSlug")) categories.Add(new Category { Slug = "pets2", Name = "Thú cưng", IsActive = true });
        if (d.InputBool("withEmptyName")) categories.Add(new Category { Slug = "blank", Name = " ", IsActive = true });
        c.M<ICategoryRepository>().Setup(r => r.GetSystemListAsync(true, It.IsAny<CancellationToken>())).ReturnsAsync(categories);
        var sent = new List<AiRulesRequest>();
        var send = c.M<IAiRulesAdminClient>().Setup(x => x.SendAsync(It.IsAny<AiRulesRequest>(), It.IsAny<CancellationToken>())).Callback<AiRulesRequest, CancellationToken>((r, _) => sent.Add(r));
        if (d.InputString("aiMode") == "unavailable") send.ThrowsAsync(new AIServiceUnavailableException("down"));
        else send.ReturnsAsync((JsonElement?)null);
        var svc = new AiCategorySyncService(c.M<ICategoryRepository>().Object, c.M<IAiRulesAdminClient>().Object, new AiCategorySyncOptions(d.InputBool("enabled")), NullLogger<AiCategorySyncService>.Instance);
        Guid? admin = d.InputBool("byAdmin") ? UserId : null;
        var reason = d.Input.TryGetProperty("reasonLength", out var len) ? new string('r', len.GetInt32()) : null;

        var act = () => svc.SyncAsync(admin, reason);

        if (d.ExpectedString("outcome") == "Success")
        {
            await act();
            sent.Should().HaveCount(d.Expected.GetProperty("calls").GetInt32());
            var items = sent.SelectMany(r => r.Body!.Value.GetProperty("categories").EnumerateArray()).ToList();
            items.Should().HaveCount(d.Expected.GetProperty("items").GetInt32());
            items.Select(i => i.GetProperty("slug").GetString()).Should().NotContain(["loan", "pets2", "blank"]);
            if (d.InputBool("withIncome")) items.Single(i => i.GetProperty("slug").GetString() == "income").GetProperty("kind").GetString().Should().Be("income");
            if (items.Count > 0) items[0].GetProperty("label").GetString().Should().Be("Danh mục 0");
            sent.Where(r => !(r.Method == HttpMethod.Put && r.Path == "sync" && r.ActorId == (admin ?? AiCategorySyncService.SystemActorId))).Should().BeEmpty();
            if (reason is not null) sent[0].Body!.Value.GetProperty("reason").GetString()!.Length.Should().Be(d.Expected.GetProperty("reasonLength").GetInt32());
        }
        else
        {
            await AssertErrorAsync(act, d);
        }
    }
}
