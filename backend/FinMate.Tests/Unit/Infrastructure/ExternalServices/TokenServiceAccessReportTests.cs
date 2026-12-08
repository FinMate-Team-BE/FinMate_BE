using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Ops;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Infrastructure.ExternalServices;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using Moq;
using Xunit;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Infrastructure.ExternalServices;

public class TokenServiceAccessReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function463", typeof(TokenServiceAccessReportTests).FullName!);

    private static readonly DateTimeOffset Issued = new(2026, 12, 7, 0, 0, 0, 123, TimeSpan.Zero);

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Issued;
    }

    [Theory, MemberData(nameof(Cases))]
    public void GenerateAccess_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var secret = new string('s', (int)d.Input.GetProperty("secretLength").GetInt64());
        var config = new Mock<IConfiguration>();
        config.Setup(c => c["JWT_SECRET"]).Returns(secret.Length == 0 ? null : secret);
        var ttl = d.InputString("ttlMinutes");
        config.Setup(c => c["JWT_ACCESS_TTL_MINUTES"]).Returns(ttl == "null" ? null : ttl);
        var user = new User { Id = Guid.Parse("11111111-1111-1111-1111-111111111111"), Email = "an@example.com", Role = Enum.Parse<UserRole>(d.InputString("role")) };
        var ops = d.InputString("opsVerified");

        var act = () =>
        {
            var service = new TokenService(config.Object, new FixedClock());
            return ops == "default" ? service.GenerateAccessToken(user) : service.GenerateAccessToken(user, ops == "true");
        };

        if (d.ExpectedString("outcome") != "Success")
        {
            act.Should().Throw<Exception>().Which.GetType().Name.Should().Be(d.ExpectedString("outcome"));
            return;
        }

        var token = act();
        var principal = new JwtSecurityTokenHandler { MapInboundClaims = false }.ValidateToken(token, new TokenValidationParameters
        {
            ValidateIssuer = false, ValidateAudience = false, ValidateLifetime = false,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret)),
        }, out var validated);
        var jwt = (JwtSecurityToken)validated;
        jwt.Header.Alg.Should().Be(SecurityAlgorithms.HmacSha256);
        principal.FindFirst(ClaimTypes.NameIdentifier)!.Value.Should().Be(user.Id.ToString());
        principal.FindFirst(ClaimTypes.Email)!.Value.Should().Be(user.Email);
        principal.FindFirst(ClaimTypes.Role)!.Value.Should().Be(d.ExpectedString("role"));
        principal.FindFirst(JwtRegisteredClaimNames.Iat)!.Value.Should().Be(Issued.ToUnixTimeSeconds().ToString());
        principal.FindFirst(AccessTokenClaims.IssuedAtMilliseconds)!.Value.Should().Be(Issued.ToUnixTimeMilliseconds().ToString());
        (principal.FindFirst(OpsClaims.Verified) is not null).Should().Be(d.Expected.GetProperty("opsVerified").GetBoolean());
        jwt.ValidTo.Should().Be(Issued.UtcDateTime.AddMinutes(d.Expected.GetProperty("ttlMinutes").GetInt64()).AddTicks(-(Issued.UtcDateTime.Ticks % TimeSpan.TicksPerSecond)));
    }
}
