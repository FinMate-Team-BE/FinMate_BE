using System.Text.Json;
using FinMate.Application.Common.Exceptions;
using FinMate.Infrastructure.ExternalServices;
using FluentAssertions;
using Moq;
using Xunit;

namespace FinMate.Tests.Unit.Infrastructure;

/// <summary>Danh sách dấu hiệu lọc thông báo cho app: đọc đúng tên trường của AI Service, AI Service chết thì ném lỗi "không sẵn sàng" (app giữ danh sách cũ).</summary>
public class NotificationFilterClientTests
{
    private readonly Mock<IAIServiceApi> _api = new();

    [Fact]
    public void TheAiServiceResponseIsReadByItsSnakeCaseNames()
    {
        var parsed = JsonSerializer.Deserialize<NotificationFilterApiResponse>(
            """{"non_financial_markers":["otp"],"financial_markers":["gd:","vnd"]}""", new JsonSerializerOptions(JsonSerializerDefaults.Web));

        parsed!.NonFinancialMarkers.Should().Equal("otp");
        parsed.FinancialMarkers.Should().Equal("gd:", "vnd");
    }

    [Fact]
    public async Task BothGroupsAreForwardedUnchanged()
    {
        _api.Setup(a => a.NotificationFilterAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new NotificationFilterApiResponse(["otp"], ["gd:"]));

        var markers = await new AIServiceClient(_api.Object).GetNotificationFilterAsync();

        markers.NonFinancialMarkers.Should().Equal("otp");
        markers.FinancialMarkers.Should().Equal("gd:");
    }

    [Fact]
    public async Task ADeadAiServiceBecomesServiceUnavailable()
    {
        _api.Setup(a => a.NotificationFilterAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new HttpRequestException("down"));

        var act = () => new AIServiceClient(_api.Object).GetNotificationFilterAsync();

        await act.Should().ThrowAsync<AIServiceUnavailableException>();
    }
}
