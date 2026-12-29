using FluentValidation;
using SuperWaze.Api.Dtos;
using SuperWaze.Api.Domain;

namespace SuperWaze.Api.Validation;

public sealed class PredictRequestValidator : AbstractValidator<PredictRequest>
{
    public PredictRequestValidator()
    {
        RuleFor(x => x.ListId).GreaterThan(0);
        RuleFor(x => x.Scenario).Must(v => v is ScenarioMinutes.Now or ScenarioMinutes.Plus60 or ScenarioMinutes.Plus120);
        RuleFor(x => x.SortMode).IsInEnum();
    }
}
