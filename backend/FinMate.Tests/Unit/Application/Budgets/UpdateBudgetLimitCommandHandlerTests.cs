using FinMate.Application.Budgets;
using FinMate.Application.Common;
using FinMate.Application.Budgets.Commands;
using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FluentAssertions;
using Moq;
using Xunit;
using FinMate.Tests.Fixtures.UnitReport;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Budgets;

public class UpdateBudgetLimitCommandHandlerTests
{
    private readonly Mock<IBudgetRepository> _budgetRepository = new();
    private readonly Mock<ICacheService> _cache = new();
    private readonly Mock<IAlertThresholdProvider> _thresholds = new();
    private readonly UpdateBudgetLimitCommandHandler _handler;
    private readonly ITestOutputHelper _output;

    public UpdateBudgetLimitCommandHandlerTests(ITestOutputHelper output)
    {
        _output = output;
        _thresholds
            .Setup(t => t.GetAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(AlertThresholds.Default);
        _handler = new UpdateBudgetLimitCommandHandler(
            _budgetRepository.Object, _cache.Object, new UpdateBudgetLimitCommandValidator(), _thresholds.Object);
    }

    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function39", typeof(UpdateBudgetLimitCommandHandlerTests).FullName!);

    [Theory, MemberData(nameof(Cases))]
    public async Task HandleAsync_ReportCase(string caseId)
    {
        UnitReportCaseData data = UnitReportCaseData.Load(caseId); data.Record(_output);
        Guid user = Guid.NewGuid(); var (budget, period) = Setup(user, 1_000_000, 0);
        if (!data.InputBool("budgetExists")) _budgetRepository.Setup(r => r.GetByIdAsync(budget.Id, user, It.IsAny<CancellationToken>())).ReturnsAsync((Budget?)null);
        long limit = data.Input.GetProperty("limitCents").GetInt64();
        Func<Task> act = () => _handler.HandleAsync(new UpdateBudgetLimitCommand(user, budget.Id, limit));
        if (data.ExpectedString("outcome") == "Success")
        {
            await act(); budget.LimitCents.Should().Be(limit); period.LimitCents.Should().Be(limit);
            _budgetRepository.Verify(r => r.UpdateAsync(budget, It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            await TransactionHandlerReportContext.AssertErrorAsync(act, data);
            budget.LimitCents.Should().Be(1_000_000);
            _budgetRepository.Verify(r => r.UpdateAsync(It.IsAny<Budget>(), It.IsAny<CancellationToken>()), Times.Never);
        }
    }

    private (Budget Budget, BudgetPeriod Period) Setup(Guid userId, long limitCents, long spentCents)
    {
        var budget = new Budget
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            LimitCents = limitCents,
            PeriodType = BudgetPeriodType.Monthly,
        };
        var period = new BudgetPeriod
        {
            Id = Guid.NewGuid(),
            BudgetId = budget.Id,
            LimitCents = limitCents,
            SpentCents = spentCents,
            AlertT1SentAt = DateTimeOffset.UtcNow,
            AlertT2SentAt = DateTimeOffset.UtcNow,
            AlertOverSentAt = DateTimeOffset.UtcNow,
        };

        _budgetRepository.Setup(r => r.GetByIdAsync(budget.Id, userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(budget);
        _budgetRepository.Setup(r => r.GetPeriodAsync(budget.Id, VietnamTime.CurrentMonthStart(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(period);

        return (budget, period);
    }

    [Fact]
    public async Task HandleAsync_RaisesLimitAboveSpending_ResetsAllThreeAlertFlags()
    {
        var userId = Guid.NewGuid();
        var (budget, period) = Setup(userId, limitCents: 1_000_000, spentCents: 900_000);

        // Nâng lên 10 triệu: 900k chỉ còn 9% → cả 3 ngưỡng đều chưa chạm lại.
        await _handler.HandleAsync(new UpdateBudgetLimitCommand(userId, budget.Id, 10_000_000));

        budget.LimitCents.Should().Be(10_000_000);
        period.LimitCents.Should().Be(10_000_000);
        period.AlertT1SentAt.Should().BeNull();
        period.AlertT2SentAt.Should().BeNull();
        period.AlertOverSentAt.Should().BeNull();
    }

    [Fact]
    public async Task HandleAsync_NewLimitStillBelowSpending_KeepsAlertFlags()
    {
        var userId = Guid.NewGuid();
        var (budget, period) = Setup(userId, limitCents: 1_000_000, spentCents: 1_500_000);

        await _handler.HandleAsync(new UpdateBudgetLimitCommand(userId, budget.Id, 1_200_000));

        period.AlertT1SentAt.Should().NotBeNull();
        period.AlertT2SentAt.Should().NotBeNull();
        period.AlertOverSentAt.Should().NotBeNull();
    }

    [Fact]
    public async Task HandleAsync_RaisesLimitPastOverspendButStillAbove70Percent_ResetsOnlyTheClearedFlags()
    {
        var userId = Guid.NewGuid();
        var (budget, period) = Setup(userId, limitCents: 1_000_000, spentCents: 900_000);

        // 900k / 1tr trước là 90% → 900k / 1.05tr là ~85.7%: vẫn trên 70% nhưng đã tụt xuống
        // dưới 90% và không còn vượt limit. Mỗi mốc xét độc lập nên chỉ 90 và 100 được mở lại.
        await _handler.HandleAsync(new UpdateBudgetLimitCommand(userId, budget.Id, 1_050_000));

        period.AlertT1SentAt.Should().NotBeNull();
        period.AlertT2SentAt.Should().BeNull();
        period.AlertOverSentAt.Should().BeNull();
    }
}
