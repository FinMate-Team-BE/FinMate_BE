using FinMate.Application.Common;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using Xunit.Abstractions;
using FinMate.Application.Auth.Commands;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Legal;
using FinMate.Domain.Entities;
using FluentAssertions;
using FluentValidation;
using Moq;
using Xunit;

namespace FinMate.Tests.Unit.Application.Auth;

public class RegisterCommandHandlerTests
{
    private readonly Mock<IUserRepository> _userRepository = new();
    private readonly Mock<IPasswordHasher> _passwordHasher = new();
    private readonly Mock<IAuditLogService> _auditLogService = new();
    private readonly Mock<ILegalVersionProvider> _legal = new();
    private readonly RegisterCommandHandler _handler;
    private readonly ITestOutputHelper _output;

    public RegisterCommandHandlerTests(ITestOutputHelper output)
    {
        _output = output;
        _legal.Setup(l => l.CurrentTermsVersionAsync(It.IsAny<CancellationToken>())).ReturnsAsync(4);
        _handler = new RegisterCommandHandler(
            _userRepository.Object, _passwordHasher.Object, _auditLogService.Object, new RegisterCommandValidator(), _legal.Object);
    }

    [Fact]
    public async Task HandleAsync_EmailAlreadyExists_ThrowsConflictException()
    {
        _userRepository.Setup(r => r.ExistsByEmailAsync("taken@finmate.local", It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var command = new RegisterCommand("taken@finmate.local", "Password123!", "Test User");

        var act = () => _handler.HandleAsync(command);

        await act.Should().ThrowAsync<ConflictException>()
            .Where(e => e.ErrorCode == AuthErrorCodes.EmailAlreadyExists);
        _userRepository.Verify(r => r.AddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task HandleAsync_NewEmail_HashesPasswordAndPersistsUser()
    {
        _userRepository.Setup(r => r.ExistsByEmailAsync("new@finmate.local", It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        _passwordHasher.Setup(h => h.Hash("Password123!")).Returns("hashed-password");

        User? savedUser = null;
        _userRepository.Setup(r => r.AddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()))
            .Callback<User, CancellationToken>((u, _) => savedUser = u)
            .Returns(Task.CompletedTask);

        var command = new RegisterCommand("new@finmate.local", "Password123!", "Test User");

        var profile = await _handler.HandleAsync(command);

        savedUser.Should().NotBeNull();
        savedUser!.PasswordHash.Should().Be("hashed-password");
        savedUser.PasswordHash.Should().NotBe("Password123!");
        savedUser.Email.Should().Be("new@finmate.local");

        profile.Email.Should().Be("new@finmate.local");
        profile.DisplayName.Should().Be("Test User");

        _auditLogService.Verify(a => a.LogAsync(
            "Auth.User.Registered", savedUser.Id, null, null, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData("not-an-email", "Password123!", "Test User")]
    [InlineData("valid@finmate.local", "Password123!", "")]
    public async Task HandleAsync_InvalidFormat_ThrowsValidationExceptionAndDoesNotPersist(
        string email, string password, string displayName)
    {
        _userRepository.Setup(r => r.ExistsByEmailAsync(email, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var command = new RegisterCommand(email, password, displayName);

        var act = () => _handler.HandleAsync(command);

        await act.Should().ThrowAsync<ValidationException>();
        _userRepository.Verify(r => r.AddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Never);
    }


    private User? _saved;

    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function1", typeof(RegisterCommandHandlerTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task HandleAsync_ReportCase(string caseId)
    {
        UnitReportCaseData data = UnitReportCaseData.Load(caseId);
        data.Record(_output);
        RegisterCommandHandler handler = Prepare(data);
        RegisterCommand command = new(data.InputString("email"), data.InputString("password"), data.InputString("displayName"));
        if (data.ExpectedString("outcome") == "ValidationException")
            await AssertValidationAsync(handler, command, data.ExpectedString("validationField"));
        else
        {
            data.ExpectedString("outcome").Should().Be("Success");
            await AssertSuccessAsync(handler, command, data.ExpectedString("passwordHash"));
        }
    }

    private RegisterCommandHandler Prepare(UnitReportCaseData data)
    {
        string email = data.InputString("email");
        string password = data.InputString("password");
        _userRepository.Setup(r => r.ExistsByEmailAsync(email, It.IsAny<CancellationToken>())).ReturnsAsync(data.InputBool("emailExists"));
        _userRepository.Setup(r => r.AddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()))
            .Callback<User, CancellationToken>((u, _) => _saved = u).Returns(Task.CompletedTask);
        _passwordHasher.Setup(h => h.Hash(password)).Returns(data.ExpectedString("passwordHash"));
        _legal.Setup(l => l.CurrentTermsVersionAsync(It.IsAny<CancellationToken>())).ReturnsAsync(data.Input.GetProperty("termsVersion").GetInt32());
        return new RegisterCommandHandler(_userRepository.Object, _passwordHasher.Object, _auditLogService.Object, new RegisterCommandValidator(), _legal.Object);
    }

    private async Task AssertValidationAsync(RegisterCommandHandler handler, RegisterCommand command, string field)
    {
        Func<Task> act = () => handler.HandleAsync(command);
        var failure = await act.Should().ThrowAsync<ValidationException>();
        failure.Which.Errors.Should().Contain(e => e.PropertyName == field);
        _userRepository.Verify(r => r.AddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Never);
        _passwordHasher.Verify(h => h.Hash(It.IsAny<string>()), Times.Never);
        _auditLogService.Verify(a => a.LogAsync(It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<string?>(), It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private async Task AssertSuccessAsync(RegisterCommandHandler handler, RegisterCommand command, string expectedHash)
    {
        var profile = await handler.HandleAsync(command);
        _saved.Should().NotBeNull();
        _saved!.Email.Should().Be(command.Email);
        _saved.DisplayName.Should().Be(command.DisplayName);
        _saved.PasswordHash.Should().Be(expectedHash).And.NotBe(command.Password);
        _saved.Role.Should().Be(UserRole.User);
        profile.Email.Should().Be(command.Email);
        profile.DisplayName.Should().Be(command.DisplayName);
        _userRepository.Verify(r => r.AddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Once);
        _passwordHasher.Verify(h => h.Hash(command.Password), Times.Once);
        _auditLogService.Verify(a => a.LogAsync(AuditEvents.UserRegistered, _saved.Id, null, null, It.IsAny<CancellationToken>()), Times.Once);
    }
}
