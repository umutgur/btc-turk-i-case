using CryptoPriceAlarm.Api.V1.Models.Requests;
using FluentValidation;

namespace CryptoPriceAlarm.Api.V1.Validators;

public class CreateAlarmRequestValidator : AbstractValidator<CreateAlarmRequest>
{
    private static readonly HashSet<string> SupportedSymbols = ["BTC", "ETH", "SOL"];

    public CreateAlarmRequestValidator()
    {
        RuleFor(x => x.UserId)
            .GreaterThan(0);

        RuleFor(x => x.Symbol)
            .NotEmpty()
            .Must(symbol => SupportedSymbols.Contains(symbol.ToUpperInvariant()))
            .WithErrorCode("invalid-symbol")
            .WithMessage(x => $"Symbol '{x.Symbol}' is not supported. Supported symbols: {string.Join(", ", SupportedSymbols)}");

        RuleFor(x => x.TargetPrice)
            .GreaterThan(0);

        RuleFor(x => x.NotificationChannels)
            .NotEmpty()
            .WithMessage("At least one notification channel must be selected.");
    }
}
