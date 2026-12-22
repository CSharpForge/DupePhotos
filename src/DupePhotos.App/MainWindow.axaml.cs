using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using DupePhotos.App.Services;
using DupePhotos.App.ViewModels;
using DupePhotos.Core;

namespace DupePhotos.App;

public sealed partial class MainWindow : Window
{
    public MainWindow()
        : this(null)
    {
    }

    public MainWindow(MainViewModel? viewModel)
    {
        InitializeComponent();

        DataContext = viewModel ?? new MainViewModel(
            DupePhotosCoreServiceFactory.CreateDuplicateDetector(),
            new RecycleBinService(),
            PickFolderAsync,
            ConfirmDeleteAsync,
            new ShellService());

        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DragLeaveEvent, OnDragLeave);
        AddHandler(DragDrop.DropEvent, OnDrop);
    }

    private MainViewModel ViewModel => (MainViewModel)DataContext!;

    private async Task<string?> PickFolderAsync()
    {
        if (!StorageProvider.CanPickFolder)
        {
            return null;
        }

        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Choose a folder to scan",
            AllowMultiple = false
        });

        return folders.Count == 0 ? null : folders[0].Path.LocalPath;
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        var canDrop = ViewModel.CanStartScan && !ViewModel.IsRemoving && e.DataTransfer.Contains(DataFormat.File);
        e.DragEffects = canDrop ? DragDropEffects.Copy : DragDropEffects.None;
        DropZone.Classes.Set("dragover", canDrop);
        e.Handled = true;
    }

    private void OnDragLeave(object? sender, DragEventArgs e)
    {
        DropZone.Classes.Set("dragover", false);
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        DropZone.Classes.Set("dragover", false);
        e.Handled = true;

        var items = e.DataTransfer.TryGetFiles();
        if (items is null || items.Length == 0)
        {
            return;
        }

        // A dropped folder is scanned as is. A dropped photo scans the folder it lives in.
        string? folder = null;
        foreach (var item in items)
        {
            var path = item.TryGetLocalPath();
            if (string.IsNullOrEmpty(path))
            {
                continue;
            }

            folder = Directory.Exists(path) ? path : Path.GetDirectoryName(path);
            if (folder is not null)
            {
                break;
            }
        }

        if (folder is null)
        {
            ViewModel.ErrorText = "That doesn't look like a folder on this PC. Drop a folder, or use Choose folder.";
            return;
        }

        await ViewModel.ScanFolderAsync(folder);
    }

    private Task<bool> ConfirmDeleteAsync(DeleteRequest request)
    {
        var permanent = request.RemovalKind == FileRemovalKind.PermanentDelete;
        var count = request.Paths.Count;
        var files = count == 1 ? "1 file" : $"{count:N0} files";
        var size = DuplicateItemViewModel.FormatBytes(request.TotalBytes);

        var title = permanent ? $"Delete {files} for good?" : $"Move {files} to the Recycle Bin?";
        var message = permanent
            ? $"This frees {size}. There's no trash or Recycle Bin on this system, so these files can't be restored."
            : $"This frees {size} once you empty the Recycle Bin. Until then you can restore them from there.";
        var confirmText = permanent ? "Delete for good" : "Move to Recycle Bin";

        var dialog = new Window
        {
            Title = permanent ? "Delete files" : "Move to Recycle Bin",
            Width = 460,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        dialog.Content = BuildConfirmationContent(dialog, title, message, confirmText, request.Paths);

        return dialog.ShowDialog<bool>(this);
    }

    private static Control BuildConfirmationContent(Window dialog, string title, string message, string confirmText, IReadOnlyList<string> paths)
    {
        var cancel = new Button
        {
            Content = "Cancel",
            MinWidth = 92,
            IsCancel = true,
            IsDefault = true,
        };
        var confirm = new Button
        {
            Content = confirmText,
            MinWidth = 150,
        };
        confirm.Classes.Add("danger");

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Margin = new Thickness(0, 6, 0, 0),
            Children = { cancel, confirm }
        };

        // Show the first few names so it's clear what is about to go.
        var preview = string.Join("\n", paths.Take(5).Select(Path.GetFileName));
        if (paths.Count > 5)
        {
            preview += $"\n…and {paths.Count - 5:N0} more";
        }

        var listBox = new Border
        {
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 8),
            Child = new TextBlock { Text = preview, FontSize = 12, TextWrapping = TextWrapping.Wrap },
        };
        listBox[!Border.BackgroundProperty] = listBox.GetResourceObservable("AppSurfaceAltBrush").ToBinding();

        var panel = new StackPanel
        {
            Spacing = 12,
            Margin = new Thickness(22),
            Children =
            {
                new TextBlock { Text = title, FontSize = 18, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
                listBox,
                buttons
            }
        };

        cancel.Click += OnCancelClicked;
        confirm.Click += OnConfirmClicked;
        return panel;

        void OnCancelClicked(object? sender, RoutedEventArgs args)
        {
            dialog.Close(false);
        }

        void OnConfirmClicked(object? sender, RoutedEventArgs args)
        {
            dialog.Close(true);
        }
    }
}
