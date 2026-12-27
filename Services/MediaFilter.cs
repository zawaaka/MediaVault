using System.IO;
using MediaVault.Models;

namespace MediaVault.Services;

public enum SortMode { Newest, Oldest, Largest, Smallest, Shuffle }

public sealed record FilterChoice(string Value, string Label)
{
    public override string ToString() => Label;
}

public sealed record FolderEntry(string Path, string DisplayName, int Count)
{
    public string CountText => Count.ToString("N0");
    public override string ToString() => DisplayName;
}

public sealed record FilterCatalog(
    IReadOnlyList<FolderEntry> Folders,
    IReadOnlyList<FilterChoice> Years,
    IReadOnlyList<FilterChoice> Extensions);

public sealed record FilterOptions(
    MediaKind? Kind,
    string Query,
    SortMode Sort,
    int ShuffleSeed,
    int RootLength,
    string Folder = "",
    int? Year = null,
    string Extension = "",
    long MinSize = 0)
{
    public int AdvancedCount =>
        (string.IsNullOrEmpty(Folder) ? 0 : 1) +
        (Year.HasValue ? 1 : 0) +
        (string.IsNullOrEmpty(Extension) ? 0 : 1) +
        (MinSize > 0 ? 1 : 0);
}

/// <summary>Фильтрация, построение каталога папок/лет/форматов и сортировка коллекции в фоне.</summary>
public static class MediaFilter
{
    public static FilterCatalog BuildCatalog(IReadOnlyList<MediaItem> source, string rootPath)
    {
        var rootLen = rootPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Length + 1;
        var folderCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var yearCounts = new Dictionary<int, int>();
        var extCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < source.Count; i++)
        {
            var item = source[i];
            var relDir = GetRelativeDir(item.FullPath, rootLen);
            if (!string.IsNullOrEmpty(relDir))
            {
                folderCounts.TryGetValue(relDir, out var fc);
                folderCounts[relDir] = fc + 1;
            }

            var year = new DateTime(item.ModifiedTicks, DateTimeKind.Utc).Year;
            if (year >= 1980 && year <= 2100)
            {
                yearCounts.TryGetValue(year, out var yc);
                yearCounts[year] = yc + 1;
            }

            var ext = Path.GetExtension(item.FullPath).ToLowerInvariant();
            if (!string.IsNullOrEmpty(ext))
            {
                extCounts.TryGetValue(ext, out var ec);
                extCounts[ext] = ec + 1;
            }
        }

        var folders = new List<FolderEntry>(folderCounts.Count + 1)
        {
            new("", "📁 Все папки", source.Count)
        };
        foreach (var kv in folderCounts.OrderByDescending(x => x.Value).ThenBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
            folders.Add(new FolderEntry(kv.Key, kv.Key, kv.Value));

        var years = new List<FilterChoice>(yearCounts.Count + 1)
        {
            new("", "Все годы")
        };
        foreach (var kv in yearCounts.OrderByDescending(x => x.Key))
            years.Add(new FilterChoice(kv.Key.ToString(), $"{kv.Key} ({kv.Value:N0})"));

        var extensions = new List<FilterChoice>(extCounts.Count + 1)
        {
            new("", "Все форматы")
        };
        foreach (var kv in extCounts.OrderByDescending(x => x.Value))
            extensions.Add(new FilterChoice(kv.Key, $"{kv.Key.TrimStart('.').ToUpperInvariant()} ({kv.Value:N0})"));

        return new FilterCatalog(folders, years, extensions);
    }

    public static List<MediaItem> Apply(IReadOnlyList<MediaItem> source, FilterOptions options)
    {
        var query = options.Query;
        var hasQuery = !string.IsNullOrWhiteSpace(query);
        var hasFolder = !string.IsNullOrEmpty(options.Folder);
        var hasExt = !string.IsNullOrEmpty(options.Extension);
        var rootLen = options.RootLength + 1;

        var filtered = new List<MediaItem>(source.Count);
        for (var i = 0; i < source.Count; i++)
        {
            var item = source[i];
            if (options.Kind is { } kind && item.Kind != kind) continue;
            if (options.MinSize > 0 && item.Size < options.MinSize) continue;

            if (options.Year is { } targetYear)
            {
                if (new DateTime(item.ModifiedTicks, DateTimeKind.Utc).Year != targetYear) continue;
            }

            if (hasExt && !item.FullPath.EndsWith(options.Extension, StringComparison.OrdinalIgnoreCase))
                continue;

            if (hasFolder)
            {
                var relDir = GetRelativeDir(item.FullPath, rootLen);
                if (!relDir.Equals(options.Folder, StringComparison.OrdinalIgnoreCase) &&
                    !relDir.StartsWith(options.Folder + "/", StringComparison.OrdinalIgnoreCase))
                    continue;
            }

            if (hasQuery && !MatchesQuery(item, query, options.RootLength))
                continue;

            filtered.Add(item);
        }

        if (options.Sort == SortMode.Shuffle)
        {
            var rng = new Random(options.ShuffleSeed);
            for (var i = filtered.Count - 1; i > 0; i--)
            {
                var j = rng.Next(i + 1);
                (filtered[i], filtered[j]) = (filtered[j], filtered[i]);
            }
            return filtered;
        }

        Comparison<MediaItem> cmp = options.Sort switch
        {
            SortMode.Oldest => (a, b) => a.ModifiedTicks.CompareTo(b.ModifiedTicks),
            SortMode.Largest => (a, b) => b.Size.CompareTo(a.Size),
            SortMode.Smallest => (a, b) => a.Size.CompareTo(b.Size),
            _ => (a, b) => b.ModifiedTicks.CompareTo(a.ModifiedTicks)
        };
        filtered.Sort(cmp);
        return filtered;
    }

    private static string GetRelativeDir(string fullPath, int rootLen)
    {
        var dir = Path.GetDirectoryName(fullPath);
        if (string.IsNullOrEmpty(dir) || dir.Length < rootLen) return "";
        return dir[rootLen..].Replace('\\', '/');
    }

    private static bool MatchesQuery(MediaItem item, string query, int rootLength)
    {
        if (item.Name.Contains(query, StringComparison.OrdinalIgnoreCase)) return true;
        return item.FullPath.Length > rootLength &&
               item.FullPath.AsSpan(rootLength).Contains(query.AsSpan(), StringComparison.OrdinalIgnoreCase);
    }
}
