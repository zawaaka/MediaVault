using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MediaVault.Models;

namespace MediaVault.Views;

/// <summary>Полноэкранный просмотрщик фото и видео с точной перемоткой по клику и перетаскиванию.</summary>
public partial class ViewerControl : UserControl
{
    private static readonly SolidColorBrush NormalBackdrop = new(Color.FromArgb(0xEE, 0x09, 0x09, 0x0D));
    private static readonly SolidColorBrush CinemaBackdrop = new(Color.FromArgb(0xFF, 0x00, 0x00, 0x00));
    private static readonly SolidColorBrush ActivePill = new(Color.FromRgb(0x6C, 0x5C, 0xE7));
    private static readonly SolidColorBrush IdlePill = new(Color.FromRgb(0x23, 0x23, 0x2B));

    private static readonly double[] Speeds = { 1.0, 1.5, 2.0, 0.5 };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private readonly DispatcherTimer _hudHideTimer = new() { Interval = TimeSpan.FromSeconds(1.8) };
    private readonly DispatcherTimer _badgeTimer = new() { Interval = TimeSpan.FromMilliseconds(1100) };

    private CancellationTokenSource? _load;
    private string _currentPath = "";
    private bool _playing;
    private bool _draggingTimeline;
    private long _ignoreSyncUntilTick;
    private bool _loop = true;
    private bool _cinemaMode;
    private int _speedIndex;
    private double _lastVolume = 0.85;

    private bool _panning;
    private Point _panOrigin;
    private Point _panStartOffset;

    public bool IsCurrentVideo => Video.Visibility == Visibility.Visible;

    public event Action? PreviousRequested;
    public event Action? NextRequested;
    public event Action? CloseRequested;
    public event Action? ToGalleryRequested;
    public event Action? FavoriteRequested;
    public event Action? TrashRequested;
    public event Action? RevealRequested;
    public event Action? FullscreenRequested;

    public ViewerControl()
    {
        InitializeComponent();
        _timer.Tick += (_, _) => SyncTimeline();
        _hudHideTimer.Tick += (_, _) => SetHudVisible(false);
        _badgeTimer.Tick += (_, _) => { _badgeTimer.Stop(); HudBadge.Visibility = Visibility.Collapsed; };
        UpdateLoopButton();
    }

    public void SetOpenedFromExplorer(bool fromExplorer)
    {
        GalleryBtn.Visibility = fromExplorer ? Visibility.Visible : Visibility.Collapsed;
    }

    public void SetFullscreenState(bool isFullscreen)
    {
        TopBar.Margin = isFullscreen ? new Thickness(0) : new Thickness(0, 34, 0, 0);
        TopHotZone.Height = isFullscreen ? 64 : 96;
        HudBadge.Margin = isFullscreen ? new Thickness(0, 64, 0, 0) : new Thickness(0, 96, 0, 0);
    }

    public async void Show(MediaItem item, int index, int total)
    {
        _load?.Cancel();
        var cts = _load = new CancellationTokenSource();
        _currentPath = item.FullPath;
        Caption.Text = $"{index} из {total}  ·  {item.Name}  ·  {item.SizeText}";
        StopVideo();
        Photo.Source = null;
        ResetTransform();
        Photo.Visibility = Visibility.Collapsed;
        Video.Visibility = Visibility.Collapsed;
        VideoBar.Visibility = Visibility.Collapsed;
        SetPhotoButtonsVisible(false);

        if (item.IsVideo)
        {
            Video.Visibility = Visibility.Visible;
            VideoBar.Visibility = Visibility.Visible;
            Video.Source = new Uri(item.FullPath);
            Video.Volume = VolumeSlider.Value;
            Video.SpeedRatio = Speeds[_speedIndex];
            Video.Play();
            _playing = true;
            PlayBtn.Content = "⏸";
            _timer.Start();
            return;
        }

        var bmp = await LoadBitmapAsync(item.FullPath, cts.Token);
        if (cts.IsCancellationRequested) return;
        if (bmp is null)
        {
            Caption.Text += "  ·  формат не поддерживается встроенным просмотром (нажмите «Плеер ОС»)";
            TopBar.Visibility = Visibility.Visible;
            return;
        }
        Photo.Source = bmp;
        Photo.Visibility = Visibility.Visible;
        SetPhotoButtonsVisible(true);
    }

    private void SetPhotoButtonsVisible(bool visible)
    {
        var vis = visible ? Visibility.Visible : Visibility.Collapsed;
        ZoomOutBtn.Visibility = vis;
        ZoomInBtn.Visibility = vis;
        RotateLeftBtn.Visibility = vis;
        RotateRightBtn.Visibility = vis;
    }

    private static Task<BitmapSource?> LoadBitmapAsync(string path, CancellationToken ct)
    {
        return Task.Run<BitmapSource?>(() =>
        {
            try
            {
                if (ct.IsCancellationRequested || !File.Exists(path)) return null;
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.StreamSource = stream;
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }
            catch { return null; }
        }, ct);
    }

    public void Release()
    {
        _load?.Cancel();
        StopVideo();
        Photo.Source = null;
        ResetTransform();
        _hudHideTimer.Stop();
        Cursor = null;
    }

    public void RotatePhoto(double deltaDegrees)
    {
        if (Photo.Visibility != Visibility.Visible) return;
        var next = (PhotoRotate.Angle + deltaDegrees) % 360;
        if (next < 0) next += 360;
        PhotoRotate.Angle = next;
        PhotoTranslate.X = 0;
        PhotoTranslate.Y = 0;
        ShowHudBadge($"🔄 Поворот: {next:0}°");
    }

    public void ZoomCenter(double factor)
    {
        if (Photo.Visibility != Visibility.Visible) return;
        var oldScale = PhotoScale.ScaleX;
        var nextScale = Math.Clamp(oldScale * factor, 1.0, 6.0);
        if (nextScale <= 1.02)
        {
            ResetZoom();
            ShowHudBadge("🔍 1.0x");
            return;
        }

        var ratio = nextScale / oldScale;
        PhotoTranslate.X *= ratio;
        PhotoTranslate.Y *= ratio;
        PhotoScale.ScaleX = nextScale;
        PhotoScale.ScaleY = nextScale;
        ShowHudBadge($"🔍 {nextScale:0.0}x");
    }

    public void TogglePlay()
    {
        if (Video.Visibility != Visibility.Visible) return;
        if (_playing) { Video.Pause(); PlayBtn.Content = "▶"; }
        else { Video.Play(); PlayBtn.Content = "⏸"; }
        _playing = !_playing;
    }

    public void ToggleCinema()
    {
        _cinemaMode = !_cinemaMode;
        Background = _cinemaMode ? CinemaBackdrop : NormalBackdrop;
        CinemaBtn.Background = _cinemaMode ? ActivePill : IdlePill;
        ShowHudBadge(_cinemaMode ? "🎬 Кинорежим: ВКЛ" : "🎬 Кинорежим: ВЫКЛ");
    }

    public void ToggleMute()
    {
        if (Video.Visibility != Visibility.Visible) return;
        if (VolumeSlider.Value > 0.001)
        {
            _lastVolume = VolumeSlider.Value;
            VolumeSlider.Value = 0;
            ShowHudBadge("🔇 Звук выкл.");
        }
        else
        {
            VolumeSlider.Value = _lastVolume > 0.05 ? _lastVolume : 0.85;
            ShowHudBadge($"🔊 Звук: {(int)(VolumeSlider.Value * 100)}%");
        }
    }

    public void SeekRelative(double seconds)
    {
        if (Video.Visibility != Visibility.Visible || !Video.NaturalDuration.HasTimeSpan) return;
        var max = Video.NaturalDuration.TimeSpan.TotalSeconds;
        var target = Math.Clamp(Video.Position.TotalSeconds + seconds, 0, max);
        SeekToSeconds(target);
        ShowHudBadge(seconds > 0 ? $"⏩ +{seconds:0} сек" : $"⏪ {seconds:0} сек");
    }

    private void SeekToSeconds(double seconds)
    {
        if (!Video.NaturalDuration.HasTimeSpan) return;
        var total = Video.NaturalDuration.TimeSpan;
        var clamped = Math.Clamp(seconds, 0, total.TotalSeconds);
        _ignoreSyncUntilTick = Environment.TickCount64 + 450;
        Timeline.Value = clamped;
        TimeText.Text = $"{FormatTime(TimeSpan.FromSeconds(clamped))} / {FormatTime(total)}";
        Video.Position = TimeSpan.FromSeconds(clamped);
    }

    private void StopVideo()
    {
        _timer.Stop();
        _playing = false;
        _draggingTimeline = false;
        Video.Stop();
        Video.Source = null;
        Timeline.Value = 0;
        TimeText.Text = "";
    }

    private void OnMediaOpened(object sender, RoutedEventArgs e)
    {
        if (!Video.NaturalDuration.HasTimeSpan) return;
        var total = Video.NaturalDuration.TimeSpan;
        Timeline.Maximum = total.TotalSeconds;
        if (total.TotalSeconds <= 60 && !_loop)
        {
            _loop = true;
            UpdateLoopButton();
        }
        SyncTimeline();
    }

    private void OnMediaEnded(object sender, RoutedEventArgs e)
    {
        if (_loop)
        {
            Video.Position = TimeSpan.Zero;
            Video.Play();
            _playing = true;
            PlayBtn.Content = "⏸";
            return;
        }
        _timer.Stop();
        _playing = false;
        PlayBtn.Content = "▶";
    }

    private void SyncTimeline()
    {
        if (_draggingTimeline || Environment.TickCount64 < _ignoreSyncUntilTick || !Video.NaturalDuration.HasTimeSpan)
            return;
        var pos = Video.Position;
        var total = Video.NaturalDuration.TimeSpan;
        Timeline.Value = pos.TotalSeconds;
        TimeText.Text = $"{FormatTime(pos)} / {FormatTime(total)}";
    }

    private static string FormatTime(TimeSpan t) =>
        t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"mm\:ss");

    private double GetSecondsFromMouse(MouseEventArgs e)
    {
        var width = Timeline.ActualWidth;
        if (width <= 1 || Timeline.Maximum <= 0) return 0;
        var ratio = Math.Clamp(e.GetPosition(Timeline).X / width, 0.0, 1.0);
        return ratio * Timeline.Maximum;
    }

    private void OnTimelineMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!Video.NaturalDuration.HasTimeSpan) return;
        _draggingTimeline = true;
        Timeline.CaptureMouse();
        var sec = GetSecondsFromMouse(e);
        Timeline.Value = sec;
        TimeText.Text = $"{FormatTime(TimeSpan.FromSeconds(sec))} / {FormatTime(Video.NaturalDuration.TimeSpan)}";
        e.Handled = true;
    }

    private void OnTimelineMouseMove(object sender, MouseEventArgs e)
    {
        if (!_draggingTimeline || !Video.NaturalDuration.HasTimeSpan) return;
        var sec = GetSecondsFromMouse(e);
        Timeline.Value = sec;
        TimeText.Text = $"{FormatTime(TimeSpan.FromSeconds(sec))} / {FormatTime(Video.NaturalDuration.TimeSpan)}";
        e.Handled = true;
    }

    private void OnTimelineMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_draggingTimeline) return;
        _draggingTimeline = false;
        if (Timeline.IsMouseCaptured) Timeline.ReleaseMouseCapture();
        var sec = GetSecondsFromMouse(e);
        SeekToSeconds(sec);
        e.Handled = true;
    }

    private void OnVolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (Video == null || MuteBtn == null) return;
        Video.Volume = e.NewValue;
        MuteBtn.Content = e.NewValue <= 0.001 ? "🔇" : e.NewValue < 0.5 ? "🔉" : "🔊";
    }

    private void OnZoomOut(object sender, RoutedEventArgs e) => ZoomCenter(1.0 / 1.25);
    private void OnZoomIn(object sender, RoutedEventArgs e) => ZoomCenter(1.25);
    private void OnRotateLeft(object sender, RoutedEventArgs e) => RotatePhoto(-90);
    private void OnRotateRight(object sender, RoutedEventArgs e) => RotatePhoto(90);
    private void OnToggleMute(object sender, RoutedEventArgs e) => ToggleMute();
    private void OnToggleCinema(object sender, RoutedEventArgs e) => ToggleCinema();
    private void OnToggleFullscreen(object sender, RoutedEventArgs e) => FullscreenRequested?.Invoke();

    private void OnToggleLoop(object sender, RoutedEventArgs e)
    {
        _loop = !_loop;
        UpdateLoopButton();
        ShowHudBadge(_loop ? "🔁 Повтор: ВКЛ" : "➡ Повтор: ВЫКЛ");
    }

    private void UpdateLoopButton()
    {
        LoopBtn.Background = _loop ? ActivePill : IdlePill;
    }

    private void OnCycleSpeed(object sender, RoutedEventArgs e)
    {
        _speedIndex = (_speedIndex + 1) % Speeds.Length;
        var speed = Speeds[_speedIndex];
        Video.SpeedRatio = speed;
        SpeedBtn.Content = $"{speed:0.0}x";
        ShowHudBadge($"⚡ Скорость: {speed:0.0}x");
    }

    private void ResetTransform()
    {
        PhotoRotate.Angle = 0;
        ResetZoom();
    }

    private void ResetZoom()
    {
        PhotoScale.ScaleX = 1;
        PhotoScale.ScaleY = 1;
        PhotoTranslate.X = 0;
        PhotoTranslate.Y = 0;
    }

    private void OnStageMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (Video.Visibility == Visibility.Visible)
        {
            var step = e.Delta > 0 ? 0.05 : -0.05;
            VolumeSlider.Value = Math.Clamp(VolumeSlider.Value + step, 0, 1);
            ShowHudBadge($"🔊 Громкость: {(int)Math.Round(VolumeSlider.Value * 100)}%");
            e.Handled = true;
            return;
        }

        if (Photo.Visibility == Visibility.Visible)
        {
            var oldScale = PhotoScale.ScaleX;
            var factor = e.Delta > 0 ? 1.18 : 1.0 / 1.18;
            var nextScale = Math.Clamp(oldScale * factor, 1.0, 6.0);
            if (nextScale <= 1.02)
            {
                ResetZoom();
            }
            else
            {
                var cursor = e.GetPosition(MediaStage);
                var center = new Point(MediaStage.ActualWidth * 0.5, MediaStage.ActualHeight * 0.5);
                var dx = cursor.X - center.X;
                var dy = cursor.Y - center.Y;
                var ratio = nextScale / oldScale;

                PhotoTranslate.X = dx - (dx - PhotoTranslate.X) * ratio;
                PhotoTranslate.Y = dy - (dy - PhotoTranslate.Y) * ratio;
                PhotoScale.ScaleX = nextScale;
                PhotoScale.ScaleY = nextScale;
                ShowHudBadge($"🔍 {nextScale:0.0}x");
            }
            e.Handled = true;
        }
    }

    private void OnStageMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            if (Video.Visibility == Visibility.Visible)
                FullscreenRequested?.Invoke();
            else if (Photo.Visibility == Visibility.Visible)
                ResetTransform();
            return;
        }

        if (Photo.Visibility == Visibility.Visible && PhotoScale.ScaleX > 1.02)
        {
            _panning = true;
            _panOrigin = e.GetPosition(MediaStage);
            _panStartOffset = new Point(PhotoTranslate.X, PhotoTranslate.Y);
            MediaStage.CaptureMouse();
        }
    }

    private void OnStageMouseMove(object sender, MouseEventArgs e)
    {
        if (!_panning) return;
        var pos = e.GetPosition(MediaStage);
        PhotoTranslate.X = _panStartOffset.X + (pos.X - _panOrigin.X);
        PhotoTranslate.Y = _panStartOffset.Y + (pos.Y - _panOrigin.Y);
    }

    private void OnStageMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_panning) return;
        _panning = false;
        MediaStage.ReleaseMouseCapture();
    }

    private void OnHotZoneMouseEnter(object sender, MouseEventArgs e)
    {
        TopBar.Visibility = Visibility.Visible;
        SetHudVisible(true);
    }

    private void OnViewerMouseMove(object sender, MouseEventArgs e)
    {
        var pos = e.GetPosition(this);
        var isNearTop = pos.Y <= TopHotZone.Height || TopBar.IsMouseOver;
        if (isNearTop)
            TopBar.Visibility = Visibility.Visible;
        else if (!TopBar.IsMouseOver)
            TopBar.Visibility = Visibility.Collapsed;

        SetHudVisible(true, keepTopBar: isNearTop);
    }

    private void OnViewerMouseLeave(object sender, MouseEventArgs e) => _hudHideTimer.Start();

    private void SetHudVisible(bool visible, bool keepTopBar = false)
    {
        if (visible)
        {
            Cursor = null;
            if (keepTopBar) TopBar.Visibility = Visibility.Visible;
            PrevBtn.Visibility = Visibility.Visible;
            NextBtn.Visibility = Visibility.Visible;
            if (Video.Visibility == Visibility.Visible)
                VideoBar.Visibility = Visibility.Visible;
            _hudHideTimer.Stop();
            _hudHideTimer.Start();
        }
        else if (!_draggingTimeline && !_panning && !TopBar.IsMouseOver)
        {
            _hudHideTimer.Stop();
            TopBar.Visibility = Visibility.Collapsed;
            PrevBtn.Visibility = Visibility.Collapsed;
            NextBtn.Visibility = Visibility.Collapsed;
            VideoBar.Visibility = Visibility.Collapsed;
            Cursor = Cursors.None;
        }
    }

    private void ShowHudBadge(string text)
    {
        HudBadgeText.Text = text;
        HudBadge.Visibility = Visibility.Visible;
        _badgeTimer.Stop();
        _badgeTimer.Start();
    }

    private void OnPlayPause(object sender, RoutedEventArgs e) => TogglePlay();
    private void OnPrev(object sender, RoutedEventArgs e) => PreviousRequested?.Invoke();
    private void OnNext(object sender, RoutedEventArgs e) => NextRequested?.Invoke();
    private void OnToGallery(object sender, RoutedEventArgs e) => ToGalleryRequested?.Invoke();
    private void OnClose(object sender, RoutedEventArgs e) => CloseRequested?.Invoke();
    private void OnFav(object sender, RoutedEventArgs e) => FavoriteRequested?.Invoke();
    private void OnTrash(object sender, RoutedEventArgs e) => TrashRequested?.Invoke();
    private void OnReveal(object sender, RoutedEventArgs e) => RevealRequested?.Invoke();

    private void OnExternal(object sender, RoutedEventArgs e)
    {
        if (File.Exists(_currentPath))
            Process.Start(new ProcessStartInfo(_currentPath) { UseShellExecute = true });
    }
}
