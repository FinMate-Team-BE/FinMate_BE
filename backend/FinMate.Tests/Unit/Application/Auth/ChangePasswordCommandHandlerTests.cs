using FinMate.Application.Auth.Commands;
using FinMate.Application.Common;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Entities;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using FluentValidation;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Auth;

public class ChangePasswordCommandHandlerTests(ITestOutputHelper output)
{
    private readonly Mock<IUserRepository> _users = new();
    private readonly Mock<IPasswordHasher> _hasher = new();
    private readonly Mock<IRefreshTokenRepository> _refresh = new();
    private readonly Mock<IAccessTokenRevocationStore> _access = new();
    private readonly Mock<IAuditLogService> _audit = new();
    private readonly List<string> _order = [];
    private UnitReportCaseData _data = null!;
    private User _user = null!;

    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function6", typeof(ChangePasswordCommandHandlerTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task HandleAsync_ReportCase(string caseId)
    {
        _data = UnitReportCaseData.Load(caseId);
        _data.Record(output);
        ChangePasswordCommandHandler handler = Prepare();
        ChangePasswordCommand command = new(_user.Id, _data.InputString("currentPassword"), _data.InputString("newPassword"));
        Func<Task> act = () => handler.HandleAsync(command);
        switch (_data.ExpectedString("outcome"))
        {
            case "Success": await AssertSuccessAsync(act); return;
            case "ValidationException":
                var validation = await act.Should().ThrowAsync<ValidationException>();
                validation.Which.Errors.Should().Contain(e => e.PropertyName == _data.ExpectedString("validationField"));
                _users.Verify(r => r.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
                break;
            case "NotFoundException": await act.Should().ThrowAsync<NotFoundException>(); break;
            case "AuthenticationException":
                var authentication = await act.Should().ThrowAsync<AuthenticationException>();
                authentication.Which.ErrorCode.Should().Be(_data.ExpectedString("errorCode"));
                break;
            default: throw new InvalidOperationException("Unsupported report expectation.");
        }
        AssertNoChanges();
    }

    private ChangePasswordCommandHandler Prepare()
    {
        _user = new User { Id = Guid.Parse("11111111-1111-1111-1111-111111111111"), Email = "user@finmate.local", DisplayName = "Test User", PasswordHash = _data.InputNullableString("initialPasswordHash") };
        _users.Setup(r => r.GetByIdAsync(_user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(_data.InputBool("userExists") ? _user : null);
        _hasher.Setup(h => h.Verify(_data.InputString("currentPassword"), It.IsAny<string>())).Returns(_data.InputBool("passwordMatches"));
        _hasher.Setup(h => h.Hash(_data.InputString("newPassword"))).Returns(_data.ExpectedString("passwordHash"));
        _users.Setup(r => r.UpdateAsync(_user, It.IsAny<CancellationToken>())).Callback(() => _order.Add("update")).Returns(Task.CompletedTask);
        _refresh.Setup(r => r.RevokeAllForUserAsync(_user.Id, It.IsAny<CancellationToken>())).Callback(() => _order.Add("refresh")).Returns(Task.CompletedTask);
        _access.Setup(r => r.RevokeAllAsync(_user.Id, It.IsAny<CancellationToken>())).Callback(() => _order.Add("access")).Returns(Task.CompletedTask);
        _audit.Setup(a => a.LogAsync(AuditEvents.PasswordChanged, _user.Id, null, null, It.IsAny<CancellationToken>())).Callback(() => _order.Add("audit")).Returns(Task.CompletedTask);
        return new ChangePasswordCommandHandler(_users.Object, _hasher.Object, _refresh.Object, _audit.Object,
            new ChangePasswordCommandValidator(), _data.InputBool("accessRevocationConfigured") ? _access.Object : null);
    }

    private async Task AssertSuccessAsync(Func<Task> act)
    {
        DateTimeOffset before = DateTimeOffset.UtcNow;
        await act.Should().NotThrowAsync();
        _user.PasswordHash.Should().Be(_data.ExpectedString("passwordHash")).And.NotBe(_data.InputString("newPassword"));
        _user.UpdatedAt.Should().BeOnOrAfter(before).And.BeOnOrBefore(DateTimeOffset.UtcNow);
        _users.Verify(r => r.UpdateAsync(_user, It.IsAny<CancellationToken>()), Times.Once);
        _hasher.Verify(h => h.Hash(_data.InputString("newPassword")), Times.Once);
        if (_data.InputBool("accessRevocationConfigured")) _order.Should().Equal("update", "refresh", "access", "audit");
        else _order.Should().Equal("update", "refresh", "audit");
    }

    private void AssertNoChanges()
    {
        _users.Verify(r => r.UpdateAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Never);
        _hasher.Verify(h => h.Hash(It.IsAny<string>()), Times.Never);
        _order.Should().BeEmpty();
        if (!_data.InputBool("userExists") || _user.PasswordHash is null || _data.ExpectedString("outcome") == "ValidationException")
            _hasher.Verify(h => h.Verify(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }
}
