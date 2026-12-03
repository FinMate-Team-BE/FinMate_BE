using FinMate.Application.Agent;
using FluentAssertions;
using Xunit;

namespace FinMate.Tests.Unit.Application.Agent;

/// <summary>Test trên máy 01/12: chưa có ngân sách mà chỉ báo "chưa đủ dữ liệu" nên người dùng không biết cần làm gì.</summary>
public class AgentMessagesTests
{
    [Theory]
    [InlineData("no_budgets", "ngân sách")]
    [InlineData("no_goals", "mục tiêu")]
    [InlineData("no_upcoming_items", "định kỳ")]
    [InlineData("no_open_loans", "vay")]
    [InlineData("no_spending_history", "khoản chi")]
    [InlineData("no_previous_period", "kỳ trước")]
    [InlineData("purchase_data_missing", "khoản mua")]
    [InlineData("category_not_found", "nhóm chi")]
    public void EachMissingDataCode_SaysWhatIsMissing(string code, string mentions)
        => AgentMessages.Insufficient(code).Should().NotBe(AgentMessages.Insufficient(null)).And.Contain(mentions);
}
