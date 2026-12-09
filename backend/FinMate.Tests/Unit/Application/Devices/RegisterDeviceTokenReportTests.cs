using FinMate.Application.Common.Interfaces;
using FinMate.Application.Devices.Commands;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Devices;

public class RegisterDeviceTokenReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function536", typeof(RegisterDeviceTokenReportTests).FullName!);

    [Theory, MemberData(nameof(Cases))]
    public async Task Register_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        var token = d.InputString("token") switch { "long1024" => new string('t', 1024), "long1025" => new string('t', 1025), var t => t };
        var platform = Enum.Parse<DevicePlatform>(d.InputString("platform"));
        var old = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var existing = d.InputString("existingOwner") switch
        {
            "none" => null,
            "same" => new DeviceToken { Id = EntityId, UserId = UserId, Token = token, Platform = DevicePlatform.Android, CreatedAt = old, LastSeenAt = old },
            _ => new DeviceToken { Id = EntityId, UserId = OtherId, Token = token, Platform = DevicePlatform.Android, CreatedAt = old, LastSeenAt = old },
        };
        c.M<IDeviceTokenRepository>().Setup(r => r.GetByTokenAsync(token, It.IsAny<CancellationToken>())).ReturnsAsync(existing);
        DeviceToken? added = null;
        c.M<IDeviceTokenRepository>().Setup(r => r.AddAsync(It.IsAny<DeviceToken>(), It.IsAny<CancellationToken>())).Callback<DeviceToken, CancellationToken>((t, _) => added = t);
        var before = DateTimeOffset.UtcNow;

        var act = () => c.Create<RegisterDeviceTokenCommandHandler>().HandleAsync(new RegisterDeviceTokenCommand(UserId, token, platform));

        if (d.ExpectedString("outcome") != "Success")
        {
            await AssertErrorAsync(act, d);
            c.M<IDeviceTokenRepository>().Verify(r => r.GetByTokenAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
            return;
        }

        await act();
        var row = d.ExpectedString("action") == "add" ? added : existing;
        row.Should().NotBeNull();
        row!.UserId.Should().Be(UserId);
        row.Token.Should().Be(token);
        row.Platform.Should().Be(platform);
        row.LastSeenAt.Should().BeOnOrAfter(before);
        if (d.ExpectedString("action") == "add")
        {
            row.CreatedAt.Should().Be(row.LastSeenAt);
            c.M<IDeviceTokenRepository>().Verify(r => r.UpdateAsync(It.IsAny<DeviceToken>(), It.IsAny<CancellationToken>()), Times.Never);
        }
        else
        {
            row.Id.Should().Be(EntityId);
            row.CreatedAt.Should().Be(old);
            c.M<IDeviceTokenRepository>().Verify(r => r.UpdateAsync(existing!, It.IsAny<CancellationToken>()), Times.Once);
            c.M<IDeviceTokenRepository>().Verify(r => r.AddAsync(It.IsAny<DeviceToken>(), It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
