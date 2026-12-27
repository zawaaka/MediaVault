using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Shell;
using MediaVault.Models;
using MediaVault.Services;

namespace MediaVault.Views;

/// <summary>Открытие просмотрщика, полный экран F11, листание (Стрелки и A/D), поворот (Q/E), зум (X/C) и хоткеи.</summary>
public partial class MainWindow
{
    private int _index;
    private bool _moving;
    private bool _rowsDirty;
    private bool _isFullscreen;
    private WindowState _prevState;
    private ResizeMode _prevResize;
    private double _prevLeft, _prevTop, _prevWidth, _prevHeight;

    private void InitViewer()
    {
        Viewer.PreviousRequested += () => Step(-1);
        Viewer.NextRequested += () => Step(1);
        Viewer.CloseRequested += CloseViewer;
        Viewer.ToGalleryRequested += SwitchToFullGallery;
        Viewer.FavoriteRequested += () => MoveCurrent(ScannerService.FavoritesFolder);
        Viewer.TrashRequested += () => MoveCurrent(ScannerService.TrashFolder);
        Viewer.RevealRequested += Reveal;
        Viewer.FullscreenRequested += ToggleFullscreen;
    }

    public void ToggleFullscreen()
    {
        var scroll = FindScrollViewer(Gallery);
        var savedOffset = scroll?.VerticalOffset ?? 0;
        _suppressGalleryResize = true;

        try
        {
            var chrome = WindowChrome.GetWindowChrome(this);
            if (!_isFullscreen)
            {
                _prevState = WindowState;
                _prevResize = ResizeMode;
                _prevLeft = Left;
                _prevTop = Top;
                _prevWidth = Width;
                _prevHeight = Height;

                _isFullscreen = true;
                TitleBarRow.Height = new GridLength(0);
                if (chrome != null)
                {
                    chrome.CaptionHeight = 0;
                    chrome.ResizeBorderThickness = new Thickness(0);
                }
                WindowRoot.Margin = new Thickness(0);

                if (WindowState == WindowState.Maximized)
                {
                    Left = 0;
                    Top = 0;
                    Width = SystemParameters.PrimaryScreenWidth;
                    Height = SystemParameters.PrimaryScreenHeight;
                    WindowState = WindowState.Normal;
                }
                WindowStyle = WindowStyle.None;
                ResizeMode = ResizeMode.NoResize;
                Topmost = true;
                WindowState = WindowState.Maximized;
                Topmost = false;
            }
            else
            {
                _isFullscreen = false;
                TitleBarRow.Height = new GridLength(34);
                if (chrome != null)
                {
                    chrome.CaptionHeight = 34;
                    chrome.ResizeBorderThickness = new Thickness(6);
                }

                WindowState = WindowState.Normal;
                WindowStyle = WindowStyle.SingleBorderWindow;
                ResizeMode = _prevResize;
                WindowState = _prevState;
                if (_prevState == WindowState.Normal)
                {
                    Left = _prevLeft;
                    Top = _prevTop;
                    Width = _prevWidth;
                    Height = _prevHeight;
                }
                SyncWindowChromeState();
            }
        }
        finally
        {
            _suppressGalleryResize = false;
            if (scroll != null && Math.Abs(scroll.VerticalOffset - savedOffset) > 1)
                scroll.ScrollToVerticalOffset(savedOffset);
        }
    }

    private void OnCardClick(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not Button { DataContext: MediaItem item }) return;
        _index = _view.IndexOf(item);
        if (_index < 0) return;
        Viewer.Visibility = Visibility.Visible;
        Viewer.Focus();
        ShowCurrent();
    }

    private void ShowCurrent() => Viewer.Show(_view[_index], _index + 1, _view.Count);

    private void Step(int delta)
    {
        if (_moving) return;
        var next = _index + delta;
        if (next < 0 || next >= _view.Count) return;
        _index = next;
        ShowCurrent();
    }

    private void SwitchToFullGallery()
    {
        if (_moving) return;
        _startupFile = null;
        Viewer.SetOpenedFromExplorer(false);
        CloseViewer();
    }

    private void CloseViewer()
    {
        if (_moving) return;

        if (!string.IsNullOrEmpty(_startupFile))
        {
            Viewer.Release();
            Close();
            return;
        }

        Viewer.Release();
        Viewer.Visibility = Visibility.Collapsed;

        if (_rowsDirty)
        {
            var scroll = FindScrollViewer(Gallery);
            var offset = scroll?.VerticalOffset ?? 0;
            RebuildRows();
            scroll?.ScrollToVerticalOffset(offset);
            Gallery.UpdateLayout();
            _rowsDirty = false;
        }
        var row = _index / _columns;
        if (row < _rows.Count) Gallery.ScrollIntoView(_rows[row]);
    }

    private async void MoveCurrent(string bucket)
    {
        if (_moving || _index >= _view.Count) return;
        var item = _view[_index];
        var targetRoot = !string.IsNullOrEmpty(_baseRoot) ? _baseRoot : _root;
        _moving = true;
        Viewer.Release();
        try
        {
            await FileActionService.MoveAsync(item.FullPath, targetRoot, bucket);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _moving = false;
            MessageBox.Show(this, ex.Message, "Не удалось переместить файл");
            ShowCurrent();
            return;
        }
        _moving = false;

        _all.Remove(item);
        _view.RemoveAt(_index);
        _rowsDirty = true;
        UpdateStatus();

        if (_view.Count == 0) { CloseViewer(); return; }
        _index = Math.Min(_index, _view.Count - 1);
        ShowCurrent();
    }

    private void Reveal()
    {
        if (_index < _view.Count) FileActionService.RevealInExplorer(_view[_index].FullPath);
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F11)
        {
            ToggleFullscreen();
            e.Handled = true;
            return;
        }

        if (Viewer.Visibility != Visibility.Visible) return;

        var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        switch (e.Key)
        {
            case Key.Left when !ctrl && Viewer.IsCurrentVideo: Viewer.SeekRelative(-5); break;
            case Key.Right when !ctrl && Viewer.IsCurrentVideo: Viewer.SeekRelative(5); break;
            case Key.Left:
            case Key.A when !ctrl:
                Step(-1);
                break;
            case Key.Right:
            case Key.D when !ctrl:
                Step(1);
                break;
            case Key.Q when !ctrl: Viewer.RotatePhoto(-90); break;
            case Key.E when ctrl: Reveal(); break;
            case Key.E when !ctrl: Viewer.RotatePhoto(90); break;
            case Key.X when !ctrl: Viewer.ZoomCenter(1.0 / 1.25); break;
            case Key.C when !ctrl: Viewer.ZoomCenter(1.25); break;
            case Key.Escape when _isFullscreen: ToggleFullscreen(); break;
            case Key.Escape: CloseViewer(); break;
            case Key.G when !ctrl && !string.IsNullOrEmpty(_startupFile): SwitchToFullGallery(); break;
            case Key.Space: Viewer.TogglePlay(); break;
            case Key.M: Viewer.ToggleMute(); break;
            case Key.V when !ctrl: Viewer.ToggleCinema(); break;
            case Key.J: Viewer.SeekRelative(-5); break;
            case Key.L: Viewer.SeekRelative(5); break;
            case Key.F when !ctrl && !e.IsRepeat: MoveCurrent(ScannerService.FavoritesFolder); break;
            case Key.Delete when !e.IsRepeat: MoveCurrent(ScannerService.TrashFolder); break;
            case Key.F or Key.Delete or Key.Tab or Key.Enter: break;
            default: return;
        }
        e.Handled = true;
    }
}
