using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Assistent;

public sealed class QuickCopyButton : INotifyPropertyChanged, IDisposable
{
    private readonly HashSet<long> _savedArticleIds;
    private bool _isRestoring;
    private bool _isSelectedForEditing;

    public QuickCopyButton(long id, IEnumerable<ArticleNode> articles, IEnumerable<long> selectedArticleIds)
    {
        Id = id;
        _savedArticleIds = selectedArticleIds.ToHashSet();
        RefreshArticleOptions(articles);
    }

    public long Id { get; }

    public bool IsSelectedForEditing
    {
        get => _isSelectedForEditing;
        set
        {
            if (_isSelectedForEditing == value)
            {
                return;
            }

            _isSelectedForEditing = value;
            OnPropertyChanged();
        }
    }

    public ObservableCollection<QuickCopyArticleOption> ArticleOptions { get; } = [];

    public bool HasArticles => ArticleOptions.Any(option => option.IsSelected);

    public string Caption => HasArticles
        ? string.Join(", ", ArticleOptions.Where(option => option.IsSelected).Select(option => option.Caption))
        : "Новая кнопка";

    public string CopyText => HasArticles
        ? string.Join(", ", ArticleOptions.Where(option => option.IsSelected).Select(option => option.Caption))
        : string.Empty;

    public IReadOnlyCollection<long> SelectedArticleIds => ArticleOptions
        .Where(option => option.IsSelected)
        .Select(option => option.ArticleId)
        .ToArray();

    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler? SelectionChanged;

    public void RefreshArticleOptions(IEnumerable<ArticleNode> articles)
    {
        var articleList = articles.ToList();
        var availableIds = articleList.Select(article => article.Id).ToHashSet();
        var selectedIds = ArticleOptions.Count == 0
            ? _savedArticleIds.ToHashSet()
            : SelectedArticleIds.ToHashSet();
        selectedIds.IntersectWith(availableIds);
        _savedArticleIds.IntersectWith(availableIds);

        foreach (var option in ArticleOptions)
        {
            option.PropertyChanged -= ArticleOption_PropertyChanged;
            option.Dispose();
        }

        ArticleOptions.Clear();
        foreach (var article in articleList)
        {
            var option = new QuickCopyArticleOption(article, selectedIds.Contains(article.Id));
            option.PropertyChanged += ArticleOption_PropertyChanged;
            ArticleOptions.Add(option);
        }

        NotifyButtonProperties();
    }

    public void AcceptSelection()
    {
        _savedArticleIds.Clear();
        _savedArticleIds.UnionWith(SelectedArticleIds);
    }

    public void RestoreSavedSelection()
    {
        _isRestoring = true;
        foreach (var option in ArticleOptions)
        {
            option.IsSelected = _savedArticleIds.Contains(option.ArticleId);
        }
        _isRestoring = false;
        NotifyButtonProperties();
    }

    public void Dispose()
    {
        foreach (var option in ArticleOptions)
        {
            option.PropertyChanged -= ArticleOption_PropertyChanged;
            option.Dispose();
        }
    }

    private void ArticleOption_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(QuickCopyArticleOption.IsSelected))
        {
            NotifyButtonProperties();
            if (!_isRestoring)
            {
                SelectionChanged?.Invoke(this, EventArgs.Empty);
            }
        }
        else if (e.PropertyName == nameof(QuickCopyArticleOption.Caption))
        {
            OnPropertyChanged(nameof(Caption));
            OnPropertyChanged(nameof(CopyText));
        }
    }

    private void NotifyButtonProperties()
    {
        OnPropertyChanged(nameof(HasArticles));
        OnPropertyChanged(nameof(Caption));
        OnPropertyChanged(nameof(CopyText));
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}

public sealed record QuickCopyButtonData(long Id, int SortOrder, IReadOnlyList<long> ArticleIds);
