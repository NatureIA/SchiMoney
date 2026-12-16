using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Atlas.ViewModels;

/// <summary>
/// Accepts common Brazilian and international currency notation without losing
/// decimal precision. Ambiguous or malformed grouping is rejected rather than
/// silently changing the amount saved in SQL Server.
/// </summary>
public sealed class MoneyAmountModelBinder : IModelBinder
{
    private static readonly Regex Plain = new(
        @"^\d+(?:[.,]\d{1,2})?$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex Brazilian = new(
        @"^\d{1,3}(?:\.\d{3})+(?:,\d{1,2})?$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex International = new(
        @"^\d{1,3}(?:,\d{3})+(?:\.\d{1,2})?$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public Task BindModelAsync(ModelBindingContext context)
    {
        var provided = context.ValueProvider.GetValue(context.ModelName);
        if(provided == ValueProviderResult.None) return Task.CompletedTask;

        context.ModelState.SetModelValue(context.ModelName, provided);
        if(!TryParse(provided.FirstValue, out var amount))
        {
            context.ModelState.TryAddModelError(context.ModelName,
                "Informe um valor válido, como 1250,50 ou 1.250,50 (até 2 casas decimais).");
            return Task.CompletedTask;
        }

        context.Result = ModelBindingResult.Success(amount);
        return Task.CompletedTask;
    }

    public static bool TryParse(string? input, out decimal amount)
    {
        amount = 0m;
        if(string.IsNullOrWhiteSpace(input) || input.Length > 48) return false;
        var cleaned = Regex.Replace(input.Replace("R$", "", StringComparison.OrdinalIgnoreCase),
            @"\s", "");
        if(cleaned.Length == 0 || cleaned.Length > 35) return false;

        var negative = cleaned.StartsWith('-');
        if(negative || cleaned.StartsWith('+')) cleaned = cleaned[1..];
        if(cleaned.Length == 0) return false;

        string normalized;
        if(Brazilian.IsMatch(cleaned))
            normalized = cleaned.Replace(".", "").Replace(',', '.');
        else if(International.IsMatch(cleaned))
            normalized = cleaned.Replace(",", "");
        else if(Plain.IsMatch(cleaned))
            normalized = cleaned.Replace(',', '.');
        else return false;

        if(negative) normalized = "-" + normalized;
        return decimal.TryParse(normalized,
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture, out amount);
    }
}
