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
        RegisterShortcuts();
        Tree.KeyDown += Tree_KeyDown;
        // On start-up the rows do not exist yet when the current page is chosen: select it again once they do.
        Tree.Loaded += (_, _) => DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (_currentId is { } id)
                RevealInTree(id);
        });

        _s.Trails.Reloaded += (_, _) => OnTreeReloaded();
        _sync = new SyncController(_s, DispatcherQueue);
        _sync.SettingChanged += OnSyncedSettingChanged;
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

    private TrailNode? Current => _currentId is { } id ? _s.Trails.Get(id) : null;
    private PageView? CurrentPage => _currentId is { } id ? _pages.GetValueOrDefault(id) : null;

    /// <summary>Used by the CI smoke test: is the window up, with the tree and a live web view?</summary>
    internal (bool Ok, string Detail) SmokeCheck()
    {
        var page = CurrentPage;
        var source = page?.Core?.Source;
        var ok = Content is FrameworkElement { IsLoaded: true } && Roots.Count > 0 && source is not null && source.StartsWith("https://example.com", StringComparison.Ordinal);
        return (ok, $"roots={Roots.Count} pages={_pages.Count} source={source ?? "none"} title=\"{Current?.Title}\" adblock={(_s.Adblock.Engine is null ? "loading" : "ready")} blocked={page?.BlockedCount ?? 0}");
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

    private async void OnSyncedSettingChanged(object? sender, SyncedSetting setting)
    {
        switch (setting.Key)
        {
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
            case { } key when key.StartsWith("appearance.", StringComparison.Ordinal):
                _s.Theme.ReloadFromStore(); // theme or accent changed on another computer
                break;
        }
    }

    private async void Sync_Click(object sender, RoutedEventArgs e)
    {
        var detected = FolderSync.DetectGoogleDriveFolder();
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

        // A window the user did not ask for, with a real address and no size, is almost always a pop-under ad.
        if (!e.IsUserInitiated && !hasFeatures && !isBlank)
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
                e.NewWindow = await popup.InitializeAsync(await _s.GetEnvironmentAsync());
                e.Handled = true;
            }
            finally
            {
                deferral.Complete();
            }
            return;
        }

        e.Handled = true;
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

    public void OnPageCommand(PageView page, string command) => RunCommand(command);

    public void OnPageStateChanged(PageView page)
    {
        _pool.SetPinned(page.NodeId, page.IsAudible); // keep playing audio alive
        if (page.NodeId == _currentId)
            UpdateStatus();
    }

    public void OnPageCloseRequested(PageView page) => CloseNode(page.NodeId);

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
        Add(VirtualKey.B, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift, "toggle-sidebar");
        Add(VirtualKey.F5, VirtualKeyModifiers.None, "reload");
        Add(VirtualKey.R, VirtualKeyModifiers.Control, "reload");
        Add(VirtualKey.Left, VirtualKeyModifiers.Menu, "back");
        Add(VirtualKey.Right, VirtualKeyModifiers.Menu, "forward");
    }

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
            case "toggle-sidebar":
                ToggleSidebar();
                break;
            case "reload":
                CurrentPage?.Reload();
                break;
            case "back":
                CurrentPage?.GoBack();
                break;
            case "forward":
                CurrentPage?.GoForward();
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

    private void TreeItem_ContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (sender is not FrameworkElement { DataContext: TrailNodeViewModel vm } || _s.Trails.Get(vm.Id) is not { } node)
            return;
        args.Handled = true;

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

        if (args.TryGetPosition(sender, out var point))
            menu.ShowAt(sender, point);
        else
            menu.ShowAt((FrameworkElement)sender);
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
            string.Join("\n", DogBrowser.Adblock.FilterLists.Default.Append(DogBrowser.Adblock.FilterLists.Resources)
                .Select(l => $"• {l.Name}: {l.License}")),
            $"• {DogBrowser.Adblock.FilterLists.ScriptletsCredit}",
            "",
            "Atalhos: Ctrl+L endereço · Ctrl+W fechar · Ctrl+Shift+T reabrir · Ctrl+Shift+N nova farejada",
            "Ctrl+clique abre em segundo plano · Shift+clique abre ao lado · Alt+clique duplica");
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

    // ---------------------------------------------------------------- state

    private void UpdateStatus()
    {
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
            Title = "Dog Browser";
            PageSiteText.Text = PageTitleText.Text = "";
            PageLockIcon.Visibility = PageSeparator.Visibility = Visibility.Collapsed;
            return;
        }
        var title = string.IsNullOrWhiteSpace(node.Title) ? "" : node.Title;
        Title = $"{(title.Length > 0 ? title : node.Url)} – Dog Browser";
        Uri.TryCreate(node.Url, UriKind.Absolute, out var uri);
        var host = uri?.Host ?? "";
        if (host.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
            host = host[4..];
        PageSiteText.Text = host;
        PageTitleText.Text = title;
        PageLockIcon.Visibility = uri?.Scheme == "https" ? Visibility.Visible : Visibility.Collapsed;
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
            page.ApplyColorScheme();
        UpdateAppearanceControls();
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
}
