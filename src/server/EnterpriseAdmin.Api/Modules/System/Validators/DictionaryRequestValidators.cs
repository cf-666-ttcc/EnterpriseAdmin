using EnterpriseAdmin.Api.Modules.System.Dtos;
using FluentValidation;

namespace EnterpriseAdmin.Api.Modules.System.Validators;

internal sealed class CreateDictionaryRequestValidator : AbstractValidator<CreateDictionaryRequest>
{
    public CreateDictionaryRequestValidator()
    {
        RuleFor(x => x.Code)
            .NotEmpty().WithMessage("字典编码不能为空")
            .Must(v => !string.IsNullOrWhiteSpace(v)).WithMessage("字典编码不能为空白")
            .MaximumLength(64).WithMessage("字典编码不能超过 64 个字符");

        RuleFor(x => x.Name)
            .NotEmpty().WithMessage("字典名称不能为空")
            .Must(v => !string.IsNullOrWhiteSpace(v)).WithMessage("字典名称不能为空白")
            .MaximumLength(100).WithMessage("字典名称不能超过 100 个字符");

        RuleFor(x => x.Description)
            .MaximumLength(300).WithMessage("字典说明不能超过 300 个字符")
            .When(x => x.Description is not null);
    }
}

internal sealed class CreateDictionaryItemRequestValidator : AbstractValidator<CreateDictionaryItemRequest>
{
    public CreateDictionaryItemRequestValidator()
    {
        RuleFor(x => x.Value)
            .NotEmpty().WithMessage("字典项值不能为空")
            .Must(v => !string.IsNullOrWhiteSpace(v)).WithMessage("字典项值不能为空白")
            .MaximumLength(64).WithMessage("字典项值不能超过 64 个字符");

        RuleFor(x => x.Label)
            .NotEmpty().WithMessage("字典项标签不能为空")
            .Must(v => !string.IsNullOrWhiteSpace(v)).WithMessage("字典项标签不能为空白")
            .MaximumLength(100).WithMessage("字典项标签不能超过 100 个字符");
    }
}
