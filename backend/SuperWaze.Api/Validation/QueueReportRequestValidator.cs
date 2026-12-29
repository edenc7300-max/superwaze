using FluentValidation;
using SuperWaze.Api.Domain;
using SuperWaze.Api.Dtos;

namespace SuperWaze.Api.Validation;

public sealed class QueueReportRequestValidator : AbstractValidator<QueueReportRequest>
{
    public QueueReportRequestValidator()
    {
        RuleFor(x => x.StoreId).GreaterThan(0);
        RuleFor(x => x.WaitLevel).IsInEnum().WithMessage("WaitLevel must be a valid value (0=None,1=Short,2=Medium,3=Long).");
        RuleFor(x => x.ActualWaitMin).Must(v => v is null || v >= 0).WithMessage("ActualWaitMin must be null or non-negative.");
    }
}
