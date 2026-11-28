using FinMate.Application.Auth.Commands;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.DataRequests;
using FinMate.Domain.Entities;
using FluentAssertions;
using Moq;
using Xunit;

namespace FinMate.Tests.Unit.Application.Auth;

public class DeleteAccountCommandHandlerTests
{
    private readonly Mock<IUserRepository> _userRepository = new();
    private readonly Mock<IPasswordHasher> _passwordHasher = new();
    private readonly Mock<IRefreshTokenRepository> _refreshTokenRepository = new();
    private readonly Mock<IDataDeletionRequestRepository> _dataDeletionRequestRepository = new();
    private readonly Mock<IAuditLogService> _auditLogService = new();
    private readonly Mock<IDataSubjectRequestLedger> _ledger = new();
    private readonly DeleteAccountCommandHandler _handler;

    public DeleteAccountCommandHandlerTests()
    {
        _handler = new DeleteAccountCommandHandler(
            _userRepository.Object,
            _passwordHasher.Object,
            _refreshTokenRepository.Object,
            _dataDeletionRequestRepository.Object,
            _auditLogService.Object,
            _ledger.Object);
    }

    [Fact]
    public async Task HandleAsync_GoogleOnlyAccountHasNoPasswordHash_ThrowsInvalidCredentialsNotCrash()
    {
        var user = new User
        {
            Id = Guid.NewGuid(),
            Email = "person@gmail.com",
            PasswordHash = null,
            GoogleId = "google-sub-1",
            DisplayName = "Person",
        };
        _userRepository.Setup(r => r.GetByIdAsync(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(user);

        var act = () => _handler.HandleAsync(new DeleteAccountCommand(user.Id, "anything"));

        await act.Should().ThrowAsync<AuthenticationException>()
            .Where(e => e.ErrorCode == AuthErrorCodes.InvalidCredentials);
        _passwordHasher.Verify(h => h.Verify(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        _userRepository.Verify(r => r.UpdateAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task HandleAsync_TheLedgerSetsTheSchedule_AndEverythingIsSavedOnce()
    {
        var user = new User { Id = Guid.NewGuid(), Email = "p@x.vn", PasswordHash = "hash", DisplayName = "P" };
        _userRepository.Setup(r => r.GetByIdAsync(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(user);
        _passwordHasher.Setup(h => h.Verify("pw", "hash")).Returns(true);
        var order = new List<string>();
        _ledger.Setup(l => l.RecordErasureAsync(It.IsAny<DataDeletionRequest>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Callback<DataDeletionRequest, DateTimeOffset, CancellationToken>((d, now, _) => { d.ScheduledHardDeleteAt = now.AddDays(17); order.Add("ledger"); })
            .Returns(Task.CompletedTask);
        DataDeletionRequest? added = null;
        _dataDeletionRequestRepository.Setup(r => r.Add(It.IsAny<DataDeletionRequest>())).Callback<DataDeletionRequest>(d => { added = d; order.Add("add"); });
        _userRepository.Setup(r => r.UpdateAsync(user, It.IsAny<CancellationToken>())).Callback(() => order.Add("save")).Returns(Task.CompletedTask);

        await _handler.HandleAsync(new DeleteAccountCommand(user.Id, "pw"));

        order.Should().Equal("ledger", "add", "save");
        added!.Id.Should().NotBeEmpty("dòng sổ trỏ tới id này trước khi lưu");
        added.ScheduledHardDeleteAt.Should().Be(added.RequestedAt.AddDays(17), "lịch do sổ tính theo cấu hình, không còn hằng số 30 ngày");
        user.DeletedAt.Should().Be(added.RequestedAt);
        _userRepository.Verify(r => r.UpdateAsync(user, It.IsAny<CancellationToken>()), Times.Once);
    }
}
