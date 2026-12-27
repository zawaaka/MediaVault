using System.Diagnostics;
using System.IO;

namespace MediaVault.Services;

public static class FileActionService
{
    /// <summary>
    /// Перемещает файл в root\bucket, сохраняя относительный путь. Ничего не перезаписывает и не удаляет.
    /// </summary>
    public static Task<string> MoveAsync(string source, string root, string bucket) => Task.Run(async () =>
    {
        var target = Path.Combine(root, bucket, Path.GetRelativePath(root, source));
        var folder = Path.GetDirectoryName(target)!;
        Directory.CreateDirectory(folder);

        var name = Path.GetFileNameWithoutExtension(target);
        var ext = Path.GetExtension(target);
        for (var i = 1; File.Exists(target); i++)
            target = Path.Combine(folder, $"{name} ({i}){ext}");

        // MediaElement освобождает файл не мгновенно, поэтому несколько попыток.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(source, target);
                return target;
            }
            catch (IOException ex) when (attempt < 10 && ex is not FileNotFoundException)
            {
                await Task.Delay(100);
            }
        }
    });

    public static void RevealInExplorer(string path) =>
        Process.Start("explorer.exe", $"/select,\"{path}\"");

    public static void OpenExternally(string path) =>
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
}
