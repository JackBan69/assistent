namespace Assistent;

internal static class ArticleTypeCatalog
{
    private static readonly string[] TypeOrder = ["Р", "Ф", "ФИН", "В"];

    public static HashSet<string> Parse(string? value)
    {
        var types = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(value))
        {
            return types;
        }

        var trimmedValue = value.Trim();
        if (trimmedValue.Equals("Обе", StringComparison.OrdinalIgnoreCase) ||
            trimmedValue.Equals("Федеральная и региональная", StringComparison.OrdinalIgnoreCase))
        {
            types.Add("Р");
            types.Add("Ф");
            return types;
        }

        var valueWithSeparators = trimmedValue.Replace(" и ", "/", StringComparison.OrdinalIgnoreCase);
        foreach (var part in valueWithSeparators.Split('/', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.Equals("Региональная", StringComparison.OrdinalIgnoreCase))
            {
                types.Add("Р");
            }
            else if (part.Equals("Федеральная", StringComparison.OrdinalIgnoreCase))
            {
                types.Add("Ф");
            }
            else if (TypeOrder.Contains(part, StringComparer.OrdinalIgnoreCase))
            {
                types.Add(part.ToUpperInvariant());
            }
        }

        return types;
    }

    public static string? Format(IEnumerable<string> types)
    {
        var selectedTypes = new HashSet<string>(types, StringComparer.OrdinalIgnoreCase);
        var formatted = string.Join(" и ", TypeOrder.Where(selectedTypes.Contains));
        return formatted.Length == 0 ? null : formatted;
    }

    public static string[] GetOrderedTypes(string? value)
    {
        var parsedTypes = Parse(value);
        return TypeOrder.Where(parsedTypes.Contains).ToArray();
    }

    public static string[] GetEditorDisplayNames(string? value)
    {
        return GetOrderedTypes(value)
            .Select(type => type switch
            {
                "Р" => "Региональная",
                "Ф" => "Федеральная",
                "ФИН" => "Финансовая",
                "В" => "Военная",
                _ => type
            })
            .ToArray();
    }

    public static string? Normalize(string? value) => Format(Parse(value));
}
