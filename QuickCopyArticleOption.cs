using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Assistent;

public sealed class QuickCopyArticleOption : INotifyPropertyChanged, IDisposable
{
    private bool _isSelected;

    public QuickCopyArticleOption(ArticleNode article, bool isSelected)
    {
        Article = article;
        _isSelected = isSelected;
        Article.PropertyChanged += Article_PropertyChanged;
    }

    public ArticleNode Article { get; }

    public long ArticleId => Article.Id;

    public string Caption
    {
        get
        {
            var articleNumber = string.IsNullOrWhiteSpace(Article.ArticleNumber)
                ? Article.Name
                : Article.ArticleNumber;
            return $"{articleNumber.Trim()} {Article.DocumentShortName.Trim()}".Trim();
        }
    }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value)
            {
                return;
            }

            _isSelected = value;
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public void Dispose()
    {
        Article.PropertyChanged -= Article_PropertyChanged;
    }

    private void Article_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ArticleNode.Name) or
            nameof(ArticleNode.ArticleNumber) or
            nameof(ArticleNode.DocumentShortName))
        {
            OnPropertyChanged(nameof(Caption));
        }
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
