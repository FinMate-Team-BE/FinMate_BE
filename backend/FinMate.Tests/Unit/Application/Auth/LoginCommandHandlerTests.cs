using FinMate.Application.Common;
using FinMate.Application.Common.Models;
using FinMate.Tests.Fixtures.UnitReport;
using FluentValidation;
using Xunit.Abstractions;
using FinMate.Application.Auth;
using FinMate.Application.Auth.Commands;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Entities;
using FluentAssertions;
using Moq;
using Xunit;

namespace FinMate.Tests.Unit.Application.Auth;

public class LoginCommandHandlerTests
{
    private readonly Mock<IUserRepository> _userRepository = new();
    private readonly Mock<IRefreshTokenRepository> _refreshTokenRepository = new();
    private readonly Mock<IPasswordHasher> _passwordHasher = new();
    private readonly Mock<ITokenService> _tokenService = new();
    private readonly Mock<IAuditLogService> _auditLogService = new();
    private readonly LoginCommandHandler _handler;
    private readonly ITestOutputHelper _output;

    public LoginCommandHandlerTests(ITestOutputHelper output)
    {
        _output = output;
        _handler = new LoginCommandHandler(
            _userRepository.Object,
            _refreshTokenRepository.Object,
            _passwordHasher.Object,
            _tokenService.Object,
            _auditLogService.Object,
            // Các test ở đây kiểm mật khẩu và khoá tài khoản, không kiểm xác minh email —
            // EmailVerificationGateTests mới là chỗ kiểm cổng đó.
            new AuthOptions(RequireEmailVerification: false),
            new LoginCommandValidator());
    }

    private static User MakeUser(bool isLocked = false) => new()
    {
        Id = Guid.NewGuid(),
        Email = "user@finmate.local",
        PasswordHash = "hashed",
        DisplayName = "Test User",
        IsLocked = isLocked,
    };

    [Fact]
    public async Task HandleAsync_WrongPassword_ThrowsAuthenticationException()
    {
        var user = MakeUser();
        _userRepository.Setup(r => r.GetByEmailAsync(user.Email, It.IsAny<CancellationToken>())).ReturnsAsync(user);
        _passwordHasher.Setup(h => h.Verify("wrong", user.PasswordHash!)).Returns(false);

        var act = () => _handler.HandleAsync(new LoginCommand(user.Email, "wrong"));

        await act.Should().ThrowAsync<AuthenticationException>()
            .Where(e => e.ErrorCode == AuthErrorCodes.InvalidCredentials);
        _tokenService.Verify(t => t.GenerateAccessToken(It.IsAny<User>()), Times.Never);
    }

    [Fact]
    public async Task HandleAsync_AccountLocked_ThrowsAuthenticationException()
    {
        var user = MakeUser(isLocked: true);
        _userRepository.Setup(r => r.GetByEmailAsync(user.Email, It.IsAny<CancellationToken>())).ReturnsAsync(user);
        _passwordHasher.Setup(h => h.Verify("correct", user.PasswordHash!)).Returns(true);

        var act = () => _handler.HandleAsync(new LoginCommand(user.Email, "correct"));

        await act.Should().ThrowAsync<AuthenticationException>()
            .Where(e => e.ErrorCode == AuthErrorCodes.AccountLocked);
    }

    [Fact]
    public async Task HandleAsync_ValidCredentials_IssuesTokensAndPersistsRefreshToken()
    {
        var user = MakeUser();
        _userRepository.Setup(r => r.GetByEmailAsync(user.Email, It.IsAny<CancellationToken>())).ReturnsAsync(user);
        _passwordHasher.Setup(h => h.Verify("correct", user.PasswordHash!)).Returns(true);
        _tokenService.Setup(t => t.GenerateAccessToken(user)).Returns("access-token");
        var expiresAt = DateTimeOffset.UtcNow.AddDays(30);
        _tokenService.Setup(t => t.GenerateRefreshToken())
            .Returns(new GeneratedRefreshToken("raw-refresh-token", "hashed-refresh-token", expiresAt));

        var result = await _handler.HandleAsync(new LoginCommand(user.Email, "correct"));

        result.AccessToken.Should().Be("access-token");
        result.RefreshToken.Should().Be("raw-refresh-token");

        _refreshTokenRepository.Verify(r => r.AddAsync(
            It.Is<RefreshToken>(rt => rt.UserId == user.Id && rt.TokenHash == "hashed-refresh-token"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task HandleAsync_GoogleOnlyAccountHasNoPasswordHash_ThrowsInvalidCredentialsNotCrash()
    {
        var user = MakeUser();
        user.PasswordHash = null;
        user.GoogleId = "google-sub-123";
        _userRepository.Setup(r => r.GetByEmailAsync(user.Email, It.IsAny<CancellationToken>())).ReturnsAsync(user);

        var act = () => _handler.HandleAsync(new LoginCommand(user.Email, "anything"));

        await act.Should().ThrowAsync<AuthenticationException>()
            .Where(e => e.ErrorCode == AuthErrorCodes.InvalidCredentials);

        // Review PR #48 (TP1): vẫn chạy BCrypt trên một hash giả, để tài khoản chỉ Google không trả lời nhanh hơn tài khoản có mật khẩu.
        _passwordHasher.Verify(h => h.Verify("anything", It.IsAny<string>()), Times.Once);
    }

    [Fact]
    public async Task HandleAsync_UnknownEmail_StillPaysForOneHashCheck()
    {
        // Review PR #48 (TP1): email không có từng trả lời ngay, còn email có thật thì chờ BCrypt (~250 ms): đo thời gian là dò được tài khoản.
        _userRepository.Setup(r => r.GetByEmailAsync("khong.co@finmate.local", It.IsAny<CancellationToken>())).ReturnsAsync((User?)null);

        var act = () => _handler.HandleAsync(new LoginCommand("khong.co@finmate.local", "anything"));

        await act.Should().ThrowAsync<AuthenticationException>().Where(e => e.ErrorCode == AuthErrorCodes.InvalidCredentials);
        _passwordHasher.Verify(h => h.Verify("anything", It.IsAny<string>()), Times.Once);
    }

    [Fact]
    public void TheDummyHashIsARealBcryptHashWithTheSameWorkFactor()
    {
        // Hash giả hỏng thì BCrypt ném lỗi (500 thay vì 401); work factor khác thì thời gian lại lệch.
        LoginCommandHandler.DummyHash.Should().StartWith("$2a$12$");
        new FinMate.Infrastructure.ExternalServices.BCryptPasswordHasher().Verify("bat-ky", LoginCommandHandler.DummyHash).Should().BeFalse();
    }


    private User _user = null!;

    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function2", typeof(LoginCommandHandlerTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task HandleAsync_ReportCase(string caseId)
    {
        UnitReportCaseData data = UnitReportCaseData.Load(caseId);
        data.Record(_output);
        LoginCommandHandler handler = Prepare(data);
        LoginCommand command = new(data.InputString("email"), data.InputString("password"));
        Func<Task<AuthResultDto>> act = () => handler.HandleAsync(command);
        switch (data.ExpectedString("outcome"))
        {
            case "ValidationException": await AssertValidationAsync(act, data.ExpectedString("validationField")); break;
            case "AuthenticationException": await AssertAuthenticationAsync(act, data.ExpectedString("errorCode")); break;
            case "Success": await AssertSuccessAsync(act, data); break;
            default: throw new InvalidOperationException("Unsupported report expectation.");
        }
    }

    private LoginCommandHandler Prepare(UnitReportCaseData data)
    {
        string email = data.InputString("email");
        _user = new User { Id = Guid.NewGuid(), Email = email, PasswordHash = data.InputString("passwordHash"), DisplayName = "Test User", IsLocked = data.InputBool("isLocked"), EmailVerifiedAt = data.InputBool("emailVerified") ? DateTimeOffset.UtcNow.AddDays(-1) : null };
        _userRepository.Setup(r => r.GetByEmailAsync(email, It.IsAny<CancellationToken>())).ReturnsAsync(data.InputBool("userExists") ? _user : null);
        _passwordHasher.Setup(h => h.Verify(data.InputString("password"), _user.PasswordHash!)).Returns(data.InputBool("passwordMatches"));
        _tokenService.Setup(t => t.GenerateAccessToken(_user)).Returns(data.ExpectedString("accessToken"));
        _tokenService.Setup(t => t.GenerateRefreshToken()).Returns(new GeneratedRefreshToken(data.ExpectedString("refreshToken"), data.ExpectedString("refreshTokenHash"), DateTimeOffset.UtcNow.AddDays(30)));
        return new LoginCommandHandler(_userRepository.Object, _refreshTokenRepository.Object, _passwordHasher.Object, _tokenService.Object, _auditLogService.Object,
            new AuthOptions(data.InputBool("requireEmailVerification")), new LoginCommandValidator());
    }

    private async Task AssertValidationAsync(Func<Task<AuthResultDto>> act, string field)
    {
        var error = await act.Should().ThrowAsync<ValidationException>();
        error.Which.Errors.Should().Contain(e => e.PropertyName == field);
        _userRepository.Verify(r => r.GetByEmailAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        _passwordHasher.Verify(h => h.Verify(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        AssertNoTokens();
    }

    private async Task AssertAuthenticationAsync(Func<Task<AuthResultDto>> act, string code)
    {
        var error = await act.Should().ThrowAsync<AuthenticationException>();
        error.Which.ErrorCode.Should().Be(code);
        _auditLogService.Verify(a => a.LogAsync(AuditEvents.LoginFailed, _user.Id, null, It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Once);
        AssertNoTokens();
    }

    private async Task AssertSuccessAsync(Func<Task<AuthResultDto>> act, UnitReportCaseData data)
    {
        AuthResultDto result = await act();
        result.AccessToken.Should().Be(data.ExpectedString("accessToken"));
        result.RefreshToken.Should().Be(data.ExpectedString("refreshToken"));
        _refreshTokenRepository.Verify(r => r.AddAsync(It.Is<RefreshToken>(t => t.UserId == _user.Id && t.TokenHash == data.ExpectedString("refreshTokenHash")), It.IsAny<CancellationToken>()), Times.Once);
        _auditLogService.Verify(a => a.LogAsync(AuditEvents.LoginSuccess, _user.Id, null, null, It.IsAny<CancellationToken>()), Times.Once);
    }

    private void AssertNoTokens()
    {
        _tokenService.Verify(t => t.GenerateAccessToken(It.IsAny<User>()), Times.Never);
        _refreshTokenRepository.Verify(r => r.AddAsync(It.IsAny<RefreshToken>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
