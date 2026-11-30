using System.Net;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace FinMate.Tests.Unit.Api;

/// <summary>
/// Review PR #48 (G8): ghim hành vi thật của <see cref="ForwardedHeadersMiddleware"/> trên ASP.NET Core 9, vì chú thích cũ trong
/// <c>TrustedProxies</c> và CLAUDE.md (Phase 16) nói "để trống hai danh sách là không tin ai". Test này chạy trước khi sửa code.
/// </summary>
public class ForwardedHeadersBehaviourTests
{
    private static async Task<IPAddress?> RemoteIpAfterMiddlewareAsync(ForwardedHeadersOptions options, string connectedFrom, string forwardedFor)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse(connectedFrom);
        context.Request.Headers["X-Forwarded-For"] = forwardedFor;

        var middleware = new ForwardedHeadersMiddleware(_ => Task.CompletedTask, NullLoggerFactory.Instance, Options.Create(options));
        await middleware.Invoke(context);
        return context.Connection.RemoteIpAddress;
    }

    [Fact]
    public async Task BothListsEmptyMeansTrustEveryForwarder()
    {
        var options = new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedFor };
        options.KnownNetworks.Clear();
        options.KnownProxies.Clear();

        (await RemoteIpAfterMiddlewareAsync(options, "198.51.100.20", "203.0.113.9"))
            .Should().Be(IPAddress.Parse("203.0.113.9"), "khi cả hai danh sách rỗng, middleware không kiểm proxy nào cả");
    }

    [Fact]
    public async Task AKnownProxyListIgnoresOtherSenders()
    {
        var options = new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedFor };
        options.KnownNetworks.Clear();
        options.KnownProxies.Clear();
        options.KnownProxies.Add(IPAddress.Parse("10.0.0.1"));

        (await RemoteIpAfterMiddlewareAsync(options, "198.51.100.20", "203.0.113.9")).Should().Be(IPAddress.Parse("198.51.100.20"));
    }

    [Fact]
    public async Task OnlyTheLastForwardedEntryIsReadByDefault()
    {
        // G9: ForwardLimit mặc định là 1. Proxy nối thêm IP thật vào CUỐI header, nên giá trị client tự đặt ở đầu không được đọc.
        var options = new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedFor };
        options.KnownNetworks.Clear();
        options.KnownProxies.Clear();
        options.KnownNetworks.Add(new Microsoft.AspNetCore.HttpOverrides.IPNetwork(IPAddress.Any, 0));

        (await RemoteIpAfterMiddlewareAsync(options, "10.0.0.1", "1.2.3.4, 203.0.113.9")).Should().Be(IPAddress.Parse("203.0.113.9"));
    }
}
