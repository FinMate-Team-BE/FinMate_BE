using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.SavingGoals.Commands;
using FinMate.Domain.Entities;
using FluentAssertions;
using Moq;
using Xunit;

namespace FinMate.Tests.Unit.Application.SavingGoals;

/// <summary>
/// Review độc lập PR #61 (P2-3): sửa mục tiêu (cả lệnh chat <c>reschedule_named</c>) không kiểm hạn, nên đặt được hạn trong quá khứ hay cách đây hàng trăm năm.
/// Nay hạn MỚI phải ở tương lai như khi tạo, và không xa hơn <c>savingGoals.maxDeadlineYears</c> năm (cấu hình). Hạn giữ nguyên thì không kiểm lại, để mục tiêu
/// đã quá hạn vẫn đổi được tên hay số tiền.
/// </summary>
public class SavingGoalDeadlineValidatorTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Mock<ISavingGoalRepository> _goals = new();
    private readonly Mock<ISystemConfigProvider> _config = new();
    private readonly SavingGoal _goal;

    public SavingGoalDeadlineValidatorTests()
    {
        _goal = new SavingGoal { Id = Guid.NewGuid(), UserId = _userId, Name = "Mua xe", TargetCents = 100_000_000, Deadline = Now.AddDays(-10) };
        _goals.Setup(g => g.GetByIdAsync(_goal.Id, _userId, It.IsAny<CancellationToken>())).ReturnsAsync(_goal);
        _config.Setup(c => c.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SystemConfigSnapshot(1, new SystemConfigDocument { SavingGoals = new SavingGoalSettings { MaxDeadlineYears = 10 } }, null));
    }

    private async Task<IReadOnlyList<string>> UpdateErrorsAsync(DateTimeOffset? deadline)
        => (await new UpdateSavingGoalCommandValidator(_config.Object, _goals.Object).ValidateAsync(
            new UpdateSavingGoalCommand(_userId, _goal.Id, "Mua xe", 100_000_000, deadline))).Errors.Where(e => e.PropertyName == "Deadline").Select(e => e.ErrorMessage).ToList();

    private async Task<IReadOnlyList<string>> CreateErrorsAsync(DateTimeOffset? deadline)
        => (await new CreateSavingGoalCommandValidator(_config.Object).ValidateAsync(
            new CreateSavingGoalCommand(_userId, "Mua xe", 100_000_000, deadline))).Errors.Where(e => e.PropertyName == "Deadline").Select(e => e.ErrorMessage).ToList();

    [Fact]
    public async Task ANewDeadlineInThePast_IsRejected_AsWhenCreating()
    {
        (await UpdateErrorsAsync(Now.AddDays(-1))).Should().ContainSingle().Which.Should().Be("Hạn hoàn thành phải ở tương lai.");
        (await CreateErrorsAsync(Now.AddDays(-1))).Should().ContainSingle().Which.Should().Be("Hạn hoàn thành phải ở tương lai.");
    }

    [Fact]
    public async Task ADeadlineBeyondTheConfiguredCap_IsRejected_WithTheCapInTheMessage()
    {
        (await UpdateErrorsAsync(Now.AddYears(10).AddDays(2))).Should().ContainSingle().Which.Should().Contain("10 năm");
        (await CreateErrorsAsync(Now.AddYears(10).AddDays(2))).Should().ContainSingle().Which.Should().Contain("10 năm");
    }

    [Fact]
    public async Task ADeadlineWithinTheCap_OrNoDeadline_IsAccepted()
    {
        (await UpdateErrorsAsync(Now.AddYears(9))).Should().BeEmpty();
        (await UpdateErrorsAsync(null)).Should().BeEmpty();
        (await CreateErrorsAsync(Now.AddYears(9))).Should().BeEmpty();
    }

    [Fact]
    public async Task AnUnchangedOverdueDeadline_StillLetsTheUserRenameTheGoal()
        => (await UpdateErrorsAsync(_goal.Deadline)).Should().BeEmpty("app gửi lại hạn cũ khi chỉ đổi tên; mục tiêu quá hạn vẫn phải sửa được");

    [Fact]
    public async Task TheCapComesFromConfig_NotFromCode()
    {
        _config.Setup(c => c.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SystemConfigSnapshot(2, new SystemConfigDocument { SavingGoals = new SavingGoalSettings { MaxDeadlineYears = 60 } }, null));

        (await UpdateErrorsAsync(Now.AddYears(55))).Should().BeEmpty();
    }

    [Fact]
    public async Task TheLastDayOfTheCap_IsAccepted_EvenAtTheEndOfThatDay()
    {
        var lastDay = VietnamTime.DateOf(DateTimeOffset.UtcNow).AddYears(10);
        var endOfDay = new DateTimeOffset(lastDay.ToDateTime(new TimeOnly(23, 59, 59)), VietnamTime.Offset);

        (await UpdateErrorsAsync(endOfDay)).Should().BeEmpty("thẻ trợ lý đặt hạn đúng ngày trần và app gửi cuối ngày");
        (await UpdateErrorsAsync(endOfDay.AddDays(1))).Should().ContainSingle();
    }
}
