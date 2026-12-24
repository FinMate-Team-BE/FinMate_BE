using System.Security.Cryptography;

namespace FinMate.Application.Auth;

/// <summary>Mật khẩu tạm gửi qua email khi Admin tạo tài khoản. Không trả về API, không ghi log, không vào audit.</summary>
public static class TemporaryPassword
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(72);

    // Bỏ ký tự dễ nhìn nhầm (0 O 1 l I): người nhận có thể phải gõ tay trên điện thoại.
    private const string Upper = "ABCDEFGHJKLMNPQRSTUVWXYZ";
    private const string Lower = "abcdefghijkmnopqrstuvwxyz";
    private const string Digits = "23456789";
    private const int Length = 14;

    public static string New()
    {
        Span<char> password = stackalloc char[Length];
        password[0] = Pick(Upper);
        password[1] = Pick(Lower);
        password[2] = Pick(Digits);
        for (var i = 3; i < Length; i++)
        {
            password[i] = Pick(Upper + Lower + Digits);
        }

        RandomNumberGenerator.Shuffle(password);
        return new string(password);
    }

    private static char Pick(string alphabet) => alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];
}
