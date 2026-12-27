using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MediaVault.Services;

/// <summary>Полноразмерное фото для просмотрщика: без блокировки файла, с учётом EXIF-поворота.</summary>
public static class ImageLoader
{
    private const int MaxSide = 2560;

    public static Task<BitmapSource?> LoadAsync(string path) => Task.Run<BitmapSource?>(() =>
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation,
                BitmapCacheOption.None).Frames[0];
            var (width, height) = (frame.PixelWidth, frame.PixelHeight);
            var angle = ReadAngle(frame.Metadata as BitmapMetadata);

            stream.Position = 0;
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = stream;
            if (Math.Max(width, height) > MaxSide)
            {
                if (width >= height) bitmap.DecodePixelWidth = MaxSide;
                else bitmap.DecodePixelHeight = MaxSide;
            }
            bitmap.EndInit();
            bitmap.Freeze();

            if (angle == 0) return bitmap;
            var rotated = new TransformedBitmap(bitmap, new RotateTransform(angle));
            rotated.Freeze();
            return rotated;
        }
        catch (Exception) { return null; } // нет кодека или файл повреждён
    });

    private static int ReadAngle(BitmapMetadata? metadata)
    {
        try
        {
            return metadata?.GetQuery("System.Photo.Orientation") switch
            {
                (ushort)3 => 180,
                (ushort)6 => 90,
                (ushort)8 => 270,
                _ => 0
            };
        }
        catch (Exception) { return 0; }
    }
}
