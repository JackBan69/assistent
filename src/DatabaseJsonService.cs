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

        var documentRows = new List<(long Id, string Title, string ShortTitle, string Link, bool IsBookmarked, bool UsesArticleType, bool UsesPenalties, bool UsesRating, bool UsesWeaponLicense, bool UsesDriverLicense, bool UsesHuntingLicense, bool UsesWaterTransportLicense, bool UsesAirTransportLicense, bool UsesAttorneyLicense)>();
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "SELECT Id, Title, ShortTitle, DocumentLink, IsBookmarked, UsesArticleType, UsesPenalties, UsesRating, UsesWeaponLicense, UsesDriverLicense, UsesHuntingLicense, UsesWaterTransportLicense, UsesAirTransportLicense, UsesAttorneyLicense FROM Documents ORDER BY SortOrder, Id;";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                documentRows.Add((
                    reader.GetInt64(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    reader.GetInt64(4) != 0,
                    reader.GetInt64(5) != 0,
                    reader.GetInt64(6) != 0,
                    reader.GetInt64(7) != 0,
                    reader.GetInt64(8) != 0,
                    reader.GetInt64(9) != 0,
                    reader.GetInt64(10) != 0,
                    reader.GetInt64(11) != 0,
                    reader.GetInt64(12) != 0,
                    reader.GetInt64(13) != 0));
            }
        }

        var articlesByDocumentId = documentRows.ToDictionary(
            document => document.Id,
            _ => new List<ContentRepository.DatabaseExportArticleNested>());
        var articlesById = new Dictionary<long, ContentRepository.DatabaseExportArticleNested>();
        var documentByArticleId = new Dictionary<long, long>();
        var articleRows = new List<(long DocumentId, long? ParentArticleId, ContentRepository.DatabaseExportArticleNested Article)>();
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                SELECT Id, DocumentId, ArticleNumber, ShortTitle, ArticleType, Stars, SortOrder,
                       Body, ArticleLink, Arrest, Fine, WeaponLicenseConfiscated,
                       DriverLicenseConfiscated, HuntingLicenseConfiscated,
                       WaterTransportLicenseConfiscated, AirTransportLicenseConfiscated,
                       AttorneyLicenseConfiscated, ParentArticleId
                FROM Articles
                ORDER BY DocumentId, SortOrder, Id;
                """;
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var documentId = reader.GetInt64(1);
                long? parentId = reader.IsDBNull(17) ? null : reader.GetInt64(17);
                var arrest = reader.IsDBNull(9) ? null : reader.GetString(9);
                var fine = reader.IsDBNull(10) ? null : reader.GetString(10);
                var article = new ContentRepository.DatabaseExportArticleNested(
                    reader.GetString(2),
                    ArticleTypeCatalog.GetOrderedTypes(reader.IsDBNull(4) ? null : reader.GetString(4)).ToList(),
                    reader.IsDBNull(5) ? null : reader.GetInt32(5),
                    reader.GetInt32(6),
                    reader.GetString(7))
                {
                    ShortTitle = reader.IsDBNull(3) || string.IsNullOrWhiteSpace(reader.GetString(3))
                        ? null
                        : reader.GetString(3),
                    Link = reader.GetString(8),
                    Arrest = string.IsNullOrWhiteSpace(arrest) ? null : arrest,
                    Fine = string.IsNullOrWhiteSpace(fine) ? null : fine,
                    WeaponLicenseConfiscated = reader.GetInt64(11) != 0,
                    DriverLicenseConfiscated = reader.GetInt64(12) != 0,
                    HuntingLicenseConfiscated = reader.GetInt64(13) != 0,
                    WaterTransportLicenseConfiscated = reader.GetInt64(14) != 0,
                    AirTransportLicenseConfiscated = reader.GetInt64(15) != 0,
                    AttorneyLicenseConfiscated = reader.GetInt64(16) != 0
                };
                var articleId = reader.GetInt64(0);
                articlesById.Add(articleId, article);
                documentByArticleId.Add(articleId, documentId);
                articleRows.Add((documentId, parentId, article));
            }
        }

        foreach (var row in articleRows)
        {
            if (row.ParentArticleId is long parentArticleId &&
                articlesById.TryGetValue(parentArticleId, out var parent) &&
                documentByArticleId[parentArticleId] == row.DocumentId)
            {
                parent.Children ??= [];
                parent.Children.Add(row.Article);
            }
            else
            {
                articlesByDocumentId[row.DocumentId].Add(row.Article);
            }
        }

        transaction.Commit();

        var documents = new List<ContentRepository.DatabaseExportDocumentNested>(documentRows.Count);
        foreach (var document in documentRows)
        {
            documents.Add(new ContentRepository.DatabaseExportDocumentNested(
                document.Title,
                document.ShortTitle,
                articlesByDocumentId[document.Id])
            {
                Link = document.Link,
                IsBookmarked = document.IsBookmarked,
                UsesArticleType = document.UsesArticleType,
                UsesPenalties = document.UsesPenalties,
                UsesRating = document.UsesRating,
                UsesWeaponLicense = document.UsesWeaponLicense,
                UsesDriverLicense = document.UsesDriverLicense,
                UsesHuntingLicense = document.UsesHuntingLicense,
                UsesWaterTransportLicense = document.UsesWaterTransportLicense,
                UsesAirTransportLicense = document.UsesAirTransportLicense,
                UsesAttorneyLicense = document.UsesAttorneyLicense
            });
        }

        var export = new ContentRepository.DatabaseExportPayloadNested(
            Format: "Assistent.DatabaseExport",
            SchemaVersion: 15,
            ExportedAtUtc: DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            Documents: documents);

        return JsonSerializer.Serialize(export, ExportJsonOptions);
    }

    public (int DocumentsCreated, int ArticlesCreated) ImportFromJson(string json)
    {
        var schemaVersion = ReadSchemaVersion(json);
        if (schemaVersion is 2 or 3 or 4 or 5 or 6 or 7 or 8 or 9 or 10 or 11 or 12 or 13 or 14 or 15)
        {
            return ImportNestedDocumentsFromJson(json, schemaVersion);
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
                INSERT INTO Documents (Title, ShortTitle, UsesArticleType, UsesPenalties, SortOrder, CreatedUtc, UpdatedUtc)
                VALUES (
                    $title,
                    $shortTitle,
                    0,
                    0,
                    COALESCE((SELECT MAX(SortOrder) + 1 FROM Documents), 0),
                    $createdUtc,
                    $updatedUtc);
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
                    DocumentId, ArticleNumber, ArticleType, Stars, SortOrder,
                    Body, CreatedUtc, UpdatedUtc)
                VALUES (
                    $documentId, $number, $articleType, $stars, $sortOrder,
                    $body, $createdUtc, $updatedUtc);
                """;
            var documentIdParameter = insertArticle.Parameters.Add("$documentId", SqliteType.Integer);
            var numberParameter = insertArticle.Parameters.Add("$number", SqliteType.Text);
            var typeParameter = insertArticle.Parameters.Add("$articleType", SqliteType.Text);
            var starsParameter = insertArticle.Parameters.Add("$stars", SqliteType.Integer);
            var sortOrderParameter = insertArticle.Parameters.Add("$sortOrder", SqliteType.Integer);
            var bodyParameter = insertArticle.Parameters.Add("$body", SqliteType.Text);
            var createdUtcParameter = insertArticle.Parameters.Add("$createdUtc", SqliteType.Text);
            var updatedUtcParameter = insertArticle.Parameters.Add("$updatedUtc", SqliteType.Text);

            foreach (var article in payload.Articles)
            {
                var number = article.Number ?? string.Empty;
                documentIdParameter.Value = newDocumentIds[article.DocumentId];
                numberParameter.Value = number;
                typeParameter.Value = (object?)ArticleTypeCatalog.Format(article.Type ?? []) ?? DBNull.Value;
                starsParameter.Value = (object?)article.Stars ?? DBNull.Value;
                sortOrderParameter.Value = article.SortOrder;
                bodyParameter.Value = article.Body ?? string.Empty;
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

    private (int DocumentsCreated, int ArticlesCreated) ImportNestedDocumentsFromJson(string json, int schemaVersion)
    {
        ContentRepository.DatabaseExportPayloadNested? payload;
        try
        {
            payload = JsonSerializer.Deserialize<ContentRepository.DatabaseExportPayloadNested>(json, ImportJsonOptions);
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

        if (payload.SchemaVersion != schemaVersion)
        {
            throw new InvalidDataException($"Версия формата JSON ({payload.SchemaVersion}) не поддерживается.");
        }

        if (payload.Documents is null)
        {
            throw new InvalidDataException("В JSON-файле отсутствует список документов.");
        }

        var articleCount = 0;
        int ValidateArticle(
            ContentRepository.DatabaseExportArticleNested? article,
            string documentTitle,
            int depth = 0)
        {
            if (article is null)
            {
                throw new InvalidDataException($"Список статей документа «{documentTitle}» содержит пустую запись.");
            }

            if (article.Stars is < 1 or > 5)
            {
                throw new InvalidDataException("Рейтинг статьи в JSON должен быть от 1 до 5.");
            }

            if (depth > 1)
            {
                throw new InvalidDataException("Подстатья не может содержать вложенные подстатьи.");
            }

            var count = 1;
            if (article.Children is not null)
            {
                foreach (var child in article.Children)
                {
                    count += ValidateArticle(child, documentTitle, depth + 1);
                }
            }

            return count;
        }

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
                articleCount += ValidateArticle(article, document.Title);
            }
        }

        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        var now = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);

        using var insertDocument = connection.CreateCommand();
        using var getDocumentId = connection.CreateCommand();
        using var insertArticle = connection.CreateCommand();
        using var getArticleId = connection.CreateCommand();

        insertDocument.Transaction = transaction;
        insertDocument.CommandText = """
            INSERT INTO Documents (Title, ShortTitle, DocumentLink, IsBookmarked, UsesArticleType, UsesPenalties, UsesRating, UsesWeaponLicense, UsesDriverLicense, UsesHuntingLicense, UsesWaterTransportLicense, UsesAirTransportLicense, UsesAttorneyLicense, SortOrder, CreatedUtc, UpdatedUtc)
            VALUES (
                $title,
                $shortTitle,
                $documentLink,
                $isBookmarked,
                $usesArticleType,
                $usesPenalties,
                $usesRating,
                $usesWeaponLicense,
                $usesDriverLicense,
                $usesHuntingLicense,
                $usesWaterTransportLicense,
                $usesAirTransportLicense,
                $usesAttorneyLicense,
                COALESCE((SELECT MAX(SortOrder) + 1 FROM Documents), 0),
                $createdUtc,
                $updatedUtc);
            """;
        var documentTitleParameter = insertDocument.Parameters.Add("$title", SqliteType.Text);
        var shortTitleParameter = insertDocument.Parameters.Add("$shortTitle", SqliteType.Text);
        var documentLinkParameter = insertDocument.Parameters.Add("$documentLink", SqliteType.Text);
        var documentBookmarkParameter = insertDocument.Parameters.Add("$isBookmarked", SqliteType.Integer);
        var documentUsesArticleTypeParameter = insertDocument.Parameters.Add("$usesArticleType", SqliteType.Integer);
        var documentUsesPenaltiesParameter = insertDocument.Parameters.Add("$usesPenalties", SqliteType.Integer);
        var documentUsesRatingParameter = insertDocument.Parameters.Add("$usesRating", SqliteType.Integer);
        var documentUsesWeaponLicenseParameter = insertDocument.Parameters.Add("$usesWeaponLicense", SqliteType.Integer);
        var documentUsesDriverLicenseParameter = insertDocument.Parameters.Add("$usesDriverLicense", SqliteType.Integer);
        var documentUsesHuntingLicenseParameter = insertDocument.Parameters.Add("$usesHuntingLicense", SqliteType.Integer);
        var documentUsesWaterTransportLicenseParameter = insertDocument.Parameters.Add("$usesWaterTransportLicense", SqliteType.Integer);
        var documentUsesAirTransportLicenseParameter = insertDocument.Parameters.Add("$usesAirTransportLicense", SqliteType.Integer);
        var documentUsesAttorneyLicenseParameter = insertDocument.Parameters.Add("$usesAttorneyLicense", SqliteType.Integer);
        var documentCreatedUtcParameter = insertDocument.Parameters.Add("$createdUtc", SqliteType.Text);
        var documentUpdatedUtcParameter = insertDocument.Parameters.Add("$updatedUtc", SqliteType.Text);

        getDocumentId.Transaction = transaction;
        getDocumentId.CommandText = "SELECT last_insert_rowid();";
        getArticleId.Transaction = transaction;
        getArticleId.CommandText = "SELECT last_insert_rowid();";

        insertArticle.Transaction = transaction;
        insertArticle.CommandText = """
            INSERT INTO Articles (
                DocumentId, ParentArticleId, ArticleNumber, ShortTitle, ArticleType, Stars, SortOrder,
                Body, ArticleLink, Arrest, Fine, WeaponLicenseConfiscated,
                DriverLicenseConfiscated, HuntingLicenseConfiscated,
                WaterTransportLicenseConfiscated, AirTransportLicenseConfiscated,
                AttorneyLicenseConfiscated, CreatedUtc, UpdatedUtc)
            VALUES (
                $documentId, $parentArticleId, $number, $shortTitle, $articleType, $stars, $sortOrder,
                $body, $articleLink, $arrest, $fine, $weaponLicenseConfiscated,
                $driverLicenseConfiscated, $huntingLicenseConfiscated,
                $waterTransportLicenseConfiscated, $airTransportLicenseConfiscated,
                $attorneyLicenseConfiscated, $createdUtc, $updatedUtc);
            """;
        var articleDocumentIdParameter = insertArticle.Parameters.Add("$documentId", SqliteType.Integer);
        var parentArticleIdParameter = insertArticle.Parameters.Add("$parentArticleId", SqliteType.Integer);
        var numberParameter = insertArticle.Parameters.Add("$number", SqliteType.Text);
        var articleShortTitleParameter = insertArticle.Parameters.Add("$shortTitle", SqliteType.Text);
        var typeParameter = insertArticle.Parameters.Add("$articleType", SqliteType.Text);
        var starsParameter = insertArticle.Parameters.Add("$stars", SqliteType.Integer);
        var sortOrderParameter = insertArticle.Parameters.Add("$sortOrder", SqliteType.Integer);
        var bodyParameter = insertArticle.Parameters.Add("$body", SqliteType.Text);
        var articleLinkParameter = insertArticle.Parameters.Add("$articleLink", SqliteType.Text);
        var arrestParameter = insertArticle.Parameters.Add("$arrest", SqliteType.Text);
        var fineParameter = insertArticle.Parameters.Add("$fine", SqliteType.Text);
        var weaponLicenseConfiscatedParameter = insertArticle.Parameters.Add("$weaponLicenseConfiscated", SqliteType.Integer);
        var driverLicenseConfiscatedParameter = insertArticle.Parameters.Add("$driverLicenseConfiscated", SqliteType.Integer);
        var huntingLicenseConfiscatedParameter = insertArticle.Parameters.Add("$huntingLicenseConfiscated", SqliteType.Integer);
        var waterTransportLicenseConfiscatedParameter = insertArticle.Parameters.Add("$waterTransportLicenseConfiscated", SqliteType.Integer);
        var airTransportLicenseConfiscatedParameter = insertArticle.Parameters.Add("$airTransportLicenseConfiscated", SqliteType.Integer);
        var attorneyLicenseConfiscatedParameter = insertArticle.Parameters.Add("$attorneyLicenseConfiscated", SqliteType.Integer);
        var articleCreatedUtcParameter = insertArticle.Parameters.Add("$createdUtc", SqliteType.Text);
        var articleUpdatedUtcParameter = insertArticle.Parameters.Add("$updatedUtc", SqliteType.Text);

        void InsertArticle(
            ContentRepository.DatabaseExportArticleNested article,
            long documentId,
            long? parentArticleId,
            string? inheritedArticleType = null)
        {
            articleDocumentIdParameter.Value = documentId;
            parentArticleIdParameter.Value = (object?)parentArticleId ?? DBNull.Value;
            numberParameter.Value = article.Number ?? string.Empty;
            articleShortTitleParameter.Value = article.ShortTitle ?? string.Empty;
            var effectiveArticleType = parentArticleId is null
                ? ArticleTypeCatalog.Format(article.Type ?? [])
                : ArticleTypeCatalog.Normalize(inheritedArticleType);
            typeParameter.Value = (object?)effectiveArticleType ?? DBNull.Value;
            starsParameter.Value = (object?)article.Stars ?? DBNull.Value;
            sortOrderParameter.Value = article.SortOrder;
            bodyParameter.Value = article.Body ?? string.Empty;
            articleLinkParameter.Value = article.Link ?? string.Empty;
            arrestParameter.Value = article.Arrest ?? string.Empty;
            fineParameter.Value = article.Fine ?? string.Empty;
            weaponLicenseConfiscatedParameter.Value = article.WeaponLicenseConfiscated ? 1 : 0;
            driverLicenseConfiscatedParameter.Value = article.DriverLicenseConfiscated ? 1 : 0;
            huntingLicenseConfiscatedParameter.Value = article.HuntingLicenseConfiscated ? 1 : 0;
            waterTransportLicenseConfiscatedParameter.Value = article.WaterTransportLicenseConfiscated ? 1 : 0;
            airTransportLicenseConfiscatedParameter.Value = article.AirTransportLicenseConfiscated ? 1 : 0;
            attorneyLicenseConfiscatedParameter.Value = article.AttorneyLicenseConfiscated ? 1 : 0;
            articleCreatedUtcParameter.Value = now;
            articleUpdatedUtcParameter.Value = now;
            insertArticle.ExecuteNonQuery();

            var insertedArticleId = Convert.ToInt64(getArticleId.ExecuteScalar(), CultureInfo.InvariantCulture);
            if (article.Children is not null)
            {
                foreach (var child in article.Children)
                {
                    InsertArticle(child, documentId, insertedArticleId, effectiveArticleType);
                }
            }
        }

        foreach (var document in payload.Documents)
        {
            documentTitleParameter.Value = document.Title;
            shortTitleParameter.Value = document.ShortTitle ?? string.Empty;
            documentLinkParameter.Value = document.Link ?? string.Empty;
            documentBookmarkParameter.Value = document.IsBookmarked ? 1 : 0;
            documentUsesArticleTypeParameter.Value = document.UsesArticleType ? 1 : 0;
            documentUsesPenaltiesParameter.Value = document.UsesPenalties ? 1 : 0;
            documentUsesRatingParameter.Value = document.UsesRating ? 1 : 0;
            var legacyUsesAllLicenseConfiscations = document.UsesLicenseConfiscations == true;
            documentUsesWeaponLicenseParameter.Value = document.UsesWeaponLicense || legacyUsesAllLicenseConfiscations ? 1 : 0;
            documentUsesDriverLicenseParameter.Value = document.UsesDriverLicense || legacyUsesAllLicenseConfiscations ? 1 : 0;
            documentUsesHuntingLicenseParameter.Value = document.UsesHuntingLicense || legacyUsesAllLicenseConfiscations ? 1 : 0;
            documentUsesWaterTransportLicenseParameter.Value = document.UsesWaterTransportLicense || legacyUsesAllLicenseConfiscations ? 1 : 0;
            documentUsesAirTransportLicenseParameter.Value = document.UsesAirTransportLicense || legacyUsesAllLicenseConfiscations ? 1 : 0;
            documentUsesAttorneyLicenseParameter.Value = document.UsesAttorneyLicense || legacyUsesAllLicenseConfiscations ? 1 : 0;
            documentCreatedUtcParameter.Value = now;
            documentUpdatedUtcParameter.Value = now;
            insertDocument.ExecuteNonQuery();
            var newDocumentId = Convert.ToInt64(getDocumentId.ExecuteScalar(), CultureInfo.InvariantCulture);

            foreach (var article in document.Articles)
            {
                InsertArticle(article, newDocumentId, parentArticleId: null);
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
