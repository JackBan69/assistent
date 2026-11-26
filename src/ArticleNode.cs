using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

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
    private string _parentArticleNumber;
    private string _articleShortTitle;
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
    private bool _usesRating = true;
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
        string articleShortTitle = "",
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
        long? parentArticleId = null,
        string parentArticleNumber = "")
    {
        Id = id;
        DocumentId = documentId;
        ParentArticleId = parentArticleId;
        _name = name;
        _shortName = shortName;
        _documentLink = documentLink;
        _articleLink = articleLink;
        _documentShortName = documentShortName;
        Type = type;
        _body = body;
        _isExpanded = isExpanded;
        _articleNumber = articleNumber;
        _parentArticleNumber = parentArticleNumber;
        _articleShortTitle = articleShortTitle;
        _articleType = ArticleTypeCatalog.Normalize(articleType);
        _stars = stars;
        _arrest = arrest;
        _fine = fine;
        _isBookmarked = isBookmarked;
        _usesArticleType = usesArticleType;
        _usesPenalties = usesPenalties;
        _usesRating = usesRating;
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
    public long? ParentArticleId { get; }
    public string Type { get; }

    public string ParentArticleNumber
    {
        get => _parentArticleNumber;
        set
        {
            if (SetField(ref _parentArticleNumber, value))
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(TreeCopyLabel)));
            }
        }
    }

    public string Name
    {
        get => _name;
        set
        {
            if (SetField(ref _name, value))
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DocumentLabel)));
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
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DocumentLabel)));
            }
        }
    }

    public string DocumentLabel => string.IsNullOrWhiteSpace(ShortName) ? Name : ShortName;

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
        set
        {
            if (SetField(ref _usesPenalties, value))
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasTreeArrest)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasTreeFine)));
            }
        }
    }

    public bool UsesRating
    {
        get => _usesRating;
        set
        {
            if (SetField(ref _usesRating, value))
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasTreeStars)));
            }
        }
    }

    public bool UsesWeaponLicense
    {
        get => _usesWeaponLicense;
        set => SetTreeLicenseField(ref _usesWeaponLicense, value);
    }

    public bool UsesDriverLicense
    {
        get => _usesDriverLicense;
        set => SetTreeLicenseField(ref _usesDriverLicense, value);
    }

    public bool UsesHuntingLicense
    {
        get => _usesHuntingLicense;
        set => SetTreeLicenseField(ref _usesHuntingLicense, value);
    }

    public bool UsesWaterTransportLicense
    {
        get => _usesWaterTransportLicense;
        set => SetTreeLicenseField(ref _usesWaterTransportLicense, value);
    }

    public bool UsesAirTransportLicense
    {
        get => _usesAirTransportLicense;
        set => SetTreeLicenseField(ref _usesAirTransportLicense, value);
    }

    public bool UsesAttorneyLicense
    {
        get => _usesAttorneyLicense;
        set => SetTreeLicenseField(ref _usesAttorneyLicense, value);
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
        set
        {
            if (SetField(ref _documentShortName, value))
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(TreeCopyLabel)));
            }
        }
    }

    public string Body
    {
        get => _body;
        set
        {
            if (SetField(ref _body, value))
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SearchLine)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(TreeDisplayTitle)));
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
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(TreeCopyLabel)));
            }
        }
    }

    public string TreeCopyLabel
    {
        get
        {
            var articleNumber = ArticleNumber.Trim();
            var parentArticleNumber = ParentArticleNumber.Trim();
            if (ParentArticleId is not null && parentArticleNumber.Length > 0)
            {
                var dottedPrefix = $"{parentArticleNumber}.";
                if (articleNumber.StartsWith(dottedPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    articleNumber = articleNumber[dottedPrefix.Length..];
                }

                articleNumber = string.IsNullOrWhiteSpace(articleNumber)
                    ? parentArticleNumber
                    : $"{parentArticleNumber} {articleNumber}";
            }

            return $"{articleNumber} {DocumentShortName}".Trim();
        }
    }

    public string ArticleShortTitle
    {
        get => _articleShortTitle;
        set
        {
            if (SetField(ref _articleShortTitle, value))
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SearchLine)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(TreeDisplayTitle)));
            }
        }
    }

    public string TreeDisplayTitle => string.IsNullOrWhiteSpace(ArticleShortTitle)
        ? Body
        : ArticleShortTitle;

    public string SearchLine => $"{ArticleNumber} {ArticleShortTitle} {Body}".Trim();

    public string? ArticleType
    {
        get => _articleType;
        set
        {
            if (SetField(ref _articleType, ArticleTypeCatalog.Normalize(value)))
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ArticleTypes)));
            }
        }
    }

    public IReadOnlyList<string> ArticleTypes => ArticleTypeCatalog.GetOrderedTypes(_articleType);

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

    public bool HasTreeStars => UsesRating && Stars is > 0;

    public IReadOnlyList<RatingStar> TreeStars => Enumerable.Range(1, 5)
        .Select(index => new RatingStar(Stars is int stars && index <= stars))
        .ToArray();

    public string Arrest
    {
        get => _arrest;
        set
        {
            if (SetField(ref _arrest, value))
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasTreeArrest)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(TreeArrestText)));
            }
        }
    }

    public bool HasTreeArrest => UsesPenalties && !string.IsNullOrWhiteSpace(Arrest);

    public string TreeArrestText => LimitTreeText(Arrest, maxCharacters: 11, ignoreWhitespace: false)
        .PadRight(6, '\u00A0');

    public string Fine
    {
        get => _fine;
        set
        {
            if (SetField(ref _fine, value))
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasTreeFine)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(TreeFineText)));
            }
        }
    }

    public bool HasTreeFine => UsesPenalties && !string.IsNullOrWhiteSpace(Fine);

    public string TreeFineText => LimitTreeText(Fine, maxCharacters: 23, ignoreWhitespace: false);

    private static string LimitTreeText(string value, int maxCharacters, bool ignoreWhitespace)
    {
        var text = value.Trim();
        var enumerator = StringInfo.GetTextElementEnumerator(text);
        var characterCount = 0;

        while (enumerator.MoveNext())
        {
            var element = enumerator.GetTextElement();
            if (ignoreWhitespace && string.IsNullOrWhiteSpace(element))
            {
                continue;
            }

            characterCount++;
        }

        if (characterCount <= maxCharacters)
        {
            return text;
        }

        var result = new StringBuilder();
        enumerator = StringInfo.GetTextElementEnumerator(text);
        var includedCharacters = 0;

        while (enumerator.MoveNext())
        {
            var element = enumerator.GetTextElement();
            if (ignoreWhitespace && string.IsNullOrWhiteSpace(element))
            {
                result.Append(element);
                continue;
            }

            if (includedCharacters >= maxCharacters - 1)
            {
                break;
            }

            result.Append(element);
            includedCharacters++;
        }

        return $"{result.ToString().TrimEnd()}…";
    }

    public bool WeaponLicenseConfiscated
    {
        get => _weaponLicenseConfiscated;
        set => SetTreeLicenseField(ref _weaponLicenseConfiscated, value);
    }

    public bool DriverLicenseConfiscated
    {
        get => _driverLicenseConfiscated;
        set => SetTreeLicenseField(ref _driverLicenseConfiscated, value);
    }

    public bool HuntingLicenseConfiscated
    {
        get => _huntingLicenseConfiscated;
        set => SetTreeLicenseField(ref _huntingLicenseConfiscated, value);
    }

    public bool WaterTransportLicenseConfiscated
    {
        get => _waterTransportLicenseConfiscated;
        set => SetTreeLicenseField(ref _waterTransportLicenseConfiscated, value);
    }

    public bool AirTransportLicenseConfiscated
    {
        get => _airTransportLicenseConfiscated;
        set => SetTreeLicenseField(ref _airTransportLicenseConfiscated, value);
    }

    public bool AttorneyLicenseConfiscated
    {
        get => _attorneyLicenseConfiscated;
        set => SetTreeLicenseField(ref _attorneyLicenseConfiscated, value);
    }

    public IReadOnlyList<TreeLicenseIcon> TreeLicenseIcons
    {
        get
        {
            var icons = new List<TreeLicenseIcon>(6);
            if (UsesWeaponLicense && WeaponLicenseConfiscated)
            {
                icons.Add(new TreeLicenseIcon("🔫", "Изъята лицензия на оружие"));
            }

            if (UsesDriverLicense && DriverLicenseConfiscated)
            {
                icons.Add(new TreeLicenseIcon("🚗", "Изъяты водительские права"));
            }

            if (UsesHuntingLicense && HuntingLicenseConfiscated)
            {
                icons.Add(new TreeLicenseIcon("🦌", "Изъята лицензия на охоту"));
            }

            if (UsesWaterTransportLicense && WaterTransportLicenseConfiscated)
            {
                icons.Add(new TreeLicenseIcon("🛥", "Изъята лицензия на водный транспорт"));
            }

            if (UsesAirTransportLicense && AirTransportLicenseConfiscated)
            {
                icons.Add(new TreeLicenseIcon("✈", "Изъята лицензия на воздушный транспорт"));
            }

            if (UsesAttorneyLicense && AttorneyLicenseConfiscated)
            {
                icons.Add(new TreeLicenseIcon("⚖", "Изъята лицензия адвоката"));
            }

            return icons;
        }
    }

    public bool IsExpanded
    {
        get => _isExpanded;
        set => SetField(ref _isExpanded, value);
    }

    public ObservableCollection<ArticleNode> Children { get; } = [];

    public IEnumerable<ArticleNode> EnumerateArticles()
    {
        foreach (var child in Children)
        {
            yield return child;
            foreach (var descendant in child.EnumerateArticles())
            {
                yield return descendant;
            }
        }
    }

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

    private bool SetTreeLicenseField(ref bool field, bool value, [CallerMemberName] string? propertyName = null)
    {
        if (!SetField(ref field, value, propertyName))
        {
            return false;
        }

        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(TreeLicenseIcons)));
        return true;
    }
}

public sealed record RatingStar(bool IsFilled)
{
    public string Symbol => IsFilled ? "★" : "☆";
}

public sealed record TreeLicenseIcon(string Symbol, string ToolTip);
