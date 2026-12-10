using FinMate.API.Configuration;
using FluentAssertions;
using Hangfire;
using Hangfire.Storage;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FinMate.Tests.Unit.Api;

/// <summary>
/// Từ review PR #48 dashboard Hangfire tắt ngoài Development, mà việc map dashboard từng là thứ duy nhất dựng <see cref="JobStorage"/> trước lần
/// <c>RecurringJob.AddOrUpdate</c> đầu tiên: bản Production sập ở khởi động ("Current JobStorage instance has not been initialized yet").
/// Cùng collection với các test tích hợp vì <c>JobStorage.Current</c> là biến tĩnh toàn tiến trình.
/// </summary>
[Collection("Integration")]
public class HangfireStartupTests
{
    [Fact]
    public void EnsureStorageBuildsTheStorageTheStaticRecurringJobApiReads()
    {
        var previous = ReadCurrent();
        try
        {
            var storage = new StubStorage();
            using var provider = new ServiceCollection().AddHangfire(config => config.UseStorage(storage)).BuildServiceProvider();

            JobStorage.Current = null!;
            var act = () => JobStorage.Current;
            act.Should().Throw<InvalidOperationException>("đây chính là trạng thái của một host Production không map dashboard");

            HangfireStartup.EnsureStorage(provider);

            JobStorage.Current.Should().BeSameAs(storage);
        }
        finally
        {
            JobStorage.Current = previous!;
        }
    }

    private static JobStorage? ReadCurrent()
    {
        try
        {
            return JobStorage.Current;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private sealed class StubStorage : JobStorage
    {
        public override IMonitoringApi GetMonitoringApi() => throw new NotSupportedException();

        public override IStorageConnection GetConnection() => throw new NotSupportedException();
    }
}
