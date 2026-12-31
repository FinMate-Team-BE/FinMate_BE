using FluentValidation;

namespace FinMate.Application.Auth.Commands;

public class RegisterCommandValidator : AbstractValidator<RegisterCommand>
{
    public RegisterCommandValidator()
    {
        RuleFor(x => x.Email)
            .NotEmpty().WithMessage("Email không được để trống.")
            .EmailAddress().WithMessage("Email không đúng định dạng.")
            .MaximumLength(320);

        RuleFor(x => x.Password).NewPassword();

        RuleFor(x => x.DisplayName)
            .NotEmpty().WithMessage("Tên hiển thị không được để trống.")
            .MaximumLength(200)
            .Must(name => name is null || name.IndexOfAny(['<', '>']) < 0)
            .WithMessage("Tên hiển thị không được chứa ký tự < hoặc >.");
    }
}
