using DupePhotos.App.Services;
using DupePhotos.App.ViewModels;
using DupePhotos.Core;

namespace DupePhotos.App.Tests;

public sealed class MainViewModelTests
{
    [Fact]
    public async Task PickFolderCommand_ScansSelectedFolderAndShowsGroups()
    {
        var detector = new FakeDuplicateDetector
        {
            Groups =
            [
                CreateGroup("/photos/a.png", "/photos/b.png")
            ]
        };
        var viewModel = new MainViewModel(detector, new FakeRecycleBinService(), () => Task.FromResult<string?>("/photos"));

        await viewModel.PickFolderCommand.ExecuteAsync(null);

        Assert.Equal("/photos", viewModel.SelectedFolder);
        Assert.Single(viewModel.Groups);
        Assert.Equal("Found 1 duplicate group.", viewModel.StatusText);
    }

    [Fact]
    public async Task CancelScanCommand_CancelsActiveScan()
    {
        var detector = new BlockingDuplicateDetector();
        var viewModel = new MainViewModel(detector, new FakeRecycleBinService(), () => Task.FromResult<string?>("/photos"));

        var scanTask = viewModel.PickFolderCommand.ExecuteAsync(null);
        await detector.Started.Task;

        viewModel.CancelScanCommand.Execute(null);
        await scanTask;

        Assert.False(viewModel.IsScanning);
        Assert.Equal("Scan canceled.", viewModel.StatusText);
    }

    [Fact]
    public void AutoSelectDuplicatesCommand_SelectsEverythingExceptSuggestedKeeps()
    {
        var viewModel = new MainViewModel(new FakeDuplicateDetector(), new FakeRecycleBinService(), () => Task.FromResult<string?>(null));
        viewModel.Groups.Add(new DuplicateGroupViewModel(CreateGroup("/photos/a.png", "/photos/b.png", "/photos/c.png")));

        viewModel.AutoSelectDuplicatesCommand.Execute(null);

        var items = viewModel.Groups.Single().Items;
        Assert.False(items[0].IsSelectedForDelete);
        Assert.True(items[1].IsSelectedForDelete);
        Assert.True(items[2].IsSelectedForDelete);
        Assert.Equal("Auto selected 2 duplicate files.", viewModel.StatusText);
    }

    [Fact]
    public async Task DeleteSelectedCommand_RemovesDeletedItemsAndEmptyGroups()
    {
        var recycleBin = new FakeRecycleBinService();
        var group = new DuplicateGroupViewModel(CreateGroup("/photos/a.png", "/photos/b.png"));
        group.Items[1].IsSelectedForDelete = true;
        var viewModel = new MainViewModel(
            new FakeDuplicateDetector(),
            recycleBin,
            () => Task.FromResult<string?>(null),
            _ => Task.FromResult(true));
        viewModel.Groups.Add(group);

        await viewModel.DeleteSelectedCommand.ExecuteAsync(null);

        Assert.Empty(viewModel.Groups);
        Assert.Equal(["/photos/b.png"], recycleBin.MovedPaths);
        Assert.Equal("Moved 1 file to the trash and freed 1 KB.", viewModel.StatusText);
    }

    [Fact]
    public async Task DeleteSelectedCommand_DoesNotRecycleWhenNothingIsSelected()
    {
        var recycleBin = new FakeRecycleBinService();
        var viewModel = new MainViewModel(new FakeDuplicateDetector(), recycleBin, () => Task.FromResult<string?>(null));
        viewModel.Groups.Add(new DuplicateGroupViewModel(CreateGroup("/photos/a.png", "/photos/b.png")));

        await viewModel.DeleteSelectedCommand.ExecuteAsync(null);

        Assert.Empty(recycleBin.MovedPaths);
        Assert.Equal("Select one or more duplicate files to recycle.", viewModel.StatusText);
    }

    [Fact]
    public async Task DeleteSelectedCommand_StopsWhenConfirmationIsDeclined()
    {
        var recycleBin = new FakeRecycleBinService();
        var group = new DuplicateGroupViewModel(CreateGroup("/photos/a.png", "/photos/b.png"));
        group.Items[0].IsSelectedForDelete = true;
        var viewModel = new MainViewModel(
            new FakeDuplicateDetector(),
            recycleBin,
            () => Task.FromResult<string?>(null),
            _ => Task.FromResult(false));
        viewModel.Groups.Add(group);

        await viewModel.DeleteSelectedCommand.ExecuteAsync(null);

        Assert.Empty(recycleBin.MovedPaths);
        Assert.Single(viewModel.Groups);
        Assert.Equal("Recycle canceled.", viewModel.StatusText);
    }

    [Fact]
    public void AutoSelectDuplicatesCommand_LeavesGroupsThatNeedReviewUnticked()
    {
        var viewModel = new MainViewModel(new FakeDuplicateDetector(), new FakeRecycleBinService(), () => Task.FromResult<string?>(null));
        viewModel.Groups.Add(new DuplicateGroupViewModel(CreateGroup("/photos/a.png", "/photos/b.png")));
        viewModel.Groups.Add(new DuplicateGroupViewModel(CreateGroup(DuplicateMatchKind.NeedsReview, "/photos/c.png", "/photos/d.png")));

        viewModel.AutoSelectDuplicatesCommand.Execute(null);

        Assert.True(viewModel.Groups[0].Items[1].IsSelectedForDelete);
        Assert.All(viewModel.Groups[1].Items, item => Assert.False(item.IsSelectedForDelete));
        Assert.Equal(1, viewModel.SelectedCount);
        Assert.Equal("Auto selected 1 duplicate file. 1 group to review left unticked.", viewModel.StatusText);
    }

    [Fact]
    public async Task DeleteSelectedCommand_RefusesWhenEveryCopyInAGroupIsTicked()
    {
        var recycleBin = new FakeRecycleBinService();
        var confirmed = false;
        var group = new DuplicateGroupViewModel(CreateGroup("/photos/a.png", "/photos/b.png"));
        group.Items[0].IsSelectedForDelete = true;
        group.Items[1].IsSelectedForDelete = true;
        var viewModel = new MainViewModel(
            new FakeDuplicateDetector(),
            recycleBin,
            () => Task.FromResult<string?>(null),
            _ =>
            {
                confirmed = true;
                return Task.FromResult(true);
            });
        viewModel.Groups.Add(group);

        Assert.True(group.IsEveryCopySelected);
        Assert.NotNull(viewModel.SelectionWarning);

        await viewModel.DeleteSelectedCommand.ExecuteAsync(null);

        Assert.False(confirmed);
        Assert.Empty(recycleBin.MovedPaths);
        Assert.Single(viewModel.Groups);
        Assert.True(viewModel.HasError);
    }

    [Fact]
    public async Task DeleteSelectedCommand_ShowsAnErrorInsteadOfCrashingWhenRecycleFails()
    {
        var group = new DuplicateGroupViewModel(CreateGroup("/photos/a.png", "/photos/b.png"));
        group.Items[1].IsSelectedForDelete = true;
        var viewModel = new MainViewModel(
            new FakeDuplicateDetector(),
            new FailingRecycleBinService(),
            () => Task.FromResult<string?>(null));
        viewModel.Groups.Add(group);

        await viewModel.DeleteSelectedCommand.ExecuteAsync(null);

        Assert.True(viewModel.HasError);
        Assert.Contains("file is open", viewModel.ErrorText);
        Assert.False(viewModel.IsRemoving);
    }

    [Fact]
    public async Task DeleteSelectedCommand_PassesCountAndSizeToTheConfirmation()
    {
        DeleteRequest? request = null;
        var group = new DuplicateGroupViewModel(CreateGroup("/photos/a.png", "/photos/b.png", "/photos/c.png"));
        group.Items[1].IsSelectedForDelete = true;
        group.Items[2].IsSelectedForDelete = true;
        var viewModel = new MainViewModel(
            new FakeDuplicateDetector(),
            new FakeRecycleBinService(),
            () => Task.FromResult<string?>(null),
            r =>
            {
                request = r;
                return Task.FromResult(false);
            });
        viewModel.Groups.Add(group);

        await viewModel.DeleteSelectedCommand.ExecuteAsync(null);

        Assert.NotNull(request);
        Assert.Equal(2, request!.Paths.Count);
        Assert.Equal(2048, request.TotalBytes);
    }

    [Fact]
    public void KeepOnlyCommand_KeepsOneCopyAndTicksTheRest()
    {
        var group = new DuplicateGroupViewModel(CreateGroup("/photos/a.png", "/photos/b.png", "/photos/c.png"));

        group.KeepOnlyCommand.Execute(group.Items[2]);

        Assert.True(group.Items[0].IsSelectedForDelete);
        Assert.True(group.Items[1].IsSelectedForDelete);
        Assert.False(group.Items[2].IsSelectedForDelete);
        Assert.False(group.IsEveryCopySelected);
    }

    [Fact]
    public async Task Scan_ShowsSummaryAndSelectionCounts()
    {
        var detector = new FakeDuplicateDetector
        {
            Groups =
            [
                CreateGroup("/photos/a.png", "/photos/b.png", "/photos/c.png"),
                CreateGroup(DuplicateMatchKind.NeedsReview, "/photos/d.png", "/photos/e.png")
            ]
        };
        var viewModel = new MainViewModel(detector, new FakeRecycleBinService(), () => Task.FromResult<string?>("/photos"));

        await viewModel.PickFolderCommand.ExecuteAsync(null);

        Assert.True(viewModel.ShowResults);
        Assert.False(viewModel.ShowWelcome);
        Assert.Equal("2 groups · 3 extra copies · 3 KB you could free", viewModel.ResultSummary);
        Assert.Equal(2, viewModel.FilterOptions[0].Count);
        Assert.Equal(1, viewModel.FilterOptions[1].Count);
        Assert.Equal(1, viewModel.FilterOptions[3].Count);

        viewModel.SelectedFilterOption = viewModel.FilterOptions[3];
        Assert.Single(viewModel.VisibleGroups);
        Assert.True(viewModel.VisibleGroups[0].NeedsReview);

        viewModel.AutoSelectDuplicatesCommand.Execute(null);
        Assert.Equal("2 files selected · 2 KB", viewModel.SelectionSummary);
        Assert.Equal("Move 2 files to Recycle Bin", viewModel.RemoveButtonText);
        Assert.True(viewModel.DeleteSelectedCommand.CanExecute(null));
    }

    [Fact]
    public async Task Scan_ShowsAnErrorWhenTheFolderCannotBeScanned()
    {
        var viewModel = new MainViewModel(new ThrowingDuplicateDetector(), new FakeRecycleBinService(), () => Task.FromResult<string?>("/gone"));

        await viewModel.PickFolderCommand.ExecuteAsync(null);

        Assert.False(viewModel.IsScanning);
        Assert.True(viewModel.HasError);
        Assert.Contains("Couldn't scan this folder", viewModel.ErrorText);
    }

    [Fact]
    public async Task Scan_PassesTheSubfolderChoiceToTheDetector()
    {
        var detector = new FakeDuplicateDetector();
        var viewModel = new MainViewModel(detector, new FakeRecycleBinService(), () => Task.FromResult<string?>("/photos"))
        {
            IncludeSubfolders = false
        };

        await viewModel.PickFolderCommand.ExecuteAsync(null);

        Assert.False(detector.LastRecursive);
        Assert.True(viewModel.ShowNoDuplicates);
        Assert.True(viewModel.RescanCommand.CanExecute(null));
    }

    private static DuplicateGroup CreateGroup(params string[] paths)
        => CreateGroup(DuplicateMatchKind.ExactDuplicate, paths);

    private static DuplicateGroup CreateGroup(DuplicateMatchKind kind, params string[] paths)
    {
        var items = paths
            .Select((path, index) => new DuplicateImageItem(path, 1024, DateTimeOffset.UnixEpoch, 32, 32, index == 0))
            .ToArray();
        return new DuplicateGroup("group-1", kind, kind == DuplicateMatchKind.NeedsReview ? 0.75 : 1.0, items);
    }

    private sealed class FakeDuplicateDetector : IDuplicateDetector
    {
        public IReadOnlyList<DuplicateGroup> Groups { get; init; } = [];

        public bool? LastRecursive { get; private set; }

        public Task<IReadOnlyList<DuplicateGroup>> FindDuplicatesAsync(
            string folderPath,
            bool recursive = true,
            IProgress<ScanProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            LastRecursive = recursive;
            progress?.Report(new ScanProgress(2, 2, Groups.Count, null));
            return Task.FromResult(Groups);
        }
    }

    private sealed class BlockingDuplicateDetector : IDuplicateDetector
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<IReadOnlyList<DuplicateGroup>> FindDuplicatesAsync(
            string folderPath,
            bool recursive = true,
            IProgress<ScanProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            Started.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return [];
        }
    }

    private sealed class FakeRecycleBinService : IRecycleBinService
    {
        public List<string> MovedPaths { get; } = [];

        public Task MoveToRecycleBinAsync(IEnumerable<string> filePaths, CancellationToken cancellationToken = default)
        {
            MovedPaths.AddRange(filePaths);
            return Task.CompletedTask;
        }
    }

    private sealed class ThrowingDuplicateDetector : IDuplicateDetector
    {
        public Task<IReadOnlyList<DuplicateGroup>> FindDuplicatesAsync(
            string folderPath,
            bool recursive = true,
            IProgress<ScanProgress>? progress = null,
            CancellationToken cancellationToken = default)
            => throw new DirectoryNotFoundException(folderPath);
    }

    private sealed class FailingRecycleBinService : IRecycleBinService
    {
        public Task MoveToRecycleBinAsync(IEnumerable<string> filePaths, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("A file is open in another app.");
    }
}
