using FinMate.Application.Transactions.Commands;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Transactions;

public class NotDuplicateCommandHandlerTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function30", typeof(NotDuplicateCommandHandlerTests).FullName!);

    [Theory, MemberData(nameof(Cases))]
    public async Task HandleAsync_ReportCase(string caseId)
    {
        UnitReportCaseData data = UnitReportCaseData.Load(caseId); data.Record(output);
        TransactionHandlerReportContext c = new(); c.A.DuplicateOfTransactionId = c.B.Id;
        c.A.DuplicateStatus = data.InputNullableString("duplicateStatus") is { } status ? Enum.Parse<DuplicateStatus>(status) : null;
        c.A.DeletedAt = data.InputBool("deleted") ? DateTimeOffset.UnixEpoch : null;
        NotDuplicateCommandHandler handler = new(c.Transactions.Object, data.InputBool("viewConfigured") ? c.Duplicates.Object : null);
        if (data.ExpectedString("outcome") != "Success") { await TransactionHandlerReportContext.AssertErrorAsync(() => handler.HandleAsync(new NotDuplicateCommand(c.UserId, c.A.Id)), data); c.AssertNoWrite(); return; }
        var result = await handler.HandleAsync(new NotDuplicateCommand(c.UserId, c.A.Id));
        result.Id.Should().Be(c.A.Id); c.A.DuplicateStatus.Should().Be(DuplicateStatus.Dismissed); c.A.DuplicateOfTransactionId.Should().Be(c.B.Id);
        c.Transactions.Verify(t => t.UpdateAsync(c.A, It.IsAny<CancellationToken>()), data.InputNullableString("duplicateStatus") == "Suspected" ? Times.Once() : Times.Never());
    }
}
