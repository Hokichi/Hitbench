using Hitbench.Resources.DataModels;
using Hitbench.ViewModels.Popups;

namespace Hitbench.Test.Presentation;

public sealed class MappingConflictsPopupVMTests
{
    [Test]
    public void IncomingIsDefaultAndExactlyOneChoiceSurvives()
    {
        var vm = new MappingConflictsPopupVM([new("C3", "old/C3.wav", new[] { "new/C3.wav" })]);
        Assert.That(vm.Confirm()["C3"], Is.EqualTo("new/C3.wav"));
        var row = vm.Rows.Single(); var existing = row.Choices.Single(c => c.IsExisting);
        existing.IsChecked = true;
        Assert.That(vm.Confirm()["C3"], Is.EqualTo("old/C3.wav"));
        existing.IsChecked = false;
        Assert.That(existing.IsChecked, Is.True); Assert.That(row.Choices.Count(c => c.IsChecked), Is.EqualTo(1));
    }

    [Test]
    public void DuplicateIncomingFilesStayVisibleWithStableDefaultAndImmutableResult()
    {
        var input = new List<string> { "new/C#4.wav", "new/C#4.mp3", "new/C#4.ogg" };
        var conflict = new MappingConflict("C#4", null, input); input.Clear();
        var vm = new MappingConflictsPopupVM([conflict, new("C3", "old/C3.wav", new[] { "new/C3.wav" }, true)]);
        Assert.That(vm.Rows.Select(r => r.Key), Is.EqualTo(new[] { "C3", "C#4" }));
        Assert.That(vm.Rows.Last().Choices, Has.Count.EqualTo(3));
        Assert.That(vm.Confirm()["C#4"], Is.EqualTo("new/C#4.mp3"));
        var result = vm.Confirm(); vm.Rows.Last().Choices.Last().IsChecked = true;
        Assert.That(result["C#4"], Is.EqualTo("new/C#4.mp3"));
        Assert.That(vm.Rows.First().Choices.Single(c => c.IsExisting).IsMissing, Is.True);
    }

    [Test]
    public void OptionRowsPairOriginalChoicesAndKeepAdditionalIncomingFiles()
    {
        var vm = new MappingConflictsPopupVM([new("C3", "old/C3.wav", ["new/C3.wav", "new/C3.ogg"])]);
        var entry = vm.Rows.Single();

        Assert.That(vm.OptionRows, Has.Count.EqualTo(2));
        Assert.Multiple(() =>
        {
            Assert.That(vm.OptionRows.Select(row => row.Key), Is.EqualTo(new[] { "C3", "C3" }));
            Assert.That(vm.OptionRows[0].Existing, Is.SameAs(entry.ExistingChoices.Single()));
            Assert.That(vm.OptionRows[0].Incoming, Is.SameAs(entry.IncomingChoices[0]));
            Assert.That(vm.OptionRows[1].Existing, Is.Null);
            Assert.That(vm.OptionRows[1].Incoming, Is.SameAs(entry.IncomingChoices[1]));
        });
    }

    [Test]
    public void BulkSelectionKeepsOneChoicePerKeyAndPreservesChoicesOnTheRequestedSide()
    {
        var vm = new MappingConflictsPopupVM([
            new("C3", "old/C3.wav", ["new/C3.wav", "new/C3.ogg"], true),
            new("D3", null, ["new/D3.wav", "new/D3.ogg"]),
            new("E3", "old/E3.wav", [])
        ]);
        vm.Rows[1].IncomingChoices[1].IsChecked = true;

        Assert.That(vm.SelectAllExistingCommand.CanExecute(null), Is.True);
        vm.SelectAllExistingCommand.Execute(null);
        var existing = vm.Confirm();
        Assert.Multiple(() =>
        {
            Assert.That(existing["C3"], Is.EqualTo("old/C3.wav"));
            Assert.That(existing["D3"], Is.EqualTo("new/D3.wav"));
            Assert.That(existing["E3"], Is.EqualTo("old/E3.wav"));
        });

        Assert.That(vm.SelectAllIncomingCommand.CanExecute(null), Is.True);
        vm.SelectAllIncomingCommand.Execute(null);
        var incoming = vm.Confirm();
        Assert.Multiple(() =>
        {
            Assert.That(incoming["C3"], Is.EqualTo("new/C3.ogg"));
            Assert.That(incoming["D3"], Is.EqualTo("new/D3.wav"));
            Assert.That(incoming["E3"], Is.EqualTo("old/E3.wav"));
            Assert.That(vm.Rows.All(row => row.Choices.Count(choice => choice.IsChecked) == 1), Is.True);
        });
    }

    [TestCase(null, "new/C3.wav", false, true)]
    [TestCase("old/C3.wav", null, true, false)]
    [TestCase(null, null, false, false)]
    public void BulkActionRequiresACandidateOnItsSide(string? existing, string? incoming, bool canSelectExisting, bool canSelectIncoming)
    {
        var vm = new MappingConflictsPopupVM([new("C3", existing, incoming is null ? [] : [incoming])]);

        Assert.Multiple(() =>
        {
            Assert.That(vm.SelectAllExistingCommand.CanExecute(null), Is.EqualTo(canSelectExisting));
            Assert.That(vm.SelectAllIncomingCommand.CanExecute(null), Is.EqualTo(canSelectIncoming));
        });
    }
}