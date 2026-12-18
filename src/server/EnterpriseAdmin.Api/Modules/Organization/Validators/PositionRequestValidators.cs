using EnterpriseAdmin.Api.Modules.Organization.Dtos;
using FluentValidation;

namespace EnterpriseAdmin.Api.Modules.Organization.Validators;

internal sealed class CreatePositionRequestValidator : AbstractValidator<CreatePositionRequest>
{
    public CreatePositionRequestValidator()
    {
        RuleFor(x => x.Code)
            .NotEmpty().WithMessage("岗位编码不能为空")
            .Must(v => !string.IsNullOrWhiteSpace(v)).WithMessage("岗位编码不能为空白")
            .MaximumLength(50).WithMessage("岗位编码不能超过 50 个字符");

        RuleFor(x => x.Name)
            .NotEmpty().WithMessage("岗位名称不能为空")
            .Must(v => !string.IsNullOrWhiteSpace(v)).WithMessage("岗位名称不能为空白")
            .MaximumLength(100).WithMessage("岗位名称不能超过 100 个字符");

        RuleFor(x => x.DepartmentId)
            .NotEmpty().WithMessage("所属部门不能为空");

        RuleFor(x => x.SortOrder)
            .InclusiveBetween(0, 100000).WithMessage("排序值必须在 0 到 100000 之间");

        RuleFor(x => x.Description)
            .MaximumLength(300).WithMessage("岗位说明不能超过 300 个字符")
            .When(x => x.Description is not null);

        RuleFor(x => x.Category)
            .MaximumLength(64).WithMessage("岗位分类不能超过 64 个字符")
            .When(x => x.Category is not null);
    }
}
