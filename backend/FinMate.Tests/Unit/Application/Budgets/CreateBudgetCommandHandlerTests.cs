using FinMate.Application.Budgets.Commands;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FluentAssertions;
using Moq;
using Xunit;
using FinMate.Tests.Fixtures.UnitReport;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Budgets;

public class CreateBudgetCommandHandlerTests
{
    private readonly Mock<IBudgetRepository> _budgetRepository = new();
    private readonly Mock<ICategoryRepository> _categoryRepository = new();
    private readonly Mock<ITransactionRepository> _transactionRepository = new();
    private readonly Mock<ICacheService> _cache = new();
    private readonly CreateBudgetCommandHandler _handler;
    private readonly ITestOutputHelper _output;

    public CreateBudgetCommandHandlerTests(ITestOutputHelper output)
    {
        _output = output;
        _budgetRepository.Setup(r => r.GetListForUserAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(new List<Budget>());
        _handler = new CreateBudgetCommandHandler(
            _budgetRepository.Object,
            _categoryRepository.Object,
            _transactionRepository.Object,
            _cache.Object,
            new CreateBudgetCommandValidator());
    }

    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function38", typeof(CreateBudgetCommandHandlerTests).FullName!);

    [Theory, MemberData(nameof(Cases))]
    public async Task HandleAsync_ReportCase(string caseId)
    {
        UnitReportCaseData data = UnitReportCaseData.Load(caseId); data.Record(_output);
        long limit = data.Input.GetProperty("limitCents").GetInt64();
        Guid user = Guid.NewGuid();
        Func<Task> act = () => _handler.HandleAsync(new CreateBudgetCommand(user, null, limit));
        if (data.ExpectedString("outcome") == "Success")
        {
            var result = await _handler.HandleAsync(new CreateBudgetCommand(user, null, limit));
            result.LimitCents.Should().Be(limit);
            _budgetRepository.Verify(r => r.AddAsync(It.Is<Budget>(b => b.LimitCents == limit), It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            await TransactionHandlerReportContext.AssertErrorAsync(act, data);
            _budgetRepository.Verify(r => r.AddAsync(It.IsAny<Budget>(), It.IsAny<CancellationToken>()), Times.Never);
        }
    }

    [Fact]
    public async Task HandleAsync_DuplicateBudget_ThrowsConflictException()
    {
        var userId = Guid.NewGuid();
        var category = new Category { Id = Guid.NewGuid(), Slug = "food", Name = "Ăn uống" };

        _categoryRepository.Setup(r => r.GetByIdAsync(category.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(category);
        _budgetRepository.Setup(r => r.ExistsAsync(userId, category.Id, BudgetPeriodType.Monthly, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var act = () => _handler.HandleAsync(new CreateBudgetCommand(userId, category.Id, 1_000_000));

        (await act.Should().ThrowAsync<ConflictException>())
            .Which.ErrorCode.Should().Be(BudgetErrorCodes.AlreadyExists);
    }

    [Fact]
    public async Task HandleAsync_CategoryOfAnotherUser_ThrowsNotFoundException()
    {
        var userId = Guid.NewGuid();
        var category = new Category { Id = Guid.NewGuid(), UserId = Guid.NewGuid(), Slug = "x", Name = "X" };

        _categoryRepository.Setup(r => r.GetByIdAsync(category.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(category);

        var act = () => _handler.HandleAsync(new CreateBudgetCommand(userId, category.Id, 1_000_000));

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task HandleAsync_CreatedMidMonth_BackfillsPeriodWithAlreadySpentAmount()
    {
        var userId = Guid.NewGuid();
        var category = new Category { Id = Guid.NewGuid(), Slug = "food", Name = "Ăn uống" };

        _categoryRepository.Setup(r => r.GetByIdAsync(category.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(category);
        _budgetRepository.Setup(r => r.ExistsAsync(userId, category.Id, BudgetPeriodType.Monthly, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        _transactionRepository.Setup(r => r.SumNetSpendAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<Transaction, bool>>>(), It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(320_000);

        BudgetPeriod? added = null;
        _budgetRepository.Setup(r => r.AddPeriod(It.IsAny<BudgetPeriod>()))
            .Callback<BudgetPeriod>(p => added = p);

        var result = await _handler.HandleAsync(new CreateBudgetCommand(userId, category.Id, 1_000_000));

        added.Should().NotBeNull();
        added!.SpentCents.Should().Be(320_000);
        added.LimitCents.Should().Be(1_000_000);
        result.CategorySlug.Should().Be("food");
        result.PeriodType.Should().Be("monthly");
    }

    [Fact]
    public async Task HandleAsync_TotalBudget_DoesNotLookUpCategory()
    {
        var userId = Guid.NewGuid();

        _budgetRepository.Setup(r => r.ExistsAsync(userId, null, BudgetPeriodType.Monthly, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        _transactionRepository.Setup(r => r.SumNetSpendAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<Transaction, bool>>>(), It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(0);

        var result = await _handler.HandleAsync(new CreateBudgetCommand(userId, null, 5_000_000));

        result.CategoryId.Should().BeNull();
        _categoryRepository.Verify(
            r => r.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task HandleAsync_CategoryLimitAboveTotal_ThrowsBusinessRule_AndDoesNotSave()
    {
        var userId = Guid.NewGuid();
        var category = new Category { Id = Guid.NewGuid(), Slug = "education", Name = "Giáo dục" };
        _categoryRepository.Setup(r => r.GetByIdAsync(category.Id, It.IsAny<CancellationToken>())).ReturnsAsync(category);
        _budgetRepository.Setup(r => r.GetListForUserAsync(userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Budget> { new() { Id = Guid.NewGuid(), UserId = userId, LimitCents = 7_000_000 } });

        var act = () => _handler.HandleAsync(new CreateBudgetCommand(userId, category.Id, 8_000_000));

        (await act.Should().ThrowAsync<BusinessRuleException>()).Which.ErrorCode.Should().Be(BudgetErrorCodes.CategoryExceedsTotal);
        _budgetRepository.Verify(r => r.AddAsync(It.IsAny<Budget>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
