using System.Windows;
using System.Windows.Controls;
using MediaVault.Models;
using MediaVault.Services;

namespace MediaVault.Controls;

/// <summary>Image, который лениво грузит превью и отменяет запрос, когда карточка уходит с экрана.</summary>
public sealed class ThumbnailImage : Image
{
    private CancellationTokenSource? _cts;

    public ThumbnailImage()
    {
        DataContextChanged += (_, _) => Reload();
        Loaded += (_, _) => Reload();
        Unloaded += (_, _) => { _cts?.Cancel(); Source = null; };
    }

    private async void Reload()
    {
        _cts?.Cancel();
        Source = null;
        if (!IsLoaded || DataContext is not MediaItem item) return;

        var service = ShellThumbnailService.Instance;
        if (service.TryGetCached(item.FullPath) is { } cached) { Source = cached; return; }

        var cts = _cts = new CancellationTokenSource();
        try
        {
            await Task.Delay(60, cts.Token); // при быстрой прокрутке диск не трогаем
            var image = await service.GetAsync(item.FullPath, cts.Token);
            if (!cts.IsCancellationRequested) Source = image;
        }
        catch (OperationCanceledException) { }
    }
}
