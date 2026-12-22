using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DupePhotos.App.Services;

/// <summary>What the user is about to remove, shown in the confirmation dialog.</summary>
public sealed record DeleteRequest(IReadOnlyList<string> Paths, long TotalBytes, FileRemovalKind RemovalKind);

/// <summary>Opens files and folders in the system's own apps.</summary>
public interface IShellService
{
    void OpenFile(string path);

    void ShowInFolder(string path);
}

public sealed class ShellService : IShellService
{
    public void OpenFile(string path)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("The file is no longer there.", path);
        }

        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
    }

    public void ShowInFolder(string path)
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            // Windows paths can't contain quotes, so quoting the path is safe here.
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = false })?.Dispose();
            return;
        }

        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
        {
            var start = new ProcessStartInfo("open") { UseShellExecute = false };
            start.ArgumentList.Add("-R");
            start.ArgumentList.Add(path);
            Process.Start(start)?.Dispose();
            return;
        }

        var folder = Path.GetDirectoryName(path);
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
        {
            throw new DirectoryNotFoundException("The folder is no longer there.");
        }

        Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true })?.Dispose();
    }
}
