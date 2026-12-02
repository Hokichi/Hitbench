using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using Hitbench.Core.Constants;
using Hitbench.Resources.DataModels;

namespace Hitbench.ViewModels.Popups;

public sealed partial class MappingConflictsPopupVM
{
    public MappingConflictsPopupVM(IReadOnlyList<MappingConflict> conflicts)
    {
        Rows = Array.AsReadOnly(conflicts
            .OrderBy(conflict => InstrumentalKeys.TryGetIndex(conflict.Key, out var index) ? index : int.MaxValue)
            .Select(conflict => new MappingConflictEntry(conflict))
            .ToArray());
        OptionRows = Array.AsReadOnly(Rows.SelectMany(CreateOptionRows).ToArray());
    }

    public IReadOnlyList<MappingConflictEntry> Rows { get; }
    public IReadOnlyList<MappingConflictOptionRow> OptionRows { get; }
    public bool CanConfirm => Rows.Count > 0 && Rows.All(row => row.Choices.Count(choice => choice.IsChecked) == 1);

    public IReadOnlyDictionary<string, string> Confirm() => CanConfirm
        ? new ReadOnlyDictionary<string, string>(Rows.ToDictionary(row => row.Key, row => row.Choices.Single(choice => choice.IsChecked).FilePath))
        : new ReadOnlyDictionary<string, string>(new Dictionary<string, string>());

    private bool CanSelectAllExisting() => Rows.Any(row => row.ExistingChoices.Count > 0);
    private bool CanSelectAllIncoming() => Rows.Any(row => row.IncomingChoices.Count > 0);

    [RelayCommand(CanExecute = nameof(CanSelectAllExisting))]
    private void SelectAllExisting() => SelectAll(static row => row.ExistingChoices);

    [RelayCommand(CanExecute = nameof(CanSelectAllIncoming))]
    private void SelectAllIncoming() => SelectAll(static row => row.IncomingChoices);

    private void SelectAll(Func<MappingConflictEntry, IReadOnlyList<MappingConflictChoice>> getChoices)
    {
        foreach (var row in Rows)
        {
            var choices = getChoices(row);
            if (choices.Count > 0 && !choices.Any(choice => choice.IsChecked))
                choices[0].IsChecked = true;
        }
    }

    private static IEnumerable<MappingConflictOptionRow> CreateOptionRows(MappingConflictEntry entry)
    {
        var existing = entry.ExistingChoices.FirstOrDefault();
        var slots = Math.Max(existing is null ? 0 : 1, entry.IncomingChoices.Count);
        for (var index = 0; index < slots; index++)
            yield return new MappingConflictOptionRow(entry.Key, index == 0 ? existing : null, entry.IncomingChoices.ElementAtOrDefault(index), index == 0);
    }
}
