using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Support;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Support;

public class SupportTicketRulesReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> DueCases => UnitReportCaseData.Ids("Function426", typeof(SupportTicketRulesReportTests).FullName!);
    public static IEnumerable<object[]> ImageCases => UnitReportCaseData.Ids("Function427", typeof(SupportTicketRulesReportTests).FullName!);

    [Theory, MemberData(nameof(DueCases))]
    public void ApplyDueDates_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var settings = new SupportSettings
        {
            P1FirstResponseMinutes = 15, P1ResolveMinutes = 240,
            P2FirstResponseMinutes = 60, P2ResolveMinutes = 1440,
            P3FirstResponseMinutes = 240, P3ResolveMinutes = 4320,
        };
        var ticket = new SupportTicket { Priority = (SupportTicketPriority)d.Input.GetProperty("priority").GetInt64(), CreatedAt = Now };

        SupportTicketRules.ApplyDueDates(ticket, settings);

        ticket.FirstResponseDueAt.Should().Be(Now.AddMinutes(d.Expected.GetProperty("firstResponseMinutes").GetInt64()));
        ticket.ResolveDueAt.Should().Be(Now.AddMinutes(d.Expected.GetProperty("resolveMinutes").GetInt64()));
    }

    private static byte[] Bytes(string kind) => kind switch
    {
        "jpeg" => [0xFF, 0xD8, 0xFF, 0xE0],
        "jpegShort" => [0xFF, 0xD8],
        "png" => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A],
        "pngShort" => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A],
        "webp" => [.. "RIFF"u8, 0, 0, 0, 0, .. "WEBP"u8],
        "riffWave" => [.. "RIFF"u8, 0, 0, 0, 0, .. "WAVE"u8],
        "heic" => [0, 0, 0, 0, .. "ftyp"u8, .. "heic"u8],
        "heix" => [0, 0, 0, 0, .. "ftyp"u8, .. "heix"u8],
        "heif" => [0, 0, 0, 0, .. "ftyp"u8, .. "heif"u8],
        "mif1" => [0, 0, 0, 0, .. "ftyp"u8, .. "mif1"u8],
        "mp4" => [0, 0, 0, 0, .. "ftyp"u8, .. "isom"u8],
        "pdf" => [.. "%PDF-1.7"u8],
        "empty" => [],
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    [Theory, MemberData(nameof(ImageCases))]
    public void DetectImageType_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var result = SupportTicketRules.DetectImageType(Bytes(d.InputString("bytes")));
        var expected = d.ExpectedString("contentType");
        if (expected == "null") { result.Should().BeNull(); } else { result.Should().Be(expected); }
    }
}
