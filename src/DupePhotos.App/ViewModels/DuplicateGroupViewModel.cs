using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DupePhotos.Core;

namespace DupePhotos.App.ViewModels;

public sealed partial class DuplicateGroupViewModel : ObservableObject
{
    public DuplicateGroupViewModel(DuplicateGroup group)
    {
        MatchKind = group.MatchKind;
        Confidence = group.Confidence;
        Items = new ObservableCollection<DuplicateItemViewModel>(group.Items.Select(item => new DuplicateItemViewModel(item)));

        foreach (var item in Items)
        {
            item.PropertyChanged += OnItemPropertyChanged;
        }

        Items.CollectionChanged += OnItemsChanged;
        UpdateHighlights();
    }

    /// <summary>Raised when any copy in this group is ticked or unticked.</summary>
    public event EventHandler? SelectionChanged;

    public DuplicateMatchKind MatchKind { get; }

    public double Confidence { get; }

    public ObservableCollection<DuplicateItemViewModel> Items { get; }

    public bool IsExact => MatchKind is DuplicateMatchKind.ExactDuplicate or DuplicateMatchKind.SameImageData;

    public bool IsSimilar => MatchKind == DuplicateMatchKind.LikelyVisualDuplicate;

    public bool NeedsReview => MatchKind == DuplicateMatchKind.NeedsReview;

    public string Title => MatchKind switch
    {
        DuplicateMatchKind.ExactDuplicate => "Exact copies",
        DuplicateMatchKind.SameImageData => "Same photo, different file",
        DuplicateMatchKind.LikelyVisualDuplicate => "Look the same",
        DuplicateMatchKind.NeedsReview => "Might be the same, check before removing",
        _ => "Duplicate group"
    };

    public string BadgeText => MatchKind switch
    {
        DuplicateMatchKind.ExactDuplicate => "Exact",
        DuplicateMatchKind.SameImageData => "Exact",
        DuplicateMatchKind.LikelyVisualDuplicate => "Similar",
        DuplicateMatchKind.NeedsReview => "Review",
        _ => "Match"
    };

    public string Subtitle => $"{Items.Count} copies · {ConfidenceText}";

    public string ConfidenceText => $"{Confidence * 100:0}% match";

    public int SelectedCount => Items.Count(item => item.IsSelectedForDelete);

    public long SelectedBytes => Items.Where(item => item.IsSelectedForDelete).Sum(item => item.SizeBytes);

    /// <summary>Every copy is ticked, so removing them would lose the photo entirely.</summary>
    public bool IsEveryCopySelected => Items.Count > 0 && Items.All(item => item.IsSelectedForDelete);

    /// <summary>Space freed by keeping only the suggested copy.</summary>
    public long ExtraBytes => Items.Where(item => !item.IsSuggestedKeep).Sum(item => item.SizeBytes);

    public int ExtraCount => Items.Count(item => !item.IsSuggestedKeep);

    /// <summary>Keeps this copy and ticks every other copy in the group for removal.</summary>
    [RelayCommand]
    private void KeepOnly(DuplicateItemViewModel? keep)
    {
        if (keep is null)
        {
            return;
        }

        foreach (var item in Items)
        {
            item.IsSelectedForDelete = !ReferenceEquals(item, keep);
        }
    }

    /// <summary>Unticks every copy in the group.</summary>
    [RelayCommand]
    private void KeepAll()
    {
        foreach (var item in Items)
        {
            item.IsSelectedForDelete = false;
        }
    }

    private void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DuplicateItemViewModel.IsSelectedForDelete))
        {
            RaiseSelectionChanged();
        }
    }

    private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null)
        {
            foreach (DuplicateItemViewModel item in e.OldItems)
            {
                item.PropertyChanged -= OnItemPropertyChanged;
            }
        }

        if (e.NewItems is not null)
        {
            foreach (DuplicateItemViewModel item in e.NewItems)
            {
                item.PropertyChanged += OnItemPropertyChanged;
            }
        }

        UpdateHighlights();
        OnPropertyChanged(nameof(Subtitle));
        OnPropertyChanged(nameof(ExtraBytes));
        OnPropertyChanged(nameof(ExtraCount));
        RaiseSelectionChanged();
    }

    private void RaiseSelectionChanged()
    {
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(SelectedBytes));
        OnPropertyChanged(nameof(IsEveryCopySelected));
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Marks the copy with the most pixels, the biggest file and the oldest date, when they differ.</summary>
    private void UpdateHighlights()
    {
        if (Items.Count == 0)
        {
            return;
        }

        var maxPixels = Items.Max(item => (long)item.Width * item.Height);
        var minPixels = Items.Min(item => (long)item.Width * item.Height);
        var maxBytes = Items.Max(item => item.SizeBytes);
        var minBytes = Items.Min(item => item.SizeBytes);
        var oldest = Items.Min(item => item.ModifiedAt);
        var newest = Items.Max(item => item.ModifiedAt);

        foreach (var item in Items)
        {
            item.IsHighestResolution = maxPixels != minPixels && (long)item.Width * item.Height == maxPixels;
            item.IsLargestFile = maxBytes != minBytes && item.SizeBytes == maxBytes;
            item.IsOldest = oldest != newest && item.ModifiedAt == oldest;
        }
    }
}
