using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.QrTransfers;
using FinMate.Domain.Entities;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;
using FinMate.Domain.Enums;

namespace FinMate.Tests.Unit.Application.QrTransfers;

public class QrTransferServiceReportTests(ITestOutputHelper output)
{
    private static readonly Guid ChosenId = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly Guid SavedCategoryId = Guid.Parse("55555555-5555-5555-5555-555555555555");
    private static readonly Guid OverrideId = Guid.Parse("66666666-6666-6666-6666-666666666666");

    public static IEnumerable<object[]> CreateCases => UnitReportCaseData.Ids("Function351", typeof(QrTransferServiceReportTests).FullName!);
    public static IEnumerable<object[]> OverrideCases => UnitReportCaseData.Ids("Function352", typeof(QrTransferServiceReportTests).FullName!);

    private static string? Opt(string s) => s == "null" ? null : s;

    private static Category? CategoryFor(string state, Guid id, string name) => state switch
    {
        "active" => new Category { Id = id, Name = name, IsActive = true },
        "own" => new Category { Id = id, Name = name, IsActive = true, UserId = UserId },
        "inactive" => new Category { Id = id, Name = name, IsActive = false },
        "foreign" => new Category { Id = id, Name = name, IsActive = true, UserId = OtherId },
        _ => null,
    };

    private static ReportServiceMocks Arrange(UnitReportCaseData d, CounterpartyCategoryOverride? saved)
    {
        var c = new ReportServiceMocks();
        c.M<IQrTransferRepository>().Setup(r => r.GetActiveBanksAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
        [
            new QrBankView(new VietQrBank { Bin = "970436", DisplayName = "Vietcombank" }, true),
            new QrBankView(new VietQrBank { Bin = "970418", DisplayName = "BIDV" }, true),
        ]);
        c.M<IQrTransferRepository>().Setup(r => r.GetOverrideAsync(UserId, "970436", It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(saved);
        c.M<IQrTransferRepository>().Setup(r => r.GetOverrideByIdAsync(OverrideId, UserId, It.IsAny<CancellationToken>())).ReturnsAsync(saved);
        c.M<ICategoryRepository>().Setup(r => r.GetByIdAsync(ChosenId, It.IsAny<CancellationToken>())).ReturnsAsync(CategoryFor(d.InputString("chosenCategory"), ChosenId, "Ăn uống"));
        c.M<ICategoryRepository>().Setup(r => r.GetListForUserAsync(UserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync([new Category { Id = ChosenId, Name = "Ăn uống" }, new Category { Id = SavedCategoryId, Name = "Nhà cửa" }]);
        return c;
    }

    [Theory, MemberData(nameof(CreateCases))]
    public async Task Create_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var savedState = d.InputString("savedCategory");
        var saved = savedState == "none" ? null : new CounterpartyCategoryOverride
        {
            Id = OverrideId, UserId = UserId, BankBin = "970436", AccountNumber = "0123456789", CategoryId = SavedCategoryId, DisplayName = Opt(d.InputString("savedDisplayName")),
        };
        var c = Arrange(d, saved);
        c.Document = new SystemConfigDocument { QrTransfer = new QrTransferSettings { MaxAmount = 50_000_000, MaxMessageLength = 20 } };
        c.M<ICategoryRepository>().Setup(r => r.GetByIdAsync(SavedCategoryId, It.IsAny<CancellationToken>())).ReturnsAsync(CategoryFor(savedState, SavedCategoryId, "Nhà cửa"));
        var message = d.Input.TryGetProperty("messageLength", out var ml) ? new string('m', ml.GetInt32()) : Opt(d.InputString("message"));
        var chosen = d.InputString("chosenCategory") == "none" ? (Guid?)null : ChosenId;
        var cmd = new CreateQrTransferCommand(UserId, d.InputString("receiverBankBin"), d.InputString("receiverAccount"), Opt(d.InputString("receiverName")),
            d.InputString("senderBankBin"), d.Input.GetProperty("amountCents").GetInt64(), message, chosen);

        var act = () => c.Create<QrTransferService>().CreateAsync(cmd);
        if (d.ExpectedString("outcome") != "Success")
        {
            await AssertErrorAsync(act, d);
            c.M<IQrTransferRepository>().Verify(r => r.AddIntentAsync(It.IsAny<QrTransferIntent>(), It.IsAny<CancellationToken>()), Times.Never);
            return;
        }
        var dto = await act();
        (dto.CategoryName ?? "null").Should().Be(d.ExpectedString("categoryName"));
        (dto.ReceiverName ?? "null").Should().Be(d.ExpectedString("receiverName"));
        (dto.Message ?? "null").Should().Be(d.ExpectedString("message"));
        dto.ReceiverAccountNumber.Should().Be("0123456789");
        dto.Status.Should().Be("Pending");
        dto.IsExpired.Should().BeFalse();
        var write = d.ExpectedString("overrideWrite");
        c.M<IQrTransferRepository>().Verify(r => r.AddOverrideAsync(It.IsAny<CounterpartyCategoryOverride>(), It.IsAny<CancellationToken>()), write == "add" ? Times.Once() : Times.Never());
        c.M<IQrTransferRepository>().Verify(r => r.UpdateOverrideAsync(It.IsAny<CounterpartyCategoryOverride>(), It.IsAny<CancellationToken>()), write == "update" ? Times.Once() : Times.Never());
        c.M<IQrTransferRepository>().Verify(r => r.AddIntentAsync(It.IsAny<QrTransferIntent>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory, MemberData(nameof(OverrideCases))]
    public async Task UpdateOverride_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var saved = d.InputBool("overrideExists")
            ? new CounterpartyCategoryOverride { Id = OverrideId, UserId = UserId, BankBin = "970436", AccountNumber = "0123456789", CategoryId = SavedCategoryId, DisplayName = Opt(d.InputString("displayName")) }
            : null;
        var c = Arrange(d, saved);
        var act = () => c.Create<QrTransferService>().UpdateOverrideAsync(UserId, OverrideId, ChosenId);
        if (d.ExpectedString("outcome") != "Success")
        {
            await AssertErrorAsync(act, d);
            c.M<IQrTransferRepository>().Verify(r => r.UpdateOverrideAsync(It.IsAny<CounterpartyCategoryOverride>(), It.IsAny<CancellationToken>()), Times.Never);
            if (saved is not null) saved.CategoryId.Should().Be(SavedCategoryId);
            return;
        }
        var dto = await act();
        dto.CategoryId.Should().Be(ChosenId);
        dto.CategoryName.Should().Be("Ăn uống");
        dto.BankName.Should().Be("Vietcombank");
        c.M<IMerchantCategoryOverrideRepository>().Verify(r => r.GetAsync(UserId, It.IsAny<string>(), It.IsAny<CancellationToken>()),
            d.Expected.GetProperty("merchantSynced").GetBoolean() ? Times.Once() : Times.Never());
    }

    // Restored report cases (overwritten by a later report file of the same name).
    public static IEnumerable<object[]> FindCases => UnitReportCaseData.Ids("Function147", typeof(QrTransferServiceReportTests).FullName!);
    public static IEnumerable<object[]> CancelCases => UnitReportCaseData.Ids("Function148", typeof(QrTransferServiceReportTests).FullName!);

    [Theory, MemberData(nameof(FindCases))]
    public async Task Find_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output); var c = new ReportServiceMocks();
        c.M<IQrTransferRepository>().Setup(r => r.GetBankBinByPackageAsync("bank.package", It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("knownPackage") ? "970436" : null);
        var intent = new QrTransferIntent { Id = EntityId };
        c.M<IQrTransferRepository>().Setup(r => r.FindPendingAsync(UserId, "970436", 100_000, It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(d.InputBool("pendingExists") ? intent : null);
        var result = await c.Create<QrTransferLinker>().FindMatchAsync(UserId, "bank.package", Now, 100_000);
        result.Should().Be(d.InputBool("knownPackage") && d.InputBool("pendingExists") ? intent : null);
        if (d.InputBool("knownPackage")) c.M<IQrTransferRepository>().Verify(r => r.FindPendingAsync(UserId, "970436", 100_000,
            Now.AddMinutes(-c.Document.QrTransfer.MatchWindowMinutes), Now.AddMinutes(c.Document.QrTransfer.ClockSkewMinutes), It.IsAny<CancellationToken>()), Times.Once);
        else c.M<IQrTransferRepository>().Verify(r => r.FindPendingAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<long>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory, MemberData(nameof(CancelCases))]
    public async Task Cancel_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output); var c = new ReportServiceMocks();
        var intent = new QrTransferIntent { Id = EntityId, UserId = UserId, Status = Enum.Parse<QrTransferStatus>(d.InputString("status")), CreatedAt = Now };
        c.M<IQrTransferRepository>().Setup(r => r.GetIntentAsync(EntityId, UserId, It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("intentExists") ? intent : null);
        c.M<IQrTransferRepository>().Setup(r => r.GetActiveBanksAsync(It.IsAny<CancellationToken>())).ReturnsAsync([]);
        c.M<ICategoryRepository>().Setup(r => r.GetListForUserAsync(UserId, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        var act = () => c.Create<QrTransferService>().CancelAsync(UserId, EntityId);
        if (d.ExpectedString("outcome") != "Success") { await AssertErrorAsync(act, d); return; }
        await act(); intent.Status.Should().Be(QrTransferStatus.Cancelled);
        c.M<IQrTransferRepository>().Verify(r => r.UpdateIntentAsync(intent, It.IsAny<CancellationToken>()), Times.Exactly(d.InputString("status") == "Pending" ? 1 : 0));
    }
}
