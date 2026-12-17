namespace Velkora.Workshop.Core.Rules;

public static class Money
{
    /// <summary>Rounds a money value to cents, half away from zero. Use at line level only.</summary>
    public static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    /// <summary>Quantities keep 4 decimal places and never go through the money helper.</summary>
    public static decimal RoundQty(decimal value) => Math.Round(value, 4, MidpointRounding.AwayFromZero);

    /// <summary>Share of a whole amount. The caller takes the remainder for the other party so the two always add up.</summary>
    public static decimal Share(decimal whole, decimal percent) => Round(whole * percent / 100m);

    /// <summary>
    /// Splits an amount by weights (panels, for example), each part rounded to the cent, the parts adding up to the amount
    /// exactly: the cents left over by rounding go to the largest weights first. With no weight at all, everything goes to
    /// the first part; with no parts, nothing is returned.
    /// </summary>
    public static IReadOnlyList<decimal> Allocate(decimal amount, IReadOnlyList<decimal> weights)
    {
        if (weights.Count == 0) return [];
        var total = weights.Sum();
        if (total <= 0) return weights.Select((_, i) => i == 0 ? Round(amount) : 0m).ToList();
        var parts = weights.Select(w => Math.Floor(amount * w / total * 100m) / 100m).ToList();
        var left = Round(amount) - parts.Sum();
        foreach (var i in Enumerable.Range(0, weights.Count).OrderByDescending(i => weights[i]).ThenBy(i => i))
        {
            if (left <= 0) break;
            var cent = Math.Min(0.01m, left);
            parts[i] += cent;
            left -= cent;
        }
        return parts;
    }
}

public sealed class BusinessRuleException(string field, string message) : Exception(message)
{
    public string Field { get; } = field;
}

public sealed class ConflictException(string message) : Exception(message);

public sealed class NotFoundException(string message) : Exception(message);

public sealed class ForbiddenException(string message) : Exception(message);

public static class Text
{
    public static string Clean(string? value) => (value ?? "").Trim();

    public static string Required(string? value, string field, string label, int max = 200)
    {
        var v = Clean(value);
        if (v.Length == 0) throw new BusinessRuleException(field, $"{label} is required.");
        if (v.Length > max) throw new BusinessRuleException(field, $"{label} can be at most {max} characters.");
        return v;
    }

    public static string Optional(string? value, string field, string label, int max = 200)
    {
        var v = Clean(value);
        if (v.Length > max) throw new BusinessRuleException(field, $"{label} can be at most {max} characters.");
        return v;
    }

    /// <summary>"cab 7735", "CAB-7735" and "CAB7735" all give "CAB7735".</summary>
    public static string PlateKey(string plate) =>
        new string(Clean(plate).ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());
}
