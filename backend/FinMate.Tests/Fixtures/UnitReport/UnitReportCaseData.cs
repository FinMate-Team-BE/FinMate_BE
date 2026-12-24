using System.Security.Cryptography;
using System.Text.Json;
using Xunit.Abstractions;

namespace FinMate.Tests.Fixtures.UnitReport;

internal sealed class UnitReportCaseData
{
    private const string ResourceName = "FinMate.Tests.UnitReport.Cases.json";
    private readonly JsonElement _data;
    private readonly string _fixtureHash;

    private UnitReportCaseData(JsonElement data, string fixtureHash)
    {
        _data = data;
        _fixtureHash = fixtureHash;
    }

    public string Id => _data.GetProperty("id").GetString()!;
    public JsonElement Input => _data.GetProperty("input");
    public JsonElement Expected => _data.GetProperty("expected");
    public string InputString(string key) => Input.GetProperty(key).GetString()!;
    public bool InputBool(string key) => Input.GetProperty(key).GetBoolean();
    public long? InputNullableLong(string key) => Input.GetProperty(key).ValueKind == JsonValueKind.Null ? null : Input.GetProperty(key).GetInt64();
    public string? InputNullableString(string key) => Input.GetProperty(key).ValueKind == JsonValueKind.Null ? null : InputString(key);
    public string ExpectedString(string key) => Expected.GetProperty(key).GetString()!;

    public static UnitReportCaseData Load(string id)
    {
        byte[] bytes = ReadFixture();
        using JsonDocument document = JsonDocument.Parse(bytes);
        JsonElement data = document.RootElement.GetProperty("cases").EnumerateArray()
            .Single(c => c.GetProperty("id").GetString() == id).Clone();
        return new UnitReportCaseData(data, Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant());
    }

    public static IEnumerable<object[]> Ids(string functionId, string testClass)
    {
        using JsonDocument document = JsonDocument.Parse(ReadFixture());
        return document.RootElement.GetProperty("cases").EnumerateArray()
            .Where(c => c.GetProperty("functionId").GetString() == functionId
                && c.GetProperty("testClass").GetString() == testClass
                && c.GetProperty("sourceMode").GetString() == "executable-fixture")
            .Select(c => new object[] { c.GetProperty("id").GetString()! }).ToArray();
    }

    public void Record(ITestOutputHelper output)
        => output.WriteLine("REPORT_CASE " + JsonSerializer.Serialize(new { caseId = Id, fixtureSha256 = _fixtureHash }));

    private static byte[] ReadFixture()
    {
        using Stream stream = typeof(UnitReportCaseData).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException("The unit-report case fixture is missing.");
        using MemoryStream buffer = new();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }
}
