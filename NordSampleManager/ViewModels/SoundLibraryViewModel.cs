using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NordSampleManager.Services;

namespace NordSampleManager.ViewModels;

public partial class SoundLibraryViewModel : ObservableObject
{
    private readonly NordLibraryClient client;

    public ObservableCollection<LibraryCatalogEntry> PianoCatalog { get; } = new();
    public ObservableCollection<LibraryCatalogEntry> SampleCategories { get; } = new();
    public ObservableCollection<SampleInstrument>    CategoryInstruments { get; } = new();

    [ObservableProperty] private bool   isLoadingCatalog;
    [ObservableProperty] private bool   isLoadingInstruments;
    [ObservableProperty] private string filterText = "";
    [ObservableProperty] private string selectedLibraryType = "Piano";  // "Piano" | "Sample"
    [ObservableProperty] private LibraryCatalogEntry? selectedCategory;
    [ObservableProperty] private object? selectedItem;  // LibraryCatalogEntry (piano) | SampleInstrument
    [ObservableProperty] private PianoDownloadOption? selectedDownloadOption;
    [ObservableProperty] private string? statusMessage;

    /// <summary>Set by the main window. Saving needs no Nord, only an idle window.</summary>
    [ObservableProperty] private bool canSave = true;

    /// <summary>Set by the main window. Installing needs a connected Nord and an idle window.</summary>
    [ObservableProperty] private bool canInstall;

    /// <summary>Set by the main window. Shown while no Nord is connected, or while connecting.</summary>
    [ObservableProperty] private string? deviceHint =
        "No Nord connected. You can still save sounds to this computer.";

    /// <summary>Download qualities of the selected piano (XL/L/M/S). Empty for samples.</summary>
    public ObservableCollection<PianoDownloadOption> DownloadOptions { get; } = new();

    /// <summary>True when the selected item is a piano, which offers several download qualities.</summary>
    public bool IsPianoSelected => SelectedItem is LibraryCatalogEntry;

    public SoundLibraryViewModel(NordLibraryClient client)
    {
        this.client = client;
    }

    partial void OnSelectedCategoryChanged(LibraryCatalogEntry? value)
    {
        if (value?.AccordionItemsUrl is not null)
            _ = LoadCategoryInstrumentsCommand.ExecuteAsync(value);
    }

    partial void OnSelectedItemChanged(object? value)
    {
        OnPropertyChanged(nameof(IsPianoSelected));
        DownloadOptions.Clear();
        SelectedDownloadOption = null;

        if (value is LibraryCatalogEntry { LibraryType: "Piano" } entry)
            _ = LoadPianoDownloadOptionsAsync(entry);
    }

    partial void OnFilterTextChanged(string value) => RefreshFilter();
    partial void OnSelectedLibraryTypeChanged(string value)
    {
        SelectedItem = null;
        RefreshFilter();
    }

    public IReadOnlyList<LibraryCatalogEntry> FilteredPianos =>
        string.IsNullOrWhiteSpace(FilterText)
            ? PianoCatalog
            : PianoCatalog.Where(p => p.Title.Contains(FilterText, StringComparison.OrdinalIgnoreCase)
                                    || p.Description.Contains(FilterText, StringComparison.OrdinalIgnoreCase)
                                    || p.Tags.Any(t => t.Contains(FilterText, StringComparison.OrdinalIgnoreCase)))
                          .ToList();

    public IReadOnlyList<SampleInstrument> FilteredInstruments =>
        string.IsNullOrWhiteSpace(FilterText)
            ? CategoryInstruments
            : CategoryInstruments.Where(i => i.Title.Contains(FilterText, StringComparison.OrdinalIgnoreCase))
                                 .ToList();

    [RelayCommand]
    private async Task LoadCatalogAsync(CancellationToken ct = default)
    {
        IsLoadingCatalog = true;
        StatusMessage = "Loading catalog…";
        try
        {
            // Fetch piano and sample catalogs in parallel.
            var pianoTask  = client.GetPianoCatalogAsync(ct);
            var sampleTask = client.GetSampleCatalogAsync(ct);
            await Task.WhenAll(pianoTask, sampleTask);
            var pianos  = pianoTask.Result;
            var samples = sampleTask.Result;

            PianoCatalog.Clear();
            foreach (var p in pianos) PianoCatalog.Add(p);

            SampleCategories.Clear();
            foreach (var s in samples) SampleCategories.Add(s);

            StatusMessage = $"{pianos.Count} pianos, {samples.Count} sample categories loaded.";
            RefreshFilter();
        }
        catch (Exception ex)
        {
            StatusMessage = $"Failed to load catalog: {ex.Message}";
        }
        finally
        {
            IsLoadingCatalog = false;
        }
    }

    [RelayCommand]
    private async Task LoadCategoryInstrumentsAsync(LibraryCatalogEntry category, CancellationToken ct = default)
    {
        if (category.AccordionItemsUrl is null) return;
        IsLoadingInstruments = true;
        CategoryInstruments.Clear();
        try
        {
            var instruments = await client.GetSampleInstrumentsAsync(category.AccordionItemsUrl, category.Title, ct);
            foreach (var i in instruments) CategoryInstruments.Add(i);
            RefreshFilter();
        }
        finally
        {
            IsLoadingInstruments = false;
        }
    }

    private async Task LoadPianoDownloadOptionsAsync(LibraryCatalogEntry entry)
    {
        if (string.IsNullOrEmpty(entry.PianoDownloadsUrl)) return;
        // No ConfigureAwait(false): the collections below are bound to the UI thread.
        var downloads = await client.GetPianoDownloadsAsync(
            NordLibraryClient.ExtractProductCode(entry.PianoDownloadsUrl));

        // The user may have selected another sound while the request was in flight.
        if (!ReferenceEquals(SelectedItem, entry)) return;
        if (downloads is null || downloads.Options.Count == 0)
        {
            StatusMessage = "Could not load the download options for this piano.";
            return;
        }

        DownloadOptions.Clear();
        foreach (var option in downloads.Options) DownloadOptions.Add(option);
        SelectedDownloadOption = PianoDownloadOption.PickDefault(downloads.Options);
    }

    private void RefreshFilter()
    {
        OnPropertyChanged(nameof(FilteredPianos));
        OnPropertyChanged(nameof(FilteredInstruments));
    }
}
