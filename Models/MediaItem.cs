using System.IO;

namespace MediaVault.Models;

public enum MediaKind : byte { Photo, Video }

/// <summary>Лёгкая запись о файле. Превью здесь не хранится, чтобы не раздувать память.</summary>
public sealed class MediaItem
{
    private static readonly HashSet<string> Photos = new(StringComparer.OrdinalIgnoreCase)
        { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".webp", ".tif", ".tiff", ".heic" };

    private static readonly HashSet<string> Videos = new(StringComparer.OrdinalIgnoreCase)
        { ".mp4", ".avi", ".mov", ".mkv", ".wmv", ".m4v", ".webm", ".3gp", ".mpg", ".mpeg", ".flv", ".mts", ".m2ts" };

    public MediaItem(string fullPath, MediaKind kind, long size, long modifiedTicks)
    {
        FullPath = fullPath;
        Kind = kind;
        Size = size;
        ModifiedTicks = modifiedTicks;
    }

    public string FullPath { get; }
    public MediaKind Kind { get; }
    public long Size { get; }
    public long ModifiedTicks { get; }

    public string Name => Path.GetFileName(FullPath);
    public bool IsVideo => Kind == MediaKind.Video;
    public string Badge => "▶ " + Path.GetExtension(FullPath).TrimStart('.').ToUpperInvariant();

    public string SizeText => Size >= 1L << 30 ? $"{Size / (double)(1L << 30):0.00} ГБ"
        : Size >= 1L << 20 ? $"{Size / (double)(1L << 20):0.0} МБ"
        : $"{Size / 1024.0:0} КБ";

    public static MediaKind? KindOf(string fileName)
    {
        var ext = Path.GetExtension(fileName);
        if (Photos.Contains(ext)) return MediaKind.Photo;
        if (Videos.Contains(ext)) return MediaKind.Video;
        return null;
    }
}

/// <summary>Одна строка виртуализированной сетки.</summary>
public sealed record MediaRow(MediaItem[] Items);
