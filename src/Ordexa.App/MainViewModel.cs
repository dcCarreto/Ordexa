using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Data;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ordexa.Core;

namespace Ordexa.App;

public sealed partial class MainViewModel : ObservableObject
{
    private const int MaxHistory = 100;
    // More list changes than this at once are applied by rebuilding the list: one refresh of the view instead of one per file.
    private const int BulkChanges = 500;

    private readonly SafetyFilter _filter = SafetyFilter.CreateDefault();
    private readonly AppSettings _settings = JsonStore.Load<AppSettings>(AppPaths.Settings);
    private readonly List<FileSystemWatcher> _watchers = [];
    private readonly DispatcherTimer _rescanTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    // File changes reported by Windows are collected and applied together a moment later (a download fires many).
    private readonly DispatcherTimer _changesTimer = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private readonly HashSet<string> _pendingChanges = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _scanCts;
    private CancellationTokenSource? _operationCts;
    private bool _statusPending;
    // Duplicates are looked for only while that filter is on; hashes are kept so a later look only reads new or changed files.
    private readonly ConcurrentDictionary<FileItem, string> _hashes = new();
    private List<List<FileItem>> _duplicateGroups = [];
    private HashSet<string> _duplicatePaths = new(StringComparer.OrdinalIgnoreCase);
    private int _filesVersion, _duplicatesVersion = -1;
    private bool _checkingDuplicates;

    public MainViewModel()
    {
        var topLevelOnly = (_settings.TopLevelOnly ?? []).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        ScanFolders = new(UsablePaths(_settings.ScanFolders).Select(p => new ScanFolderItem(p, !topLevelOnly.Contains(p))));
        Destinations = new(UsablePaths(_settings.Destinations).Select(p => new DestinationItem(p)));
        History = new(JsonStore.Load<List<OperationBatch?>>(AppPaths.History).Where(b => b?.IsWellFormed() == true).Take(MaxHistory)!);
        Categories = [new(null), .. Enum.GetValues<FileCategory>().OrderBy(c => c == FileCategory.Other).Select(c => new CategoryFilter(c))];
        Cleanups = [new(Cleanup.Duplicates), new(Cleanup.Large), new(Cleanup.Old)];
        Rules = new((_settings.Rules ?? []).OfType<SortingRule>().Where(r => r.IsUsable()));
        SelectedCategory = Categories[0];
        SearchText = "";
        StatusText = "";
        SelectedFiles = [];
        ProgressMaximum = 1;
        Files = [];
        FilesView = CreateView(Files);
        ScanFolders.CollectionChanged += (_, _) => OnPropertyChanged(nameof(ShowWelcome));
        _rescanTimer.Tick += async (_, _) =>
        {
            _rescanTimer.Stop();
            await RefreshAsync();
        };
        _changesTimer.Tick += async (_, _) => await ApplyPendingChangesAsync();
    }

    // settings.json can be edited by hand: drop nulls, relative or malformed paths, protected locations and duplicates.
    private IEnumerable<string> UsablePaths(IEnumerable<string?>? paths) =>
        (paths ?? []).OfType<string>()
            .Where(p => Path.IsPathFullyQualified(p) && p.IndexOfAny(Path.GetInvalidPathChars()) < 0 && !_filter.IsProtectedLocation(p))
            .Distinct(StringComparer.OrdinalIgnoreCase);

    /// <summary>Raised before files are touched so the view can close previews that hold them open.</summary>
    public event Action? ReleaseFilesRequested;

    /// <summary>Raised when Windows reports files that were not listed before (a download, a copy from elsewhere).</summary>
    public event Action<IReadOnlyList<FileItem>>? FilesArrived;

    /// <summary>Raised after the list was rebuilt: the view selects these paths again.</summary>
    public event Action<IReadOnlySet<string>>? RestoreSelectionRequested;

    public ObservableCollection<ScanFolderItem> ScanFolders { get; }
    public ObservableCollection<DestinationItem> Destinations { get; }
    public ObservableCollection<OperationBatch> History { get; }
    public IReadOnlyList<CategoryFilter> Categories { get; }
    public IReadOnlyList<CleanupFilter> Cleanups { get; }
    public ObservableCollection<SortingRule> Rules { get; }

    /// <summary>Saved with <see cref="SaveSettings"/>; the window keeps its size and sort order here.</summary>
    public AppSettings Settings => _settings;

    [ObservableProperty]
    public partial ObservableCollection<FileItem> Files { get; private set; }

    [ObservableProperty]
    public partial ICollectionView FilesView { get; private set; }

    [ObservableProperty]
    public partial CategoryFilter SelectedCategory { get; set; }

    [ObservableProperty]
    public partial string SearchText { get; set; }

    /// <summary>Duplicates, large or old files (null = all); combines with the category and the search.</summary>
    [ObservableProperty]
    public partial CleanupFilter? SelectedCleanup { get; set; }

    public bool ShowDuplicateActions => SelectedCleanup?.Kind == Cleanup.Duplicates;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MoveToCommand), nameof(CopyToCommand), nameof(MoveToFolderCommand), nameof(CopyToFolderCommand),
        nameof(RenameCommand), nameof(BatchRenameCommand), nameof(DeleteCommand), nameof(DeletePermanentlyCommand),
        nameof(OpenCommand), nameof(ShowInExplorerCommand), nameof(SortByDateCommand))]
    public partial IReadOnlyList<FileItem> SelectedFiles { get; set; }

    [ObservableProperty]
    public partial bool IsScanning { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UndoCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial double ProgressValue { get; set; }

    [ObservableProperty]
    public partial int ProgressMaximum { get; set; }

    [ObservableProperty]
    public partial string StatusText { get; set; }

    public bool ShowWelcome => ScanFolders.Count == 0;

    public IReadOnlyList<SuggestedFolder> SuggestedFolders { get; } = AppPaths.SuggestedFolders();

    private bool HasSelection => SelectedFiles.Count > 0 && !IsBusy;

    // What the list shows: the picked folders, minus the destinations (files there are already organized).
    private ScanScope Scope => new(
        [.. ScanFolders.Select(f => f.Path)],
        [.. ScanFolders.Where(f => !f.IncludeSubfolders).Select(f => f.Path)],
        [.. Destinations.Select(d => d.Path)]);

    partial void OnSearchTextChanged(string value)
    {
        FilesView?.Refresh();
        UpdateStatus();
    }

    partial void OnSelectedCategoryChanged(CategoryFilter value) => FilesView?.Refresh();

    partial void OnSelectedCleanupChanged(CleanupFilter? value)
    {
        OnPropertyChanged(nameof(ShowDuplicateActions));
        if (value?.Kind == Cleanup.Duplicates)
        {
            // Copies have the same size: biggest first puts each group together, the ones that free most space on top.
            FilesView.SortDescriptions.Clear();
            FilesView.SortDescriptions.Add(new SortDescription(nameof(FileItem.Size), ListSortDirection.Descending));
            FilesView.SortDescriptions.Add(new SortDescription(nameof(FileItem.FullPath), ListSortDirection.Ascending));
        }
        FilesView.Refresh();
        UpdateStatus();
    }
    partial void OnSelectedFilesChanged(IReadOnlyList<FileItem> value) => UpdateStatus();
    partial void OnIsBusyChanged(bool value) => NotifySelectionCommands();

    // ---------- Scanning ----------

    [RelayCommand]
    public async Task RefreshAsync()
    {
        _scanCts?.Cancel();
        var cts = _scanCts = new CancellationTokenSource();
        var scope = Scope;
        IsScanning = true;
        StatusText = L.Get("Status_Scanning");
        foreach (var d in Destinations)
            d.RefreshExists();

        try
        {
            var items = await Task.Run(() => FileScanner.Scan(scope, _filter, cts.Token).ToList(), cts.Token);
            if (Files.Count == 0)
                ReplaceFiles(items);
            else
                ApplyChanges(Differences(items)); // a rescan keeps the selection and scroll position of files that are still there
        }
        catch (OperationCanceledException)
        {
            return;
        }
        finally
        {
            if (_scanCts == cts)
                IsScanning = false;
        }
        RestartWatchers();
        UpdateStatus();
    }

    // What changed between the current list and a fresh scan (null = gone).
    private Dictionary<string, FileItem?> Differences(List<FileItem> fresh)
    {
        var current = new Dictionary<string, FileItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in Files)
            current.TryAdd(f.FullPath, f);
        var changes = new Dictionary<string, FileItem?>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in fresh)
        {
            if (!current.Remove(item.FullPath, out var old) || old != item)
                changes[item.FullPath] = item;
        }
        foreach (var gone in current.Keys)
            changes[gone] = null;
        return changes;
    }

    /// <summary>Adds, replaces (new size or date) and removes files by path; null removes.</summary>
    private void ApplyChanges(Dictionary<string, FileItem?> changes)
    {
        if (changes.Count == 0)
            return;
        _filesVersion++;
        if (changes.Count > BulkChanges)
        {
            var listed = Files.Select(f => f.FullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var real = changes.Count(c => c.Value is not null || listed.Contains(c.Key));
            if (real > BulkChanges)
            {
                ReplaceFiles([.. Files.Where(f => !changes.ContainsKey(f.FullPath)), .. changes.Values.OfType<FileItem>()]);
                return;
            }
        }

        for (var i = Files.Count - 1; i >= 0; i--)
        {
            if (!changes.Remove(Files[i].FullPath, out var item))
                continue;
            if (item is null)
                Files.RemoveAt(i);
            else if (item != Files[i])
                Files[i] = item;
        }
        foreach (var item in changes.Values.OfType<FileItem>())
            Files.Add(item);
    }

    private void ReplaceFiles(List<FileItem> items)
    {
        var selected = SelectedFiles.Select(f => f.FullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var sort = FilesView.SortDescriptions.ToList();
        _filesVersion++;
        Files = new ObservableCollection<FileItem>(items);
        FilesView = CreateView(Files);
        foreach (var s in sort)
            FilesView.SortDescriptions.Add(s);
        if (selected.Count > 0)
            RestoreSelectionRequested?.Invoke(selected);
        UpdateStatus();
    }

    /// <summary>Checks the given paths again (after an operation): listed, updated or removed.</summary>
    private async Task RefreshPathsAsync(IEnumerable<string?> paths)
    {
        var list = paths.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var scope = Scope;
        ApplyChanges(await Task.Run(() => FileScanner.TryGetItems(list, scope, _filter)));
    }

    private ICollectionView CreateView(ObservableCollection<FileItem> files)
    {
        var view = new ListCollectionView(files)
        {
            Filter = o => o is FileItem f && MatchesCategory(f) && MatchesSearch(f) && MatchesCleanup(f),
        };
        ((System.Collections.Specialized.INotifyCollectionChanged)view).CollectionChanged += (_, _) => UpdateStatus();
        return view;
    }

    private bool MatchesSearch(FileItem f) => SearchText.Length == 0 || f.Name.Contains(SearchText, StringComparison.OrdinalIgnoreCase);

    private bool MatchesCategory(FileItem f) => SelectedCategory?.Value is null || f.Category == SelectedCategory.Value;

    private bool MatchesCleanup(FileItem f) => MatchesCleanup(f, SelectedCleanup?.Kind);

    private bool MatchesCleanup(FileItem f, Cleanup? kind) => kind switch
    {
        null => true,
        Cleanup.Duplicates => _duplicatePaths.Contains(f.FullPath),
        Cleanup.Large => f.Size >= CleanupFilter.LargeBytes,
        _ => f.LastModified < DateTime.Now.AddDays(-CleanupFilter.OldDays),
    };

    // Coalesced: a batch of 1,000 list changes recounts once, not 1,000 times.
    private void UpdateStatus()
    {
        if (_statusPending || Application.Current is null)
            return;
        _statusPending = true;
        Application.Current.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _statusPending = false;
            if (SelectedCleanup?.Kind == Cleanup.Duplicates && _duplicatesVersion != _filesVersion && !_checkingDuplicates && !IsScanning)
                _ = FindDuplicatesAsync(); // the list changed since the last look
            if (IsScanning || _checkingDuplicates)
                return;
            var shown = FilesView.Cast<object>().Count();
            StatusText = SelectedFiles.Count == 0
                ? L.Format("Status_Files", shown)
                : L.Format("Status_FilesSelected", shown, SelectedFiles.Count, L.Size(SelectedFiles.Sum(f => f.Size)));

            var counts = Files.Where(f => MatchesSearch(f) && MatchesCleanup(f)).GroupBy(f => f.Category).ToDictionary(g => g.Key, g => g.Count());
            foreach (var c in Categories)
                c.Count = c.Value is { } category ? counts.GetValueOrDefault(category) : counts.Values.Sum();
            var candidates = Files.Where(f => MatchesSearch(f) && MatchesCategory(f)).ToList();
            foreach (var c in Cleanups)
                c.Count = c.Kind == Cleanup.Duplicates && _duplicatesVersion < 0 ? null : candidates.Count(f => MatchesCleanup(f, c.Kind));
        });
    }

    // ---------- Clean up ----------

    private async Task FindDuplicatesAsync()
    {
        var version = _filesVersion;
        var files = Files.ToList();
        _checkingDuplicates = true;
        StatusText = L.Get("Status_FindingDuplicates");
        try
        {
            _duplicateGroups = await Task.Run(() => Duplicates.Find(files, _hashes));
            _duplicatePaths = _duplicateGroups.SelectMany(g => g).Select(f => f.FullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
            _duplicatesVersion = version;
        }
        finally
        {
            _checkingDuplicates = false;
        }
        FilesView.Refresh();
        UpdateStatus();
    }

    /// <summary>Selects every copy except the one to keep (the oldest) in each group of identical files shown.</summary>
    [RelayCommand]
    private void SelectExtraCopies()
    {
        var shown = FilesView.Cast<FileItem>().Select(f => f.FullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var extra = _duplicateGroups
            .SelectMany(group => group.Where(f => f != Duplicates.Keeper(group) && shown.Contains(f.FullPath)))
            .Select(f => f.FullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (extra.Count > 0)
            RestoreSelectionRequested?.Invoke(extra);
    }

    // ---------- Rules ----------

    [RelayCommand]
    private void AddRule()
    {
        if (Destinations.Count == 0)
        {
            Dialogs.Info(L.Get("Rules_NeedDestination"));
            return;
        }
        var dialog = new RuleDialog([.. ScanFolders.Select(f => f.Path)], [.. Destinations.Select(d => d.Path)]) { Owner = Application.Current.MainWindow };
        if (dialog.ShowDialog() != true || dialog.Rule is not { } rule)
            return;
        Rules.Add(rule);
        SaveSettings();
    }

    [RelayCommand]
    private void RemoveRule(SortingRule rule)
    {
        Rules.Remove(rule);
        SaveSettings();
    }

    /// <summary>Moves every listed file a rule matches, after showing what will go where. One history entry, one undo.</summary>
    [RelayCommand]
    private async Task ApplyRulesAsync()
    {
        if (IsBusy)
            return;
        var plan = SortingRule.Plan(Rules, Files);
        var files = plan.SelectMany(p => p.Files).ToList();
        if (files.Count == 0)
        {
            Dialogs.Info(L.Get("Rules_NothingToDo"));
            return;
        }
        if (plan.Select(p => p.Folder).FirstOrDefault(_filter.IsProtectedLocation) is { } bad)
        {
            Dialogs.Error(L.Get("Error_ProtectedDestination") + "\n" + bad);
            return;
        }
        var lines = plan.Select(p => L.Format("Rules_PlanLine", p.Files.Count, FolderName(p.Folder)));
        if (!Dialogs.Confirm(L.Format("Confirm_ApplyRules", files.Count) + "\n\n" + string.Join("\n", lines)) || !ConfirmProgramFiles(files))
            return;

        IReadOnlyList<(string, IReadOnlyList<string>)> groups = [.. plan.Select(p => (p.Folder, (IReadOnlyList<string>)[.. p.Files.Select(f => f.FullPath)]))];
        var onConflict = AskOnConflict();
        await RunAsync(L.Format("History_Rules", files.Count), files,
            (_, progress, ct) => FileOperations.TransferMany(groups, copy: false, onConflict, progress, ct));
        foreach (var d in Destinations)
            d.RefreshExists();
    }

    // ---------- Sort by date ----------

    /// <summary>Moves the selected files into Year\Month folders under a folder the user picks (photos by the date they were taken).</summary>
    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task SortByDateAsync()
    {
        var files = SelectedFiles;
        if (Dialogs.PickFolders(multiple: false, Destinations.FirstOrDefault()?.Path) is not [var root])
            return;
        if (_filter.IsProtectedLocation(root))
        {
            Dialogs.Error(L.Get("Error_ProtectedDestination"));
            return;
        }
        if (!ConfirmProgramFiles(files))
            return;

        var onConflict = AskOnConflict();
        await RunAsync(L.Format("History_SortByDate", files.Count, FolderName(root)), files, (_, progress, ct) =>
        {
            // Reading photo dates takes a moment for many files: done here, while the window shows "Working…".
            IReadOnlyList<(string, IReadOnlyList<string>)> groups = [.. files
                .GroupBy(f => PhotoDate.Folder(root, PhotoDate.Of(f)), StringComparer.OrdinalIgnoreCase)
                .Select(g => (g.Key, (IReadOnlyList<string>)[.. g.Select(f => f.FullPath)]))];
            return FileOperations.TransferMany(groups, copy: false, onConflict, progress, ct);
        });
    }

    private static string FolderName(string path) => Path.GetFileName(path.TrimEnd('\\')) is { Length: > 0 } name ? name : path;

    // Asks once per name taken; "do this for all" answers the rest of the operation.
    private static Func<string, ConflictChoice> AskOnConflict()
    {
        ConflictChoice? forAll = null;
        return target => forAll ?? Application.Current.Dispatcher.Invoke(() =>
        {
            var (choice, applyToAll) = ConflictDialog.Ask(target);
            if (applyToAll)
                forAll = choice;
            return choice;
        });
    }

    // ---------- Live updates ----------

    private void RestartWatchers()
    {
        foreach (var w in _watchers)
            w.Dispose();
        _watchers.Clear();

        // One recursive watcher per top folder: a second one inside it adds nothing and its open handle
        // would stop the user from renaming or moving the parent folder in Explorer.
        var folders = ScanFolders.Select(f => f.Path).Where(Directory.Exists).Select(f => f.TrimEnd('\\') + "\\").ToList();
        foreach (var folder in folders.Where(f => !folders.Any(other => other != f && f.StartsWith(other, StringComparison.OrdinalIgnoreCase))))
        {
            var watcher = new FileSystemWatcher(folder)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
                InternalBufferSize = 64 * 1024,
            };
            watcher.Created += (_, e) => OnUi(() => QueueChange(e.FullPath));
            watcher.Changed += (_, e) => OnUi(() => QueueChange(e.FullPath));
            watcher.Deleted += (_, e) => OnUi(() => QueueChange(e.FullPath));
            watcher.Renamed += (_, e) => OnUi(() =>
            {
                QueueChange(e.OldFullPath);
                QueueChange(e.FullPath);
            });
            watcher.Error += (_, _) => OnUi(_rescanTimer.Start); // buffer overflow: too many changes, rescan
            watcher.EnableRaisingEvents = true;
            _watchers.Add(watcher);
        }
    }

    private static void OnUi(Action action) => Application.Current?.Dispatcher.BeginInvoke(action);

    private void QueueChange(string path)
    {
        _pendingChanges.Add(path);
        if (!_changesTimer.IsEnabled)
            _changesTimer.Start();
    }

    private async Task ApplyPendingChangesAsync()
    {
        _changesTimer.Stop();
        var paths = _pendingChanges.ToList();
        _pendingChanges.Clear();
        var scope = Scope;
        var listed = Files.Select(f => f.FullPath).ToList();

        var (changes, folderAppeared) = await Task.Run(() =>
        {
            // shortcut: a new or renamed folder triggers a debounced full rescan; per-folder scanning would be faster on huge trees.
            var folderAppeared = paths.Any(Directory.Exists);
            var changes = FileScanner.TryGetItems(paths.Where(p => !Directory.Exists(p)), scope, _filter);
            // A deleted or renamed folder takes its files along: drop every listed file under a path that is gone.
            var gone = changes.Where(c => c.Value is null && !File.Exists(c.Key)).Select(c => c.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (gone.Count > 0)
            {
                foreach (var path in listed)
                {
                    for (var dir = Path.GetDirectoryName(path); dir is not null; dir = Path.GetDirectoryName(dir))
                    {
                        if (gone.Contains(dir))
                        {
                            changes[path] = null;
                            break;
                        }
                    }
                }
            }
            return (changes, folderAppeared);
        });

        if (folderAppeared)
        {
            _rescanTimer.Stop();
            _rescanTimer.Start();
        }
        var known = listed.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var arrived = changes.Values.OfType<FileItem>().Where(f => !known.Contains(f.FullPath)).ToList();
        ApplyChanges(changes);
        if (arrived.Count > 0)
            FilesArrived?.Invoke(arrived);
    }

    // ---------- Scan folders ----------

    [RelayCommand]
    private Task AddScanFolderAsync() => AddScanFoldersAsync(Dialogs.PickFolders(multiple: true));

    [RelayCommand]
    private Task AddSuggestedFolderAsync(string path) => AddScanFoldersAsync([path]);

    private async Task AddScanFoldersAsync(IEnumerable<string> folders)
    {
        var changed = false;
        foreach (var folder in folders)
        {
            if (_filter.IsProtectedLocation(folder))
            {
                Dialogs.Error(L.Format("Error_ProtectedFolder", folder));
                continue;
            }
            if (!Directory.Exists(folder) || ScanFolders.Any(f => string.Equals(f.Path, folder, StringComparison.OrdinalIgnoreCase)))
                continue;
            ScanFolders.Add(new ScanFolderItem(folder));
            changed = true;
        }
        if (changed)
        {
            SaveSettings();
            await RefreshAsync();
        }
    }

    [RelayCommand]
    private async Task RemoveScanFolderAsync(ScanFolderItem folder)
    {
        ScanFolders.Remove(folder);
        SaveSettings();
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task ToggleSubfoldersAsync(ScanFolderItem folder)
    {
        folder.IncludeSubfolders = !folder.IncludeSubfolders;
        SaveSettings();
        await RefreshAsync();
    }

    // ---------- Destinations ----------

    [RelayCommand]
    private async Task AddDestinationAsync()
    {
        var dialog = new DestinationDialog(ValidateDestinationPath) { Owner = Application.Current.MainWindow };
        if (dialog.ShowDialog() != true)
            return;
        try
        {
            Directory.CreateDirectory(dialog.FullPath);
            Destinations.Add(new DestinationItem(dialog.FullPath));
            SaveSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Dialogs.Error(ex.Message);
            return;
        }
        await RefreshAsync(); // a destination inside a scanned folder leaves the list
    }

    private string? ValidateDestinationPath(string path)
    {
        if (_filter.IsProtectedLocation(path))
            return L.Get("Error_ProtectedDestination");
        if (Destinations.Any(d => string.Equals(d.Path.TrimEnd('\\'), path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)))
            return L.Get("Error_DestinationExists");
        return null;
    }

    [RelayCommand]
    private async Task RenameDestinationAsync(DestinationItem destination)
    {
        var parent = Path.GetDirectoryName(destination.Path.TrimEnd('\\'));
        if (parent is null)
            return;
        var name = Dialogs.Prompt(L.Get("Destination_RenameTitle"), L.Get("Destination_Name"), destination.Name, n =>
            BatchRenamer.Validate(n)
            ?? (Directory.Exists(Path.Combine(parent, n)) && !n.Equals(destination.Name, StringComparison.OrdinalIgnoreCase) ? L.Get("Error_FolderExists") : null));
        if (name is null || name == destination.Name)
            return;

        var oldPath = destination.Path;
        var newPath = Path.Combine(parent, name);
        try
        {
            ReleaseFilesRequested?.Invoke();
            if (destination.Exists)
            {
                Directory.Move(oldPath, newPath);
                // Files moved there earlier now live under the new name: undo must look for them there.
                for (var i = 0; i < History.Count; i++)
                    History[i] = History[i].WithFolderRenamed(oldPath, newPath);
                SaveHistory();
            }
            destination.Path = newPath;
            destination.RefreshExists();
            SaveSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Dialogs.Error(ex.Message);
            return;
        }
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task RemoveDestinationAsync(DestinationItem destination)
    {
        if (!Dialogs.Confirm(L.Format("Confirm_RemoveDestination", destination.Name)))
            return;
        Destinations.Remove(destination);
        SaveSettings();
        await RefreshAsync(); // its files show again if it sits inside a scanned folder
    }

    [RelayCommand]
    private void RecreateDestination(DestinationItem destination)
    {
        try
        {
            Directory.CreateDirectory(destination.Path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Dialogs.Error(ex.Message);
        }
        destination.RefreshExists();
    }

    [RelayCommand]
    private void OpenFolder(string path)
    {
        if (Directory.Exists(path))
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
    }

    // ---------- File operations ----------

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task MoveToAsync(DestinationItem destination) => TransferAsync(SelectedFiles, destination.Path, copy: false);

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task CopyToAsync(DestinationItem destination) => TransferAsync(SelectedFiles, destination.Path, copy: true);

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task MoveToFolderAsync() => PickAndTransferAsync(copy: false);

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task CopyToFolderAsync() => PickAndTransferAsync(copy: true);

    private Task PickAndTransferAsync(bool copy) =>
        Dialogs.PickFolders(multiple: false) is [var folder] ? TransferAsync(SelectedFiles, folder, copy) : Task.CompletedTask;

    /// <summary>Moves/copies files (also used by drag and drop onto a destination).</summary>
    public async Task TransferAsync(IReadOnlyList<FileItem> files, string folder, bool copy)
    {
        if (files.Count == 0 || IsBusy)
            return;
        if (_filter.IsProtectedLocation(folder))
        {
            Dialogs.Error(L.Get("Error_ProtectedDestination"));
            return;
        }
        if (!Directory.Exists(folder) && !Dialogs.Confirm(L.Format("Confirm_CreateFolder", folder)))
            return;
        if (!copy && !ConfirmProgramFiles(files))
            return;

        var onConflict = AskOnConflict();
        await RunAsync(L.Format(copy ? "History_Copy" : "History_Move", files.Count, FolderName(folder)), files,
            (paths, progress, ct) => FileOperations.Transfer(paths, folder, copy, onConflict, progress, ct));
        foreach (var d in Destinations)
            d.RefreshExists();
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task RenameAsync()
    {
        if (SelectedFiles.Count > 1)
        {
            await BatchRenameAsync();
            return;
        }

        var file = SelectedFiles[0];
        var name = Dialogs.Prompt(L.Get("Rename_Title"), L.Get("Rename_Label"), file.Name, n =>
            BatchRenamer.ValidateFileName(n)
            ?? (File.Exists(Path.Combine(file.Folder, n)) && !n.Equals(file.Name, StringComparison.OrdinalIgnoreCase) ? L.Get("Error_FileExists") : null),
            Path.GetFileNameWithoutExtension(file.Name).Length);
        if (name is null || name == file.Name || !ConfirmProgramFiles([file]))
            return;

        await RunAsync(L.Format("History_Rename", file.Name, name), [file], (_, _, _) => FileOperations.Rename([(file.FullPath, name)]));
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task BatchRenameAsync()
    {
        var files = SelectedFiles;
        var window = new BatchRenameWindow(files) { Owner = Application.Current.MainWindow };
        if (window.ShowDialog() != true || window.Renames.Count == 0 || !ConfirmProgramFiles(files))
            return;
        var renames = window.Renames;
        await RunAsync(L.Format("History_BatchRename", renames.Count), files, (_, _, _) => FileOperations.Rename(renames));
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task DeleteAsync()
    {
        var files = SelectedFiles;
        if (!Dialogs.Confirm(L.Format("Confirm_Recycle", files.Count)) || !ConfirmProgramFiles(files))
            return;
        await RunAsync(L.Format("History_Recycle", files.Count), files, FileOperations.Recycle);
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task DeletePermanentlyAsync()
    {
        var files = SelectedFiles;
        if (!Dialogs.Confirm(L.Format("Confirm_DeletePermanently", files.Count), warning: true) || !ConfirmProgramFiles(files))
            return;
        await RunAsync(L.Format("History_DeletePermanently", files.Count), files, FileOperations.DeletePermanently);
    }

    private bool CanUndo() => !IsBusy && History.Any(b => b.CanUndo);

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private async Task UndoAsync()
    {
        var batch = History.FirstOrDefault(b => b.CanUndo);
        if (batch is null)
            return;

        ReleaseFilesRequested?.Invoke();
        IsBusy = true;
        StatusText = L.Get("Status_Working");
        OperationResult result;
        try
        {
            result = await Task.Run(() => FileOperations.Undo(batch));
        }
        finally
        {
            IsBusy = false;
        }

        var index = History.IndexOf(batch);
        History.Remove(batch);
        await RefreshPathsAsync(batch.Operations.SelectMany(op => new[] { op.Source, op.Target })); // gone if undone, still listed if not
        UpdateStatus();

        // Part of it could not be reverted (name taken again, file open…): offer to keep that part for another try.
        var remaining = FileOperations.NotUndone(batch, result);
        if (result.Errors.Count > 0 && remaining.Count > 0)
        {
            if (Dialogs.Confirm(ErrorText(result) + "\n\n" + L.Get("Undo_KeepForRetry"), warning: true))
                History.Insert(Math.Min(index, History.Count), batch with { Operations = remaining });
        }
        else
        {
            ReportErrors(result);
        }
        SaveHistory();
        UndoCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void CancelOperation() => _operationCts?.Cancel();

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Open()
    {
        foreach (var file in SelectedFiles.Take(10))
            OpenFile(file.FullPath);
    }

    // Like a double click in Explorer: no app for the type → Windows asks which one; a declined UAC prompt is not an error.
    private static void OpenFile(string path)
    {
        const int NoAssociation = 1155, CancelledByUser = 1223;
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == NoAssociation)
        {
            try
            {
                Process.Start(new ProcessStartInfo("rundll32.exe", $"shell32.dll,OpenAs_RunDLL {path}") { UseShellExecute = false });
            }
            catch (Win32Exception again)
            {
                Dialogs.Error(again.Message);
            }
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode != CancelledByUser)
        {
            Dialogs.Error($"{Path.GetFileName(path)}: {ex.Message}");
        }
        catch (Win32Exception)
        {
        }
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void ShowInExplorer() =>
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{SelectedFiles[0].FullPath}\"") { UseShellExecute = true });

    [RelayCommand]
    private void About() =>
        Dialogs.Info(L.Format("About_Text", typeof(MainViewModel).Assembly.GetName().Version?.ToString(3) ?? "0.0.1"));

    private async Task RunAsync(string description, IReadOnlyList<FileItem> files,
        Func<IReadOnlyList<string>, IProgress<double>, CancellationToken, OperationResult> work)
    {
        ReleaseFilesRequested?.Invoke();
        var paths = files.Select(f => f.FullPath).ToList();
        _operationCts = new CancellationTokenSource();
        var ct = _operationCts.Token;
        var progress = new Progress<double>(v => ProgressValue = v);
        ProgressMaximum = Math.Max(1, paths.Count);
        ProgressValue = 0;
        IsBusy = true;
        StatusText = L.Get("Status_Working");

        OperationResult result;
        try
        {
            result = await Task.Run(() => work(paths, progress, ct));
        }
        finally
        {
            IsBusy = false;
        }

        // History first: it must not depend on the list update below.
        if (result.Done.Count > 0)
        {
            History.Insert(0, new OperationBatch(description, DateTime.Now, result.Done));
            while (History.Count > MaxHistory)
                History.RemoveAt(History.Count - 1);
            SaveHistory();
        }
        UndoCommand.NotifyCanExecuteChanged();
        await RefreshPathsAsync(result.Done.SelectMany(op => new[] { op.Source, op.Target }));
        UpdateStatus();
        ReportErrors(result);
    }

    /// <summary>Files inside program folders may be needed by other software: ask before changing them.</summary>
    private static bool ConfirmProgramFiles(IReadOnlyList<FileItem> files)
    {
        var count = files.Count(f => f.InProgramFolder);
        return count == 0 || Dialogs.Confirm(L.Format("Confirm_ProgramFiles", count), warning: true);
    }

    private static void ReportErrors(OperationResult result)
    {
        if (result.Errors.Count > 0)
            Dialogs.Error(ErrorText(result));
    }

    private static string ErrorText(OperationResult result)
    {
        var lines = result.Errors.Take(10).Select(e => $"• {Path.GetFileName(e.Path)}: {e.Message}");
        var more = result.Errors.Count > 10 ? "\n" + L.Format("Error_More", result.Errors.Count - 10) : "";
        return L.Format("Error_Operation", result.Errors.Count) + "\n\n" + string.Join("\n", lines) + more;
    }

    private void NotifySelectionCommands()
    {
        foreach (var command in new IRelayCommand[] { MoveToCommand, CopyToCommand, MoveToFolderCommand, CopyToFolderCommand, RenameCommand,
                     BatchRenameCommand, DeleteCommand, DeletePermanentlyCommand, OpenCommand, ShowInExplorerCommand, SortByDateCommand })
            command.NotifyCanExecuteChanged();
    }

    public void SaveSettings()
    {
        _settings.ScanFolders = [.. ScanFolders.Select(f => f.Path)];
        _settings.TopLevelOnly = [.. ScanFolders.Where(f => !f.IncludeSubfolders).Select(f => f.Path)];
        _settings.Destinations = [.. Destinations.Select(d => d.Path)];
        _settings.Rules = [.. Rules];
        Save(AppPaths.Settings, _settings);
    }

    private void SaveHistory() => Save(AppPaths.History, History.ToList());

    // A full disk or a file locked by another program must not interrupt the operation that triggered the save.
    private static void Save<T>(string path, T value)
    {
        try
        {
            JsonStore.Save(path, value);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Dialogs.Error(L.Format("Error_Save", ex.Message));
        }
    }
}
