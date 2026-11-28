using FinMate.Application.Common;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Transactions;
using FinMate.Domain.Entities;
using FinMate.Infrastructure.BackgroundJobs;
using Moq;
using Xunit;

namespace FinMate.Tests.Unit.Infrastructure;

/// <summary>
/// Xóa cứng người dùng đến hạn: mẫu huấn luyện người đó đã đóng góp (ai-service) phải bị xóa TRƯỚC khi xóa tài khoản, vì sau đó không còn
/// cách nào tìm ra họ để xóa. Phase 98 (D7): đánh dấu đã xử lý nằm trong <c>ProcessDeletionAsync</c> (cùng transaction với việc xoá).
/// </summary>
public class DataDeletionJobTests
{
    private static Mock<IDataDeletionRequestRepository> Due(params DataDeletionRequest[] requests)
    {
        var mock = new Mock<IDataDeletionRequestRepository>();
        mock.Setup(r => r.GetDueAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(requests.ToList());
        mock.Setup(r => r.IsPendingAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        return mock;
    }

    [Fact]
    public async Task ContributedTrainingSamplesAreErasedBeforeTheAccountIsHardDeleted()
    {
        var request = new DataDeletionRequest { Id = Guid.NewGuid(), UserId = Guid.NewGuid() };
        var order = new List<string>();
        var hardDeleter = new Mock<IUserHardDeleter>();
        hardDeleter.Setup(h => h.ProcessDeletionAsync(request, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).Callback(() => order.Add("hard-delete")).ReturnsAsync(true);
        var training = new Mock<ITrainingSampleService>();
        training.Setup(t => t.EraseAsync(request.UserId, It.IsAny<CancellationToken>())).Callback(() => order.Add("erase")).ReturnsAsync(true);

        await DataDeletionJobFactory.JobOf(Due(request).Object, hardDeleter.Object, training.Object).RunAsync();

        Assert.Equal(["erase", "hard-delete"], order);
    }

    [Fact]
    public async Task WhenTheEraseFailsTheUserIsKeptSoTheNextRunRetries()
    {
        var request = new DataDeletionRequest { Id = Guid.NewGuid(), UserId = Guid.NewGuid() };
        var hardDeleter = new Mock<IUserHardDeleter>();
        var training = new Mock<ITrainingSampleService>();
        training.Setup(t => t.EraseAsync(request.UserId, It.IsAny<CancellationToken>())).ReturnsAsync(false);

        await DataDeletionJobFactory.JobOf(Due(request).Object, hardDeleter.Object, training.Object).RunAsync();

        // xóa cứng xong thì không còn cách nào tìm ra dữ liệu của họ ở ai-service
        hardDeleter.Verify(h => h.ProcessDeletionAsync(It.IsAny<DataDeletionRequest>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task WithoutATrainingServiceTheJobStillHardDeletes_AndAuditsIt()
    {
        var request = new DataDeletionRequest { Id = Guid.NewGuid(), UserId = Guid.NewGuid() };
        var hardDeleter = new Mock<IUserHardDeleter>();
        hardDeleter.Setup(h => h.ProcessDeletionAsync(request, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var audit = new Mock<IAuditLogService>();

        await DataDeletionJobFactory.JobOf(Due(request).Object, hardDeleter.Object, audit: audit.Object).RunAsync();

        hardDeleter.Verify(h => h.ProcessDeletionAsync(request, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Once);
        audit.Verify(a => a.LogAsync(AuditEvents.DataDeletionProcessed, request.UserId, null, It.IsAny<object>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ARequestCancelledAfterTheJobReadTheList_IsNotAudited()
    {
        var request = new DataDeletionRequest { Id = Guid.NewGuid(), UserId = Guid.NewGuid() };
        var hardDeleter = new Mock<IUserHardDeleter>();
        hardDeleter.Setup(h => h.ProcessDeletionAsync(request, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var audit = new Mock<IAuditLogService>();

        await DataDeletionJobFactory.JobOf(Due(request).Object, hardDeleter.Object, audit: audit.Object).RunAsync();

        audit.Verify(a => a.LogAsync(It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<string?>(), It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ARequestCancelledAfterTheListWasRead_IsSkippedBeforeCallingTheAiService()
    {
        var request = new DataDeletionRequest { Id = Guid.NewGuid(), UserId = Guid.NewGuid() };
        var requests = Due(request);
        requests.Setup(r => r.IsPendingAsync(request.Id, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var hardDeleter = new Mock<IUserHardDeleter>();
        var training = new Mock<ITrainingSampleService>();
        var itemMemory = new Mock<IItemMemoryService>();

        await DataDeletionJobFactory.JobOf(requests.Object, hardDeleter.Object, training.Object, itemMemory: itemMemory.Object).RunAsync();

        training.Verify(t => t.EraseAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        itemMemory.Verify(m => m.EraseAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        hardDeleter.Verify(h => h.ProcessDeletionAsync(It.IsAny<DataDeletionRequest>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task AFailureForOnePersonDoesNotBlockTheNextPerson()
    {
        var failing = new DataDeletionRequest { Id = Guid.NewGuid(), UserId = Guid.NewGuid() };
        var next = new DataDeletionRequest { Id = Guid.NewGuid(), UserId = Guid.NewGuid() };
        var hardDeleter = new Mock<IUserHardDeleter>();
        hardDeleter.Setup(h => h.ProcessDeletionAsync(failing, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("fk"));
        hardDeleter.Setup(h => h.ProcessDeletionAsync(next, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);

        await DataDeletionJobFactory.JobOf(Due(failing, next).Object, hardDeleter.Object).RunAsync();

        hardDeleter.Verify(h => h.ProcessDeletionAsync(next, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Once);
    }
}
