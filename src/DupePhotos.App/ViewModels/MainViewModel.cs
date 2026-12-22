using System.Collections.ObjectModel;
using System.Collections.Specialized;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DupePhotos.App.Services;
using DupePhotos.Core;

namespace DupePhotos.App.ViewModels;

public enum GroupFilter
{
    All,
    Exact,
    Similar,
    Review
}

public sealed partial class FilterOption : ObservableObject
{
    public FilterOption(GroupFilter filter, string label)
    {
        Filter = filter;
        Label = label;
    }

    public GroupFilter Filter { get; }

    public string Label { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Text))]
    private int count;

    public string Text => $"{Label}  {Count}";
}

public sealed partial class MainViewModel : ObservableObject
{
    private readonly IDuplicateDetector _detector;
    private readonly IRecycleBinService _recycleBin;
    private readonly IShellService? _shell;
    private readonly Func<Task<string?>> _pickFolderAsync;
    private readonly Func<DeleteRequest, Task<bool>> _confirmDeleteAsync;
    private CancellationTokenSource? _scanCancellation;

    public MainViewModel(
        IDuplicateDetector detector,
        IRecycleBinService recycleBin,
        Func<Task<string?>> pickFolderAsync,
        Func<DeleteRequest, Task<bool>>? confirmDeleteAsync = null,
        IShellService? shell = null)
    {
        _detector = detector;
        _recycleBin = recycleBin;
        _pickFolderAsync = pickFolderAsync;
        _confirmDeleteAsync = confirmDeleteAsync ?? (_ => Task.FromResult(true));
        _shell = shell;

        FilterOptions =
        [
            new FilterOption(GroupFilter.All, "All"),
            new FilterOption(GroupFilter.Exact, "Exact"),
            new FilterOption(GroupFilter.Similar, "Similar"),
            new FilterOption(GroupFilter.Review, "Review")
        ];
        selectedFilterOption = FilterOptions[0];

        Groups.CollectionChanged += OnGroupsChanged;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowWelcome), nameof(ShowNoDuplicates), nameof(ShowResults), nameof(CanStartScan))]
    [NotifyCanExecuteChangedFor(nameof(CancelScanCommand), nameof(RescanCommand), nameof(PickFolderCommand), nameof(DeleteSelectedCommand), nameof(AutoSelectDuplicatesCommand))]
    private bool isScanning;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DeleteSelectedCommand), nameof(PickFolderCommand), nameof(RescanCommand))]
    private bool isRemoving;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowWelcome), nameof(ShowNoDuplicates), nameof(ShowResults))]
    private bool hasScanned;

    [ObservableProperty]
    private string statusText = "Choose a folder to scan for duplicate images.";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? errorText;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFolder), nameof(FolderName))]
    [NotifyCanExecuteChangedFor(nameof(RescanCommand))]
    private string? selectedFolder;

    [ObservableProperty]
    private bool includeSubfolders = true;

    [ObservableProperty]
    private double scanPercent;

    [ObservableProperty]
    private bool isProgressIndeterminate = true;

    [ObservableProperty]
    private string scanProgressText = string.Empty;

    [ObservableProperty]
    private string resultSummary = string.Empty;

    [ObservableProperty]
    private string? skippedText;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection), nameof(RemoveButtonText))]
    [NotifyCanExecuteChangedFor(nameof(DeleteSelectedCommand), nameof(ClearSelectionCommand))]
    private int selectedCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RemoveButtonText))]
    private long selectedBytes;

    [ObservableProperty]
    private string selectionSummary = "Nothing selected";

    [ObservableProperty]
    private string? selectionWarning;

    [ObservableProperty]
    private FilterOption selectedFilterOption;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPreviewOpen))]
    private DuplicateItemViewModel? previewItem;

    [ObservableProperty]
    private Avalonia.Media.Imaging.Bitmap? previewImage;

    private int lastFilesDiscovered;
    private int lastFilesScanned;

    public ObservableCollection<DuplicateGroupViewModel> Groups { get; } = [];

    /// <summary>The groups that match the selected filter.</summary>
    public ObservableCollection<DuplicateGroupViewModel> VisibleGroups { get; } = [];

    public IReadOnlyList<FilterOption> FilterOptions { get; }

    public bool ShowWelcome => !IsScanning && !HasScanned;

    public bool ShowNoDuplicates => !IsScanning && HasScanned && Groups.Count == 0;

    public bool ShowResults => !IsScanning && HasScanned && Groups.Count > 0;

    public bool CanStartScan => !IsScanning;

    public bool HasFolder => !string.IsNullOrWhiteSpace(SelectedFolder);

    public string FolderName => string.IsNullOrWhiteSpace(SelectedFolder)
        ? string.Empty
        : Path.GetFileName(Path.TrimEndingDirectorySeparator(SelectedFolder!)) is { Length: > 0 } name ? name : SelectedFolder!;

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorText);

    public bool HasSelection => SelectedCount > 0;

    public bool IsPreviewOpen => PreviewItem is not null;

    public string RemoveButtonText => SelectedCount == 0
        ? "Move to Recycle Bin"
        : $"Move {Plural(SelectedCount, "file")} to Recycle Bin";

    private bool CanPickFolder() => !IsScanning && !IsRemoving;

    [RelayCommand(CanExecute = nameof(CanPickFolder))]
    private async Task PickFolderAsync()
    {
        var folder = await _pickFolderAsync();
        if (string.IsNullOrWhiteSpace(folder))
        {
            return;
        }

        await ScanFolderAsync(folder);
    }

    /// <summary>Scans a folder chosen by dropping it on the window.</summary>
    public async Task ScanFolderAsync(string folder)
    {
        if (IsScanning || IsRemoving)
        {
            return;
        }

        SelectedFolder = folder;
        await ScanAsync(folder);
    }

    private bool CanRescan() => HasFolder && !IsScanning && !IsRemoving;

    [RelayCommand(CanExecute = nameof(CanRescan))]
    private Task RescanAsync() => ScanAsync(SelectedFolder!);

    [RelayCommand(CanExecute = nameof(IsScanning))]
    private void CancelScan()
    {
        _scanCancellation?.Cancel();
    }

    private bool CanAutoSelect() => Groups.Count > 0 && !IsScanning;

    /// <summary>
    /// Ticks every copy except the suggested keep. Groups that only might match are left alone,
    /// because they need a person to look at them first.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanAutoSelect))]
    private void AutoSelectDuplicates()
    {
        var selectedCount = 0;
        var skippedGroups = 0;

        foreach (var group in Groups)
        {
            if (group.NeedsReview)
            {
                skippedGroups++;
                continue;
            }

            foreach (var item in group.Items)
            {
                item.IsSelectedForDelete = !item.IsSuggestedKeep;
                if (item.IsSelectedForDelete)
                {
                    selectedCount++;
                }
            }
        }

        StatusText = selectedCount == 0
            ? "No duplicate files available to auto select."
            : $"Auto selected {Plural(selectedCount, "duplicate file")}.";

        if (skippedGroups > 0)
        {
            StatusText += $" {Plural(skippedGroups, "group")} to review left unticked.";
        }
    }

    private bool CanClearSelection() => SelectedCount > 0;

    [RelayCommand(CanExecute = nameof(CanClearSelection))]
    private void ClearSelection()
    {
        foreach (var item in Groups.SelectMany(group => group.Items))
        {
            item.IsSelectedForDelete = false;
        }

        StatusText = "Selection cleared.";
    }

    private bool CanDeleteSelected() => SelectedCount > 0 && !IsScanning && !IsRemoving;

    [RelayCommand(CanExecute = nameof(CanDeleteSelected))]
    private async Task DeleteSelectedAsync()
    {
        ErrorText = null;

        var selectedItems = Groups
            .SelectMany(group => group.Items)
            .Where(item => item.IsSelectedForDelete)
            .ToList();

        if (selectedItems.Count == 0)
        {
            StatusText = "Select one or more duplicate files to recycle.";
            return;
        }

        var unsafeGroups = Groups.Count(group => group.IsEveryCopySelected);
        if (unsafeGroups > 0)
        {
            ErrorText = unsafeGroups == 1
                ? "Every copy is ticked in 1 group. Untick the copy you want to keep, so the photo isn't lost."
                : $"Every copy is ticked in {unsafeGroups} groups. Untick the copy you want to keep in each, so no photo is lost.";
            return;
        }

        var selected = selectedItems.Select(item => item.Path).ToList();
        var bytes = selectedItems.Sum(item => item.SizeBytes);
        var removalKind = _recycleBin is IFileRemovalPreview preview
            ? preview.GetRemovalKind()
            : FileRemovalKind.RecycleOrTrash;

        if (!await _confirmDeleteAsync(new DeleteRequest(selected, bytes, removalKind)))
        {
            StatusText = "Recycle canceled.";
            return;
        }

        IsRemoving = true;
        StatusText = removalKind == FileRemovalKind.PermanentDelete
            ? $"Deleting {Plural(selected.Count, "file")}..."
            : $"Moving {Plural(selected.Count, "file")} to the trash...";

        Exception? failure = null;
        try
        {
            await _recycleBin.MoveToRecycleBinAsync(selected);
        }
        catch (Exception ex)
        {
            failure = ex;
        }
        finally
        {
            IsRemoving = false;
        }

        // After a failure only the files that are really gone leave the list.
        var removed = failure is null
            ? selected.ToHashSet(StringComparer.Ordinal)
            : selected.Where(path => !File.Exists(path)).ToHashSet(StringComparer.Ordinal);

        foreach (var group in Groups.ToList())
        {
            foreach (var item in group.Items.Where(item => removed.Contains(item.Path)).ToList())
            {
                group.Items.Remove(item);
            }

            if (group.Items.Count < 2)
            {
                Groups.Remove(group);
            }
        }

        var freed = selectedItems.Where(item => removed.Contains(item.Path)).Sum(item => item.SizeBytes);

        if (failure is not null)
        {
            ErrorText = removed.Count == 0
                ? $"Nothing was removed. {failure.Message}"
                : $"Only {removed.Count} of {selected.Count} files were removed. {failure.Message}";
            StatusText = "Some files could not be removed.";
            UpdateResultSummary();
            return;
        }

        StatusText = removalKind == FileRemovalKind.PermanentDelete
            ? $"Deleted {Plural(selected.Count, "file")} and freed {DuplicateItemViewModel.FormatBytes(freed)}."
            : $"Moved {Plural(selected.Count, "file")} to the trash and freed {DuplicateItemViewModel.FormatBytes(freed)}.";
        UpdateResultSummary();
    }

    [RelayCommand]
    private async Task OpenPreviewAsync(DuplicateItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        PreviewItem = item;
        PreviewImage = item.Thumbnail;
        var full = await Task.Run(() => DuplicateItemViewModel.DecodeImage(item.Path, Math.Clamp(item.Width, 1, 2400)));
        if (ReferenceEquals(PreviewItem, item) && full is not null)
        {
            PreviewImage = full;
        }
    }

    [RelayCommand]
    private void ClosePreview()
    {
        PreviewItem = null;
        PreviewImage = null;
    }

    /// <summary>Esc closes the preview first, then cancels a running scan.</summary>
    [RelayCommand]
    private void Escape()
    {
        if (IsPreviewOpen)
        {
            ClosePreview();
        }
        else if (IsScanning)
        {
            CancelScan();
        }
    }

    [RelayCommand]
    private void ToggleKeep(DuplicateItemViewModel? item)
    {
        if (item is not null)
        {
            item.IsSelectedForDelete = !item.IsSelectedForDelete;
        }
    }

    [RelayCommand]
    private void OpenFile(DuplicateItemViewModel? item)
    {
        if (item is null || _shell is null)
        {
            return;
        }

        RunShell(() => _shell.OpenFile(item.Path), "open the photo");
    }

    [RelayCommand]
    private void ShowInFolder(DuplicateItemViewModel? item)
    {
        if (item is null || _shell is null)
        {
            return;
        }

        RunShell(() => _shell.ShowInFolder(item.Path), "show the photo in its folder");
    }

    [RelayCommand]
    private void DismissError()
    {
        ErrorText = null;
    }

    partial void OnSelectedFilterOptionChanged(FilterOption value)
    {
        RefreshVisibleGroups();
    }

    private void RunShell(Action action, string what)
    {
        try
        {
            ErrorText = null;
            action();
        }
        catch (Exception ex)
        {
            ErrorText = $"Couldn't {what}. {ex.Message}";
        }
    }

    private async Task ScanAsync(string folder)
    {
        _scanCancellation?.Cancel();
        _scanCancellation = new CancellationTokenSource();

        ClosePreview();
        ErrorText = null;
        SkippedText = null;
        IsScanning = true;
        ScanPercent = 0;
        IsProgressIndeterminate = true;
        lastFilesDiscovered = 0;
        lastFilesScanned = 0;
        ScanProgressText = "Looking for photos...";
        Groups.Clear();
        StatusText = "Scanning images...";

        var progress = new Progress<ScanProgress>(OnScanProgress);

        try
        {
            var groups = await _detector.FindDuplicatesAsync(folder, IncludeSubfolders, progress, _scanCancellation.Token);
            foreach (var group in groups)
            {
                Groups.Add(new DuplicateGroupViewModel(group));
            }

            HasScanned = true;
            StatusText = groups.Count == 0
                ? "No duplicate images found."
                : $"Found {Plural(groups.Count, "duplicate group")}.";

            var skipped = lastFilesDiscovered - lastFilesScanned;
            SkippedText = skipped > 0
                ? $"{Plural(skipped, "file")} couldn't be read and {(skipped == 1 ? "was" : "were")} skipped."
                : null;
        }
        catch (OperationCanceledException)
        {
            StatusText = "Scan canceled.";
            HasScanned = false;
        }
        catch (Exception ex)
        {
            StatusText = "Scan failed.";
            ErrorText = $"Couldn't scan this folder. {ex.Message}";
        }
        finally
        {
            IsScanning = false;
            ScanPercent = 0;
            OnPropertyChanged(nameof(ShowNoDuplicates));
            OnPropertyChanged(nameof(ShowResults));
            UpdateResultSummary();
        }
    }

    private void OnScanProgress(ScanProgress progress)
    {
        lastFilesDiscovered = progress.FilesDiscovered;
        lastFilesScanned = progress.FilesScanned;

        if (progress.FilesDiscovered == 0)
        {
            IsProgressIndeterminate = true;
            ScanProgressText = "Looking for photos...";
            return;
        }

        if (progress.CurrentFile is null && progress.FilesScanned > 0)
        {
            IsProgressIndeterminate = true;
            ScanProgressText = "Comparing photos...";
            return;
        }

        IsProgressIndeterminate = false;
        ScanPercent = Math.Clamp(progress.FilesScanned * 100d / progress.FilesDiscovered, 0, 100);
        ScanProgressText = $"Checked {progress.FilesScanned:N0} of {progress.FilesDiscovered:N0} photos";
        StatusText = $"Scanned {progress.FilesScanned} of {progress.FilesDiscovered} images.";
    }

    private void OnGroupsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            // Clear() doesn't report the old groups, so re-hook everything that is left.
            foreach (var group in Groups)
            {
                group.SelectionChanged -= OnGroupSelectionChanged;
                group.SelectionChanged += OnGroupSelectionChanged;
            }
        }

        if (e.OldItems is not null)
        {
            foreach (DuplicateGroupViewModel group in e.OldItems)
            {
                group.SelectionChanged -= OnGroupSelectionChanged;
            }
        }

        if (e.NewItems is not null)
        {
            foreach (DuplicateGroupViewModel group in e.NewItems)
            {
                group.SelectionChanged += OnGroupSelectionChanged;
            }
        }

        UpdateFilterCounts();
        RefreshVisibleGroups();
        UpdateSelection();
        AutoSelectDuplicatesCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(ShowNoDuplicates));
        OnPropertyChanged(nameof(ShowResults));
    }

    private void OnGroupSelectionChanged(object? sender, EventArgs e) => UpdateSelection();

    private void UpdateSelection()
    {
        var items = Groups.SelectMany(group => group.Items).Where(item => item.IsSelectedForDelete).ToList();
        SelectedCount = items.Count;
        SelectedBytes = items.Sum(item => item.SizeBytes);
        SelectionSummary = SelectedCount == 0
            ? "Nothing selected"
            : $"{Plural(SelectedCount, "file")} selected · {DuplicateItemViewModel.FormatBytes(SelectedBytes)}";

        var unsafeGroups = Groups.Count(group => group.IsEveryCopySelected);
        SelectionWarning = unsafeGroups == 0
            ? null
            : $"Every copy is ticked in {Plural(unsafeGroups, "group")}";
    }

    private void UpdateResultSummary()
    {
        if (Groups.Count == 0)
        {
            ResultSummary = string.Empty;
            return;
        }

        var extraCopies = Groups.Sum(group => group.ExtraCount);
        var extraBytes = Groups.Sum(group => group.ExtraBytes);
        ResultSummary = $"{Plural(Groups.Count, "group")} · {Plural(extraCopies, "extra copy", "extra copies")} · {DuplicateItemViewModel.FormatBytes(extraBytes)} you could free";
    }

    private void UpdateFilterCounts()
    {
        foreach (var option in FilterOptions)
        {
            option.Count = Groups.Count(group => Matches(group, option.Filter));
        }
    }

    private void RefreshVisibleGroups()
    {
        var filter = SelectedFilterOption?.Filter ?? GroupFilter.All;
        var wanted = Groups.Where(group => Matches(group, filter)).ToList();

        if (wanted.SequenceEqual(VisibleGroups))
        {
            return;
        }

        // Removing only what left keeps the scroll position steady after a delete.
        foreach (var group in VisibleGroups.Where(group => !wanted.Contains(group)).ToList())
        {
            VisibleGroups.Remove(group);
        }

        if (!VisibleGroups.SequenceEqual(wanted))
        {
            VisibleGroups.Clear();
            foreach (var group in wanted)
            {
                VisibleGroups.Add(group);
            }
        }
    }

    private static bool Matches(DuplicateGroupViewModel group, GroupFilter filter) => filter switch
    {
        GroupFilter.Exact => group.IsExact,
        GroupFilter.Similar => group.IsSimilar,
        GroupFilter.Review => group.NeedsReview,
        _ => true
    };

    private static string Plural(int count, string singular, string? plural = null)
        => $"{count:N0} {(count == 1 ? singular : plural ?? singular + "s")}";
}
