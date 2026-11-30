using System.IdentityModel.Tokens.Jwt;
using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Entities;
using FinMate.Infrastructure.ExternalServices;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace FinMate.Tests.Unit.Infrastructure;

/// <summary>Access token mang thời điểm cấp theo mili giây để kho thu hồi phân biệt token cấp trước và sau lệnh thu hồi trong cùng một giây.</summary>
public class TokenServiceIssuedAtTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeMilliseconds(1_764_500_123_456);

    private static TokenService Service() => new(
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["JWT_SECRET"] = "unit-test-secret-unit-test-secret-unit-test-secret-64-bytes-long!!",
        }).Build(),
        new FixedClock(Now));

    private static JwtSecurityToken Read(string token) => new JwtSecurityTokenHandler().ReadJwtToken(token);

    [Fact]
    public void TheAccessTokenCarriesIssuedAtInMillisecondsAndSeconds()
    {
        var token = Read(Service().GenerateAccessToken(new User { Id = Guid.NewGuid(), Email = "a@finmate.local" }));

        token.Claims.Single(c => c.Type == AccessTokenClaims.IssuedAtMilliseconds).Value.Should().Be("1764500123456");
        token.Claims.Single(c => c.Type == JwtRegisteredClaimNames.Iat).Value.Should().Be("1764500123");
    }

    [Fact]
    public void IssuedAtIsReadBackFromTheClaims()
    {
        var token = Read(Service().GenerateAccessToken(new User { Id = Guid.NewGuid(), Email = "a@finmate.local" }, opsVerified: true));

        AccessTokenIssuedAt.From(token.Claims).Should().Be(new AccessTokenIssuedAt(1_764_500_123_456, 1_764_500_123));
    }

    [Fact]
    public void ATokenWithoutTheClaimsHasNoIssuedAt()
    {
        AccessTokenIssuedAt.From([]).Should().Be(AccessTokenIssuedAt.Unknown);
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
