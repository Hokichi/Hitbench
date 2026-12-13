using CommunityToolkit.Mvvm.ComponentModel;
using Hitbench.Resources.DataModels;

namespace Hitbench.ViewModels.Popups;

public sealed partial class OHsBeatmapImportPopupVM : ObservableObject
{
    private int checkedCount;
    [ObservableProperty] private bool neverShowAgain;

    public OHsBeatmapImportPopupVM(IReadOnlyList<OHsBeatmapImportTrack>? tracks)
    {
        IsWarning = tracks is null;
        Rows = Array.AsReadOnly(tracks?.Select(track => new OHsBeatmapImportRow(track)).ToArray() ?? []);
        checkedCount = Rows.Count;
        foreach (var row in Rows)
            row.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName != nameof(OHsBeatmapImportRow.IsChecked)) return;
                var wasConfirmable = CanConfirm;
                checkedCount += row.IsChecked ? 1 : -1;
                if (CanConfirm != wasConfirmable) OnPropertyChanged(nameof(CanConfirm));
            };
    }

    public bool IsWarning { get; }
    public IReadOnlyList<OHsBeatmapImportRow> Rows { get; }
    public bool CanConfirm => IsWarning || checkedCount != 0;

    public IReadOnlyList<OHsBeatmapImportTrack> GetSelection() =>
        Array.AsReadOnly(Rows.Where(row => row.IsChecked).Select(row => row.Track).ToArray());
}
