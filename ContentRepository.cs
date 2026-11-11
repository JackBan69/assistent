using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Assistent;

public sealed class ContentRepository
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

    public ContentRepository()
    {
        var dataDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Assistent");
        Directory.CreateDirectory(dataDirectory);

        var databasePath = Path.Combine(dataDirectory, "assistent.db");
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            ForeignKeys = true
        }.ToString();

        Initialize();
    }

    public ObservableCollection<ArticleNode> LoadTree()
    {
        using var connection = OpenConnection();
        var documents = new ObservableCollection<ArticleNode>();
        var documentsById = new Dictionary<long, ArticleNode>();

        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT Id, Title, ShortTitle FROM Documents ORDER BY Id;";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var id = reader.GetInt64(0);
                var document = new ArticleNode(
                    id,
                    documentId: null,
                    name: reader.GetString(1),
                    type: "Документ",
                    isExpanded: true,
                    shortName: reader.GetString(2));
                documents.Add(document);
                documentsById.Add(id, document);
            }
        }

        using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                SELECT Id, DocumentId, ArticleNumber, Title, ArticleType, Stars, Body, Punishment
                FROM Articles
                ORDER BY DocumentId, SortOrder, Id;
                """;
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var documentId = reader.GetInt64(1);
                if (!documentsById.TryGetValue(documentId, out var document))
                {
                    continue;
                }

                var articleNumber = reader.GetString(2);
                if (string.IsNullOrWhiteSpace(articleNumber))
                {
                    articleNumber = reader.GetString(3);
                }

                document.Children.Add(new ArticleNode(
                    reader.GetInt64(0),
                    documentId,
                    string.IsNullOrWhiteSpace(articleNumber) ? "Новая статья" : articleNumber,
                    "Статья",
                    body: reader.GetString(6),
                    articleNumber: articleNumber,
                    articleType: reader.IsDBNull(4) ? null : reader.GetString(4),
                    stars: reader.IsDBNull(5) ? null : reader.GetInt32(5),
                    punishment: reader.IsDBNull(7) ? string.Empty : reader.GetString(7),
                    documentShortName: string.IsNullOrWhiteSpace(document.ShortName)
                        ? document.Name
                        : document.ShortName));
            }
        }

        return documents;
    }

    public AppSettings LoadSettings()
    {
        using var connection = OpenConnection();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                SELECT AlwaysOnTop, ClickThrough, Opacity, EditMode
                FROM AppSettings
                WHERE Id = 1;
                """;
            using var reader = command.ExecuteReader();
            if (reader.Read())
            {
                return new AppSettings(
                    AlwaysOnTop: reader.GetInt64(0) != 0,
                    ClickThrough: reader.GetInt64(1) != 0,
                    Opacity: Math.Clamp(reader.GetDouble(2), 0.35, 1.0),
                    EditMode: reader.GetInt64(3) != 0);
            }
        }

        SaveSettings(AppSettings.Default);
        return AppSettings.Default;
    }

    public IReadOnlyList<QuickCopyButtonData> LoadQuickCopyButtons()
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT QuickCopyButtons.Id, QuickCopyButtons.SortOrder, QuickCopyButtonArticles.ArticleId
            FROM QuickCopyButtons
            LEFT JOIN QuickCopyButtonArticles ON QuickCopyButtonArticles.ButtonId = QuickCopyButtons.Id
            ORDER BY QuickCopyButtons.SortOrder, QuickCopyButtons.Id,
                     QuickCopyButtonArticles.SortOrder, QuickCopyButtonArticles.ArticleId;
            """;

        using var reader = command.ExecuteReader();
        var buttons = new List<QuickCopyButtonData>();
        var articleIdsByButton = new Dictionary<long, List<long>>();
        while (reader.Read())
        {
            var buttonId = reader.GetInt64(0);
            if (!articleIdsByButton.TryGetValue(buttonId, out var articleIds))
            {
                articleIds = [];
                articleIdsByButton.Add(buttonId, articleIds);
                buttons.Add(new QuickCopyButtonData(buttonId, reader.GetInt32(1), articleIds));
            }

            if (!reader.IsDBNull(2))
            {
                articleIds.Add(reader.GetInt64(2));
            }
        }

        return buttons;
    }

    public string ExportToJson()
    {
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();

        var documents = new List<DatabaseExportDocument>();
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "SELECT Id, Title, ShortTitle, CreatedUtc, UpdatedUtc FROM Documents ORDER BY Id;";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                documents.Add(new DatabaseExportDocument(
                    reader.GetInt64(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    reader.GetString(4)));
            }
        }

        var articles = new List<DatabaseExportArticle>();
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
                articles.Add(new DatabaseExportArticle(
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

        var export = new DatabaseExportPayload(
            Format: "Assistent.DatabaseExport",
            SchemaVersion: 1,
            ExportedAtUtc: DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            Documents: documents,
            Articles: articles);

        return JsonSerializer.Serialize(export, ExportJsonOptions);
    }

    public (int DocumentsCreated, int ArticlesCreated) ImportFromJson(string json)
    {
        DatabaseExportPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<DatabaseExportPayload>(json, ImportJsonOptions);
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

    public long AddQuickCopyButton()
    {
        using var connection = OpenConnection();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = """
            INSERT INTO QuickCopyButtons (SortOrder)
            VALUES (COALESCE((SELECT MAX(SortOrder) + 1 FROM QuickCopyButtons), 0));
            """;
            command.ExecuteNonQuery();
        }

        using var idCommand = connection.CreateCommand();
        idCommand.CommandText = "SELECT last_insert_rowid();";
        return Convert.ToInt64(idCommand.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    public void SaveQuickCopyButtonArticles(long buttonId, IEnumerable<long> articleIds)
    {
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();

        using (var clear = connection.CreateCommand())
        {
            clear.Transaction = transaction;
            clear.CommandText = "DELETE FROM QuickCopyButtonArticles WHERE ButtonId = $buttonId;";
            clear.Parameters.AddWithValue("$buttonId", buttonId);
            clear.ExecuteNonQuery();
        }

        using (var insert = connection.CreateCommand())
        {
            insert.Transaction = transaction;
            insert.CommandText = "INSERT INTO QuickCopyButtonArticles (ButtonId, ArticleId, SortOrder) VALUES ($buttonId, $articleId, $sortOrder);";
            var buttonIdParameter = insert.Parameters.Add("$buttonId", SqliteType.Integer);
            var articleIdParameter = insert.Parameters.Add("$articleId", SqliteType.Integer);
            var sortOrderParameter = insert.Parameters.Add("$sortOrder", SqliteType.Integer);
            buttonIdParameter.Value = buttonId;

            var sortOrder = 0;
            foreach (var articleId in articleIds.Distinct())
            {
                articleIdParameter.Value = articleId;
                sortOrderParameter.Value = sortOrder++;
                insert.ExecuteNonQuery();
            }
        }

        transaction.Commit();
    }

    public void DeleteQuickCopyButton(long buttonId)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM QuickCopyButtons WHERE Id = $buttonId;";
        command.Parameters.AddWithValue("$buttonId", buttonId);
        command.ExecuteNonQuery();
    }

    public void SaveSettings(AppSettings settings)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO AppSettings (Id, AlwaysOnTop, ClickThrough, Opacity, EditMode)
            VALUES (1, $alwaysOnTop, $clickThrough, $opacity, $editMode)
            ON CONFLICT(Id) DO UPDATE SET
                AlwaysOnTop = excluded.AlwaysOnTop,
                ClickThrough = excluded.ClickThrough,
                Opacity = excluded.Opacity,
                EditMode = excluded.EditMode;
            """;
        command.Parameters.AddWithValue("$alwaysOnTop", settings.AlwaysOnTop ? 1 : 0);
        command.Parameters.AddWithValue("$clickThrough", settings.ClickThrough ? 1 : 0);
        command.Parameters.AddWithValue("$opacity", Math.Clamp(settings.Opacity, 0.35, 1.0));
        command.Parameters.AddWithValue("$editMode", settings.EditMode ? 1 : 0);
        command.ExecuteNonQuery();
    }

    public ArticleNode AddDocument()
    {
        const string title = "Новый документ";
        var now = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO Documents (Title, ShortTitle, CreatedUtc, UpdatedUtc)
            VALUES ($title, '', $now, $now);
            """;
        command.Parameters.AddWithValue("$title", title);
        command.Parameters.AddWithValue("$now", now);
        command.ExecuteNonQuery();

        using var idCommand = connection.CreateCommand();
        idCommand.CommandText = "SELECT last_insert_rowid();";
        var id = Convert.ToInt64(idCommand.ExecuteScalar(), CultureInfo.InvariantCulture);
        return new ArticleNode(id, null, title, "Документ", isExpanded: true);
    }

    public ArticleNode AddArticle(long documentId)
    {
        const string title = "Новая статья";
        var now = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO Articles (DocumentId, Title, ArticleNumber, Body, SortOrder, CreatedUtc, UpdatedUtc)
            VALUES (
                $documentId,
                $title,
                '',
                '',
                COALESCE((SELECT MAX(SortOrder) + 1 FROM Articles WHERE DocumentId = $documentId), 0),
                $now,
                $now);
            """;
        command.Parameters.AddWithValue("$documentId", documentId);
        command.Parameters.AddWithValue("$title", title);
        command.Parameters.AddWithValue("$now", now);
        command.ExecuteNonQuery();

        using var idCommand = connection.CreateCommand();
        idCommand.CommandText = "SELECT last_insert_rowid();";
        var id = Convert.ToInt64(idCommand.ExecuteScalar(), CultureInfo.InvariantCulture);
        return new ArticleNode(id, documentId, title, "Статья");
    }

    public bool MoveArticle(long documentId, long articleId, int offset)
    {
        if (offset is not (-1 or 1))
        {
            throw new ArgumentOutOfRangeException(nameof(offset), "Смещение должно быть -1 или 1.");
        }

        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        var articleIds = new List<long>();

        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                SELECT Id
                FROM Articles
                WHERE DocumentId = $documentId
                ORDER BY SortOrder, Id;
                """;
            command.Parameters.AddWithValue("$documentId", documentId);
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                articleIds.Add(reader.GetInt64(0));
            }
        }

        var currentIndex = articleIds.IndexOf(articleId);
        var targetIndex = currentIndex + offset;
        if (currentIndex < 0 || targetIndex < 0 || targetIndex >= articleIds.Count)
        {
            return false;
        }

        (articleIds[currentIndex], articleIds[targetIndex]) =
            (articleIds[targetIndex], articleIds[currentIndex]);

        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "UPDATE Articles SET SortOrder = $sortOrder WHERE Id = $id AND DocumentId = $documentId;";
            var orderParameter = command.Parameters.Add("$sortOrder", SqliteType.Integer);
            var idParameter = command.Parameters.Add("$id", SqliteType.Integer);
            var documentParameter = command.Parameters.Add("$documentId", SqliteType.Integer);
            documentParameter.Value = documentId;

            for (var index = 0; index < articleIds.Count; index++)
            {
                orderParameter.Value = index;
                idParameter.Value = articleIds[index];
                command.ExecuteNonQuery();
            }
        }

        transaction.Commit();
        return true;
    }

    public void Save(
        ArticleNode node,
        string title,
        string body,
        string? articleType = null,
        int? stars = null,
        string? punishment = null,
        string? shortTitle = null)
    {
        var now = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();

        if (node.DocumentId is long documentId)
        {
            command.CommandText = """
                UPDATE Articles
                SET Title = $title,
                    ArticleNumber = $title,
                    ArticleType = $articleType,
                    Stars = $stars,
                    Body = $body,
                    Punishment = $punishment,
                    UpdatedUtc = $now
                WHERE Id = $id AND DocumentId = $documentId;
                """;
            command.Parameters.AddWithValue("$documentId", documentId);
            command.Parameters.AddWithValue("$articleType", (object?)articleType ?? DBNull.Value);
            command.Parameters.AddWithValue("$stars", (object?)stars ?? DBNull.Value);
            command.Parameters.AddWithValue("$punishment", string.IsNullOrWhiteSpace(punishment)
                ? DBNull.Value
                : punishment);
            command.Parameters.AddWithValue("$body", body);
        }
        else
        {
            command.CommandText = """
                UPDATE Documents
                SET Title = $title, ShortTitle = $shortTitle, UpdatedUtc = $now
                WHERE Id = $id;
                """;
            command.Parameters.AddWithValue("$shortTitle", string.IsNullOrWhiteSpace(shortTitle)
                ? string.Empty
                : shortTitle.Trim());
        }

        command.Parameters.AddWithValue("$id", node.Id);
        command.Parameters.AddWithValue("$title", title);
        command.Parameters.AddWithValue("$now", now);

        if (command.ExecuteNonQuery() != 1)
        {
            throw new InvalidOperationException("Запись не найдена в базе данных.");
        }
    }

    public void Delete(ArticleNode node)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();

        if (node.DocumentId is long documentId)
        {
            command.CommandText = "DELETE FROM Articles WHERE Id = $id AND DocumentId = $documentId;";
            command.Parameters.AddWithValue("$documentId", documentId);
        }
        else
        {
            command.CommandText = "DELETE FROM Documents WHERE Id = $id;";
        }

        command.Parameters.AddWithValue("$id", node.Id);
        if (command.ExecuteNonQuery() != 1)
        {
            throw new InvalidOperationException("Запись не найдена в базе данных.");
        }
    }

    private void Initialize()
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS Documents (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Title TEXT NOT NULL,
                ShortTitle TEXT NOT NULL DEFAULT '',
                CreatedUtc TEXT NOT NULL,
                UpdatedUtc TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS Articles (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                DocumentId INTEGER NOT NULL,
                Title TEXT NOT NULL DEFAULT '',
                ArticleNumber TEXT NOT NULL DEFAULT '',
                ArticleType TEXT NULL,
                Stars INTEGER NULL CHECK (Stars >= 1 AND Stars <= 5),
                SortOrder INTEGER NOT NULL DEFAULT 0,
                Body TEXT NOT NULL DEFAULT '',
                Punishment TEXT NULL,
                CreatedUtc TEXT NOT NULL,
                UpdatedUtc TEXT NOT NULL,
                FOREIGN KEY (DocumentId) REFERENCES Documents(Id) ON DELETE CASCADE
            );

            CREATE INDEX IF NOT EXISTS IX_Articles_DocumentId ON Articles(DocumentId);

            CREATE TABLE IF NOT EXISTS QuickCopyButtons (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                SortOrder INTEGER NOT NULL DEFAULT 0
            );

            CREATE TABLE IF NOT EXISTS QuickCopyButtonArticles (
                ButtonId INTEGER NOT NULL,
                ArticleId INTEGER NOT NULL,
                SortOrder INTEGER NOT NULL DEFAULT 0,
                PRIMARY KEY (ButtonId, ArticleId),
                FOREIGN KEY (ButtonId) REFERENCES QuickCopyButtons(Id) ON DELETE CASCADE,
                FOREIGN KEY (ArticleId) REFERENCES Articles(Id) ON DELETE CASCADE
            );

            CREATE INDEX IF NOT EXISTS IX_QuickCopyButtonArticles_ArticleId ON QuickCopyButtonArticles(ArticleId);

            CREATE TABLE IF NOT EXISTS AppSettings (
                Id INTEGER PRIMARY KEY CHECK (Id = 1),
                AlwaysOnTop INTEGER NOT NULL DEFAULT 1,
                ClickThrough INTEGER NOT NULL DEFAULT 0,
                Opacity REAL NOT NULL DEFAULT 0.94,
                EditMode INTEGER NOT NULL DEFAULT 0
            );
            """;
        command.ExecuteNonQuery();

        EnsureDocumentColumn(connection, "ShortTitle", "TEXT NOT NULL DEFAULT ''");

        if (EnsureArticleColumn(connection, "ArticleNumber", "TEXT NOT NULL DEFAULT ''"))
        {
            using var migrateNumbers = connection.CreateCommand();
            migrateNumbers.CommandText = "UPDATE Articles SET ArticleNumber = Title WHERE ArticleNumber = '';";
            migrateNumbers.ExecuteNonQuery();
        }

        EnsureArticleColumn(connection, "ArticleType", "TEXT NULL");
        EnsureArticleColumn(connection, "Stars", "INTEGER NULL CHECK (Stars >= 1 AND Stars <= 5)");
        EnsureArticleColumn(connection, "Punishment", "TEXT NULL");
        if (EnsureArticleColumn(connection, "SortOrder", "INTEGER NOT NULL DEFAULT 0"))
        {
            using var migrateOrder = connection.CreateCommand();
            migrateOrder.CommandText = """
                UPDATE Articles
                SET SortOrder = (
                    SELECT COUNT(*)
                    FROM Articles AS earlier
                    WHERE earlier.DocumentId = Articles.DocumentId
                      AND earlier.Id < Articles.Id);
                """;
            migrateOrder.ExecuteNonQuery();
        }

        MigrateLegacyQuickCopyArticles(connection);
    }

    private static void MigrateLegacyQuickCopyArticles(SqliteConnection connection)
    {
        using (var check = connection.CreateCommand())
        {
            check.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = 'QuickCopyArticles';";
            if (check.ExecuteScalar() is null)
            {
                return;
            }
        }

        var legacyArticleIds = new List<long>();
        using (var read = connection.CreateCommand())
        {
            read.CommandText = "SELECT ArticleId FROM QuickCopyArticles ORDER BY ArticleId;";
            using var reader = read.ExecuteReader();
            while (reader.Read())
            {
                legacyArticleIds.Add(reader.GetInt64(0));
            }
        }

        using var transaction = connection.BeginTransaction();
        var nextSortOrder = 0;
        using (var sort = connection.CreateCommand())
        {
            sort.Transaction = transaction;
            sort.CommandText = "SELECT COALESCE(MAX(SortOrder) + 1, 0) FROM QuickCopyButtons;";
            nextSortOrder = Convert.ToInt32(sort.ExecuteScalar(), CultureInfo.InvariantCulture);
        }

        foreach (var articleId in legacyArticleIds)
        {
            using var addButton = connection.CreateCommand();
            addButton.Transaction = transaction;
            addButton.CommandText = "INSERT INTO QuickCopyButtons (SortOrder) VALUES ($sortOrder);";
            addButton.Parameters.AddWithValue("$sortOrder", nextSortOrder++);
            addButton.ExecuteNonQuery();

            using var getButtonId = connection.CreateCommand();
            getButtonId.Transaction = transaction;
            getButtonId.CommandText = "SELECT last_insert_rowid();";
            var buttonId = Convert.ToInt64(getButtonId.ExecuteScalar(), CultureInfo.InvariantCulture);

            using var addArticle = connection.CreateCommand();
            addArticle.Transaction = transaction;
            addArticle.CommandText = "INSERT INTO QuickCopyButtonArticles (ButtonId, ArticleId, SortOrder) VALUES ($buttonId, $articleId, 0);";
            addArticle.Parameters.AddWithValue("$buttonId", buttonId);
            addArticle.Parameters.AddWithValue("$articleId", articleId);
            addArticle.ExecuteNonQuery();
        }

        using (var dropLegacy = connection.CreateCommand())
        {
            dropLegacy.Transaction = transaction;
            dropLegacy.CommandText = "DROP TABLE QuickCopyArticles;";
            dropLegacy.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    private static bool EnsureDocumentColumn(SqliteConnection connection, string columnName, string definition)
    {
        using (var check = connection.CreateCommand())
        {
            check.CommandText = "PRAGMA table_info(Documents);";
            using var reader = check.ExecuteReader();
            while (reader.Read())
            {
                if (string.Equals(reader.GetString(1), columnName, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }
        }

        using var alter = connection.CreateCommand();
        alter.CommandText = $"ALTER TABLE Documents ADD COLUMN {columnName} {definition};";
        alter.ExecuteNonQuery();
        return true;
    }

    private static bool EnsureArticleColumn(SqliteConnection connection, string columnName, string definition)
    {
        using (var check = connection.CreateCommand())
        {
            check.CommandText = "PRAGMA table_info(Articles);";
            using var reader = check.ExecuteReader();
            while (reader.Read())
            {
                if (string.Equals(reader.GetString(1), columnName, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }
        }

        using var alter = connection.CreateCommand();
        alter.CommandText = $"ALTER TABLE Articles ADD COLUMN {columnName} {definition};";
        alter.ExecuteNonQuery();
        return true;
    }

    private SqliteConnection OpenConnection()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }

    public sealed record DatabaseExportPayload(
        string Format,
        int SchemaVersion,
        string ExportedAtUtc,
        IReadOnlyList<DatabaseExportDocument> Documents,
        IReadOnlyList<DatabaseExportArticle> Articles);

    public sealed record DatabaseExportDocument(
        long Id,
        string Title,
        string ShortTitle,
        string CreatedUtc,
        string UpdatedUtc);

    public sealed record DatabaseExportArticle(
        long Id,
        long DocumentId,
        string Title,
        string Number,
        string? Type,
        int? Stars,
        int SortOrder,
        string Body,
        string? Punishment,
        string CreatedUtc,
        string UpdatedUtc);

}
