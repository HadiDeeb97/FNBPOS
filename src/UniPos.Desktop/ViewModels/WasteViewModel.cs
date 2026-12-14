using UniPos.Core;
using UniPos.Core.Entities;
using UniPos.Core.Localization;
using UniPos.Core.Text;
using UniPos.Data.Services;
using UniPos.Desktop.Infrastructure;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace UniPos.Desktop.ViewModels;

public sealed record WasteRow(WasteEntry Entry)
{
    public string Quantity => Entry.Unit is { } unit ? QuantityText.Format(Entry.Quantity, unit) : Entry.Quantity.ToString("0");
}

/// <summary>What was thrown away, why, and what it cost.</summary>
public sealed partial class WasteViewModel(
    IDialogService dialogs, WasteService waste, IngredientService ingredients, ProductService products, Session session)
    : ViewModelBase(dialogs), IPageViewModel
{
    public string Title => Loc.T("Nav.Waste");

    [ObservableProperty] public partial DateTime From { get; set; } = DateTime.Today.AddDays(-6);
    [ObservableProperty] public partial DateTime To { get; set; } = DateTime.Today;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TotalCost), nameof(ByReason))]
    public partial List<WasteRow> Rows { get; set; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UndoCommand))]
    public partial WasteRow? Selected { get; set; }

    public decimal TotalCost => Rows.Sum(r => r.Entry.Cost);

    /// <summary>"Expired $12.00 · Dropped $3.50", the costliest first.</summary>
    public string ByReason => string.Join("  ·  ", Rows.GroupBy(r => r.Entry.Reason)
        .Select(g => (Reason: g.Key, Cost: g.Sum(r => r.Entry.Cost)))
        .OrderByDescending(x => x.Cost)
        .Select(x => $"{Loc.EnumText(x.Reason)} {Converters.CurrencyFormat.Format(x.Cost)}"));

    private readonly LatestSearch _search = new();

    public Task OnNavigatedToAsync() => LoadAsync(immediately: true);

    partial void OnFromChanged(DateTime value) => _ = LoadAsync(immediately: false);
    partial void OnToChanged(DateTime value) => _ = LoadAsync(immediately: false);

    private async Task LoadAsync(bool immediately)
    {
        var (from, to) = From <= To ? (From.Date, To.Date) : (To.Date, From.Date);
        try
        {
            Func<CancellationToken, Task<List<WasteEntry>>> load = ct => waste.GetAsync(from, to.AddDays(1), ct);
            Action<List<WasteEntry>> apply = found =>
            {
                Rows = found.Select(w => new WasteRow(w)).ToList();
                Selected = Rows.FirstOrDefault();
            };
            await (immediately ? _search.RunNowAsync(load, apply) : _search.RunAsync(load, apply));
        }
        catch (Exception ex)
        {
            ReportLoadError(Loc.T("Waste.LoadFailed"), ex);
        }
    }

    [RelayCommand]
    private Task QuickRangeAsync(string range)
    {
        (From, To) = range switch
        {
            "week" => (DateTime.Today.AddDays(-6), DateTime.Today),
            "month" => (new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1), DateTime.Today),
            _ => (DateTime.Today, DateTime.Today),
        };
        return LoadAsync(immediately: true);
    }

    [RelayCommand]
    private Task RecordAsync() => RunAsync(async () =>
    {
        var editor = new WasteEditorViewModel(Dialogs, waste, session,
            await ingredients.GetAsync(), (await products.GetChoicesAsync()).Where(p => !p.IsCombo).ToList());
        if (!Dialogs.ShowDialog(editor)) return;
        Dialogs.Toast(Loc.T("Waste.Saved", editor.SavedName));
        await LoadAsync(immediately: true);
    });

    private bool HasSelection() => Selected is not null;

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task UndoAsync() => RunAsync(async () =>
    {
        if (Selected is not { } row || !Dialogs.Confirm(Loc.T("Waste.UndoConfirm", row.Entry.Name, row.Quantity))) return;
        await waste.UndoAsync(row.Entry.Id, session.User.Id);
        await LoadAsync(immediately: true);
    });
}

public sealed partial class WasteEditorViewModel(
    IDialogService dialogs, WasteService waste, Session session, List<Ingredient> ingredients, List<ItemChoice> items) : DialogViewModelBase(dialogs)
{
    public override string Title => Loc.T("Waste.Record");
    public List<Ingredient> Ingredients { get; } = ingredients;
    public List<ItemChoice> Items { get; } = items;
    public WasteReason[] Reasons { get; } = Enum.GetValues<WasteReason>();
    public string SavedName { get; private set; } = "";

    /// <summary>An item of the menu was wasted: its recipe is taken out of stock. Otherwise an ingredient.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Example))]
    public partial bool IsItem { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Example))]
    public partial Ingredient? SelectedIngredient { get; set; }

    [ObservableProperty] public partial ItemChoice? SelectedItem { get; set; }
    [ObservableProperty] public partial string Quantity { get; set; } = "";
    [ObservableProperty] public partial WasteReason? Reason { get; set; }
    [ObservableProperty] public partial string? Notes { get; set; }

    public string Example => IsItem ? Loc.T("Waste.ItemHint") : SelectedIngredient is { } i ? IngredientText.Example(i.Unit) : "";

    [RelayCommand]
    private Task SaveAsync() => RunAsync(async () =>
    {
        if (IsItem ? SelectedItem is null : SelectedIngredient is null) throw new BusinessRuleException(Loc.T("Err.ChooseWhatWasted"));
        if (Reason is not { } reason) throw new BusinessRuleException(Loc.T("Inventory.ChooseReason"));
        var quantity = IngredientText.Read(Quantity, IsItem ? IngredientUnit.Piece : SelectedIngredient!.Unit);
        var saved = await waste.RecordAsync(new WasteRequest(
            IsItem ? null : SelectedIngredient!.Id, IsItem ? SelectedItem!.Id : null, quantity, reason, Notes, session.User.Id));
        SavedName = saved.Name;
        Close(true);
    });

    [RelayCommand]
    private void Cancel() => Close(false);
}
