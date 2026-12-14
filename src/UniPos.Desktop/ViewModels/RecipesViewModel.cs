using System.Collections.ObjectModel;
using UniPos.Core;
using UniPos.Core.Entities;
using UniPos.Core.Localization;
using UniPos.Core.Menu;
using UniPos.Core.Text;
using UniPos.Data.Services;
using UniPos.Desktop.Infrastructure;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace UniPos.Desktop.ViewModels;

/// <summary>Which recipes are listed.</summary>
public enum RecipeFilter
{
    Items,
    Options,

    /// <summary>Items without a recipe yet: their sales take nothing out of stock.</summary>
    Missing,
}

/// <summary>An ingredient in the recipe being edited.</summary>
public sealed partial class RecipeLineRow(Ingredient ingredient, string amount) : ObservableObject
{
    public Ingredient Ingredient { get; } = ingredient;
    public string Name => Ingredient.Name;
    public string Example => IngredientText.Example(Ingredient.Unit);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CostText))]
    public partial string Amount { get; set; } = amount;

    /// <summary>The amount typed, in the ingredient's unit; null while it can't be read.</summary>
    public decimal? Quantity => QuantityText.TryParse(Amount, Ingredient.Unit, out var q) ? q : null;
    public string CostText => Quantity is { } q ? Converters.CurrencyFormat.Format(Money.Round(q * Ingredient.UnitCost)) : "?";
}

/// <summary>
/// What each item of the menu, and each option, uses of the ingredients. Selling it takes that out of stock, and its cost
/// follows the price of the ingredients.
/// </summary>
public sealed partial class RecipesViewModel : ViewModelBase, IPageViewModel
{
    private readonly RecipeService _recipes;
    private readonly IngredientService _ingredients;
    private readonly SettingsService _settings;
    private readonly LatestSearch _opening = new(TimeSpan.Zero);
    private List<RecipeRow> _all = [];

    public RecipesViewModel(IDialogService dialogs, RecipeService recipes, IngredientService ingredients, SettingsService settings) : base(dialogs)
    {
        (_recipes, _ingredients, _settings) = (recipes, ingredients, settings);
        Lines.CollectionChanged += (_, _) => RaiseTotals();
    }

    public string Title => Loc.T("Nav.Recipes");

    [ObservableProperty] public partial string SearchText { get; set; } = "";
    [ObservableProperty] public partial RecipeFilter Filter { get; set; }
    [ObservableProperty] public partial List<RecipeRow> Rows { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Hint), nameof(FoodCostText), nameof(CostText))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial RecipeRow? Selected { get; set; }

    [ObservableProperty] public partial List<Ingredient> Ingredients { get; set; } = [];

    /// <summary>Picked in the box under the recipe, to add.</summary>
    [ObservableProperty] public partial Ingredient? IngredientToAdd { get; set; }

    public ObservableCollection<RecipeLineRow> Lines { get; } = [];

    public string Hint => Loc.T(Selected?.Target.IsOption == true ? "Recipes.OptionHint" : "Recipes.ItemHint");

    private decimal Cost => Lines.Count == 0
        ? Selected?.Cost ?? 0
        : RecipeRules.Cost(Lines.Select(l => (l.Quantity ?? 0, l.Ingredient.UnitCost)));

    public string CostText => Converters.CurrencyFormat.Format(Cost);

    public string FoodCostText => Selected is { } row
        && RecipeRules.FoodCostPercent(Cost, row.Price, _settings.Current.TaxRate, _settings.Current.PricesIncludeTax) is { } percent ? $"{percent:0.#}%" : "–";

    public Task OnNavigatedToAsync() => LoadAsync();

    partial void OnSearchTextChanged(string value) => ShowRows();
    partial void OnFilterChanged(RecipeFilter value) => ShowRows();

    private async Task LoadAsync()
    {
        try
        {
            Ingredients = await _ingredients.GetAsync();
            _all = await _recipes.GetAllAsync();
            ShowRows();
        }
        catch (Exception ex)
        {
            ReportLoadError(Loc.T("Recipes.LoadFailed"), ex);
        }
    }

    private void ShowRows()
    {
        var target = Selected?.Target;
        Rows = _all.Where(r => Filter switch
            {
                RecipeFilter.Options => r.Target.IsOption,
                RecipeFilter.Missing => r is { HasRecipe: false, Target.IsOption: false },
                _ => !r.Target.IsOption,
            } && SmartSearch.Matches(SearchText, $"{r.Name} {r.Group}")).ToList();
        Selected = Rows.FirstOrDefault(r => r.Target == target) ?? Rows.FirstOrDefault();
    }

    async partial void OnSelectedChanged(RecipeRow? value)
    {
        Lines.Clear();
        if (value is null) return;
        try
        {
            // Only the item picked last is shown: a slower answer for another one is dropped.
            await _opening.RunNowAsync(ct => _recipes.GetLinesAsync(value.Target, ct), lines =>
            {
                Lines.Clear();
                foreach (var line in lines) AddLine(line.Ingredient!, QuantityText.FormatExact(line.Quantity, line.Ingredient!.Unit));
            });
        }
        catch (Exception ex)
        {
            ReportLoadError(Loc.T("Recipes.LoadFailed"), ex);
        }
    }

    private void AddLine(Ingredient ingredient, string amount)
    {
        var row = new RecipeLineRow(ingredient, amount);
        row.PropertyChanged += (_, _) => RaiseTotals();
        Lines.Add(row);
    }

    private void RaiseTotals()
    {
        OnPropertyChanged(nameof(CostText));
        OnPropertyChanged(nameof(FoodCostText));
    }

    [RelayCommand]
    private void AddIngredient()
    {
        if (Selected is null || IngredientToAdd is not { } ingredient) return;
        if (Lines.Any(l => l.Ingredient.Id == ingredient.Id)) Dialogs.Toast(Loc.T("Recipes.AlreadyThere", ingredient.Name), ToastKind.Info);
        else AddLine(ingredient, "");
        IngredientToAdd = null;
    }

    [RelayCommand]
    private void RemoveLine(RecipeLineRow? row)
    {
        if (row is not null) Lines.Remove(row);
    }

    private bool HasSelection() => Selected is not null;

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task SaveAsync() => RunAsync(async () =>
    {
        if (Selected is not { } row) return;
        if (Lines.Count == 0 && row.HasRecipe && !Dialogs.Confirm(Loc.T("Recipes.RemoveConfirm", row.Name))) return;
        var lines = Lines.Select(l => (l.Ingredient.Id, IngredientText.Read(l.Amount, l.Ingredient.Unit))).ToList();
        await _recipes.SaveAsync(row.Target, lines);
        Dialogs.Toast(Loc.T("Recipes.Saved", row.Name));
        await LoadAsync();
    });
}
