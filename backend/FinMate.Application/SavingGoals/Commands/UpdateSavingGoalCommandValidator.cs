using FluentValidation;
using FinMate.Application.Common;
using FinMate.Application.Common.Interfaces;

namespace FinMate.Application.SavingGoals.Commands;

public class UpdateSavingGoalCommandValidator : AbstractValidator<UpdateSavingGoalCommand>
{
    public UpdateSavingGoalCommandValidator(ISystemConfigProvider config, ISavingGoalRepository goals)
    {
        RuleFor(x => x.Name).NotEmpty().WithMessage("Tên mục tiêu không được để trống.");
        RuleFor(x => x.Name).MaximumLength(200).WithMessage("Tên mục tiêu tối đa 200 ký tự.");
        RuleFor(x => x.TargetCents).GreaterThan(0).WithMessage("Số tiền mục tiêu phải lớn hơn 0.");
        RuleFor(x => x.TargetCents).LessThanOrEqualTo(MoneyLimits.MaxAmountCents).WithMessage(MoneyLimits.TooLargeMessage);
        RuleFor(x => x.Icon).MaximumLength(40).WithMessage("Tên biểu tượng tối đa 40 ký tự.");

        // Hạn MỚI theo đúng quy tắc khi tạo (review PR #61, P2-3). Hạn giữ nguyên thì không kiểm lại: app gửi lại hạn cũ khi chỉ đổi tên, và mục tiêu đã quá hạn
        // vẫn phải sửa được. Mục tiêu không tồn tại thì để handler trả 404.
        RuleFor(x => x.Deadline).CustomAsync(async (deadline, context, ct) =>
        {
            var command = context.InstanceToValidate;
            if (deadline is null || await SavingGoalDeadlineRule.ErrorAsync(deadline, config, ct) is not { } error)
            {
                return;
            }

            var stored = await goals.GetByIdAsync(command.GoalId, command.UserId, ct);
            if (stored is not null && !SavingGoalDeadlineRule.Unchanged(deadline, stored.Deadline))
            {
                context.AddFailure(error);
            }
        });
    }
}
