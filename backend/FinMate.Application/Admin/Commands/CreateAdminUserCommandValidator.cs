using FluentValidation;

namespace FinMate.Application.Admin.Commands;

public class CreateAdminUserCommandValidator : AbstractValidator<CreateAdminUserCommand>
{
    public CreateAdminUserCommandValidator()
    {
        RuleFor(x => x.Email)
            .NotEmpty().WithMessage("Email không được để trống.")
            .EmailAddress().WithMessage("Email không đúng định dạng.")
            .MaximumLength(320);

        RuleFor(x => x.DisplayName)
            .NotEmpty().WithMessage("Tên hiển thị không được để trống.")
            .MaximumLength(200)
            .Must(name => name is null || name.IndexOfAny(['<', '>']) < 0)
            .WithMessage("Tên hiển thị không được chứa ký tự < hoặc >.");

        RuleFor(x => x.Role).IsInEnum();

        RuleFor(x => x.Reason)
            .MaximumLength(500).WithMessage("Lý do tối đa 500 ký tự.");
    }
}
