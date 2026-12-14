using UniPos.Core;
using UniPos.Core.Entities;
using UniPos.Core.Localization;
using UniPos.Core.Text;
using UniPos.Data.Services;
using UniPos.Desktop.Infrastructure;
using UniPos.Desktop.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace UniPos.Desktop.ViewModels;

/// <summary>An ingredient in the list, with its quantities as people read them ("2.5 kg").</summary>
public sealed record IngredientRow(Ingredient Ingredient)
{
    public string Name => Ingredient.Name;
    public string OnHand => QuantityText.Format(Ingredient.Stock, Ingredient.Unit);
    public string LowAt => QuantityText.Format(Ingredient.ReorderLevel, Ingredient.Unit);
    public string Pack => PackText.Describe(Ingredient.PackName, Ingredient.PackSize, Ingredient.Unit);
    public string UnitPrice => IngredientText.Price(Ingredient.UnitCost, Ingredient.Unit);
}

/// <summary>A change of the stock in the history.</summary>
public sealed record IngredientMovementRow(IngredientMovement Movement, IngredientUnit Unit)
{
    public string Change => QuantityText.FormatChange(Movement.QuantityChange, Unit);
    public string After => QuantityText.Format(Movement.QuantityAfter, Unit);
}

public static class IngredientText
{
    /// <summary>"$1.20 per kg", "$0.35 each": a gram or a millilitre costs too little to read.</summary>
    public static string Price(decimal unitCost, IngredientUnit unit) => unit switch
    {
        IngredientUnit.Gram => Loc.T("Ingredients.PerKilogram", Converters.CurrencyFormat.Format(Money.Round(unitCost * 1000))),
        IngredientUnit.Millilitre => Loc.T("Ingredients.PerLitre", Converters.CurrencyFormat.Format(Money.Round(unitCost * 1000))),
        _ => Loc.T("Ingredients.PerPiece", Converters.CurrencyFormat.Format(Money.Round(unitCost))),
    };

    /// <summary>What to type for a quantity: "250, 250 g or 2.5 kg".</summary>
    public static string Example(IngredientUnit unit) => unit switch
    {
        IngredientUnit.Gram => Loc.T("Ingredients.ExampleGram"),
        IngredientUnit.Millilitre => Loc.T("Ingredients.ExampleMillilitre"),
        _ => Loc.T("Ingredients.ExamplePiece"),
    };

    /// <summary>The quantity typed in a box, in the ingredient's unit.</summary>
    public static decimal Read(string? text, IngredientUnit unit) =>
        QuantityText.TryParse(text, unit, out var quantity) ? quantity : throw new BusinessRuleException(Loc.T("Err.QuantityNotUnderstood", text?.Trim(), Example(unit)));
}

/// <summary>The ingredients, what is left of them and where it went. What each item uses is on the Recipes page.</summary>
public sealed partial class IngredientsViewModel(IDialogService dialogs, IngredientService ingredients, SupplierService suppliers, Session session)
    : ViewModelBase(dialogs), IPageViewModel
{
    public string Title => Loc.T("Nav.Ingredients");

    [ObservableProperty] public partial string SearchText { get; set; } = "";
    [ObservableProperty] public partial bool LowOnly { get; set; }
    [ObservableProperty] public partial bool IncludeInactive { get; set; }
    [ObservableProperty] public partial List<IngredientRow> Items { get; set; } = [];
    [ObservableProperty] public partial List<IngredientMovementRow> Movements { get; set; } = [];
    [ObservableProperty] public partial IngredientSummary? Summary { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(EditCommand), nameof(AdjustCommand), nameof(CountCommand), nameof(DeleteCommand))]
    public partial IngredientRow? SelectedItem { get; set; }

    private readonly LatestSearch _search = new();

    public Task OnNavigatedToAsync() => RefreshAsync();

    partial void OnSearchTextChanged(string value) => _ = LoadAsync(immediately: false);
    partial void OnLowOnlyChanged(bool value) => _ = LoadAsync();
    partial void OnIncludeInactiveChanged(bool value) => _ = LoadAsync();

    async partial void OnSelectedItemChanged(IngredientRow? value)
    {
        try
        {
            var movements = value is null ? [] : await ingredients.GetMovementsAsync(value.Ingredient.Id);
            // A slower answer for another ingredient is dropped.
            if (ReferenceEquals(SelectedItem, value)) Movements = movements.Select(m => new IngredientMovementRow(m, value!.Ingredient.Unit)).ToList();
        }
        catch (Exception ex)
        {
            ReportLoadError(Loc.T("Inventory.HistoryFailed"), ex);
        }
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        await LoadAsync();
        try
        {
            Summary = await ingredients.GetSummaryAsync();
        }
        catch (Exception ex)
        {
            ReportLoadError(Loc.T("Ingredients.LoadFailed"), ex);
        }
    }

    private async Task LoadAsync(bool immediately = true, int? selectId = null)
    {
        var id = selectId ?? SelectedItem?.Ingredient.Id;
        var (text, low, inactive) = (SearchText, LowOnly, IncludeInactive);
        try
        {
            Func<CancellationToken, Task<List<Ingredient>>> load = ct => ingredients.GetAsync(text, low, inactive, ct);
            Action<List<Ingredient>> apply = found =>
            {
                Items = found.Select(i => new IngredientRow(i)).ToList();
                SelectedItem = Items.FirstOrDefault(i => i.Ingredient.Id == id) ?? Items.FirstOrDefault();
            };
            await (immediately ? _search.RunNowAsync(load, apply) : _search.RunAsync(load, apply));
        }
        catch (Exception ex)
        {
            ReportLoadError(Loc.T("Ingredients.LoadFailed"), ex);
        }
    }

    private bool HasSelection() => SelectedItem is not null;

    [RelayCommand]
    private Task NewAsync() => OpenEditorAsync(null);

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task EditAsync() => OpenEditorAsync(SelectedItem?.Ingredient);

    private Task OpenEditorAsync(Ingredient? ingredient) => RunAsync(async () =>
    {
        var all = await suppliers.GetAllAsync(includeInactive: true);
        var editor = new IngredientEditorViewModel(Dialogs, ingredients, session, ingredient,
            all.Where(s => s.IsActive || s.Id == ingredient?.SupplierId).ToList());
        if (!Dialogs.ShowDialog(editor)) return;
        await RefreshAsync();
        SelectedItem = Items.FirstOrDefault(i => i.Ingredient.Id == editor.SavedId) ?? SelectedItem;
    });

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task AdjustAsync()
    {
        if (SelectedItem is { } row && Dialogs.ShowDialog(new IngredientAdjustViewModel(Dialogs, ingredients, session, row))) await RefreshAsync();
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task CountAsync() => RunAsync(async () =>
    {
        if (SelectedItem is not { Ingredient: var item } row) return;
        var typed = Dialogs.Prompt(Loc.T("Inventory.StockCount"), Loc.T("Ingredients.CountPrompt", item.Name, row.OnHand, IngredientText.Example(item.Unit)));
        if (typed is null) return;
        var saved = await ingredients.CountAsync(item.Id, IngredientText.Read(typed, item.Unit), null, session.User.Id);
        Dialogs.Toast(Loc.T("Inventory.CountSaved", item.Name, QuantityText.Format(saved.Stock, saved.Unit)));
        await RefreshAsync();
    });

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task DeleteAsync() => RunAsync(async () =>
    {
        if (SelectedItem is not { Ingredient: var item }) return;
        if (!Dialogs.Confirm(Loc.T("Ingredients.DeleteConfirm", item.Name))) return;
        var gone = await ingredients.DeleteAsync(item.Id);
        Dialogs.Toast(Loc.T(gone ? "Ingredients.Deleted" : "Ingredients.SwitchedOff", item.Name), ToastKind.Info);
        await RefreshAsync();
    });

    [RelayCommand]
    private void Export()
    {
        var path = Dialogs.SaveFile(Loc.T("Inventory.ExportTitle"), Loc.T("Common.CsvFilter"), $"ingredients_{DateTime.Today:yyyyMMdd}.csv");
        if (path is null) return;
        try
        {
            CsvExporter.Write(path,
                [Loc.T("Ingredients.Ingredient"), Loc.T("Ingredients.Unit"), Loc.T("Inventory.OnHand"), Loc.T("Ingredients.LowAt"), Loc.T("Ingredients.Pack"),
                    Loc.T("Ingredients.PackPrice"), Loc.T("Inventory.StockValueCost"), Loc.T("Common.Supplier")],
                Items.Select(i => i.Ingredient).Select(i => new object?[]
                {
                    i.Name, Loc.EnumText(i.Unit), i.Stock, i.ReorderLevel, PackText.Describe(i.PackName, i.PackSize, i.Unit), i.PackCost, i.StockValue, i.Supplier?.Name,
                }));
            Dialogs.Toast(Loc.T("Common.Exported", Items.Count));
        }
        catch (Exception ex)
        {
            Dialogs.Error(Loc.T("Common.ExportFailed"), ex);
        }
    }
}

public sealed partial class IngredientEditorViewModel : DialogViewModelBase
{
    /// <summary>"(none)" at the top of the suppliers.</summary>
    private static Supplier NoSupplier => new() { Id = 0, Name = Loc.T("Ingredients.NoSupplier") };

    private readonly IngredientService _ingredients;
    private readonly Session _session;
    private readonly int _id;

    public IngredientEditorViewModel(IDialogService dialogs, IngredientService ingredients, Session session, Ingredient? ingredient, List<Supplier> suppliers)
        : base(dialogs)
    {
        (_ingredients, _session) = (ingredients, session);
        Suppliers = [NoSupplier, .. suppliers];
        SelectedSupplier = Suppliers.FirstOrDefault(s => s.Id == ingredient?.SupplierId) ?? Suppliers[0];
        if (ingredient is null) return;
        _id = SavedId = ingredient.Id;
        Name = ingredient.Name;
        Unit = ingredient.Unit;
        PackName = ingredient.PackName;
        PackSize = QuantityText.FormatExact(ingredient.PackSize, ingredient.Unit);
        PackCost = ingredient.PackCost;
        LowAt = QuantityText.FormatExact(ingredient.ReorderLevel, ingredient.Unit);
        IsActive = ingredient.IsActive;
    }

    public override string Title => IsNew ? Loc.T("Ingredients.New") : Loc.T("Ingredients.Edit", Name);
    public bool IsNew => _id == 0;
    public int SavedId { get; private set; }
    public IngredientUnit[] Units { get; } = Enum.GetValues<IngredientUnit>();
    public List<Supplier> Suppliers { get; }

    [ObservableProperty] public partial string Name { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Example), nameof(PriceText))]
    public partial IngredientUnit Unit { get; set; }

    [ObservableProperty] public partial string? PackName { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PriceText))]
    public partial string PackSize { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PriceText))]
    public partial decimal PackCost { get; set; }

    [ObservableProperty] public partial string LowAt { get; set; } = "";
    [ObservableProperty] public partial string OpeningStock { get; set; } = "";
    [ObservableProperty] public partial Supplier SelectedSupplier { get; set; }
    [ObservableProperty] public partial bool IsActive { get; set; } = true;

    public string Example => IngredientText.Example(Unit);

    /// <summary>"= $1.20 per kg", so a wrong pack size stands out.</summary>
    public string PriceText => QuantityText.TryParse(PackSize, Unit, out var size) && size > 0 ? "= " + IngredientText.Price(PackCost / size, Unit) : "";

    [RelayCommand]
    private Task SaveAsync() => RunAsync(async () =>
    {
        decimal Optional(string? text) => string.IsNullOrWhiteSpace(text) ? 0 : IngredientText.Read(text, Unit);
        var saved = await _ingredients.SaveAsync(new Ingredient
        {
            Id = _id, Name = Name ?? "", Unit = Unit, PackName = PackName, PackSize = IngredientText.Read(PackSize, Unit), PackCost = PackCost,
            ReorderLevel = Optional(LowAt), SupplierId = SelectedSupplier is { Id: > 0 } s ? s.Id : null, IsActive = IsActive,
        }, IsNew ? Optional(OpeningStock) : 0, _session.User.Id);
        SavedId = saved.Id;
        Close(true);
    });

    [RelayCommand]
    private void Cancel() => Close(false);
}

public sealed partial class IngredientAdjustViewModel(IDialogService dialogs, IngredientService ingredients, Session session, IngredientRow item)
    : DialogViewModelBase(dialogs)
{
    public override string Title => Loc.T("Inventory.AdjustStock");
    public IngredientRow Item { get; } = item;
    public string Example => IngredientText.Example(Item.Ingredient.Unit);

    /// <summary>What was thrown away isn't here: it goes in the waste log.</summary>
    public AdjustmentReason[] Reasons { get; } =
    [
        new(Loc.T("Inventory.Reason.Received"), StockMovementType.PurchaseReceipt, +1),
        new(Loc.T("Inventory.Reason.Lost"), StockMovementType.Adjustment, -1),
        new(Loc.T("Inventory.Reason.ReturnedToSupplier"), StockMovementType.Adjustment, -1),
        new(Loc.T("Inventory.Reason.FoundPlus"), StockMovementType.Adjustment, +1),
        new(Loc.T("Inventory.Reason.CorrectionMinus"), StockMovementType.Adjustment, -1),
    ];

    [ObservableProperty] public partial AdjustmentReason? SelectedReason { get; set; }
    [ObservableProperty] public partial string Quantity { get; set; } = "";
    [ObservableProperty] public partial string? Notes { get; set; }

    [RelayCommand]
    private Task SaveAsync() => RunAsync(async () =>
    {
        if (SelectedReason is null) throw new BusinessRuleException(Loc.T("Inventory.ChooseReason"));
        var quantity = IngredientText.Read(Quantity, Item.Ingredient.Unit);
        if (quantity <= 0) throw new BusinessRuleException(Loc.T("Err.WasteQtyPositive"));
        var notes = string.IsNullOrWhiteSpace(Notes) ? SelectedReason.Label : $"{SelectedReason.Label}: {Notes}";
        await ingredients.AdjustAsync(Item.Ingredient.Id, SelectedReason.Sign * quantity, SelectedReason.Type, notes, session.User.Id);
        Close(true);
    });

    [RelayCommand]
    private void Cancel() => Close(false);
}
