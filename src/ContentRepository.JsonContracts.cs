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

    public sealed record DatabaseExportPayloadV2(
        string Format,
        int SchemaVersion,
        string ExportedAtUtc,
        IReadOnlyList<DatabaseExportDocumentV2> Documents);

    public sealed record DatabaseExportDocumentV2(
        string Title,
        string ShortTitle,
        IReadOnlyList<DatabaseExportArticleV2> Articles);

    public sealed record DatabaseExportArticleV2(
        string Title,
        string Number,
        string? Type,
        int? Stars,
        int SortOrder,
        string Body,
        string? Punishment);
}
