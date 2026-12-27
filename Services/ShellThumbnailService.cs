using System.Windows.Media.Imaging;

namespace MediaVault.Services;

/// <summary>Превью через Windows Shell: ограничение потоков + LRU-кэш.</summary>
public sealed class ShellThumbnailService
{
    public static ShellThumbnailService Instance { get; } = new();

    public const int CardSize = 220;
    private const int Capacity = 250;

    // 3 параллельных чтения: HDD не захлёбывается случайным доступом.
    private readonly SemaphoreSlim _gate = new(3);
    private readonly Dictionary<string, LinkedListNode<(string Path, BitmapSource Image)>> _map = new();
    private readonly LinkedList<(string Path, BitmapSource Image)> _lru = new();
    private readonly object _sync = new();

    public BitmapSource? TryGetCached(string path)
    {
        lock (_sync)
        {
            if (!_map.TryGetValue(path, out var node)) return null;
            _lru.Remove(node);
            _lru.AddFirst(node);
            return node.Value.Image;
        }
    }

    public async Task<BitmapSource?> GetAsync(string path, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            ct.ThrowIfCancellationRequested();
            var cached = TryGetCached(path);
            if (cached is not null) return cached;

            var image = await LoadAsync(path, CardSize);
            if (image is not null) Store(path, image);
            return image;
        }
        finally { _gate.Release(); }
    }

    /// <summary>Разовая загрузка без кэша (используется и просмотрщиком).</summary>
    public static Task<BitmapSource?> LoadAsync(string path, int size)
    {
        var tcs = new TaskCompletionSource<BitmapSource?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { tcs.SetResult(ShellInterop.GetThumbnail(path, size)); }
            catch { tcs.SetResult(null); } // битый файл или сбойный кодек: карточка без превью
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return tcs.Task;
    }

    private void Store(string path, BitmapSource image)
    {
        lock (_sync)
        {
            if (_map.ContainsKey(path)) return;
            _map[path] = _lru.AddFirst((path, image));
            while (_map.Count > Capacity)
            {
                _map.Remove(_lru.Last!.Value.Path);
                _lru.RemoveLast();
            }
        }
    }
}
