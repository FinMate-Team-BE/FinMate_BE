using FinMate.Application.Admin.Commands;
using FinMate.Application.Common;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FluentAssertions;
using FluentValidation;
using Moq;
using Xunit;

namespace FinMate.Tests.Unit.Application.Admin;

/// <summary>Admin tạo tài khoản (Nhân viên, Quản lý...). Mỗi test ghim một điều endpoint phải giữ.</summary>
public class CreateAdminUserCommandHandlerTests
{
    private readonly Mock<IUserRepository> _users = new();
    private readonly Mock<IPasswordHasher> _hasher = new();
    private readonly Mock<IAuditLogService> _audit = new();
    private readonly Mock<FinMate.Application.Ops.IOpsAccessService> _access = new();
    private readonly Mock<IEmailSender> _email = new();
    private readonly CreateAdminUserCommandHandler _handler;
    private readonly Guid _adminId = Guid.NewGuid();

    public CreateAdminUserCommandHandlerTests()
    {
        _hasher.Setup(h => h.Hash(It.IsAny<string>())).Returns("hashed");
        _email.Setup(e => e.SendAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _handler = new CreateAdminUserCommandHandler(
            _users.Object, _hasher.Object, _audit.Object, new CreateAdminUserCommandValidator(), _access.Object, _email.Object);
    }

    private Task<CreateAdminUserResult> ActAsync(string email = "staff@finmate.vn", UserRole role = UserRole.Staff)
        => _handler.HandleAsync(new CreateAdminUserCommand(_adminId, email, "Nhân viên A", role, "vào đội hỗ trợ", "127.0.0.1"));

    [Theory]
    [InlineData(UserRole.Staff)]
    [InlineData(UserRole.OpsManager)]
    [InlineData(UserRole.Admin)]
    public async Task CreatesTheAccountWithTheChosenRoleAndRecordsWhoGrantedIt(UserRole role)
    {
        User? saved = null;
        _users.Setup(r => r.AddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>())).Callback<User, CancellationToken>((u, _) => saved = u);

        var result = await ActAsync(role: role);

        saved.Should().NotBeNull();
        saved!.Role.Should().Be(role);
        saved.RoleAssignment!.AssignedByUserId.Should().Be(_adminId);
        saved.EmailVerifiedAt.Should().BeNull("email chỉ được xác minh khi chủ tài khoản đặt mật khẩu bằng OTP");
        result.User.Email.Should().Be("staff@finmate.vn");
        result.InvitationEmailSent.Should().BeTrue();
    }

    [Fact]
    public async Task TheAdminNeverChoosesThePassword_AndTheRandomOneIsNotTheEmail()
    {
        await ActAsync();

        _hasher.Verify(h => h.Hash(It.Is<string>(p => p.Length >= 32 && p != "staff@finmate.vn")), Times.Once);
    }

    [Fact]
    public async Task EmailAlreadyInUseIsAConflictAndNothingIsSaved()
    {
        _users.Setup(r => r.ExistsByEmailAsync("staff@finmate.vn", It.IsAny<CancellationToken>())).ReturnsAsync(true);

        var act = () => ActAsync();

        await act.Should().ThrowAsync<ConflictException>();
        _users.Verify(r => r.AddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Never);
        _email.Verify(e => e.SendAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task AnActorWhoIsNoLongerAdminCannotCreateAccounts()
    {
        _access.Setup(a => a.RequireAsync(_adminId, It.IsAny<FinMate.Application.Ops.OpsCapability>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ForbiddenException("không đủ quyền"));

        var act = () => ActAsync();

        await act.Should().ThrowAsync<ForbiddenException>();
        _users.Verify(r => r.AddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task InvalidEmailIsRejectedBeforeAnythingElse()
    {
        var act = () => ActAsync(email: "khong-phai-email");

        await act.Should().ThrowAsync<ValidationException>();
        _users.Verify(r => r.AddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task AuditHasTheTargetAndRoleButNoPassword()
    {
        await ActAsync();

        _audit.Verify(a => a.LogAsync(
            AuditEvents.AdminUserCreated, _adminId, "127.0.0.1",
            It.Is<object>(m => m.ToString()!.Contains("Staff") && !m.ToString()!.ToLower().Contains("password")),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task WhenTheEmailProviderFailsTheAccountIsStillCreatedAndTheResultSaysSo()
    {
        _email.Setup(e => e.SendAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);

        var result = await ActAsync();

        result.InvitationEmailSent.Should().BeFalse();
        _users.Verify(r => r.AddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Once);
    }
}
