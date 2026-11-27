using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using Microsoft.Data.Sqlite;

namespace Assistent;

public sealed partial class ContentRepository
{
    private readonly string _connectionString;
    private readonly DatabaseJsonService _jsonService;

    public ContentRepository()
    {
        var executableDirectory = AppContext.BaseDirectory;
        var isPortable = File.Exists(Path.Combine(executableDirectory, "portable.mode"));
        var dataDirectory = isPortable
            ? Path.Combine(executableDirectory, "data")
            : Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Assistent");
        Directory.CreateDirectory(dataDirectory);

        var databasePath = Path.Combine(dataDirectory, "assistent.db");
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            ForeignKeys = true
        }.ToString();

        new DatabaseSchemaManager(_connectionString).Initialize();
        _jsonService = new DatabaseJsonService(_connectionString);
    }

    public ObservableCollection<ArticleNode> LoadTree()
    {
        using var connection = OpenConnection();
        var documents = new ObservableCollection<ArticleNode>();
        var documentsById = new Dictionary<long, ArticleNode>();
        var articlesById = new Dictionary<long, ArticleNode>();
        var articleParents = new List<(long DocumentId, long? ParentArticleId, ArticleNode Node)>();

        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT Id, Title, ShortTitle, DocumentLink, IsBookmarked, UsesArticleType, UsesPenalties, UsesRating, UsesWeaponLicense, UsesDriverLicense, UsesHuntingLicense, UsesWaterTransportLicense, UsesAirTransportLicense, UsesAttorneyLicense FROM Documents ORDER BY SortOrder, Id;";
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
                    shortName: reader.GetString(2),
                    documentLink: reader.GetString(3),
                    isBookmarked: reader.GetInt64(4) != 0,
                    usesArticleType: reader.GetInt64(5) != 0,
                    usesPenalties: reader.GetInt64(6) != 0,
                    usesRating: reader.GetInt64(7) != 0,
                    usesWeaponLicense: reader.GetInt64(8) != 0,
                    usesDriverLicense: reader.GetInt64(9) != 0,
                    usesHuntingLicense: reader.GetInt64(10) != 0,
                    usesWaterTransportLicense: reader.GetInt64(11) != 0,
                    usesAirTransportLicense: reader.GetInt64(12) != 0,
                    usesAttorneyLicense: reader.GetInt64(13) != 0);
                documents.Add(document);
                documentsById.Add(id, document);
            }
        }

        using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                SELECT Id, DocumentId, ArticleNumber, ShortTitle, ArticleType, Stars, Body,
                       ArticleLink, Arrest, Fine, WeaponLicenseConfiscated,
                       DriverLicenseConfiscated, HuntingLicenseConfiscated,
                       WaterTransportLicenseConfiscated, AirTransportLicenseConfiscated,
                       AttorneyLicenseConfiscated, ParentArticleId
                FROM Articles
                ORDER BY DocumentId, ParentArticleId, SortOrder, Id;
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
                long? parentArticleId = reader.IsDBNull(16) ? null : reader.GetInt64(16);
                var article = new ArticleNode(
                    reader.GetInt64(0),
                    documentId,
                    string.IsNullOrWhiteSpace(articleNumber)
                        ? (parentArticleId is null ? "Новая статья" : "Новая подстатья")
                        : articleNumber,
                    parentArticleId is null ? "Статья" : "Подстатья",
                    body: reader.GetString(6),
                    articleNumber: articleNumber,
                    articleShortTitle: reader.GetString(3),
                    articleType: reader.IsDBNull(4) ? null : reader.GetString(4),
                    stars: reader.IsDBNull(5) ? null : reader.GetInt32(5),
                    documentShortName: string.IsNullOrWhiteSpace(document.ShortName)
                        ? document.Name
                        : document.ShortName,
                    articleLink: reader.GetString(7),
                    arrest: reader.IsDBNull(8) ? string.Empty : reader.GetString(8),
                    fine: reader.IsDBNull(9) ? string.Empty : reader.GetString(9),
                    usesArticleType: document.UsesArticleType,
                    usesPenalties: document.UsesPenalties,
                    usesRating: document.UsesRating,
                    usesWeaponLicense: document.UsesWeaponLicense,
                    usesDriverLicense: document.UsesDriverLicense,
                    usesHuntingLicense: document.UsesHuntingLicense,
                    usesWaterTransportLicense: document.UsesWaterTransportLicense,
                    usesAirTransportLicense: document.UsesAirTransportLicense,
                    usesAttorneyLicense: document.UsesAttorneyLicense,
                    weaponLicenseConfiscated: reader.GetInt64(10) != 0,
                    driverLicenseConfiscated: reader.GetInt64(11) != 0,
                    huntingLicenseConfiscated: reader.GetInt64(12) != 0,
                    waterTransportLicenseConfiscated: reader.GetInt64(13) != 0,
                    airTransportLicenseConfiscated: reader.GetInt64(14) != 0,
                    attorneyLicenseConfiscated: reader.GetInt64(15) != 0,
                    parentArticleId: parentArticleId);
                articlesById.Add(article.Id, article);
                articleParents.Add((documentId, parentArticleId, article));
            }
        }

        foreach (var article in articleParents)
        {
            if (article.ParentArticleId is long parentId &&
                articlesById.TryGetValue(parentId, out var parent) &&
                parent.DocumentId == article.DocumentId &&
                !ReferenceEquals(parent, article.Node))
            {
                article.Node.ParentArticleNumber = parent.ArticleNumber;
                parent.Children.Add(article.Node);
                parent.IsExpanded = true;
            }
            else if (documentsById.TryGetValue(article.DocumentId, out var document))
            {
                document.Children.Add(article.Node);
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
                SELECT AlwaysOnTop, Opacity, EditMode, WindowWidth, WindowHeight,
                       WindowLeft, WindowTop, TopmostHotkey, MinimizeRestoreHotkey
                FROM AppSettings
                WHERE Id = 1;
                """;
            using var reader = command.ExecuteReader();
            if (reader.Read())
            {
                return new AppSettings(
                    AlwaysOnTop: reader.GetInt64(0) != 0,
                    Opacity: Math.Clamp(reader.GetDouble(1), 0.5, 1.0),
                    EditMode: reader.GetInt64(2) != 0,
                    WindowWidth: NormalizeWindowDimension(reader.GetDouble(3), 520, AppSettings.Default.WindowWidth),
                    WindowHeight: NormalizeWindowDimension(reader.GetDouble(4), 340, AppSettings.Default.WindowHeight),
                    WindowLeft: ReadWindowCoordinate(reader, 5),
                    WindowTop: ReadWindowCoordinate(reader, 6),
                    TopmostHotkey: reader.GetString(7),
                    MinimizeRestoreHotkey: reader.GetString(8));
            }
        }

        SaveSettings(AppSettings.Default);
        return AppSettings.Default;
    }

    private static double NormalizeWindowDimension(double value, double minimum, double fallback) =>
        double.IsFinite(value) && value >= minimum ? value : fallback;

    private static double? ReadWindowCoordinate(SqliteDataReader reader, int ordinal)
    {
        if (reader.IsDBNull(ordinal))
        {
            return null;
        }

        var value = reader.GetDouble(ordinal);
        return double.IsFinite(value) ? value : null;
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

    public string ExportToJson() => _jsonService.ExportToJson();

    public (int DocumentsCreated, int ArticlesCreated) ImportFromJson(string json) =>
        _jsonService.ImportFromJson(json);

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

    public bool MoveQuickCopyButton(long buttonId, int offset)
    {
        if (offset is not (-1 or 1))
        {
            throw new ArgumentOutOfRangeException(nameof(offset), "Смещение должно быть -1 или 1.");
        }

        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        var buttonIds = new List<long>();

        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "SELECT Id FROM QuickCopyButtons ORDER BY SortOrder, Id;";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                buttonIds.Add(reader.GetInt64(0));
            }
        }

        var currentIndex = buttonIds.IndexOf(buttonId);
        var targetIndex = currentIndex + offset;
        if (currentIndex < 0 || targetIndex < 0 || targetIndex >= buttonIds.Count)
        {
            return false;
        }

        (buttonIds[currentIndex], buttonIds[targetIndex]) =
            (buttonIds[targetIndex], buttonIds[currentIndex]);

        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "UPDATE QuickCopyButtons SET SortOrder = $sortOrder WHERE Id = $id;";
            var orderParameter = command.Parameters.Add("$sortOrder", SqliteType.Integer);
            var idParameter = command.Parameters.Add("$id", SqliteType.Integer);

            for (var index = 0; index < buttonIds.Count; index++)
            {
                orderParameter.Value = index;
                idParameter.Value = buttonIds[index];
                command.ExecuteNonQuery();
            }
        }

        transaction.Commit();
        return true;
    }

    public void SaveSettings(AppSettings settings)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO AppSettings (
                Id, AlwaysOnTop, Opacity, EditMode, WindowWidth, WindowHeight, WindowLeft, WindowTop,
                TopmostHotkey, MinimizeRestoreHotkey)
            VALUES (
                1, $alwaysOnTop, $opacity, $editMode, $windowWidth, $windowHeight, $windowLeft, $windowTop,
                $topmostHotkey, $minimizeRestoreHotkey)
            ON CONFLICT(Id) DO UPDATE SET
                AlwaysOnTop = excluded.AlwaysOnTop,
                Opacity = excluded.Opacity,
                EditMode = excluded.EditMode,
                WindowWidth = excluded.WindowWidth,
                WindowHeight = excluded.WindowHeight,
                WindowLeft = excluded.WindowLeft,
                WindowTop = excluded.WindowTop,
                TopmostHotkey = excluded.TopmostHotkey,
                MinimizeRestoreHotkey = excluded.MinimizeRestoreHotkey;
            """;
        command.Parameters.AddWithValue("$alwaysOnTop", settings.AlwaysOnTop ? 1 : 0);
        command.Parameters.AddWithValue("$opacity", Math.Clamp(settings.Opacity, 0.5, 1.0));
        command.Parameters.AddWithValue("$editMode", settings.EditMode ? 1 : 0);
        command.Parameters.AddWithValue("$windowWidth", NormalizeWindowDimension(settings.WindowWidth, 520, AppSettings.Default.WindowWidth));
        command.Parameters.AddWithValue("$windowHeight", NormalizeWindowDimension(settings.WindowHeight, 340, AppSettings.Default.WindowHeight));
        command.Parameters.AddWithValue("$windowLeft", settings.WindowLeft is double left && double.IsFinite(left)
            ? (object)left
            : DBNull.Value);
        command.Parameters.AddWithValue("$windowTop", settings.WindowTop is double top && double.IsFinite(top)
            ? (object)top
            : DBNull.Value);
        command.Parameters.AddWithValue("$topmostHotkey", settings.TopmostHotkey);
        command.Parameters.AddWithValue("$minimizeRestoreHotkey", settings.MinimizeRestoreHotkey);
        command.ExecuteNonQuery();
    }

    public ArticleNode AddDocument()
    {
        const string title = "Новый документ";
        var now = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO Documents (Title, ShortTitle, UsesArticleType, UsesPenalties, UsesWeaponLicense, UsesDriverLicense, UsesHuntingLicense, UsesWaterTransportLicense, UsesAirTransportLicense, UsesAttorneyLicense, SortOrder, CreatedUtc, UpdatedUtc)
            VALUES (
                $title,
                '',
                0,
                0,
                0,
                0,
                0,
                0,
                0,
                0,
                COALESCE((SELECT MAX(SortOrder) + 1 FROM Documents), 0),
                $now,
                $now);
            """;
        command.Parameters.AddWithValue("$title", title);
        command.Parameters.AddWithValue("$now", now);
        command.ExecuteNonQuery();

        using var idCommand = connection.CreateCommand();
        idCommand.CommandText = "SELECT last_insert_rowid();";
        var id = Convert.ToInt64(idCommand.ExecuteScalar(), CultureInfo.InvariantCulture);
        return new ArticleNode(id, null, title, "Документ", isExpanded: true);
    }

    public ArticleNode AddArticle(
        long documentId,
        long? parentArticleId,
        bool usesArticleType,
        bool usesPenalties,
        bool usesRating,
        bool usesWeaponLicense,
        bool usesDriverLicense,
        bool usesHuntingLicense,
        bool usesWaterTransportLicense,
        bool usesAirTransportLicense,
        bool usesAttorneyLicense)
    {
        var title = parentArticleId is null ? "Новая статья" : "Новая подстатья";
        string? inheritedArticleType = null;
        var now = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        using var connection = OpenConnection();

        if (parentArticleId is long parentId)
        {
            using var validateParent = connection.CreateCommand();
            validateParent.CommandText = "SELECT DocumentId, ParentArticleId, ArticleType FROM Articles WHERE Id = $id;";
            validateParent.Parameters.AddWithValue("$id", parentId);
            using var reader = validateParent.ExecuteReader();
            if (!reader.Read() || reader.GetInt64(0) != documentId)
            {
                throw new InvalidOperationException("Родительская статья не найдена в выбранном документе.");
            }

            if (!reader.IsDBNull(1))
            {
                throw new InvalidOperationException("Подстатья не может содержать подстатьи.");
            }

            inheritedArticleType = reader.IsDBNull(2) ? null : reader.GetString(2);
        }

        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO Articles (DocumentId, ParentArticleId, ArticleNumber, ArticleType, Body, SortOrder, CreatedUtc, UpdatedUtc)
            VALUES (
                $documentId,
                $parentArticleId,
                '',
                $articleType,
                '',
                COALESCE((SELECT MAX(SortOrder) + 1 FROM Articles
                          WHERE DocumentId = $documentId AND ParentArticleId IS $parentArticleId), 0),
                $now,
                $now);
            """;
        command.Parameters.AddWithValue("$documentId", documentId);
        command.Parameters.AddWithValue("$parentArticleId", (object?)parentArticleId ?? DBNull.Value);
        command.Parameters.AddWithValue("$articleType", (object?)inheritedArticleType ?? DBNull.Value);
        command.Parameters.AddWithValue("$now", now);
        command.ExecuteNonQuery();

        using var idCommand = connection.CreateCommand();
        idCommand.CommandText = "SELECT last_insert_rowid();";
        var id = Convert.ToInt64(idCommand.ExecuteScalar(), CultureInfo.InvariantCulture);
        return new ArticleNode(id, documentId, title,
            parentArticleId is null ? "Статья" : "Подстатья",
            articleType: inheritedArticleType,
            usesArticleType: usesArticleType, usesPenalties: usesPenalties,
            usesRating: usesRating,
            usesWeaponLicense: usesWeaponLicense,
            usesDriverLicense: usesDriverLicense,
            usesHuntingLicense: usesHuntingLicense,
            usesWaterTransportLicense: usesWaterTransportLicense,
            usesAirTransportLicense: usesAirTransportLicense,
            usesAttorneyLicense: usesAttorneyLicense,
            parentArticleId: parentArticleId);
    }

    public bool MoveDocument(long documentId, int offset)
    {
        if (offset is not (-1 or 1))
        {
            throw new ArgumentOutOfRangeException(nameof(offset), "Смещение должно быть -1 или 1.");
        }

        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        var documentIds = new List<long>();

        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "SELECT Id FROM Documents ORDER BY SortOrder, Id;";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                documentIds.Add(reader.GetInt64(0));
            }
        }

        var currentIndex = documentIds.IndexOf(documentId);
        var targetIndex = currentIndex + offset;
        if (currentIndex < 0 || targetIndex < 0 || targetIndex >= documentIds.Count)
        {
            return false;
        }

        (documentIds[currentIndex], documentIds[targetIndex]) =
            (documentIds[targetIndex], documentIds[currentIndex]);

        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "UPDATE Documents SET SortOrder = $sortOrder WHERE Id = $id;";
            var orderParameter = command.Parameters.Add("$sortOrder", SqliteType.Integer);
            var idParameter = command.Parameters.Add("$id", SqliteType.Integer);

            for (var index = 0; index < documentIds.Count; index++)
            {
                orderParameter.Value = index;
                idParameter.Value = documentIds[index];
                command.ExecuteNonQuery();
            }
        }

        transaction.Commit();
        return true;
    }

    public bool MoveArticle(long documentId, long? parentArticleId, long articleId, int offset)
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
                WHERE DocumentId = $documentId AND ParentArticleId IS $parentArticleId
                ORDER BY SortOrder, Id;
                """;
            command.Parameters.AddWithValue("$documentId", documentId);
            command.Parameters.AddWithValue("$parentArticleId", (object?)parentArticleId ?? DBNull.Value);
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
            command.CommandText = "UPDATE Articles SET SortOrder = $sortOrder WHERE Id = $id AND DocumentId = $documentId AND ParentArticleId IS $parentArticleId;";
            var orderParameter = command.Parameters.Add("$sortOrder", SqliteType.Integer);
            var idParameter = command.Parameters.Add("$id", SqliteType.Integer);
            var documentParameter = command.Parameters.Add("$documentId", SqliteType.Integer);
            var parentArticleParameter = command.Parameters.Add("$parentArticleId", SqliteType.Integer);
            documentParameter.Value = documentId;
            parentArticleParameter.Value = (object?)parentArticleId ?? DBNull.Value;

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
        string? shortTitle = null,
        string? documentLink = null,
        string? articleLink = null,
        string? arrest = null,
        string? fine = null,
        bool isBookmarked = false,
        bool usesArticleType = false,
        bool usesPenalties = false,
        bool usesRating = true,
        bool usesWeaponLicense = false,
        bool usesDriverLicense = false,
        bool usesHuntingLicense = false,
        bool usesWaterTransportLicense = false,
        bool usesAirTransportLicense = false,
        bool usesAttorneyLicense = false,
        bool weaponLicenseConfiscated = false,
        bool driverLicenseConfiscated = false,
        bool huntingLicenseConfiscated = false,
        bool waterTransportLicenseConfiscated = false,
        bool airTransportLicenseConfiscated = false,
        bool attorneyLicenseConfiscated = false,
        string? articleShortTitle = null)
    {
        var now = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();

        var hasSubarticles = false;
        if (node.DocumentId is not null && node.ParentArticleId is null)
        {
            using var childCheck = connection.CreateCommand();
            childCheck.CommandText = "SELECT EXISTS (SELECT 1 FROM Articles WHERE ParentArticleId = $id);";
            childCheck.Parameters.AddWithValue("$id", node.Id);
            hasSubarticles = Convert.ToInt64(childCheck.ExecuteScalar(), CultureInfo.InvariantCulture) != 0;
        }

        if (hasSubarticles)
        {
            stars = null;
            arrest = string.Empty;
            fine = string.Empty;
            weaponLicenseConfiscated = false;
            driverLicenseConfiscated = false;
            huntingLicenseConfiscated = false;
            waterTransportLicenseConfiscated = false;
            airTransportLicenseConfiscated = false;
            attorneyLicenseConfiscated = false;
        }

        if (node.ParentArticleId is long parentArticleId)
        {
            using var parentTypeCommand = connection.CreateCommand();
            parentTypeCommand.CommandText = "SELECT ArticleType FROM Articles WHERE Id = $id AND DocumentId = $documentId;";
            parentTypeCommand.Parameters.AddWithValue("$id", parentArticleId);
            parentTypeCommand.Parameters.AddWithValue("$documentId", node.DocumentId!.Value);
            var parentType = parentTypeCommand.ExecuteScalar();
            if (parentType is null)
            {
                throw new InvalidOperationException("Родительская статья не найдена в базе данных.");
            }

            articleType = parentType is DBNull ? null : Convert.ToString(parentType, CultureInfo.InvariantCulture);
        }

        if (node.DocumentId is long documentId)
        {
            command.CommandText = """
                UPDATE Articles
                SET ArticleNumber = $title,
                    ShortTitle = $articleShortTitle,
                    ArticleType = $articleType,
                    Stars = $stars,
                    Body = $body,
                    ArticleLink = $articleLink,
                    Arrest = $arrest,
                    Fine = $fine,
                    WeaponLicenseConfiscated = $weaponLicenseConfiscated,
                    DriverLicenseConfiscated = $driverLicenseConfiscated,
                    HuntingLicenseConfiscated = $huntingLicenseConfiscated,
                    WaterTransportLicenseConfiscated = $waterTransportLicenseConfiscated,
                    AirTransportLicenseConfiscated = $airTransportLicenseConfiscated,
                    AttorneyLicenseConfiscated = $attorneyLicenseConfiscated,
                    UpdatedUtc = $now
                WHERE Id = $id AND DocumentId = $documentId;
                """;
            command.Parameters.AddWithValue("$documentId", documentId);
            command.Parameters.AddWithValue("$articleShortTitle", string.IsNullOrWhiteSpace(articleShortTitle)
                ? string.Empty
                : articleShortTitle.Trim());
            command.Parameters.AddWithValue("$articleType", (object?)articleType ?? DBNull.Value);
            command.Parameters.AddWithValue("$stars", (object?)stars ?? DBNull.Value);
            command.Parameters.AddWithValue("$body", body);
            command.Parameters.AddWithValue("$articleLink", string.IsNullOrWhiteSpace(articleLink)
                ? string.Empty
                : articleLink.Trim());
            command.Parameters.AddWithValue("$arrest", string.IsNullOrWhiteSpace(arrest)
                ? string.Empty
                : arrest.Trim());
            command.Parameters.AddWithValue("$fine", string.IsNullOrWhiteSpace(fine)
                ? string.Empty
                : fine.Trim());
            command.Parameters.AddWithValue("$weaponLicenseConfiscated", weaponLicenseConfiscated ? 1 : 0);
            command.Parameters.AddWithValue("$driverLicenseConfiscated", driverLicenseConfiscated ? 1 : 0);
            command.Parameters.AddWithValue("$huntingLicenseConfiscated", huntingLicenseConfiscated ? 1 : 0);
            command.Parameters.AddWithValue("$waterTransportLicenseConfiscated", waterTransportLicenseConfiscated ? 1 : 0);
            command.Parameters.AddWithValue("$airTransportLicenseConfiscated", airTransportLicenseConfiscated ? 1 : 0);
            command.Parameters.AddWithValue("$attorneyLicenseConfiscated", attorneyLicenseConfiscated ? 1 : 0);
        }
        else
        {
            command.CommandText = """
                UPDATE Documents
                SET Title = $title,
                    ShortTitle = $shortTitle,
                    DocumentLink = $documentLink,
                    IsBookmarked = $isBookmarked,
                    UsesArticleType = $usesArticleType,
                    UsesPenalties = $usesPenalties,
                    UsesRating = $usesRating,
                    UsesWeaponLicense = $usesWeaponLicense,
                    UsesDriverLicense = $usesDriverLicense,
                    UsesHuntingLicense = $usesHuntingLicense,
                    UsesWaterTransportLicense = $usesWaterTransportLicense,
                    UsesAirTransportLicense = $usesAirTransportLicense,
                    UsesAttorneyLicense = $usesAttorneyLicense,
                    UpdatedUtc = $now
                WHERE Id = $id;
                """;
            command.Parameters.AddWithValue("$shortTitle", string.IsNullOrWhiteSpace(shortTitle)
                ? string.Empty
                : shortTitle.Trim());
            command.Parameters.AddWithValue("$documentLink", string.IsNullOrWhiteSpace(documentLink)
                ? string.Empty
                : documentLink.Trim());
            command.Parameters.AddWithValue("$isBookmarked", isBookmarked ? 1 : 0);
            command.Parameters.AddWithValue("$usesArticleType", usesArticleType ? 1 : 0);
            command.Parameters.AddWithValue("$usesPenalties", usesPenalties ? 1 : 0);
            command.Parameters.AddWithValue("$usesRating", usesRating ? 1 : 0);
            command.Parameters.AddWithValue("$usesWeaponLicense", usesWeaponLicense ? 1 : 0);
            command.Parameters.AddWithValue("$usesDriverLicense", usesDriverLicense ? 1 : 0);
            command.Parameters.AddWithValue("$usesHuntingLicense", usesHuntingLicense ? 1 : 0);
            command.Parameters.AddWithValue("$usesWaterTransportLicense", usesWaterTransportLicense ? 1 : 0);
            command.Parameters.AddWithValue("$usesAirTransportLicense", usesAirTransportLicense ? 1 : 0);
            command.Parameters.AddWithValue("$usesAttorneyLicense", usesAttorneyLicense ? 1 : 0);
        }

        command.Parameters.AddWithValue("$id", node.Id);
        command.Parameters.AddWithValue("$title", title);
        command.Parameters.AddWithValue("$now", now);

        if (command.ExecuteNonQuery() != 1)
        {
            throw new InvalidOperationException("Запись не найдена в базе данных.");
        }

        if (node.DocumentId is not null && node.ParentArticleId is null)
        {
            using var updateSubarticleTypes = connection.CreateCommand();
            updateSubarticleTypes.CommandText = """
                UPDATE Articles
                SET ArticleType = $articleType,
                    UpdatedUtc = $now
                WHERE ParentArticleId = $id;
                """;
            updateSubarticleTypes.Parameters.AddWithValue("$articleType", (object?)articleType ?? DBNull.Value);
            updateSubarticleTypes.Parameters.AddWithValue("$now", now);
            updateSubarticleTypes.Parameters.AddWithValue("$id", node.Id);
            updateSubarticleTypes.ExecuteNonQuery();
        }
    }

    public void Delete(ArticleNode node)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();

        if (node.DocumentId is long documentId)
        {
            command.CommandText = """
                WITH RECURSIVE articleTree(Id) AS (
                    SELECT Id FROM Articles WHERE Id = $id AND DocumentId = $documentId
                    UNION
                    SELECT child.Id
                    FROM Articles AS child
                    INNER JOIN articleTree AS parent ON child.ParentArticleId = parent.Id
                )
                DELETE FROM Articles WHERE Id IN (SELECT Id FROM articleTree);
                """;
            command.Parameters.AddWithValue("$documentId", documentId);
        }
        else
        {
            command.CommandText = "DELETE FROM Documents WHERE Id = $id;";
        }

        command.Parameters.AddWithValue("$id", node.Id);
        if (command.ExecuteNonQuery() < 1)
        {
            throw new InvalidOperationException("Запись не найдена в базе данных.");
        }
    }

    private SqliteConnection OpenConnection()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }


}
