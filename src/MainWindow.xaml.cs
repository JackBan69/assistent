using System.Collections;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Navigation;
using System.Windows.Media;
using Microsoft.Win32;

namespace Assistent;

public partial class MainWindow : Window
{
    private const int ShowWindowNormal = 1;
    private const int ShowWindowMaximized = 3;
    private const double CompactDocumentItemMaxWidth = 36;
    private const double FullDocumentSectionMaxWidth = 200;
    private readonly ContentRepository _repository;
    private readonly GlobalHotkeyManager _globalHotkeyManager = new();
    private readonly System.Windows.Threading.DispatcherTimer _windowGeometrySaveTimer = new()
    {
        Interval = TimeSpan.FromMilliseconds(500)
    };
    private readonly System.Windows.Threading.DispatcherTimer _treeFilterTimer = new()
    {
        Interval = TimeSpan.FromMilliseconds(200)
    };
    private readonly ObservableCollection<ArticleNode> _treeNodes = [];
    private readonly ObservableCollection<QuickCopyButton> _quickCopyButtons = [];
    private ICollectionView? _documentsView;
    private ICollectionView? _articleTreeDocumentsView;
    private ICollectionView? _quickCopyArticlesView;
    private AppSettings _appSettings = AppSettings.Default;
    private ArticleNode? _selectedDocument;
    private ArticleNode? _selectedNode;
    private QuickCopyButton? _selectedQuickCopyButton;
    private bool _isRegisteringOpacity;
    private bool _isUpdatingSettings;
    private bool _isLoadingEditor;
    private bool _isDirty;
    private bool _isRestoringSelection;
    private bool _showAllDocumentsInArticleTree;
    private bool _isEditMode;
    private bool _isQuickCopyEditorOpen;
    private bool _isUpdatingModeControls;
    private bool _showFullDocumentNames = true;
    private bool _isDetailsPanelVisible = true;
    private int? _pendingStars;
    private WindowState _windowStateBeforeMinimize = WindowState.Normal;
    private GlobalHotkeyAction? _hotkeyBeingCaptured;

    public MainWindow()
    {
        InitializeComponent();
        DocumentList.Tag = FullDocumentSectionMaxWidth;
        DocumentColumnDefinition.Width = new GridLength(FullDocumentSectionMaxWidth);
        DocumentColumnDefinition.MaxWidth = FullDocumentSectionMaxWidth;
        DocumentNameModeButton.ToolTip = "Полная форма. Нажмите, чтобы показать краткие названия";
        DocumentsPanelTitle.Visibility = Visibility.Visible;
        AddDocumentButton.Content = "＋  Документ";
        AddDocumentButton.Width = double.NaN;
        AddDocumentButton.HorizontalAlignment = HorizontalAlignment.Stretch;
        AddDocumentButton.Margin = new Thickness(10, 0, 10, 10);

        _globalHotkeyManager.HotkeyPressed += GlobalHotkeyManager_HotkeyPressed;
        _repository = new ContentRepository();
        _appSettings = _repository.LoadSettings();
        _isEditMode = _appSettings.EditMode;
        Width = Math.Max(_appSettings.WindowWidth, MinWidth);
        Height = _appSettings.WindowHeight;
        RestoreWindowPosition();
        Topmost = _appSettings.AlwaysOnTop;
        Opacity = Math.Clamp(_appSettings.Opacity, 0.5, 1.0);
        _isRegisteringOpacity = true;
        OpacitySlider.Value = Opacity * 100;
        OpacityValueText.Text = $"{OpacitySlider.Value:0}%";
        _isRegisteringOpacity = false;

        foreach (var node in _repository.LoadTree())
        {
            _treeNodes.Add(node);
        }

        QuickCopyButtonsPanel.ItemsSource = _quickCopyButtons;
        foreach (var button in _repository.LoadQuickCopyButtons())
        {
            AddQuickCopyButtonModel(button);
        }
        UpdateQuickCopyVisibility();

        _documentsView = CollectionViewSource.GetDefaultView(_treeNodes);
        _articleTreeDocumentsView = new ListCollectionView(_treeNodes);
        DocumentList.ItemTemplate = (DataTemplate)DocumentList.Resources["FullDocumentTemplate"];
        DocumentList.ItemContainerStyle = (Style)DocumentList.Resources["FullDocumentItemContainerStyle"];
        DocumentList.ItemsSource = _documentsView;
        UpdateEmptyTreeState();
        UpdateModePanels();
        UpdateModeControls();
        if (_treeNodes.FirstOrDefault() is { } firstDocument)
        {
            SelectNodeForEditing(firstDocument);
        }
        else
        {
            SetEditorNode(null);
        }

        SourceInitialized += Window_SourceInitialized;
        Closing += Window_Closing;
        Closed += Window_Closed;
        LocationChanged += Window_LocationChanged;
        SizeChanged += Window_SizeChanged;
        _windowGeometrySaveTimer.Tick += WindowGeometrySaveTimer_Tick;
        _treeFilterTimer.Tick += TreeFilterTimer_Tick;
    }

    private void Window_SourceInitialized(object? sender, EventArgs e)
    {
        _globalHotkeyManager.Initialize(
            this,
            _appSettings.TopmostHotkey,
            _appSettings.MinimizeRestoreHotkey);
        _appSettings = _appSettings with
        {
            TopmostHotkey = _globalHotkeyManager.GetShortcutStorageValue(GlobalHotkeyAction.Topmost),
            MinimizeRestoreHotkey = _globalHotkeyManager.GetShortcutStorageValue(GlobalHotkeyAction.MinimizeRestore)
        };
        UpdateSettingsControls();
        UpdateHotkeyStatus();
    }

    private void Window_Closed(object? sender, EventArgs e)
    {
        _globalHotkeyManager.Dispose();
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (!TryLeaveCurrentNode())
        {
            e.Cancel = true;
            return;
        }

        SaveAppSettings();
        _windowGeometrySaveTimer.Stop();
        _treeFilterTimer.Stop();
    }

    private void GlobalHotkeyManager_HotkeyPressed(GlobalHotkeyAction action)
    {
        switch (action)
        {
            case GlobalHotkeyAction.Topmost:
                SetTopmost(!Topmost);
                break;
            case GlobalHotkeyAction.MinimizeRestore:
                ToggleMinimizeRestore();
                break;
        }
    }

    private void HotkeyCaptureButton_Click(object sender, RoutedEventArgs e)
    {
        var action = sender == TopmostHotkeyButton
            ? GlobalHotkeyAction.Topmost
            : GlobalHotkeyAction.MinimizeRestore;
        _hotkeyBeingCaptured = action;
        _globalHotkeyManager.BeginCapture();
        UpdateHotkeyButtons();
        HotkeyStatusText.Text = "Нажмите сочетание клавиш. Esc отменяет назначение.";
        HotkeyStatusText.Visibility = Visibility.Visible;
        Focus();
    }

    private void CancelHotkeyCapture()
    {
        if (_hotkeyBeingCaptured is null)
        {
            return;
        }

        _hotkeyBeingCaptured = null;
        _globalHotkeyManager.EndCapture();
        UpdateHotkeyButtons();
        UpdateHotkeyStatus();
    }

    private void CaptureHotkey(GlobalHotkeyAction action, System.Windows.Input.KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None)
        {
            CancelHotkeyCapture();
            e.Handled = true;
            return;
        }

        if (HotkeyShortcut.IsModifierKey(key))
        {
            e.Handled = true;
            return;
        }

        if (!HotkeyShortcut.TryCreate(Keyboard.Modifiers, key, out var shortcut))
        {
            HotkeyStatusText.Text = "Добавьте к клавише Ctrl, Alt, Shift или Win.";
            HotkeyStatusText.Visibility = Visibility.Visible;
            e.Handled = true;
            return;
        }

        if (!_globalHotkeyManager.TrySetHotkey(action, shortcut, out var errorMessage))
        {
            HotkeyStatusText.Text = errorMessage;
            HotkeyStatusText.Visibility = Visibility.Visible;
            e.Handled = true;
            return;
        }

        _hotkeyBeingCaptured = null;
        _appSettings = action == GlobalHotkeyAction.Topmost
            ? _appSettings with { TopmostHotkey = shortcut.ToStorageString() }
            : _appSettings with { MinimizeRestoreHotkey = shortcut.ToStorageString() };
        _globalHotkeyManager.EndCapture();
        UpdateHotkeyButtons();
        UpdateHotkeyStatus();
        SaveAppSettings();
        e.Handled = true;
    }

    private void SettingsToggleButton_Click(object sender, RoutedEventArgs e)
    {
        CancelHotkeyCapture();
        var showSettings = SettingsPanel.Visibility != Visibility.Visible;
        SettingsPanel.Visibility = showSettings ? Visibility.Visible : Visibility.Collapsed;
        WorkspaceView.Visibility = showSettings ? Visibility.Collapsed : Visibility.Visible;
        EditModeToggleButton.Visibility = showSettings ? Visibility.Collapsed : Visibility.Visible;
        SettingsToggleButton.ToolTip = showSettings ? "Закрыть настройки" : "Настройки";
    }

    private void QuickCopyButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: QuickCopyButton quickCopyButton })
        {
            return;
        }

        if (_isEditMode)
        {
            _isQuickCopyEditorOpen = true;
            SelectQuickCopyButton(quickCopyButton);
            UpdateModePanels();
            return;
        }

        if (!quickCopyButton.HasArticles || string.IsNullOrWhiteSpace(quickCopyButton.CopyText))
        {
            return;
        }

        CopyTextToClipboard(quickCopyButton.CopyText);
    }

    private void TreeArticleCopyButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: ArticleNode article })
        {
            return;
        }

        SelectTreeItemFromUserAction(article);

        if (!string.IsNullOrWhiteSpace(article.TreeCopyLabel))
        {
            CopyTextToClipboard(article.TreeCopyLabel);
        }
    }

    private void AddQuickCopyButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_isEditMode || !_treeNodes.SelectMany(document => document.EnumerateArticles()).Any())
        {
            return;
        }

        try
        {
            var buttonId = _repository.AddQuickCopyButton();
            AddQuickCopyButtonModel(new QuickCopyButtonData(buttonId, 0, []));
            _isQuickCopyEditorOpen = true;
            SelectQuickCopyButton(_quickCopyButtons[^1]);
            UpdateModePanels();
            UpdateQuickCopyVisibility();
        }
        catch (Exception exception)
        {
            ShowDatabaseError(exception);
        }
    }

    private void DeleteQuickCopyButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedQuickCopyButton is not QuickCopyButton quickCopyButton)
        {
            return;
        }

        try
        {
            _repository.DeleteQuickCopyButton(quickCopyButton.Id);
            quickCopyButton.SelectionChanged -= QuickCopyButton_SelectionChanged;
            quickCopyButton.Dispose();
            _quickCopyButtons.Remove(quickCopyButton);
            _selectedQuickCopyButton = null;
            SelectQuickCopyButton(_quickCopyButtons.FirstOrDefault());
            QuickCopyArticleFilterTextBox.Clear();
            UpdateQuickCopyVisibility();
        }
        catch (Exception exception)
        {
            ShowDatabaseError(exception);
        }
    }

    private void MoveQuickCopyButtonLeft_Click(object sender, RoutedEventArgs e)
    {
        MoveSelectedQuickCopyButton(-1);
    }

    private void MoveQuickCopyButtonRight_Click(object sender, RoutedEventArgs e)
    {
        MoveSelectedQuickCopyButton(1);
    }

    private void MoveSelectedQuickCopyButton(int offset)
    {
        if (!_isEditMode || _selectedQuickCopyButton is not QuickCopyButton quickCopyButton)
        {
            return;
        }

        var currentIndex = _quickCopyButtons.IndexOf(quickCopyButton);
        var targetIndex = currentIndex + offset;
        if (currentIndex < 0 || targetIndex < 0 || targetIndex >= _quickCopyButtons.Count)
        {
            return;
        }

        try
        {
            if (!_repository.MoveQuickCopyButton(quickCopyButton.Id, offset))
            {
                return;
            }

            _quickCopyButtons.Move(currentIndex, targetIndex);
            UpdateQuickCopyButtonMoveControls();
        }
        catch (Exception exception)
        {
            ShowDatabaseError(exception);
        }
    }

    private void AddQuickCopyButtonModel(QuickCopyButtonData data)
    {
        var articles = _treeNodes.SelectMany(document => document.EnumerateArticles()).ToList();
        var quickCopyButton = new QuickCopyButton(data.Id, articles, data.ArticleIds);
        quickCopyButton.SelectionChanged += QuickCopyButton_SelectionChanged;
        _quickCopyButtons.Add(quickCopyButton);
    }

    private void SelectQuickCopyButton(QuickCopyButton? quickCopyButton)
    {
        _selectedQuickCopyButton = quickCopyButton;
        foreach (var button in _quickCopyButtons)
        {
            button.IsSelectedForEditing = ReferenceEquals(button, quickCopyButton);
        }

        QuickCopyArticleFilterTextBox.Text = string.Empty;
        QuickCopySelectedButtonText.Text = quickCopyButton is null
            ? string.Empty
            : $"Статьи в кнопке: {quickCopyButton.Caption}";
        DeleteQuickCopyButtonControl.IsEnabled = quickCopyButton is not null;
        UpdateQuickCopyButtonMoveControls();
        var hasArticles = quickCopyButton?.ArticleOptions.Count > 0;
        QuickCopyArticleFilterTextBox.IsEnabled = hasArticles;
        QuickCopyArticleFilterTextBox.Visibility = hasArticles == true
            ? Visibility.Visible
            : Visibility.Collapsed;
        QuickCopyEditorArticlesList.ItemsSource = null;
        _quickCopyArticlesView = null;

        if (quickCopyButton is not null)
        {
            _quickCopyArticlesView = CollectionViewSource.GetDefaultView(quickCopyButton.ArticleOptions);
            _quickCopyArticlesView.Filter = QuickCopyArticleMatchesFilter;
            QuickCopyEditorArticlesList.ItemsSource = _quickCopyArticlesView;
        }

        UpdateQuickCopyEditorHint();
    }

    private void UpdateQuickCopyButtonMoveControls()
    {
        var buttonIndex = _selectedQuickCopyButton is null
            ? -1
            : _quickCopyButtons.IndexOf(_selectedQuickCopyButton);
        MoveQuickCopyButtonLeftControl.IsEnabled = _isEditMode && buttonIndex > 0;
        MoveQuickCopyButtonRightControl.IsEnabled = _isEditMode &&
            buttonIndex >= 0 &&
            buttonIndex < _quickCopyButtons.Count - 1;
    }

    private bool QuickCopyArticleMatchesFilter(object item)
    {
        if (item is not QuickCopyArticleOption option)
        {
            return false;
        }

        var filter = QuickCopyArticleFilterTextBox.Text.Trim();
        return filter.Length == 0 || option.Caption.Contains(filter, StringComparison.CurrentCultureIgnoreCase);
    }

    private void QuickCopyArticleFilterTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _quickCopyArticlesView?.Refresh();
        UpdateQuickCopyEditorHint();
    }

    private void UpdateQuickCopyEditorHint()
    {
        var articleCount = _selectedQuickCopyButton?.ArticleOptions.Count ?? 0;
        var visibleArticleCount = _quickCopyArticlesView?.Cast<object>().Count() ?? 0;
        QuickCopyArticlesListBorder.Visibility = articleCount > 0
            ? Visibility.Visible
            : Visibility.Collapsed;

        if (_selectedQuickCopyButton is null)
        {
            QuickCopyEditorHintText.Text = _quickCopyButtons.Count == 0
                ? "Нажмите «+» выше, чтобы создать первую кнопку."
                : "Нажмите кнопку копирования сверху, чтобы настроить её состав.";
        }
        else if (articleCount == 0)
        {
            QuickCopyEditorHintText.Text = "Добавьте статьи в рабочей области, чтобы настроить состав кнопки.";
        }
        else if (visibleArticleCount == 0)
        {
            QuickCopyEditorHintText.Text = "По этому фильтру статьи не найдены.";
        }
        else
        {
            QuickCopyEditorHintText.Text = string.Empty;
        }

        QuickCopyEditorHintText.Visibility = string.IsNullOrEmpty(QuickCopyEditorHintText.Text)
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private void CloseQuickCopyEditorButton_Click(object sender, RoutedEventArgs e)
    {
        _isQuickCopyEditorOpen = false;
        UpdateModePanels();
    }

    private void QuickCopyButton_SelectionChanged(object? sender, EventArgs e)
    {
        if (sender is not QuickCopyButton quickCopyButton)
        {
            return;
        }

        try
        {
            _repository.SaveQuickCopyButtonArticles(quickCopyButton.Id, quickCopyButton.SelectedArticleIds);
            quickCopyButton.AcceptSelection();
            if (ReferenceEquals(_selectedQuickCopyButton, quickCopyButton))
            {
                QuickCopySelectedButtonText.Text = $"Статьи в кнопке: {quickCopyButton.Caption}";
            }
            UpdateQuickCopyVisibility();
        }
        catch (Exception exception)
        {
            quickCopyButton.RestoreSavedSelection();
            UpdateQuickCopyVisibility();
            ShowDatabaseError(exception);
        }
    }

    private void RefreshQuickCopyArticleOptions()
    {
        var articles = _treeNodes.SelectMany(document => document.EnumerateArticles()).ToList();
        foreach (var quickCopyButton in _quickCopyButtons)
        {
            quickCopyButton.RefreshArticleOptions(articles);
        }

        if (_selectedQuickCopyButton is not null)
        {
            SelectQuickCopyButton(_selectedQuickCopyButton);
        }

        UpdateQuickCopyVisibility();
    }

    private void CopyTextToClipboard(string text)
    {
        try
        {
            Clipboard.SetText(text);
        }
        catch (Exception exception)
        {
            DialogService.Show(this,
                $"Не удалось скопировать данные статьи в буфер обмена.\n\n{exception.Message}",
                "Ошибка буфера обмена",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private void UpdateQuickCopyVisibility()
    {
        var articleCount = _treeNodes.Sum(document => document.EnumerateArticles().Count());
        var configuredButtonCount = _quickCopyButtons.Count(button => button.HasArticles);
        var isQuickCopyBarVisible = configuredButtonCount > 0 ||
                                    (_isEditMode && (articleCount > 0 || _quickCopyButtons.Count > 0));
        QuickCopyBar.Visibility = isQuickCopyBarVisible
            ? Visibility.Visible
            : Visibility.Collapsed;
        QuickCopyButtonsPanel.Tag = _isEditMode;
        AddQuickCopyButtonControl.IsEnabled = articleCount > 0;
        AddQuickCopyButtonControl.Visibility = _isEditMode && isQuickCopyBarVisible
            ? Visibility.Visible
            : Visibility.Collapsed;
        UpdateQuickCopyEditorHint();
    }

    private void WorkspaceModeToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingModeControls)
        {
            return;
        }

        var requestedEditMode = EditModeToggleButton.IsChecked == true;
        if (requestedEditMode == _isEditMode)
        {
            return;
        }

        if (!requestedEditMode && _isDirty && !TryLeaveCurrentNode())
        {
            UpdateModeControls();
            return;
        }

        if (!requestedEditMode)
        {
            _isQuickCopyEditorOpen = false;
            SelectQuickCopyButton(null);
        }

        _isEditMode = requestedEditMode;
        UpdateModePanels();
        UpdateModeControls();
        SetEditorNode(_selectedNode);
        UpdateQuickCopyVisibility();
        SaveAppSettings();
    }

    private void UpdateModePanels()
    {
        AddDocumentButton.Visibility = _isEditMode ? Visibility.Visible : Visibility.Collapsed;
        EditActionsPanel.Visibility = _isEditMode ? Visibility.Visible : Visibility.Collapsed;
        ViewPanel.Visibility = _isEditMode ? Visibility.Collapsed : Visibility.Visible;
        var showQuickCopyEditor = _isEditMode && _isQuickCopyEditorOpen;
        EditPanel.Visibility = _isEditMode && !showQuickCopyEditor
            ? Visibility.Visible
            : Visibility.Collapsed;
        QuickCopyEditorPanel.Visibility = showQuickCopyEditor
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void DetailsPanelToggleButton_Click(object sender, RoutedEventArgs e)
    {
        _isDetailsPanelVisible = !_isDetailsPanelVisible;
        DetailsPanelContainer.Visibility = _isDetailsPanelVisible
            ? Visibility.Visible
            : Visibility.Collapsed;
        DetailsPanelColumnDefinition.MinWidth = _isDetailsPanelVisible ? 300 : 0;
        DetailsPanelColumnDefinition.Width = _isDetailsPanelVisible
            ? new GridLength(1.8, GridUnitType.Star)
            : new GridLength(0);
        DetailsPanelToggleButton.Content = _isDetailsPanelVisible ? "›" : "‹";
        DetailsPanelToggleButton.ToolTip = _isDetailsPanelVisible
            ? "Скрыть просмотр или редактор"
            : "Показать просмотр или редактор";
        DetailsPanelToggleButton.SetCurrentValue(
            System.Windows.Automation.AutomationProperties.NameProperty,
            _isDetailsPanelVisible
                ? "Скрыть панель просмотра и редактирования"
                : "Показать панель просмотра и редактирования");
    }

    private void UpdateModeControls()
    {
        _isUpdatingModeControls = true;
        EditModeToggleButton.IsChecked = _isEditMode;
        EditModeToggleButton.ToolTip = _isEditMode
            ? "Переключить в режим просмотра"
            : "Включить режим редактирования";
        _isUpdatingModeControls = false;
    }

    private void UpdateViewNode(ArticleNode? node)
    {
        var hasNode = node is not null;
        var isArticle = node?.DocumentId is not null;
        var title = node is null
            ? "Выберите запись"
            : !isArticle && !string.IsNullOrWhiteSpace(node.ShortName)
                ? $"{node.Name} ({node.ShortName})"
                : node.Name;
        var documentLink = !isArticle ? node?.DocumentLink.Trim() : null;
        ViewTitleText.Inlines.Clear();
        if (!isArticle && TryCreateWebUri(documentLink, out var documentUri))
        {
            var titleLink = new Hyperlink(new Run(title))
            {
                NavigateUri = documentUri,
                Foreground = ViewTitleText.Foreground,
                TextDecorations = new TextDecorationCollection()
            };
            titleLink.RequestNavigate += ViewLink_RequestNavigate;
            ViewTitleText.Inlines.Add(titleLink);
        }
        else
        {
            ViewTitleText.Inlines.Add(new Run(title));
        }

        ViewTitleText.Visibility = isArticle ? Visibility.Collapsed : Visibility.Visible;
        ViewDocumentTitlePanel.Visibility = isArticle ? Visibility.Collapsed : Visibility.Visible;
        ViewEmptyHint.Visibility = hasNode ? Visibility.Collapsed : Visibility.Visible;
        var articleTitle = node is null
            ? string.Empty
            : node.TreeCopyLabel;
        var articleLink = isArticle ? node?.ArticleLink.Trim() : null;
        ViewArticleNumberText.Inlines.Clear();
        if (isArticle && TryCreateWebUri(articleLink, out var articleUri))
        {
            var articleTitleLink = new Hyperlink(new Run(articleTitle))
            {
                NavigateUri = articleUri,
                Foreground = ViewArticleNumberText.Foreground,
                TextDecorations = new TextDecorationCollection()
            };
            articleTitleLink.RequestNavigate += ViewLink_RequestNavigate;
            ViewArticleNumberText.Inlines.Add(articleTitleLink);
        }
        else
        {
            ViewArticleNumberText.Inlines.Add(new Run(articleTitle));
        }

        ViewContentPanel.Visibility = isArticle ? Visibility.Visible : Visibility.Collapsed;
        ViewContentText.Text = node?.Body ?? string.Empty;
        var showArticleDetails = isArticle && node!.Children.Count == 0;
        var hasWeaponLicense = showArticleDetails && node!.UsesWeaponLicense && node!.WeaponLicenseConfiscated;
        var hasDriverLicense = showArticleDetails && node!.UsesDriverLicense && node!.DriverLicenseConfiscated;
        var hasHuntingLicense = showArticleDetails && node!.UsesHuntingLicense && node!.HuntingLicenseConfiscated;
        var hasWaterTransportLicense = showArticleDetails && node!.UsesWaterTransportLicense && node!.WaterTransportLicenseConfiscated;
        var hasAirTransportLicense = showArticleDetails && node!.UsesAirTransportLicense && node!.AirTransportLicenseConfiscated;
        var hasAttorneyLicense = showArticleDetails && node!.UsesAttorneyLicense && node!.AttorneyLicenseConfiscated;
        var hasConfiscatedLicense = hasWeaponLicense || hasDriverLicense || hasHuntingLicense ||
                                    hasWaterTransportLicense || hasAirTransportLicense || hasAttorneyLicense;
        ViewWeaponLicenseIcon.Visibility = hasWeaponLicense ? Visibility.Visible : Visibility.Collapsed;
        ViewDriverLicenseIcon.Visibility = hasDriverLicense ? Visibility.Visible : Visibility.Collapsed;
        ViewHuntingLicenseIcon.Visibility = hasHuntingLicense ? Visibility.Visible : Visibility.Collapsed;
        ViewWaterTransportLicenseIcon.Visibility = hasWaterTransportLicense ? Visibility.Visible : Visibility.Collapsed;
        ViewAirTransportLicenseIcon.Visibility = hasAirTransportLicense ? Visibility.Visible : Visibility.Collapsed;
        ViewAttorneyLicenseIcon.Visibility = hasAttorneyLicense ? Visibility.Visible : Visibility.Collapsed;
        ViewLicensesPanel.Visibility = hasConfiscatedLicense
            ? Visibility.Visible
            : Visibility.Collapsed;
        ViewMetadataPanel.Visibility = isArticle ? Visibility.Visible : Visibility.Collapsed;
        var isSubarticle = node?.ParentArticleId is not null;
        ViewArticleNumberIcon.Visibility = isArticle && !isSubarticle
            ? Visibility.Visible
            : Visibility.Collapsed;
        ViewSubarticleNumberIcon.Visibility = isArticle && isSubarticle
            ? Visibility.Visible
            : Visibility.Collapsed;
        ViewMetadataPanel.Margin = isArticle ? new Thickness(0) : new Thickness(0, 10, 0, 0);

        var hasType = isArticle && node!.UsesArticleType && !string.IsNullOrWhiteSpace(node.ArticleType);
        ViewArticleTypeBadges.Visibility = hasType ? Visibility.Visible : Visibility.Collapsed;
        ViewArticleTypeBadges.ItemsSource = hasType
            ? ArticleTypeCatalog.GetOrderedTypes(node!.ArticleType)
            : null;
        var showArticleRating = showArticleDetails && node!.UsesRating;
        ViewStarsDisplay.Visibility = showArticleRating ? Visibility.Visible : Visibility.Collapsed;

        var starTextBlocks = new[] { ViewStar1, ViewStar2, ViewStar3, ViewStar4, ViewStar5 };
        for (var index = 0; index < starTextBlocks.Length; index++)
        {
            var isFilled = node?.Stars is int stars && index < stars;
            starTextBlocks[index].Text = isFilled ? "★" : "☆";
            starTextBlocks[index].Foreground = isFilled
                ? Brushes.Gold
                : new SolidColorBrush(Color.FromRgb(135, 149, 169));
        }

        var usesPenalties = showArticleDetails && node!.UsesPenalties;
        var arrest = node?.Arrest ?? string.Empty;
        var fine = node?.Fine ?? string.Empty;
        var hasArrest = usesPenalties && !string.IsNullOrWhiteSpace(arrest);
        var hasStars = showArticleRating && node?.Stars is not null;
        var hasFine = usesPenalties && !string.IsNullOrWhiteSpace(fine);
        ViewArrestPanel.Visibility = hasArrest || hasStars
            ? Visibility.Visible
            : Visibility.Collapsed;
        ViewArrestLabel.Visibility = hasArrest ? Visibility.Visible : Visibility.Collapsed;
        ViewArrestText.Visibility = hasArrest ? Visibility.Visible : Visibility.Collapsed;
        ViewArrestText.Text = arrest;
        ViewFinePanel.Visibility = hasFine ? Visibility.Visible : Visibility.Collapsed;
        ViewFineText.Text = fine;

    }

    private void ViewLink_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        if (!TryCreateWebUri(e.Uri?.OriginalString, out var uri))
        {
            e.Handled = true;
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception exception)
        {
            DialogService.Show(this,
                $"Не удалось открыть ссылку: {exception.Message}",
                "Ошибка открытия ссылки",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }

        e.Handled = true;
    }

    private static bool TryCreateWebUri(string? value, out Uri uri)
    {
        if (Uri.TryCreate(value, UriKind.Absolute, out var parsed) &&
            (parsed.Scheme == Uri.UriSchemeHttp || parsed.Scheme == Uri.UriSchemeHttps))
        {
            uri = parsed;
            return true;
        }

        uri = null!;
        return false;
    }

    private void SaveAppSettings()
    {
        _appSettings = new AppSettings(
            AlwaysOnTop: Topmost,
            Opacity: Math.Clamp(Opacity, 0.5, 1.0),
            EditMode: _isEditMode,
            WindowWidth: GetWindowWidthForSettings(),
            WindowHeight: GetWindowHeightForSettings(),
            WindowLeft: GetWindowLeftForSettings(),
            WindowTop: GetWindowTopForSettings(),
            TopmostHotkey: _appSettings.TopmostHotkey,
            MinimizeRestoreHotkey: _appSettings.MinimizeRestoreHotkey);

        try
        {
            _repository.SaveSettings(_appSettings);
        }
        catch (Exception exception)
        {
            ShowDatabaseError(exception);
        }
    }

    private double GetWindowWidthForSettings()
    {
        var width = WindowState == WindowState.Normal ? ActualWidth : RestoreBounds.Width;
        return double.IsFinite(width) && width >= MinWidth ? width : Width;
    }

    private double GetWindowHeightForSettings()
    {
        var height = WindowState == WindowState.Normal ? ActualHeight : RestoreBounds.Height;
        return double.IsFinite(height) && height >= MinHeight ? height : Height;
    }

    private double? GetWindowLeftForSettings()
    {
        var left = WindowState == WindowState.Normal ? Left : RestoreBounds.Left;
        return double.IsFinite(left) ? left : _appSettings.WindowLeft;
    }

    private double? GetWindowTopForSettings()
    {
        var top = WindowState == WindowState.Normal ? Top : RestoreBounds.Top;
        return double.IsFinite(top) ? top : _appSettings.WindowTop;
    }

    private void RestoreWindowPosition()
    {
        if (_appSettings.WindowLeft is not double savedLeft ||
            _appSettings.WindowTop is not double savedTop ||
            !double.IsFinite(savedLeft) ||
            !double.IsFinite(savedTop))
        {
            return;
        }

        var virtualLeft = SystemParameters.VirtualScreenLeft;
        var virtualTop = SystemParameters.VirtualScreenTop;
        var virtualWidth = SystemParameters.VirtualScreenWidth;
        var virtualHeight = SystemParameters.VirtualScreenHeight;
        if (!double.IsFinite(virtualLeft) ||
            !double.IsFinite(virtualTop) ||
            !double.IsFinite(virtualWidth) ||
            !double.IsFinite(virtualHeight) ||
            virtualWidth <= 0 ||
            virtualHeight <= 0)
        {
            var workArea = SystemParameters.WorkArea;
            virtualLeft = workArea.Left;
            virtualTop = workArea.Top;
            virtualWidth = workArea.Width;
            virtualHeight = workArea.Height;
        }

        if (virtualWidth <= 0 || virtualHeight <= 0)
        {
            return;
        }

        var maxLeft = Math.Max(virtualLeft, virtualLeft + virtualWidth - Width);
        var maxTop = Math.Max(virtualTop, virtualTop + virtualHeight - Height);
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = Math.Clamp(savedLeft, virtualLeft, maxLeft);
        Top = Math.Clamp(savedTop, virtualTop, maxTop);
    }

    private void Window_LocationChanged(object? sender, EventArgs e)
    {
        ScheduleWindowGeometrySave();
    }

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        ScheduleWindowGeometrySave();
    }

    private void ScheduleWindowGeometrySave()
    {
        if (!IsLoaded)
        {
            return;
        }

        _windowGeometrySaveTimer.Stop();
        _windowGeometrySaveTimer.Start();
    }

    private void WindowGeometrySaveTimer_Tick(object? sender, EventArgs e)
    {
        _windowGeometrySaveTimer.Stop();
        SaveAppSettings();
    }

    private void ExportDatabaseButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isDirty && !SaveCurrentNode())
        {
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "Экспорт базы в JSON",
            Filter = "Файл JSON (*.json)|*.json",
            DefaultExt = ".json",
            AddExtension = true,
            FileName = $"assistent-export-{DateTime.Now:yyyy-MM-dd}.json",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            OverwritePrompt = true
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            var json = _repository.ExportToJson();
            File.WriteAllText(dialog.FileName, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            DialogService.Show(this,
                $"Данные экспортированы в JSON-файл:\n{dialog.FileName}",
                "Экспорт завершён",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception exception)
        {
            DialogService.Show(this,
                $"Не удалось экспортировать базу в JSON-файл.\n\n{exception.Message}",
                "Ошибка экспорта",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private void ImportDatabaseButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isDirty && !SaveCurrentNode())
        {
            return;
        }

        var dialog = new OpenFileDialog
        {
            Title = "Импорт документов и статей из JSON",
            Filter = "Файл JSON (*.json)|*.json",
            CheckFileExists = true,
            Multiselect = false
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            var json = File.ReadAllText(dialog.FileName);
            var result = _repository.ImportFromJson(json);
            ReloadTreeAfterImport();
            DialogService.Show(this,
                $"Импорт завершён.\nДобавлено документов: {result.DocumentsCreated}.\nДобавлено статей: {result.ArticlesCreated}.",
                "Импорт JSON",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception exception)
        {
            DialogService.Show(this,
                $"Не удалось импортировать JSON-файл.\n\n{exception.Message}",
                "Ошибка импорта",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private void ReloadTreeAfterImport()
    {
        var selectedId = _selectedNode?.Id;
        var selectedDocumentId = _selectedNode?.DocumentId;
        var selectedContextDocumentId = _selectedDocument?.Id;

        SetSelectedDocument(null);
        _treeNodes.Clear();
        foreach (var document in _repository.LoadTree())
        {
            _treeNodes.Add(document);
        }
        ArticleNode? selectedNode = null;
        if (selectedDocumentId is long documentId)
        {
            var selectedDocument = _treeNodes.FirstOrDefault(document => document.Id == documentId);
            selectedNode = selectedId is long articleId
                ? selectedDocument?.EnumerateArticles().FirstOrDefault(article => article.Id == articleId)
                : null;
        }
        else if (selectedId is long documentNodeId)
        {
            selectedNode = _treeNodes.FirstOrDefault(document => document.Id == documentNodeId);
        }
        else if (selectedContextDocumentId is long contextDocumentId)
        {
            selectedNode = _treeNodes.FirstOrDefault(document => document.Id == contextDocumentId);
        }

        selectedNode ??= _treeNodes.FirstOrDefault();
        if (selectedNode is not null)
        {
            SelectTreeItem(selectedNode);
            SetEditorNode(selectedNode);
        }
        else
        {
            SetEditorNode(null);
        }
        RefreshQuickCopyArticleOptions();

        if (!string.IsNullOrWhiteSpace(TreeFilterTextBox.Text))
        {
            ApplyTreeFilter();
        }
        else
        {
            UpdateEmptyTreeState();
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void WindowSizeToggleButton_Click(object sender, RoutedEventArgs e)
    {
        ToggleWindowSize();
    }

    private void ToggleWindowSize()
    {
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
    }

    private void Window_StateChanged(object? sender, EventArgs e)
    {
        if (WindowState != WindowState.Minimized)
        {
            _windowStateBeforeMinimize = WindowState;
        }

        var isMaximized = WindowState == WindowState.Maximized;
        var icon = isMaximized ? "\uE923" : "\uE922";
        var description = isMaximized ? "Восстановить размер окна" : "Развернуть окно";

        WindowSizeToggleButton.Content = icon;
        WindowSizeToggleButton.ToolTip = description;
        System.Windows.Automation.AutomationProperties.SetName(WindowSizeToggleButton, description);
        WindowFrameBorder.BorderThickness = isMaximized ? new Thickness(0) : new Thickness(1);
        WindowFrameBorder.CornerRadius = new CornerRadius(isMaximized ? 0 : 12);
        WindowHeaderBorder.CornerRadius = isMaximized
            ? new CornerRadius(0)
            : new CornerRadius(11, 11, 0, 0);
    }

    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (_hotkeyBeingCaptured is GlobalHotkeyAction action)
        {
            CaptureHotkey(action, e);
            return;
        }

        if (e.Key == System.Windows.Input.Key.Escape && SettingsPanel.Visibility == Visibility.Visible)
        {
            SettingsToggleButton_Click(SettingsToggleButton, new RoutedEventArgs());
            e.Handled = true;
            return;
        }

        if (e.Key == System.Windows.Input.Key.Escape && _isQuickCopyEditorOpen)
        {
            _isQuickCopyEditorOpen = false;
            UpdateModePanels();
            e.Handled = true;
            return;
        }

        if (e.Key == System.Windows.Input.Key.S &&
            System.Windows.Input.Keyboard.Modifiers.HasFlag(System.Windows.Input.ModifierKeys.Control) &&
            _isEditMode &&
            _selectedNode is not null)
        {
            SaveCurrentNode();
            e.Handled = true;
        }
    }

    private void AddDocumentButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_isEditMode)
        {
            return;
        }

        if (!TryLeaveCurrentNode())
        {
            return;
        }

        TreeFilterTextBox.Clear();
        ApplyTreeFilter();

        try
        {
            var document = _repository.AddDocument();
            _treeNodes.Add(document);
            UpdateEmptyTreeState();
            SelectNodeForEditing(document);
            NameTextBox.Focus();
            NameTextBox.SelectAll();
        }
        catch (Exception exception)
        {
            ShowDatabaseError(exception);
        }
    }

    private void AddArticleButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_isEditMode)
        {
            return;
        }

        if (!TryLeaveCurrentNode())
        {
            return;
        }

        if (_selectedNode?.ParentArticleId is not null)
        {
            return;
        }

        var document = GetSelectedDocument();
        if (document is null)
        {
            return;
        }

        var parentArticle = _selectedNode?.DocumentId is not null ? _selectedNode : null;

        try
        {
            TreeFilterTextBox.Clear();
            ApplyTreeFilter();
            document.IsExpanded = true;
            var article = _repository.AddArticle(document.Id, parentArticle?.Id,
                document.UsesArticleType, document.UsesPenalties, document.UsesRating,
                document.UsesWeaponLicense, document.UsesDriverLicense, document.UsesHuntingLicense,
                document.UsesWaterTransportLicense, document.UsesAirTransportLicense, document.UsesAttorneyLicense);
            if (parentArticle is not null)
            {
                ClearSubarticleParentDetails(parentArticle);
            }

            article.DocumentShortName = string.IsNullOrWhiteSpace(document.ShortName)
                ? document.Name
                : document.ShortName;
            article.ParentArticleNumber = parentArticle?.ArticleNumber ?? string.Empty;
            var parentNode = parentArticle ?? document;
            parentNode.Children.Add(article);
            parentNode.IsExpanded = true;
            RefreshQuickCopyArticleOptions();
            SelectNodeForEditing(article);
            ArticleNumberTextBox.Focus();
            ArticleNumberTextBox.SelectAll();
        }
        catch (Exception exception)
        {
            ShowDatabaseError(exception);
        }
    }

    private static void ClearSubarticleParentDetails(ArticleNode article)
    {
        article.Stars = null;
        article.Arrest = string.Empty;
        article.Fine = string.Empty;
        article.WeaponLicenseConfiscated = false;
        article.DriverLicenseConfiscated = false;
        article.HuntingLicenseConfiscated = false;
        article.WaterTransportLicenseConfiscated = false;
        article.AirTransportLicenseConfiscated = false;
        article.AttorneyLicenseConfiscated = false;
    }

    private void MoveNodeUpButton_Click(object sender, RoutedEventArgs e)
    {
        MoveSelectedNode(-1);
    }

    private void MoveNodeDownButton_Click(object sender, RoutedEventArgs e)
    {
        MoveSelectedNode(1);
    }

    private void MoveSelectedNode(int offset)
    {
        if (!_isEditMode || _selectedNode is null)
        {
            return;
        }

        var isDocument = _selectedNode.DocumentId is null;
        var document = isDocument
            ? null
            : _treeNodes.FirstOrDefault(item => item.Id == _selectedNode.DocumentId);
        if (!isDocument && document is null)
        {
            return;
        }

        var siblings = isDocument
            ? _treeNodes
            : GetArticleSiblings(_selectedNode, document!);
        var currentIndex = siblings.IndexOf(_selectedNode);
        var targetIndex = currentIndex + offset;
        if (currentIndex < 0 || targetIndex < 0 || targetIndex >= siblings.Count)
        {
            return;
        }

        try
        {
            var moved = isDocument
                ? _repository.MoveDocument(_selectedNode.Id, offset)
                : _repository.MoveArticle(document!.Id, _selectedNode.ParentArticleId,
                    _selectedNode.Id, offset);
            if (!moved)
            {
                return;
            }

            var wasRestoringSelection = _isRestoringSelection;
            _isRestoringSelection = true;
            try
            {
                siblings.Move(currentIndex, targetIndex);
                if (isDocument)
                {
                    _documentsView?.Refresh();
                }
            }
            finally
            {
                _isRestoringSelection = wasRestoringSelection;
            }

            RefreshQuickCopyArticleOptions();
            if (document is not null)
            {
                document.IsExpanded = true;
            }

            SelectTreeItem(_selectedNode);
            UpdateSelectedNodeMoveButtons();
        }
        catch (Exception exception)
        {
            ShowDatabaseError(exception);
        }
    }

    private void UpdateSelectedNodeMoveButtons()
    {
        if (_selectedNode is null)
        {
            MoveNodeUpButton.IsEnabled = false;
            MoveNodeDownButton.IsEnabled = false;
            return;
        }

        if (_selectedNode.DocumentId is null)
        {
            var documentIndex = _treeNodes.IndexOf(_selectedNode);
            MoveNodeUpButton.IsEnabled = _isEditMode && documentIndex > 0;
            MoveNodeDownButton.IsEnabled = _isEditMode &&
                documentIndex >= 0 &&
                documentIndex < _treeNodes.Count - 1;
            return;
        }

        var document = _treeNodes.FirstOrDefault(item => item.Id == _selectedNode.DocumentId.Value);
        var siblings = document is null ? null : GetArticleSiblings(_selectedNode, document);
        var articleIndex = siblings?.IndexOf(_selectedNode) ?? -1;
        MoveNodeUpButton.IsEnabled = _isEditMode && articleIndex > 0;
        MoveNodeDownButton.IsEnabled = _isEditMode &&
            siblings is not null &&
            articleIndex >= 0 &&
            articleIndex < siblings.Count - 1;
    }

    private void ArticleTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (_isRestoringSelection || e.NewValue is not ArticleNode nextNode)
        {
            return;
        }

        if (ReferenceEquals(nextNode, _selectedNode))
        {
            return;
        }

        var previousNode = _selectedNode;
        if (!TryLeaveCurrentNode())
        {
            if (previousNode is not null)
            {
                Dispatcher.BeginInvoke(new Action(() => SelectTreeItem(previousNode)));
            }

            return;
        }

        if (nextNode.DocumentId is long documentId)
        {
            var document = _treeNodes.FirstOrDefault(item => item.Id == documentId);
            if (document is not null && !ReferenceEquals(document, _selectedDocument))
            {
                SetSelectedDocument(document, preserveTreeSelection: _showAllDocumentsInArticleTree);
            }
        }
        else
        {
            SetSelectedDocument(nextNode, preserveTreeSelection: _showAllDocumentsInArticleTree);
        }

        SetEditorNode(nextNode);
    }

    private void DocumentList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isRestoringSelection || DocumentList.SelectedItem is not ArticleNode document ||
            ReferenceEquals(document, _selectedDocument))
        {
            return;
        }

        var previousDocument = _selectedDocument;
        if (!TryLeaveCurrentNode())
        {
            var wasRestoringSelection = _isRestoringSelection;
            _isRestoringSelection = true;
            try
            {
                DocumentList.SelectedItem = previousDocument;
            }
            finally
            {
                _isRestoringSelection = wasRestoringSelection;
            }
            return;
        }

        SetSelectedDocument(document);
        SetEditorNode(document);
    }

    private void DocumentList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject originalSource ||
            ItemsControl.ContainerFromElement(DocumentList, originalSource) is not ListBoxItem item ||
            item.DataContext is not ArticleNode document ||
            !ReferenceEquals(DocumentList.SelectedItem, document) ||
            !ReferenceEquals(_selectedDocument, document))
        {
            return;
        }

        if (!TryLeaveCurrentNode())
        {
            return;
        }

        SetSelectedDocument(document);
        SetEditorNode(document);
    }

    private void DocumentNameModeButton_Click(object sender, RoutedEventArgs e)
    {
        _showFullDocumentNames = !_showFullDocumentNames;
        DocumentsPanelTitle.Visibility = _showFullDocumentNames
            ? Visibility.Visible
            : Visibility.Collapsed;
        Grid.SetColumn(DocumentNameModeButton, _showFullDocumentNames ? 1 : 0);
        Grid.SetColumnSpan(DocumentNameModeButton, _showFullDocumentNames ? 1 : 2);
        DocumentNameModeButton.HorizontalAlignment = _showFullDocumentNames
            ? HorizontalAlignment.Right
            : HorizontalAlignment.Left;
        DocumentNameModeButton.Tag = _showFullDocumentNames ? null : "Circle";
        DocumentNameModeButton.Width = _showFullDocumentNames ? 32 : 36;
        DocumentNameModeButton.Height = _showFullDocumentNames ? 32 : 36;
        if (_showFullDocumentNames)
        {
            DocumentList.ItemTemplate = (DataTemplate)DocumentList.Resources["FullDocumentTemplate"];
        }
        else
        {
            DocumentList.ItemTemplate = (DataTemplate)DocumentList.Resources["CompactDocumentTemplate"];
        }
        DocumentList.ItemContainerStyle = (Style)DocumentList.Resources[
            _showFullDocumentNames ? "FullDocumentItemContainerStyle" : "CompactDocumentItemContainerStyle"];

        DocumentList.Tag = _showFullDocumentNames
            ? FullDocumentSectionMaxWidth
            : CompactDocumentItemMaxWidth;
        DocumentColumnDefinition.MaxWidth = _showFullDocumentNames
            ? FullDocumentSectionMaxWidth
            : double.PositiveInfinity;
        DocumentColumnDefinition.Width = new GridLength(
            _showFullDocumentNames ? FullDocumentSectionMaxWidth : CompactDocumentItemMaxWidth + 24);
        AddDocumentButton.HorizontalAlignment = _showFullDocumentNames
            ? HorizontalAlignment.Stretch
            : HorizontalAlignment.Left;
        AddDocumentButton.Margin = _showFullDocumentNames
            ? new Thickness(10, 0, 10, 10)
            : new Thickness(10, 0, 7, 10);
        AddDocumentButton.Tag = _showFullDocumentNames ? null : "Circle";
        AddDocumentButton.Content = _showFullDocumentNames ? "＋  Документ" : "＋";
        AddDocumentButton.Width = _showFullDocumentNames ? double.NaN : 36;
        AddDocumentButton.Height = _showFullDocumentNames ? 32 : 36;
        AddDocumentButton.Padding = _showFullDocumentNames ? new Thickness(10, 6, 10, 6) : new Thickness(0);

        DocumentNameModeButton.ToolTip = _showFullDocumentNames
            ? "Полная форма. Нажмите, чтобы показать краткие названия"
            : "Краткая форма. Нажмите, чтобы показать полные названия";
    }

    private void SetSelectedDocument(ArticleNode? document, bool preserveTreeSelection = false)
    {
        var documentChanged = !ReferenceEquals(_selectedDocument, document);
        var wasRestoringSelection = _isRestoringSelection;
        _isRestoringSelection = true;
        try
        {
            _selectedDocument = document;
            SelectDocumentListItem(document);

            if (!preserveTreeSelection &&
                ArticleTree.SelectedItem is ArticleNode selectedArticle &&
                FindRealizedTreeItemContainer(ArticleTree, selectedArticle) is { } selectedContainer)
            {
                selectedContainer.IsSelected = false;
            }

            if (documentChanged)
            {
                IEnumerable? articleTreeItemsSource = _showAllDocumentsInArticleTree
                    ? _articleTreeDocumentsView
                    : document?.Children;
                if (!ReferenceEquals(ArticleTree.ItemsSource, articleTreeItemsSource))
                {
                    ArticleTree.ItemsSource = null;
                    ArticleTree.ItemsSource = articleTreeItemsSource;
                }
            }
        }
        finally
        {
            _isRestoringSelection = wasRestoringSelection;
        }

        UpdateEmptyTreeState();
        UpdateArticleTypeColumnVisibility();
    }

    private void UpdateArticleTypeColumnVisibility()
    {
        var hasArticleTypes = _showAllDocumentsInArticleTree
            ? _articleTreeDocumentsView?.Cast<ArticleNode>().Any(document => document.UsesArticleType) == true
            : _selectedDocument?.UsesArticleType == true;

        ArticleTypeColumnHeader.Visibility = hasArticleTypes
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void SelectDocumentListItem(ArticleNode? document)
    {
        if (ReferenceEquals(DocumentList.SelectedItem, document))
        {
            return;
        }

        var wasRestoringSelection = _isRestoringSelection;
        _isRestoringSelection = true;
        try
        {
            DocumentList.SelectedItem = document;
        }
        finally
        {
            _isRestoringSelection = wasRestoringSelection;
        }
    }

    private void TreeFilterTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        ClearTreeFilterButton.Visibility = string.IsNullOrEmpty(TreeFilterTextBox.Text)
            ? Visibility.Collapsed
            : Visibility.Visible;
        _treeFilterTimer.Stop();
        _treeFilterTimer.Start();
    }

    private void ClearTreeFilterButton_Click(object sender, RoutedEventArgs e)
    {
        TreeFilterTextBox.Clear();
        TreeFilterTextBox.Focus();
        ApplyTreeFilter();
    }

    private void TreeFilterTimer_Tick(object? sender, EventArgs e)
    {
        _treeFilterTimer.Stop();
        ApplyTreeFilter();
    }

    private void UsesArticleTypeCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        MarkEditorDirty();
    }

    private void UsesPenaltiesCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        MarkEditorDirty();
    }

    private void UsesRatingCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        MarkEditorDirty();
    }

    private void UsesLicenseTypeCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        MarkEditorDirty();
    }

    private void ApplyTreeFilter()
    {
        _treeFilterTimer.Stop();
        if (_documentsView is null)
        {
            return;
        }

        var filterGroups = TreeFilterTextBox.Text
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(group => group.Split(
                (char[]?)null,
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Where(group => group.Length > 0)
            .ToArray();
        var hasFilter = filterGroups.Length > 0;
        var matchCache = new Dictionary<ArticleNode, bool>();
        var subtreeMatchCache = new Dictionary<ArticleNode, bool>();

        bool MatchesCached(ArticleNode node)
        {
            if (matchCache.TryGetValue(node, out var matches))
            {
                return matches;
            }

            matches = MatchesTreeFilter(node, filterGroups);
            matchCache.Add(node, matches);
            return matches;
        }

        bool HasMatchingCached(ArticleNode article)
        {
            if (subtreeMatchCache.TryGetValue(article, out var hasMatch))
            {
                return hasMatch;
            }

            hasMatch = MatchesCached(article) || article.Children.Any(HasMatchingCached);
            subtreeMatchCache.Add(article, hasMatch);
            return hasMatch;
        }

        Predicate<object>? documentFilter = !hasFilter
            ? null
            : item => item is ArticleNode document &&
                      (MatchesCached(document) || document.Children.Any(HasMatchingCached));

        var wasRestoringSelection = _isRestoringSelection;
        _isRestoringSelection = true;

        try
        {
            foreach (var document in _treeNodes)
            {
                var documentMatches = hasFilter && MatchesCached(document);
                ApplyArticleFilter(document, filterGroups, documentMatches, MatchesCached, HasMatchingCached);

                if (hasFilter && (documentMatches || document.Children.Any(HasMatchingCached)))
                {
                    document.IsExpanded = true;
                }
            }

            _documentsView.Filter = documentFilter;
            if (_articleTreeDocumentsView is not null)
            {
                _articleTreeDocumentsView.Filter = documentFilter;
            }

            _showAllDocumentsInArticleTree = hasFilter;
            IEnumerable? articleTreeItemsSource = hasFilter
                ? _articleTreeDocumentsView
                : _selectedDocument?.Children;
            if (!ReferenceEquals(ArticleTree.ItemsSource, articleTreeItemsSource))
            {
                ArticleTree.ItemsSource = null;
                ArticleTree.ItemsSource = articleTreeItemsSource;
            }
        }
        finally
        {
            _isRestoringSelection = wasRestoringSelection;
        }

        UpdateEmptyTreeState();
        UpdateArticleTypeColumnVisibility();
        if (_selectedNode is not null &&
            IsTreeNodeVisible(_selectedNode, filterGroups, MatchesCached, HasMatchingCached))
        {
            if (_selectedNode.DocumentId is null)
            {
                if (!ReferenceEquals(DocumentList.SelectedItem, _selectedNode))
                {
                    SelectTreeItem(_selectedNode);
                }

                if (_showAllDocumentsInArticleTree && !ReferenceEquals(ArticleTree.SelectedItem, _selectedNode))
                {
                    SelectTreeItemIfRealized(_selectedNode);
                }
            }
            else
            {
                var document = _treeNodes.FirstOrDefault(item => item.Id == _selectedNode.DocumentId.Value);
                if (document is not null)
                {
                    SelectDocumentListItem(document);
                    if (!ReferenceEquals(_selectedDocument, document))
                    {
                        SetSelectedDocument(document, preserveTreeSelection: _showAllDocumentsInArticleTree);
                    }
                }

                if (!ReferenceEquals(ArticleTree.SelectedItem, _selectedNode))
                {
                    SelectTreeItemIfRealized(_selectedNode);
                }
            }
        }
    }

    private static void ApplyArticleFilter(
        ArticleNode parent,
        IReadOnlyList<string[]> filterGroups,
        bool includeAll,
        Func<ArticleNode, bool> matches,
        Func<ArticleNode, bool> hasMatching)
    {
        var articlesView = CollectionViewSource.GetDefaultView(parent.Children);
        articlesView.Filter = filterGroups.Count == 0
            ? null
            : item => item is ArticleNode article &&
                      (includeAll || matches(article) || article.Children.Any(hasMatching));

        foreach (var article in parent.Children)
        {
            var articleMatches = filterGroups.Count > 0 && matches(article);
            var hasMatchingDescendant = filterGroups.Count > 0 &&
                article.Children.Any(hasMatching);
            if (!includeAll && hasMatchingDescendant)
            {
                article.IsExpanded = true;
            }

            ApplyArticleFilter(article, filterGroups, includeAll || articleMatches, matches, hasMatching);
        }
    }

    private static bool MatchesTreeFilter(ArticleNode node, IReadOnlyList<string[]> filterGroups)
    {
        return filterGroups.Any(group => group.All(term =>
                ContainsFilter(node.Name, term) ||
                ContainsFilter(node.ShortName, term) ||
                ContainsFilter(node.ArticleNumber, term) ||
                ContainsFilter(node.TreeCopyLabel, term) ||
                ContainsFilter(node.ArticleShortTitle, term) ||
                ContainsFilter(node.SearchLine, term) ||
                ContainsFilter(node.DocumentShortName, term) ||
                (node.UsesArticleType && ContainsFilter(node.ArticleType, term))));
    }

    private static bool ContainsFilter(string? value, string filter)
    {
        return !string.IsNullOrWhiteSpace(value) &&
               value.Contains(filter, StringComparison.CurrentCultureIgnoreCase);
    }

    private bool IsTreeNodeVisible(
        ArticleNode node,
        IReadOnlyList<string[]> filterGroups,
        Func<ArticleNode, bool> matches,
        Func<ArticleNode, bool> hasMatching)
    {
        if (filterGroups.Count == 0)
        {
            return true;
        }

        if (node.DocumentId is long documentId)
        {
            var document = _treeNodes.FirstOrDefault(item => item.Id == documentId);
            if (document is null || matches(document) || hasMatching(node))
            {
                return document is not null;
            }

            var parentArticle = FindArticleNode(node.ParentArticleId);
            while (parentArticle is not null)
            {
                if (matches(parentArticle))
                {
                    return true;
                }

                parentArticle = FindArticleNode(parentArticle.ParentArticleId);
            }

            return false;
        }

        return matches(node) || node.Children.Any(hasMatching);
    }

    private void EditorTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        MarkEditorDirty();
    }

    private void ArticleTypeCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (_isLoadingEditor)
        {
            return;
        }

        UpdateArticleTypeSummary();
        MarkEditorDirty();
    }

    private void LicenseCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        MarkEditorDirty();
    }

    private void StarButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedNode?.DocumentId is null ||
            sender is not Button button ||
            !int.TryParse(button.Tag?.ToString(), out var rating) ||
            rating is < 1 or > 5)
        {
            return;
        }

        _pendingStars = _pendingStars == rating ? null : rating;
        UpdateStarButtons();
        MarkEditorDirty();
    }

    private void UpdateStarButtons()
    {
        foreach (var button in StarsPanel.Children.OfType<Button>())
        {
            if (!int.TryParse(button.Tag?.ToString(), out var rating))
            {
                continue;
            }

            var isFilled = _pendingStars is int stars && rating <= stars;
            button.Content = isFilled ? "★" : "☆";
            button.Foreground = isFilled
                ? Brushes.Gold
                : new SolidColorBrush(Color.FromRgb(135, 149, 169));
            button.ToolTip = _pendingStars == rating
                ? $"{rating} из 5 — нажмите, чтобы очистить"
                : $"{rating} из 5";
        }
    }

    private void MarkEditorDirty()
    {
        if (_isLoadingEditor || _selectedNode is null)
        {
            return;
        }

        _isDirty = true;
        SaveButton.IsEnabled = true;
        EditorSaveStatusText.Text = "Есть несохранённые изменения";
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isEditMode)
        {
            SaveCurrentNode();
        }
    }

    private void DeleteButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_isEditMode)
        {
            return;
        }

        var node = _selectedNode;
        if (node is null || !TryLeaveCurrentNode())
        {
            return;
        }

        var message = node.DocumentId is null
            ? $"Удалить документ «{node.Name}» и все вложенные в него статьи? Это действие нельзя отменить."
            : $"Удалить статью «{node.Name}» и все вложенные в неё подстатьи? Это действие нельзя отменить.";
        var answer = DialogService.Show(this, message, "Подтверждение удаления",
            MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            _repository.Delete(node);
            var wasDocument = node.DocumentId is null;
            if (node.DocumentId is long documentId)
            {
                var document = _treeNodes.FirstOrDefault(item => item.Id == documentId);
                var parent = node.ParentArticleId is long parentArticleId
                    ? FindArticleNode(parentArticleId)
                    : document;
                parent?.Children.Remove(node);
            }
            else
            {
                _treeNodes.Remove(node);
            }

            RefreshQuickCopyArticleOptions();
            if (wasDocument)
            {
                SetSelectedDocument(null);
            }
            SetEditorNode(null);
            UpdateEmptyTreeState();
            if (wasDocument && _treeNodes.FirstOrDefault() is { } nextDocument)
            {
                SelectNodeForEditing(nextDocument);
            }
        }
        catch (Exception exception)
        {
            ShowDatabaseError(exception);
        }
    }

    private bool SaveCurrentNode()
    {
        if (_selectedNode is null || !_isDirty)
        {
            return true;
        }

        var isArticle = _selectedNode.DocumentId is not null;
        var hasSubarticles = isArticle && _selectedNode.Children.Count > 0;
        var showArticleDetails = isArticle && !hasSubarticles;
        var title = isArticle ? ArticleNumberTextBox.Text.Trim() : NameTextBox.Text.Trim();
        var shortTitle = isArticle ? null : ShortNameTextBox.Text.Trim();
        var articleShortTitle = isArticle ? ArticleShortTitleTextBox.Text.Trim() : null;
        var documentLink = isArticle ? null : DocumentLinkTextBox.Text.Trim();
        var isBookmarked = !isArticle && _selectedNode.IsBookmarked;
        var usesArticleType = !isArticle && UsesArticleTypeCheckBox.IsChecked == true;
        var usesPenalties = !isArticle && UsesPenaltiesCheckBox.IsChecked == true;
        var usesRating = !isArticle && UsesRatingCheckBox.IsChecked == true;
        var usesWeaponLicense = !isArticle && UsesWeaponLicenseCheckBox.IsChecked == true;
        var usesDriverLicense = !isArticle && UsesDriverLicenseCheckBox.IsChecked == true;
        var usesHuntingLicense = !isArticle && UsesHuntingLicenseCheckBox.IsChecked == true;
        var usesWaterTransportLicense = !isArticle && UsesWaterTransportLicenseCheckBox.IsChecked == true;
        var usesAirTransportLicense = !isArticle && UsesAirTransportLicenseCheckBox.IsChecked == true;
        var usesAttorneyLicense = !isArticle && UsesAttorneyLicenseCheckBox.IsChecked == true;
        var articleLink = isArticle ? ArticleLinkTextBox.Text.Trim() : null;
        var arrest = showArticleDetails ? ArrestTextBox.Text.Trim() : null;
        var fine = showArticleDetails ? FineTextBox.Text.Trim() : null;
        var weaponLicenseConfiscated = showArticleDetails && WeaponLicenseCheckBox.IsChecked == true;
        var driverLicenseConfiscated = showArticleDetails && DriverLicenseCheckBox.IsChecked == true;
        var huntingLicenseConfiscated = showArticleDetails && HuntingLicenseCheckBox.IsChecked == true;
        var waterTransportLicenseConfiscated = showArticleDetails && WaterTransportLicenseCheckBox.IsChecked == true;
        var airTransportLicenseConfiscated = showArticleDetails && AirTransportLicenseCheckBox.IsChecked == true;
        var attorneyLicenseConfiscated = showArticleDetails && AttorneyLicenseCheckBox.IsChecked == true;
        var link = isArticle ? articleLink : documentLink;
        var body = isArticle ? ArticleBodyTextBox.Text : string.Empty;
        var articleType = isArticle ? GetSelectedArticleType() : null;
        int? stars = showArticleDetails ? _pendingStars : null;

        if (string.IsNullOrWhiteSpace(title))
        {
            DialogService.Show(this,
                isArticle ? "Укажите номер статьи." : "Название документа не может быть пустым.",
                "Не удалось сохранить",
                MessageBoxButton.OK, MessageBoxImage.Information);
            (isArticle ? ArticleNumberTextBox : NameTextBox).Focus();
            return false;
        }

        if (isArticle && string.IsNullOrWhiteSpace(body))
        {
            DialogService.Show(this, "Заполните содержимое статьи.", "Не удалось сохранить",
                MessageBoxButton.OK, MessageBoxImage.Information);
            ArticleBodyTextBox.Focus();
            return false;
        }

        if (!string.IsNullOrWhiteSpace(link) && !TryCreateWebUri(link, out _))
        {
            DialogService.Show(this,
                "Укажите полную веб-ссылку, начинающуюся с http:// или https://.",
                "Некорректная ссылка",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            (isArticle ? ArticleLinkTextBox : DocumentLinkTextBox).Focus();
            return false;
        }

        try
        {
            _repository.Save(_selectedNode, title, body, articleType, stars, shortTitle,
                documentLink, articleLink, arrest, fine, isBookmarked, usesArticleType, usesPenalties,
                usesRating, usesWeaponLicense, usesDriverLicense, usesHuntingLicense, usesWaterTransportLicense,
                usesAirTransportLicense, usesAttorneyLicense,
                weaponLicenseConfiscated, driverLicenseConfiscated, huntingLicenseConfiscated,
                waterTransportLicenseConfiscated, airTransportLicenseConfiscated, attorneyLicenseConfiscated,
                articleShortTitle: articleShortTitle);
            _selectedNode.Name = title;
            if (isArticle)
            {
                _selectedNode.Body = body;
                _selectedNode.ArticleNumber = title;
                _selectedNode.ArticleShortTitle = articleShortTitle ?? string.Empty;
                _selectedNode.ArticleType = articleType;
                foreach (var subarticle in _selectedNode.Children)
                {
                    subarticle.ArticleType = articleType;
                    subarticle.ParentArticleNumber = title;
                }
                _selectedNode.Stars = stars;
                _selectedNode.ArticleLink = articleLink ?? string.Empty;
                _selectedNode.Arrest = arrest ?? string.Empty;
                _selectedNode.Fine = fine ?? string.Empty;
                _selectedNode.WeaponLicenseConfiscated = weaponLicenseConfiscated;
                _selectedNode.DriverLicenseConfiscated = driverLicenseConfiscated;
                _selectedNode.HuntingLicenseConfiscated = huntingLicenseConfiscated;
                _selectedNode.WaterTransportLicenseConfiscated = waterTransportLicenseConfiscated;
                _selectedNode.AirTransportLicenseConfiscated = airTransportLicenseConfiscated;
                _selectedNode.AttorneyLicenseConfiscated = attorneyLicenseConfiscated;
            }
            else
            {
                _selectedNode.ShortName = shortTitle ?? string.Empty;
                _selectedNode.DocumentLink = documentLink ?? string.Empty;
                _selectedNode.IsBookmarked = isBookmarked;
                _selectedNode.UsesArticleType = usesArticleType;
                _selectedNode.UsesPenalties = usesPenalties;
                _selectedNode.UsesRating = usesRating;
                _selectedNode.UsesWeaponLicense = usesWeaponLicense;
                _selectedNode.UsesDriverLicense = usesDriverLicense;
                _selectedNode.UsesHuntingLicense = usesHuntingLicense;
                _selectedNode.UsesWaterTransportLicense = usesWaterTransportLicense;
                _selectedNode.UsesAirTransportLicense = usesAirTransportLicense;
                _selectedNode.UsesAttorneyLicense = usesAttorneyLicense;
                var documentLabel = string.IsNullOrWhiteSpace(shortTitle) ? title : shortTitle;
                foreach (var article in _selectedNode.EnumerateArticles())
                {
                    article.DocumentShortName = documentLabel;
                    article.UsesArticleType = usesArticleType;
                    article.UsesPenalties = usesPenalties;
                    article.UsesRating = usesRating;
                    article.UsesWeaponLicense = usesWeaponLicense;
                    article.UsesDriverLicense = usesDriverLicense;
                    article.UsesHuntingLicense = usesHuntingLicense;
                    article.UsesWaterTransportLicense = usesWaterTransportLicense;
                    article.UsesAirTransportLicense = usesAirTransportLicense;
                    article.UsesAttorneyLicense = usesAttorneyLicense;
                }

            }
            UpdateArticleTypeColumnVisibility();
            UpdateViewNode(_selectedNode);
            _isDirty = false;
            SaveButton.IsEnabled = false;
            EditorSaveStatusText.Text = "Сохранено";
            if (!string.IsNullOrWhiteSpace(TreeFilterTextBox.Text))
            {
                ApplyTreeFilter();
            }

            return true;
        }
        catch (Exception exception)
        {
            ShowDatabaseError(exception);
            return false;
        }
    }

    private bool TryLeaveCurrentNode()
    {
        if (!_isDirty)
        {
            return true;
        }

        var answer = DialogService.Show(this,
            "Сохранить изменения перед переходом?",
            "Несохранённые изменения",
            MessageBoxButton.YesNoCancel,
            MessageBoxImage.Question);

        return answer switch
        {
            MessageBoxResult.Yes => SaveCurrentNode(),
            MessageBoxResult.No => true,
            _ => false
        };
    }

    private void SetEditorNode(ArticleNode? node)
    {
        _selectedNode = node;
        _isDirty = false;
        _isLoadingEditor = true;

        var hasNode = node is not null;
        var isDocument = node is not null && node.DocumentId is null;
        var isArticle = node?.DocumentId is not null;
        DocumentEditorPanel.Visibility = isDocument ? Visibility.Visible : Visibility.Collapsed;
        ArticleEditorPanel.Visibility = isArticle ? Visibility.Visible : Visibility.Collapsed;

        NameTextBox.IsEnabled = isDocument && _isEditMode;
        ShortNameTextBox.IsEnabled = isDocument && _isEditMode;
        DocumentLinkTextBox.IsEnabled = isDocument && _isEditMode;
        UsesArticleTypeCheckBox.IsEnabled = isDocument && _isEditMode;
        UsesPenaltiesCheckBox.IsEnabled = isDocument && _isEditMode;
        UsesRatingCheckBox.IsEnabled = isDocument && _isEditMode;
        UsesWeaponLicenseCheckBox.IsEnabled = isDocument && _isEditMode;
        UsesDriverLicenseCheckBox.IsEnabled = isDocument && _isEditMode;
        UsesHuntingLicenseCheckBox.IsEnabled = isDocument && _isEditMode;
        UsesWaterTransportLicenseCheckBox.IsEnabled = isDocument && _isEditMode;
        UsesAirTransportLicenseCheckBox.IsEnabled = isDocument && _isEditMode;
        UsesAttorneyLicenseCheckBox.IsEnabled = isDocument && _isEditMode;
        ArticleNumberTextBox.IsEnabled = isArticle && _isEditMode;
        ArticleShortTitleTextBox.IsEnabled = isArticle && _isEditMode;
        ArticleLinkTextBox.IsEnabled = isArticle && _isEditMode;
        var showArticleDetails = isArticle && node!.Children.Count == 0;
        var showWeaponLicense = showArticleDetails && node!.UsesWeaponLicense;
        var showDriverLicense = showArticleDetails && node!.UsesDriverLicense;
        var showHuntingLicense = showArticleDetails && node!.UsesHuntingLicense;
        var showWaterTransportLicense = showArticleDetails && node!.UsesWaterTransportLicense;
        var showAirTransportLicense = showArticleDetails && node!.UsesAirTransportLicense;
        var showAttorneyLicense = showArticleDetails && node!.UsesAttorneyLicense;
        ArticleLicensesEditorPanel.Visibility = showWeaponLicense || showDriverLicense || showHuntingLicense ||
                                                showWaterTransportLicense || showAirTransportLicense || showAttorneyLicense
            ? Visibility.Visible
            : Visibility.Collapsed;
        WeaponLicenseCheckBox.Visibility = showWeaponLicense ? Visibility.Visible : Visibility.Collapsed;
        DriverLicenseCheckBox.Visibility = showDriverLicense ? Visibility.Visible : Visibility.Collapsed;
        HuntingLicenseCheckBox.Visibility = showHuntingLicense ? Visibility.Visible : Visibility.Collapsed;
        WaterTransportLicenseCheckBox.Visibility = showWaterTransportLicense ? Visibility.Visible : Visibility.Collapsed;
        AirTransportLicenseCheckBox.Visibility = showAirTransportLicense ? Visibility.Visible : Visibility.Collapsed;
        AttorneyLicenseCheckBox.Visibility = showAttorneyLicense ? Visibility.Visible : Visibility.Collapsed;
        WeaponLicenseCheckBox.IsEnabled = showWeaponLicense && _isEditMode;
        DriverLicenseCheckBox.IsEnabled = showDriverLicense && _isEditMode;
        HuntingLicenseCheckBox.IsEnabled = showHuntingLicense && _isEditMode;
        WaterTransportLicenseCheckBox.IsEnabled = showWaterTransportLicense && _isEditMode;
        AirTransportLicenseCheckBox.IsEnabled = showAirTransportLicense && _isEditMode;
        AttorneyLicenseCheckBox.IsEnabled = showAttorneyLicense && _isEditMode;
        var showPenalties = showArticleDetails && node!.UsesPenalties;
        ArrestLabel.Visibility = showPenalties ? Visibility.Visible : Visibility.Collapsed;
        ArrestTextBox.Visibility = showPenalties ? Visibility.Visible : Visibility.Collapsed;
        FineLabel.Visibility = showPenalties ? Visibility.Visible : Visibility.Collapsed;
        FineTextBox.Visibility = showPenalties ? Visibility.Visible : Visibility.Collapsed;
        ArrestTextBox.IsEnabled = showPenalties && _isEditMode;
        FineTextBox.IsEnabled = showPenalties && _isEditMode;
        var showArticleType = isArticle && node!.UsesArticleType;
        ArticleTypeLabel.Visibility = showArticleType ? Visibility.Visible : Visibility.Collapsed;
        ArticleTypeToggleButton.Visibility = showArticleType ? Visibility.Visible : Visibility.Collapsed;
        ArticleTypeToggleButton.IsEnabled = showArticleType && node!.ParentArticleId is null && _isEditMode;
        RegionalArticleTypeCheckBox.IsEnabled = ArticleTypeToggleButton.IsEnabled;
        FederalArticleTypeCheckBox.IsEnabled = ArticleTypeToggleButton.IsEnabled;
        FinancialArticleTypeCheckBox.IsEnabled = ArticleTypeToggleButton.IsEnabled;
        MilitaryArticleTypeCheckBox.IsEnabled = ArticleTypeToggleButton.IsEnabled;
        ArticleTypeToggleButton.ToolTip = node?.ParentArticleId is not null
            ? "Тип статьи скопирован из родительской статьи и не редактируется"
            : showArticleType ? "Можно выбрать несколько типов" : null;
        ArticleTypeToggleButton.IsChecked = false;
        var showArticleRating = showArticleDetails && node!.UsesRating;
        ArticleStarsLabel.Visibility = showArticleRating ? Visibility.Visible : Visibility.Collapsed;
        StarsPanel.Visibility = showArticleRating ? Visibility.Visible : Visibility.Collapsed;
        ArticleTypeColumn.Width = showArticleType
            ? new GridLength(showArticleDetails ? 0.9 : 1, GridUnitType.Star)
            : new GridLength(1, GridUnitType.Star);
        ArticleTypeStarsGapColumn.Width = showArticleType && showArticleDetails ? new GridLength(8) : new GridLength(0);
        ArticleStarsColumn.Width = showArticleRating && showArticleType
            ? new GridLength(1.1, GridUnitType.Star)
            : new GridLength(0);
        Grid.SetColumn(StarsPanel, showArticleType ? 4 : 2);
        Grid.SetColumnSpan(StarsPanel, showArticleType ? 1 : 3);
        StarsPanel.IsEnabled = showArticleRating && _isEditMode;
        ArticleBodyTextBox.IsEnabled = isArticle && _isEditMode;
        SaveButton.IsEnabled = false;
        DeleteButton.IsEnabled = hasNode && _isEditMode;
        NameTextBox.Text = node?.Name ?? string.Empty;
        ShortNameTextBox.Text = node?.ShortName ?? string.Empty;
        DocumentLinkTextBox.Text = node?.DocumentLink ?? string.Empty;
        UsesArticleTypeCheckBox.IsChecked = isDocument && node!.UsesArticleType;
        UsesPenaltiesCheckBox.IsChecked = isDocument && node!.UsesPenalties;
        UsesRatingCheckBox.IsChecked = isDocument && node!.UsesRating;
        UsesWeaponLicenseCheckBox.IsChecked = isDocument && node!.UsesWeaponLicense;
        UsesDriverLicenseCheckBox.IsChecked = isDocument && node!.UsesDriverLicense;
        UsesHuntingLicenseCheckBox.IsChecked = isDocument && node!.UsesHuntingLicense;
        UsesWaterTransportLicenseCheckBox.IsChecked = isDocument && node!.UsesWaterTransportLicense;
        UsesAirTransportLicenseCheckBox.IsChecked = isDocument && node!.UsesAirTransportLicense;
        UsesAttorneyLicenseCheckBox.IsChecked = isDocument && node!.UsesAttorneyLicense;
        ArticleNumberTextBox.Text = node?.ArticleNumber ?? string.Empty;
        ArticleShortTitleTextBox.Text = node?.ArticleShortTitle ?? string.Empty;
        ArticleLinkTextBox.Text = node?.ArticleLink ?? string.Empty;
        WeaponLicenseCheckBox.IsChecked = isArticle && node!.WeaponLicenseConfiscated;
        DriverLicenseCheckBox.IsChecked = isArticle && node!.DriverLicenseConfiscated;
        HuntingLicenseCheckBox.IsChecked = isArticle && node!.HuntingLicenseConfiscated;
        WaterTransportLicenseCheckBox.IsChecked = isArticle && node!.WaterTransportLicenseConfiscated;
        AirTransportLicenseCheckBox.IsChecked = isArticle && node!.AirTransportLicenseConfiscated;
        AttorneyLicenseCheckBox.IsChecked = isArticle && node!.AttorneyLicenseConfiscated;
        ArrestTextBox.Text = node?.Arrest ?? string.Empty;
        FineTextBox.Text = node?.Fine ?? string.Empty;
        ArticleBodyTextBox.Text = node?.Body ?? string.Empty;
        _pendingStars = isArticle ? node!.Stars : null;
        UpdateStarButtons();
        var articleTypes = ArticleTypeCatalog.Parse(node?.ArticleType);
        RegionalArticleTypeCheckBox.IsChecked = articleTypes.Contains("Р");
        FederalArticleTypeCheckBox.IsChecked = articleTypes.Contains("Ф");
        FinancialArticleTypeCheckBox.IsChecked = articleTypes.Contains("ФИН");
        MilitaryArticleTypeCheckBox.IsChecked = articleTypes.Contains("В");
        UpdateArticleTypeSummary();
        EditorHeading.Text = node?.Type ?? "Редактор";
        EditorHintText.Visibility = isDocument ? Visibility.Collapsed : Visibility.Visible;
        AddArticleButton.Content = node?.DocumentId is null ? "＋  Статья" : "＋  Подстатья";
        AddArticleButton.ToolTip = node?.ParentArticleId is not null
            ? "У подстатьи не может быть своих подстатей"
            : node?.DocumentId is null
                ? "Создать статью внутри выбранного документа"
                : "Создать подстатью внутри выбранной статьи";
        EditorSaveStatusText.Text = string.Empty;

        if (node is null)
        {
            EditorHintText.Text = "Выберите документ слева или статью в средней области";
            AddArticleButton.IsEnabled = _isEditMode && _selectedDocument is not null;
        }
        else if (node.DocumentId is null)
        {
            AddArticleButton.IsEnabled = _isEditMode;
        }
        else
        {
            var parent = _treeNodes.FirstOrDefault(item => item.Id == node.DocumentId.Value);
            var parentArticle = FindArticleNode(node.ParentArticleId);
            EditorHintText.Text = parent is null
                ? "Статья"
                : parentArticle is null
                    ? $"Статья в документе «{parent.Name}»"
                    : $"Подстатья в статье «{parentArticle.Name}» документа «{parent.Name}». Тип скопирован из статьи.";
            AddArticleButton.IsEnabled = parent is not null && node.ParentArticleId is null && _isEditMode;
        }

        _isLoadingEditor = false;
        UpdateViewNode(node);
        UpdateSelectedNodeMoveButtons();
    }

    private string? GetSelectedArticleType()
    {
        var selectedTypes = new List<string>(4);
        if (RegionalArticleTypeCheckBox.IsChecked == true)
        {
            selectedTypes.Add("Р");
        }
        if (FederalArticleTypeCheckBox.IsChecked == true)
        {
            selectedTypes.Add("Ф");
        }
        if (FinancialArticleTypeCheckBox.IsChecked == true)
        {
            selectedTypes.Add("ФИН");
        }
        if (MilitaryArticleTypeCheckBox.IsChecked == true)
        {
            selectedTypes.Add("В");
        }

        return ArticleTypeCatalog.Format(selectedTypes);
    }

    private void UpdateArticleTypeSummary()
    {
        var selectedNames = ArticleTypeCatalog.GetEditorDisplayNames(GetSelectedArticleType());
        var selectedTypes = ArticleTypeCatalog.GetOrderedTypes(GetSelectedArticleType());
        ArticleTypeSummaryText.Text = selectedTypes.Length == 0
            ? "Не указан"
            : string.Empty;
        ArticleTypeSummaryText.Visibility = selectedTypes.Length == 0
            ? Visibility.Visible
            : Visibility.Collapsed;
        ArticleTypeSummaryBadges.ItemsSource = selectedTypes;
        ArticleTypeSummaryBadges.Visibility = selectedTypes.Length == 0
            ? Visibility.Collapsed
            : Visibility.Visible;
        ArticleTypeSummaryText.ToolTip = selectedNames.Length == 0
            ? null
            : string.Join(", ", selectedNames);
    }

    private ArticleNode? GetSelectedDocument()
    {
        if (_selectedDocument is not null)
        {
            return _selectedDocument;
        }

        return _selectedNode?.DocumentId is long documentId
            ? _treeNodes.FirstOrDefault(item => item.Id == documentId)
            : _selectedNode;
    }

    private ObservableCollection<ArticleNode> GetArticleSiblings(ArticleNode article, ArticleNode document)
    {
        return article.ParentArticleId is long parentId
            ? FindArticleNode(parentId)?.Children ?? document.Children
            : document.Children;
    }

    private ArticleNode? FindArticleNode(long id)
    {
        return _treeNodes
            .SelectMany(document => document.EnumerateArticles())
            .FirstOrDefault(article => article.Id == id);
    }

    private ArticleNode? FindArticleNode(long? id)
    {
        return id is long articleId ? FindArticleNode(articleId) : null;
    }

    private void SelectNodeForEditing(ArticleNode node)
    {
        SelectTreeItem(node);
        SetEditorNode(node);
    }

    private void SelectTreeItem(ArticleNode node)
    {
        if (node.DocumentId is null)
        {
            SetSelectedDocument(node);
            return;
        }

        var document = _treeNodes.FirstOrDefault(item => item.Id == node.DocumentId.Value);
        if (document is null)
        {
            return;
        }

        SetSelectedDocument(document);
        var container = GetTreeItemContainer(node);
        if (container is not null)
        {
            var wasRestoringSelection = _isRestoringSelection;
            _isRestoringSelection = true;
            try
            {
                container.IsSelected = true;
            }
            finally
            {
                _isRestoringSelection = wasRestoringSelection;
            }
        }
    }

    private void SelectTreeItemIfRealized(ArticleNode node)
    {
        var container = FindRealizedTreeItemContainer(ArticleTree, node);
        if (container is null)
        {
            return;
        }

        var wasRestoringSelection = _isRestoringSelection;
        _isRestoringSelection = true;
        try
        {
            container.IsSelected = true;
        }
        finally
        {
            _isRestoringSelection = wasRestoringSelection;
        }
    }

    private static TreeViewItem? FindRealizedTreeItemContainer(ItemsControl itemsControl, ArticleNode node)
    {
        foreach (var item in itemsControl.Items)
        {
            if (item is not ArticleNode itemNode)
            {
                continue;
            }

            var container = itemsControl.ItemContainerGenerator.ContainerFromItem(item) as TreeViewItem;
            if (ReferenceEquals(itemNode, node))
            {
                return container;
            }

            if (container?.IsExpanded == true)
            {
                var descendantContainer = FindRealizedTreeItemContainer(container, node);
                if (descendantContainer is not null)
                {
                    return descendantContainer;
                }
            }
        }

        return null;
    }

    private void SelectTreeItemFromUserAction(ArticleNode node)
    {
        var container = GetTreeItemContainer(node);
        if (container is not null)
        {
            container.IsSelected = true;
        }
    }

    private TreeViewItem? GetTreeItemContainer(ArticleNode node)
    {
        if (node.DocumentId is not long documentId)
        {
            return null;
        }

        var document = _selectedDocument?.Id == documentId
            ? _selectedDocument
            : _treeNodes.FirstOrDefault(item => item.Id == documentId);
        if (document is null)
        {
            return null;
        }

        ArticleTree.UpdateLayout();
        if (_showAllDocumentsInArticleTree)
        {
            return FindRealizedTreeItemContainer(ArticleTree, node);
        }

        if (node.ParentArticleId is not long parentArticleId)
        {
            return ArticleTree.ItemContainerGenerator.ContainerFromItem(node) as TreeViewItem;
        }

        var parentArticle = FindArticleNode(parentArticleId);
        if (parentArticle is null)
        {
            return null;
        }

        parentArticle.IsExpanded = true;
        var parentContainer = ArticleTree.ItemContainerGenerator.ContainerFromItem(parentArticle) as TreeViewItem;
        parentContainer?.UpdateLayout();
        return parentContainer?.ItemContainerGenerator.ContainerFromItem(node) as TreeViewItem;
    }

    private void UpdateEmptyTreeState()
    {
        if (_treeNodes.Count == 0)
        {
            EmptyDocumentsText.Text = "Документов пока нет\nДобавьте первый документ кнопкой выше";
            EmptyDocumentsText.Visibility = Visibility.Visible;
        }
        else if (_documentsView?.IsEmpty == true)
        {
            EmptyDocumentsText.Text = "Совпадений не найдено";
            EmptyDocumentsText.Visibility = Visibility.Visible;
        }
        else
        {
            EmptyDocumentsText.Visibility = Visibility.Collapsed;
        }

        if (_showAllDocumentsInArticleTree)
        {
            if (_articleTreeDocumentsView?.IsEmpty == true)
            {
                EmptyTreeText.Text = "Совпадений не найдено";
                EmptyTreeText.Visibility = Visibility.Visible;
            }
            else
            {
                EmptyTreeText.Visibility = Visibility.Collapsed;
            }
        }
        else if (_selectedDocument is null)
        {
            EmptyTreeText.Text = "Выберите документ слева, чтобы увидеть его статьи";
            EmptyTreeText.Visibility = Visibility.Visible;
        }
        else if (_selectedDocument.Children.Count == 0)
        {
            EmptyTreeText.Text = "В этом документе пока нет статей";
            EmptyTreeText.Visibility = Visibility.Visible;
        }
        else if (CollectionViewSource.GetDefaultView(_selectedDocument.Children).IsEmpty)
        {
            EmptyTreeText.Text = "Совпадений не найдено";
            EmptyTreeText.Visibility = Visibility.Visible;
        }
        else
        {
            EmptyTreeText.Visibility = Visibility.Collapsed;
        }
    }

    private void ShowDatabaseError(Exception exception)
    {
        DialogService.Show(this,
            $"Не удалось сохранить данные в локальную базу.\n\n{exception.Message}",
            "Ошибка базы данных",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
    }

    private void WindowSetting_Changed(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingSettings)
        {
            return;
        }

        if (sender == TopmostCheckBox)
        {
            SetTopmost(TopmostCheckBox.IsChecked == true);
        }
    }

    private void Header_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.LeftButton == System.Windows.Input.MouseButtonState.Pressed &&
            e.OriginalSource is not Button &&
            e.OriginalSource is not Slider &&
            e.OriginalSource is not System.Windows.Controls.Primitives.Thumb)
        {
            DragMove();
        }
    }

    private void OpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isRegisteringOpacity || !IsInitialized)
        {
            return;
        }

        Opacity = OpacitySlider.Value / 100d;
        OpacityValueText.Text = $"{OpacitySlider.Value:0}%";
        SaveAppSettings();
    }

    private void SetTopmost(bool value)
    {
        Topmost = value;
        UpdateSettingsControls();
        SaveAppSettings();
    }

    private void UpdateSettingsControls()
    {
        if (TopmostCheckBox is not null)
        {
            _isUpdatingSettings = true;
            TopmostCheckBox.IsChecked = Topmost;
            _isUpdatingSettings = false;
        }
    }

    private void UpdateHotkeyStatus()
    {
        var statusMessages = _globalHotkeyManager.StatusMessages;
        if (statusMessages.Count > 0)
        {
            HotkeyStatusText.Text = string.Join(" ", statusMessages);
            HotkeyStatusText.Visibility = Visibility.Visible;
        }
        else if (_hotkeyBeingCaptured is null)
        {
            HotkeyStatusText.Visibility = Visibility.Collapsed;
        }

        UpdateHotkeyButtons();
    }

    private void UpdateHotkeyButtons()
    {
        TopmostHotkeyButton.Content = _hotkeyBeingCaptured == GlobalHotkeyAction.Topmost
            ? "Нажмите клавиши…"
            : _globalHotkeyManager.GetShortcutDisplay(GlobalHotkeyAction.Topmost);
        MinimizeRestoreHotkeyButton.Content = _hotkeyBeingCaptured == GlobalHotkeyAction.MinimizeRestore
            ? "Нажмите клавиши…"
            : _globalHotkeyManager.GetShortcutDisplay(GlobalHotkeyAction.MinimizeRestore);
    }

    private void ToggleMinimizeRestore()
    {
        if (WindowState == WindowState.Minimized)
        {
            ActivateWindow();
            return;
        }

        if (!IsActive)
        {
            ActivateWindow();
            return;
        }

        _windowStateBeforeMinimize = WindowState;
        WindowState = WindowState.Minimized;
    }

    private void ActivateWindow()
    {
        if (WindowState == WindowState.Minimized)
        {
            WindowState = _windowStateBeforeMinimize == WindowState.Minimized
                ? WindowState.Normal
                : _windowStateBeforeMinimize;
        }

        var windowHandle = new WindowInteropHelper(this).Handle;
        if (windowHandle == IntPtr.Zero)
        {
            Activate();
            return;
        }

        var foregroundHandle = GetForegroundWindow();
        var foregroundThreadId = foregroundHandle == IntPtr.Zero
            ? 0
            : GetWindowThreadProcessId(foregroundHandle, IntPtr.Zero);
        var currentThreadId = GetCurrentThreadId();
        var attachedToForegroundThread = foregroundThreadId != 0 &&
                                         foregroundThreadId != currentThreadId &&
                                         AttachThreadInput(currentThreadId, foregroundThreadId, true);

        try
        {
            ShowWindow(windowHandle, WindowState == WindowState.Maximized
                ? ShowWindowMaximized
                : ShowWindowNormal);
            BringWindowToTop(windowHandle);
            SetForegroundWindow(windowHandle);
        }
        finally
        {
            if (attachedToForegroundThread)
            {
                AttachThreadInput(currentThreadId, foregroundThreadId, false);
            }
        }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr windowHandle, IntPtr processId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachThreadInput(uint attachThreadId, uint attachToThreadId, bool attach);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr windowHandle, int command);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BringWindowToTop(IntPtr windowHandle);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr windowHandle);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();
}
