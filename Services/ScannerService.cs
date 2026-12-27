using System.IO;
using MediaVault.Models;

namespace MediaVault.Services;

/// <summary>Быстрое асинхронное сканирование папок с потоковой отдачей первых результатов.</summary>
public static class ScannerService
{
    public const string FavoritesFolder = "_FAVORITES";
    public const string TrashFolder = "_TRASH";

    public static MediaItem? TryCreateItem(string filePath)
    {
        var kind = MediaItem.KindOf(filePath);
        if (kind is null) return null;

        try
        {
            var info = new FileInfo(filePath);
            if (!info.Exists) return null;
            return new MediaItem(info.FullName, kind.Value, info.Length, info.LastWriteTimeUtc.Ticks);
        }
        catch { return null; }
    }

    public static Task<List<MediaItem>> ScanAsync(
        string root, IProgress<List<MediaItem>>? progress, CancellationToken ct, bool recursive = true)
    {
        return Task.Run(() =>
        {
            var result = new List<MediaItem>(16384);
            var batch = new List<MediaItem>(256);
            var firstBatchSent = false;

            var opts = new EnumerationOptions
            {
                RecurseSubdirectories = recursive,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.System
            };

            foreach (var file in Directory.EnumerateFiles(root, "*.*", opts))
            {
                ct.ThrowIfCancellationRequested();

                if (recursive && IsBucketPath(file, root)) continue;

                var item = TryCreateItem(file);
                if (item is null) continue;

                result.Add(item);

                if (progress != null)
                {
                    batch.Add(item);
                    var threshold = firstBatchSent ? 2000 : 120;
                    if (batch.Count >= threshold)
                    {
                        progress.Report(batch);
                        batch = new List<MediaItem>(2000);
                        firstBatchSent = true;
                    }
                }
            }

            if (progress != null && batch.Count > 0)
                progress.Report(batch);

            return result;
        }, ct);
    }

    private static bool IsBucketPath(string fullPath, string root)
    {
        var rel = fullPath.AsSpan(root.TrimEnd('\\', '/').Length).TrimStart('\\');
        return rel.StartsWith(FavoritesFolder, StringComparison.OrdinalIgnoreCase) ||
               rel.StartsWith(TrashFolder, StringComparison.OrdinalIgnoreCase);
    }
}
