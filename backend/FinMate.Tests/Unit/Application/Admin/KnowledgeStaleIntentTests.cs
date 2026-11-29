using FinMate.Application.Admin.Commands;
using FinMate.Application.Common;
using FluentAssertions;
using Xunit;

namespace FinMate.Tests.Unit.Application.Admin;

/// <summary>S2 (sửa sau review #39): ngưỡng "ý định cũ" lớn hơn hẳn thời gian tối đa của client AI Service (timeout × số lần thử), tính từ cấu hình, sàn 2 phút.</summary>
public class KnowledgeStaleIntentTests
{
    [Theory]
    [InlineData(15, 1, 120)]   // cấu hình hiện tại: 15 s × 4 = 1 phút < sàn
    [InlineData(60, 1, 240)]
    [InlineData(20, 3, 240)]   // thêm thử lại thì ngưỡng tăng theo
    public void TheThresholdIsFourTimesTheWorstCaseCall_WithATwoMinuteFloor(int timeoutSeconds, int attempts, int expectedSeconds)
    {
        var options = new AiRulesClientOptions { Timeout = TimeSpan.FromSeconds(timeoutSeconds), MaxAttempts = attempts };

        AdminKnowledgeService.StaleIntentAfter(options).Should().Be(TimeSpan.FromSeconds(expectedSeconds));
    }

    [Fact]
    public void TheDefaultsMatchTheClientAsConfigured_NoRetries()
    {
        var options = new AiRulesClientOptions();

        options.WorstCaseCall.Should().Be(TimeSpan.FromSeconds(15));
        AdminKnowledgeService.StaleIntentAfter(options).Should().BeGreaterThan(options.WorstCaseCall * 4 - TimeSpan.FromTicks(1));
    }
}
