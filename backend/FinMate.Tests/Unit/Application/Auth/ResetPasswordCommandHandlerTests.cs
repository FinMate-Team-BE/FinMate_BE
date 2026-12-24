using FinMate.Application.Auth.Commands;
using FinMate.Application.Auth.Otp;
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

public class ResetPasswordCommandHandlerTests(ITestOutputHelper output)
{
    private readonly Mock<IUserRepository> _users = new();
    private readonly Mock<IOtpService> _otp = new();
    private readonly Mock<IPasswordHasher> _hasher = new();
    private readonly Mock<IRefreshTokenRepository> _refresh = new();
    private readonly Mock<IAccessTokenRevocationStore> _revocation = new();
    private readonly Mock<IAuditLogService> _audit = new();
    private readonly Mock<ICacheService> _cache = new();
    private readonly List<string> _order = [];
    private UnitReportCaseData _data = null!;
    private User _user = null!;
    private DateTimeOffset? _originalVerifiedAt;

    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function5", typeof(ResetPasswordCommandHandlerTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task HandleAsync_ReportCase(string caseId)
    {
        _data = UnitReportCaseData.Load(caseId);
        _data.Record(output);
        ResetPasswordCommandHandler handler = Prepare();
        ResetPasswordCommand command = new(_data.InputString("email"), _data.InputString("code"), _data.InputString("newPassword"));
        Func<Task> act = () => handler.HandleAsync(command);
        switch (_data.ExpectedString("outcome"))
        {
            case "ValidationException": await AssertValidationAsync(act); break;
            case "BusinessRuleException": await AssertRejectionAsync(act); break;
            case "Success": await AssertSuccessAsync(act); return;
            default: throw new InvalidOperationException("Unsupported report expectation.");
        }
        AssertNoChanges();
    }

    private ResetPasswordCommandHandler Prepare()
    {
        string email = _data.InputString("email");
        string password = _data.InputString("newPassword");
        _originalVerifiedAt = _data.InputBool("alreadyVerified") ? new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero) : null;
        _user = new User { Id = Guid.Parse("11111111-1111-1111-1111-111111111111"), Email = email, DisplayName = "Test User", PasswordHash = _data.InputNullableString("initialPasswordHash"), EmailVerifiedAt = _originalVerifiedAt };
        _otp.Setup(s => s.VerifyAsync(email, OtpPurpose.ResetPassword, _data.InputString("code"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Enum.Parse<OtpVerifyResult>(_data.InputString("otpResult")));
        _users.Setup(r => r.GetByEmailAsync(email, It.IsAny<CancellationToken>())).ReturnsAsync(_data.InputBool("userExists") ? _user : null);
        _hasher.Setup(h => h.Hash(password)).Returns(_data.ExpectedString("passwordHash"));
        _users.Setup(r => r.UpdateAsync(_user, It.IsAny<CancellationToken>())).Callback(() => _order.Add("update")).Returns(Task.CompletedTask);
        _refresh.Setup(r => r.RevokeAllForUserAsync(_user.Id, It.IsAny<CancellationToken>())).Callback(() => _order.Add("refresh")).Returns(Task.CompletedTask);
        _revocation.Setup(r => r.RevokeAllAsync(_user.Id, It.IsAny<CancellationToken>())).Callback(() => _order.Add("access")).Returns(Task.CompletedTask);
        _audit.Setup(a => a.LogAsync(AuditEvents.PasswordReset, _user.Id, null, null, It.IsAny<CancellationToken>())).Callback(() => _order.Add("audit")).Returns(Task.CompletedTask);
        _cache.Setup(c => c.RemoveAsync(CacheKeys.UserProfile(_user.Id), It.IsAny<CancellationToken>()))
            .Returns(() => { _order.Add("cache"); return _data.InputBool("cacheFails") ? Task.FromException(new InvalidOperationException("Synthetic cache failure")) : Task.CompletedTask; });
        bool optional = _data.InputBool("optionalServices");
        return new ResetPasswordCommandHandler(_users.Object, _otp.Object, _hasher.Object, _refresh.Object, _audit.Object,
            new ResetPasswordCommandValidator(), optional ? _revocation.Object : null, optional ? _cache.Object : null);
    }

    private async Task AssertValidationAsync(Func<Task> act)
    {
        var error = await act.Should().ThrowAsync<ValidationException>();
        error.Which.Errors.Should().Contain(e => e.PropertyName == _data.ExpectedString("validationField"));
        _otp.Verify(s => s.VerifyAsync(It.IsAny<string>(), It.IsAny<OtpPurpose>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private async Task AssertRejectionAsync(Func<Task> act)
    {
        var error = await act.Should().ThrowAsync<BusinessRuleException>();
        error.Which.ErrorCode.Should().Be(_data.ExpectedString("errorCode"));
        _otp.Verify(s => s.VerifyAsync(_data.InputString("email"), OtpPurpose.ResetPassword, _data.InputString("code"), It.IsAny<CancellationToken>()), Times.Once);
        if (_data.InputString("otpResult") != "Valid")
            _users.Verify(r => r.GetByEmailAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private async Task AssertSuccessAsync(Func<Task> act)
    {
        DateTimeOffset before = DateTimeOffset.UtcNow;
        await act.Should().NotThrowAsync();
        _user.PasswordHash.Should().Be(_data.ExpectedString("passwordHash")).And.NotBe(_data.InputString("newPassword"));
        _user.EmailVerifiedAt.Should().NotBeNull();
        if (_originalVerifiedAt is not null) _user.EmailVerifiedAt.Should().Be(_originalVerifiedAt);
        else _user.EmailVerifiedAt!.Value.Should().BeOnOrAfter(before).And.BeOnOrBefore(DateTimeOffset.UtcNow);
        _users.Verify(r => r.UpdateAsync(_user, It.IsAny<CancellationToken>()), Times.Once);
        _hasher.Verify(h => h.Hash(_data.InputString("newPassword")), Times.Once);
        _refresh.Verify(r => r.RevokeAllForUserAsync(_user.Id, It.IsAny<CancellationToken>()), Times.Once);
        _audit.Verify(a => a.LogAsync(AuditEvents.PasswordReset, _user.Id, null, null, It.IsAny<CancellationToken>()), Times.Once);
        if (_data.InputBool("optionalServices"))
        {
            _revocation.Verify(r => r.RevokeAllAsync(_user.Id, It.IsAny<CancellationToken>()), Times.Once);
            _cache.Verify(c => c.RemoveAsync(CacheKeys.UserProfile(_user.Id), It.IsAny<CancellationToken>()), Times.Once);
            _order.Should().Equal("update", "refresh", "access", "audit", "cache");
        }
        else _order.Should().Equal("update", "refresh", "audit");
    }

    private void AssertNoChanges()
    {
        _users.Verify(r => r.UpdateAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Never);
        _hasher.Verify(h => h.Hash(It.IsAny<string>()), Times.Never);
        _refresh.Verify(r => r.RevokeAllForUserAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        _revocation.Verify(r => r.RevokeAllAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        _audit.Verify(a => a.LogAsync(It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<string?>(), It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Never);
        _cache.Verify(c => c.RemoveAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        _order.Should().BeEmpty();
    }

}
