using FinMate.Application.DataRequests;
using FinMate.Domain.Enums;
using FluentAssertions;
using Xunit;

namespace FinMate.Tests.Unit.Application.DataRequests;

/// <summary>Review PR #43 (4): mọi giá trị dùng chung định nghĩa một lần; giá trị trên dây (JSON, query string) không đổi.</summary>
public class DataRequestValuesTests
{
    [Fact]
    public void QueryFilterValues_AreTheOnesOnTheWire()
    {
        DataRequestQueryValues.StatusOpen.Should().Be("open");
        DataRequestQueryValues.StatusClosed.Should().Be("closed");
        DataRequestQueryValues.StatusAll.Should().Be("all");
        DataRequestQueryValues.DueOverdue.Should().Be("overdue");
        DataRequestQueryValues.DueSoon.Should().Be("dueSoon");
        DataRequestQueryValues.AssigneeMe.Should().Be("me");
        DataRequestQueryValues.AssigneeNone.Should().Be("none");
    }

    [Fact]
    public void Channels_AreTheOnesOnTheWire()
        => DataRequestChannels.All.Should().Equal("email", "ticket", "other");

    [Fact]
    public void EnumWireNames_AreSnakeCase_AndUnchanged()
    {
        Enum.GetValues<DataSubjectRequestStatus>().Select(DataRequestNames.Of).Should().Equal("open", "completed", "rejected", "withdrawn");
        Enum.GetValues<DataSubjectRequestType>().Select(DataRequestNames.Of).Should().Equal("access", "erasure", "other");
        Enum.GetValues<DataSubjectRequestSource>().Select(DataRequestNames.Of).Should().Equal("app_export", "app_deletion", "ticket", "staff", "backfill");
        Enum.GetValues<DataSubjectRequestOutcome>().Select(DataRequestNames.Of).Should()
            .Equal("fulfilled", "unverifiable", "not_a_request", "duplicate", "customer_withdrew", "deletion_cancelled");
        Enum.GetValues<DataSubjectRequestEventKind>().Select(DataRequestNames.Of).Should()
            .Equal("received", "acknowledged", "claimed", "assigned", "type_changed", "linked", "completed", "rejected", "withdrawn", "rescheduled", "ticket_closed");
    }

    [Fact]
    public void TheOutcomeEventDetail_IsBuiltFromTheEnum()
        => DataRequestEventDetails.Outcome(DataSubjectRequestOutcome.DeletionCancelled).Should().Be("{\"outcome\":\"deletion_cancelled\"}");
}
