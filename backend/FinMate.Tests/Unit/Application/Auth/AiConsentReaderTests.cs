using FinMate.Application.Auth.Commands;
using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Entities;
using FluentAssertions;
using Moq;
using Xunit;

namespace FinMate.Tests.Unit.Application.Auth;

/// <summary>
/// Chỉ đồng ý AI ở phiên bản câu chữ hiện hành mới tính. Người không còn trong bảng (xoá cứng, hoặc đang chờ xoá: <c>GetByIdAsync</c> bỏ qua dòng có
/// <c>deleted_at</c>) đọc ra là KHÔNG đồng ý, nên mọi luồng gửi dữ liệu của họ cho AI (thông báo, chat, trợ lý ticket) đều dừng.
/// </summary>
public class AiConsentReaderTests
{
    private static readonly Guid UserId = Guid.NewGuid();

    private static AiConsentReader Reader(User? user)
    {
        var users = new Mock<IUserRepository>();
        users.Setup(u => u.GetByIdAsync(UserId, It.IsAny<CancellationToken>())).ReturnsAsync(user);
        return new AiConsentReader(users.Object);
    }

    [Fact]
    public async Task a_user_who_no_longer_exists_has_not_consented()
        => (await Reader(null).HasAiConsentAsync(UserId)).Should().BeFalse();

    [Theory]
    [InlineData(null, false)]
    [InlineData(ConsentVersions.AiOptedOut, false)]
    [InlineData(ConsentVersions.Ai - 1, false)]
    [InlineData(ConsentVersions.Ai, true)]
    public async Task only_the_current_consent_version_counts(int? version, bool expected)
        => (await Reader(new User { Id = UserId, AiConsentVersion = version }).HasAiConsentAsync(UserId)).Should().Be(expected);
}
