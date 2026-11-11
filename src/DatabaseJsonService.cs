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

        var documents = new List<ContentRepository.DatabaseExportDocument>();
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "SELECT Id, Title, ShortTitle, CreatedUtc, UpdatedUtc FROM Documents ORDER BY Id;";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                documents.Add(new ContentRepository.DatabaseExportDocument(
                    reader.GetInt64(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    reader.GetString(4)));
            }
        }

        var articles = new List<ContentRepository.DatabaseExportArticle>();
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                SELECT Id, DocumentId, Title, ArticleNumber, ArticleType, Stars, SortOrder,
                       Body, Punishment, CreatedUtc, UpdatedUtc
                FROM Articles
                ORDER BY DocumentId, SortOrder, Id;
                """;
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                articles.Add(new ContentRepository.DatabaseExportArticle(
                    reader.GetInt64(0),
                    reader.GetInt64(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    reader.IsDBNull(4) ? null : reader.GetString(4),
                    reader.IsDBNull(5) ? null : reader.GetInt32(5),
                    reader.GetInt32(6),
                    reader.GetString(7),
                    reader.IsDBNull(8) ? null : reader.GetString(8),
                    reader.GetString(9),
                    reader.GetString(10)));
            }
        }

        transaction.Commit();

        var export = new ContentRepository.DatabaseExportPayload(
            Format: "Assistent.DatabaseExport",
            SchemaVersion: 1,
            ExportedAtUtc: DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            Documents: documents,
            Articles: articles);

        return JsonSerializer.Serialize(export, ExportJsonOptions);
    }

    public (int DocumentsCreated, int ArticlesCreated) ImportFromJson(string json)
    {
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
                createdUtcParameter.Value = string.IsNullOrWhiteSpace(document.CreatedUtc) ? now : document.CreatedUtc;
                updatedUtcParameter.Value = string.IsNullOrWhiteSpace(document.UpdatedUtc) ? now : document.UpdatedUtc;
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
                createdUtcParameter.Value = string.IsNullOrWhiteSpace(article.CreatedUtc) ? now : article.CreatedUtc;
                updatedUtcParameter.Value = string.IsNullOrWhiteSpace(article.UpdatedUtc) ? now : article.UpdatedUtc;
                insertArticle.ExecuteNonQuery();
            }
        }

        transaction.Commit();
        return (payload.Documents.Count, payload.Articles.Count);
    }

    private SqliteConnection OpenConnection()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }


}
