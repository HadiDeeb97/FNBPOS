using System.Collections.ObjectModel;
using UniPos.Core.Entities;
using UniPos.Core.Localization;
using UniPos.Core.Menu;
using UniPos.Core.Pricing;
using UniPos.Desktop.Converters;
using UniPos.Desktop.Infrastructure;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace UniPos.Desktop.ViewModels.Dialogs;

/// <summary>An item that can be picked for a part of a combo, as a button.</summary>
public sealed partial class ComboItemChoice(ComboChoice choice, string? notServed, Action<ComboItemChoice> pick) : ObservableObject
{
    public ComboChoice Choice { get; } = choice;
    public string Name => Choice.Product!.Name;
    public string PriceText => Choice.ExtraPrice == 0 ? "" : "+" + CurrencyFormat.Shown.Format(Choice.ExtraPrice);
    public bool CanPick { get; } = !choice.Product!.SoldOut && notServed is null;
    public string? SoldOutText { get; } = choice.Product!.SoldOut ? Loc.T("Menu.SoldOut") : notServed;

    [ObservableProperty]
    public partial bool IsPicked { get; set; }

    [RelayCommand]
    private void Toggle() => pick(this);
}

/// <summary>One part of the combo ("Drink"): its items, and the options of the one picked.</summary>
public sealed class ComboPartChoice
{
    private readonly Action _changed;

    public ComboPartChoice(ComboPart part, MenuPricing pricing, Action changed)
    {
        Part = part;
        _changed = changed;
        Options = ComboRules.Choices(part).Select(c => new ComboItemChoice(c, pricing.NotServed(c.Product!), Pick)).ToList();
        // Nothing to choose: already picked.
        if (Options.Count == 1) Pick(Options[0]);
    }

    public ComboPart Part { get; }
    public string Name => Part.Name;
    public string Rule => Loc.T("Picker.PickOne");
    public IReadOnlyList<ComboItemChoice> Options { get; }

    /// <summary>What the picked item asks (size, "no onions"...), right under it.</summary>
    public ObservableCollection<GroupChoice> Groups { get; } = [];

    public ComboPick? Picked => Options.FirstOrDefault(o => o.IsPicked) is { } item
        ? new ComboPick(item.Choice.Id, Groups.SelectMany(g => g.Options).Where(o => o.IsPicked).Select(o => o.Option.Id).ToList())
        : null;

    private void Pick(ComboItemChoice choice)
    {
        if (!choice.CanPick || choice.IsPicked) return;
        foreach (var other in Options) other.IsPicked = false;
        choice.IsPicked = true;
        Groups.Clear();
        foreach (var group in ModifierRules.ActiveGroups(choice.Choice.Product!)) Groups.Add(new GroupChoice(group, _changed));
        _changed();
    }
}

/// <summary>Asks what goes in a combo: one item for each part, with that item's own options, at the combo's price.</summary>
public sealed partial class ComboPickerViewModel : DialogViewModelBase
{
    private readonly Product _combo;
    private readonly MenuPricing _pricing;

    public ComboPickerViewModel(IDialogService dialogs, Product combo, MenuPricing pricing) : base(dialogs)
    {
        _combo = combo;
        _pricing = pricing;
        Parts = ComboRules.Parts(combo).Select(p => new ComboPartChoice(p, pricing, Refresh)).ToList();
        Refresh();
    }

    public override string Title => _combo.Name;
    public IReadOnlyList<ComboPartChoice>? Parts { get; }

    private List<ComboPick> Picks => Parts!.Select(p => p.Picked).OfType<ComboPick>().ToList();

    /// <summary>What was picked, in the combo's order.</summary>
    public IReadOnlyList<PickedPart> Picked => ComboRules.Resolve(_combo, Picks);

    [ObservableProperty]
    public partial string PriceText { get; private set; } = "";

    /// <summary>What still has to be picked; null when the combo can be added.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddCommand))]
    public partial string? Problem { get; private set; }

    private void Refresh()
    {
        if (Parts is null) return; // a part with nothing to choose picks it while the list is still being made
        Problem = ComboRules.Problem(_combo, Picks);
        // While something is missing: the combo with what was picked so far.
        var extras = Parts.SelectMany(p => p.Options).Where(o => o.IsPicked).Sum(o => o.Choice.ExtraPrice)
                     + Parts.SelectMany(p => p.Groups).SelectMany(g => g.Options).Where(o => o.IsPicked).Sum(o => o.Option.Price);
        PriceText = CurrencyFormat.Shown.Format(_pricing.Price(_combo, extras).Price);
    }

    [RelayCommand(CanExecute = nameof(CanAdd))]
    private void Add() => Close(true);

    private bool CanAdd() => Problem is null;

    [RelayCommand]
    private void Cancel() => Close(false);
}
