using System.Collections.ObjectModel;
using DogBrowser.App.Browser;
using DogBrowser.App.Theming;
using DogBrowser.App.ViewModels;
using DogBrowser.Core.Appearance;
using DogBrowser.Core.Import;
using DogBrowser.Core.Navigation;
using DogBrowser.Core.Persistence;
using DogBrowser.Core.Sites;
using DogBrowser.Core.Sync;
using DogBrowser.Core.Trails;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.Web.WebView2.Core;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;
using Windows.UI.Core;

namespace DogBrowser.App;

/// <summary>
/// The browser window: the Farejadas tree on the left, the current page on the right.
/// There are no tabs: every page is a node, and opening a link adds a node below the page it came from.
/// </summary>
public sealed partial class MainWindow : Window, IPageHost
{
    private const int WindowId = 1;
    private const int LivePageLimit = 6;

    private readonly BrowserServices _s;
    private readonly Dictionary<long, TrailNodeViewModel> _vms = new();
    private readonly Dictionary<long, PageView> _pages = new();
    private readonly LruPool<long> _pool = new(LivePageLimit);
    private readonly HashSet<long> _initiallyExpanded;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _saveStateTimer;
    private readonly SyncController _sync;
    private long? _currentId;
    private (string Command, DateTime At) _lastCommand;
    private bool _isFullScreen;
    private GridLength _sidebarWidth;
    private bool _draggingSplitter;
    private double _splitterStartX;
    private double _splitterStartWidth;

    public MainWindow(BrowserServices services)
    {
        _s = services;
        InitializeComponent();

        AppWindow.SetIcon("Assets/DogBrowser.ico");
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1400, 900));

        // Our own title strip: the window's content runs to the top edge.
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBarArea);
        RestoreSidebarWidth();
        BuildAccentSwatches();
        ApplyTheme();
        _s.Theme.Changed += (_, _) => ApplyTheme();
        _s.Theme.SystemThemeChanged += (_, _) => DispatcherQueue.TryEnqueue(() =>
        {
            if (_s.Theme.Settings.Theme == ThemeMode.System)
                _s.Theme.Refresh();
        });

        var state = _s.Db.LoadWindowState(WindowId);
        _initiallyExpanded = state.ExpandedNodeIds.ToHashSet();
        _saveStateTimer = DispatcherQueue.CreateTimer();
        _saveStateTimer.Interval = TimeSpan.FromMilliseconds(500);
        _saveStateTimer.IsRepeating = false;
        _saveStateTimer.Tick += (_, _) => SaveWindowState();

        _s.Trails.EnsureTrailhead();
        BuildTree();
        _s.Trails.Changed += OnTrailChanged;
        _s.Sites.Changed += async (_, _) =>
        {
            foreach (var page in _pages.Values)
                await page.RefreshPageScriptAsync();
        };
        _s.Adblock.EngineChanged += (_, _) => DispatcherQueue.TryEnqueue(UpdateStatus);

        AdblockToggle.IsChecked = _s.Adblock.Enabled;
        _updates = new UpdateController(_s.Db);
        AutoUpdateToggle.IsChecked = _updates.AutoCheck;
        if (UpdateController.IsInstalled && !_s.IsPrivate)
            _ = CheckForUpdateLaterAsync();
        RegisterShortcuts();
        Tree.KeyDown += Tree_KeyDown;
        DownloadsList.ItemsSource = _s.Downloads.Items;
        _s.Downloads.Changed += (_, _) => UpdateDownloadsBadge();
        _s.Downloads.Started += (_, _) => ShowDownloads();
        UpdateDownloadsBadge();
        // On start-up the rows do not exist yet when the current page is chosen: select it again once they do.
        Tree.Loaded += (_, _) => DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (_currentId is { } id)
                RevealInTree(id);
        });

        _s.Trails.Reloaded += (_, _) => OnTreeReloaded();
        _sync = new SyncController(_s, DispatcherQueue);
        _sync.SettingChanged += OnSyncedSettingChanged;
        _conf = new ConfController(_s, DispatcherQueue);
        _conf.SettingApplied += (key, value) => ApplyOutsideSetting(key, value);
        if (_s.IsPrivate)
            ShowAsPrivate();
        ShowProfileName();
        var confWarnings = TryLoadLinkedConf();
        if (confWarnings.Count > 0)
        {
            void ShowConfWarnings(object sender, RoutedEventArgs e)
            {
                RootGrid.Loaded -= ShowConfWarnings;
                _ = ShowMessageAsync("Arquivo de configurações", "Algumas linhas do .conf ficaram de fora:\n\n" + string.Join("\n", confWarnings));
            }
            RootGrid.Loaded += ShowConfWarnings;
        }
        _sync.Start();

        Closed += (_, _) =>
        {
            SaveWindowState();
            _sync.Dispose();
        };

        if (state.CurrentNodeId is { } current && _s.Trails.Get(current) is { IsOpen: true, Kind: NodeKind.Page })
            ShowNode(current);
        else
            UpdateStatus();
    }

    /// <summary>Top level of the tree (trailheads and folders).</summary>
    public ObservableCollection<TrailNodeViewModel> Roots { get; } = new();

    public ObservableCollection<SearchResultViewModel> SearchResults { get; } = new();

    private readonly UpdateController _updates;
    private readonly ConfController _conf;
    private DogBrowser.Core.Updates.UpdateInfo? _pendingUpdate;

    private TrailNode? Current => _currentId is { } id ? _s.Trails.Get(id) : null;
    private PageView? CurrentPage => _currentId is { } id ? _pages.GetValueOrDefault(id) : null;

    /// <summary>Used by the CI smoke test: is the window up, with the tree and a live web view?</summary>
    internal (bool Ok, string Detail) SmokeCheck()
    {
        var page = CurrentPage;
        var source = page?.Core?.Source;
        var isPrivate = page?.Core?.Profile.IsInPrivateModeEnabled ?? false;
        var ok = isPrivate == _s.IsPrivate && Content is FrameworkElement { IsLoaded: true } && Roots.Count > 0 && source is not null && source.StartsWith("https://example.com", StringComparison.Ordinal);
        return (ok, $"roots={Roots.Count} pages={_pages.Count} private={isPrivate} source={source ?? "none"} title=\"{Current?.Title}\" adblock={(_s.Adblock.Engine is null ? "loading" : "ready")} blocked={page?.BlockedCount ?? 0}");
    }

    // ---------------------------------------------------------------- opening pages

    /// <summary>Opens a URL that came from another app (Dog as the default browser).</summary>
    public void OpenFromOutside(string url) => OpenTyped(url, inCurrentPage: false);

    public void BringToFront()
    {
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } p)
            p.Restore();
        AppWindow.Show();
        Activate();
    }

    private void OpenTyped(string text, bool inCurrentPage)
    {
        var url = CommandParser.ToUrl(text, _s.SearchTemplate);
        if (inCurrentPage && CurrentPage is { } page)
        {
            page.Navigate(url);
            page.View.Focus(FocusState.Programmatic);
            return;
        }
        var trailhead = _currentId is { } id ? _s.Trails.GetTrailheadOf(id)?.Id : SelectedTrailheadId();
        var decision = _s.Router.Decide(new NavigationRequest(url, null, NavigationOrigin.Typed, CurrentTrailheadId: trailhead));
        if (_s.Router.Apply(decision) is { } node)
            ShowNode(node.Id);
    }

    private long? SelectedTrailheadId() =>
        Tree.SelectedItem is TrailNodeViewModel vm ? _s.Trails.GetTrailheadOf(vm.Id)?.Id : null;

    private void ShowNode(long id, bool focusPage = true)
    {
        var node = _s.Trails.Get(id);
        if (node is not { IsOpen: true })
            return;

        if (node.Kind != NodeKind.Page)
        {
            if (_vms.TryGetValue(id, out var groupVm))
                groupVm.IsExpanded = !groupVm.IsExpanded;
            return;
        }

        MarkCurrentRow(id);
        _currentId = id;
        RevealInTree(id);

        var page = GetOrCreatePage(node);
        foreach (var evicted in _pool.Touch(id))
            _ = ReleasePageAsync(evicted);

        foreach (var p in _pages.Values)
            p.View.Visibility = p == page ? Visibility.Visible : Visibility.Collapsed;
        EmptyState.Visibility = Visibility.Collapsed;

        _s.Trails.MarkVisited(id);
        ShowPageTitle(node);
        UpdateStatus();
        if (focusPage)
            page.View.Focus(FocusState.Programmatic);
        SaveWindowStateSoon();
    }

    private PageView GetOrCreatePage(TrailNode node)
    {
        if (_pages.TryGetValue(node.Id, out var existing))
            return existing;
        var page = new PageView(node.Id, _s, this);
        _pages[node.Id] = page;
        WebHost.Children.Add(page.View);
        _ = page.InitializeAsync(node.Url ?? "about:blank", node.ScrollY);
        return page;
    }

    private async Task ReleasePageAsync(long id)
    {
        if (!_pages.Remove(id, out var page))
            return;
        await page.SaveScrollAsync();
        WebHost.Children.Remove(page.View);
        page.Dispose();
    }

    private void MarkCurrentRow(long? id)
    {
        if (_currentId is { } old && _vms.TryGetValue(old, out var oldVm))
            oldVm.IsCurrent = false;
        if (id is { } now && _vms.TryGetValue(now, out var newVm))
            newVm.IsCurrent = true;
    }

    private void ShowEmpty()
    {
        MarkCurrentRow(null);
        _currentId = null;
        foreach (var p in _pages.Values)
            p.View.Visibility = Visibility.Collapsed;
        EmptyState.Visibility = Visibility.Visible;
        ShowPageTitle(null);
        UpdateStatus();
        SaveWindowStateSoon();
    }

    private void CloseNode(long id)
    {
        var wasCurrent = _currentId is { } cur && (cur == id || _s.Trails.GetAncestors(cur).Any(a => a.Id == id));
        var next = _s.Trails.SuggestFocusAfterClose(id);
        _s.Trails.Close(id);
        if (!wasCurrent)
            return;
        if (next is { Kind: NodeKind.Page, IsOpen: true })
            ShowNode(next.Id);
        else
            ShowEmpty();
    }

    // ---------------------------------------------------------------- tree view models

    private void BuildTree()
    {
        Roots.Clear();
        _vms.Clear();
        foreach (var node in _s.Trails.GetChildren(null))
            Roots.Add(CreateVm(node));
    }

    private TrailNodeViewModel CreateVm(TrailNode node)
    {
        var expanded = _initiallyExpanded.Contains(node.Id) || (node.Kind == NodeKind.Trailhead && _initiallyExpanded.Count == 0);
        var vm = new TrailNodeViewModel(node, expanded);
        vm.ExpandedChanged += (_, _) => SaveWindowStateSoon();
        vm.IsCurrent = node.Id == _currentId;
        _vms[node.Id] = vm;
        foreach (var child in _s.Trails.GetChildren(node.Id))
            vm.Children.Add(CreateVm(child));
        return vm;
    }

    private ObservableCollection<TrailNodeViewModel>? CollectionFor(long? parentId) =>
        parentId is null ? Roots : _vms.TryGetValue(parentId.Value, out var p) ? p.Children : null;

    private void InsertVm(TrailNode node)
    {
        if (CollectionFor(node.ParentId) is not { } siblings)
            return; // parent not shown (closed)
        var vm = _vms.TryGetValue(node.Id, out var existing) ? existing : CreateVm(node);
        var index = _s.Trails.GetChildren(node.ParentId).ToList().FindIndex(n => n.Id == node.Id);
        siblings.Insert(Math.Clamp(index, 0, siblings.Count), vm);
    }

    private void RemoveVm(long id, long? parentId)
    {
        if (!_vms.TryGetValue(id, out var vm))
            return;
        if (CollectionFor(parentId) is { } list && list.Remove(vm))
            return;
        // The tree control may already have moved it during drag and drop.
        if (Roots.Remove(vm))
            return;
        foreach (var other in _vms.Values)
            if (other.Children.Remove(vm))
                return;
    }

    private IEnumerable<long> VmSubtreeIds(long id)
    {
        if (!_vms.TryGetValue(id, out var vm))
            yield break;
        foreach (var child in vm.Children)
        {
            yield return child.Id;
            foreach (var d in VmSubtreeIds(child.Id))
                yield return d;
        }
    }

    private void ForgetVmSubtree(long id)
    {
        if (_vms.Remove(id, out var vm))
            foreach (var child in vm.Children.ToList())
                ForgetVmSubtree(child.Id);
    }

    private void OnTrailChanged(object? sender, TrailChange change)
    {
        var node = change.Node;
        switch (change.Kind)
        {
            case TrailChangeKind.Added:
                InsertVm(node);
                break;

            case TrailChangeKind.Updated:
                if (_vms.TryGetValue(node.Id, out var vm))
                    vm.Update(node);
                if (node.Id == _currentId)
                    ShowPageTitle(node);
                break;

            case TrailChangeKind.Moved:
                RemoveVm(node.Id, change.OldParentId);
                InsertVm(node);
                break;

            case TrailChangeKind.Closed:
            case TrailChangeKind.Deleted:
                RemoveVm(node.Id, change.OldParentId ?? node.ParentId);
                var gone = VmSubtreeIds(node.Id).Append(node.Id).ToHashSet();
                ForgetVmSubtree(node.Id);
                foreach (var id in gone)
                {
                    _pool.Remove(id);
                    if (_pages.Remove(id, out var page))
                    {
                        WebHost.Children.Remove(page.View);
                        page.Dispose();
                    }
                }
                break;

            case TrailChangeKind.Reopened:
                // Closed ancestors come back too: insert the topmost node that has no row yet.
                var top = node;
                foreach (var ancestor in _s.Trails.GetAncestors(node.Id))
                {
                    if (_vms.ContainsKey(ancestor.Id))
                        break;
                    top = ancestor;
                }
                if (!_vms.ContainsKey(top.Id))
                    InsertVm(top);
                break;
        }
    }

    /// <summary>Another computer's changes were merged: rebuild the tree and drop pages that went away.</summary>
    private void OnTreeReloaded()
    {
        var expanded = _vms.Values.Where(v => v.IsExpanded).Select(v => v.Id).ToHashSet();
        _initiallyExpanded.Clear();
        _initiallyExpanded.UnionWith(expanded);
        BuildTree();

        foreach (var id in _pages.Keys.ToList())
        {
            if (_s.Trails.Get(id) is { IsOpen: true })
                continue;
            _pool.Remove(id);
            if (_pages.Remove(id, out var page))
            {
                WebHost.Children.Remove(page.View);
                page.Dispose();
            }
        }

        if (_currentId is { } cur && _s.Trails.Get(cur) is { IsOpen: true })
            RevealInTree(cur);
        else if (_currentId is not null)
            ShowEmpty();
    }

    private void OnSyncedSettingChanged(object? sender, SyncedSetting setting) => ApplyOutsideSetting(setting.Key, setting.Value);

    /// <summary>A setting changed outside this window (sync, a .conf file): apply it now.</summary>
    private async void ApplyOutsideSetting(string key, string value)
    {
        var setting = new SyncedSetting(key, value, DateTimeOffset.UtcNow);
        switch (setting.Key)
        {
            case "layout.sidebarWidth":
                if (SidebarColumn.Width.Value > 0)
                    RestoreSidebarWidth();
                break;
            case UpdateController.AutoSetting:
                AutoUpdateToggle.IsChecked = setting.Value != "false";
                break;
            case "adblock.enabled":
                _s.Adblock.Enabled = setting.Value != "false";
                AdblockToggle.IsChecked = _s.Adblock.Enabled;
                foreach (var page in _pages.Values)
                    await page.RefreshPageScriptAsync();
                UpdateStatus();
                break;
            case "search.template":
                _s.SearchTemplate = setting.Value;
                break;
            case { } k when k.StartsWith("reader.", StringComparison.Ordinal):
                foreach (var page in _pages.Values)
                    _ = page.RefreshReaderAsync();
                break;
            case { } k when k.StartsWith("appearance.", StringComparison.Ordinal):
                _s.Theme.ReloadFromStore(); // theme or accent changed on another computer
                break;
        }
    }

    private async void Sync_Click(object sender, RoutedEventArgs e)
    {
        var detected = FolderSync.DetectGoogleDriveFolder();
        // Each profile syncs in its own subfolder, so two profiles never mix their farejadas.
        if (detected is not null && !_s.Profile.IsDefault)
            detected = Path.Combine(detected, "Perfis", SafeFolderName(_s.Profile.Name));
        var on = _sync.Sync is not null;
        string Status()
        {
            if (_sync.Sync is not { } sync)
                return detected is null
                    ? "Desligada. Não encontrei o Google Drive para computador neste PC: instale-o ou escolha outra pasta sincronizada."
                    : $"Desligada. Encontrei o Google Drive em:\n{detected}";
            var lines = new List<string>
            {
                $"Ligada, na pasta:\n{sync.Folder}",
                "",
                $"Este computador: {sync.DeviceName}",
                $"Última leitura: {sync.LastPull?.ToLocalTime().ToString("g") ?? "—"}",
                $"Última gravação: {sync.LastPush?.ToLocalTime().ToString("g") ?? "—"}",
            };
            if (_sync.LastError is { } err)
                lines.Add($"Erro: {err}");
            return string.Join("\n", lines);
        }

        var dialog = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            Title = "Sincronização entre computadores",
            Content = new TextBlock
            {
                Text = Status() + "\n\nAs farejadas, as regras por site e as configurações vão num arquivo por computador nessa pasta. O app do Google Drive leva os arquivos para a nuvem; não há login no Dog.",
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true,
            },
            PrimaryButtonText = on ? "Sincronizar agora" : "Usar o Google Drive",
            IsPrimaryButtonEnabled = on || detected is not null,
            SecondaryButtonText = on ? "Desligar" : "Escolher outra pasta…",
            CloseButtonText = "Fechar",
            DefaultButton = ContentDialogButton.Primary,
        };

        switch (await dialog.ShowAsync())
        {
            case ContentDialogResult.Primary when on:
                _sync.Pull();
                _sync.Push();
                break;
            case ContentDialogResult.Primary:
                _sync.Enable(detected!);
                break;
            case ContentDialogResult.Secondary when on:
                _sync.Disable();
                break;
            case ContentDialogResult.Secondary:
                var picker = new Windows.Storage.Pickers.FolderPicker();
                WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
                picker.FileTypeFilter.Add("*");
                if (await picker.PickSingleFolderAsync() is { } folder)
                    _sync.Enable(folder.Path);
                break;
        }
    }

    private void RevealInTree(long id)
    {
        foreach (var ancestor in _s.Trails.GetAncestors(id))
            if (_vms.TryGetValue(ancestor.Id, out var a))
                a.IsExpanded = true;
        if (_vms.TryGetValue(id, out var vm))
            Tree.SelectedItem = vm;
    }

    // ---------------------------------------------------------------- IPageHost

    public void OnLinkRequested(PageView page, string url, LinkModifiers modifiers)
    {
        if (!UrlSafety.IsWeb(url))
            return; // PageView already checks; the tree only ever gets web pages from a page
        var decision = _s.Router.Decide(new NavigationRequest(url, page.NodeId, NavigationOrigin.LinkClick, modifiers));
        switch (decision.Action)
        {
            case RouteAction.StayInPage:
                page.Navigate(url);
                break;
            case RouteAction.FocusExisting:
                ShowNode(decision.NodeId!.Value);
                break;
            default:
                if (_s.Router.Apply(decision) is not { } node)
                    return;
                // Ctrl/middle click opens in the background, like a background tab.
                if (modifiers.HasFlag(LinkModifiers.Ctrl))
                    RevealParent(node);
                else
                    ShowNode(node.Id);
                break;
        }
    }

    private void RevealParent(TrailNode node)
    {
        if (node.ParentId is { } pid && _vms.TryGetValue(pid, out var parent))
            parent.IsExpanded = true;
    }

    public async void OnNewWindowRequested(PageView page, CoreWebView2NewWindowRequestedEventArgs e)
    {
        var features = e.WindowFeatures;
        var hasFeatures = features.HasSize || features.HasPosition;
        var isBlank = string.IsNullOrEmpty(e.Uri) || e.Uri.StartsWith("about:blank", StringComparison.OrdinalIgnoreCase);

        // A window the user did not ask for (no click or key behind it) is a pop-under ad or a
        // page opening windows in a loop, whether it has a size or not. Logins and payments open
        // their popup from a click, so they still work; Edge's own popup blocker does the same.
        if (!e.IsUserInitiated)
        {
            e.Handled = true;
            return;
        }

        var decision = _s.Router.Decide(new NavigationRequest(e.Uri, page.NodeId, NavigationOrigin.NewWindow, HasWindowFeatures: hasFeatures));
        if (decision.Action == RouteAction.OpenPopup)
        {
            var deferral = e.GetDeferral();
            try
            {
                var popup = new PopupWindow(features);
                popup.Activate();
                var popupCore = await popup.InitializeAsync(_s);
                _s.Downloads.Attach(popupCore);
                e.NewWindow = popupCore;
                e.Handled = true;
            }
            finally
            {
                deferral.Complete();
            }
            return;
        }

        e.Handled = true;
        if (!UrlSafety.IsWeb(e.Uri))
        {
            // mailto:, zoommtg:... go through the page, so the web view asks before opening the app.
            // file://, javascript: and the like are dropped: a page must not open them through Dog.
            if (UrlSafety.IsExternalApp(e.Uri) && e.IsUserInitiated)
                page.Navigate(e.Uri);
            return;
        }
        switch (decision.Action)
        {
            case RouteAction.StayInPage:
                page.Navigate(e.Uri);
                break;
            case RouteAction.FocusExisting:
                ShowNode(decision.NodeId!.Value);
                break;
            default:
                if (_s.Router.Apply(decision) is { } node)
                    ShowNode(node.Id);
                break;
        }
    }

    /// <summary>Shortcuts the page script forwards. Any script on a page can post these, so only
    /// the page on screen is heard (a page in the background must not close or switch the one you
    /// are reading), and only for the shortcuts the script really forwards.</summary>
    public void OnPageCommand(PageView page, string command)
    {
        if (page.NodeId != _currentId || !PageCommands.Contains(command))
            return;
        RunCommand(command);
    }

    private static readonly HashSet<string> PageCommands =
    [
        "command-box", "close-page", "reopen", "new-trailhead", "private-window", "toggle-sidebar", "search-trails",
        "next-page", "previous-page", "parent-page", "shortcuts", "history", "downloads", "reader",
    ];

    public void OnPageStateChanged(PageView page)
    {
        _pool.SetPinned(page.NodeId, page.IsAudible); // keep playing audio alive
        if (page.NodeId == _currentId)
            UpdateStatus();
    }

    public void OnPageCloseRequested(PageView page)
    {
        // window.close() from a page in the background would make a page vanish unseen.
        if (page.NodeId == _currentId)
            CloseNode(page.NodeId);
    }

    public void OnFullScreenChanged(PageView page, bool fullScreen)
    {
        if (fullScreen == _isFullScreen)
            return;
        _isFullScreen = fullScreen;
        if (fullScreen)
        {
            _sidebarWidth = SidebarColumn.Width;
            SidebarColumn.MinWidth = 0;
            SidebarColumn.Width = new GridLength(0);
            Splitter.Visibility = Visibility.Collapsed;
            TitleRow.Height = new GridLength(0);
            PageCard.Margin = new Thickness(0);
            PageCard.CornerRadius = new CornerRadius(0);
            PageCard.BorderThickness = new Thickness(0);
            AppWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
        }
        else
        {
            SidebarColumn.MinWidth = 200;
            SidebarColumn.Width = _sidebarWidth;
            Splitter.Visibility = Visibility.Visible;
            TitleRow.Height = new GridLength(40);
            PageCard.Margin = new Thickness(0, 0, 8, 8);
            PageCard.CornerRadius = new CornerRadius(8);
            PageCard.BorderThickness = new Thickness(1);
            AppWindow.SetPresenter(AppWindowPresenterKind.Default);
        }
    }

    // ---------------------------------------------------------------- commands and shortcuts

    private void RegisterShortcuts()
    {
        void Add(VirtualKey key, VirtualKeyModifiers mods, string command)
        {
            var accel = new KeyboardAccelerator { Key = key, Modifiers = mods };
            accel.Invoked += (_, e) =>
            {
                e.Handled = true;
                RunCommand(command);
            };
            RootGrid.KeyboardAccelerators.Add(accel);
        }

        RootGrid.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
        Add(VirtualKey.L, VirtualKeyModifiers.Control, "command-box");
        Add(VirtualKey.T, VirtualKeyModifiers.Control, "command-box");
        Add(VirtualKey.W, VirtualKeyModifiers.Control, "close-page");
        Add(VirtualKey.T, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift, "reopen");
        Add(VirtualKey.N, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift, "new-trailhead");
        Add(VirtualKey.P, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift, "private-window");
        Add(VirtualKey.B, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift, "toggle-sidebar");
        Add(VirtualKey.F5, VirtualKeyModifiers.None, "reload");
        Add(VirtualKey.R, VirtualKeyModifiers.Control, "reload");
        Add(VirtualKey.Left, VirtualKeyModifiers.Menu, "back");
        Add(VirtualKey.Right, VirtualKeyModifiers.Menu, "forward");
        Add(VirtualKey.Up, VirtualKeyModifiers.Menu, "parent-page");
        Add(VirtualKey.F, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift, "search-trails");
        Add(VirtualKey.Tab, VirtualKeyModifiers.Control, "next-page");
        Add(VirtualKey.Tab, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift, "previous-page");
        Add(VirtualKey.PageDown, VirtualKeyModifiers.Control, "next-page");
        Add(VirtualKey.PageUp, VirtualKeyModifiers.Control, "previous-page");
        Add(VirtualKey.F1, VirtualKeyModifiers.None, "shortcuts");
        Add(VirtualKey.H, VirtualKeyModifiers.Control, "history");
        Add(VirtualKey.J, VirtualKeyModifiers.Control, "downloads");
        Add(VirtualKey.F9, VirtualKeyModifiers.None, "reader");
    }

    /// <summary>Every shortcut, for the "Atalhos de teclado" dialog. Keep in step with RegisterShortcuts and page-script.js.</summary>
    private static readonly (string Keys, string What)[] ShortcutList =
    [
        ("Ctrl+L  ou  Ctrl+T", "Endereço ou busca"),
        ("Enter / Shift+Enter", "Abrir como página nova / na página atual"),
        ("Ctrl+Shift+F", "Buscar nas farejadas"),
        ("Ctrl+Tab  /  Ctrl+Shift+Tab", "Próxima / anterior página aberta"),
        ("Ctrl+PgDn  /  Ctrl+PgUp", "Próxima / anterior página aberta"),
        ("Alt+←  /  Alt+→", "Voltar / avançar"),
        ("Alt+↑", "Ir para a página de onde esta veio"),
        ("F5  ou  Ctrl+R", "Recarregar"),
        ("Ctrl+W  ou  clique com a rodinha", "Fechar a página"),
        ("Ctrl+Shift+T", "Reabrir a última fechada"),
        ("Ctrl+Shift+N", "Nova farejada"),
        ("Ctrl+Shift+P", "Nova janela anônima"),
        ("Ctrl+Shift+B", "Mostrar ou esconder a barra lateral"),
        ("Delete  /  F2", "Na árvore: fechar / renomear"),
        ("Ctrl+H", "Histórico"),
        ("Ctrl+J", "Downloads"),
        ("F9", "Modo de leitura (Esc sai)"),
        ("Ctrl+F", "Procurar na página"),
        ("Ctrl+  +  /  −  /  0", "Zoom"),
        ("Ctrl+clique", "Abrir link em segundo plano"),
        ("Shift+clique", "Abrir link ao lado"),
        ("Alt+clique", "Duplicar"),
        ("F1", "Esta lista"),
    ];

    private void RunCommand(string command)
    {
        // The same shortcut can arrive from XAML and from the page script.
        var now = DateTime.UtcNow;
        if (_lastCommand.Command == command && now - _lastCommand.At < TimeSpan.FromMilliseconds(200))
            return;
        _lastCommand = (command, now);

        switch (command)
        {
            case "command-box":
                if (SidebarColumn.Width.Value == 0)
                    ToggleSidebar();
                CommandBox.Text = Current?.Url ?? "";
                CommandBox.Focus(FocusState.Keyboard);
                if (FindTextBox(CommandBox) is { } box)
                    box.SelectAll();
                break;
            case "close-page":
                if (_currentId is { } id)
                    CloseNode(id);
                break;
            case "reopen":
                if (_s.Trails.ReopenLastClosed() is { } reopened)
                    ShowNode(reopened.Kind == NodeKind.Page ? reopened.Id : FirstPageIn(reopened.Id) ?? reopened.Id);
                break;
            case "new-trailhead":
                _ = CreateTrailheadAsync();
                break;
            case "private-window":
                StartDog("--incognito", "--profile", _s.Profile.Id);
                break;
            case "toggle-sidebar":
                ToggleSidebar();
                break;
            case "reload":
                CurrentPage?.Reload();
                break;
            case "back":
                GoBack();
                break;
            case "parent-page":
                if (_currentId is { } child && _s.Trails.ParentPage(child) is { } parent)
                    ShowNode(parent.Id);
                break;
            case "search-trails":
                OpenTrailSearch();
                break;
            case "next-page":
            case "previous-page":
                if (_s.Trails.NextOpenPage(_currentId, backwards: command == "previous-page") is { } next)
                {
                    RevealInTree(next.Id);
                    ShowNode(next.Id);
                }
                break;
            case "shortcuts":
                _ = ShowShortcutsAsync();
                break;
            case "history":
                if (HistoryPanel.Visibility == Visibility.Visible)
                    CloseHistory();
                else
                    OpenHistory();
                break;
            case "downloads":
                ShowDownloads();
                break;
            case "forward":
                CurrentPage?.GoForward();
                break;
            case "reader":
                if (CurrentPage is { } readerPage)
                    _ = readerPage.ToggleReaderAsync();
                break;
        }
    }

    private long? FirstPageIn(long id) => _s.Trails.GetDescendants(id, includeClosed: false).FirstOrDefault(n => n.Kind == NodeKind.Page)?.Id;

    private void ToggleSidebar()
    {
        if (SidebarColumn.Width.Value > 0)
        {
            _sidebarWidth = SidebarColumn.Width;
            SidebarColumn.MinWidth = 0;
            SidebarColumn.Width = new GridLength(0);
        }
        else
        {
            SidebarColumn.MinWidth = 200;
            SidebarColumn.Width = _sidebarWidth.Value > 0 ? _sidebarWidth : new GridLength(DefaultSidebarWidth);
        }
    }

    private static TextBox? FindTextBox(DependencyObject root)
    {
        for (var i = 0; i < Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(root, i);
            if (child is TextBox tb)
                return tb;
            if (FindTextBox(child) is { } found)
                return found;
        }
        return null;
    }

    private async Task CreateTrailheadAsync()
    {
        var name = await PromptAsync("Nova farejada", "Nome", "Nova farejada");
        if (name is null)
            return;
        var head = _s.Trails.CreateTrailhead(name.Length > 0 ? name : "Nova farejada");
        if (_vms.TryGetValue(head.Id, out var vm))
        {
            vm.IsExpanded = true;
            Tree.SelectedItem = vm;
        }
        ShowEmpty();
        CommandBox.Focus(FocusState.Keyboard);
    }

    // ---------------------------------------------------------------- UI events

    private void CommandBox_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        var text = args.QueryText;
        if (string.IsNullOrWhiteSpace(text))
            return;
        var shift = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(CoreVirtualKeyStates.Down);
        sender.Text = "";
        OpenTyped(text, inCurrentPage: shift);
    }

    private void CommandBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape)
        {
            CommandBox.Text = "";
            CurrentPage?.View.Focus(FocusState.Programmatic);
            e.Handled = true;
        }
    }

    private void Tree_ItemInvoked(TreeView sender, TreeViewItemInvokedEventArgs args)
    {
        if (args.InvokedItem is TrailNodeViewModel vm)
            ShowNode(vm.Id, focusPage: false);
    }

    private void Tree_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (Tree.SelectedItem is not TrailNodeViewModel vm)
            return;
        switch (e.Key)
        {
            case VirtualKey.Delete:
                CloseNode(vm.Id);
                e.Handled = true;
                break;
            case VirtualKey.F2:
                _ = RenameAsync(vm.Id);
                e.Handled = true;
                break;
        }
    }

    private void Tree_DragItemsCompleted(TreeView sender, TreeViewDragItemsCompletedEventArgs args)
    {
        if (args.DropResult == Windows.ApplicationModel.DataTransfer.DataPackageOperation.None)
            return;
        var newParent = args.NewParentItem as TrailNodeViewModel;
        var siblings = newParent?.Children ?? Roots;
        foreach (var vm in args.Items.OfType<TrailNodeViewModel>())
        {
            var index = siblings.IndexOf(vm);
            try
            {
                _s.Trails.Move(vm.Id, newParent?.Id, index < 0 ? siblings.Count : index);
            }
            catch (InvalidOperationException)
            {
                // Dropped inside itself: put the view back as the store has it.
            }
        }
        // The control moves items itself; rebuild once so the view matches the store exactly.
        var expanded = _vms.Values.Where(v => v.IsExpanded).Select(v => v.Id).ToHashSet();
        _initiallyExpanded.Clear();
        _initiallyExpanded.UnionWith(expanded);
        BuildTree();
        if (_currentId is { } cur)
            RevealInTree(cur);
        SaveWindowStateSoon();
    }

    /// <summary>The same names as on the Mac and on Linux.</summary>
    private static readonly (PopupPolicy Policy, string Name)[] PopupPolicies =
    [
        (PopupPolicy.Auto, "Automático"),
        (PopupPolicy.AlwaysPage, "Sempre como página"),
        (PopupPolicy.AlwaysPopup, "Sempre como janela"),
    ];

    private void TreeItem_ContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (sender is not FrameworkElement { DataContext: TrailNodeViewModel vm } || _s.Trails.Get(vm.Id) is not { } node)
            return;
        args.Handled = true;
        var menu = BuildNodeMenu(node);
        if (args.TryGetPosition(sender, out var point))
            menu.ShowAt(sender, point);
        else
            menu.ShowAt((FrameworkElement)sender);
    }

    private MenuFlyout BuildNodeMenu(TrailNode node)
    {
        var menu = new MenuFlyout();
        MenuFlyoutItem Item(string text, Action action, string? glyph = null)
        {
            var item = new MenuFlyoutItem { Text = text };
            if (glyph is not null)
                item.Icon = new FontIcon { Glyph = glyph };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
            return item;
        }

        if (node.Kind == NodeKind.Page && node.Url is { } url)
        {
            Item("Copiar endereço", () =>
            {
                var data = new DataPackage();
                data.SetText(url);
                Clipboard.SetContent(data);
            }, "");
            Item("Editar endereço…", () => _ = EditUrlAsync(node.Id), "");

            var host = UrlNormalizer.HostOf(url);
            if (host is not null)
            {
                menu.Items.Add(new MenuFlyoutSeparator());
                var rule = _s.Sites.For(url);
                var inPlace = new ToggleMenuFlyoutItem { Text = $"Links ficam na mesma página em {host}", IsChecked = rule.LinksInPlace };
                inPlace.Click += (_, _) => _s.Sites.Set(rule with { Domain = string.IsNullOrEmpty(rule.Domain) ? host : rule.Domain, LinksInPlace = inPlace.IsChecked });
                menu.Items.Add(inPlace);
                var paused = new ToggleMenuFlyoutItem { Text = $"Pausar bloqueador em {host}", IsChecked = rule.AdblockPaused };
                paused.Click += (_, _) =>
                {
                    _s.Sites.Set(rule with { Domain = string.IsNullOrEmpty(rule.Domain) ? host : rule.Domain, AdblockPaused = paused.IsChecked });
                    _pages.GetValueOrDefault(node.Id)?.Reload();
                };
                menu.Items.Add(paused);
                var windows = new MenuFlyoutSubItem { Text = $"Janelas novas em {host}" };
                foreach (var (policy, name) in PopupPolicies)
                    AddChoice(windows, name, rule.PopupPolicy == policy,
                        () => _s.Sites.Set(rule with { Domain = string.IsNullOrEmpty(rule.Domain) ? host : rule.Domain, PopupPolicy = policy }));
                menu.Items.Add(windows);
            }
            menu.Items.Add(new MenuFlyoutSeparator());
        }

        Item("Renomear… (F2)", () => _ = RenameAsync(node.Id), "");
        Item("Escolher emoji…", () => _ = ChooseEmojiAsync(node.Id), "");
        Item("Copiar como Markdown", () =>
        {
            var data = new DataPackage();
            data.SetText(MarkdownTrails.Export(_s.Trails, node.Id));
            Clipboard.SetContent(data);
        }, "");
        menu.Items.Add(new MenuFlyoutSeparator());
        Item(node.Kind == NodeKind.Page ? "Fechar página e as de baixo (Del)" : "Fechar farejada (Del)", () => CloseNode(node.Id), "");
        return menu;
    }

    private void NewTrailhead_Click(object sender, RoutedEventArgs e) => RunCommand("new-trailhead");

    private void Reopen_Click(object sender, RoutedEventArgs e) => RunCommand("reopen");

    private async void AdblockToggle_Click(object sender, RoutedEventArgs e)
    {
        _s.SetAdblockEnabled(AdblockToggle.IsChecked);
        foreach (var page in _pages.Values)
            await page.RefreshPageScriptAsync();
        CurrentPage?.Reload();
        UpdateStatus();
    }

    private async void UpdateLists_Click(object sender, RoutedEventArgs e)
    {
        BlockedText.Text = "Atualizando listas…";
        await _s.Adblock.RefreshAsync();
        UpdateStatus();
    }

    private async void ImportMarkdown_Click(object sender, RoutedEventArgs e)
    {
        var content = Clipboard.GetContent();
        if (!content.Contains(StandardDataFormats.Text))
            return;
        var text = await content.GetTextAsync();
        var head = _s.Trails.CreateTrailhead("Importada");
        var created = MarkdownTrails.Import(_s.Trails, head.Id, text);
        if (created.Count == 0)
            _s.Trails.Delete(head.Id);
        else if (_vms.TryGetValue(head.Id, out var vm))
            vm.IsExpanded = true;
    }

    private async void ImportBookmarks_Click(object sender, RoutedEventArgs e)
    {
        var sources = BookmarkImport.FindSources();
        var choices = new RadioButtons { Header = sources.Count > 0 ? "Navegadores encontrados neste computador" : null };
        foreach (var source in sources)
            choices.Items.Add(source.DisplayName);
        if (sources.Count > 0)
            choices.SelectedIndex = 0;
        var panel = new StackPanel { Spacing = 12, MaxWidth = 420 };
        panel.Children.Add(new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Text = sources.Count > 0
                ? "Os favoritos viram uma nova farejada, com as mesmas pastas. Nada é apagado no outro navegador."
                : "Não achei Chrome, Edge, Brave ou Vivaldi neste computador. Escolha um arquivo de favoritos exportado (HTML).",
        });
        if (sources.Count > 0)
            panel.Children.Add(choices);
        var dialog = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            Title = "Importar favoritos",
            Content = panel,
            PrimaryButtonText = sources.Count > 0 ? "Importar" : "",
            SecondaryButtonText = "Escolher arquivo…",
            CloseButtonText = "Cancelar",
            DefaultButton = sources.Count > 0 ? ContentDialogButton.Primary : ContentDialogButton.Secondary,
        };

        string? path = null;
        string title = "Favoritos";
        switch (await dialog.ShowAsync())
        {
            case ContentDialogResult.Primary when choices.SelectedIndex >= 0:
                var chosen = sources[choices.SelectedIndex];
                path = chosen.BookmarksPath;
                title = sources.Count(s => s.Browser == chosen.Browser) > 1
                    ? $"Favoritos do {chosen.DisplayName}"
                    : $"Favoritos do {chosen.Browser}";
                break;
            case ContentDialogResult.Secondary:
                var picker = new Windows.Storage.Pickers.FileOpenPicker();
                WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
                picker.FileTypeFilter.Add(".html");
                picker.FileTypeFilter.Add(".htm");
                picker.FileTypeFilter.Add("*");
                if (await picker.PickSingleFileAsync() is { } file)
                {
                    path = file.Path;
                    title = "Favoritos importados";
                }
                break;
        }
        if (path is null)
            return;

        string? error = null;
        TrailNode? head = null;
        try
        {
            head = BookmarkImport.Import(_s.Trails, BookmarkImport.ParseFile(path), title);
            if (head is null)
                error = "Não encontrei nenhum link nesse arquivo.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException)
        {
            error = $"Não consegui ler os favoritos: {ex.Message}";
        }
        if (head is not null && _vms.TryGetValue(head.Id, out var vm))
        {
            vm.IsExpanded = true;
            Tree.SelectedItem = vm;
        }
        if (error is not null)
            await new ContentDialog { XamlRoot = Content.XamlRoot, Title = "Importar favoritos", Content = error, CloseButtonText = "Fechar" }.ShowAsync();
    }

    private async void About_Click(object sender, RoutedEventArgs e)
    {
        var text = string.Join("\n",
            $"Dog Browser {typeof(MainWindow).Assembly.GetName().Version?.ToString(3)}",
            "",
            "Motor web: Microsoft Edge WebView2.",
            "Bloqueador: adblock-rust (Brave Software, MPL-2.0).",
            "",
            "Listas de filtros:",
            string.Join("\n", DogBrowser.Adblock.FilterLists.Default
                .Select(l => $"• {l.Name}: {l.License}")),
            $"• {DogBrowser.Adblock.FilterLists.ResourcesCredit}",
            $"• {DogBrowser.Adblock.FilterLists.ScriptletsCredit}",
            "",
            "Atalhos: Ctrl+L endereço · Ctrl+W fechar · Ctrl+Shift+T reabrir · Ctrl+Shift+N nova farejada",
            "Ctrl+clique abre em segundo plano · Shift+clique abre ao lado · Alt+clique duplica",
            "F1 mostra todos os atalhos.");
        var dialog = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            Title = "Sobre o Dog Browser",
            Content = new ScrollViewer { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true } },
            CloseButtonText = "Fechar",
        };
        await dialog.ShowAsync();
    }

    // ---------------------------------------------------------------- splitter

    private void Splitter_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        _draggingSplitter = true;
        _splitterStartX = e.GetCurrentPoint(RootGrid).Position.X;
        _splitterStartWidth = SidebarColumn.ActualWidth;
        Splitter.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void Splitter_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_draggingSplitter)
            return;
        var x = e.GetCurrentPoint(RootGrid).Position.X;
        SetSidebarWidth(_splitterStartWidth + x - _splitterStartX);
    }

    private void Splitter_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        Splitter.ReleasePointerCapture(e.Pointer);
        EndSplitterDrag();
    }

    private void Splitter_PointerCaptureLost(object sender, PointerRoutedEventArgs e) => EndSplitterDrag();

    private void EndSplitterDrag()
    {
        if (!_draggingSplitter)
            return;
        _draggingSplitter = false;
        SplitterLine.Opacity = 0;
        SaveSidebarWidth();
    }

    private void Splitter_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        SetSidebarWidth(DefaultSidebarWidth);
        SaveSidebarWidth();
    }

    private void Splitter_PointerEntered(object sender, PointerRoutedEventArgs e) => SplitterLine.Opacity = 1;

    private void Splitter_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (!_draggingSplitter)
            SplitterLine.Opacity = 0;
    }

    private const double DefaultSidebarWidth = 280;
    private const double MinSidebarWidth = 200;
    private const double MaxSidebarWidth = 640;
    private const string SidebarWidthSetting = "layout.sidebarWidth";

    /// <summary>Sets the sidebar width and keeps the title strip's brand column aligned with it.</summary>
    private void SetSidebarWidth(double width)
    {
        width = Math.Clamp(width, MinSidebarWidth, MaxSidebarWidth);
        SidebarColumn.Width = new GridLength(width);
        TitleBrandColumn.Width = new GridLength(width);
    }

    private void RestoreSidebarWidth()
    {
        var saved = _s.Db.GetSetting(SidebarWidthSetting);
        SetSidebarWidth(double.TryParse(saved, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var w)
            ? w : DefaultSidebarWidth);
    }

    private void SaveSidebarWidth() =>
        _s.Db.SetSetting(SidebarWidthSetting, SidebarColumn.ActualWidth.ToString("0", System.Globalization.CultureInfo.InvariantCulture));

    // ---------------------------------------------------------------- dialogs

    private async Task<string?> PromptAsync(string title, string label, string initial)
    {
        var box = new TextBox { Header = label, Text = initial };
        box.Loaded += (_, _) => { box.Focus(FocusState.Programmatic); box.SelectAll(); };
        var dialog = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            Title = title,
            Content = box,
            PrimaryButtonText = "OK",
            CloseButtonText = "Cancelar",
            DefaultButton = ContentDialogButton.Primary,
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary ? box.Text.Trim() : null;
    }

    private async Task RenameAsync(long id)
    {
        if (_s.Trails.Get(id) is not { } node)
            return;
        if (await PromptAsync("Renomear", "Nome", node.Title) is { } name)
            _s.Trails.Rename(id, name);
    }

    private async Task ChooseEmojiAsync(long id)
    {
        if (_s.Trails.Get(id) is not { } node)
            return;
        if (await PromptAsync("Emoji", "Emoji (Win+. abre o seletor; vazio remove)", node.Emoji ?? "") is { } emoji)
            _s.Trails.SetEmoji(id, emoji);
    }

    private async Task EditUrlAsync(long id)
    {
        if (_s.Trails.Get(id) is not { Url: { } url })
            return;
        if (await PromptAsync("Editar endereço", "Endereço", url) is { Length: > 0 } text)
        {
            var target = CommandParser.ToUrl(text, _s.SearchTemplate);
            if (_pages.TryGetValue(id, out var page))
                page.Navigate(target);
            else
                _s.Trails.UpdatePage(id, url: target);
            ShowNode(id);
        }
    }

    // ---------------------------------------------------------------- back, reload, close

    /// <summary>
    /// Back goes through the page's own history first. Links open as new pages in the tree,
    /// so a page often has none: then back goes to the page it was opened from.
    /// </summary>
    private void GoBack()
    {
        if (CurrentPage is { CanGoBack: true } page)
            page.GoBack();
        else if (_currentId is { } id && _s.Trails.ParentPage(id) is { } parent)
            ShowNode(parent.Id);
    }

    private void UpdateNavButtons()
    {
        var id = _currentId;
        BackButton.IsEnabled = CurrentPage is { CanGoBack: true } || (id is { } i && _s.Trails.ParentPage(i) is not null);
        ReloadButton.IsEnabled = CurrentPage is not null;
        UpdateReaderButton();
    }

    /// <summary>
    /// The reading-mode button: accent while the reading view is open, faded when the page
    /// does not look like an article (it still tries, since the quick check can miss).
    /// </summary>
    private void UpdateReaderButton()
    {
        var page = CurrentPage;
        var http = Current?.Url?.StartsWith("http", StringComparison.OrdinalIgnoreCase) == true;
        ReaderButton.IsEnabled = page is not null && http;
        if (page is { IsReaderOpen: true })
        {
            ReaderIcon.Foreground = _s.Theme.Accent;
            ReaderButton.Opacity = 1;
            ToolTipService.SetToolTip(ReaderButton, "Sair do modo de leitura (F9 ou Esc)");
        }
        else
        {
            ReaderIcon.ClearValue(IconElement.ForegroundProperty);
            ReaderButton.Opacity = page is { LooksReadable: false } && http ? 0.55 : 1;
            ToolTipService.SetToolTip(ReaderButton, page is { LooksReadable: true } || !http
                ? "Modo de leitura (F9)"
                : "Modo de leitura (F9). Esta página não parece um artigo, mas dá para tentar.");
        }
    }

    private void Reader_Click(object sender, RoutedEventArgs e) => RunCommand("reader");

    public void OnReaderSettingsChanged(PageView page)
    {
        // Other pages with the reading view open take the same choices.
        foreach (var other in _pages.Values)
            if (other != page)
                _ = other.RefreshReaderAsync();
    }

    private void Back_Click(object sender, RoutedEventArgs e) => GoBack();

    private void Reload_Click(object sender, RoutedEventArgs e) => CurrentPage?.Reload();

    private void Row_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TrailNodeViewModel vm } row &&
            e.GetCurrentPoint(row).Properties.IsMiddleButtonPressed)
        {
            e.Handled = true;
            CloseNode(vm.Id);
        }
    }

    private void Row_PointerEntered(object sender, PointerRoutedEventArgs e) => SetRowCloseOpacity(sender, 1);

    private void Row_PointerExited(object sender, PointerRoutedEventArgs e) => SetRowCloseOpacity(sender, 0);

    private static void SetRowCloseOpacity(object row, double opacity)
    {
        if (row is Grid grid && grid.Children.OfType<Button>().FirstOrDefault() is { } close)
            close.Opacity = opacity;
    }

    private void RowClose_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TrailNodeViewModel vm })
            CloseNode(vm.Id);
    }

    // ---------------------------------------------------------------- search in the Farejadas

    private void TrailSearch_Click(object sender, RoutedEventArgs e)
    {
        if (TrailSearchBox.Visibility == Visibility.Visible)
            CloseTrailSearch();
        else
            OpenTrailSearch();
    }

    private void OpenTrailSearch()
    {
        if (SidebarColumn.Width.Value == 0)
            ToggleSidebar();
        TrailsHeader.Visibility = Visibility.Collapsed;
        TrailSearchBox.Visibility = Visibility.Visible;
        TrailSearchBox.Focus(FocusState.Keyboard);
        TrailSearchBox.SelectAll();
        RunTrailSearch();
    }

    private void CloseTrailSearch()
    {
        TrailSearchBox.Text = "";
        TrailSearchBox.Visibility = Visibility.Collapsed;
        TrailsHeader.Visibility = Visibility.Visible;
        RunTrailSearch();
    }

    private void TrailSearchBox_TextChanged(object sender, TextChangedEventArgs e) => RunTrailSearch();

    private void RunTrailSearch()
    {
        var query = TrailSearchBox.Text;
        SearchResults.Clear();
        if (string.IsNullOrWhiteSpace(query))
        {
            TrailSearchResults.Visibility = Visibility.Collapsed;
            TrailSearchEmpty.Visibility = Visibility.Collapsed;
            Tree.Visibility = Visibility.Visible;
            return;
        }
        foreach (var hit in TrailSearch.Search(_s.Trails, query))
            SearchResults.Add(new SearchResultViewModel(hit));
        Tree.Visibility = Visibility.Collapsed;
        TrailSearchResults.Visibility = SearchResults.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        TrailSearchEmpty.Visibility = SearchResults.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
        if (SearchResults.Count > 0)
            TrailSearchResults.SelectedIndex = 0;
    }

    private void TrailSearchBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        var count = SearchResults.Count;
        switch (e.Key)
        {
            case VirtualKey.Escape:
                CloseTrailSearch();
                CurrentPage?.View.Focus(FocusState.Programmatic);
                e.Handled = true;
                break;
            case VirtualKey.Down when count > 0:
                TrailSearchResults.SelectedIndex = Math.Min(TrailSearchResults.SelectedIndex + 1, count - 1);
                TrailSearchResults.ScrollIntoView(TrailSearchResults.SelectedItem);
                e.Handled = true;
                break;
            case VirtualKey.Up when count > 0:
                TrailSearchResults.SelectedIndex = Math.Max(TrailSearchResults.SelectedIndex - 1, 0);
                TrailSearchResults.ScrollIntoView(TrailSearchResults.SelectedItem);
                e.Handled = true;
                break;
            case VirtualKey.Enter when TrailSearchResults.SelectedItem is SearchResultViewModel hit:
                OpenSearchResult(hit);
                e.Handled = true;
                break;
        }
    }

    private void TrailSearchBox_LostFocus(object sender, RoutedEventArgs e)
    {
        // Leave the results up while the person clicks one; close an empty search.
        if (string.IsNullOrWhiteSpace(TrailSearchBox.Text))
            CloseTrailSearch();
    }

    private void TrailSearchResults_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is SearchResultViewModel hit)
            OpenSearchResult(hit);
    }

    private void OpenSearchResult(SearchResultViewModel hit)
    {
        CloseTrailSearch();
        var id = hit.Id;
        if (hit.IsClosed)
            _s.Trails.Reopen(id);
        if (_s.Trails.Get(id) is { Kind: not NodeKind.Page })
        {
            RevealInTree(id);
            if (_vms.TryGetValue(id, out var vm))
                vm.IsExpanded = true;
            return;
        }
        RevealInTree(id);
        ShowNode(id);
    }

    // ---------------------------------------------------------------- updates

    private async Task CheckForUpdateLaterAsync()
    {
        // Let the pages load first; the check is one small request.
        await Task.Delay(TimeSpan.FromSeconds(15));
        if (await _updates.CheckIfDueAsync() is { } update)
            ShowUpdate(update);
    }

    private void ShowUpdate(DogBrowser.Core.Updates.UpdateInfo update)
    {
        _pendingUpdate = update;
        UpdateBar.Title = $"Dog Browser {update.Version.ToString(3)}";
        UpdateBar.Message = UpdateController.IsInstalled
            ? "Instala por cima e reabre. Suas farejadas ficam."
            : "Baixe o novo zip na página de releases.";
        UpdateButton.Content = UpdateController.IsInstalled ? "Atualizar" : "Abrir releases";
        UpdateButton.IsEnabled = true;
        UpdateBar.IsOpen = true;
    }

    private async void UpdateButton_Click(object sender, RoutedEventArgs e)
    {
        if (_pendingUpdate is not { } update)
            return;
        if (!UpdateController.IsInstalled)
        {
            await Launcher.LaunchUriAsync(new Uri(update.ReleaseUrl));
            return;
        }
        UpdateButton.IsEnabled = false;
        var progress = new Progress<double>(p => UpdateBar.Message = $"Baixando… {p:P0}");
        try
        {
            // Save what is open before the setup closes Dog.
            foreach (var page in _pages.Values)
                await page.SaveScrollAsync();
            SaveWindowState();
            await _updates.StartInstallAsync(update, progress);
            Application.Current.Exit();
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or TaskCanceledException or System.ComponentModel.Win32Exception)
        {
            UpdateBar.Severity = InfoBarSeverity.Warning;
            UpdateBar.Message = $"Não deu para atualizar: {ex.Message}";
            UpdateButton.IsEnabled = true;
        }
    }

    private void UpdateBar_Closed(InfoBar sender, InfoBarClosedEventArgs args) => _pendingUpdate = null;

    private void AutoUpdateToggle_Click(object sender, RoutedEventArgs e) =>
        _updates.AutoCheck = AutoUpdateToggle.IsChecked;

    private async void CheckUpdates_Click(object sender, RoutedEventArgs e)
    {
        string message;
        try
        {
            if (await _updates.CheckNowAsync() is { } update)
            {
                ShowUpdate(update);
                return;
            }
            message = $"Você está na versão mais nova ({UpdateController.CurrentVersion.ToString(3)}).";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            message = $"Não consegui falar com o GitHub: {ex.Message}";
        }
        await new ContentDialog { XamlRoot = Content.XamlRoot, Title = "Atualizações", Content = message, CloseButtonText = "Fechar" }.ShowAsync();
    }

    // ---------------------------------------------------------------- history

    private void HistoryButton_Click(object sender, RoutedEventArgs e) => RunCommand("history");

    private void OpenHistory()
    {
        if (SidebarColumn.Width.Value == 0)
            ToggleSidebar();
        CloseTrailSearch();
        TrailsHeaderRow.Visibility = Visibility.Collapsed;
        Tree.Visibility = Visibility.Collapsed;
        HistoryPanel.Visibility = Visibility.Visible;
        HistorySearchBox.Text = "";
        LoadHistory();
        HistorySearchBox.Focus(FocusState.Keyboard);
    }

    private void CloseHistory()
    {
        HistoryPanel.Visibility = Visibility.Collapsed;
        TrailsHeaderRow.Visibility = Visibility.Visible;
        Tree.Visibility = Visibility.Visible;
    }

    private void CloseHistory_Click(object sender, RoutedEventArgs e) => CloseHistory();

    private void LoadHistory()
    {
        var today = DateTime.Now;
        var groups = _s.Db.SearchHistory(HistorySearchBox.Text)
            .GroupBy(h => h.VisitedAt.ToLocalTime().Date)
            .Select(g => new HistoryGroup(HistoryDays.Label(g.Key, today), g.Select(h => new HistoryItemViewModel(h))))
            .ToList();
        HistorySource.Source = groups;
        HistoryList.ItemsSource = HistorySource.View;
        HistoryEmpty.Text = string.IsNullOrWhiteSpace(HistorySearchBox.Text) ? "Nada no histórico." : "Nada encontrado.";
        HistoryEmpty.Visibility = groups.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void HistorySearchBox_TextChanged(object sender, TextChangedEventArgs e) => LoadHistory();

    private void HistorySearchBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case VirtualKey.Escape:
                CloseHistory();
                CurrentPage?.View.Focus(FocusState.Programmatic);
                e.Handled = true;
                break;
            case VirtualKey.Down when HistoryList.Items.Count > 0:
                HistoryList.SelectedIndex = 0;
                (HistoryList.ContainerFromIndex(0) as Control)?.Focus(FocusState.Keyboard);
                e.Handled = true;
                break;
        }
    }

    private void HistoryList_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (HistoryList.SelectedItem is not HistoryItemViewModel item)
            return;
        switch (e.Key)
        {
            case VirtualKey.Enter:
                OpenHistoryItem(item, inCurrentPage: false);
                e.Handled = true;
                break;
            case VirtualKey.Delete:
                _s.Db.DeleteHistoryEntry(item.Id);
                LoadHistory();
                e.Handled = true;
                break;
            case VirtualKey.Escape:
                CloseHistory();
                e.Handled = true;
                break;
        }
    }

    private void HistoryList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is HistoryItemViewModel item)
        {
            var shift = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(CoreVirtualKeyStates.Down);
            OpenHistoryItem(item, inCurrentPage: shift);
        }
    }

    /// <summary>Goes to the page if it is already open in a farejada; otherwise opens it as a new page.</summary>
    private void OpenHistoryItem(HistoryItemViewModel item, bool inCurrentPage)
    {
        CloseHistory();
        if (!inCurrentPage && _s.Trails.FindOpenPageByUrl(item.Url) is { } open)
        {
            ShowNode(open.Id);
            return;
        }
        OpenTyped(item.Url, inCurrentPage);
    }

    private void HistoryItem_RightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: HistoryItemViewModel item } target)
            return;
        var menu = new MenuFlyout();
        void Item(string text, Action action)
        {
            var mi = new MenuFlyoutItem { Text = text };
            mi.Click += (_, _) => action();
            menu.Items.Add(mi);
        }
        Item("Abrir como página nova", () => OpenHistoryItem(item, inCurrentPage: false));
        Item("Abrir na página atual", () => OpenHistoryItem(item, inCurrentPage: true));
        Item("Copiar endereço", () =>
        {
            var data = new DataPackage();
            data.SetText(item.Url);
            Clipboard.SetContent(data);
        });
        menu.Items.Add(new MenuFlyoutSeparator());
        Item("Apagar do histórico", () =>
        {
            _s.Db.DeleteHistoryEntry(item.Id);
            LoadHistory();
        });
        menu.ShowAt(target, e.GetPosition(target));
        e.Handled = true;
    }

    private void ClearHistory_Click(object sender, RoutedEventArgs e)
    {
        var tag = (sender as FrameworkElement)?.Tag as string;
        var since = tag switch
        {
            "hour" => DateTimeOffset.Now.AddHours(-1),
            "today" => new DateTimeOffset(DateTime.Today),
            _ => (DateTimeOffset?)null,
        };
        _s.Db.ClearHistory(since);
        LoadHistory();
    }

    // ---------------------------------------------------------------- downloads

    private void ShowDownloads()
    {
        if (SidebarColumn.Width.Value == 0)
            ToggleSidebar();
        UpdateDownloadsBadge();
        DownloadsFlyout.ShowAt(DownloadsButton);
    }

    private void UpdateDownloadsBadge()
    {
        DownloadsDot.Visibility = _s.Downloads.ActiveCount > 0 ? Visibility.Visible : Visibility.Collapsed;
        DownloadsEmpty.Visibility = _s.Downloads.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static DownloadItemViewModel? DownloadOf(object sender) =>
        (sender as FrameworkElement)?.DataContext as DownloadItemViewModel;

    private void DownloadsList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is DownloadItemViewModel item && DownloadController.Open(item))
            DownloadsFlyout.Hide();
    }

    private void DownloadPause_Click(object sender, RoutedEventArgs e)
    {
        if (DownloadOf(sender) is { } item)
            _s.Downloads.Pause(item);
    }

    private void DownloadResume_Click(object sender, RoutedEventArgs e)
    {
        if (DownloadOf(sender) is { } item)
            _s.Downloads.Resume(item);
    }

    private void DownloadCancel_Click(object sender, RoutedEventArgs e)
    {
        if (DownloadOf(sender) is { } item)
            _s.Downloads.Cancel(item);
    }

    private void DownloadFolder_Click(object sender, RoutedEventArgs e)
    {
        if (DownloadOf(sender) is { } item)
            DownloadController.ShowInFolder(item);
    }

    private void DownloadRemove_Click(object sender, RoutedEventArgs e)
    {
        if (DownloadOf(sender) is { } item)
            _s.Downloads.Remove(item);
    }

    private void ClearDownloads_Click(object sender, RoutedEventArgs e) => _s.Downloads.ClearFinished();

    private void OpenDownloadsFolder_Click(object sender, RoutedEventArgs e) => DownloadController.OpenDownloadsFolder();

    // ---------------------------------------------------------------- profiles and .conf

    private static string SafeFolderName(string name)
    {
        var chars = name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c).ToArray();
        var clean = new string(chars).Trim().TrimEnd('.');
        return clean.Length > 0 ? clean : "Perfil";
    }

    private void ShowProfileName()
    {
        var many = _s.Profiles is { All.Count: > 1 } || !_s.Profile.IsDefault;
        ProfileText.Text = (_s.IsPrivate ? "· Anônima " : "") + (many ? $"· {_s.Profile.DisplayName}" : "");
        ProfileText.Visibility = many || _s.IsPrivate ? Visibility.Visible : Visibility.Collapsed;
        Title = many ? $"{_s.AppName} · {_s.Profile.Name}" : _s.AppName;
    }

    /// <summary>Says what a private window is, and leaves out what belongs to the profile or to the computer.</summary>
    private void ShowAsPrivate()
    {
        PrivateIcon.Visibility = Visibility.Visible;
        EmptyTitle.Text = "Janela anônima";
        EmptyText.Text = "Ao fechar esta janela, o Dog esquece as farejadas, o histórico, os cookies e os logins dela. "
            + "Os arquivos baixados ficam.\n\nOs sites, a rede que você usa e o seu provedor de internet ainda podem ver o que você acessa.";
        foreach (var item in new MenuFlyoutItemBase[] { ProfilesMenu, ConfMenu, DefaultBrowserItem, SyncItem, UpdatesSeparator, AutoUpdateToggle, CheckUpdatesItem })
            item.Visibility = Visibility.Collapsed;
    }

    private void PrivateWindow_Click(object sender, RoutedEventArgs e) => RunCommand("private-window");

    private IReadOnlyList<string> TryLoadLinkedConf()
    {
        try
        {
            return _conf.LoadLinkedIfChanged();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [$"Não consegui ler {_conf.LinkedPath}: {e.Message}"];
        }
    }

    private void MainMenu_Opening(object sender, object e)
    {
        BuildSearchMenu();
        DefaultBrowserItem.Text = IsDefaultBrowser() ? "O Dog é o navegador padrão ✓" : "Tornar o Dog o navegador padrão…";
        ProfilesMenu.Text = $"Perfil: {_s.Profile.DisplayName}";
        ProfilesMenu.Items.Clear();
        if (_s.Profiles is { } registry)
        {
            foreach (var profile in registry.All)
            {
                var item = new ToggleMenuFlyoutItem
                {
                    Text = profile.DisplayName + (profile.ConfPath is not null ? "  (.conf)" : ""),
                    IsChecked = profile.Id == _s.Profile.Id,
                };
                var id = profile.Id;
                item.Click += (_, _) =>
                {
                    item.IsChecked = id == _s.Profile.Id;
                    if (id != _s.Profile.Id)
                        OpenProfileWindow(id);
                };
                ProfilesMenu.Items.Add(item);
            }
            ProfilesMenu.Items.Add(new MenuFlyoutSeparator());
            AddMenuItem(ProfilesMenu, "Novo perfil…", () => _ = NewProfileAsync());
            AddMenuItem(ProfilesMenu, "Renomear este perfil…", () => _ = RenameProfileAsync());
            var others = registry.All.Where(p => !p.IsDefault && p.Id != _s.Profile.Id).ToList();
            if (others.Count > 0)
            {
                var delete = new MenuFlyoutSubItem { Text = "Apagar um perfil" };
                foreach (var p in others)
                    AddMenuItem(delete, p.DisplayName, () => _ = DeleteProfileAsync(p));
                ProfilesMenu.Items.Add(delete);
            }
        }
        else
        {
            ProfilesMenu.Items.Add(new MenuFlyoutItem { Text = "Perfil temporário", IsEnabled = false });
        }

        var linked = _conf.LinkedPath;
        LinkConfItem.Text = linked is null ? "Ligar este perfil a um .conf…" : $"Ligado a {Path.GetFileName(linked)}: trocar…";
        LinkConfItem.IsEnabled = _s.Profiles is not null;
        UnlinkConfItem.Visibility = linked is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void BuildSearchMenu()
    {
        var current = SearchEngines.Find(_s.SearchTemplate);
        SearchMenu.Text = $"Buscador: {current?.Name ?? SiteDisplay.Host(_s.SearchTemplate)}";
        SearchMenu.Items.Clear();
        foreach (var engine in SearchEngines.All)
            AddChoice(SearchMenu, engine.Name, engine == current, () => _s.SetSearchTemplate(engine.Template));
        SearchMenu.Items.Add(new MenuFlyoutSeparator());
        AddChoice(SearchMenu, "Outro endereço…", current is null, () => _ = ChooseSearchAddressAsync());
    }

    private async Task ChooseSearchAddressAsync()
    {
        if (await PromptAsync("Endereço de busca", "Endereço com {0} no lugar do que você digita", _s.SearchTemplate) is not { } text)
            return;
        if (text.Length == 0)
            _s.SetSearchTemplate(CommandParser.DefaultSearchTemplate);
        else if (UrlSafety.IsValidSearchTemplate(text))
            _s.SetSearchTemplate(text);
        else
            await ShowMessageAsync("Endereço de busca", "O endereço precisa começar com https:// e ter {0}.");
    }

    /// <summary>One of a few choices, with a check mark on the current one. Menus are rebuilt each time they open.</summary>
    private static void AddChoice(MenuFlyoutSubItem menu, string text, bool isCurrent, Action choose)
    {
        var item = new ToggleMenuFlyoutItem { Text = text, IsChecked = isCurrent };
        item.Click += (_, _) => choose();
        menu.Items.Add(item);
    }

    private static void AddMenuItem(MenuFlyoutSubItem menu, string text, Action action)
    {
        var item = new MenuFlyoutItem { Text = text };
        item.Click += (_, _) => action();
        menu.Items.Add(item);
    }

    /// <summary>Each profile runs in its own window (and process); if it is already open, Windows brings it up.</summary>
    private static void OpenProfileWindow(string profileId) => StartDog("--profile", profileId);

    private static void StartDog(params string[] args)
    {
        if (Environment.ProcessPath is { } exe)
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, args));
    }

    private async Task NewProfileAsync()
    {
        if (_s.Profiles is not { } registry)
            return;
        var name = new TextBox { Header = "Nome", PlaceholderText = "Trabalho, Faculdade, Cliente X…" };
        var emoji = new TextBox { Header = "Emoji (opcional)", MaxLength = 4, Width = 120, HorizontalAlignment = HorizontalAlignment.Left };
        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Text = "Um perfil tem farejadas, histórico, downloads, configurações, logins e cookies próprios. Ele abre numa janela separada.",
        });
        panel.Children.Add(name);
        panel.Children.Add(emoji);
        name.Loaded += (_, _) => name.Focus(FocusState.Programmatic);
        var dialog = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            Title = "Novo perfil",
            Content = panel,
            PrimaryButtonText = "Criar e abrir",
            CloseButtonText = "Cancelar",
            DefaultButton = ContentDialogButton.Primary,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary || string.IsNullOrWhiteSpace(name.Text))
            return;
        var profile = registry.Create(name.Text, emoji.Text);
        ShowProfileName();
        OpenProfileWindow(profile.Id);
    }

    private async Task RenameProfileAsync()
    {
        if (_s.Profiles is not { } registry)
            return;
        if (await PromptAsync("Renomear perfil", "Nome", _s.Profile.Name) is not { Length: > 0 } name)
            return;
        _s.Profile = registry.Update(_s.Profile with { Name = name });
        ShowProfileName();
    }

    private async Task DeleteProfileAsync(DogBrowser.Core.Profiles.ProfileInfo profile)
    {
        if (_s.Profiles is not { } registry)
            return;
        var dialog = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            Title = $"Apagar o perfil {profile.DisplayName}?",
            Content = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Text = "Apaga as farejadas, o histórico, os logins e os cookies desse perfil neste computador. Não dá para desfazer. Os arquivos baixados e o .conf ligado a ele ficam.",
            },
            PrimaryButtonText = "Apagar",
            CloseButtonText = "Cancelar",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
            return;
        var dir = registry.DirectoryOf(profile);
        try
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
            registry.Remove(profile.Id);
            ShowProfileName();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await new ContentDialog
            {
                XamlRoot = Content.XamlRoot,
                Title = "Não deu para apagar",
                Content = $"Feche a janela do perfil {profile.Name} e tente de novo.\n\n{ex.Message}",
                CloseButtonText = "Fechar",
            }.ShowAsync();
        }
    }

    private async void ExportConf_Click(object sender, RoutedEventArgs e)
    {
        var picker = new Windows.Storage.Pickers.FileSavePicker { SuggestedFileName = $"dog-{SafeFolderName(_s.Profile.Name).ToLowerInvariant()}" };
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
        picker.FileTypeChoices.Add("Configurações do Dog Browser", [DogBrowser.Core.Config.DogConfig.FileExtension]);
        if (await picker.PickSaveFileAsync() is not { } file)
            return;
        try
        {
            _conf.ExportTo(file.Path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await ShowMessageAsync("Exportar configurações", $"Não consegui gravar o arquivo: {ex.Message}");
        }
    }

    private async void ImportConf_Click(object sender, RoutedEventArgs e)
    {
        if (await PickConfAsync() is not { } path)
            return;
        try
        {
            var warnings = _conf.ImportFrom(path);
            await ShowMessageAsync("Importar configurações", warnings.Count == 0
                ? "Pronto: as configurações do arquivo foram aplicadas."
                : "Aplicado, mas algumas linhas ficaram de fora:\n\n" + string.Join("\n", warnings));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await ShowMessageAsync("Importar configurações", $"Não consegui ler o arquivo: {ex.Message}");
        }
    }

    private async void LinkConf_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            Title = "Ligar este perfil a um .conf",
            Content = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Text = "O Dog lê o arquivo ao abrir, se ele mudou, e grava nele cada mudança de tema, barra lateral, bloqueador, busca ou regra de site. "
                     + "Ponha o arquivo no Google Drive para levar as mesmas configurações a outro computador ou a outro perfil.",
            },
            PrimaryButtonText = "Usar um arquivo existente",
            SecondaryButtonText = "Criar um novo",
            CloseButtonText = "Cancelar",
            DefaultButton = ContentDialogButton.Primary,
        };
        string? path = null;
        switch (await dialog.ShowAsync())
        {
            case ContentDialogResult.Primary:
                path = await PickConfAsync();
                break;
            case ContentDialogResult.Secondary:
                var save = new Windows.Storage.Pickers.FileSavePicker { SuggestedFileName = $"dog-{SafeFolderName(_s.Profile.Name).ToLowerInvariant()}" };
                WinRT.Interop.InitializeWithWindow.Initialize(save, WinRT.Interop.WindowNative.GetWindowHandle(this));
                save.FileTypeChoices.Add("Configurações do Dog Browser", [DogBrowser.Core.Config.DogConfig.FileExtension]);
                if (await save.PickSaveFileAsync() is { } file)
                {
                    path = file.Path;
                    if (File.Exists(path) && new FileInfo(path).Length == 0)
                        File.Delete(path); // the picker creates an empty file: start from current settings instead
                }
                break;
        }
        if (path is null)
            return;
        try
        {
            var warnings = _conf.Link(path);
            if (warnings.Count > 0)
                await ShowMessageAsync("Arquivo ligado", "Algumas linhas ficaram de fora:\n\n" + string.Join("\n", warnings));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await ShowMessageAsync("Ligar a um .conf", $"Não consegui usar o arquivo: {ex.Message}");
        }
    }

    private void UnlinkConf_Click(object sender, RoutedEventArgs e) => _conf.Unlink();

    private async Task<string?> PickConfAsync()
    {
        var picker = new Windows.Storage.Pickers.FileOpenPicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
        picker.FileTypeFilter.Add(DogBrowser.Core.Config.DogConfig.FileExtension);
        picker.FileTypeFilter.Add("*");
        return (await picker.PickSingleFileAsync())?.Path;
    }

    // ---------------------------------------------------------------- default browser

    private static bool IsDefaultBrowser()
    {
        try { return DefaultBrowser.IsDefault(); }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return false; }
    }

    private async void DefaultBrowser_Click(object sender, RoutedEventArgs e)
    {
        if (IsDefaultBrowser())
        {
            await ShowMessageAsync("Navegador padrão",
                "O Dog já abre os links de outros apps e os arquivos .html.\n\n" +
                "Para trocar, vá em Configurações > Aplicativos > Aplicativos padrão e escolha outro navegador.");
            return;
        }
        var dialog = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            Title = "Tornar o Dog o navegador padrão",
            Content = new TextBlock
            {
                Text = "O Windows pede que você confirme a troca nas Configurações.\n\n" +
                       "Na tela que vai abrir, clique em \"Definir padrão\" no alto, ao lado de Dog Browser. " +
                       "Pronto: links de outros apps (e-mail, Teams, WhatsApp) e arquivos .html passam a abrir no Dog.",
                TextWrapping = TextWrapping.Wrap,
            },
            PrimaryButtonText = "Abrir Configurações",
            CloseButtonText = "Agora não",
            DefaultButton = ContentDialogButton.Primary,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
            return;
        try
        {
            DefaultBrowser.OpenSettings();
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException or System.ComponentModel.Win32Exception)
        {
            await ShowMessageAsync("Navegador padrão", $"Não consegui abrir as Configurações: {ex.Message}\n\n" +
                "Abra à mão: Configurações > Aplicativos > Aplicativos padrão > Dog Browser > Definir padrão.");
        }
    }

    private async Task ShowMessageAsync(string title, string text) =>
        await new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            Title = title,
            Content = new ScrollViewer { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true }, MaxHeight = 400 },
            CloseButtonText = "Fechar",
        }.ShowAsync();

    // ---------------------------------------------------------------- shortcuts dialog

    private void Shortcuts_Click(object sender, RoutedEventArgs e) => _ = ShowShortcutsAsync();

    private async Task ShowShortcutsAsync()
    {
        var grid = new Grid { ColumnSpacing = 24, RowSpacing = 8 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var i = 0; i < ShortcutList.Length; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var keys = new TextBlock { Text = ShortcutList[i].Keys, FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Cascadia Mono, Consolas"), FontSize = 12 };
            var what = new TextBlock { Text = ShortcutList[i].What, TextWrapping = TextWrapping.Wrap };
            Grid.SetRow(keys, i);
            Grid.SetRow(what, i);
            Grid.SetColumn(what, 1);
            grid.Children.Add(keys);
            grid.Children.Add(what);
        }
        var dialog = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            Title = "Atalhos de teclado",
            Content = new ScrollViewer { Content = grid, MaxHeight = 520 },
            CloseButtonText = "Fechar",
        };
        await dialog.ShowAsync();
    }

    // ---------------------------------------------------------------- state

    private void UpdateStatus()
    {
        UpdateNavButtons();
        if (!_s.Adblock.Enabled)
        {
            BlockedText.Text = "Bloqueador desligado";
            return;
        }
        if (_s.Adblock.Engine is null)
        {
            BlockedText.Text = "Carregando listas de bloqueio…";
            return;
        }
        var page = CurrentPage;
        if (page is null)
        {
            BlockedText.Text = "";
            return;
        }
        var paused = _s.Sites.For(Current?.Url).AdblockPaused;
        BlockedText.Text = paused ? "Bloqueador pausado neste site"
            : page.BlockedCount == 1 ? "1 item bloqueado"
            : $"{page.BlockedCount} itens bloqueados";
    }

    private void SaveWindowStateSoon()
    {
        _saveStateTimer.Stop();
        _saveStateTimer.Start();
    }

    private void SaveWindowState()
    {
        var expanded = _vms.Values.Where(v => v.IsExpanded).Select(v => v.Id).ToHashSet();
        _s.Db.SaveWindowState(new WindowState(WindowId, expanded, _currentId));
    }

    // ---------------------------------------------------------------- appearance

    private readonly List<(Accent Accent, Border Ring, Microsoft.UI.Xaml.Shapes.Ellipse Dot, FontIcon Check)> _swatches = new();
    private bool _updatingAppearance;

    /// <summary>The native window handle (for the screenshot tour).</summary>
    public nint Hwnd => WinRT.Interop.WindowNative.GetWindowHandle(this);

    /// <summary>Shows the site and the title of the current page in the title strip.</summary>
    private void ShowPageTitle(TrailNode? node)
    {
        if (node is null)
        {
            Title = _s.AppName;
            PageSiteText.Text = PageTitleText.Text = "";
            PageLockIcon.Visibility = PageSeparator.Visibility = PageInsecureText.Visibility = Visibility.Collapsed;
            return;
        }
        var title = string.IsNullOrWhiteSpace(node.Title) ? "" : node.Title;
        Title = $"{(title.Length > 0 ? title : node.Url)} – {_s.AppName}";
        Uri.TryCreate(node.Url, UriKind.Absolute, out var uri);
        // Look-alike names in other scripts show as punycode (see SiteDisplay).
        var host = uri is { Host.Length: > 0 } ? SiteDisplay.Host(uri) : "";
        PageSiteText.Text = host;
        PageTitleText.Text = title;
        var secure = uri?.Scheme == Uri.UriSchemeHttps;
        var insecure = uri?.Scheme == Uri.UriSchemeHttp && !uri.IsLoopback;
        PageLockIcon.Glyph = insecure ? "\uE7BA" : "\uE72E"; // warning / lock
        PageLockIcon.Visibility = secure || insecure ? Visibility.Visible : Visibility.Collapsed;
        PageInsecureText.Visibility = insecure ? Visibility.Visible : Visibility.Collapsed;
        PageSeparator.Visibility = host.Length > 0 && title.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ApplyTheme()
    {
        var t = _s.Theme;
        RootGrid.RequestedTheme = t.ElementTheme;
        if (t.Settings.Mica)
        {
            if (SystemBackdrop is not Microsoft.UI.Xaml.Media.MicaBackdrop)
                SystemBackdrop = new Microsoft.UI.Xaml.Media.MicaBackdrop();
            RootGrid.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);
        }
        else
        {
            SystemBackdrop = null;
            RootGrid.Background = t.Window;
        }

        var bar = AppWindow.TitleBar;
        bar.ButtonBackgroundColor = Microsoft.UI.Colors.Transparent;
        bar.ButtonInactiveBackgroundColor = Microsoft.UI.Colors.Transparent;
        bar.ButtonForegroundColor = t.Text.Color;
        bar.ButtonInactiveForegroundColor = t.Muted.Color;
        bar.ButtonHoverBackgroundColor = t.Hover.Color;
        bar.ButtonHoverForegroundColor = t.Text.Color;
        bar.ButtonPressedBackgroundColor = t.Divider.Color;
        bar.ButtonPressedForegroundColor = t.Text.Color;

        foreach (var page in _pages.Values)
        {
            page.ApplyColorScheme();
            _ = page.RefreshReaderAsync(); // "Automático" follows light/dark, links follow the accent
        }
        UpdateAppearanceControls();
        UpdateReaderButton();
    }

    private void BuildAccentSwatches()
    {
        foreach (var accent in Accents.All)
        {
            var dot = new Microsoft.UI.Xaml.Shapes.Ellipse { Width = 28, Height = 28 };
            var check = new FontIcon { Glyph = "", FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var cell = new Grid();
            cell.Children.Add(dot);
            cell.Children.Add(check);
            var ring = new Border
            {
                Width = 36,
                Height = 36,
                CornerRadius = new CornerRadius(18),
                BorderThickness = new Thickness(2),
                Padding = new Thickness(2),
                Child = cell,
            };
            var button = new Button
            {
                Padding = new Thickness(0),
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(18),
                Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent),
                Content = ring,
            };
            ToolTipService.SetToolTip(button, accent.Name);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, accent.Name);
            button.Click += (_, _) => _s.Theme.Update(_s.Theme.Settings with { AccentId = accent.Id });
            AccentSwatches.Children.Add(button);
            _swatches.Add((accent, ring, dot, check));
        }
    }

    private void UpdateAppearanceControls()
    {
        var t = _s.Theme;
        _updatingAppearance = true;
        ThemeSystemButton.IsChecked = t.Settings.Theme == ThemeMode.System;
        ThemeLightButton.IsChecked = t.Settings.Theme == ThemeMode.Light;
        ThemeDarkButton.IsChecked = t.Settings.Theme == ThemeMode.Dark;
        MicaSwitch.IsOn = t.Settings.Mica;
        PagesSwitch.IsOn = t.Settings.PagesFollowTheme;
        AccentNameText.Text = t.Settings.Accent.Name;
        foreach (var (accent, ring, dot, check) in _swatches)
        {
            var color = ThemeService.ToColor(accent.For(t.IsDark));
            var selected = accent == t.Settings.Accent;
            dot.Fill = new Microsoft.UI.Xaml.Media.SolidColorBrush(color);
            ring.BorderBrush = new Microsoft.UI.Xaml.Media.SolidColorBrush(selected ? color : Microsoft.UI.Colors.Transparent);
            check.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
            check.Foreground = t.IsDark ? t.Page : new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.White);
        }
        _updatingAppearance = false;
    }

    private void AppearanceFlyout_Opening(object sender, object e) => UpdateAppearanceControls();

    private void ThemeMode_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string tag } && Enum.TryParse<ThemeMode>(tag, out var mode))
            _s.Theme.Update(_s.Theme.Settings with { Theme = mode });
        UpdateAppearanceControls(); // a toggle button un-checks itself when clicked again
    }

    private void MicaSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_updatingAppearance)
            _s.Theme.Update(_s.Theme.Settings with { Mica = MicaSwitch.IsOn });
    }

    private void PagesSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_updatingAppearance)
            _s.Theme.Update(_s.Theme.Settings with { PagesFollowTheme = PagesSwitch.IsOn });
    }

    // ---------------------------------------------------------------- screenshot tour

    public void PrepareForScreenshots()
    {
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1280, 800));
        AppWindow.Move(new Windows.Graphics.PointInt32(40, 40));
        if (AppWindow.Presenter is OverlappedPresenter p)
            p.IsAlwaysOnTop = true;
        Activate();
    }

    public void ShowAppearance() => AppearanceFlyout.ShowAt(AppearanceButton);

    public void HideAppearance() => AppearanceFlyout.Hide();

    /// <summary>Opens the main menu, with the search engines unfolded once it is up.</summary>
    public async Task<MenuFlyout> ShowSearchMenuAsync()
    {
        MainMenu.ShowAt(MenuButton);
        await UnfoldAsync(SearchMenu);
        return MainMenu;
    }

    /// <summary>Opens the current page's menu, with the new-window choices unfolded once it is up.</summary>
    public async Task<MenuFlyout> ShowSiteMenuAsync()
    {
        var menu = BuildNodeMenu(Current!);
        menu.ShowAt(Tree, new Windows.Foundation.Point(60, 80));
        await UnfoldAsync(menu.Items.OfType<MenuFlyoutSubItem>().Single());
        return menu;
    }

    private static async Task UnfoldAsync(MenuFlyoutSubItem item)
    {
        await Task.Delay(TimeSpan.FromSeconds(1)); // the menu's opening animation
        var peer = Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer.CreatePeerForElement(item);
        if (peer.GetPattern(Microsoft.UI.Xaml.Automation.Peers.PatternInterface.ExpandCollapse) is Microsoft.UI.Xaml.Automation.Provider.IExpandCollapseProvider sub)
            sub.Expand();
    }
}
