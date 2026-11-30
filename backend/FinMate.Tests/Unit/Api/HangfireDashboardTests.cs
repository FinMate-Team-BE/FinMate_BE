using System.Text;
using FinMate.API.Middleware;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace FinMate.Tests.Unit.Api;

/// <summary>Review PR #48 (G13 + quyết định 4): dashboard Hangfire chỉ mở khi Development hoặc bật rõ, và basic auth không ném lỗi hay rò thời gian.</summary>
public class HangfireDashboardTests
{
    private static string Basic(string raw) => "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(raw));

    [Fact]
    public void TheRightCredentialsPass()
        => HangfireBasicAuthFilter.CheckCredentials(Basic("ops:mat-khau-dai"), "ops", "mat-khau-dai").Should().BeTrue();

    [Theory]
    [InlineData("ops:sai")]
    [InlineData("khac:mat-khau-dai")]
    [InlineData("ops")]
    [InlineData("ops:mat-khau-dai-them")]
    public void WrongCredentialsFail(string raw)
        => HangfireBasicAuthFilter.CheckCredentials(Basic(raw), "ops", "mat-khau-dai").Should().BeFalse();

    [Theory]
    [InlineData("Basic !!!")]
    [InlineData("Basic ")]
    [InlineData("Bearer abc")]
    [InlineData("")]
    [InlineData(null)]
    public void AMalformedHeaderFailsInsteadOfThrowing(string? header)
        => HangfireBasicAuthFilter.CheckCredentials(header, "ops", "mat-khau-dai").Should().BeFalse();

    [Theory]
    [InlineData(null, "x")]
    [InlineData("ops", "")]
    public void MissingConfiguredCredentialsRejectEverything(string? user, string? pass)
        => HangfireBasicAuthFilter.CheckCredentials(Basic("ops:"), user, pass).Should().BeFalse();

    private static IConfiguration Config(string? enabled)
        => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["HANGFIRE_DASHBOARD_ENABLED"] = enabled }).Build();

    [Theory]
    [InlineData("Production", null, false)]
    [InlineData("Production", "false", false)]
    [InlineData("Production", "khong", false)]
    [InlineData("Production", "true", true)]
    [InlineData("Staging", null, false)]
    [InlineData("Development", null, true)]
    public void TheDashboardIsMappedOnlyInDevelopmentOrWhenSwitchedOn(string environment, string? enabled, bool mapped)
        => HangfireBasicAuthFilter.ShouldMapDashboard(environment == "Development", Config(enabled)).Should().Be(mapped);
}
