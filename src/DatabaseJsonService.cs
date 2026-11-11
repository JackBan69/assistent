using System.Globalization;
using System.IO;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Assistent;

internal sealed class DatabaseJsonService
{
    private static readonly JsonSerializerOptions ExportJsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static readonly JsonSerializerOptions ImportJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly string _connectionString;

    public DatabaseJsonService(string connectionString)
    {
        _connectionString = connectionString;
    }

    public string ExportToJson()
    {
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();

        var documentRows = new List<(long Id, string Title, string ShortTitle)>();
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "SELECT Id, Title, ShortTitle FROM Documents ORDER BY Id;";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                documentRows.Add((
                    reader.GetInt64(0),
                    reader.GetString(1),
                    reader.GetString(2)));
            }
        }

        var articlesByDocumentId = documentRows.ToDictionary(
            document => document.Id,
            _ => new List<ContentRepository.DatabaseExportArticleV2>());
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                SELECT DocumentId, Title, ArticleNumber, ArticleType, Stars, SortOrder,
                       Body, Punishment
                FROM Articles
                ORDER BY DocumentId, SortOrder, Id;
                """;
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                articlesByDocumentId[reader.GetInt64(0)].Add(new ContentRepository.DatabaseExportArticleV2(
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.IsDBNull(3) ? null : reader.GetString(3),
                    reader.IsDBNull(4) ? null : reader.GetInt32(4),
                    reader.GetInt32(5),
                    reader.GetString(6),
                    reader.IsDBNull(7) ? null : reader.GetString(7)));
            }
        }

        transaction.Commit();

        var documents = new List<ContentRepository.DatabaseExportDocumentV2>(documentRows.Count);
        foreach (var document in documentRows)
        {
            documents.Add(new ContentRepository.DatabaseExportDocumentV2(
                document.Title,
                document.ShortTitle,
                articlesByDocumentId[document.Id]));
        }

        var export = new ContentRepository.DatabaseExportPayloadV2(
            Format: "Assistent.DatabaseExport",
            SchemaVersion: 2,
            ExportedAtUtc: DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            Documents: documents);

        return JsonSerializer.Serialize(export, ExportJsonOptions);
    }

    public (int DocumentsCreated, int ArticlesCreated) ImportFromJson(string json)
    {
        var schemaVersion = ReadSchemaVersion(json);
        if (schemaVersion == 2)
        {
            return ImportVersion2FromJson(json);
        }

        if (schemaVersion != 1)
        {
            throw new InvalidDataException($"Версия формата JSON ({schemaVersion}) не поддерживается.");
        }

        ContentRepository.DatabaseExportPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<ContentRepository.DatabaseExportPayload>(json, ImportJsonOptions);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"Не удалось прочитать JSON: {exception.Message}", exception);
        }

        if (payload is null)
        {
            throw new InvalidDataException("JSON-файл пуст или не содержит данных экспорта Assistent.");
        }

        if (!string.Equals(payload.Format, "Assistent.DatabaseExport", StringComparison.Ordinal))
        {
            throw new InvalidDataException("Формат JSON-файла не распознан. Выберите файл экспорта Assistent.");
        }

        if (payload.SchemaVersion != 1)
        {
            throw new InvalidDataException($"Версия формата JSON ({payload.SchemaVersion}) не поддерживается.");
        }

        if (payload.Documents is null || payload.Articles is null)
        {
            throw new InvalidDataException("В JSON-файле отсутствует список документов или статей.");
        }

        var sourceDocumentIds = new HashSet<long>();
        foreach (var document in payload.Documents)
        {
            if (document is null || document.Id <= 0 || !sourceDocumentIds.Add(document.Id))
            {
                throw new InvalidDataException("Документы в JSON должны иметь уникальные положительные ID.");
            }

            if (string.IsNullOrWhiteSpace(document.Title))
            {
                throw new InvalidDataException($"У документа с ID {document.Id} не указано название.");
            }
        }

        var sourceArticleIds = new HashSet<long>();
        foreach (var article in payload.Articles)
        {
            if (article is null || article.Id <= 0 || !sourceArticleIds.Add(article.Id))
            {
                throw new InvalidDataException("Статьи в JSON должны иметь уникальные положительные ID.");
            }

            if (!sourceDocumentIds.Contains(article.DocumentId))
            {
                throw new InvalidDataException(
                    $"Статья с ID {article.Id} ссылается на отсутствующий документ {article.DocumentId}.");
            }

            if (article.Stars is < 1 or > 5)
            {
                throw new InvalidDataException($"У статьи с ID {article.Id} рейтинг должен быть от 1 до 5.");
            }
        }

        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        var newDocumentIds = new Dictionary<long, long>();
        var now = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);

        using (var insertDocument = connection.CreateCommand())
        using (var getDocumentId = connection.CreateCommand())
        {
            insertDocument.Transaction = transaction;
            insertDocument.CommandText = """
                INSERT INTO Documents (Title, ShortTitle, CreatedUtc, UpdatedUtc)
                VALUES ($title, $shortTitle, $createdUtc, $updatedUtc);
                """;
            var titleParameter = insertDocument.Parameters.Add("$title", SqliteType.Text);
            var shortTitleParameter = insertDocument.Parameters.Add("$shortTitle", SqliteType.Text);
            var createdUtcParameter = insertDocument.Parameters.Add("$createdUtc", SqliteType.Text);
            var updatedUtcParameter = insertDocument.Parameters.Add("$updatedUtc", SqliteType.Text);

            getDocumentId.Transaction = transaction;
            getDocumentId.CommandText = "SELECT last_insert_rowid();";

            foreach (var document in payload.Documents)
            {
                titleParameter.Value = document.Title;
                shortTitleParameter.Value = document.ShortTitle ?? string.Empty;
                createdUtcParameter.Value = now;
                updatedUtcParameter.Value = now;
                insertDocument.ExecuteNonQuery();
                newDocumentIds.Add(document.Id,
                    Convert.ToInt64(getDocumentId.ExecuteScalar(), CultureInfo.InvariantCulture));
            }
        }

        using (var insertArticle = connection.CreateCommand())
        {
            insertArticle.Transaction = transaction;
            insertArticle.CommandText = """
                INSERT INTO Articles (
                    DocumentId, Title, ArticleNumber, ArticleType, Stars, SortOrder,
                    Body, Punishment, CreatedUtc, UpdatedUtc)
                VALUES (
                    $documentId, $title, $number, $articleType, $stars, $sortOrder,
                    $body, $punishment, $createdUtc, $updatedUtc);
                """;
            var documentIdParameter = insertArticle.Parameters.Add("$documentId", SqliteType.Integer);
            var titleParameter = insertArticle.Parameters.Add("$title", SqliteType.Text);
            var numberParameter = insertArticle.Parameters.Add("$number", SqliteType.Text);
            var typeParameter = insertArticle.Parameters.Add("$articleType", SqliteType.Text);
            var starsParameter = insertArticle.Parameters.Add("$stars", SqliteType.Integer);
            var sortOrderParameter = insertArticle.Parameters.Add("$sortOrder", SqliteType.Integer);
            var bodyParameter = insertArticle.Parameters.Add("$body", SqliteType.Text);
            var punishmentParameter = insertArticle.Parameters.Add("$punishment", SqliteType.Text);
            var createdUtcParameter = insertArticle.Parameters.Add("$createdUtc", SqliteType.Text);
            var updatedUtcParameter = insertArticle.Parameters.Add("$updatedUtc", SqliteType.Text);

            foreach (var article in payload.Articles)
            {
                var number = string.IsNullOrWhiteSpace(article.Number)
                    ? article.Title ?? string.Empty
                    : article.Number;
                documentIdParameter.Value = newDocumentIds[article.DocumentId];
                titleParameter.Value = article.Title ?? number;
                numberParameter.Value = number;
                typeParameter.Value = (object?)article.Type ?? DBNull.Value;
                starsParameter.Value = (object?)article.Stars ?? DBNull.Value;
                sortOrderParameter.Value = article.SortOrder;
                bodyParameter.Value = article.Body ?? string.Empty;
                punishmentParameter.Value = (object?)article.Punishment ?? DBNull.Value;
                createdUtcParameter.Value = now;
                updatedUtcParameter.Value = now;
                insertArticle.ExecuteNonQuery();
            }
        }

        transaction.Commit();
        return (payload.Documents.Count, payload.Articles.Count);
    }

    private static int ReadSchemaVersion(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new InvalidDataException("JSON-файл пуст или не содержит данных экспорта Assistent.");
        }

        try
        {
            using var jsonDocument = JsonDocument.Parse(json);
            var header = JsonSerializer.Deserialize<ExportHeader>(jsonDocument.RootElement.GetRawText(), ImportJsonOptions);
            if (header is null)
            {
                throw new InvalidDataException("JSON-файл пуст или не содержит данных экспорта Assistent.");
            }

            if (!string.Equals(header.Format, "Assistent.DatabaseExport", StringComparison.Ordinal))
            {
                throw new InvalidDataException("Формат JSON-файла не распознан. Выберите файл экспорта Assistent.");
            }

            return header.SchemaVersion;
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"Не удалось прочитать JSON: {exception.Message}", exception);
        }
    }

    private (int DocumentsCreated, int ArticlesCreated) ImportVersion2FromJson(string json)
    {
        ContentRepository.DatabaseExportPayloadV2? payload;
        try
        {
            payload = JsonSerializer.Deserialize<ContentRepository.DatabaseExportPayloadV2>(json, ImportJsonOptions);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"Не удалось прочитать JSON: {exception.Message}", exception);
        }

        if (payload is null)
        {
            throw new InvalidDataException("JSON-файл пуст или не содержит данных экспорта Assistent.");
        }

        if (!string.Equals(payload.Format, "Assistent.DatabaseExport", StringComparison.Ordinal))
        {
            throw new InvalidDataException("Формат JSON-файла не распознан. Выберите файл экспорта Assistent.");
        }

        if (payload.SchemaVersion != 2)
        {
            throw new InvalidDataException($"Версия формата JSON ({payload.SchemaVersion}) не поддерживается.");
        }

        if (payload.Documents is null)
        {
            throw new InvalidDataException("В JSON-файле отсутствует список документов.");
        }

        var articleCount = 0;
        foreach (var document in payload.Documents)
        {
            if (document is null || string.IsNullOrWhiteSpace(document.Title))
            {
                throw new InvalidDataException("У документа в JSON не указано название.");
            }

            if (document.Articles is null)
            {
                throw new InvalidDataException($"У документа «{document.Title}» отсутствует список статей.");
            }

            foreach (var article in document.Articles)
            {
                if (article is null)
                {
                    throw new InvalidDataException($"Список статей документа «{document.Title}» содержит пустую запись.");
                }

                if (article.Stars is < 1 or > 5)
                {
                    throw new InvalidDataException("Рейтинг статьи в JSON должен быть от 1 до 5.");
                }

                articleCount++;
            }
        }

        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        var now = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);

        using var insertDocument = connection.CreateCommand();
        using var getDocumentId = connection.CreateCommand();
        using var insertArticle = connection.CreateCommand();

        insertDocument.Transaction = transaction;
        insertDocument.CommandText = """
            INSERT INTO Documents (Title, ShortTitle, CreatedUtc, UpdatedUtc)
            VALUES ($title, $shortTitle, $createdUtc, $updatedUtc);
            """;
        var documentTitleParameter = insertDocument.Parameters.Add("$title", SqliteType.Text);
        var shortTitleParameter = insertDocument.Parameters.Add("$shortTitle", SqliteType.Text);
        var documentCreatedUtcParameter = insertDocument.Parameters.Add("$createdUtc", SqliteType.Text);
        var documentUpdatedUtcParameter = insertDocument.Parameters.Add("$updatedUtc", SqliteType.Text);

        getDocumentId.Transaction = transaction;
        getDocumentId.CommandText = "SELECT last_insert_rowid();";

        insertArticle.Transaction = transaction;
        insertArticle.CommandText = """
            INSERT INTO Articles (
                DocumentId, Title, ArticleNumber, ArticleType, Stars, SortOrder,
                Body, Punishment, CreatedUtc, UpdatedUtc)
            VALUES (
                $documentId, $title, $number, $articleType, $stars, $sortOrder,
                $body, $punishment, $createdUtc, $updatedUtc);
            """;
        var articleDocumentIdParameter = insertArticle.Parameters.Add("$documentId", SqliteType.Integer);
        var articleTitleParameter = insertArticle.Parameters.Add("$title", SqliteType.Text);
        var numberParameter = insertArticle.Parameters.Add("$number", SqliteType.Text);
        var typeParameter = insertArticle.Parameters.Add("$articleType", SqliteType.Text);
        var starsParameter = insertArticle.Parameters.Add("$stars", SqliteType.Integer);
        var sortOrderParameter = insertArticle.Parameters.Add("$sortOrder", SqliteType.Integer);
        var bodyParameter = insertArticle.Parameters.Add("$body", SqliteType.Text);
        var punishmentParameter = insertArticle.Parameters.Add("$punishment", SqliteType.Text);
        var articleCreatedUtcParameter = insertArticle.Parameters.Add("$createdUtc", SqliteType.Text);
        var articleUpdatedUtcParameter = insertArticle.Parameters.Add("$updatedUtc", SqliteType.Text);

        foreach (var document in payload.Documents)
        {
            documentTitleParameter.Value = document.Title;
            shortTitleParameter.Value = document.ShortTitle ?? string.Empty;
            documentCreatedUtcParameter.Value = now;
            documentUpdatedUtcParameter.Value = now;
            insertDocument.ExecuteNonQuery();
            var newDocumentId = Convert.ToInt64(getDocumentId.ExecuteScalar(), CultureInfo.InvariantCulture);

            foreach (var article in document.Articles)
            {
                var number = string.IsNullOrWhiteSpace(article.Number)
                    ? article.Title ?? string.Empty
                    : article.Number;
                articleDocumentIdParameter.Value = newDocumentId;
                articleTitleParameter.Value = article.Title ?? number;
                numberParameter.Value = number;
                typeParameter.Value = (object?)article.Type ?? DBNull.Value;
                starsParameter.Value = (object?)article.Stars ?? DBNull.Value;
                sortOrderParameter.Value = article.SortOrder;
                bodyParameter.Value = article.Body ?? string.Empty;
                punishmentParameter.Value = (object?)article.Punishment ?? DBNull.Value;
                articleCreatedUtcParameter.Value = now;
                articleUpdatedUtcParameter.Value = now;
                insertArticle.ExecuteNonQuery();
            }
        }

        transaction.Commit();
        return (payload.Documents.Count, articleCount);
    }

    private sealed record ExportHeader(string? Format, int SchemaVersion);

    private SqliteConnection OpenConnection()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }


}
