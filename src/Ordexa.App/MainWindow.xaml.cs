using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Ordexa.Core;

namespace Ordexa.App;

public partial class MainWindow : Window
{
    private const string DragFormat = "Ordexa.Files";

    private readonly MainViewModel _vm = new();
    private Point _dragStart;
    private DataGridRow? _pendingSingleSelect;
    private readonly Tray _tray;
    private bool _exiting, _trayHintShown;
    // New files found while the window is hidden or minimized, told in one notice a moment later (a download brings many).
    private readonly List<FileItem> _arrived = [];
    private readonly DispatcherTimer _arrivedTimer = new() { Interval = TimeSpan.FromSeconds(10) };
    // A newer Ordexa, downloaded and checked: offered once the window is on screen (and again a day later after "No").
    private (Version Version, string Installer)? _update;
    private bool _updateOffered;
    // first look shortly after start (not during it), then once a day while Ordexa keeps running
    private readonly DispatcherTimer _updateTimer = new() { Interval = TimeSpan.FromSeconds(30) };

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _vm;
        _vm.ReleaseFilesRequested += Preview.Release;
        _vm.RestoreSelectionRequested += RestoreSelection;
        _vm.PropertyChanged += (_, e) =>
        {
            // a rebuilt list gets a new view: show the kept sort on the column header again (after the view model re-adds it)
            if (e.PropertyName == nameof(MainViewModel.FilesView))
                Dispatcher.BeginInvoke(ShowSortArrow);
        };
        RestorePlacement();
        RestoreSort();
        // Not on Loaded: started hidden at sign-in (--tray) the window never loads, and the folders must still be watched.
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(async () => await _vm.RefreshAsync()));
        // The theme's overflow button has no name for screen readers.
        Toolbar.Loaded += (_, _) =>
        {
            if (FindDescendant<System.Windows.Controls.Primitives.ButtonBase>(Toolbar, b => b.TemplatedParent == Toolbar) is { } more)
                System.Windows.Automation.AutomationProperties.SetName(more, L.Get("Action_More"));
        };
        _tray = new Tray(ShowFromTray, Exit, () => KeepRunningWhenClosed, keep =>
        {
            _vm.Settings.CloseToTray = keep;
            _vm.SaveSettings();
        });
        Closing += OnClosing;
        Closed += (_, _) =>
        {
            SavePlacement();
            _tray.Dispose();
        };
        _vm.FilesArrived += OnFilesArrived;
        _arrivedTimer.Tick += (_, _) => TellAboutArrivals();
        _updateTimer.Tick += async (_, _) => await CheckForUpdateAsync();
        _updateTimer.Start();
        Activated += (_, _) => OfferUpdate();
    }

    private bool KeepRunningWhenClosed => _vm.Settings.CloseToTray ?? true;

    // ---------- Notification area ----------

    /// <summary>Brings the window back (from the notification area, the taskbar, or a second start).</summary>
    public void ShowFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
    }

    // Really quit (the tray's Exit): closing the window alone only hides it.
    private void Exit()
    {
        _exiting = true;
        if (_vm.IsBusy)
            ShowFromTray(); // the "stop the copy?" question needs a visible window
        Close();
    }

    private void OnFilesArrived(IReadOnlyList<FileItem> files)
    {
        if (IsVisible && WindowState != WindowState.Minimized)
            return; // the list shows them already
        _arrived.AddRange(files);
        if (!_arrivedTimer.IsEnabled)
            _arrivedTimer.Start();
    }

    private void TellAboutArrivals()
    {
        _arrivedTimer.Stop();
        var files = _arrived.DistinctBy(f => f.FullPath, StringComparer.OrdinalIgnoreCase).ToList();
        _arrived.Clear();
        if (files.Count == 0 || (IsVisible && WindowState != WindowState.Minimized))
            return;
        // "35 new files in Downloads", or "in your folders" when they came to several
        var folders = files.Select(f => _vm.ScanFolders.Select(s => s.Path)
                .Where(s => f.FullPath.StartsWith(s.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
                .MaxBy(s => s.Length)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        _tray.Notify(folders is [{ } one]
            ? L.Format("Tray_NewFilesIn", files.Count, System.IO.Path.GetFileName(one.TrimEnd('\\')) is { Length: > 0 } name ? name : one)
            : L.Format("Tray_NewFiles", files.Count));
    }

    // ---------- Settings ----------

    private void OnSettings(object sender, RoutedEventArgs e)
    {
        var updates = _vm.Settings.CheckForUpdates ?? true;
        if (new SettingsDialog(_vm.Settings) { Owner = this }.ShowDialog() != true)
            return;
        _vm.SaveSettings();
        if (!updates && _vm.Settings.CheckForUpdates == true)
            RestartUpdateTimer(); // turned on: look soon, not in a day
        if (_vm.Settings.Language != CurrentLanguage)
            Dialogs.Info(L.Get("Settings_LanguageLater")); // the window keeps its language until Ordexa opens again
    }

    // what the window shows now ("en" or "pt-BR")
    private static string CurrentLanguage => System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "pt" ? "pt-BR" : "en";

    // ---------- Updates ----------

    private void RestartUpdateTimer()
    {
        _updateTimer.Stop();
        _updateTimer.Interval = TimeSpan.FromSeconds(30);
        _updateTimer.Start();
    }

    private async Task CheckForUpdateAsync()
    {
        _updateTimer.Interval = TimeSpan.FromHours(24);
        if (_vm.Settings.CheckForUpdates == false || await AutoUpdate.FindAsync() is not { } update)
            return;
        _update = update;
        _updateOffered = false;
        if (IsVisible && WindowState != WindowState.Minimized)
            OfferUpdate();
        else
            _tray.Notify(L.Format("Update_Ready", update.Version.ToString(3))); // clicking it opens the window, which asks
    }

    private void OfferUpdate()
    {
        // not over a running copy, and only to someone looking at the window
        if (_update is not { } update || _updateOffered || _vm.IsBusy || !IsVisible || WindowState == WindowState.Minimized)
            return;
        _updateOffered = true;
        if (!Dialogs.Confirm(L.Format("Confirm_Update", update.Version.ToString(3), AutoUpdate.Current.ToString(3))))
            return;
        if (AutoUpdate.Install(update.Installer) is { } error)
            Dialogs.Error(L.Format("Error_UpdateStart", error));
        else
            Exit(); // the installer waits for Ordexa to close
    }

    // ---------- Remembered window size and sort order ----------

    private void RestorePlacement()
    {
        if (_vm.Settings.Window is not { Width: > 0, Height: > 0 } w)
            return;
        // Only where it is still visible: a monitor may have been unplugged since.
        var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        var title = new Rect(w.Left, w.Top, w.Width, 40);
        title.Intersect(screen);
        if (title.IsEmpty || title.Width < 100)
            return;
        WindowStartupLocation = WindowStartupLocation.Manual;
        (Left, Top, Width, Height) = (w.Left, w.Top, w.Width, w.Height);
        if (w.Maximized)
            WindowState = WindowState.Maximized;
    }

    private void SavePlacement()
    {
        var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        _vm.Settings.Window = new WindowPlacement(bounds.Left, bounds.Top, bounds.Width, bounds.Height, WindowState == WindowState.Maximized);
        _vm.SaveSettings();
    }

    private void RestoreSort()
    {
        if (FileGrid.Columns.FirstOrDefault(c => c.SortMemberPath == _vm.Settings.SortBy) is not { } column)
            return;
        var direction = _vm.Settings.SortDescending ? ListSortDirection.Descending : ListSortDirection.Ascending;
        _vm.FilesView.SortDescriptions.Add(new SortDescription(column.SortMemberPath, direction));
        column.SortDirection = direction;
    }

    private void OnGridSorting(object sender, DataGridSortingEventArgs e) =>
        // after the grid has applied it
        Dispatcher.BeginInvoke(() =>
        {
            if (_vm.FilesView.SortDescriptions is not [var sort, ..])
                return;
            _vm.Settings.SortBy = sort.PropertyName;
            _vm.Settings.SortDescending = sort.Direction == ListSortDirection.Descending;
            _vm.SaveSettings();
        });

    private void ShowSortArrow()
    {
        var sort = _vm.FilesView.SortDescriptions.FirstOrDefault();
        foreach (var column in FileGrid.Columns)
            column.SortDirection = sort.PropertyName is not null && column.SortMemberPath == sort.PropertyName ? sort.Direction : null;
    }

    private void RestoreSelection(IReadOnlySet<string> paths)
    {
        FileGrid.SelectedItems.Clear();
        foreach (var item in FileGrid.Items.OfType<FileItem>().Where(f => paths.Contains(f.FullPath)))
            FileGrid.SelectedItems.Add(item);
        if (FileGrid.SelectedItem is { } first)
            FileGrid.ScrollIntoView(first);
    }

    // The clean-up filters are optional: clicking the chosen one again (or Esc) shows every file again.
    private void OnCleanupClick(object sender, MouseButtonEventArgs e)
    {
        if (FindAncestor<ListBoxItem>(e.OriginalSource) is { IsSelected: true })
        {
            _vm.SelectedCleanup = null;
            e.Handled = true;
        }
    }

    private void OnCleanupKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _vm.SelectedCleanup is not null)
        {
            _vm.SelectedCleanup = null;
            e.Handled = true;
        }
    }

    private bool _closeWhenIdle;

    // Quitting mid-copy would leave a half-written file that the history does not know about:
    // stop after the current file, let the operation record what it did, then close.
    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!_exiting && KeepRunningWhenClosed)
        {
            // Stays in the notification area: folders are still watched, a running copy goes on.
            e.Cancel = true;
            SavePlacement();
            Hide();
            if (!_trayHintShown)
                _tray.Notify(L.Get("Tray_StillRunning"));
            _trayHintShown = true;
            return;
        }
        if (!_vm.IsBusy)
            return;
        e.Cancel = true;
        if (_closeWhenIdle)
            return;
        if (!Dialogs.Confirm(L.Get("Confirm_CloseWhileBusy")))
        {
            _exiting = false; // "keep working": the next close hides the window again
            return;
        }
        _closeWhenIdle = true;
        if (!_vm.IsBusy)
        {
            Dispatcher.BeginInvoke(Close); // it finished while the question was on screen
            return;
        }
        _vm.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(MainViewModel.IsBusy) && !_vm.IsBusy)
                Dispatcher.BeginInvoke(Close); // after the operation has saved its history
        };
        _vm.CancelOperationCommand.Execute(null);
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _vm.SelectedFiles = FileGrid.SelectedItems.Cast<FileItem>().ToList();
        _ = Preview.ShowAsync(FileGrid.SelectedItem as FileItem);
    }

    // ---------- Keyboard ----------

    // Below ~1150 px the four fixed toolbar buttons, the search box and About no longer fit side by side:
    // narrow the search box and show About as a glyph so nothing is cut off at the 960 px minimum.
    private void OnWindowSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var compact = e.NewSize.Width < 1150;
        SearchHost.Width = compact ? 160 : 200; // 200: room for the Settings gear at the default 1400 px
        AboutButton.ContentTemplate = (DataTemplate)FindResource(compact ? "GlyphOnly" : "GlyphContent");
    }

    private void OnWindowKeyDown(object sender, KeyEventArgs e)
    {
        var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        var typing = Keyboard.FocusedElement is TextBox;
        ICommand? command = (e.Key, ctrl) switch
        {
            (Key.F5, _) => _vm.RefreshCommand,
            (Key.Z, true) when !typing => _vm.UndoCommand,
            _ => null,
        };

        // Ctrl+1…9 moves the selection to that destination, Ctrl+Shift+1…9 copies it.
        var digit = e.Key is >= Key.D1 and <= Key.D9 ? e.Key - Key.D1 : e.Key is >= Key.NumPad1 and <= Key.NumPad9 ? e.Key - Key.NumPad1 : -1;
        if (ctrl && !typing && digit >= 0 && digit < _vm.Destinations.Count)
        {
            var target = _vm.Destinations[digit];
            command = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? _vm.CopyToCommand : _vm.MoveToCommand;
            if (command.CanExecute(target))
                command.Execute(target);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.F && ctrl)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        }
        else if (command is not null)
        {
            if (command.CanExecute(null))
                command.Execute(null);
            e.Handled = true;
        }
    }

    private void OnGridKeyDown(object sender, KeyEventArgs e)
    {
        var shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        // One Tab stop for the whole list, arrows move inside it. DataGrid tabs through every cell of the row before
        // leaving it, so step past the row's cells (at most one step per column) to the first stop outside the list.
        if (e.Key == Key.Tab)
        {
            var request = new TraversalRequest(shift ? FocusNavigationDirection.Previous : FocusNavigationDirection.Next);
            for (var i = 0; i <= FileGrid.Columns.Count && FileGrid.IsKeyboardFocusWithin; i++)
                (Keyboard.FocusedElement as UIElement)?.MoveFocus(request);
            e.Handled = true;
            return;
        }
        ICommand? command = e.Key switch
        {
            Key.Enter => _vm.OpenCommand,
            Key.Delete when shift => _vm.DeletePermanentlyCommand,
            Key.Delete => _vm.DeleteCommand,
            Key.F2 => _vm.RenameCommand,
            _ => null,
        };
        if (command is null)
            return;
        if (command.CanExecute(null))
            command.Execute(null);
        e.Handled = true;
    }

    private void OnGridDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (FindAncestor<DataGridRow>(e.OriginalSource) is not null && _vm.OpenCommand.CanExecute(null))
            _vm.OpenCommand.Execute(null);
    }

    // ---------- Drag files onto destinations ----------

    private void OnGridMouseDown(object sender, MouseButtonEventArgs e)
    {
        _dragStart = e.GetPosition(this);
        _pendingSingleSelect = null;

        // Clicking an already-selected row keeps the multi-selection so it can be dragged as a whole.
        if (FindAncestor<DataGridRow>(e.OriginalSource) is { IsSelected: true } row
            && FileGrid.SelectedItems.Count > 1 && Keyboard.Modifiers == ModifierKeys.None)
        {
            _pendingSingleSelect = row;
            e.Handled = true;
        }
    }

    private void OnGridMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_pendingSingleSelect is { } row)
        {
            FileGrid.SelectedItems.Clear();
            row.IsSelected = true;
            row.Focus();
        }
        _pendingSingleSelect = null;
    }

    private void OnGridMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _vm.SelectedFiles.Count == 0
            || FindAncestor<DataGridRow>(e.OriginalSource) is null)
            return;
        var delta = e.GetPosition(this) - _dragStart;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;

        _pendingSingleSelect = null;
        var files = _vm.SelectedFiles.ToArray();
        var data = new DataObject();
        data.SetData(DragFormat, files);
        data.SetData(DataFormats.FileDrop, files.Select(f => f.FullPath).ToArray()); // also lets files be dropped into Explorer
        Preview.Release();
        DragDrop.DoDragDrop(FileGrid, data, DragDropEffects.Move | DragDropEffects.Copy);
    }

    private void OnDestinationDragOver(object sender, DragEventArgs e)
    {
        var accepted = e.Data.GetDataPresent(DragFormat);
        e.Effects = !accepted ? DragDropEffects.None
            : e.KeyStates.HasFlag(DragDropKeyStates.ControlKey) ? DragDropEffects.Copy : DragDropEffects.Move;
        if (sender is FrameworkElement { DataContext: DestinationItem destination })
            destination.IsDragOver = accepted;
        e.Handled = true;
    }

    private void OnDestinationDragLeave(object sender, DragEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: DestinationItem destination })
            destination.IsDragOver = false;
    }

    // The "…" button on a destination card opens the card's own context menu.
    private void OnDestinationMenu(object sender, RoutedEventArgs e)
    {
        for (var node = sender as DependencyObject; node is not null; node = VisualTreeHelper.GetParent(node))
        {
            if (node is FrameworkElement { ContextMenu: { } menu } card)
            {
                menu.PlacementTarget = card;
                menu.IsOpen = true;
                return;
            }
        }
    }

    private void OnDestinationDrop(object sender, DragEventArgs e)
    {
        OnDestinationDragLeave(sender, e);
        if (sender is not FrameworkElement { DataContext: DestinationItem destination } || e.Data.GetData(DragFormat) is not FileItem[] files)
            return;
        var copy = e.KeyStates.HasFlag(DragDropKeyStates.ControlKey);
        e.Handled = true;
        // Run after the drag loop ends: dialogs must not open while Windows is still dragging.
        Dispatcher.BeginInvoke(async () => await _vm.TransferAsync(files, destination.Path, copy));
    }

    private static T? FindDescendant<T>(DependencyObject root, Func<T, bool> match) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found && match(found))
                return found;
            if (FindDescendant(child, match) is { } deeper)
                return deeper;
        }
        return null;
    }

    private static T? FindAncestor<T>(object source) where T : DependencyObject
    {
        for (var node = source as DependencyObject; node is not null; node = node is Visual ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node))
        {
            if (node is T match)
                return match;
        }
        return null;
    }
}
