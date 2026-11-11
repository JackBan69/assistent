using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Assistent;

public sealed class ArticleNode : INotifyPropertyChanged
{
    private string _name;
    private string _shortName;
    private string _documentShortName;
    private string _body;
    private bool _isExpanded;
    private string _articleNumber;
    private string? _articleType;
    private int? _stars;
    private string _punishment;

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
        string punishment = "",
        string shortName = "",
        string documentShortName = "")
    {
        Id = id;
        DocumentId = documentId;
        _name = name;
        _shortName = shortName;
        _documentShortName = documentShortName;
        Type = type;
        _body = body;
        _isExpanded = isExpanded;
        _articleNumber = articleNumber;
        _articleType = articleType;
        _stars = stars;
        _punishment = punishment;
    }

    public long Id { get; }
    public long? DocumentId { get; }
    public string Type { get; }

    public string Name
    {
        get => _name;
        set => SetField(ref _name, value);
    }

    public string ShortName
    {
        get => _shortName;
        set => SetField(ref _shortName, value);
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

    public string Punishment
    {
        get => _punishment;
        set => SetField(ref _punishment, value);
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
