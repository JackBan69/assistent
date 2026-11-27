using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Assistent;

internal sealed class DatabaseSchemaManager
{
    private readonly string _connectionString;

    public DatabaseSchemaManager(string connectionString)
    {
        _connectionString = connectionString;
    }

    public void Initialize()
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS Documents (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Title TEXT NOT NULL,
                ShortTitle TEXT NOT NULL DEFAULT '',
                IsBookmarked INTEGER NOT NULL DEFAULT 0,
                UsesArticleType INTEGER NOT NULL DEFAULT 0,
                UsesPenalties INTEGER NOT NULL DEFAULT 0,
                UsesRating INTEGER NOT NULL DEFAULT 1,
                UsesWeaponLicense INTEGER NOT NULL DEFAULT 0,
                UsesDriverLicense INTEGER NOT NULL DEFAULT 0,
                UsesHuntingLicense INTEGER NOT NULL DEFAULT 0,
                UsesWaterTransportLicense INTEGER NOT NULL DEFAULT 0,
                UsesAirTransportLicense INTEGER NOT NULL DEFAULT 0,
                UsesAttorneyLicense INTEGER NOT NULL DEFAULT 0,
                SortOrder INTEGER NOT NULL DEFAULT 0,
                DocumentLink TEXT NOT NULL DEFAULT '',
                CreatedUtc TEXT NOT NULL,
                UpdatedUtc TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS Articles (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                DocumentId INTEGER NOT NULL,
                ParentArticleId INTEGER NULL,
                ArticleNumber TEXT NOT NULL DEFAULT '',
                ShortTitle TEXT NOT NULL DEFAULT '',
                ArticleType TEXT NULL,
                Stars INTEGER NULL CHECK (Stars >= 1 AND Stars <= 5),
                SortOrder INTEGER NOT NULL DEFAULT 0,
                Body TEXT NOT NULL DEFAULT '',
                ArticleLink TEXT NOT NULL DEFAULT '',
                Arrest TEXT NOT NULL DEFAULT '',
                Fine TEXT NOT NULL DEFAULT '',
                WeaponLicenseConfiscated INTEGER NOT NULL DEFAULT 0,
                DriverLicenseConfiscated INTEGER NOT NULL DEFAULT 0,
                HuntingLicenseConfiscated INTEGER NOT NULL DEFAULT 0,
                WaterTransportLicenseConfiscated INTEGER NOT NULL DEFAULT 0,
                AirTransportLicenseConfiscated INTEGER NOT NULL DEFAULT 0,
                AttorneyLicenseConfiscated INTEGER NOT NULL DEFAULT 0,
                CreatedUtc TEXT NOT NULL,
                UpdatedUtc TEXT NOT NULL,
                FOREIGN KEY (DocumentId) REFERENCES Documents(Id) ON DELETE CASCADE,
                FOREIGN KEY (ParentArticleId) REFERENCES Articles(Id) ON DELETE CASCADE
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
                Opacity REAL NOT NULL DEFAULT 0.94,
                EditMode INTEGER NOT NULL DEFAULT 0,
                WindowWidth REAL NOT NULL DEFAULT 1160,
                WindowHeight REAL NOT NULL DEFAULT 520,
                WindowLeft REAL NULL,
                WindowTop REAL NULL,
                TopmostHotkey TEXT NOT NULL DEFAULT 'Ctrl+Alt+T',
                MinimizeRestoreHotkey TEXT NOT NULL DEFAULT 'Ctrl+Alt+M'
            );
            """;
        command.ExecuteNonQuery();

        EnsureDocumentColumn(connection, "ShortTitle", "TEXT NOT NULL DEFAULT ''");
        EnsureDocumentColumn(connection, "DocumentLink", "TEXT NOT NULL DEFAULT ''");
        EnsureDocumentColumn(connection, "IsBookmarked", "INTEGER NOT NULL DEFAULT 0");
        EnsureDocumentColumn(connection, "UsesArticleType", "INTEGER NOT NULL DEFAULT 0");
        EnsureDocumentColumn(connection, "UsesPenalties", "INTEGER NOT NULL DEFAULT 0");
        EnsureDocumentColumn(connection, "UsesRating", "INTEGER NOT NULL DEFAULT 1");
        EnsureDocumentColumn(connection, "UsesWeaponLicense", "INTEGER NOT NULL DEFAULT 0");
        EnsureDocumentColumn(connection, "UsesDriverLicense", "INTEGER NOT NULL DEFAULT 0");
        EnsureDocumentColumn(connection, "UsesHuntingLicense", "INTEGER NOT NULL DEFAULT 0");
        EnsureDocumentColumn(connection, "UsesWaterTransportLicense", "INTEGER NOT NULL DEFAULT 0");
        EnsureDocumentColumn(connection, "UsesAirTransportLicense", "INTEGER NOT NULL DEFAULT 0");
        EnsureDocumentColumn(connection, "UsesAttorneyLicense", "INTEGER NOT NULL DEFAULT 0");
        MigrateLegacyLicenseVisibility(connection);
        if (EnsureDocumentColumn(connection, "SortOrder", "INTEGER NOT NULL DEFAULT 0"))
        {
            using var migrateDocumentOrder = connection.CreateCommand();
            migrateDocumentOrder.CommandText = """
                UPDATE Documents
                SET SortOrder = (
                    SELECT COUNT(*)
                    FROM Documents AS earlier
                    WHERE earlier.Id < Documents.Id);
                """;
            migrateDocumentOrder.ExecuteNonQuery();
        }

        EnsureArticleColumn(connection, "ArticleNumber", "TEXT NOT NULL DEFAULT ''");
        if (ArticleColumnExists(connection, "Title"))
        {
            using (var migrateNumbers = connection.CreateCommand())
            {
                migrateNumbers.CommandText = "UPDATE Articles SET ArticleNumber = Title WHERE (ArticleNumber IS NULL OR ArticleNumber = '') AND Title IS NOT NULL AND Title <> '';";
                migrateNumbers.ExecuteNonQuery();
            }

            DropArticleColumn(connection, "Title");
        }

        EnsureArticleColumn(connection, "ArticleType", "TEXT NULL");
        EnsureArticleColumn(connection, "ParentArticleId", "INTEGER NULL");
        NormalizeArticleHierarchy(connection);
        SynchronizeSubarticleTypes(connection);
        using (var parentIndex = connection.CreateCommand())
        {
            parentIndex.CommandText = "CREATE INDEX IF NOT EXISTS IX_Articles_ParentArticleId ON Articles(ParentArticleId);";
            parentIndex.ExecuteNonQuery();
        }
        using (var parentConstraints = connection.CreateCommand())
        {
            parentConstraints.CommandText = """
                CREATE TRIGGER IF NOT EXISTS TR_Articles_ParentArticle_OneLevel_Insert
                BEFORE INSERT ON Articles
                WHEN NEW.ParentArticleId IS NOT NULL AND NOT EXISTS (
                    SELECT 1 FROM Articles AS parent
                    WHERE parent.Id = NEW.ParentArticleId
                      AND parent.DocumentId = NEW.DocumentId
                      AND parent.ParentArticleId IS NULL)
                BEGIN
                    SELECT RAISE(ABORT, 'Подстатья может находиться только внутри статьи верхнего уровня.');
                END;

                CREATE TRIGGER IF NOT EXISTS TR_Articles_ParentArticle_OneLevel_Update
                BEFORE UPDATE OF ParentArticleId, DocumentId ON Articles
                WHEN NEW.ParentArticleId IS NOT NULL AND NOT EXISTS (
                    SELECT 1 FROM Articles AS parent
                    WHERE parent.Id = NEW.ParentArticleId
                      AND parent.DocumentId = NEW.DocumentId
                      AND parent.ParentArticleId IS NULL)
                BEGIN
                    SELECT RAISE(ABORT, 'Подстатья может находиться только внутри статьи верхнего уровня.');
                END;
                """;
            parentConstraints.ExecuteNonQuery();
        }
        EnsureArticleColumn(connection, "ShortTitle", "TEXT NOT NULL DEFAULT ''");
        EnsureArticleColumn(connection, "Stars", "INTEGER NULL CHECK (Stars >= 1 AND Stars <= 5)");
        EnsureArticleColumn(connection, "ArticleLink", "TEXT NOT NULL DEFAULT ''");
        EnsureArticleColumn(connection, "Arrest", "TEXT NOT NULL DEFAULT ''");
        EnsureArticleColumn(connection, "Fine", "TEXT NOT NULL DEFAULT ''");
        EnsureArticleColumn(connection, "WeaponLicenseConfiscated", "INTEGER NOT NULL DEFAULT 0");
        EnsureArticleColumn(connection, "DriverLicenseConfiscated", "INTEGER NOT NULL DEFAULT 0");
        EnsureArticleColumn(connection, "HuntingLicenseConfiscated", "INTEGER NOT NULL DEFAULT 0");
        EnsureArticleColumn(connection, "WaterTransportLicenseConfiscated", "INTEGER NOT NULL DEFAULT 0");
        EnsureArticleColumn(connection, "AirTransportLicenseConfiscated", "INTEGER NOT NULL DEFAULT 0");
        EnsureArticleColumn(connection, "AttorneyLicenseConfiscated", "INTEGER NOT NULL DEFAULT 0");
        ClearDetailsFromArticlesWithSubarticles(connection);
        using (var subarticleFieldRules = connection.CreateCommand())
        {
            subarticleFieldRules.CommandText = """
                CREATE TRIGGER IF NOT EXISTS TR_Articles_ClearParentDetails_OnSubarticleInsert
                AFTER INSERT ON Articles
                WHEN NEW.ParentArticleId IS NOT NULL
                BEGIN
                    UPDATE Articles
                    SET Stars = NULL,
                        Arrest = '',
                        Fine = '',
                        WeaponLicenseConfiscated = 0,
                        DriverLicenseConfiscated = 0,
                        HuntingLicenseConfiscated = 0,
                        WaterTransportLicenseConfiscated = 0,
                        AirTransportLicenseConfiscated = 0,
                        AttorneyLicenseConfiscated = 0,
                        UpdatedUtc = NEW.UpdatedUtc
                    WHERE Id = NEW.ParentArticleId;
                END;
                """;
            subarticleFieldRules.ExecuteNonQuery();
        }
        EnsureAppSettingsColumn(connection, "WindowWidth", "REAL NOT NULL DEFAULT 1160");
        EnsureAppSettingsColumn(connection, "WindowHeight", "REAL NOT NULL DEFAULT 520");
        EnsureAppSettingsColumn(connection, "WindowLeft", "REAL NULL");
        EnsureAppSettingsColumn(connection, "WindowTop", "REAL NULL");
        EnsureAppSettingsColumn(connection, "TopmostHotkey", "TEXT NOT NULL DEFAULT 'Ctrl+Alt+T'");
        EnsureAppSettingsColumn(connection, "MinimizeRestoreHotkey", "TEXT NOT NULL DEFAULT 'Ctrl+Alt+M'");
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

        DropArticleColumn(connection, "Punishment");
        MigrateLegacyQuickCopyArticles(connection);
    }

    private static void ClearDetailsFromArticlesWithSubarticles(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE Articles
            SET Stars = NULL,
                Arrest = '',
                Fine = '',
                WeaponLicenseConfiscated = 0,
                DriverLicenseConfiscated = 0,
                HuntingLicenseConfiscated = 0,
                WaterTransportLicenseConfiscated = 0,
                AirTransportLicenseConfiscated = 0,
                AttorneyLicenseConfiscated = 0,
                UpdatedUtc = $now
            WHERE EXISTS (SELECT 1 FROM Articles AS child WHERE child.ParentArticleId = Articles.Id)
              AND (Stars IS NOT NULL OR COALESCE(Arrest, '') <> '' OR COALESCE(Fine, '') <> '' OR
                   WeaponLicenseConfiscated <> 0 OR DriverLicenseConfiscated <> 0 OR
                   HuntingLicenseConfiscated <> 0 OR WaterTransportLicenseConfiscated <> 0 OR
                   AirTransportLicenseConfiscated <> 0 OR AttorneyLicenseConfiscated <> 0);
            """;
        command.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        command.ExecuteNonQuery();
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
        if (ArticleColumnExists(connection, columnName))
        {
            return false;
        }

        using var alter = connection.CreateCommand();
        alter.CommandText = $"ALTER TABLE Articles ADD COLUMN {columnName} {definition};";
        alter.ExecuteNonQuery();
        return true;
    }

    private static void NormalizeArticleHierarchy(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            WITH RECURSIVE articleTree(Id, RootId, Depth) AS (
                SELECT Id, Id, 0
                FROM Articles
                WHERE ParentArticleId IS NULL
                UNION ALL
                SELECT child.Id, articleTree.RootId, articleTree.Depth + 1
                FROM Articles AS child
                INNER JOIN articleTree ON child.ParentArticleId = articleTree.Id
            )
            UPDATE Articles
            SET ParentArticleId = (
                SELECT articleTree.RootId
                FROM articleTree
                WHERE articleTree.Id = Articles.Id)
            WHERE Id IN (SELECT Id FROM articleTree WHERE Depth > 1);
            """;
        command.ExecuteNonQuery();
    }

    private static void SynchronizeSubarticleTypes(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE Articles
            SET ArticleType = (
                SELECT parent.ArticleType
                FROM Articles AS parent
                WHERE parent.Id = Articles.ParentArticleId)
            WHERE ParentArticleId IS NOT NULL
              AND ArticleType IS NOT (
                  SELECT parent.ArticleType
                  FROM Articles AS parent
                  WHERE parent.Id = Articles.ParentArticleId);
            """;
        command.ExecuteNonQuery();
    }

    private static bool ArticleColumnExists(SqliteConnection connection, string columnName)
    {
        using var check = connection.CreateCommand();
        check.CommandText = "PRAGMA table_info(Articles);";
        using var reader = check.ExecuteReader();
        while (reader.Read())
        {
            if (string.Equals(reader.GetString(1), columnName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static void DropArticleColumn(SqliteConnection connection, string columnName)
    {
        if (ArticleColumnExists(connection, columnName))
        {
            using var alter = connection.CreateCommand();
            alter.CommandText = $"ALTER TABLE Articles DROP COLUMN {columnName};";
            alter.ExecuteNonQuery();
        }
    }

    private static void MigrateLegacyLicenseVisibility(SqliteConnection connection)
    {
        if (!DocumentColumnExists(connection, "UsesLicenseConfiscations"))
        {
            return;
        }

        using (var migrate = connection.CreateCommand())
        {
            migrate.CommandText = """
                UPDATE Documents
                SET UsesWeaponLicense = CASE WHEN UsesLicenseConfiscations <> 0 THEN 1 ELSE UsesWeaponLicense END,
                    UsesDriverLicense = CASE WHEN UsesLicenseConfiscations <> 0 THEN 1 ELSE UsesDriverLicense END,
                    UsesHuntingLicense = CASE WHEN UsesLicenseConfiscations <> 0 THEN 1 ELSE UsesHuntingLicense END,
                    UsesWaterTransportLicense = CASE WHEN UsesLicenseConfiscations <> 0 THEN 1 ELSE UsesWaterTransportLicense END,
                    UsesAirTransportLicense = CASE WHEN UsesLicenseConfiscations <> 0 THEN 1 ELSE UsesAirTransportLicense END,
                    UsesAttorneyLicense = CASE WHEN UsesLicenseConfiscations <> 0 THEN 1 ELSE UsesAttorneyLicense END;
                """;
            migrate.ExecuteNonQuery();
        }

        using var dropLegacy = connection.CreateCommand();
        dropLegacy.CommandText = "ALTER TABLE Documents DROP COLUMN UsesLicenseConfiscations;";
        dropLegacy.ExecuteNonQuery();
    }

    private static bool DocumentColumnExists(SqliteConnection connection, string columnName)
    {
        using var check = connection.CreateCommand();
        check.CommandText = "PRAGMA table_info(Documents);";
        using var reader = check.ExecuteReader();
        while (reader.Read())
        {
            if (string.Equals(reader.GetString(1), columnName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool EnsureAppSettingsColumn(SqliteConnection connection, string columnName, string definition)
    {
        using (var check = connection.CreateCommand())
        {
            check.CommandText = "PRAGMA table_info(AppSettings);";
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
        alter.CommandText = $"ALTER TABLE AppSettings ADD COLUMN {columnName} {definition};";
        alter.ExecuteNonQuery();
        return true;
    }

    private SqliteConnection OpenConnection()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }
}
