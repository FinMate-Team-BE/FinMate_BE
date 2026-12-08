using FinMate.Application.Admin.Commands;
using FinMate.Application.Common;
using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Admin;

public class ProviderConfigReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> CreateCases => UnitReportCaseData.Ids("Function392", typeof(ProviderConfigReportTests).FullName!);
    public static IEnumerable<object[]> ActivationCases => UnitReportCaseData.Ids("Function394", typeof(ProviderConfigReportTests).FullName!);
    public static IEnumerable<object[]> UpdateCases => UnitReportCaseData.Ids("Function398", typeof(ProviderConfigReportTests).FullName!);

    private static string? Opt(string s) => s == "null" ? null : s;
    private static string Text(UnitReportCaseData d, string key)
        => d.Input.TryGetProperty(key + "Length", out var len) ? new string('a', len.GetInt32()) : d.InputString(key);

    private static ProviderConfig Existing() => new() { Id = EntityId, ProviderKey = "momo", DisplayName = "MoMo", PackageName = "com.mservice.momotransfer", AccountType = AccountType.EWallet, IsActive = true };

    private static void VerifyAudit(ReportServiceMocks c, string auditEvent, bool written)
        => c.M<IAuditLogService>().Verify(a => a.LogAsync(auditEvent, UserId, It.IsAny<string?>(), It.IsAny<object?>(), It.IsAny<CancellationToken>()), written ? Times.Once() : Times.Never());

    [Theory, MemberData(nameof(CreateCases))]
    public async Task Create_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        var repo = c.M<IProviderConfigRepository>();
        repo.Setup(r => r.ExistsByProviderKeyAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("keyTaken"));
        repo.Setup(r => r.ExistsByPackageNameAsync(It.IsAny<string>(), null, It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("packageTaken"));
        ProviderConfig? added = null;
        repo.Setup(r => r.AddAsync(It.IsAny<ProviderConfig>(), It.IsAny<CancellationToken>())).Callback<ProviderConfig, CancellationToken>((p, _) => added = p);
        var command = new CreateProviderConfigCommand(UserId, Text(d, "providerKey"), Text(d, "displayName"), Text(d, "packageName"), (AccountType)d.Input.GetProperty("accountType").GetInt32(), null);

        var act = () => c.Create<CreateProviderConfigCommandHandler>().HandleAsync(command);

        if (d.ExpectedString("outcome") == "Success")
        {
            await act();
            added.Should().NotBeNull();
            added!.IsActive.Should().BeTrue();
            added.DisplayName.Should().Be(d.ExpectedString("displayName"));
            added.PackageName.Should().Be(d.ExpectedString("packageName"));
            VerifyAudit(c, AuditEvents.AdminProviderConfigCreated, true);
        }
        else
        {
            await AssertErrorAsync(act, d);
            repo.Verify(r => r.AddAsync(It.IsAny<ProviderConfig>(), It.IsAny<CancellationToken>()), Times.Never);
            VerifyAudit(c, AuditEvents.AdminProviderConfigCreated, false);
        }
    }

    [Theory, MemberData(nameof(ActivationCases))]
    public async Task SetActivation_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        var config = Existing();
        config.IsActive = d.InputBool("currentlyActive");
        c.M<IProviderConfigRepository>().Setup(r => r.GetByIdAsync(EntityId, It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("exists") ? config : null);

        var act = () => c.Create<SetProviderConfigActivationCommandHandler>().HandleAsync(new SetProviderConfigActivationCommand(UserId, EntityId, d.InputBool("isActive"), null));

        if (d.ExpectedString("outcome") == "Success")
        {
            var dto = await act();
            config.IsActive.Should().Be(d.InputBool("isActive"));
            var changed = d.Expected.GetProperty("changed").GetBoolean();
            c.M<IProviderConfigRepository>().Verify(r => r.UpdateAsync(config, It.IsAny<CancellationToken>()), changed ? Times.Once() : Times.Never());
            VerifyAudit(c, AuditEvents.AdminProviderConfigActivationChanged, changed);
        }
        else
        {
            await AssertErrorAsync(act, d);
            VerifyAudit(c, AuditEvents.AdminProviderConfigActivationChanged, false);
        }
    }

    [Theory, MemberData(nameof(UpdateCases))]
    public async Task Update_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        var config = Existing();
        var repo = c.M<IProviderConfigRepository>();
        repo.Setup(r => r.GetByIdAsync(EntityId, It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("exists") ? config : null);
        repo.Setup(r => r.ExistsByPackageNameAsync(It.IsAny<string>(), EntityId, It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("packageTaken"));
        var type = d.InputString("accountType");
        var displayName = d.Input.TryGetProperty("displayNameLength", out var len) ? new string('a', len.GetInt32()) : Opt(d.InputString("displayName"));
        var command = new UpdateProviderConfigCommand(UserId, EntityId, Opt(d.InputString("providerKey")), displayName, Opt(d.InputString("packageName")),
            type == "null" ? null : Enum.Parse<AccountType>(type), null);

        var act = () => c.Create<UpdateProviderConfigCommandHandler>().HandleAsync(command);

        if (d.ExpectedString("outcome") == "Success")
        {
            await act();
            config.ProviderKey.Should().Be("momo");
            config.DisplayName.Should().Be(d.ExpectedString("displayName"));
            config.PackageName.Should().Be(d.ExpectedString("packageName"));
            config.AccountType.ToString().Should().Be(d.ExpectedString("accountType"));
            VerifyAudit(c, AuditEvents.AdminProviderConfigUpdated, true);
        }
        else
        {
            await AssertErrorAsync(act, d);
            repo.Verify(r => r.UpdateAsync(It.IsAny<ProviderConfig>(), It.IsAny<CancellationToken>()), Times.Never);
            VerifyAudit(c, AuditEvents.AdminProviderConfigUpdated, false);
        }
    }
}
