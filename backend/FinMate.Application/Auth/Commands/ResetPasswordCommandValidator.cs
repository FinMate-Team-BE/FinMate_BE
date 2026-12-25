using FluentValidation;

namespace FinMate.Application.Auth.Commands;

public class ResetPasswordCommandValidator : AbstractValidator<ResetPasswordCommand>
{
    public ResetPasswordCommandValidator()
    {
        RuleFor(x => x.Code).NotEmpty();

        RuleFor(x => x.NewPassword).NewPassword();
    }
}
