using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Assistent;

public sealed class ArticleNode : INotifyPropertyChanged
{
    private string _name;
    private string _shortName;
    private string _documentLink;
    private string _articleLink;
    private string _documentShortName;
    private string _body;
    private bool _isExpanded;
    private string _articleNumber;
    private string? _articleType;
    private int? _stars;
    private string _arrest;
    private string _fine;
    private bool _weaponLicenseConfiscated;
    private bool _driverLicenseConfiscated;
    private bool _huntingLicenseConfiscated;
    private bool _waterTransportLicenseConfiscated;
    private bool _airTransportLicenseConfiscated;
    private bool _attorneyLicenseConfiscated;
    private bool _isBookmarked;
    private bool _usesArticleType;
    private bool _usesPenalties;
    private bool _usesWeaponLicense;
    private bool _usesDriverLicense;
    private bool _usesHuntingLicense;
    private bool _usesWaterTransportLicense;
    private bool _usesAirTransportLicense;
    private bool _usesAttorneyLicense;

    public ArticleNode(
        long id,
        long? documentId,
        string name,
        string type,
        string body = "",
        bool isExpanded = false,
        string articleNumber = "",
        string? articleType = null,
        int? stars = null,
        string shortName = "",
        string documentShortName = "",
        string documentLink = "",
        string articleLink = "",
        string arrest = "",
        string fine = "",
        bool isBookmarked = false,
        bool usesArticleType = false,
        bool usesPenalties = false,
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
        bool attorneyLicenseConfiscated = false)
    {
        Id = id;
        DocumentId = documentId;
        _name = name;
        _shortName = shortName;
        _documentLink = documentLink;
        _articleLink = articleLink;
        _documentShortName = documentShortName;
        Type = type;
        _body = body;
        _isExpanded = isExpanded;
        _articleNumber = articleNumber;
        _articleType = articleType;
        _stars = stars;
        _arrest = arrest;
        _fine = fine;
        _isBookmarked = isBookmarked;
        _usesArticleType = usesArticleType;
        _usesPenalties = usesPenalties;
        _usesWeaponLicense = usesWeaponLicense;
        _usesDriverLicense = usesDriverLicense;
        _usesHuntingLicense = usesHuntingLicense;
        _usesWaterTransportLicense = usesWaterTransportLicense;
        _usesAirTransportLicense = usesAirTransportLicense;
        _usesAttorneyLicense = usesAttorneyLicense;
        _weaponLicenseConfiscated = weaponLicenseConfiscated;
        _driverLicenseConfiscated = driverLicenseConfiscated;
        _huntingLicenseConfiscated = huntingLicenseConfiscated;
        _waterTransportLicenseConfiscated = waterTransportLicenseConfiscated;
        _airTransportLicenseConfiscated = airTransportLicenseConfiscated;
        _attorneyLicenseConfiscated = attorneyLicenseConfiscated;
    }

    public long Id { get; }
    public long? DocumentId { get; }
    public string Type { get; }

    public string Name
    {
        get => _name;
        set
        {
            if (SetField(ref _name, value))
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(BookmarkLabel)));
            }
        }
    }

    public string ShortName
    {
        get => _shortName;
        set
        {
            if (SetField(ref _shortName, value))
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(BookmarkLabel)));
            }
        }
    }

    public string BookmarkLabel => string.IsNullOrWhiteSpace(ShortName) ? Name : ShortName;

    public bool IsBookmarked
    {
        get => _isBookmarked;
        set => SetField(ref _isBookmarked, value);
    }

    public bool UsesArticleType
    {
        get => _usesArticleType;
        set => SetField(ref _usesArticleType, value);
    }

    public bool UsesPenalties
    {
        get => _usesPenalties;
        set => SetField(ref _usesPenalties, value);
    }

    public bool UsesWeaponLicense
    {
        get => _usesWeaponLicense;
        set => SetField(ref _usesWeaponLicense, value);
    }

    public bool UsesDriverLicense
    {
        get => _usesDriverLicense;
        set => SetField(ref _usesDriverLicense, value);
    }

    public bool UsesHuntingLicense
    {
        get => _usesHuntingLicense;
        set => SetField(ref _usesHuntingLicense, value);
    }

    public bool UsesWaterTransportLicense
    {
        get => _usesWaterTransportLicense;
        set => SetField(ref _usesWaterTransportLicense, value);
    }

    public bool UsesAirTransportLicense
    {
        get => _usesAirTransportLicense;
        set => SetField(ref _usesAirTransportLicense, value);
    }

    public bool UsesAttorneyLicense
    {
        get => _usesAttorneyLicense;
        set => SetField(ref _usesAttorneyLicense, value);
    }

    public string DocumentLink
    {
        get => _documentLink;
        set => SetField(ref _documentLink, value);
    }

    public string ArticleLink
    {
        get => _articleLink;
        set => SetField(ref _articleLink, value);
    }

    public string DocumentShortName
    {
        get => _documentShortName;
        set => SetField(ref _documentShortName, value);
    }

    public string Body
    {
        get => _body;
        set
        {
            if (SetField(ref _body, value))
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SearchLine)));
            }
        }
    }

    public string ArticleNumber
    {
        get => _articleNumber;
        set
        {
            if (SetField(ref _articleNumber, value))
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SearchLine)));
            }
        }
    }

    public string SearchLine => $"{ArticleNumber} {Body}".Trim();

    public string? ArticleType
    {
        get => _articleType;
        set => SetField(ref _articleType, value);
    }

    public int? Stars
    {
        get => _stars;
        set
        {
            if (SetField(ref _stars, value))
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(TreeStars)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasTreeStars)));
            }
        }
    }

    public bool HasTreeStars => Stars is > 0;

    public IReadOnlyList<RatingStar> TreeStars => Enumerable.Range(1, 5)
        .Select(index => new RatingStar(Stars is int stars && index <= stars))
        .ToArray();

    public string Arrest
    {
        get => _arrest;
        set => SetField(ref _arrest, value);
    }

    public string Fine
    {
        get => _fine;
        set => SetField(ref _fine, value);
    }

    public bool WeaponLicenseConfiscated
    {
        get => _weaponLicenseConfiscated;
        set => SetField(ref _weaponLicenseConfiscated, value);
    }

    public bool DriverLicenseConfiscated
    {
        get => _driverLicenseConfiscated;
        set => SetField(ref _driverLicenseConfiscated, value);
    }

    public bool HuntingLicenseConfiscated
    {
        get => _huntingLicenseConfiscated;
        set => SetField(ref _huntingLicenseConfiscated, value);
    }

    public bool WaterTransportLicenseConfiscated
    {
        get => _waterTransportLicenseConfiscated;
        set => SetField(ref _waterTransportLicenseConfiscated, value);
    }

    public bool AirTransportLicenseConfiscated
    {
        get => _airTransportLicenseConfiscated;
        set => SetField(ref _airTransportLicenseConfiscated, value);
    }

    public bool AttorneyLicenseConfiscated
    {
        get => _attorneyLicenseConfiscated;
        set => SetField(ref _attorneyLicenseConfiscated, value);
    }

    public bool IsExpanded
    {
        get => _isExpanded;
        set => SetField(ref _isExpanded, value);
    }

    public ObservableCollection<ArticleNode> Children { get; } = [];

    public event PropertyChangedEventHandler? PropertyChanged;

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        return true;
    }
}

public sealed record RatingStar(bool IsFilled)
{
    public string Symbol => IsFilled ? "★" : "☆";
}
