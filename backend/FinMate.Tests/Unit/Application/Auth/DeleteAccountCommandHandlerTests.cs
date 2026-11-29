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
            .ReturnsAsync((DataDeletionRequest d, DateTimeOffset now, CancellationToken _) => now.AddDays(20));
        DataDeletionRequest? added = null;
        _dataDeletionRequestRepository.Setup(r => r.Add(It.IsAny<DataDeletionRequest>())).Callback<DataDeletionRequest>(d => { added = d; order.Add("add"); });
        _userRepository.Setup(r => r.UpdateAsync(user, It.IsAny<CancellationToken>())).Callback(() => order.Add("save")).Returns(Task.CompletedTask);

        var result = await _handler.HandleAsync(new DeleteAccountCommand(user.Id, "pw"));

        order.Should().Equal("ledger", "add", "save");
        result.ScheduledHardDeleteAt.Should().Be(result.CompleteDueAt.AddDays(-3), "S4: trả cả lịch xoá và hạn cho app");
        added!.Id.Should().NotBeEmpty("dòng sổ trỏ tới id này trước khi lưu");
        added.ScheduledHardDeleteAt.Should().Be(added.RequestedAt.AddDays(17), "lịch do sổ tính theo cấu hình, không còn hằng số 30 ngày");
        user.DeletedAt.Should().Be(added.RequestedAt);
        _userRepository.Verify(r => r.UpdateAsync(user, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task HandleAsync_AGoogleOnlyAccount_DeletesWithAValidOtp_AndIsRefusedWithoutOne()
    {
        var otp = new Mock<FinMate.Application.Auth.Otp.IOtpService>();
        var handler = new DeleteAccountCommandHandler(_userRepository.Object, _passwordHasher.Object, _refreshTokenRepository.Object,
            _dataDeletionRequestRepository.Object, _auditLogService.Object, _ledger.Object, otp: otp.Object);
        var user = new User { Id = Guid.NewGuid(), Email = "g@gmail.com", PasswordHash = null, GoogleId = "sub", DisplayName = "G" };
        _userRepository.Setup(r => r.GetByIdAsync(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(user);
        var invalid = Enum.GetValues<FinMate.Application.Auth.Otp.OtpVerifyResult>().First(v => v != FinMate.Application.Auth.Otp.OtpVerifyResult.Valid);
        otp.Setup(o => o.VerifyAsync(It.IsAny<string>(), It.IsAny<FinMate.Application.Auth.Otp.OtpPurpose>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(invalid);
        otp.Setup(o => o.VerifyAsync(user.Email, FinMate.Application.Auth.Otp.OtpPurpose.AccountDeletion, "123456", It.IsAny<CancellationToken>()))
            .ReturnsAsync(FinMate.Application.Auth.Otp.OtpVerifyResult.Valid);

        var noCode = () => handler.HandleAsync(new DeleteAccountCommand(user.Id, null));
        await noCode.Should().ThrowAsync<AuthenticationException>().Where(e => e.ErrorCode == AuthErrorCodes.InvalidCredentials);
        var wrongCode = () => handler.HandleAsync(new DeleteAccountCommand(user.Id, null, "000000"));
        await wrongCode.Should().ThrowAsync<AuthenticationException>();

        await handler.HandleAsync(new DeleteAccountCommand(user.Id, null, "123456"));

        user.DeletedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task HandleAsync_AnAccountWithAPassword_IgnoresAnOtp()
    {
        var otp = new Mock<FinMate.Application.Auth.Otp.IOtpService>();
        otp.Setup(o => o.VerifyAsync(It.IsAny<string>(), It.IsAny<FinMate.Application.Auth.Otp.OtpPurpose>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(FinMate.Application.Auth.Otp.OtpVerifyResult.Valid);
        var handler = new DeleteAccountCommandHandler(_userRepository.Object, _passwordHasher.Object, _refreshTokenRepository.Object,
            _dataDeletionRequestRepository.Object, _auditLogService.Object, _ledger.Object, otp: otp.Object);
        var user = new User { Id = Guid.NewGuid(), Email = "p@x.vn", PasswordHash = "hash", DisplayName = "P" };
        _userRepository.Setup(r => r.GetByIdAsync(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(user);

        var act = () => handler.HandleAsync(new DeleteAccountCommand(user.Id, null, "123456"));

        await act.Should().ThrowAsync<AuthenticationException>();
        user.DeletedAt.Should().BeNull();
    }
}
