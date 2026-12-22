using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using DupePhotos.Core;

namespace DupePhotos.App.ViewModels;

public sealed partial class DuplicateItemViewModel : ObservableObject
{
    private const int ThumbnailWidth = 320;

    // A few decodes at a time keeps big folders responsive without flooding the disk.
    private static readonly SemaphoreSlim ThumbnailGate = new(4);

    private bool thumbnailRequested;
    private Bitmap? thumbnail;

    public DuplicateItemViewModel(DuplicateImageItem item)
    {
        Path = item.Path;
        SizeBytes = item.SizeBytes;
        ModifiedAt = item.ModifiedAt;
        Width = item.Width;
        Height = item.Height;
        IsSuggestedKeep = item.IsSuggestedKeep;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsKept))]
    private bool isSelectedForDelete;

    [ObservableProperty]
    private bool isHighestResolution;

    [ObservableProperty]
    private bool isLargestFile;

    [ObservableProperty]
    private bool isOldest;

    public string Path { get; }

    public long SizeBytes { get; }

    public DateTimeOffset ModifiedAt { get; }

    public int Width { get; }

    public int Height { get; }

    public bool IsSuggestedKeep { get; }

    public bool IsKept => !IsSelectedForDelete;

    public string FileName => System.IO.Path.GetFileName(Path);

    public string FolderPath => System.IO.Path.GetDirectoryName(Path) ?? string.Empty;

    public string ResolutionText => $"{Width} × {Height}";

    public string SizeText => FormatBytes(SizeBytes);

    public string DateText => ModifiedAt.LocalDateTime.ToString("d MMM yyyy, HH:mm");

    public string Details => $"{ResolutionText} | {SizeText} | {ModifiedAt.LocalDateTime:g}";

    public string SummaryText => $"{ResolutionText} · {SizeText} · {DateText}";

    public string KeepHint => IsSuggestedKeep ? "Suggested keep" : string.Empty;

    public string ToolTipText => $"{Path}\n{ResolutionText} · {SizeText} · {DateText}";

    /// <summary>
    /// The thumbnail is decoded on a background thread the first time a card asks for it,
    /// so scrolling through a large library never waits on the disk.
    /// </summary>
    public Bitmap? Thumbnail
    {
        get
        {
            if (!thumbnailRequested)
            {
                thumbnailRequested = true;
                _ = LoadThumbnailAsync(SynchronizationContext.Current);
            }

            return thumbnail;
        }
    }

    public static string FormatBytes(long bytes)
    {
        string[] suffixes = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var suffix = 0;

        while (value >= 1024 && suffix < suffixes.Length - 1)
        {
            value /= 1024;
            suffix++;
        }

        return $"{value:0.#} {suffixes[suffix]}";
    }

    public static Bitmap? DecodeImage(string path, int width)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            using var stream = File.OpenRead(path);
            return Bitmap.DecodeToWidth(stream, width);
        }
        catch
        {
            return null;
        }
    }

    private async Task LoadThumbnailAsync(SynchronizationContext? uiContext)
    {
        Bitmap? bitmap;
        await ThumbnailGate.WaitAsync().ConfigureAwait(false);
        try
        {
            bitmap = await Task.Run(() => DecodeImage(Path, ThumbnailWidth)).ConfigureAwait(false);
        }
        finally
        {
            ThumbnailGate.Release();
        }

        if (bitmap is null)
        {
            return;
        }

        void Apply(object? state)
        {
            thumbnail = bitmap;
            OnPropertyChanged(nameof(Thumbnail));
        }

        if (uiContext is null)
        {
            Apply(null);
        }
        else
        {
            uiContext.Post(Apply, null);
        }
    }
}
