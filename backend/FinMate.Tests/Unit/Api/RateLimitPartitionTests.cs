using System.Net;
using FinMate.API.Middleware;
using FluentAssertions;
using Xunit;

namespace FinMate.Tests.Unit.Api;

/// <summary>
/// Review PR #48: hạn mức ẩn danh phân vùng theo IP. Mỗi địa chỉ IPv6 là một ngăn riêng thì một dải /64 (cấp cho một thuê bao, rẻ) cho số ngăn
/// gần như vô hạn, đủ để dò mã OTP. IPv6 gom theo /64; IPv4 giữ nguyên địa chỉ.
/// </summary>
public class RateLimitPartitionTests
{
    [Fact]
    public void TwoAddressesInTheSameIpv6Slash64ShareOneBucket()
        => RateLimitingMiddleware.PartitionAddress(IPAddress.Parse("2001:db8:1234:5678::1"))
            .Should().Be(RateLimitingMiddleware.PartitionAddress(IPAddress.Parse("2001:db8:1234:5678:ffff:ffff:ffff:fffe")));

    [Fact]
    public void DifferentIpv6Slash64sGetDifferentBuckets()
        => RateLimitingMiddleware.PartitionAddress(IPAddress.Parse("2001:db8:1234:5678::1"))
            .Should().NotBe(RateLimitingMiddleware.PartitionAddress(IPAddress.Parse("2001:db8:1234:5679::1")));

    [Fact]
    public void Ipv4KeepsTheWholeAddress()
    {
        RateLimitingMiddleware.PartitionAddress(IPAddress.Parse("203.0.113.7")).Should().Be("203.0.113.7");
        RateLimitingMiddleware.PartitionAddress(IPAddress.Parse("203.0.113.8")).Should().Be("203.0.113.8");
    }

    [Fact]
    public void AnIpv4MappedIpv6AddressCountsAsItsIpv4()
        => RateLimitingMiddleware.PartitionAddress(IPAddress.Parse("::ffff:203.0.113.7")).Should().Be("203.0.113.7");

    [Fact]
    public void NoAddressIsOneSharedBucket()
        => RateLimitingMiddleware.PartitionAddress(null).Should().Be("unknown");
}
