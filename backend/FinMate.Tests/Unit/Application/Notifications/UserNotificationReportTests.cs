using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Notifications;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Notifications;

public class UserNotificationReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> HintCases => UnitReportCaseData.Ids("Function380", typeof(UserNotificationReportTests).FullName!);
    public static IEnumerable<object[]> CreateCases => UnitReportCaseData.Ids("Function381", typeof(UserNotificationReportTests).FullName!);
    public static IEnumerable<object[]> ClassifyCases => UnitReportCaseData.Ids("Function382", typeof(UserNotificationReportTests).FullName!);
    public static IEnumerable<object[]> MarkReadCases => UnitReportCaseData.Ids("Function383", typeof(UserNotificationReportTests).FullName!);

    private static string? Opt(string s) => s == "null" ? null : s;
    private static string Show(object? v) => v?.ToString() ?? "null";

    [Theory, MemberData(nameof(HintCases))]
    public void Parse_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var extraction = d.InputBool("hasExtraction")
            ? new ExtractionResult(50000, "debit", null, null, null, null, 0.9, Opt(d.InputString("relationHint")), Opt(d.InputString("transferKind")), null, Opt(d.InputString("debtStrength")))
            : null;
        var type = d.InputString("type");

        var (hint, kind, strength) = NotificationHints.Parse(extraction, type == "null" ? null : Enum.Parse<TransactionType>(type));

        Show(hint).Should().Be(d.ExpectedString("hint"));
        Show(kind).Should().Be(d.ExpectedString("kind"));
        Show(strength).Should().Be(d.ExpectedString("strength"));
    }

    [Theory, MemberData(nameof(CreateCases))]
    public async Task Create_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        UserNotification? saved = null;
        c.M<IUserNotificationRepository>().Setup(r => r.AddAsync(It.IsAny<UserNotification>(), It.IsAny<CancellationToken>())).Callback<UserNotification, CancellationToken>((n, _) => saved = n);
        var entityType = Opt(d.InputString("relatedEntityType"));
        Guid? entityId = d.InputBool("hasRelatedId") ? EntityId : null;

        await c.Create<UserNotificationService>().CreateAsync(UserId, Enum.Parse<UserNotificationType>(d.InputString("type")), d.InputString("title"), d.InputString("body"), entityType, entityId);

        saved.Should().NotBeNull();
        saved!.UserId.Should().Be(UserId);
        saved.Id.Should().NotBe(Guid.Empty);
        saved.Type.ToString().Should().Be(d.InputString("type"));
        saved.Title.Should().Be(d.ExpectedString("title"));
        saved.RelatedEntityType.Should().Be(entityType);
        saved.RelatedEntityId.Should().Be(entityId);
        saved.ReadAt.Should().BeNull();
    }

    [Theory, MemberData(nameof(ClassifyCases))]
    public void Classify_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        Dictionary<string, string>? data = null;
        if (d.InputBool("hasData"))
        {
            data = [];
            if (Opt(d.InputString("type")) is { } t) data["type"] = t;
            if (Opt(d.InputString("action")) is { } a) data["action"] = a;
            if (Opt(d.InputString("kind")) is { } k) data["kind"] = k;
            if (Opt(d.InputString("idKey")) is { } key) data[key] = d.InputString("idValue");
        }

        var (type, entityType, entityId) = UserNotificationService.Classify(data);

        type.ToString().Should().Be(d.ExpectedString("type"));
        Show(entityType).Should().Be(d.ExpectedString("entityType"));
        (entityId is not null).Should().Be(d.Expected.GetProperty("hasEntityId").GetBoolean());
    }

    [Theory, MemberData(nameof(MarkReadCases))]
    public async Task MarkRead_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        var state = d.InputString("notification");
        var readEarlier = Now.AddDays(-1);
        var n = new UserNotification { Id = EntityId, UserId = UserId, Type = UserNotificationType.General, Title = "t", Body = "b", ReadAt = state == "read" ? readEarlier : null };
        c.M<IUserNotificationRepository>().Setup(r => r.GetAsync(EntityId, UserId, It.IsAny<CancellationToken>())).ReturnsAsync(state == "missing" ? null : n);

        var act = () => c.Create<UserNotificationService>().MarkReadAsync(UserId, EntityId);

        if (d.ExpectedString("outcome") == "Success")
        {
            var dto = await act();
            if (state == "read") dto.ReadAt.Should().Be(readEarlier);
            else dto.ReadAt.Should().NotBeNull();
            c.M<IUserNotificationRepository>().Verify(r => r.UpdateAsync(n, It.IsAny<CancellationToken>()), d.Expected.GetProperty("updated").GetBoolean() ? Times.Once() : Times.Never());
        }
        else
        {
            await AssertErrorAsync(act, d);
            c.M<IUserNotificationRepository>().Verify(r => r.UpdateAsync(It.IsAny<UserNotification>(), It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
