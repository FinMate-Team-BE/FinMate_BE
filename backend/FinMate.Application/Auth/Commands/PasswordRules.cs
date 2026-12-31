using FluentValidation;

namespace FinMate.Application.Auth.Commands;

internal static class PasswordRules
{
    /// <summary>
    /// Một luật cho mọi đường đặt mật khẩu mới (đăng ký, đổi, đặt lại): đường nào nới hơn thì ai cũng đi vòng qua đó.
    /// App dùng cùng luật ở <c>newPasswordError</c>.
    /// </summary>
    public static IRuleBuilderOptions<T, string> NewPassword<T>(this IRuleBuilder<T, string> rule) => rule
        .NotEmpty().WithMessage("Mật khẩu không được để trống.")
        .MinimumLength(8).WithMessage("Mật khẩu phải có ít nhất 8 ký tự.")
        .Matches("[A-Z]").WithMessage("Mật khẩu phải có ít nhất 1 chữ hoa.")
        .Matches("[a-z]").WithMessage("Mật khẩu phải có ít nhất 1 chữ thường.")
        .Matches("[0-9]").WithMessage("Mật khẩu phải có ít nhất 1 chữ số.");
}
