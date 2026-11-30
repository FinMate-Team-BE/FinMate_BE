using FinMate.Application.Common.Interfaces;
using FinMate.Application.Transactions;
using FinMate.Infrastructure.BackgroundJobs;
using Microsoft.Extensions.DependencyInjection;

namespace FinMate.Tests.Unit.Infrastructure;

/// <summary>Dựng <see cref="DataDeletionJob"/> trên một container DI nhỏ: job lấy dịch vụ từ scope riêng cho mỗi người (review PR #43).</summary>
internal static class DataDeletionJobFactory
{
    public static DataDeletionJob JobOf(IDataDeletionRequestRepository requests, IUserHardDeleter hardDeleter, ITrainingSampleService? training = null,
        IItemMemoryService? itemMemory = null, IAuditLogService? audit = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton(requests);
        services.AddSingleton(hardDeleter);
        if (training is not null)
        {
            services.AddSingleton(training);
        }

        if (itemMemory is not null)
        {
            services.AddSingleton(itemMemory);
        }

        if (audit is not null)
        {
            services.AddSingleton(audit);
        }

        return new DataDeletionJob(services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>());
    }
}
