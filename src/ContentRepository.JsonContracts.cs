using System.Text.Json.Serialization;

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
        string Number,
        [property: JsonConverter(typeof(ArticleTypeListConverter))] List<string>? Type,
        int? Stars,
        int SortOrder,
        string Body,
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
        public bool UsesRating { get; init; } = true;
        public bool UsesWeaponLicense { get; init; }
        public bool UsesDriverLicense { get; init; }
        public bool UsesHuntingLicense { get; init; }
        public bool UsesWaterTransportLicense { get; init; }
        public bool UsesAirTransportLicense { get; init; }
        public bool UsesAttorneyLicense { get; init; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? UsesLicenseConfiscations { get; init; }
    }

    public sealed record DatabaseExportArticleNested(
        string Number,
        [property: JsonConverter(typeof(ArticleTypeListConverter))] List<string>? Type,
        int? Stars,
        int SortOrder,
        string Body)
    {
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<DatabaseExportArticleNested>? Children { get; set; }
        public string? ShortTitle { get; init; }
        public string? Link { get; init; }
        public string? Arrest { get; init; }
        public string? Fine { get; init; }
        public bool WeaponLicenseConfiscated { get; init; }
        public bool DriverLicenseConfiscated { get; init; }
        public bool HuntingLicenseConfiscated { get; init; }
        public bool WaterTransportLicenseConfiscated { get; init; }
        public bool AirTransportLicenseConfiscated { get; init; }
        public bool AttorneyLicenseConfiscated { get; init; }
    }
}
