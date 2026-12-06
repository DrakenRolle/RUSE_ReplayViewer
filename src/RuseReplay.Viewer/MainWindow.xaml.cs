using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using RuseReplay.Core.Discovery;
using RuseReplay.Core.Export;
using RuseReplay.Core.Format;
using RuseReplay.Core.Localization;
using RuseReplay.Core.Report;
using RuseReplay.Core.Settings;
using RuseReplay.Viewer.ViewModels;
using static RuseReplay.Core.Localization.Loc;

namespace RuseReplay.Viewer;

public partial class MainWindow : Window
{
    private readonly AppSettings _settings = AppSettings.Load();
    private readonly ObservableCollection<ReplayEntry> _entries = [];
    private readonly ICollectionView _view;
    private readonly List<ReplayFolder> _droppedFolders = [];
    private readonly List<string> _openedFiles = [];
    private readonly List<FileSystemWatcher> _watchers = [];
    private readonly DispatcherTimer _refreshTimer = new() { Interval = TimeSpan.FromMilliseconds(800) };
    private readonly DispatcherTimer _statusTimer = new() { Interval = TimeSpan.FromSeconds(12) };
    private readonly SemaphoreSlim _summaryGate = new(4);
    private readonly string[] _startupArgs;
    private HashSet<string> _watchedPaths = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _loadCts;
    private ReportViewModel? _current;
    private string? _statusFolder;

    public MainWindow(string[] args)
    {
        InitializeComponent();
        _startupArgs = args;
        _view = CollectionViewSource.GetDefaultView(_entries);
        _view.Filter = o => o is ReplayEntry e && e.Matches(SearchBox.Text.Trim());
        ReplayList.ItemsSource = _view;

        _refreshTimer.Tick += async (_, _) =>
        {
            _refreshTimer.Stop();
            await RefreshAsync();
        };
        _statusTimer.Tick += (_, _) =>
        {
            _statusTimer.Stop();
            StatusBar.Visibility = Visibility.Collapsed;
        };
        Loaded += async (_, _) => await StartupAsync();
        Closed += (_, _) => StopWatchers();
    }

    private async Task StartupAsync()
    {
        string? select = null;
        foreach (var arg in _startupArgs)
        {
            if (File.Exists(arg)) _openedFiles.Add(Path.GetFullPath(arg));
            else if (Directory.Exists(arg)) _droppedFolders.Add(new ReplayFolder(Path.GetFullPath(arg), T("Beim Start angegeben", "Given at start"), false));
        }
        if (_openedFiles.Count > 0) select = _openedFiles[0];
        await RefreshAsync(select);
        if (ReplayList.SelectedItem is null && _entries.Count > 0) ReplayList.SelectedIndex = 0;
    }

    // ================================================================== replay list

    private List<ReplayFolder> AllFolders()
    {
        var folders = ReplayLocator.AutomaticFolders();
        folders.AddRange(_settings.ExtraFolders.Select(f => new ReplayFolder(f, T("Eigener Ordner", "Own folder"), false)));
        folders.AddRange(_droppedFolders);
        return [.. folders.DistinctBy(f => f.Path, StringComparer.OrdinalIgnoreCase)];
    }

    private async Task RefreshAsync(string? selectPath = null)
    {
        selectPath ??= (ReplayList.SelectedItem as ReplayEntry)?.Path;
        var opened = _openedFiles.ToList();
        var (folders, locations) = await Task.Run(() =>
        {
            var f = AllFolders();
            var found = ReplayLocator.FindAll(f);
            var known = new HashSet<string>(found.Select(l => l.Path), StringComparer.OrdinalIgnoreCase);
            foreach (var path in opened.Where(p => !known.Contains(p) && File.Exists(p)))
            {
                var info = new FileInfo(path);
                found.Add(new ReplayLocation(info.FullName, T("Geöffnet", "Opened"), info.LastWriteTime, info.Length));
            }
            found.Sort((a, b) => b.Modified.CompareTo(a.Modified));
            return (f, found);
        });

        // Keep entries that did not change, so their summary stays.
        var old = _entries.ToDictionary(e => e.Path, StringComparer.OrdinalIgnoreCase);
        _entries.Clear();
        foreach (var loc in locations)
        {
            var entry = old.TryGetValue(loc.Path, out var e) && e.Location == loc ? e : new ReplayEntry(loc);
            _entries.Add(entry);
            if (entry.Matchup is null && entry.Error is null) _ = SummarizeAsync(entry);
        }

        FolderList.ItemsSource = folders.Select(f => new FolderViewModel(f)).ToList();
        FoldersHeader.Text = $"{T("Durchsuchte Ordner", "Searched folders")} ({folders.Count})";
        UpdateWatchers(folders);
        UpdateListInfo();

        if (selectPath is not null)
        {
            var match = _entries.FirstOrDefault(e => string.Equals(e.Path, selectPath, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                ReplayList.SelectedItem = match;
                ReplayList.ScrollIntoView(match);
            }
        }
    }

    private async Task SummarizeAsync(ReplayEntry entry)
    {
        await _summaryGate.WaitAsync();
        try
        {
            var title = await Task.Run(() => ReportBuilder.Build(ReplayFile.Load(entry.Path)).Title);
            entry.Matchup = title;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            entry.Error = e.Message;
        }
        finally
        {
            _summaryGate.Release();
        }
    }

    private void UpdateListInfo()
    {
        int shown = _view.Cast<object>().Count();
        string all = _entries.Count == 1 ? "1 Replay" : $"{_entries.Count} Replays";
        ListInfo.Text = _entries.Count == 0
            ? T("Dateien oder Ordner ins Fenster ziehen, um sie zu öffnen.", "Drag files or folders into the window to open them.")
            : shown == _entries.Count
                ? T($"{all} · Dateien oder Ordner ins Fenster ziehen", $"{all} · drag files or folders into the window")
                : T($"{shown} von {all}", $"{shown} of {all}");
        EmptyList.Visibility = _entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        SearchPlaceholder.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _view.Refresh();
        UpdateListInfo();
    }

    private async void ReplayList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ReplayList.SelectedItem is ReplayEntry entry) await ShowReplayAsync(entry.Path);
    }

    private async Task ShowReplayAsync(string path)
    {
        _loadCts?.Cancel();
        var cts = _loadCts = new CancellationTokenSource();
        Loading.Visibility = Visibility.Visible;
        try
        {
            var report = await Task.Run(() => ReportBuilder.Build(ReplayFile.Load(path)), cts.Token);
            if (cts.IsCancellationRequested) return;
            _current = new ReportViewModel(report);
            Details.DataContext = _current;
            Details.Visibility = Visibility.Visible;
            EmptyDetails.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            if (cts.IsCancellationRequested) return;
            _current = null;
            Details.Visibility = Visibility.Collapsed;
            EmptyDetails.Visibility = Visibility.Visible;
            EmptyDetailsTitle.Text = T("Replay konnte nicht gelesen werden", "The replay could not be read");
            EmptyDetailsText.Text = $"{Path.GetFileName(path)}\n{ex.Message}";
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (ReferenceEquals(cts, _loadCts)) Loading.Visibility = Visibility.Collapsed;
        }
    }

    // ================================================================== folder watching

    private void UpdateWatchers(List<ReplayFolder> folders)
    {
        var paths = new HashSet<string>(folders.Select(f => f.Path).Where(Directory.Exists), StringComparer.OrdinalIgnoreCase);
        if (paths.SetEquals(_watchedPaths)) return;
        StopWatchers();
        _watchedPaths = paths;
        foreach (var path in paths)
        {
            try
            {
                var w = new FileSystemWatcher(path, "*" + ReplayFile.Extension)
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
                };
                FileSystemEventHandler changed = (_, _) => Dispatcher.BeginInvoke(() =>
                {
                    _refreshTimer.Stop();
                    _refreshTimer.Start();
                });
                w.Created += changed;
                w.Changed += changed;
                w.Deleted += changed;
                w.Renamed += (s, e) => changed(s, e);
                w.EnableRaisingEvents = true;
                _watchers.Add(w);
            }
            catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException)
            {
                // A folder that cannot be watched is still listed; F5 refreshes it.
            }
        }
    }

    private void StopWatchers()
    {
        foreach (var w in _watchers) w.Dispose();
        _watchers.Clear();
    }

    // ================================================================== commands: list

    private async void OpenFile_Click(object sender, RoutedEventArgs e) => await OpenFilesAsync();

    private async Task OpenFilesAsync()
    {
        var dlg = new OpenFileDialog
        {
            Title = T("Replay öffnen", "Open replay"),
            Filter = T("R.U.S.E.-Replays (*.ruserpl2)|*.ruserpl2|Alle Dateien (*.*)|*.*", "R.U.S.E. replays (*.ruserpl2)|*.ruserpl2|All files (*.*)|*.*"),
            Multiselect = true,
            InitialDirectory = ReplayLocator.AutomaticFolders().FirstOrDefault()?.Path ?? "",
        };
        if (dlg.ShowDialog(this) != true) return;
        foreach (var f in dlg.FileNames)
            if (!_openedFiles.Contains(f, StringComparer.OrdinalIgnoreCase)) _openedFiles.Add(f);
        await RefreshAsync(dlg.FileNames[0]);
    }

    private async void AddFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = T("Ordner mit Replays auswählen", "Choose a folder with replays") };
        if (dlg.ShowDialog(this) != true) return;
        if (!_settings.ExtraFolders.Contains(dlg.FolderName, StringComparer.OrdinalIgnoreCase))
        {
            _settings.ExtraFolders.Add(dlg.FolderName);
            _settings.Save();
        }
        await RefreshAsync();
    }

    private async void RemoveFolder_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not FolderViewModel folder) return;
        _settings.ExtraFolders.RemoveAll(f => string.Equals(f, folder.Path, StringComparison.OrdinalIgnoreCase));
        _settings.Save();
        _droppedFolders.RemoveAll(f => string.Equals(f.Path, folder.Path, StringComparison.OrdinalIgnoreCase));
        await RefreshAsync();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();

    private void OpenFolderInExplorer_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is FolderViewModel folder) OpenInExplorer(folder.Path, select: false);
    }

    private void ShowInExplorer_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is ReplayEntry entry) OpenInExplorer(entry.Path, select: true);
    }

    private void CopyPath_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is ReplayEntry entry) SetClipboard(entry.Path, T("Pfad kopiert.", "Path copied."));
    }

    private static void OpenInExplorer(string path, bool select)
    {
        var args = select ? $"/select,\"{path}\"" : $"\"{path}\"";
        Process.Start(new ProcessStartInfo("explorer.exe", args) { UseShellExecute = true });
    }

    // ================================================================== drag and drop

    private static string[]? DroppedPaths(DragEventArgs e) =>
        e.Data.GetDataPresent(DataFormats.FileDrop) ? e.Data.GetData(DataFormats.FileDrop) as string[] : null;

    private static bool IsUsable(string[]? paths) =>
        paths is not null && paths.Any(p => Directory.Exists(p) || p.EndsWith(ReplayFile.Extension, StringComparison.OrdinalIgnoreCase));

    private void Window_DragEnter(object sender, DragEventArgs e) => Window_DragOver(sender, e);

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        bool ok = IsUsable(DroppedPaths(e));
        e.Effects = ok ? DragDropEffects.Copy : DragDropEffects.None;
        DropOverlay.Visibility = ok ? Visibility.Visible : Visibility.Collapsed;
        e.Handled = true;
    }

    private void Window_DragLeave(object sender, DragEventArgs e)
    {
        // DragLeave also fires when moving between child elements; only hide when the pointer left the window.
        var p = e.GetPosition(this);
        if (p.X <= 0 || p.Y <= 0 || p.X >= ActualWidth || p.Y >= ActualHeight)
            DropOverlay.Visibility = Visibility.Collapsed;
        e.Handled = true;
    }

    private async void Window_Drop(object sender, DragEventArgs e)
    {
        DropOverlay.Visibility = Visibility.Collapsed;
        e.Handled = true;
        var paths = DroppedPaths(e);
        if (paths is null) return;

        string? select = null;
        foreach (var p in paths)
        {
            if (File.Exists(p) && p.EndsWith(ReplayFile.Extension, StringComparison.OrdinalIgnoreCase))
            {
                var full = Path.GetFullPath(p);
                if (!_openedFiles.Contains(full, StringComparer.OrdinalIgnoreCase)) _openedFiles.Add(full);
                select ??= full;
            }
            else if (Directory.Exists(p))
            {
                var full = Path.GetFullPath(p);
                if (!_droppedFolders.Any(f => string.Equals(f.Path, full, StringComparison.OrdinalIgnoreCase)))
                    _droppedFolders.Add(new ReplayFolder(full, T("Hineingezogen", "Dropped in"), false));
                select ??= ReplayLocator.FindAll([new ReplayFolder(full, "", false)]).FirstOrDefault()?.Path;
            }
        }
        await RefreshAsync(select);
    }

    // ================================================================== export

    private void ExportButton_Click(object sender, RoutedEventArgs e) => OpenExportMenu();

    private void OpenExportMenu()
    {
        if (_current is null) return;
        var menu = (ContextMenu)FindResource("ExportMenu");
        foreach (var item in menu.Items.OfType<MenuItem>().Where(i => i.IsCheckable))
            item.IsChecked = _settings.ExportIncludeRaw;
        menu.PlacementTarget = ExportButton;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void IncludeRaw_Click(object sender, RoutedEventArgs e)
    {
        _settings.ExportIncludeRaw = ((MenuItem)sender).IsChecked;
        _settings.Save();
    }

    private void ExportJson_Click(object sender, RoutedEventArgs e) =>
        SaveAs(".json", T("JSON-Datei (*.json)|*.json", "JSON file (*.json)|*.json"), (r, path) => { using var fs = File.Create(path); JsonExporter.Write(r, fs, _settings.ExportIncludeRaw); });

    private void ExportXml_Click(object sender, RoutedEventArgs e) =>
        SaveAs(".xml", T("XML-Datei (*.xml)|*.xml", "XML file (*.xml)|*.xml"), (r, path) => { using var fs = File.Create(path); XmlExporter.Write(r, fs, _settings.ExportIncludeRaw); });

    private void ExportText_Click(object sender, RoutedEventArgs e) =>
        SaveAs(".txt", T("Textdatei (*.txt)|*.txt", "Text file (*.txt)|*.txt"), (r, path) => File.WriteAllText(path, TextExporter.ToReadableText(r, Culture), new UTF8Encoding(true)));

    private void ExportCsv_Click(object sender, RoutedEventArgs e)
    {
        if (_current is null) return;
        var path = AskSavePath(".csv", T("CSV-Datei (*.csv)|*.csv", "CSV file (*.csv)|*.csv"));
        if (path is null) return;
        try
        {
            var files = CsvExporter.WriteFiles(_current.Report, path, Culture);
            ShowStatus(T($"{files.Count} CSV-Dateien gespeichert: {Path.GetFileName(path)} (Angaben) und je eine Datei pro Tabelle.",
                         $"{files.Count} CSV files saved: {Path.GetFileName(path)} (values) and one file per table."), Path.GetDirectoryName(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowError(T("CSV konnte nicht gespeichert werden", "The CSV could not be saved"), ex);
        }
    }

    private void SaveAs(string extension, string filter, Action<ReplayReport, string> write)
    {
        if (_current is null) return;
        var path = AskSavePath(extension, filter);
        if (path is null) return;
        try
        {
            write(_current.Report, path);
            ShowStatus($"{T("Gespeichert", "Saved")}: {path}", Path.GetDirectoryName(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowError(T("Export fehlgeschlagen", "Export failed"), ex);
        }
    }

    private string? AskSavePath(string extension, string filter)
    {
        var dlg = new SaveFileDialog
        {
            Title = T("Exportieren", "Export"),
            FileName = Path.GetFileNameWithoutExtension(_current!.Report.FileName) + extension,
            Filter = filter,
            DefaultExt = extension,
            AddExtension = true,
            InitialDirectory = _settings.LastExportFolder is { } last && Directory.Exists(last)
                ? last
                : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dlg.ShowDialog(this) != true) return null;
        _settings.LastExportFolder = Path.GetDirectoryName(dlg.FileName);
        _settings.Save();
        return dlg.FileName;
    }

    private void CopyText_Click(object sender, RoutedEventArgs e)
    {
        if (_current is null) return;
        SetClipboard(TextExporter.ToTabSeparated(_current.Report, Culture),
            T("Alle Angaben als Text in der Zwischenablage (tabulatorgetrennt, lässt sich direkt in Excel einfügen).",
              "Everything copied as text (tab-separated, pastes straight into Excel)."));
    }

    private void CopyJson_Click(object sender, RoutedEventArgs e)
    {
        if (_current is null) return;
        SetClipboard(JsonExporter.ToString(_current.Report, _settings.ExportIncludeRaw), T("JSON in der Zwischenablage.", "JSON copied."));
    }

    private void CopyXml_Click(object sender, RoutedEventArgs e)
    {
        if (_current is null) return;
        using var ms = new MemoryStream();
        XmlExporter.Write(_current.Report, ms, _settings.ExportIncludeRaw);
        SetClipboard(Encoding.UTF8.GetString(ms.ToArray()), T("XML in der Zwischenablage.", "XML copied."));
    }

    private void CopyFieldValue_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is FieldViewModel f) SetClipboard(f.Display, T($"„{f.Label}“ kopiert.", $"\u201c{f.Label}\u201d copied."));
    }

    private void CopyFieldLine_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is FieldViewModel f) SetClipboard(f.AsLine, T($"„{f.Label}“ kopiert.", $"\u201c{f.Label}\u201d copied."));
    }

    private void SetClipboard(string text, string message)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                Clipboard.SetText(text);
                ShowStatus(message, null);
                return;
            }
            catch (COMException) when (attempt < 3)
            {
                Thread.Sleep(50); // another program holds the clipboard for a moment
            }
            catch (COMException ex)
            {
                ShowError(T("Zwischenablage ist belegt", "The clipboard is in use"), ex);
                return;
            }
        }
    }

    // ================================================================== status

    private void ShowStatus(string text, string? folder)
    {
        StatusText.Text = text;
        _statusFolder = folder;
        StatusOpenFolder.Visibility = folder is null ? Visibility.Collapsed : Visibility.Visible;
        StatusBar.Visibility = Visibility.Visible;
        _statusTimer.Stop();
        _statusTimer.Start();
    }

    private void ShowError(string title, Exception ex) =>
        MessageBox.Show(this, ex.Message, title, MessageBoxButton.OK, MessageBoxImage.Warning);

    private void StatusOpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_statusFolder is not null) OpenInExplorer(_statusFolder, select: false);
    }

    private void StatusClose_Click(object sender, RoutedEventArgs e) => StatusBar.Visibility = Visibility.Collapsed;

    // ================================================================== tables

    private void DataGrid_AutoGeneratingColumn(object sender, DataGridAutoGeneratingColumnEventArgs e)
    {
        if (sender is not DataGrid { ItemsSource: DataView view } || view.Table?.Columns[e.PropertyName] is not DataColumn col) return;
        e.Column.Header = col.Caption;
        if (e.Column is not DataGridTextColumn text) return;

        bool numeric = col.DataType == typeof(double) || col.DataType == typeof(long);
        if (col.ExtendedProperties["format"] is string format)
            text.Binding = new Binding(e.PropertyName) { StringFormat = format };
        if (numeric)
        {
            var style = new Style(typeof(TextBlock), text.ElementStyle);
            style.Setters.Add(new Setter(TextBlock.TextAlignmentProperty, TextAlignment.Right));
            style.Setters.Add(new Setter(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Stretch));
            style.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(0, 0, 12, 0)));
            text.ElementStyle = style;
        }
        if (col.ColumnName is "details" or "content" or "meaning" or "args" or "ids")
        {
            // Long cells end in "…" with some room before the next column; the full text is in the tooltip.
            text.MaxWidth = 520;
            var style = new Style(typeof(TextBlock), text.ElementStyle);
            style.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis));
            style.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(0, 0, 12, 0)));
            style.Setters.Add(new Setter(FrameworkElement.ToolTipProperty, new Binding(e.PropertyName)));
            text.ElementStyle = style;
        }
    }

    /// <summary>Lets the page scroll when the mouse is over a table that cannot scroll further.</summary>
    private void DataGrid_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not DataGrid grid || e.Handled) return;
        var sv = FindChild<ScrollViewer>(grid);
        bool canScroll = sv is not null && sv.ScrollableHeight > 0
            && !(e.Delta > 0 && sv.VerticalOffset <= 0)
            && !(e.Delta < 0 && sv.VerticalOffset >= sv.ScrollableHeight);
        if (canScroll) return;
        e.Handled = true;
        if (VisualTreeHelper.GetParent(grid) is UIElement parent)
            parent.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent, Source = grid });
    }

    private static T? FindChild<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) return match;
            if (FindChild<T>(child) is T deeper) return deeper;
        }
        return null;
    }

    // ================================================================== language

    private void LanguageButton_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = LanguageButton, Placement = PlacementMode.Bottom };
        foreach (var language in new[] { AppLanguage.German, AppLanguage.English })
        {
            var item = new MenuItem { Header = NativeName(language), IsCheckable = true, IsChecked = Loc.Language == language };
            item.Click += async (_, _) => await SetLanguageAsync(language);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    /// <summary>Switches the language, remembers it, and builds the list and the open replay again.</summary>
    private async Task SetLanguageAsync(AppLanguage language)
    {
        _settings.Language = Code(language);
        _settings.Save();
        if (Loc.Language == language) return;

        Loc.Language = language;
        Language = XmlLanguage.GetLanguage(Culture.IetfLanguageTag);
        var selected = (ReplayList.SelectedItem as ReplayEntry)?.Path;
        _entries.Clear(); // the summaries in the list are made again in the new language
        await RefreshAsync(selected);
    }

    // ================================================================== keyboard

    private async void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var mods = Keyboard.Modifiers;
        if (e.Key == Key.F5)
        {
            e.Handled = true;
            await RefreshAsync();
        }
        else if (mods == ModifierKeys.Control && e.Key == Key.O)
        {
            e.Handled = true;
            await OpenFilesAsync();
        }
        else if (mods == ModifierKeys.Control && e.Key == Key.E)
        {
            e.Handled = true;
            OpenExportMenu();
        }
        else if (mods == ModifierKeys.Control && e.Key == Key.F)
        {
            e.Handled = true;
            SearchBox.Focus();
            SearchBox.SelectAll();
        }
        else if (mods == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.C)
        {
            e.Handled = true;
            CopyText_Click(sender, e);
        }
    }
}
