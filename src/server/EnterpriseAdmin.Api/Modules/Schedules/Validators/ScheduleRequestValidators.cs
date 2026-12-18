using EnterpriseAdmin.Api.Modules.Jobs.Contracts;
using EnterpriseAdmin.Api.Modules.Schedules.Dtos;
using EnterpriseAdmin.Api.Modules.Schedules.Entities;
using FluentValidation;

namespace EnterpriseAdmin.Api.Modules.Schedules.Validators;

internal sealed class SchedulePreviewRequestValidator : AbstractValidator<SchedulePreviewRequest>
{
    public SchedulePreviewRequestValidator()
    {
        RuleFor(x => x.ScheduleKind)
            .NotEmpty().WithMessage("调度类型不能为空")
            .Must(v => Enum.TryParse<ScheduleKind>(v?.Trim(), ignoreCase: true, out _))
            .WithMessage("不支持的调度类型");

        RuleFor(x => x.Timezone)
            .NotEmpty().WithMessage("时区不能为空")
            .MaximumLength(64).WithMessage("时区标识不能超过 64 个字符");

        RuleFor(x => x.CronExpression)
            .NotEmpty().WithMessage("Cron 调度必须填写 Cron 表达式")
            .MaximumLength(100).WithMessage("Cron 表达式不能超过 100 个字符")
            .When(x => string.Equals(x.ScheduleKind?.Trim(), nameof(ScheduleKind.Cron), StringComparison.OrdinalIgnoreCase));

        RuleFor(x => x.OneShotAtUtc)
            .NotNull().WithMessage("一次性调度必须指定触发时间")
            .When(x => string.Equals(x.ScheduleKind?.Trim(), nameof(ScheduleKind.OneShot), StringComparison.OrdinalIgnoreCase));
    }
}

internal sealed class CreateScheduleRequestValidator : AbstractValidator<CreateScheduleRequest>
{
    public CreateScheduleRequestValidator()
    {
        RuleFor(x => x.Name)
            .NotEmpty().WithMessage("计划名称不能为空")
            .Must(v => !string.IsNullOrWhiteSpace(v)).WithMessage("计划名称不能为空白")
            .MaximumLength(160).WithMessage("计划名称不能超过 160 个字符");

        RuleFor(x => x.JobType)
            .NotEmpty().WithMessage("任务类型不能为空")
            .MaximumLength(64).WithMessage("任务类型不能超过 64 个字符");

        RuleFor(x => x.ScheduleKind)
            .NotEmpty().WithMessage("调度类型不能为空")
            .Must(v => Enum.TryParse<ScheduleKind>(v?.Trim(), ignoreCase: true, out _))
            .WithMessage("不支持的调度类型");

        RuleFor(x => x.Timezone)
            .NotEmpty().WithMessage("时区不能为空")
            .MaximumLength(64).WithMessage("时区标识不能超过 64 个字符");

        RuleFor(x => x.CronExpression)
            .NotEmpty().WithMessage("Cron 调度必须填写 Cron 表达式")
            .MaximumLength(100).WithMessage("Cron 表达式不能超过 100 个字符")
            .When(x => string.Equals(x.ScheduleKind?.Trim(), nameof(ScheduleKind.Cron), StringComparison.OrdinalIgnoreCase));

        RuleFor(x => x.OneShotAtUtc)
            .NotNull().WithMessage("一次性调度必须指定触发时间")
            .When(x => string.Equals(x.ScheduleKind?.Trim(), nameof(ScheduleKind.OneShot), StringComparison.OrdinalIgnoreCase));

        RuleFor(x => x.OverlapPolicy)
            .Must(v => Enum.TryParse<ScheduleOverlapPolicy>(v!.Trim(), ignoreCase: true, out _))
            .WithMessage("不支持的重叠策略")
            .When(x => !string.IsNullOrWhiteSpace(x.OverlapPolicy));

        RuleFor(x => x.MisfirePolicy)
            .Must(v => Enum.TryParse<ScheduleMisfirePolicy>(v!.Trim(), ignoreCase: true, out _))
            .WithMessage("不支持的错失策略")
            .When(x => !string.IsNullOrWhiteSpace(x.MisfirePolicy));
    }
}
