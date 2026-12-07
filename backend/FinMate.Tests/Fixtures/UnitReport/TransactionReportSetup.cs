using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Entities;
using Moq;

namespace FinMate.Tests.Fixtures.UnitReport;

internal static class TransactionReportSetup
{
    public static void ConfigureLocks(Mock<ITransactionRepository> repository, params Transaction[] transactions)
    {
        Dictionary<Guid, Transaction> rows = transactions.ToDictionary(t => t.Id);
        repository.Setup(r => r.RunWithTransactionsLockedAsync<It.IsAnyType>(
                It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<Guid>>(),
                It.IsAny<Func<IReadOnlyDictionary<Guid, Transaction>, Task<It.IsAnyType>>>(), It.IsAny<CancellationToken>()))
            .Returns(new InvocationFunc(invocation =>
                ((Delegate)invocation.Arguments[2]!).DynamicInvoke(rows)!));
        repository.Setup(r => r.RunWithOriginalLockedAsync<It.IsAnyType>(
                It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Func<Transaction, Task<It.IsAnyType>>>(), It.IsAny<CancellationToken>()))
            .Returns(new InvocationFunc(invocation => rows.TryGetValue((Guid)invocation.Arguments[1]!, out Transaction? original)
                ? ((Delegate)invocation.Arguments[2]!).DynamicInvoke(original)!
                : throw new NotFoundException("Transaction", (Guid)invocation.Arguments[1]!)));
        repository.Setup(r => r.ListRelatedAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        repository.Setup(r => r.ListDuplicateLinksToAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
    }
}
