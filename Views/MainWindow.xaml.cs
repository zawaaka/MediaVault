using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using Microsoft.Win32;
using MediaVault.Models;
using MediaVault.Services;

namespace MediaVault.Views;

/// <summary>Главное окно: запуск одиночного файла (режим плеера) или папки, потоковое сканирование.</summary>
public partial class MainWindow : Window
{
    private readonly string _configPath = Path.Combine(AppContext.BaseDirectory, "config.json");
    private string? _startupFile;
    private List<MediaItem> _all = new();
    private CancellationTokenSource? _scan;
    private string _root = "";
    private string _baseRoot = "";
    private bool _suppressFavEvent;

    public MainWindow() : this(null) { }

    public MainWindow(string? startupFile)
    {
        _startupFile = startupFile;
        InitializeComponent();
        WindowState = WindowState.Maximized;
        SyncWindowChromeState();
        InitGallery();
        InitViewer();
        Loaded += async (_, _) =>
        {
            if (!string.IsNullOrEmpty(_startupFile) && File.Exists(_startupFile))
            {
                await OpenSingleFileContextAsync(_startupFile);
                return;
            }

            var saved = LoadLastFolder();
            if (saved is not null && Directory.Exists(saved))
                await LoadFolderAsync(saved);
        };
    }

    private async Task OpenSingleFileContextAsync(string filePath)
    {
        var dir = Path.GetDirectoryName(filePath);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;

        var initialItem = ScannerService.TryCreateItem(filePath);
        if (initialItem is null) return;

        _root = dir;
        _baseRoot = dir;
        _all = new List<MediaItem> { initialItem };
        _view = new List<MediaItem> { initialItem };
        _index = 0;

        Viewer.SetOpenedFromExplorer(true);
        Viewer.Visibility = Visibility.Visible;
        Viewer.Focus();
        ShowCurrent();

        try
        {
            var items = await ScannerService.ScanAsync(dir, null, CancellationToken.None, recursive: false);
            if (items.Count > 0)
            {
                _all = items;
                var sorted = MediaFilter.Apply(items, new FilterOptions(null, "", _sort, _seed, dir.Length));
                var foundIdx = sorted.FindIndex(x => x.FullPath.Equals(filePath, StringComparison.OrdinalIgnoreCase));
                if (foundIdx >= 0)
                {
                    _view = sorted;
                    _index = foundIdx;
                    RebuildRows();
                    UpdateStatus();
                    var catalog = await Task.Run(() => MediaFilter.BuildCatalog(items, dir));
                    FilterBar.SetCatalog(catalog);
                    FolderPanel.SetFolders(catalog.Folders);
                }
            }
        }
        catch { }
    }

    private void OnDonate(object sender, RoutedEventArgs e)
    {
        var dlg = new AboutDialog { Owner = this };
        dlg.ShowDialog();
    }

    private void OnMinimizeWindow(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void OnCloseWindow(object sender, RoutedEventArgs e) => Close();

    private void OnMaximizeRestoreWindow(object sender, RoutedEventArgs e)
    {
        if (_isFullscreen) { ToggleFullscreen(); return; }
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void OnWindowStateChanged(object? sender, EventArgs e) => SyncWindowChromeState();

    private void SyncWindowChromeState()
    {
        if (!IsInitialized) return;
        WindowRoot.Margin = WindowState == WindowState.Maximized && !_isFullscreen
            ? new Thickness(7)
            : new Thickness(0);
        MaxRestoreBtn.Content = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
    }

    private string? LoadLastFolder()
    {
        try
        {
            if (!File.Exists(_configPath)) return null;
            return JsonSerializer.Deserialize<string>(File.ReadAllText(_configPath));
        }
        catch { return null; }
    }

    private void SaveLastFolder(string path)
    {
        try { File.WriteAllText(_configPath, JsonSerializer.Serialize(path)); }
        catch { }
    }

    private async void OnOpenFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Выберите папку с фото и видео" };
        var startDir = !string.IsNullOrEmpty(_baseRoot) ? _baseRoot : _root;
        if (Directory.Exists(startDir)) dialog.InitialDirectory = startDir;
        if (dialog.ShowDialog(this) != true) return;

        SaveLastFolder(dialog.FolderName);
        await LoadFolderAsync(dialog.FolderName);
    }

    private async void OnFavFolderToggle(object sender, RoutedEventArgs e)
    {
        if (_suppressFavEvent || !IsInitialized) return;
        var baseDir = !string.IsNullOrEmpty(_baseRoot) ? _baseRoot : _root;
        if (string.IsNullOrEmpty(baseDir))
        {
            _suppressFavEvent = true;
            FavFolderToggle.IsChecked = false;
            _suppressFavEvent = false;
            return;
        }

        if (FavFolderToggle.IsChecked == true)
        {
            var favDir = Path.Combine(baseDir, ScannerService.FavoritesFolder);
            if (!Directory.Exists(favDir))
            {
                _suppressFavEvent = true;
                FavFolderToggle.IsChecked = false;
                _suppressFavEvent = false;
                Status.Text = "Папка _FAVORITES пока пуста (нажмите F при просмотре)";
                return;
            }
            await LoadFolderAsync(favDir, isFavoritesView: true);
        }
        else
        {
            await LoadFolderAsync(baseDir, isFavoritesView: false);
        }
    }

    private async Task LoadFolderAsync(string path, bool isFavoritesView = false)
    {
        _scan?.Cancel();
        var cts = _scan = new CancellationTokenSource();
        _root = path;
        if (!isFavoritesView)
        {
            _baseRoot = path;
            _suppressFavEvent = true;
            FavFolderToggle.IsChecked = false;
            _suppressFavEvent = false;
        }

        _all.Clear();
        _isScanning = true;
        CloseViewer();
        ShowView(new List<MediaItem>());
        FilterBar.Reset();
        FolderPanel.Reset();
        EmptyText.Text = "Сканирую папку…";
        Status.Text = $"Сканирую: {path}";

        var stopwatch = Stopwatch.StartNew();
        var isFirstBatch = true;

        var progress = new Progress<List<MediaItem>>(batch =>
        {
            if (cts.IsCancellationRequested) return;
            _all.AddRange(batch);
            if (isFirstBatch && stopwatch.ElapsedMilliseconds > 120)
            {
                isFirstBatch = false;
                _ = ApplyFilterAsync(keepScroll: true);
            }
            else
            {
                UpdateStatus();
            }
        });

        try
        {
            var items = await ScannerService.ScanAsync(path, progress, cts.Token);

            if (cts.IsCancellationRequested) return;
            _all = items;
            _isScanning = false;

            var catalog = await Task.Run(() => MediaFilter.BuildCatalog(items, path), cts.Token);
            if (cts.IsCancellationRequested) return;
            FilterBar.SetCatalog(catalog);
            FolderPanel.SetFolders(catalog.Folders);

            await ApplyFilterAsync(keepScroll: !isFirstBatch);
        }
        catch (OperationCanceledException) { }
    }
}
