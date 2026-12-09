using FinMate.Application.Ops;
using FinMate.Domain.Enums;
using FluentAssertions;
using Xunit;

namespace FinMate.Tests.Unit.Application;

public class OpsPermissionsTests
{
    [Theory]
    [InlineData(UserRole.Staff, OpsCapability.HandleTickets, true)]
    [InlineData(UserRole.Staff, OpsCapability.AccessCustomerData, true)]
    [InlineData(UserRole.Staff, OpsCapability.CreateDraftTransactions, true)]
    [InlineData(UserRole.Staff, OpsCapability.EmergencyLock, true)]
    [InlineData(UserRole.Staff, OpsCapability.ProposeApprovals, true)]
    [InlineData(UserRole.Staff, OpsCapability.ManageTickets, false)]
    [InlineData(UserRole.Staff, OpsCapability.DecideApprovals, false)]
    [InlineData(UserRole.Staff, OpsCapability.ViewDashboard, false)]
    [InlineData(UserRole.Staff, OpsCapability.ManageCannedReplies, false)]
    [InlineData(UserRole.Staff, OpsCapability.ViewOpsAudit, false)]
    [InlineData(UserRole.Staff, OpsCapability.ViewAiStats, false)]
    [InlineData(UserRole.Staff, OpsCapability.ManageSystem, false)]
    [InlineData(UserRole.OpsManager, OpsCapability.HandleTickets, true)]
    [InlineData(UserRole.OpsManager, OpsCapability.ManageTickets, true)]
    [InlineData(UserRole.OpsManager, OpsCapability.DecideApprovals, true)]
    [InlineData(UserRole.OpsManager, OpsCapability.ViewDashboard, true)]
    [InlineData(UserRole.OpsManager, OpsCapability.ManageCannedReplies, true)]
    [InlineData(UserRole.OpsManager, OpsCapability.ViewOpsAudit, true)]
    [InlineData(UserRole.OpsManager, OpsCapability.ViewAiStats, true)]
    [InlineData(UserRole.OpsManager, OpsCapability.ManageSystem, false)]
    [InlineData(UserRole.Admin, OpsCapability.HandleTickets, true)]
    [InlineData(UserRole.Admin, OpsCapability.DecideApprovals, true)]
    [InlineData(UserRole.Admin, OpsCapability.ManageSystem, true)]
    [InlineData(UserRole.User, OpsCapability.HandleTickets, false)]
    [InlineData(UserRole.Staff, OpsCapability.ViewMonitoring, false)]
    [InlineData(UserRole.Staff, OpsCapability.ManageIncidents, false)]
    [InlineData(UserRole.OpsManager, OpsCapability.ViewMonitoring, true)]
    [InlineData(UserRole.OpsManager, OpsCapability.ManageIncidents, true)]
    [InlineData(UserRole.Admin, OpsCapability.ViewMonitoring, true)]
    [InlineData(UserRole.Staff, OpsCapability.ViewProductKpi, false)]
    [InlineData(UserRole.OpsManager, OpsCapability.ViewProductKpi, true)]
    [InlineData(UserRole.Admin, OpsCapability.ViewProductKpi, true)]
    [InlineData(UserRole.Staff, OpsCapability.MaintainCatalog, true)]
    [InlineData(UserRole.Staff, OpsCapability.DraftForecastConfig, true)]
    [InlineData(UserRole.Staff, OpsCapability.ApproveForecastConfig, false)]
    [InlineData(UserRole.Staff, OpsCapability.ApproveAgentContent, false)]
    [InlineData(UserRole.OpsManager, OpsCapability.MaintainCatalog, true)]
    [InlineData(UserRole.OpsManager, OpsCapability.DraftForecastConfig, true)]
    [InlineData(UserRole.OpsManager, OpsCapability.ApproveForecastConfig, true)]
    [InlineData(UserRole.OpsManager, OpsCapability.ApproveAgentContent, true)]
    [InlineData(UserRole.Admin, OpsCapability.ApproveForecastConfig, true)]
    [InlineData(UserRole.Admin, OpsCapability.ApproveAgentContent, true)]
    [InlineData(UserRole.Staff, OpsCapability.HandleDataRequests, true)]
    [InlineData(UserRole.Staff, OpsCapability.ViewDataRequestCompliance, false)]
    [InlineData(UserRole.OpsManager, OpsCapability.HandleDataRequests, true)]
    [InlineData(UserRole.OpsManager, OpsCapability.ViewDataRequestCompliance, true)]
    [InlineData(UserRole.Admin, OpsCapability.HandleDataRequests, true)]
    [InlineData(UserRole.Admin, OpsCapability.ViewDataRequestCompliance, true)]
    public void MatrixMatchesTheOperatingModel(UserRole role, OpsCapability capability, bool expected)
        => OpsPermissions.For(role).HasFlag(capability).Should().Be(expected);

    [Fact]
    public void AnOrdinaryUserHasNoCapabilityAtAll()
        => OpsPermissions.For(UserRole.User).Should().Be(OpsCapability.None);

    [Fact]
    public void NamesListsOnlyWhatWasGranted()
        => OpsPermissions.Names(OpsCapability.HandleTickets | OpsCapability.ViewDashboard)
            .Should().BeEquivalentTo("HandleTickets", "ViewDashboard");

    [Theory]
    [InlineData(UserRole.Admin, UserRole.OpsManager)]
    [InlineData(UserRole.Admin, UserRole.Staff)]
    [InlineData(UserRole.OpsManager, UserRole.Staff)]
    [InlineData(UserRole.Staff, UserRole.User)]
    public void RankDescendsWithPrivilege(UserRole higher, UserRole lower)
        => higher.Rank().Should().BeGreaterThan(lower.Rank());

    [Fact]
    public void EveryCapabilityIsItsOwnSingleBit_AndNoTwoShareOne()
    {
        var values = Enum.GetValues<OpsCapability>().Where(c => c != OpsCapability.None).Select(c => (long)c).ToList();

        values.Should().OnlyContain(v => v > 0 && (v & (v - 1)) == 0, "mỗi quyền là đúng một bit");
        values.Should().OnlyHaveUniqueItems();
        ((long)OpsCapability.HandleDataRequests).Should().Be(8_388_608);
        ((long)OpsCapability.ViewDataRequestCompliance).Should().Be(16_777_216);
    }

    /// <summary>
    /// Bit 14 (ModerateCommunity) và 15 (MuteCommunityAuthors) thuộc Cộng đồng đã gỡ (2026-12-09). Bit 14–15 còn trong role_permissions tới lần lưu
    /// quyền có thay đổi đầu tiên của vai trò đó, sau đó tự mất (vô hại). Không dùng lại hai bit này: một quyền mới dùng lại chúng sẽ âm thầm được cấp cho vai trò
    /// chưa lưu lại quyền.
    /// </summary>
    [Theory]
    [InlineData(1L << 14)]
    [InlineData(1L << 15)]
    public void TheRetiredCommunityBits_AreNeverReused(long retired)
    {
        Enum.GetValues<OpsCapability>().Select(c => (long)c).Should().NotContain(retired);
        ((long)RolePermissionRules.All & retired).Should().Be(0);
    }
}
