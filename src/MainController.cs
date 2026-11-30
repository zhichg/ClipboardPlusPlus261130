using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ClipboardPlusPlus
{
    public sealed partial class MainController
    {
        private ContextMenu linkPicker;
        private readonly Application app;
        private readonly Window window;
        private readonly WindowPlacement windowPlacement;
        private readonly Store store;
        private readonly AppState state;
        private readonly bool preview;
        private readonly bool agentUi;
        private HotkeySettings hotkey;
        private bool hotkeyRegistered, draining;
        private readonly List<string> processedStages = new List<string>();
        private readonly HashSet<string> claimedStages = new HashSet<string>();
        private readonly ObservableCollection<ClipEntry> entries;
        private readonly ICollectionView view;
        private readonly ListBox list;
        private readonly TextBox search;
        private readonly DispatcherTimer captureTimer, saveTimer, toastTimer, searchTimer;
        private readonly NativeTray tray;
        private readonly Button[] navigation, typeTabs;
        private Task saveTail = Task.FromResult(0);
        private CancellationTokenSource copyCancellation;
        private IntPtr hwnd, previousWindow;
        private HwndSource source;
        private bool quitting, exitRequested, captureBusy, pendingCapture, privacyPurge, recording;
        private uint ignoredSequence, requestedSequence;
        private int retries;
        // The sidebar picks a collection (filter "All"/"Notes", favorites, or a group); the tabs above the list pick
        // a record type inside it. Switching collection resets the type so each sidebar row starts complete.
        private string filter = "All";
        private string typeFilter = "All";
        private bool favorites;
        private DayGroupDescription dayGroups;
        private string LastSaveError;
        private int exitCode;
        private int detailVersion;
        private bool loadingHistory, historyLoadFailed;
        private readonly TaskCompletionSource<bool> firstFrame = new TaskCompletionSource<bool>();
        private Task historyLoadTask = Task.FromResult(0);
        private ClipEntry Selected { get { return list.SelectedItem as ClipEntry; } }
        private T Get<T>(string name) where T : class { return window.FindName(name) as T; }
        private static Brush Color(string hex) { return new SolidColorBrush((System.Windows.Media.Color)ColorConverter.ConvertFromString(hex)); }
        public MainController(Application app, Window window, Store store, AppState state, bool preview, bool agentUi = false, bool loadingHistory = false)
        {
            this.loadingHistory = loadingHistory;
            window.ContentRendered += delegate { StartupTiming.Mark("first-content-rendered"); firstFrame.TrySetResult(true); };
            this.app = app; this.window = window; this.store = store; this.state = state; this.preview = preview;
            windowPlacement = new WindowPlacement(window, Store.Root, message => Toast("窗口布局保存失败：" + message));
            this.agentUi = agentUi; hotkey = HotkeySettings.Load(Store.Root);
            if (agentUi) { state.Paused = hotkey.Paused; state.MaxItems = hotkey.MaxItems; state.MaxMegabytes = hotkey.MaxMegabytes; }
            entries = new ClipCollection(state.Entries);
            list = Get<ListBox>("ClipList"); search = Get<TextBox>("SearchBox");
            view = System.Windows.Data.CollectionViewSource.GetDefaultView(entries);
            view.Filter = o => { var e = (ClipEntry)o; return InCollection(e) && ClipboardService.Matches(e, typeFilter, false, HistorySearchPattern); };
            ApplySort();
            dayGroups = new DayGroupDescription(() => favorites); ApplyGrouping(false);
            list.ItemsSource = view;
            InitializeImageHover();
            typeTabs = Get<UniformGrid>("HistoryTypeTabs").Children.OfType<Button>().ToArray();
            for (int i = 0; i < typeTabs.Length; i++)
                AutomationProperties.SetAcceleratorKey(typeTabs[i], (i + 1).ToString());
            navigation = new[] { "NavAll", "NavFavorites", "NavNotes", "NavNotebook" }
                .Select(name => Get<Button>(name)).Concat(typeTabs).ToArray();
            foreach (var button in navigation.Where(button => (string)button.Tag != "Notebook")) button.Click += Navigate;
            captureTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(90) }; captureTimer.Tick += CaptureTick;
            saveTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(220) }; saveTimer.Tick += delegate { saveTimer.Stop(); SaveWhenIdle(); };
            searchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) }; searchTimer.Tick += delegate { ApplyHistorySearch(); };
            toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.5) }; toastTimer.Tick += delegate { toastTimer.Stop(); Get<Border>("ToastBorder").Visibility = Visibility.Collapsed; };
            search.TextChanged += delegate
            {
                bool empty = search.Text.Length == 0;
                Get<TextBlock>("SearchPlaceholder").Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
                Get<Button>("ClearSearchButton").Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
                Get<Border>("SearchShortcut").Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
                searchTimer.Stop(); searchTimer.Start();
            };
            Get<Button>("ClearSearchButton").Click += delegate { search.Clear(); search.Focus(); };
            list.SelectionChanged += delegate { RefreshDetails(); };
            list.MouseDoubleClick += delegate(object sender, MouseButtonEventArgs e) { if (e.ChangedButton == MouseButton.Left && FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject) != null) CopySelected(false); };
            InitializeEntryContextMenu();
            Get<Button>("FavoriteButton").Click += delegate { ToggleFavorite(); };
            Get<Button>("PinButton").Click += delegate { TogglePin(); };
            Get<Button>("NoteButton").Click += delegate { EditNote(); };
            InitializeNotebook();
            InitializeRegexSearch();
            InitializeGroups();
            Get<Button>("DeleteButton").Click += delegate { DeleteSelected(); };
            Get<Button>("CopyButton").Click += delegate { CopySelected(false); };
            Get<Button>("PreviewButton").Click += delegate { PreviewImage(); };
            EnableImageDrag(Get<Image>("DetailImage"), () => Selected, PreviewImage);
            Get<Button>("OpenLinkButton").Click += delegate { OpenLink(); };
            Get<Button>("ClearButton").Click += delegate { ClearHistory(); };
            InitializeSidebarMenu();
            window.SizeChanged += delegate
            {
                var width = window.ActualWidth;
                Get<ColumnDefinition>("BookCoverColumn").Width = new GridLength(Math.Max(200, Math.Min(295, Math.Round(width * .232))));
                var detailWidth = Math.Max(298, Math.Min(340, width - 682));
                Get<ColumnDefinition>("DetailColumn").Width = new GridLength(detailWidth);
                AlignHistoryTypeBar();
            };
            Get<Button>("ResumeButton").Click += delegate { TogglePause(); };
            Get<Button>("MinimizeButton").Click += delegate { window.WindowState = WindowState.Minimized; };
            Get<Button>("MaximizeButton").Click += delegate { window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; };
            Get<Button>("CloseButton").Click += delegate { window.Close(); };
            Get<Border>("TitleBar").MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                var source = e.OriginalSource as DependencyObject;
                if (FindAncestor<Button>(source) != null) return;
                // The search boxes sit in the title bar; clicking their padding focuses the box instead of dragging.
                foreach (var name in new[] { "HistorySearchSurface", "NotebookSearchSurface" })
                {
                    var surface = Get<Border>(name);
                    if (source is Visual && (source == surface || surface.IsAncestorOf(source)))
                    {
                        (name == "HistorySearchSurface" ? search : Get<TextBox>("NotebookSearch")).Focus(); e.Handled = true; return;
                    }
                }
                if (e.ClickCount == 2) window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
                else if (e.LeftButton == MouseButtonState.Pressed) window.DragMove();
            };
            window.PreviewKeyDown += OnKey;
            window.SourceInitialized += InitializeNative;
            window.Closing += delegate(object sender, CancelEventArgs e) { if (!quitting) { e.Cancel = true; Hide(); } };
            window.IsVisibleChanged += delegate { if (!window.IsVisible) { Get<Image>("DetailImage").Source = null; } else RefreshDetails(); };
            using (var iconStream = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico")) window.Icon = BitmapFrame.Create(iconStream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            tray = preview || agentUi ? new NativeTray(null, false) : CreateLegacyTray();
            app.SessionEnding += delegate
            {
                windowPlacement.Save();
                exitRequested = true; captureTimer.Stop(); saveTimer.Stop(); SaveNow();
                try { saveTail.Wait(TimeSpan.FromSeconds(3)); } catch { }
                if (recording) Native.RemoveClipboardFormatListener(hwnd);
                Native.UnregisterHotKey(hwnd, Native.HotkeyId); tray.Dispose(); quitting = true;
            };
            RefreshUi(); RefreshDetails();
            if (!loadingHistory && !preview) RestoreWorkspaceState();
            window.Loaded += delegate { if (!this.loadingHistory && !preview) FocusCurrentWorkspace(); };
            if (!string.IsNullOrEmpty(store.Notice)) window.Loaded += delegate { Toast(store.Notice); };
        }
        private static T FindAncestor<T>(DependencyObject item) where T : DependencyObject
        {
            while (item != null) { if (item is T) return (T)item; item = item is Visual || item is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(item) : LogicalTreeHelper.GetParent(item); } return null;
        }
        private static NativeTray CreateLegacyTray()
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico")) return new NativeTray(new System.Drawing.Icon(stream), true);
        }
        internal void BeginLoadHistory(Task<AppState> task)
        {
            // Start under the dispatcher context so all collection changes stay on the UI thread.
            historyLoadTask = window.Dispatcher.InvokeAsync(async delegate { await LoadHistory(task); }).Task.Unwrap();
        }
        private async Task LoadHistory(Task<AppState> task)
        {
            try
            {
                await firstFrame.Task;
                var loaded = await task;
                var startupStages = new List<string>();
                string stageNotice = null;
                if (agentUi && !exitRequested)
                {
                    // Keep the loading view until saved history and the tray backlog can be shown together.
                    stageNotice = await Task.Run(() => MergeStartupStages(loaded.Entries, startupStages));
                }
                state.Entries = loaded.Entries;
                state.Groups = loaded.Groups;
                state.NotebookText = loaded.NotebookText; state.DeletedNotebooks = loaded.DeletedNotebooks;
                state.NotebookFolders = loaded.NotebookFolders; state.NotebookScope = loaded.NotebookScope;
                state.LastView = loaded.LastView; state.LastHistoryType = loaded.LastHistoryType;
                state.RegexSearch = loaded.RegexSearch;
                LoadNotebooks(loaded.Notebooks, loaded.ActiveNotebookId);
                RebuildGroupNavigation();
                if (!agentUi) { state.MaxItems = loaded.MaxItems; state.MaxMegabytes = loaded.MaxMegabytes; state.Paused = loaded.Paused; }
                ((ClipCollection)entries).Replace(loaded.Entries);
                loadingHistory = false; RefreshUi();
                if (workspaceNavigationPending) RememberWorkspaceState(); else RestoreWorkspaceState();
                if (!exitRequested) FocusCurrentWorkspace();
                if (list.Items.Count > 0) list.SelectedIndex = 0;
                if (startupStages.Count > 0)
                {
                    claimedStages.UnionWith(startupStages);
                    processedStages.AddRange(startupStages);
                    if (!exitRequested) QueueSave();
                }
                StartupTiming.Mark("history-ready");
                if (!string.IsNullOrEmpty(store.Notice)) Toast(store.Notice);
                if (stageNotice != null) Toast(stageNotice);
                if (agentUi && !exitRequested) DrainStages();
            }
            catch (Exception ex) { loadingHistory = false; historyLoadFailed = true; RefreshUi(); Toast("历史无法读取：" + ex.Message); }
        }
        private void InitializeNative(object sender, EventArgs e)
        {
            hwnd = new WindowInteropHelper(window).Handle;
            source = HwndSource.FromHwnd(hwnd); source.AddHook(Hook);
            if (preview) return;
            if (agentUi)
            {
                recording = AgentBridge.Command(AgentBridge.Attach, hwnd, IntPtr.Zero);
                hotkeyRegistered = (AgentBridge.State & 2) != 0;
                RefreshUi(); return;
            }
            tray.Initialize(hwnd);
            if (!tray.Visible) Toast("托盘图标创建失败，收起时将保留任务栏入口。");
            recording = Native.AddClipboardFormatListener(hwnd);
            if (!recording) { state.Paused = true; Toast("无法注册剪贴板监听，请重新启动程序。"); }
            hotkeyRegistered = Native.RegisterHotKey(hwnd, Native.HotkeyId, hotkey.Modifiers | 0x4000, hotkey.Key);
            if (!hotkeyRegistered) Toast(hotkey.Label + " 已被其他程序占用，可从托盘打开。");
            RefreshUi();
            // Start with future copies; never import the clipboard that predates launch.
            ignoredSequence = Native.GetClipboardSequenceNumber();
        }
        private IntPtr Hook(IntPtr handle, int message, IntPtr wparam, IntPtr lparam, ref bool handled)
        {
            if (agentUi && message == AgentBridge.Stages) { DrainStages(); handled = true; }
            if (agentUi && message == AgentBridge.Reload) { hotkey = HotkeySettings.Load(Store.Root); state.Paused = hotkey.Paused; if (!hotkey.ImageHoverEnabled) EndImageHover(); RefreshUi(); handled = true; }
            if (agentUi && message == AgentBridge.Stop) { Exit(false); handled = true; }
            if (message == NativeTray.CallbackMessage)
            {
                int mouse = lparam.ToInt32() & 0xFFFF;
                if (mouse == 0x0203 || mouse == 0x0400 || mouse == 0x0401) Show();
                else if (mouse == 0x0205 || mouse == 0x007B)
                {
                    int command = tray.Menu(state.Paused);
                    if (command == 1) Show(); else if (command == 2) TogglePause(); else if (command == 3) Exit();
                }
                handled = true;
            }
            if ((uint)message == Native.TaskbarCreated && !preview) tray.Restore();
            if (message == Native.WM_CLIPBOARDUPDATE && !state.Paused && !preview && !exitRequested)
            {
                uint seq = Native.GetClipboardSequenceNumber();
                if (seq != ignoredSequence) { requestedSequence = seq; retries = 0; pendingCapture = true; captureTimer.Stop(); captureTimer.Start(); }
            }
            if (message == Native.WM_HOTKEY && wparam.ToInt32() == Native.HotkeyId) { previousWindow = Native.GetForegroundWindow(); Show(); handled = true; }
            if ((uint)message == Native.ShowMessage) { if (wparam != IntPtr.Zero) previousWindow = wparam; Show(); handled = true; }
            return IntPtr.Zero;
        }
        private async void CaptureTick(object sender, EventArgs e)
        {
            captureTimer.Stop();
            if (state.Paused || exitRequested || !pendingCapture) return;
            if (captureBusy) { captureTimer.Start(); return; }
            captureBusy = true;
            ClipEntry fresh = null;
            try
            {
                uint seq = Native.GetClipboardSequenceNumber();
                if (seq == ignoredSequence) { pendingCapture = false; return; }
                var payload = ClipboardService.Read(Clipboard.GetDataObject());
                // Don't pair content from one sequence with another copy's timestamp.
                if (Native.GetClipboardSequenceNumber() != seq) { requestedSequence = Native.GetClipboardSequenceNumber(); pendingCapture = true; return; }
                pendingCapture = false;
                if (payload == null) return;
                fresh = await Task.Run(() => ClipboardService.Materialize(payload));
                if (state.Paused || exitRequested) { ClipboardService.DiscardImages(fresh); fresh = null; return; }
                var duplicate = entries.FirstOrDefault(x => x.Fingerprint == fresh.Fingerprint && x.Kind == fresh.Kind);
                if (duplicate != null)
                {
                    ClipboardService.DiscardImages(fresh); fresh = null;
                    // A new copy goes on top, even of a record kept in place after it was copied from the list.
                    entries.Remove(duplicate); duplicate.ReleaseListPosition();
                    if (payload.Time > duplicate.CopiedAt) duplicate.CopiedAt = payload.Time; duplicate.Refresh(); entries.Insert(0, duplicate);
                }
                else { entries.Insert(0, fresh); fresh = null; }
                TrimEntries(); QueueSave(); RefreshUi();
            }
            catch (COMException)
            {
                pendingCapture = true;
                if (++retries >= 7) { pendingCapture = false; Toast("剪贴板正在被其他程序占用，本次复制未能记录。"); }
            }
            catch (Exception ex) { ClipboardService.DiscardImages(fresh); pendingCapture = false; Toast("本次记录未保存：" + ex.Message); }
            finally { captureBusy = false; if (pendingCapture && !state.Paused && !exitRequested) captureTimer.Start(); }
        }
        private void TrimEntries()
        {
            // Trim the oldest copies. Records copied again from the list keep their place in the collection, so its order
            // alone no longer tells which records are oldest.
            var retained = entries.OrderByDescending(e => e.CopiedAt).ToList(); Store.Trim(retained, state.MaxItems, state.MaxMegabytes);
            var keep = new HashSet<string>(retained.Select(e => e.Id));
            foreach (var removed in entries.Where(e => !keep.Contains(e.Id)).ToArray())
            {
                entries.Remove(removed);
                ReleasePendingImages(removed);
            }
        }
        private static void ReleasePendingImages(ClipEntry entry)
        {
            if (entry.ImageFile == null && entry.ThumbnailFile == null) return;
            // Entries never committed to history must also release pending image protection.
            lock (Store.DiskGate)
            {
                if (entry.ImageFile != null) Store.PendingImages.Remove(Store.Resolve(entry.ImageFile));
                if (entry.ThumbnailFile != null) Store.PendingImages.Remove(Store.Resolve(entry.ThumbnailFile));
            }
        }
        private AppState Snapshot()
        {
            FlushNotebook(false);
            return new AppState {
                Entries = entries.Select(e => e.Clone()).ToList(), Groups = state.Groups.Select(g => g.Clone()).ToList(),
                NotebookText = state.NotebookText, Notebooks = state.Notebooks.Select(n => n.Clone()).ToList(),
                DeletedNotebooks = state.DeletedNotebooks.Select(n => n.Clone()).ToList(),
                NotebookFolders = state.NotebookFolders.Select(f => f.Clone()).ToList(), NotebookScope = state.NotebookScope,
                ActiveNotebookId = state.ActiveNotebookId, MaxItems = state.MaxItems, MaxMegabytes = state.MaxMegabytes, Paused = state.Paused,
                LastView = state.LastView, LastHistoryType = state.LastHistoryType, RegexSearch = state.RegexSearch
            };
        }
        private void QueueSave(bool purge = false) { privacyPurge |= purge; saveTimer.Stop(); saveTimer.Start(); }
        private void SaveNow()
        {
            if (loadingHistory || historyLoadFailed) return;
            AppState snapshot; try { snapshot = Snapshot(); } catch (Exception ex) { LastSaveError = ex.Message; RefreshNotebookStatus(); Toast("保存失败：" + ex.Message); return; } bool purge = privacyPurge; privacyPurge = false;
            long savedEpoch = notebookEpoch, savedRevision = notebookRevision;
            var stages = processedStages.ToArray(); processedStages.Clear();
            saveTail = saveTail.ContinueWith(delegate
            {
                try
                {
                    store.Save(snapshot, purge);
                    foreach (var path in stages) if (File.Exists(path)) File.Delete(path);
                    if (stages.Length > 0) window.Dispatcher.BeginInvoke(new Action(delegate { foreach (var path in stages) claimedStages.Remove(path); }));
                    LastSaveError = null;
                    window.Dispatcher.BeginInvoke(new Action(delegate { MarkNotebooksSaved(savedEpoch, savedRevision); }));
                }
                catch (Exception ex)
                {
                    LastSaveError = ex.Message;
                    if (stages.Length > 0) window.Dispatcher.BeginInvoke(new Action(delegate { foreach (var path in stages) if (!processedStages.Contains(path)) processedStages.Add(path); }));
                    window.Dispatcher.BeginInvoke(new Action(delegate { RefreshUi(); Toast("保存失败：" + ex.Message); }));
                }
            }, TaskScheduler.Default);
        }
        private void AlignHistoryTypeBar()
        {
            var detailWidth = Get<ColumnDefinition>("DetailColumn").Width.Value;
            Get<Grid>("HistoryTypeBar").Margin = new Thickness(0, 0, typeFilter == "Image" ? detailWidth : 0, 0);
        }

        private void Navigate(object sender, RoutedEventArgs e)
        {
            if (loadingHistory && !restoringWorkspace) workspaceNavigationPending = true;
            int previousDetailVersion = detailVersion;
            EndImageHover();
            string tag = (string)((Button)sender).Tag;
            notebookActive = tag == "Notebook";
            if (!notebookActive) { notebookMenu.IsOpen = false; notebookTabMenu.IsOpen = false; CloseNotebookSelectionTools(); ResetNotebookDragFeedback(); }
            var notebookVisibility = notebookActive ? Visibility.Visible : Visibility.Collapsed;
            Get<Grid>("NotebookPanel").Visibility = notebookVisibility;
            RefreshNotebookList();
            Get<Grid>("HistoryWorkspace").Visibility = notebookActive ? Visibility.Collapsed : Visibility.Visible;
            if (notebookActive) Get<Border>("DetailWorkspace").Visibility = Visibility.Collapsed;
            // One search box in the title bar: it searches whichever page is showing.
            Get<Border>("HistorySearchSurface").Visibility = notebookActive ? Visibility.Collapsed : Visibility.Visible;
            Get<Border>("NotebookSearchSurface").Visibility = notebookActive ? Visibility.Visible : Visibility.Collapsed;
            if (notebookActive)
            {
                UpdateNavigationSelection(tag); RefreshNotebookStatus();
                OpenLastNotebook(); RememberWorkspaceState(); return;
            }
            if (IsTypeTab(tag)) typeFilter = tag == "AllTypes" ? "All" : tag;
            else
            {
                selectedGroupId = tag.StartsWith("Group:", StringComparison.Ordinal) ? tag.Substring(6) : null;
                favorites = tag == "Favorites"; filter = tag == "Notes" ? "Notes" : "All"; typeFilter = "All";
            }
            ReleaseListPositions();
            bool gallery = typeFilter == "Image";
            Grid.SetColumnSpan(Get<Grid>("HistoryWorkspace"), gallery ? 2 : 1);
            // The gallery takes over the detail column, but the type bar keeps the list layout's width,
            // so switching types never stretches the tabs or moves the sort and clear controls.
            AlignHistoryTypeBar();
            Get<Border>("DetailWorkspace").Visibility = gallery ? Visibility.Collapsed : Visibility.Visible;
            list.Tag = gallery ? "Gallery" : "List";
            // Rows and gallery tiles have separate templates, so a record never builds the half it doesn't show.
            // Setting the same template or style again is a no-op and keeps the realized containers.
            list.ItemsPanel = (ItemsPanelTemplate)window.Resources[gallery ? "GalleryItems" : "ListItems"];
            list.ItemTemplate = (DataTemplate)window.Resources[gallery ? "GalleryCard" : "RowItem"];
            list.ItemContainerStyle = gallery ? (Style)window.Resources["GalleryItem"] : null;
            // Rebuild the list once: a changed sort or grouping refreshes when the deferral ends, otherwise refresh here
            // for the new filter. Each refresh discards and regenerates the visible rows.
            bool reshaped;
            using (view.DeferRefresh()) reshaped = ApplySort() | ApplyGrouping(gallery);
            if (!reshaped) view.Refresh();
            UpdateNavigationSelection(CollectionTag());
            var group = state.Groups.FirstOrDefault(g => g.Id == selectedGroupId);
            Get<TextBlock>("SectionTitle").Text = group != null ? group.Name : favorites ? "我的收藏" : filter == "Notes" ? "备注" : typeFilter == "Text" ? "文本" : typeFilter == "Link" ? "链接" : typeFilter == "Image" ? "图片" : typeFilter == "File" ? "文件" : "全部记录";
            RefreshUi(); if (list.SelectedItem == null && view.Cast<object>().Any()) list.SelectedIndex = 0;
            if (detailVersion == previousDetailVersion) RefreshDetails();
            if (filter == "Notes" && Selected != null) list.ScrollIntoView(Selected);
            RememberWorkspaceState();
        }
        private static bool IsTypeTab(string tag) { return tag == "AllTypes" || tag == "Text" || tag == "Link" || tag == "Image" || tag == "File"; }
        private string CollectionTag() { return notebookActive ? "Notebook" : selectedGroupId != null ? "Group:" + selectedGroupId : favorites ? "Favorites" : filter; }
        private bool InCollection(ClipEntry entry)
        {
            return (!favorites || entry.Favorite) && (filter != "Notes" || entry.HasNote) && (selectedGroupId == null || entry.GroupId == selectedGroupId);
        }
        // Returns whether the sort order changed (and so the view refreshes, now or when a deferral ends).
        private bool ApplySort()
        {
            var wanted = favorites
                ? new[] { new SortDescription("Pinned", ListSortDirection.Descending), new SortDescription("ListedAt", ListSortDirection.Descending) }
                : new[] { new SortDescription("ListedAt", ListSortDirection.Descending) };
            if (view.SortDescriptions.SequenceEqual(wanted)) return false;
            using (view.DeferRefresh())
            {
                view.SortDescriptions.Clear();
                foreach (var sort in wanted) view.SortDescriptions.Add(sort);
            }
            return true;
        }
        // Rows are grouped by day; the image gallery lays out tiles itself and stays ungrouped. Returns whether it changed.
        private bool ApplyGrouping(bool gallery)
        {
            bool grouped = view.GroupDescriptions.Contains(dayGroups);
            if (gallery && grouped) view.GroupDescriptions.Remove(dayGroups);
            else if (!gallery && !grouped) view.GroupDescriptions.Add(dayGroups);
            else return false;
            return true;
        }
        private void RefreshUi()
        {
            RefreshNotebookStatus();
            RefreshGroupCounts();
            // One pass over the history instead of one per counter; this runs after every capture and edit.
            // Type tabs count what the current sidebar row and search would show for each type.
            var kinds = new Dictionary<string, int> { { "Text", 0 }, { "Link", 0 }, { "Image", 0 }, { "File", 0 } };
            int favoriteCount = 0, noteCount = 0, shownTypes = 0; long bytes = 0; bool clearable = false;
            string query = search.Text;
            foreach (var e in entries)
            {
                if (e.Favorite) favoriteCount++;
                if (e.HasNote) noteCount++;
                if (!e.IsProtected) clearable = true;
                bytes += e.Bytes;
                if (!InCollection(e) || !ClipboardService.Matches(e, "All", false, HistorySearchPattern)) continue;
                shownTypes++;
                int kindCount; if (kinds.TryGetValue(e.Category, out kindCount)) kinds[e.Category] = kindCount + 1;
            }
            Get<TextBlock>("CountAll").Text = entries.Count.ToString();
            Get<TextBlock>("CountTypeAll").Text = shownTypes.ToString();
            foreach (var kind in kinds) Get<TextBlock>("Count" + kind.Key).Text = kind.Value.ToString();
            Get<TextBlock>("CountFavorites").Text = favoriteCount.ToString();
            Get<TextBlock>("CountNotes").Text = noteCount.ToString();
            var collection = view as System.Windows.Data.CollectionView;
            int count = collection != null ? collection.Count : view.Cast<object>().Count();
            Get<TextBlock>("ResultLabel").Text = (filter == "Notes" ? "有备注的记录 · " : "最近复制 · ") + count + " 条记录";
            Get<TextBlock>("SearchPlaceholder").Text = filter == "Notes" ? "搜索备注、内容或文件名…" : "搜索内容、备注、链接或文件名…";
            var resultCount = Get<TextBlock>("SearchResultCount");
            resultCount.Text = HistorySearchPattern.Error != null ? "正则错误" : count.ToString("N0") + " 条结果"; resultCount.Visibility = !HistorySearchPattern.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
            resultCount.ToolTip = HistorySearchPattern.Error;
            Get<StackPanel>("EmptyPanel").Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
            Get<TextBlock>("EmptyTitle").Text = search.Text.Length > 0 ? "没有找到「" + search.Text.Trim() + "」" : filter == "Notes" ? "暂无备注" : "暂无记录";
            Get<TextBlock>("EmptySubtitle").Text = search.Text.Length > 0 ? "换个更短的关键词试试，或者切回「全部」类型。" : selectedGroupId != null ? "右键记录，选择“移入分组”来整理内容。" : filter == "Notes" ? "选择任意记录，点击“添加备注”。" : favorites ? "点击详情中的星标，收藏常用内容。" : "复制一段文字、一张图片或一个文件，它会出现在这里。";
            if (HistorySearchPattern.Error != null) { Get<TextBlock>("EmptyTitle").Text = "正则表达式无法匹配"; Get<TextBlock>("EmptySubtitle").Text = HistorySearchPattern.Error; }
            RefreshRegexControls();
            RefreshRecordingSettings(bytes);
            Get<Border>("PausedBanner").Visibility = state.Paused ? Visibility.Visible : Visibility.Collapsed;
            Get<TextBlock>("SettingsHotkey").Text = hotkeyRegistered || preview ? hotkey.Label : "快捷键被占用";
            tray.Text = state.Paused ? "Clipboard++ · 已暂停" : "Clipboard++ · 正在记录";
            Get<Button>("ClearButton").IsEnabled = clearable;
            Get<Button>("AddGroupButton").IsEnabled = !loadingHistory && !historyLoadFailed;
            if (loadingHistory || historyLoadFailed)
            {
                Get<TextBlock>("EmptyTitle").Text = loadingHistory ? "正在载入记录…" : "历史无法读取";
                Get<TextBlock>("EmptySubtitle").Text = "";

            }
            if (list.SelectedItem == null) RefreshDetails();
        }
        private async void RefreshDetails()
        {
            if (linkPicker != null) linkPicker.IsOpen = false;
            int version = ++detailVersion;
            var entry = Selected;
            RefreshGroupDetails(entry);
            Get<Grid>("DetailPanel").Visibility = entry == null ? Visibility.Collapsed : Visibility.Visible;
            Get<StackPanel>("DetailEmpty").Visibility = entry == null ? Visibility.Visible : Visibility.Collapsed;
            Get<StackPanel>("EntryTools").Visibility = entry != null ? Visibility.Visible : Visibility.Collapsed;
            Get<Button>("PinButton").Visibility = entry != null && entry.Favorite ? Visibility.Visible : Visibility.Collapsed;
            foreach (var name in new[] { "FavoriteButton", "DeleteButton", "CopyButton", "NoteButton" }) Get<Button>(name).IsEnabled = entry != null;
            Get<Button>("OpenLinkButton").Visibility = entry != null && entry.Kind == "Link" ? Visibility.Visible : Visibility.Collapsed;
            var previewButton = Get<Button>("PreviewButton");
            var imagePanel = Get<Grid>("ImagePanel");
            var fileScroll = Get<ScrollViewer>("FileScroll");
            bool isImage = entry != null && entry.Category == "Image";
            previewButton.Visibility = isImage ? Visibility.Visible : Visibility.Collapsed;
            previewButton.IsEnabled = false;
            Get<Image>("DetailImage").Source = null;
            Get<StackPanel>("FilePanel").Children.Clear();
            if (entry == null)
            {
                Get<TextBox>("DetailText").Clear(); Get<TextBlock>("DetailKindGlyph").Text = ""; Get<TextBlock>("DetailKind").Text = "内容详情"; Get<TextBlock>("DetailMeta").Text = "";
                return;
            }
            Get<TextBlock>("DetailKindGlyph").Text = entry.Glyph;
            Get<TextBlock>("DetailKind").Text = entry.KindLabel;
            Get<TextBlock>("DetailTime").Text = entry.FullTime;
            Get<TextBlock>("DetailMeta").Text = entry.DetailMeta;
            Get<TextBlock>("PinLabel").Text = entry.Pinned ? "取消置顶" : "置顶";
            Get<Button>("PinButton").Foreground = Color(entry.Pinned ? Theme.Accent : Theme.Ink2);
            Get<Button>("PinButton").ToolTip = entry.Pinned ? "取消置顶" : "置顶这条收藏";
            Get<TextBlock>("NoteActionLabel").Text = entry.HasNote ? "编辑备注" : "添加备注";
            Get<TextBlock>("DetailNote").Text = entry.Note ?? "";
            Get<Border>("DetailNoteBorder").Visibility = entry.HasNote ? Visibility.Visible : Visibility.Collapsed;
            Get<TextBlock>("FavoriteIcon").Text = entry.Favorite ? "\uE735" : "\uE734";
            Get<TextBlock>("FavoriteIcon").Foreground = Color(entry.Favorite ? Theme.Gold : Theme.Ink2);
            Get<TextBox>("DetailText").Visibility = entry.Kind == "Text" || entry.Kind == "Link" ? Visibility.Visible : Visibility.Collapsed;
            fileScroll.Visibility = entry.Kind == "File" ? Visibility.Visible : Visibility.Collapsed;
            Grid.SetRow(fileScroll, entry.IsImageFile ? 1 : 0);
            fileScroll.MaxHeight = entry.IsImageFile ? 100 : double.PositiveInfinity;
            imagePanel.Visibility = isImage ? Visibility.Visible : Visibility.Collapsed;
            Get<TextBox>("DetailText").Text = entry.Text ?? "";
            if (entry.Kind == "File" && entry.Paths != null)
            {
                var filePanel = Get<StackPanel>("FilePanel"); var shown = entry.Paths.Take(MaxListedPaths).ToArray(); var openButtons = new List<Button>();
                foreach (var path in shown)
                {
                    // One small card per path: extension badge, name, full path, and its own reveal button.
                    var card = new Grid();
                    card.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    card.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    card.Children.Add(FileBadge(path));
                    var panel = new StackPanel { Margin = new Thickness(10, 0, 0, 0) }; Grid.SetColumn(panel, 1); card.Children.Add(panel);
                    panel.Children.Add(new TextBlock { Text = FilePathText.Name(path), FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, FontSize = 12.5 });
                    panel.Children.Add(new TextBox { Text = path, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, BorderThickness = new Thickness(0), Background = Brushes.Transparent, Foreground = Color(Theme.Ink3), FontSize = 11.5, Margin = new Thickness(0, 3, 0, 8) });
                    var open = new Button { Content = "打开所在位置  ↗", Style = (Style)window.Resources["Secondary"], Height = 26, HorizontalAlignment = HorizontalAlignment.Left, FontSize = 11.5 };
                    string capturedPath = path; open.Click += delegate { RevealFile(capturedPath); };
                    panel.Children.Add(open); openButtons.Add(open);
                    filePanel.Children.Add(new Border { Child = card, Background = Color("#FBF8F2"), BorderBrush = Color(Theme.Line2), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5), Padding = new Thickness(11, 10, 11, 10), Margin = new Thickness(0, 0, 0, 8) });
                }
                if (entry.Paths.Length > shown.Length) filePanel.Children.Add(new TextBlock { Text = "另有 " + (entry.Paths.Length - shown.Length).ToString("N0") + " 个路径未逐项列出", Foreground = Color(Theme.Ink3), FontSize = 11, TextWrapping = TextWrapping.Wrap });
                var check = Task.Run(() => shown.Select(path => File.Exists(path) || Directory.Exists(path)).ToArray());
                if (check.Wait(QuickPathCheckMilliseconds)) MarkMissingPaths(check.Result, openButtons);
                else MarkMissingPathsLater(check, openButtons, version);
            }
            if (!isImage || !Get<Border>("DetailWorkspace").IsVisible) return;
            Get<Image>("DetailImage").Source = entry.Thumbnail;
            var image = await ImageCache.Read(entry, 900);
            if (version != detailVersion || !Get<Border>("DetailWorkspace").IsVisible || exitRequested) return;
            Get<Image>("DetailImage").Source = image == null ? null : image.Bitmap;
            previewButton.IsEnabled = image != null;
            Get<TextBlock>("DetailMeta").Text = image == null ? "图片文件已丢失或无法读取"
                : image.Dimensions + " 像素 · " + ClipEntry.FormatBytes(image.Bytes);
            if (image == null && entry.IsImageFile)
            {
                imagePanel.Visibility = Visibility.Collapsed;
                Grid.SetRow(fileScroll, 0);
                fileScroll.MaxHeight = double.PositiveInfinity;
            }
        }
        private const int MaxListedPaths = 200;
        // File existence is checked off the UI thread because an offline network share can block a check for
        // many seconds. Local checks finish within this wait, so their state still appears without flicker.
        internal const int QuickPathCheckMilliseconds = 250;
        private static readonly string[] wordFiles = { "DOC", "DOCX", "RTF", "ODT" }, sheetFiles = { "XLS", "XLSX", "CSV", "ODS" }, slideFiles = { "PPT", "PPTX", "PDF", "KEY" }, pictureFiles = { "PNG", "JPG", "JPEG", "GIF", "BMP", "WEBP", "SVG" }, archiveFiles = { "ZIP", "RAR", "7Z" };
        // A short extension badge beside each path, tinted by document family. Only the name is inspected, never the disk.
        private UIElement FileBadge(string path)
        {
            string name = FilePathText.Name(path) ?? ""; int dot = name.LastIndexOf('.');
            string ext = dot > 0 && dot < name.Length - 1 ? name.Substring(dot + 1).ToUpperInvariant() : "";
            if (ext.Length > 5) ext = ext.Substring(0, 5);
            string foreground = Theme.Ink2, background = "#EFE9DF";
            if (wordFiles.Contains(ext)) { foreground = "#3D5F91"; background = "#E6ECF5"; }
            else if (sheetFiles.Contains(ext)) { foreground = "#4E7130"; background = "#E7EFDF"; }
            else if (slideFiles.Contains(ext)) { foreground = "#A7432F"; background = "#F6E2DD"; }
            else if (pictureFiles.Contains(ext)) { foreground = "#7A5A2F"; background = "#F4EAD9"; }
            else if (archiveFiles.Contains(ext)) { foreground = "#6B5A8A"; background = "#ECE6F2"; }
            return new Border
            {
                Background = Color(background), CornerRadius = new CornerRadius(3), Padding = new Thickness(5, 1, 5, 1), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0),
                Child = new TextBlock { Text = ext.Length == 0 ? "文件" : ext, FontFamily = new FontFamily("Segoe UI"), FontSize = 9.5, FontWeight = FontWeights.SemiBold, Foreground = Color(foreground) }
            };
        }
        private static void MarkMissingPaths(bool[] exists, List<Button> buttons)
        {
            for (int i = 0; i < buttons.Count; i++) if (!exists[i]) { buttons[i].Content = "原文件已不存在"; buttons[i].IsEnabled = false; }
        }
        private async void MarkMissingPathsLater(Task<bool[]> check, List<Button> buttons, int version)
        {
            bool[] exists;
            try { exists = await check; } catch { return; }
            if (version == detailVersion) MarkMissingPaths(exists, buttons);
        }
        private void ToggleFavorite()
        {
            var entry = Selected; if (entry == null) return;
            entry.Favorite = !entry.Favorite; if (!entry.Favorite) entry.Pinned = false;
            entry.Refresh(); TrimEntries(); view.Refresh(); RefreshUi(); RefreshDetails(); QueueSave();
            Toast(entry.Favorite ? "已加入收藏 · 自动清理时会保留" : "已取消收藏");
        }
        private void TogglePin()
        {
            var entry = Selected; if (entry == null || !entry.Favorite) return;
            entry.Pinned = !entry.Pinned; entry.Refresh(); view.Refresh(); list.SelectedItem = entry;
            RefreshUi(); RefreshDetails(); QueueSave(); Toast(entry.Pinned ? "已置顶收藏" : "已取消置顶");
        }
        private void RecordSuccessfulCopy(ClipEntry entry)
        {
            if (!entries.Contains(entry)) return;
            // Keep the row where it is: moving it to the top right after a double-click would slide another record under
            // the pointer. The new time is saved and shown in the details; the row moves up once the list is rebuilt.
            entry.HoldListPosition();
            entry.CopiedAt = DateTime.Now; entry.Refresh();
            RefreshUi(); RefreshDetails(); QueueSave();
        }
        // Rows kept in place after copying take their place by copy time when the list is rebuilt (another collection or
        // type, a changed search) or the window hides. The caller refreshes the view; returns whether any row was held.
        private bool ReleaseListPositions()
        {
            bool released = false;
            foreach (var entry in entries) if (entry.ReleaseListPosition()) { entry.Refresh(); released = true; }
            return released;
        }
        private void DeleteSelected()
        {
            var entry = Selected; if (entry == null) return;
            if (entry.Favorite && !ShowNotice(window, "这是一条收藏记录，确定删除？", "删除收藏", true, "删除记录")) return;
            if (!entry.Favorite && entry.HasNote && !ShowNotice(window, "这条记录有备注，确定删除内容及备注？", "删除备注记录", true, "删除记录")) return;
            int index = list.SelectedIndex; entries.Remove(entry);
            lock (Store.DiskGate) { if (entry.ImageFile != null) Store.PendingImages.Remove(Store.Resolve(entry.ImageFile)); if (entry.ThumbnailFile != null) Store.PendingImages.Remove(Store.Resolve(entry.ThumbnailFile)); }
            if (list.Items.Count > 0) list.SelectedIndex = Math.Min(index, list.Items.Count - 1);
            QueueSave(true); RefreshUi(); Toast("已删除记录");
        }
        private void ClearHistory()
        {
            if (!ShowNotice(window, "清空未收藏且没有备注的历史记录？收藏和有备注的记录会保留，原文件不会被删除。", "清空历史", true, "清空历史")) return;
            foreach (var entry in entries.Where(e => !e.IsProtected).ToArray())
            {
                entries.Remove(entry);
                lock (Store.DiskGate) { if (entry.ImageFile != null) Store.PendingImages.Remove(Store.Resolve(entry.ImageFile)); if (entry.ThumbnailFile != null) Store.PendingImages.Remove(Store.Resolve(entry.ThumbnailFile)); }
            }
            QueueSave(true); RefreshUi(); Toast("普通历史已清空，收藏和备注已保留");
        }
        private void TogglePause()
        {
            if (!preview && !recording) { Toast("监听未启动，请退出后重新运行程序。"); return; }
            state.Paused = !state.Paused; pendingCapture = false; captureTimer.Stop(); ignoredSequence = Native.GetClipboardSequenceNumber();
            if (agentUi) { hotkey.Paused = state.Paused; hotkey.Save(Store.Root); AgentBridge.Notify(AgentBridge.Reload); }
            QueueSave(); RefreshUi(); Toast(state.Paused ? "已暂停，接下来的复制不会记录" : "已恢复记录");
        }
        private async void CopySelected(bool hide)
        {
            var entry = Selected; if (entry == null || exitRequested) return;
            if (copyCancellation != null) copyCancellation.Cancel();
            var request = new CancellationTokenSource();
            copyCancellation = request;
            var cancellation = request.Token;
            try
            {
                IntPtr owner = hwnd;
                bool copied;
                bool files = entry.Kind == "File" && !entry.IsPathText;
                if (entry.Kind == "Image")
                {
                    string path = Store.Resolve(entry.ImageFile);
                    copied = await Task.Run(() => ClipboardWriter.WriteImage(owner, path, cancellation), cancellation);
                }
                else if (files)
                {
                    // Take the path list now, then check existence off the UI thread (offline shares can block).
                    var candidates = entry.Paths ?? new string[0];
                    var paths = await Task.Run(() => candidates.Where(p => File.Exists(p) || Directory.Exists(p)).ToArray(), cancellation);
                    cancellation.ThrowIfCancellationRequested();
                    if (paths.Length == 0) { Toast("原文件已不存在，可在详情中复制路径"); return; }
                    copied = await Task.Run(() => ClipboardWriter.WriteFiles(owner, paths, cancellation), cancellation);
                }
                else
                {
                    string value = entry.Text ?? "";
                    copied = await Task.Run(() => ClipboardWriter.WriteText(owner, value, cancellation), cancellation);
                }
                cancellation.ThrowIfCancellationRequested();
                if (!copied) { Toast("剪贴板被占用，请稍后再试"); return; }
                RecordSuccessfulCopy(entry);
                if (hide) { Hide(); if (previousWindow != IntPtr.Zero) Native.SetForegroundWindow(previousWindow); }
                else Toast(files ? "已复制文件，可以在资源管理器中粘贴" : "已复制，可以粘贴了");
            }
            catch (Exception ex)
            {
                if (!cancellation.IsCancellationRequested) Toast("无法复制：" + ex.Message);
            }
            finally
            {
                if (copyCancellation == request) copyCancellation = null;
                request.Dispose();
            }
        }
        private async void RevealFirstExisting(string[] candidates)
        {
            string path = await Task.Run(() => candidates.FirstOrDefault(p => File.Exists(p) || Directory.Exists(p)));
            if (path == null) { Toast("原文件已不存在"); RefreshDetails(); return; }
            RevealFile(path);
        }
        private async void RevealFile(string path)
        {
            bool exists;
            try { exists = await Task.Run(() => File.Exists(path) || Directory.Exists(path)); } catch { exists = false; }
            if (!exists) { Toast("原文件已不存在"); RefreshDetails(); return; }
            try { Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true }); }
            catch (Exception ex) { Toast("无法打开所在位置：" + ex.Message); }
        }
        private void OpenLink()
        {
            if (Selected == null) return;
            var links = LinkText.Extract(Selected.Text);
            if (links.Length == 0) return;
            if (links.Length == 1) { LaunchLink(links[0]); return; }
            if (linkPicker != null) linkPicker.IsOpen = false;
            linkPicker = new ContextMenu { PlacementTarget = Get<Button>("OpenLinkButton"), Placement = PlacementMode.Top, MaxHeight = 360 };
            foreach (string link in links)
            {
                string target = link;
                var item = new MenuItem { Header = new TextBlock { Text = link, MaxWidth = 480, TextTrimming = TextTrimming.CharacterEllipsis }, ToolTip = link };
                item.Click += delegate { LaunchLink(target); }; linkPicker.Items.Add(item);
            }
            linkPicker.IsOpen = true;
        }
        private void LaunchLink(string target)
        {
            try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
            catch (Exception ex) { Toast("无法打开链接：" + ex.Message); }
        }
        private void OnKey(object sender, KeyEventArgs e)
        {
            if (notebookFeatureMenu != null && notebookFeatureMenu.IsOpen) return;
            if (e.Key == Key.Escape && notebookSelectionPopup != null && notebookSelectionPopup.IsOpen)
            { notebookSelectionSuppressed = true; HideNotebookSelectionTools(); e.Handled = true; return; }

            if (notebookMenu.IsOpen) return;
            if (notebookTabMenu.IsOpen) return;
            if (notebookActive)
            {
                if (notebookDragActive) return;
                // A checklist row being edited handles its own keys: Esc cancels the edit instead of hiding the window.
                if (NotebookEditor.ChecklistItemFrom(Keyboard.FocusedElement) != null) return;
                if (HandleNotebookFontKey(e.Key, Keyboard.Modifiers)) { e.Handled = true; return; }
                if (HandleNotebookSearchKey(e.Key, Keyboard.Modifiers)) { e.Handled = true; return; }
                if (e.Key == Key.Escape) { Hide(); e.Handled = true; }
                else if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control) { saveTimer.Stop(); SaveNow(); e.Handled = true; }
                else if ((e.Key == Key.N || e.Key == Key.T) && Keyboard.Modifiers == ModifierKeys.Control) { NewNotebook(); e.Handled = true; }
                else if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) { ExpandNotebookSearch(); Get<TextBox>("NotebookSearch").SelectAll(); e.Handled = true; }
                else if (e.Key == Key.F2 && Keyboard.Modifiers == ModifierKeys.None) { RenameNotebook(); e.Handled = true; }
                else if (e.Key == Key.Tab && (Keyboard.Modifiers == ModifierKeys.Control || Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))) { CycleNotebook((Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? -1 : 1); e.Handled = true; }
                return;
            }
            if (entryContextMenu.IsOpen) return;
            if (Keyboard.Modifiers == ModifierKeys.None && !(Keyboard.FocusedElement is TextBoxBase) && SelectHistoryType(e.Key))
            {
                e.Handled = true;
                return;
            }
            if (list.IsKeyboardFocusWithin && (e.Key == Key.Apps || e.Key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift))
            {
                OpenEntryContextMenu(Selected, true); e.Handled = true; return;
            }
            if (e.Key == Key.Escape) { Hide(); e.Handled = true; }
            else if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) { search.Focus(); search.SelectAll(); e.Handled = true; }
            else if (e.Key == Key.Enter && Selected != null) { CopySelected(true); e.Handled = true; }
            else if (e.Key == Key.Delete && !(Keyboard.FocusedElement is TextBox)) { DeleteSelected(); e.Handled = true; }
            else if (e.Key == Key.Space && Keyboard.Modifiers == ModifierKeys.None && !(Keyboard.FocusedElement is TextBoxBase))
            {
                e.Handled = PreviewImageAtPointer(list.InputHitTest(Mouse.GetPosition(list)) as DependencyObject);
            }
        }
        private bool PreviewImageAtPointer(DependencyObject pointerSource)
        {
            if ((string)list.Tag == "Gallery") RefreshGallerySelection(pointerSource);
            // A hovered row takes precedence over the click/keyboard selection, including non-image rows.
            var item = pointerSource == null ? null : ItemsControl.ContainerFromElement(list, pointerSource) as ListBoxItem;
            var entry = item == null ? null : item.Content as ClipEntry;
            if (entry == null || !list.Items.Contains(entry)) entry = Selected;
            if (entry == null || entry.Category != "Image") return false;
            list.SelectedItem = entry;
            EndImageHover(); PreviewImage(); return true;
        }
        private bool SelectHistoryType(Key key)
        {
            int index = key >= Key.NumPad1 && key <= Key.NumPad9 ? key - Key.NumPad1 : key - Key.D1;
            if (index < 0 || index >= typeTabs.Length) return false;
            typeTabs[index].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            return true;
        }

        private void Show()
        {
            windowPlacement.RestoreFromMinimized();
            window.Show();
            window.Activate();
            if (list.SelectedItem == null && list.Items.Count > 0) list.SelectedIndex = 0;
            FocusCurrentWorkspace();
        }
        private void Hide()
        {
            windowPlacement.Save();
            // This UI process ends; the next window loads history in copy-time order.
            if (agentUi) { Exit(false); return; }
            if (!preview && !tray.Visible) window.WindowState = WindowState.Minimized; else window.Hide();
            if (ReleaseListPositions()) view.Refresh();
        }
        private void Toast(string text) { Get<TextBlock>("ToastText").Text = text; Get<Border>("ToastBorder").Visibility = Visibility.Visible; toastTimer.Stop(); toastTimer.Start(); }
        private async void Exit(bool stopAgent = true)
        {
            if (exitRequested) return;
            windowPlacement.Save();
            EndImageHover();
            exitRequested = true; captureTimer.Stop(); saveTimer.Stop();
            if (copyCancellation != null) copyCancellation.Cancel();
            if (recording) Native.RemoveClipboardFormatListener(hwnd);
            Native.UnregisterHotKey(hwnd, Native.HotkeyId);
            // Allow the single in-flight encoder to finish and discard its pending result.
            while (captureBusy) await Task.Delay(30);
            while (draining) await Task.Delay(30);
            firstFrame.TrySetResult(true); await historyLoadTask;
            SaveNow(); await saveTail;
            if (LastSaveError != null)
            {
                if (!ShowNotice(window, "历史保存失败：" + LastSaveError + "\n\n仍然退出？未保存的记录会丢失。", "保存失败", true, "仍然退出"))
                {
                    exitRequested = false;
                    if (!preview && !agentUi) { recording = Native.AddClipboardFormatListener(hwnd); Native.RegisterHotKey(hwnd, Native.HotkeyId, hotkey.Modifiers | 0x4000, hotkey.Key); }
                    Show(); return;
                }
            }
            quitting = true; tray.Visible = false; tray.Dispose();
            if (agentUi) { AgentBridge.Command(AgentBridge.Detach, IntPtr.Zero, IntPtr.Zero); if (stopAgent) AgentBridge.Notify(AgentBridge.Stop); }
            if (source != null) source.RemoveHook(Hook);
            app.Shutdown(exitCode);
        }
        internal void SetPreviousWindow(IntPtr previous) { previousWindow = previous; }
        private string MergeStartupStages(List<ClipEntry> history, List<string> accepted)
        {
            string notice = null;
            try
            {
                foreach (var path in StageProcessor.Files(Store.Root))
                {
                    try
                    {
                        StageProcessor.Accept(history, ClipboardService.Materialize(StageProcessor.Read(path)));
                        accepted.Add(path);
                    }
                    catch (InvalidDataException ex)
                    {
                        File.Move(path, path + ".rejected");
                        notice = "已跳过无效记录：" + ex.Message;
                    }
                }
            }
            catch (Exception ex) { notice = "读取新记录失败：" + ex.Message; }
            if (accepted.Count > 0)
            {
                var images = history.Where(e => e.Kind == "Image").ToArray();
                Store.Trim(history, state.MaxItems, state.MaxMegabytes);
                var retained = new HashSet<ClipEntry>(history);
                foreach (var image in images)
                    if (!retained.Contains(image)) ReleasePendingImages(image);
            }
            return notice;
        }
        private async void DrainStages()
        {
            if (draining || exitRequested || loadingHistory || historyLoadFailed) return; draining = true;
            try
            {
                while (!exitRequested)
                {
                    var path = StageProcessor.Files(Store.Root).FirstOrDefault(p => !claimedStages.Contains(p));
                    if (path == null) break;
                    claimedStages.Add(path);
                    ClipEntry fresh = null;
                    try { fresh = await Task.Run(() => ClipboardService.Materialize(StageProcessor.Read(path))); }
                    catch (InvalidDataException ex) { File.Move(path, path + ".rejected"); Toast("已跳过无效记录：" + ex.Message); continue; }
                    var values = entries.ToList(); StageProcessor.Accept(values, fresh);
                    var retained = values[0];
                    if (entries.Contains(retained)) entries.Remove(retained);
                    retained.ReleaseListPosition(); retained.Refresh(); entries.Insert(0, retained);
                    processedStages.Add(path); TrimEntries(); RefreshUi(); QueueSave();
                }
            }
            catch (Exception ex) { Toast("读取新记录失败：" + ex.Message); }
            finally { draining = false; }
        }
        private bool ApplyHotkey(uint modifiers, uint key)
        {
            if (!HotkeySettings.Valid(modifiers, key)) return false;
            uint oldModifiers = hotkey.Modifiers, oldKey = hotkey.Key;
            bool registered;
            if (agentUi) registered = AgentBridge.TryHotkey(modifiers, key);
            else if (preview) registered = true;
            else
            {
                Native.UnregisterHotKey(hwnd, Native.HotkeyId);
                registered = Native.RegisterHotKey(hwnd, Native.HotkeyId, modifiers | 0x4000, key);
                if (!registered) Native.RegisterHotKey(hwnd, Native.HotkeyId, oldModifiers | 0x4000, oldKey);
            }
            if (!registered) return false;
            try { hotkey.Modifiers = modifiers; hotkey.Key = key; hotkey.Save(Store.Root); }
            catch
            {
                hotkey.Modifiers = oldModifiers; hotkey.Key = oldKey;
                if (agentUi) AgentBridge.TryHotkey(oldModifiers, oldKey);
                else if (!preview) { Native.UnregisterHotKey(hwnd, Native.HotkeyId); Native.RegisterHotKey(hwnd, Native.HotkeyId, oldModifiers | 0x4000, oldKey); }
                throw;
            }
            hotkeyRegistered = true; return true;
        }
    }
}
