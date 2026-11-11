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
}
