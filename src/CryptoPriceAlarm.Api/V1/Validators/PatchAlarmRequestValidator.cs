using CryptoPriceAlarm.Api.V1.Models.Requests;
using FluentValidation;

namespace CryptoPriceAlarm.Api.V1.Validators;

public class PatchAlarmRequestValidator : AbstractValidator<PatchAlarmRequest>
{
    public PatchAlarmRequestValidator()
    {
        RuleFor(x => x.NotificationChannels)
            .NotEmpty()
            .WithMessage("At least one notification channel must be selected.");
    }
}
