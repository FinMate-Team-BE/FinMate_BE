using FinMate.Infrastructure.Security;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Infrastructure;

public class SecretCipherReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> EncryptCases => UnitReportCaseData.Ids("Function178", typeof(SecretCipherReportTests).FullName!);
    public static IEnumerable<object[]> DecryptCases => UnitReportCaseData.Ids("Function179", typeof(SecretCipherReportTests).FullName!);

    [Theory]
    [MemberData(nameof(EncryptCases))]
    public void EncryptBytes_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        SecretCipher cipher = new(d.InputString("masterKey"));
        byte[] input = Convert.FromHexString(d.InputString("dataHex"));
        var (bytes, nonce) = cipher.EncryptBytes(d.InputString("name"), input);
        bytes.Length.Should().Be(input.Length + 16);
        nonce.Length.Should().Be(12);
        cipher.DecryptBytes(d.InputString("name"), bytes, nonce).Should().Equal(input);
    }

    [Theory]
    [MemberData(nameof(DecryptCases))]
    public void Decrypt_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        SecretCipher cipher = new(d.InputNullableString("masterKey"));
        if (d.InputBool("roundTripEmpty"))
        {
            var (bytes, nonce) = cipher.Encrypt(d.InputString("name"), "");
            cipher.Decrypt(d.InputString("name"), bytes, nonce).Should().BeEmpty();
        }
        else
        {
            byte[] bytes = Convert.FromHexString(d.InputString("ciphertextHex"));
            byte[] nonce = Convert.FromHexString(d.InputString("nonceHex"));
            cipher.Decrypt(d.InputString("name"), bytes, nonce).Should().BeNull();
        }
    }
}
