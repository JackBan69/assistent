namespace Assistent;

public sealed partial class ContentRepository
{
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

    public sealed record DatabaseExportPayloadNested(
        string Format,
        int SchemaVersion,
        string ExportedAtUtc,
        IReadOnlyList<DatabaseExportDocumentNested> Documents);

    public sealed record DatabaseExportDocumentNested(
        string Title,
        string ShortTitle,
        IReadOnlyList<DatabaseExportArticleNested> Articles)
    {
        public string? Link { get; init; }
        public bool IsBookmarked { get; init; }
        public bool UsesArticleType { get; init; }
        public bool UsesPenalties { get; init; }
    }

    public sealed record DatabaseExportArticleNested(
        string Title,
        string Number,
        string? Type,
        int? Stars,
        int SortOrder,
        string Body,
        string? Punishment)
    {
        public string? Link { get; init; }
        public string? Arrest { get; init; }
        public string? Fine { get; init; }
    }
}
