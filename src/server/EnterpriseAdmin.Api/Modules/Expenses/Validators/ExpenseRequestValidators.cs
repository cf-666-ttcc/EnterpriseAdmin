using EnterpriseAdmin.Api.Modules.Expenses.Dtos;
using FluentValidation;

namespace EnterpriseAdmin.Api.Modules.Expenses.Validators;

internal sealed class CreateExpenseRequestValidator : AbstractValidator<CreateExpenseRequest>
{
    public CreateExpenseRequestValidator()
    {
        RuleFor(x => x.Amount)
            .NotEmpty().WithMessage("金额不能为空");

        RuleFor(x => x.Currency)
            .NotEmpty().WithMessage("币种不能为空");

        RuleFor(x => x.Reason)
            .NotEmpty().WithMessage("事由不能为空")
            .Must(v => v.Trim().Length >= 2).WithMessage("事由至少需要 2 个字符")
            .MaximumLength(1000).WithMessage("事由不能超过 1000 字");
    }
}

internal sealed class UpdateExpenseRequestValidator : AbstractValidator<UpdateExpenseRequest>
{
    public UpdateExpenseRequestValidator()
    {
        RuleFor(x => x.Amount)
            .NotEmpty().WithMessage("金额不能为空");

        RuleFor(x => x.Currency)
            .NotEmpty().WithMessage("币种不能为空");

        RuleFor(x => x.Reason)
            .NotEmpty().WithMessage("事由不能为空")
            .Must(v => v.Trim().Length >= 2).WithMessage("事由至少需要 2 个字符")
            .MaximumLength(1000).WithMessage("事由不能超过 1000 字");

        RuleFor(x => x.RowVersion)
            .NotEmpty().WithMessage("缺少版本号");
    }
}
