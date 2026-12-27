using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MediaVault.Models;
using MediaVault.Services;

namespace MediaVault.Views;

/// <summary>Фильтры, сортировка и стабильная раскладка виртуализированной сетки без скачков.</summary>
public partial class MainWindow
{
    private const double CellWidth = 268;
    private const double RowHeight = 246;

    private readonly DispatcherTimer _searchDelay = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private List<MediaItem> _view = new();
    private List<MediaRow> _rows = new();
    private SortMode _sort = SortMode.Newest;
    private int _columns;
    private int _seed;
    private int _filterVersion;
    private bool _isScanning;
    private bool _suppressGalleryResize;

    private void InitGallery()
    {
        _searchDelay.Tick += async (_, _) => { _searchDelay.Stop(); await ApplyFilterAsync(); };
        FilterBar.Changed += async () => await ApplyFilterAsync();
        FilterBar.ResetAllRequested += () => FolderPanel.Reset();
        FolderPanel.SelectionChanged += async () => await ApplyFilterAsync();
    }

    private void OnGalleryPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        var scroll = FindScrollViewer(Gallery);
        if (scroll == null) return;

        // Фиксированный мягкий шаг (~полряда карточек за щелчок колеса) вместо системного прыжка на 3 строки
        var delta = -Math.Sign(e.Delta) * (RowHeight * 0.55);
        scroll.ScrollToVerticalOffset(Math.Clamp(scroll.VerticalOffset + delta, 0, scroll.ScrollableHeight));
        e.Handled = true;
    }

    private int CalculateColumns()
    {
        var width = Gallery.ActualWidth;
        if (width <= 100)
        {
            Gallery.UpdateLayout();
            width = Gallery.ActualWidth;
        }
        if (width <= 100)
            width = Math.Max(600, SystemParameters.WorkArea.Width - (FoldersToggle.IsChecked == true ? 304 : 24));

        return Math.Max(1, (int)((width - 36) / CellWidth));
    }

    private async Task ApplyFilterAsync(bool keepScroll = false)
    {
        var version = ++_filterVersion;
        var kind = TabPhoto.IsChecked == true ? MediaKind.Photo
            : TabVideo.IsChecked == true ? MediaKind.Video : (MediaKind?)null;

        var options = new FilterOptions(
            kind,
            Search.Text.Trim(),
            _sort,
            _seed,
            _root.Length,
            FolderPanel.SelectedFolder,
            FilterBar.SelectedYear,
            FilterBar.SelectedExtension,
            FilterBar.SelectedMinSize);

        var count = options.AdvancedCount;
        FiltersToggle.Content = count > 0 ? $"⚙ Фильтры ({count})" : "⚙ Фильтры";

        var snapshot = _all.ToArray();
        var result = await Task.Run(() => MediaFilter.Apply(snapshot, options));
        if (version != _filterVersion) return;
        if (!keepScroll && Viewer.Visibility == Visibility.Visible) CloseViewer();
        ShowView(result, keepScroll);
    }

    private void ShowView(List<MediaItem> items, bool keepScroll = false)
    {
        var scroll = keepScroll ? FindScrollViewer(Gallery) : null;
        var offset = scroll?.VerticalOffset ?? 0;

        _view = items;
        if (_columns <= 0) _columns = CalculateColumns();
        RebuildRows();

        if (keepScroll) scroll?.ScrollToVerticalOffset(offset);
        else FindScrollViewer(Gallery)?.ScrollToTop();
        UpdateStatus();
    }

    private void UpdateStatus()
    {
        if (!_isScanning)
        {
            EmptyText.Text = _all.Count == 0 ? "В этой папке нет фото и видео" : "Ничего не найдено";
            if (_root.Length == 0) EmptyText.Text = "Откройте папку с фото и видео";
        }
        EmptyText.Visibility = _view.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        var scanTag = _isScanning ? " (сканирую…)" : "";
        Status.Text = $"Показано: {_view.Count:N0} из {_all.Count:N0}{scanTag}   {_root}";
    }

    private void RebuildRows()
    {
        if (_view.Count == 0)
        {
            _rows = new List<MediaRow>();
            Gallery.ItemsSource = _rows;
            return;
        }

        var cols = _columns > 0 ? _columns : CalculateColumns();
        var rows = new List<MediaRow>(_view.Count / cols + 1);
        for (var i = 0; i < _view.Count; i += cols)
        {
            var items = new MediaItem[Math.Min(cols, _view.Count - i)];
            _view.CopyTo(i, items, 0, items.Length);
            rows.Add(new MediaRow(items));
        }
        _rows = rows;
        Gallery.ItemsSource = _rows;
    }

    private void OnGallerySizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_suppressGalleryResize || !e.WidthChanged || e.NewSize.Width < 100) return;

        var columns = Math.Max(1, (int)((e.NewSize.Width - 36) / CellWidth));
        if (columns == _columns) return;

        var oldCols = _columns > 0 ? _columns : columns;
        var scroll = FindScrollViewer(Gallery);
        var currentOffset = scroll?.VerticalOffset ?? 0;
        var firstItem = (int)(currentOffset / RowHeight) * oldCols;
        _columns = columns;

        if (_view.Count == 0) return;
        RebuildRows();
        scroll?.ScrollToVerticalOffset((firstItem / columns) * RowHeight);
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is ScrollViewer viewer) return viewer;
            if (FindScrollViewer(child) is { } nested) return nested;
        }
        return null;
    }

    private async void OnFilterChanged(object sender, RoutedEventArgs e)
    {
        if (IsInitialized) await ApplyFilterAsync();
    }

    private async void OnSortChanged(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized) return;
        _sort = sender == SortOldest ? SortMode.Oldest
            : sender == SortLargest ? SortMode.Largest
            : sender == SortSmallest ? SortMode.Smallest : SortMode.Newest;
        await ApplyFilterAsync();
    }

    private async void OnShuffle(object sender, RoutedEventArgs e)
    {
        _sort = SortMode.Shuffle;
        _seed = Random.Shared.Next();
        SortNewest.IsChecked = SortOldest.IsChecked = SortLargest.IsChecked = SortSmallest.IsChecked = false;
        await ApplyFilterAsync();
    }

    private void OnFiltersToggle(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized) return;
        FilterBar.Visibility = FiltersToggle.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnFoldersToggle(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized) return;
        var show = FoldersToggle.IsChecked == true;
        FolderPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        FolderColumn.Width = show ? new GridLength(280) : new GridLength(0);
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        SearchHint.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _searchDelay.Stop();
        _searchDelay.Start();
    }
}
