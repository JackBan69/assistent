using System.Text.Json;
using System.Text.Json.Serialization;

namespace Assistent;

internal sealed class ArticleTypeListConverter : JsonConverter<List<string>?>
{
    public override bool HandleNull => true;

    public override List<string>? Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return [];
        }

        if (reader.TokenType == JsonTokenType.String)
        {
            return ArticleTypeCatalog.GetOrderedTypes(reader.GetString()).ToList();
        }

        if (reader.TokenType != JsonTokenType.StartArray)
        {
            throw new JsonException("Тип статьи должен быть массивом строк.");
        }

        var types = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndArray)
            {
                var normalized = ArticleTypeCatalog.Format(types);
                return ArticleTypeCatalog.GetOrderedTypes(normalized).ToList();
            }

            if (reader.TokenType != JsonTokenType.String)
            {
                throw new JsonException("Каждый тип статьи в массиве должен быть строкой.");
            }

            var type = reader.GetString();
            var parsedTypes = ArticleTypeCatalog.GetOrderedTypes(type);
            if (parsedTypes.Length == 0)
            {
                throw new JsonException($"Неизвестный тип статьи: «{type}».");
            }

            foreach (var parsedType in parsedTypes)
            {
                types.Add(parsedType);
            }
        }

        throw new JsonException("Массив типов статьи не завершён.");
    }

    public override void Write(
        Utf8JsonWriter writer,
        List<string>? value,
        JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var type in ArticleTypeCatalog.GetOrderedTypes(ArticleTypeCatalog.Format(value ?? [])))
        {
            writer.WriteStringValue(type);
        }
        writer.WriteEndArray();
    }
}
