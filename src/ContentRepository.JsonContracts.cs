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

    public sealed record DatabaseExportPayloadV4(
        string Format,
        int SchemaVersion,
        string ExportedAtUtc,
        IReadOnlyList<DatabaseExportDocumentV4> Documents);

    public sealed record DatabaseExportDocumentV4(
        string Title,
        string ShortTitle,
        IReadOnlyList<DatabaseExportArticleV4> Articles)
    {
        public string? Link { get; init; }
    }

    public sealed record DatabaseExportArticleV4(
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
