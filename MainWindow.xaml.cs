using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace Assistent;

public partial class MainWindow : Window
{
    private const int GwlExStyle = -20;
    private const int WsExTransparent = 0x00000020;
    private const int WmHotkey = 0x0312;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpFrameChanged = 0x0020;
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModNoRepeat = 0x4000;

    private const int HotkeyTopmost = 1;
    private const int HotkeyClickThrough = 2;
    private const int HotkeyOpacity = 3;
    private const int HotkeyClose = 4;

    private readonly ContentRepository _repository;
    private readonly ObservableCollection<ArticleNode> _treeNodes = [];
    private readonly ObservableCollection<QuickCopyButton> _quickCopyButtons = [];
    private readonly List<string> _unavailableHotkeys = [];
    private ICollectionView? _documentsView;
    private ICollectionView? _quickCopyArticlesView;
    private AppSettings _appSettings = AppSettings.Default;
    private IntPtr _windowHandle;
    private HwndSource? _windowSource;
    private ArticleNode? _selectedNode;
    private QuickCopyButton? _selectedQuickCopyButton;
    private bool _isClickThrough;
    private bool _isRegisteringOpacity;
    private bool _isUpdatingSettings;
    private bool _isLoadingEditor;
    private bool _isDirty;
    private bool _isRestoringSelection;
    private bool _isEditMode;
    private bool _isQuickCopyEditorOpen;
    private bool _isUpdatingModeControls;
    private int? _pendingStars;
    private double _lastOpacity = 0.94;

    public MainWindow()
    {
        InitializeComponent();

        _repository = new ContentRepository();
        _appSettings = _repository.LoadSettings();
        _isEditMode = _appSettings.EditMode;
        Topmost = _appSettings.AlwaysOnTop;
        Opacity = Math.Clamp(_appSettings.Opacity, 0.35, 1.0);
        _lastOpacity = Opacity > 0.8 ? Opacity : 0.94;
        _isRegisteringOpacity = true;
        OpacitySlider.Value = Opacity * 100;
        _isRegisteringOpacity = false;

        foreach (var node in _repository.LoadTree())
        {
            _treeNodes.Add(node);
        }

        QuickCopyButtonsPanel.ItemsSource = _quickCopyButtons;
        QuickCopyButtonSelector.ItemsSource = _quickCopyButtons;
        foreach (var button in _repository.LoadQuickCopyButtons())
        {
            AddQuickCopyButtonModel(button);
        }
        UpdateQuickCopyVisibility();

        _documentsView = CollectionViewSource.GetDefaultView(_treeNodes);
        ArticleTree.ItemsSource = _documentsView;
        UpdateEmptyTreeState();
        UpdateModePanels();
        UpdateModeControls();
        SetEditorNode(null);

        SourceInitialized += Window_SourceInitialized;
        Closed += Window_Closed;
    }

    private void Window_SourceInitialized(object? sender, EventArgs e)
    {
        _windowHandle = new WindowInteropHelper(this).Handle;
        _windowSource = HwndSource.FromHwnd(_windowHandle);
        _windowSource?.AddHook(WindowProcedure);

        RegisterHotkey(HotkeyTopmost, 'T');
        RegisterHotkey(HotkeyClickThrough, 'I');
        RegisterHotkey(HotkeyOpacity, 'P');
        RegisterHotkey(HotkeyClose, 'Q');
        SetClickThrough(_appSettings.ClickThrough, persist: false);
        UpdateSettingsControls();
        UpdateHotkeyStatus();
    }

    private void Window_Closed(object? sender, EventArgs e)
    {
        if (_windowHandle != IntPtr.Zero)
        {
            UnregisterHotKey(_windowHandle, HotkeyTopmost);
            UnregisterHotKey(_windowHandle, HotkeyClickThrough);
            UnregisterHotKey(_windowHandle, HotkeyOpacity);
            UnregisterHotKey(_windowHandle, HotkeyClose);
        }

        _windowSource?.RemoveHook(WindowProcedure);
    }

    private void RegisterHotkey(int id, char key)
    {
        if (!RegisterHotKey(_windowHandle, id, ModControl | ModAlt | ModNoRepeat, (uint)key))
        {
            _unavailableHotkeys.Add($"Ctrl+Alt+{key}");
        }
    }

    private IntPtr WindowProcedure(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message != WmHotkey)
        {
            return IntPtr.Zero;
        }

        switch (wParam.ToInt32())
        {
            case HotkeyTopmost:
                SetTopmost(!Topmost);
                break;
            case HotkeyClickThrough:
                SetClickThrough(!_isClickThrough);
                break;
            case HotkeyOpacity:
                ToggleOpacity();
                break;
            case HotkeyClose:
                Close();
                break;
            default:
                return IntPtr.Zero;
        }

        handled = true;
        return IntPtr.Zero;
    }

    private void SettingsToggleButton_Click(object sender, RoutedEventArgs e)
    {
        var showSettings = SettingsPanel.Visibility != Visibility.Visible;
        SettingsPanel.Visibility = showSettings ? Visibility.Visible : Visibility.Collapsed;
        WorkspaceView.Visibility = showSettings ? Visibility.Collapsed : Visibility.Visible;
        SettingsToggleButton.ToolTip = showSettings ? "Закрыть настройки" : "Настройки";
    }

    private void QuickCopyButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: QuickCopyButton quickCopyButton } ||
            !quickCopyButton.HasArticles ||
            string.IsNullOrWhiteSpace(quickCopyButton.CopyText))
        {
            return;
        }

        CopyQuickCopyText(quickCopyButton.CopyText);
    }

    private void ManageQuickCopyButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_isEditMode)
        {
            return;
        }

        _isQuickCopyEditorOpen = true;
        if (_selectedQuickCopyButton is null && _quickCopyButtons.Count > 0)
        {
            SelectQuickCopyButton(_quickCopyButtons[0]);
        }

        UpdateModePanels();
    }

    private void AddQuickCopyButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_isEditMode || !_treeNodes.SelectMany(document => document.Children).Any())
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

    private void AddQuickCopyButtonModel(QuickCopyButtonData data)
    {
        var articles = _treeNodes.SelectMany(document => document.Children).ToList();
        var quickCopyButton = new QuickCopyButton(data.Id, articles, data.ArticleIds);
        quickCopyButton.SelectionChanged += QuickCopyButton_SelectionChanged;
        _quickCopyButtons.Add(quickCopyButton);
    }

    private void QuickCopySelectorButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isEditMode && sender is Button { DataContext: QuickCopyButton quickCopyButton })
        {
            SelectQuickCopyButton(quickCopyButton);
        }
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
            ? "Выберите кнопку"
            : $"Статьи в кнопке: {quickCopyButton.Caption}";
        DeleteQuickCopyButtonControl.IsEnabled = quickCopyButton is not null;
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
                ? "Нажмите «＋ Кнопка» выше, чтобы создать первую кнопку."
                : "Выберите кнопку выше, чтобы настроить её состав.";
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
        var articles = _treeNodes.SelectMany(document => document.Children).ToList();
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

    private void CopyQuickCopyText(string text)
    {
        try
        {
            Clipboard.SetText(text);
            SaveStatusText.Text = $"Скопировано: {text}";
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
        var articleCount = _treeNodes.Sum(document => document.Children.Count);
        var configuredButtonCount = _quickCopyButtons.Count(button => button.HasArticles);
        QuickCopyBar.Visibility = configuredButtonCount > 0 ||
                                 (_isEditMode && (articleCount > 0 || _quickCopyButtons.Count > 0))
            ? Visibility.Visible
            : Visibility.Collapsed;
        QuickCopyManagementActions.Visibility = _isEditMode
            ? Visibility.Visible
            : Visibility.Collapsed;
        AddQuickCopyButtonControl.IsEnabled = articleCount > 0;
        AddQuickCopyButtonControl.Visibility = _isEditMode ? Visibility.Visible : Visibility.Collapsed;
        ManageQuickCopyButton.Visibility = _isEditMode && _quickCopyButtons.Count > 0
            ? Visibility.Visible
            : Visibility.Collapsed;
        UpdateQuickCopyEditorHint();
    }

    private void ModeRadioButton_Checked(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingModeControls)
        {
            return;
        }

        var requestedEditMode = sender == EditModeRadio;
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
        EditActionsPanel.Visibility = _isEditMode ? Visibility.Visible : Visibility.Collapsed;
        ViewPanel.Visibility = _isEditMode ? Visibility.Collapsed : Visibility.Visible;
        var showQuickCopyEditor = _isEditMode && _isQuickCopyEditorOpen;
        EditPanel.Visibility = _isEditMode && !showQuickCopyEditor
            ? Visibility.Visible
            : Visibility.Collapsed;
        QuickCopyEditorPanel.Visibility = showQuickCopyEditor
            ? Visibility.Visible
            : Visibility.Collapsed;
        WorkspaceModeText.Text = _isEditMode ? "Режим редактирования" : "Режим просмотра";
    }

    private void UpdateModeControls()
    {
        _isUpdatingModeControls = true;
        ViewModeRadio.IsChecked = !_isEditMode;
        EditModeRadio.IsChecked = _isEditMode;
        ImportDatabaseButton.IsEnabled = _isEditMode;
        _isUpdatingModeControls = false;
    }

    private void UpdateViewNode(ArticleNode? node)
    {
        var hasNode = node is not null;
        var isArticle = node?.DocumentId is not null;
        ViewTitleText.Text = node is null
            ? "Выберите запись"
            : !isArticle && !string.IsNullOrWhiteSpace(node.ShortName)
                ? $"{node.Name} ({node.ShortName})"
                : node.Name;
        ViewTitleText.Visibility = isArticle ? Visibility.Collapsed : Visibility.Visible;
        ViewEmptyHint.Visibility = hasNode ? Visibility.Collapsed : Visibility.Visible;
        ViewContentPanel.Visibility = isArticle ? Visibility.Visible : Visibility.Collapsed;
        ViewContentText.Text = node?.Body ?? string.Empty;
        ViewMetadataPanel.Visibility = isArticle ? Visibility.Visible : Visibility.Collapsed;
        ViewMetadataPanel.Margin = isArticle ? new Thickness(0) : new Thickness(0, 10, 0, 0);
        ViewArticleNumberText.Text = node?.ArticleNumber ?? string.Empty;

        var hasType = isArticle && !string.IsNullOrWhiteSpace(node!.ArticleType);
        ViewArticleTypeBadge.Visibility = hasType ? Visibility.Visible : Visibility.Collapsed;
        ViewTypeText.Text = node?.ArticleType ?? string.Empty;
        ViewStarsDisplay.Visibility = isArticle ? Visibility.Visible : Visibility.Collapsed;
        ViewStarsDisplay.Margin = hasType ? new Thickness(10, 0, 0, 0) : new Thickness(0);

        var starTextBlocks = new[] { ViewStar1, ViewStar2, ViewStar3, ViewStar4, ViewStar5 };
        for (var index = 0; index < starTextBlocks.Length; index++)
        {
            var isFilled = node?.Stars is int stars && index < stars;
            starTextBlocks[index].Text = isFilled ? "★" : "☆";
            starTextBlocks[index].Foreground = isFilled
                ? Brushes.Gold
                : new SolidColorBrush(Color.FromRgb(135, 149, 169));
        }

        var hasPunishment = isArticle && !string.IsNullOrWhiteSpace(node!.Punishment);
        ViewPunishmentPanel.Visibility = hasPunishment ? Visibility.Visible : Visibility.Collapsed;
        ViewPunishmentText.Text = node?.Punishment ?? string.Empty;
    }

    private void SaveAppSettings()
    {
        _appSettings = new AppSettings(
            AlwaysOnTop: Topmost,
            ClickThrough: _isClickThrough,
            Opacity: Math.Clamp(Opacity, 0.35, 1.0),
            EditMode: _isEditMode);

        try
        {
            _repository.SaveSettings(_appSettings);
        }
        catch (Exception exception)
        {
            ShowDatabaseError(exception);
        }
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
        if (!_isEditMode)
        {
            DialogService.Show(this,
                "Переключитесь в режим редактирования, чтобы добавлять документы и статьи.",
                "Импорт JSON",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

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

        _treeNodes.Clear();
        foreach (var document in _repository.LoadTree())
        {
            _treeNodes.Add(document);
        }

        ArticleNode? selectedNode = null;
        if (selectedDocumentId is long documentId)
        {
            selectedNode = _treeNodes.FirstOrDefault(document => document.Id == documentId)?
                .Children.FirstOrDefault(article => article.Id == selectedId);
        }
        else if (selectedId is long documentNodeId)
        {
            selectedNode = _treeNodes.FirstOrDefault(document => document.Id == documentNodeId);
        }

        SetEditorNode(selectedNode);
        RefreshQuickCopyArticleOptions();

        if (!string.IsNullOrWhiteSpace(TreeFilterTextBox.Text))
        {
            ApplyTreeFilter();
        }
        else
        {
            UpdateEmptyTreeState();
            if (selectedNode is not null)
            {
                SelectTreeItem(selectedNode);
            }
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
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

        try
        {
            var document = _repository.AddDocument();
            _treeNodes.Add(document);
            UpdateEmptyTreeState();
            SelectNodeForEditing(document);
            NameTextBox.Focus();
            NameTextBox.SelectAll();
            SaveStatusText.Text = "Документ добавлен";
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

        var document = GetSelectedDocument();
        if (document is null)
        {
            return;
        }

        try
        {
            TreeFilterTextBox.Clear();
            document.IsExpanded = true;
            var article = _repository.AddArticle(document.Id);
            article.DocumentShortName = string.IsNullOrWhiteSpace(document.ShortName)
                ? document.Name
                : document.ShortName;
            document.Children.Add(article);
            RefreshQuickCopyArticleOptions();
            SelectNodeForEditing(article);
            ArticleNumberTextBox.Focus();
            ArticleNumberTextBox.SelectAll();
            SaveStatusText.Text = "Статья добавлена";
        }
        catch (Exception exception)
        {
            ShowDatabaseError(exception);
        }
    }

    private void MoveArticleUpButton_Click(object sender, RoutedEventArgs e)
    {
        MoveSelectedArticle(-1);
    }

    private void MoveArticleDownButton_Click(object sender, RoutedEventArgs e)
    {
        MoveSelectedArticle(1);
    }

    private void MoveSelectedArticle(int offset)
    {
        if (!_isEditMode || _selectedNode?.DocumentId is not long documentId)
        {
            return;
        }

        var document = _treeNodes.FirstOrDefault(item => item.Id == documentId);
        if (document is null)
        {
            return;
        }

        var currentIndex = document.Children.IndexOf(_selectedNode);
        var targetIndex = currentIndex + offset;
        if (currentIndex < 0 || targetIndex < 0 || targetIndex >= document.Children.Count)
        {
            return;
        }

        try
        {
            if (!_repository.MoveArticle(documentId, _selectedNode.Id, offset))
            {
                return;
            }

            _isRestoringSelection = true;
            try
            {
                document.Children.Move(currentIndex, targetIndex);
            }
            finally
            {
                _isRestoringSelection = false;
            }

            RefreshQuickCopyArticleOptions();
            document.IsExpanded = true;
            SelectTreeItem(_selectedNode);
            UpdateArticleMoveButtons();
            SaveStatusText.Text = string.Empty;
        }
        catch (Exception exception)
        {
            ShowDatabaseError(exception);
        }
    }

    private void UpdateArticleMoveButtons()
    {
        var documentId = _selectedNode?.DocumentId;
        var document = documentId is long id
            ? _treeNodes.FirstOrDefault(item => item.Id == id)
            : null;
        var articleIndex = document is null || _selectedNode is null
            ? -1
            : document.Children.IndexOf(_selectedNode);

        MoveArticleUpButton.IsEnabled = _isEditMode && articleIndex > 0;
        MoveArticleDownButton.IsEnabled = _isEditMode &&
            document is not null &&
            articleIndex >= 0 &&
            articleIndex < document.Children.Count - 1;
    }

    private void ArticleTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (_isRestoringSelection)
        {
            return;
        }

        var nextNode = e.NewValue as ArticleNode;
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

        SetEditorNode(nextNode);
        SaveStatusText.Text = string.Empty;
    }

    private void TreeFilterTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        ApplyTreeFilter();
    }

    private void ApplyTreeFilter()
    {
        if (_documentsView is null)
        {
            return;
        }

        var filter = TreeFilterTextBox.Text.Trim();
        var hasFilter = filter.Length > 0;
        var wasRestoringSelection = _isRestoringSelection;
        _isRestoringSelection = true;

        try
        {
            foreach (var document in _treeNodes)
            {
                var documentMatches = hasFilter && MatchesTreeFilter(document, filter);
                var articlesView = CollectionViewSource.GetDefaultView(document.Children);
                articlesView.Filter = !hasFilter
                    ? null
                    : item => item is ArticleNode article &&
                              (documentMatches || MatchesTreeFilter(article, filter));
                articlesView.Refresh();

                if (hasFilter && !documentMatches && document.Children.Any(article => MatchesTreeFilter(article, filter)))
                {
                    document.IsExpanded = true;
                }
            }

            _documentsView.Filter = !hasFilter
                ? null
                : item => item is ArticleNode document &&
                          (MatchesTreeFilter(document, filter) ||
                           document.Children.Any(article => MatchesTreeFilter(article, filter)));
            _documentsView.Refresh();
        }
        finally
        {
            _isRestoringSelection = wasRestoringSelection;
        }

        UpdateEmptyTreeState();
        if (_selectedNode is not null && IsTreeNodeVisible(_selectedNode, filter))
        {
            SelectTreeItem(_selectedNode);
        }
    }

    private static bool MatchesTreeFilter(ArticleNode node, string filter)
    {
        return ContainsFilter(node.Name, filter) ||
               ContainsFilter(node.ShortName, filter) ||
               ContainsFilter(node.ArticleNumber, filter) ||
               ContainsFilter(node.SearchLine, filter) ||
               ContainsFilter(node.DocumentShortName, filter) ||
               ContainsFilter(node.ArticleType, filter);
    }

    private static bool ContainsFilter(string? value, string filter)
    {
        return !string.IsNullOrWhiteSpace(value) &&
               value.Contains(filter, StringComparison.CurrentCultureIgnoreCase);
    }

    private bool IsTreeNodeVisible(ArticleNode node, string filter)
    {
        if (filter.Length == 0)
        {
            return true;
        }

        if (node.DocumentId is long documentId)
        {
            var parent = _treeNodes.FirstOrDefault(document => document.Id == documentId);
            return parent is not null &&
                   (MatchesTreeFilter(parent, filter) || MatchesTreeFilter(node, filter));
        }

        return MatchesTreeFilter(node, filter) ||
               node.Children.Any(article => MatchesTreeFilter(article, filter));
    }

    private void EditorTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        MarkEditorDirty();
    }

    private void ArticleField_Changed(object sender, SelectionChangedEventArgs e)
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
        SaveStatusText.Text = string.Empty;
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
            : $"Удалить статью «{node.Name}»? Это действие нельзя отменить.";
        var answer = DialogService.Show(this, message, "Подтверждение удаления",
            MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            _repository.Delete(node);
            if (node.DocumentId is long documentId)
            {
                _treeNodes.FirstOrDefault(item => item.Id == documentId)?.Children.Remove(node);
            }
            else
            {
                _treeNodes.Remove(node);
            }

            RefreshQuickCopyArticleOptions();
            SetEditorNode(null);
            UpdateEmptyTreeState();
            SaveStatusText.Text = node.DocumentId is null ? "Документ удалён" : "Статья удалена";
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
        var title = isArticle ? ArticleNumberTextBox.Text.Trim() : NameTextBox.Text.Trim();
        var shortTitle = isArticle ? null : ShortNameTextBox.Text.Trim();
        var body = isArticle ? ArticleBodyTextBox.Text : string.Empty;
        var articleType = isArticle ? GetSelectedArticleType() : null;
        int? stars = isArticle ? _pendingStars : null;
        var punishment = isArticle ? PunishmentTextBox.Text : null;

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

        try
        {
            _repository.Save(_selectedNode, title, body, articleType, stars, punishment, shortTitle);
            _selectedNode.Name = title;
            if (isArticle)
            {
                _selectedNode.Body = body;
                _selectedNode.ArticleNumber = title;
                _selectedNode.ArticleType = articleType;
                _selectedNode.Stars = stars;
                _selectedNode.Punishment = punishment ?? string.Empty;
            }
            else
            {
                _selectedNode.ShortName = shortTitle ?? string.Empty;
                var documentLabel = string.IsNullOrWhiteSpace(shortTitle) ? title : shortTitle;
                foreach (var article in _selectedNode.Children)
                {
                    article.DocumentShortName = documentLabel;
                }
            }
            _isDirty = false;
            SaveButton.IsEnabled = false;
            EditorSaveStatusText.Text = "Сохранено";
            SaveStatusText.Text = string.Empty;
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
        ArticleNumberTextBox.IsEnabled = isArticle && _isEditMode;
        ArticleTypeComboBox.IsEnabled = isArticle && _isEditMode;
        StarsPanel.IsEnabled = isArticle && _isEditMode;
        ArticleBodyTextBox.IsEnabled = isArticle && _isEditMode;
        PunishmentTextBox.IsEnabled = isArticle && _isEditMode;
        SaveButton.IsEnabled = false;
        DeleteButton.IsEnabled = hasNode && _isEditMode;
        NameTextBox.Text = node?.Name ?? string.Empty;
        ShortNameTextBox.Text = node?.ShortName ?? string.Empty;
        ArticleNumberTextBox.Text = node?.ArticleNumber ?? string.Empty;
        ArticleBodyTextBox.Text = node?.Body ?? string.Empty;
        PunishmentTextBox.Text = node?.Punishment ?? string.Empty;
        _pendingStars = isArticle ? node!.Stars : null;
        UpdateStarButtons();
        ArticleTypeComboBox.SelectedIndex = node?.ArticleType switch
        {
            "Р" or "Региональная" => 1,
            "Ф" or "Федеральная" => 2,
            "Р/Ф" or "Обе" or "Федеральная и региональная" => 3,
            _ => 0
        };
        EditorHeading.Text = node?.Type ?? "Редактор";
        EditorSaveStatusText.Text = string.Empty;

        if (node is null)
        {
            EditorHintText.Text = "Выберите документ или статью в списке";
            AddArticleButton.IsEnabled = false;
        }
        else if (node.DocumentId is null)
        {
            EditorHintText.Text = "Документ · изменения сохраняются в локальную базу";
            AddArticleButton.IsEnabled = _isEditMode;
        }
        else
        {
            var parent = _treeNodes.FirstOrDefault(item => item.Id == node.DocumentId.Value);
            EditorHintText.Text = parent is null
                ? "Статья"
                : $"Статья в документе «{parent.Name}»";
            AddArticleButton.IsEnabled = parent is not null && _isEditMode;
        }

        _isLoadingEditor = false;
        UpdateViewNode(node);
        UpdateArticleMoveButtons();
    }

    private string? GetSelectedArticleType()
    {
        if (ArticleTypeComboBox.SelectedItem is not ComboBoxItem item ||
            item.Tag is not string value ||
            string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value;
    }

    private ArticleNode? GetSelectedDocument()
    {
        if (_selectedNode is null)
        {
            return null;
        }

        if (_selectedNode.DocumentId is null)
        {
            return _selectedNode;
        }

        return _treeNodes.FirstOrDefault(item => item.Id == _selectedNode.DocumentId.Value);
    }

    private void SelectNodeForEditing(ArticleNode node)
    {
        SelectTreeItem(node);
        SetEditorNode(node);
    }

    private void SelectTreeItem(ArticleNode node)
    {
        TreeViewItem? container;
        if (node.DocumentId is long documentId)
        {
            var parent = _treeNodes.FirstOrDefault(item => item.Id == documentId);
            if (parent is null)
            {
                return;
            }

            parent.IsExpanded = true;
            ArticleTree.UpdateLayout();
            var parentContainer = ArticleTree.ItemContainerGenerator.ContainerFromItem(parent) as TreeViewItem;
            parentContainer?.UpdateLayout();
            container = parentContainer?.ItemContainerGenerator.ContainerFromItem(node) as TreeViewItem;
        }
        else
        {
            ArticleTree.UpdateLayout();
            container = ArticleTree.ItemContainerGenerator.ContainerFromItem(node) as TreeViewItem;
        }

        if (container is not null)
        {
            _isRestoringSelection = true;
            container.IsSelected = true;
            _isRestoringSelection = false;
        }
    }

    private void UpdateEmptyTreeState()
    {
        if (_treeNodes.Count == 0)
        {
            EmptyTreeText.Text = "Документов пока нет\nДобавьте первый документ кнопкой выше";
            EmptyTreeText.Visibility = Visibility.Visible;
        }
        else if (_documentsView?.IsEmpty == true)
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
        else if (sender == ClickThroughCheckBox)
        {
            SetClickThrough(ClickThroughCheckBox.IsChecked == true);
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
        if (OpacitySlider.Value > 1)
        {
            _lastOpacity = Opacity;
        }

        SaveAppSettings();
    }

    private void ToggleOpacity()
    {
        if (Opacity > 0.8)
        {
            _lastOpacity = Opacity;
            SetOpacity(0.55);
        }
        else
        {
            SetOpacity(_lastOpacity > 0.8 ? _lastOpacity : 0.94);
        }
    }

    private void SetOpacity(double value)
    {
        _isRegisteringOpacity = true;
        Opacity = Math.Clamp(value, 0.35, 1.0);
        OpacitySlider.Value = Opacity * 100;
        OpacityValueText.Text = $"{OpacitySlider.Value:0}%";
        _isRegisteringOpacity = false;
        SaveAppSettings();
    }

    private void SetTopmost(bool value)
    {
        Topmost = value;
        UpdateSettingsControls();
        SaveAppSettings();
    }

    private void SetClickThrough(bool value, bool persist = true)
    {
        _isClickThrough = value;
        if (_windowHandle != IntPtr.Zero)
        {
            var extendedStyle = GetWindowLongPtr(_windowHandle, GwlExStyle).ToInt64();
            if (value)
            {
                extendedStyle |= WsExTransparent;
            }
            else
            {
                extendedStyle &= ~((long)WsExTransparent);
            }

            SetWindowLongPtr(_windowHandle, GwlExStyle, new IntPtr(extendedStyle));
            SetWindowPos(_windowHandle, IntPtr.Zero, 0, 0, 0, 0,
                SwpNoMove | SwpNoSize | SwpNoZOrder | SwpFrameChanged);
        }

        UpdateSettingsControls();
        if (persist)
        {
            SaveAppSettings();
        }
    }

    private void UpdateSettingsControls()
    {
        if (TopmostCheckBox is not null && ClickThroughCheckBox is not null)
        {
            _isUpdatingSettings = true;
            TopmostCheckBox.IsChecked = Topmost;
            ClickThroughCheckBox.IsChecked = _isClickThrough;
            _isUpdatingSettings = false;
        }
    }

    private void UpdateHotkeyStatus()
    {
        if (_unavailableHotkeys.Count > 0)
        {
            HotkeyStatusText.Text = $"Недоступны сочетания: {string.Join(", ", _unavailableHotkeys)}";
            HotkeyStatusText.Visibility = Visibility.Visible;
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint virtualKey);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private static IntPtr GetWindowLongPtr(IntPtr hWnd, int index) =>
        IntPtr.Size == 8
            ? GetWindowLongPtr64(hWnd, index)
            : new IntPtr(GetWindowLong32(hWnd, index));

    private static IntPtr SetWindowLongPtr(IntPtr hWnd, int index, IntPtr newValue) =>
        IntPtr.Size == 8
            ? SetWindowLongPtr64(hWnd, index, newValue)
            : new IntPtr(SetWindowLong32(hWnd, index, newValue.ToInt32()));

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int index, IntPtr newValue);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    private static extern int GetWindowLong32(IntPtr hWnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static extern int SetWindowLong32(IntPtr hWnd, int index, int newValue);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr insertAfter,
        int x, int y, int width, int height, uint flags);
}
