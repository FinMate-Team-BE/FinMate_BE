using FinMate.Application.Auth.Commands;
using FinMate.Application.Auth.Otp;
using FinMate.Application.Common;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.DataRequests;
using FinMate.Application.Groups;
using FinMate.Application.Ops;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Auth;

public class DeleteAccountCommandHandlerTests(ITestOutputHelper output)
{
    private readonly Mock<IUserRepository> _users = new();
    private readonly Mock<IPasswordHasher> _hasher = new();
    private readonly Mock<IRefreshTokenRepository> _refresh = new();
    private readonly Mock<IDataDeletionRequestRepository> _deletions = new();
    private readonly Mock<IAuditLogService> _audit = new();
    private readonly Mock<IDataSubjectRequestLedger> _ledger = new();
    private readonly Mock<IGroupOwnershipHandover> _handover = new();
    private readonly Mock<ISupportRepository> _support = new();
    private readonly Mock<IOpsNotificationService> _ops = new();
    private readonly Mock<IPersonalDataExportRepository> _exports = new();
    private readonly Mock<IOtpService> _otp = new();
    private readonly Mock<IEmailSender> _email = new();
    private readonly Mock<IAccessTokenRevocationStore> _access = new();
    private readonly List<string> _order = [];
    private UnitReportCaseData _data = null!;
    private User _user = null!;
    private DataDeletionRequest? _added;

    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function8", typeof(DeleteAccountCommandHandlerTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task HandleAsync_ReportCase(string caseId)
    {
        _data = UnitReportCaseData.Load(caseId);
        _data.Record(output);
        DeleteAccountCommandHandler handler = Prepare();
        Func<Task<DeleteAccountResult>> act = () => handler.HandleAsync(new DeleteAccountCommand(_user.Id, _data.InputNullableString("password"), _data.InputNullableString("otp")));
        if (_data.ExpectedString("outcome") == "Success") await AssertSuccessAsync(act);
        else
        {
            await AssertRejectionAsync(act);
            _user.DeletedAt.Should().BeNull();
            _added.Should().BeNull();
            _users.Verify(r => r.UpdateAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Never);
            _order.Should().Equal(_data.InputBool("handoverFails") ? new[] { "handover" } : Array.Empty<string>());
        }
        if (!_data.InputBool("userExists") || _user.PasswordHash is not null || string.IsNullOrWhiteSpace(_data.InputNullableString("otp")) || !_data.InputBool("otpServiceConfigured"))
            _otp.Verify(o => o.VerifyAsync(It.IsAny<string>(), It.IsAny<OtpPurpose>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        if (_user.PasswordHash is null || string.IsNullOrEmpty(_data.InputNullableString("password")) || !_data.InputBool("userExists"))
            _hasher.Verify(h => h.Verify(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    private DeleteAccountCommandHandler Prepare()
    {
        _user = new User { Id = Guid.Parse("11111111-1111-1111-1111-111111111111"), Email = "user@finmate.local", DisplayName = "Test User", PasswordHash = _data.InputNullableString("initialPasswordHash") };
        _users.Setup(r => r.GetByIdAsync(_user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(_data.InputBool("userExists") ? _user : null);
        _hasher.Setup(h => h.Verify(It.IsAny<string>(), It.IsAny<string>())).Returns(_data.InputBool("passwordMatches"));
        _otp.Setup(o => o.VerifyAsync(_user.Email, OtpPurpose.AccountDeletion, It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(Enum.Parse<OtpVerifyResult>(_data.InputString("otpResult")));
        _exports.Setup(e => e.HasActiveAsync(_user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(_data.InputBool("activeExport"));
        _handover.Setup(h => h.HandOverAsync(_user.Id, It.IsAny<CancellationToken>()))
            .Returns(() => { _order.Add("handover"); return _data.InputBool("handoverFails") ? Task.FromException(new InvalidOperationException("Synthetic handover failure")) : Task.CompletedTask; });
        PreparePersistence();
        PreparePostCommit();
        bool optional = _data.InputBool("optionalServicesConfigured");
        return new DeleteAccountCommandHandler(_users.Object, _hasher.Object, _refresh.Object, _deletions.Object, _audit.Object, _ledger.Object,
            optional ? _handover.Object : null, optional ? _support.Object : null, optional ? _ops.Object : null, optional ? _exports.Object : null,
            _data.InputBool("otpServiceConfigured") ? _otp.Object : null, optional ? _email.Object : null, optional ? _access.Object : null);
    }

    private void PreparePersistence()
    {
        _ledger.Setup(l => l.RecordErasureAsync(It.IsAny<DataDeletionRequest>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Returns((DataDeletionRequest deletion, DateTimeOffset now, CancellationToken _) =>
            {
                _order.Add("ledger");
                deletion.ScheduledHardDeleteAt = now.AddDays(_data.Input.GetProperty("scheduledDeleteDays").GetInt32());
                return Task.FromResult(now.AddDays(_data.Input.GetProperty("completeDueDays").GetInt32()));
            });
        _deletions.Setup(r => r.Add(It.IsAny<DataDeletionRequest>())).Callback<DataDeletionRequest>(d => { _added = d; _order.Add("add"); });
        _users.Setup(r => r.UpdateAsync(_user, It.IsAny<CancellationToken>())).Callback(() => _order.Add("save")).Returns(Task.CompletedTask);
        _refresh.Setup(r => r.RevokeAllForUserAsync(_user.Id, It.IsAny<CancellationToken>())).Callback(() => _order.Add("refresh")).Returns(Task.CompletedTask);
        _access.Setup(r => r.RevokeAllAsync(_user.Id, It.IsAny<CancellationToken>())).Callback(() => _order.Add("access")).Returns(Task.CompletedTask);
        _support.Setup(s => s.EndGrantsForRequesterAsync(_user.Id, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).Callback(() => _order.Add("support")).Returns(Task.CompletedTask);
        _audit.Setup(a => a.LogAsync(AuditEvents.AccountDeletionRequested, _user.Id, null, null, It.IsAny<CancellationToken>())).Callback(() => _order.Add("audit")).Returns(Task.CompletedTask);
    }

    private void PreparePostCommit()
    {
        _ops.Setup(o => o.NotifyCapabilityAsync(OpsNotificationType.DataDeletionRequested, OpsCapability.ManageSystem,
            It.IsAny<string>(), It.IsAny<string>(), "DataDeletionRequest", It.IsAny<Guid?>(),
            It.Is<IReadOnlyCollection<Guid>?>(ids => ids != null && ids.Contains(_user.Id)), It.IsAny<CancellationToken>()))
            .Callback(() => _order.Add("ops")).Returns(Task.CompletedTask);
        _email.Setup(e => e.SendAsync(_user.Email, It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback(() => _order.Add("email")).ReturnsAsync(_data.InputBool("emailSendSucceeds"));
    }

    private async Task AssertSuccessAsync(Func<Task<DeleteAccountResult>> act)
    {
        DateTimeOffset before = DateTimeOffset.UtcNow;
        DeleteAccountResult result = await act();
        _added.Should().NotBeNull();
        _added!.Id.Should().NotBeEmpty();
        _added.UserId.Should().Be(_user.Id);
        _user.DeletedAt!.Value.Should().BeOnOrAfter(before).And.BeOnOrBefore(DateTimeOffset.UtcNow);
        _added.RequestedAt.Should().Be(_user.DeletedAt.Value);
        _user.UpdatedAt.Should().Be(_user.DeletedAt.Value);
        result.ScheduledHardDeleteAt.Should().Be(_user.DeletedAt.Value.AddDays(_data.Input.GetProperty("scheduledDeleteDays").GetInt32()));
        result.CompleteDueAt.Should().Be(_user.DeletedAt.Value.AddDays(_data.Input.GetProperty("completeDueDays").GetInt32()));
        _users.Verify(r => r.UpdateAsync(_user, It.IsAny<CancellationToken>()), Times.Once);
        _order.Should().Equal(_data.InputBool("optionalServicesConfigured")
            ? new[] { "handover", "ledger", "add", "save", "refresh", "access", "support", "audit", "ops", "email" }
            : new[] { "ledger", "add", "save", "refresh", "audit" });
    }

    private async Task AssertRejectionAsync(Func<Task<DeleteAccountResult>> act)
    {
        switch (_data.ExpectedString("outcome"))
        {
            case "AuthenticationException":
                var auth = await act.Should().ThrowAsync<AuthenticationException>();
                auth.Which.ErrorCode.Should().Be(_data.ExpectedString("errorCode")); break;
            case "BusinessRuleException":
                var rule = await act.Should().ThrowAsync<BusinessRuleException>();
                rule.Which.ErrorCode.Should().Be(_data.ExpectedString("errorCode")); break;
            case "ConflictException":
                var conflict = await act.Should().ThrowAsync<ConflictException>();
                conflict.Which.ErrorCode.Should().Be(_data.ExpectedString("errorCode")); break;
            case "NotFoundException": await act.Should().ThrowAsync<NotFoundException>(); break;
            case "InvalidOperationException": await act.Should().ThrowAsync<InvalidOperationException>(); break;
            default: throw new InvalidOperationException("Unsupported report expectation.");
        }
    }
}
