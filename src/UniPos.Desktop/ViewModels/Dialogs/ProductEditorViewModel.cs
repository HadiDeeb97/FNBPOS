using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Media;
using UniPos.Core;
using UniPos.Core.Entities;
using UniPos.Core.Menu;
using UniPos.Data.Services;
using UniPos.Desktop.Infrastructure;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UniPos.Core.Localization;

namespace UniPos.Desktop.ViewModels.Dialogs;

/// <summary>A modifier group in the item editor: ticked when the item asks it, in the order shown.</summary>
public sealed partial class GroupLink(ModifierGroup group, bool isChecked) : ObservableObject
{
    public ModifierGroup Group { get; } = group;
    public string Name => Group.Name;

    /// <summary>"Pick 1 · Small, Medium, Large".</summary>
    public string Summary { get; } = ModifierGroupsViewModel.RuleText(group) + " · " + string.Join(", ", group.Options.Select(o => o.Name));

    [ObservableProperty]
    public partial bool IsChecked { get; set; } = isChecked;
}

/// <summary>An item that can be picked for a part of a combo, in the item editor.</summary>
public sealed partial class ComboChoiceRow(int productId, string name) : ObservableObject
{
    public int ProductId { get; } = productId;
    public string Name { get; } = name;

    [ObservableProperty]
    public partial decimal ExtraPrice { get; set; }
}

/// <summary>One thing to choose in a combo ("Drink") and the items offered for it, in the item editor.</summary>
public sealed partial class ComboPartRow(IReadOnlyList<ItemChoice> menu) : ObservableObject
{
    public int Id { get; init; }

    /// <summary>Its own list: typing in one part's search box would otherwise filter the others' too.</summary>
    public IReadOnlyList<ItemChoice> Menu { get; } = menu.ToList();

    [ObservableProperty]
    public partial string Name { get; set; } = "";

    public ObservableCollection<ComboChoiceRow> Choices { get; } = [];

    [ObservableProperty]
    public partial ItemChoice? ItemToAdd { get; set; }

    [RelayCommand]
    private void AddChoice()
    {
        if (ItemToAdd is not { } item) return;
        if (Choices.All(c => c.ProductId != item.Id)) Choices.Add(new ComboChoiceRow(item.Id, item.Name));
        ItemToAdd = null;
    }

    [RelayCommand]
    private void RemoveChoice(ComboChoiceRow? choice)
    {
        if (choice is not null) Choices.Remove(choice);
    }

    public ComboPart ToEntity()
    {
        AddChoice(); // one chosen but not added yet was meant to be
        return new ComboPart
        {
            Id = Id, Name = Name ?? "",
            Choices = Choices.Select(c => new ComboChoice { ProductId = c.ProductId, ExtraPrice = c.ExtraPrice }).ToList(),
        };
    }
}

/// <summary>Create or edit a menu item: price, code, stock, and the modifier groups it asks.</summary>
public sealed partial class ProductEditorViewModel : DialogViewModelBase
{
    public override System.Windows.Size? WindowSize => new(width: 1040, height: 720);

    private readonly ProductService _products;
    private readonly ProductPhotoService _photos;
    private readonly Session _session;

    /// <summary>The item being edited; 0 for a new one (also after "Save &amp; add new").</summary>
    private int _id;

    private ProductEditorViewModel(IDialogService dialogs, ProductService products, ProductPhotoService photos, Session session, Product? product) : base(dialogs)
    {
        _products = products;
        _photos = photos;
        _session = session;
        _id = product?.Id ?? 0;
        if (product is null) return;

        Name = product.Name;
        Description = product.Description;
        Code = product.Sku;
        Barcode = product.Barcode;
        Price = product.Price;
        Cost = product.Cost;
        TakeawayPrice = product.TakeawayPrice;
        DeliveryPrice = product.DeliveryPrice;
        AgeRestricted = product.AgeRestricted;
        IsCombo = product.IsCombo;
        IsActive = product.IsActive;
        SoldOut = product.SoldOut;
        TrackStock = product.TrackStock;
        ReorderLevel = product.ReorderLevel;
        StockOnHand = product.StockQuantity;
    }

    public static async Task<ProductEditorViewModel> CreateAsync(
        IDialogService dialogs, ProductService products, CategoryService categories, SupplierService suppliers,
        ModifierService modifiers, KitchenService kitchen, RecipeService recipes, ProductPhotoService photos, Session session, Product? product)
    {
        var vm = new ProductEditorViewModel(dialogs, products, photos, session, product)
        {
            // Active ones, plus the item's own even if it was deactivated since: otherwise saving would quietly move
            // the item to another category or drop its supplier.
            Categories = (await categories.GetAllAsync(includeInactive: true)).Where(c => c.IsActive || c.Id == product?.CategoryId).ToList(),
            Suppliers = (await suppliers.GetAllAsync(includeInactive: true)).Where(s => s.IsActive || s.Id == product?.SupplierId).ToList(),
        };
        vm.CostFromRecipe = product is not null && (await recipes.GetCostedAsync()).Contains(new RecipeTarget(product.Id, IsOption: false));
        vm.SelectedCategory = vm.Categories.FirstOrDefault(c => c.Id == product?.CategoryId) ?? vm.Categories.FirstOrDefault();
        vm.SelectedSupplier = vm.Suppliers.FirstOrDefault(s => s.Id == product?.SupplierId);
        // Active stations, plus the item's own if switched off since (saving would otherwise drop it).
        vm.Stations = [NoStation, .. (await kitchen.GetStationsAsync(includeInactive: true)).Where(s => s.IsActive || s.Id == product?.StationId)];
        vm.SelectedStation = vm.Stations.FirstOrDefault(s => s.Id == product?.StationId) ?? vm.Stations[0];

        if (product is not null && (await photos.GetAsync([product.Id])).FirstOrDefault() is { } photo) vm.Photo = ProductPhotos.TryDecode(photo.Image);

        vm._menu = (await products.GetChoicesAsync()).Where(c => !c.IsCombo && c.Id != product?.Id).ToList();
        foreach (var part in product is null ? [] : ComboRules.Parts(product))
        {
            var row = new ComboPartRow(vm._menu) { Id = part.Id, Name = part.Name };
            foreach (var c in part.Choices.OrderBy(c => c.SortOrder).ThenBy(c => c.Id))
                row.Choices.Add(new ComboChoiceRow(c.ProductId, c.Product?.Name ?? "") { ExtraPrice = c.ExtraPrice });
            vm.Parts.Add(row);
        }

        // The item's groups first, in its order, then the others A–Z.
        var all = await modifiers.GetGroupsAsync(includeInactive: true);
        var own = product?.ModifierGroups.OrderBy(g => g.SortOrder).Select(g => g.ModifierGroupId).ToList() ?? [];
        foreach (var id in own)
            if (all.FirstOrDefault(g => g.Id == id) is { } group) vm.Groups.Add(new GroupLink(group, isChecked: true));
        foreach (var group in all.Where(g => g.IsActive && !own.Contains(g.Id))) vm.Groups.Add(new GroupLink(group, isChecked: false));
        return vm;
    }

    public override string Title => _id == 0 ? Loc.T("ProductEditor.New") : Loc.T("ProductEditor.Edit", Name);

    public bool IsNew => _id == 0;

    /// <summary>"Save &amp; add new" for a new item; for one being edited it saves and starts a similar new one.</summary>
    public string SaveAndNewText => IsNew ? Loc.T("ProductEditor.SaveAndNew") : Loc.T("ProductEditor.SaveAndSimilar");

    /// <summary>"Save &amp; add new" keeps everything but the name for the next item (remembered on this PC).</summary>
    [ObservableProperty]
    public partial bool KeepDetails { get; set; } = LocalPreferences.Current.KeepProductDetails;

    partial void OnKeepDetailsChanged(bool value)
    {
        LocalPreferences.Current.KeepProductDetails = value;
        LocalPreferences.Current.Save();
    }

    /// <summary>"Saved "Nutella crepe" ✓" after "Save &amp; add new", so it's clear the last one went in.</summary>
    [ObservableProperty]
    public partial string? SavedMessage { get; private set; }

    /// <summary>At least one item was saved, even if the window is then cancelled: the list should refresh.</summary>
    public bool SavedAny { get; private set; }

    /// <summary>Asks the view to put the cursor in the name box (ready for the next item).</summary>
    public event EventHandler? FocusNameRequested;

    public List<Category> Categories { get; private init; } = [];
    public List<Supplier> Suppliers { get; private init; } = [];

    /// <summary>"No ticket" first (packaged goods), then the kitchen, bar...</summary>
    public List<Station> Stations { get; private set; } = [];

    private static Station NoStation => new() { Id = 0, Name = Loc.T("Menu.NoStation") };

    /// <summary>Where it is made: its tickets print there.</summary>
    [ObservableProperty] public partial Station? SelectedStation { get; set; }

    [ObservableProperty] public partial string Name { get; set; } = "";
    [ObservableProperty] public partial string? Description { get; set; }
    [ObservableProperty] public partial string? Code { get; set; }
    [ObservableProperty] public partial string? Barcode { get; set; }
    [ObservableProperty] public partial decimal Price { get; set; }
    [ObservableProperty] public partial decimal Cost { get; set; }

    /// <summary>Other prices for takeaway and delivery; empty for the same one.</summary>
    [ObservableProperty] public partial decimal? TakeawayPrice { get; set; }
    [ObservableProperty] public partial decimal? DeliveryPrice { get; set; }
    public bool ShowTakeawayPrice => _session.Features is { OrderTypePrices: true, Takeaway: true };
    public bool ShowDeliveryPrice => _session.Features is { OrderTypePrices: true, Delivery: true };
    public bool ShowTypePrices => ShowTakeawayPrice || ShowDeliveryPrice;

    // ---- Photo (on its card on the touch register) ----

    /// <summary>The photo chosen here but not saved yet; null while none was, or to remove the one it has.</summary>
    private byte[]? _newPhoto;
    private bool _photoChanged;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPhoto))]
    public partial ImageSource? Photo { get; private set; }

    public bool HasPhoto => Photo is not null;

    [RelayCommand]
    private void ChoosePhoto()
    {
        var path = Dialogs.OpenFile(Loc.T("ProductEditor.PhotoChooseTitle"), Loc.T("Logo.Filter"));
        if (path is null) return;
        try
        {
            _newPhoto = ProductPhotos.Prepare(File.ReadAllBytes(path));
            Photo = ProductPhotos.TryDecode(_newPhoto);
            _photoChanged = true;
        }
        catch (Exception ex) when (ex is BusinessRuleException or IOException or UnauthorizedAccessException)
        {
            Dialogs.Warning(ex.Message);
        }
    }

    [RelayCommand]
    private void RemovePhoto()
    {
        _newPhoto = null;
        Photo = null;
        _photoChanged = true;
    }

    [ObservableProperty] public partial bool AgeRestricted { get; set; }
    public bool ShowAgeCheck => _session.Features.AgeCheck;

    /// <summary>Several items at one price: what can be picked is listed on the right instead of the options.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MarginText))]
    public partial bool IsCombo { get; set; }
    public bool ShowComboChoice => _session.Features.Combos || IsCombo;

    private IReadOnlyList<ItemChoice> _menu = [];
    public ObservableCollection<ComboPartRow> Parts { get; } = [];

    partial void OnIsComboChanged(bool value)
    {
        if (value && Parts.Count == 0 && _menu.Count > 0) AddPart();
    }

    [RelayCommand]
    private void AddPart() => Parts.Add(new ComboPartRow(_menu));

    [RelayCommand]
    private void RemovePart(ComboPartRow? part)
    {
        if (part is not null) Parts.Remove(part);
    }

    [RelayCommand]
    private void MovePartUp(ComboPartRow part)
    {
        var i = Parts.IndexOf(part);
        if (i > 0) Parts.Move(i, i - 1);
    }

    [ObservableProperty] public partial bool IsActive { get; set; } = true;
    [ObservableProperty] public partial bool SoldOut { get; set; }
    [ObservableProperty] public partial bool TrackStock { get; set; }

    /// <summary>It has a recipe: its cost is worked out from the ingredients, not typed.</summary>
    [ObservableProperty] public partial bool CostFromRecipe { get; set; }
    [ObservableProperty] public partial int OpeningStock { get; set; }
    [ObservableProperty] public partial int ReorderLevel { get; set; } = 2;
    [ObservableProperty] public partial Category? SelectedCategory { get; set; }
    [ObservableProperty] public partial Supplier? SelectedSupplier { get; set; }

    /// <summary>Stock of an item being edited (changed on the stock screen, not here).</summary>
    public int StockOnHand { get; }

    public string MarginText => Price <= 0 || IsCombo ? "" : Loc.T("ProductEditor.Margin", (Price - Cost) / Price * 100m);

    partial void OnPriceChanged(decimal value) => OnPropertyChanged(nameof(MarginText));
    partial void OnCostChanged(decimal value) => OnPropertyChanged(nameof(MarginText));

    /// <summary>Every modifier group, the ones this item asks ticked, in the order the till asks them.</summary>
    public ObservableCollection<GroupLink> Groups { get; } = [];

    [RelayCommand]
    private void MoveGroupUp(GroupLink link)
    {
        var i = Groups.IndexOf(link);
        if (i > 0) Groups.Move(i, i - 1);
    }

    [RelayCommand]
    private void MoveGroupDown(GroupLink link)
    {
        var i = Groups.IndexOf(link);
        if (i >= 0 && i < Groups.Count - 1) Groups.Move(i, i + 1);
    }

    [RelayCommand]
    private Task SaveAsync() => RunAsync(async () =>
    {
        await SaveProductAsync();
        Close(true);
    });

    /// <summary>
    /// Saves, then stays open for the next item: with the same details (only the name to type, a new code) when "keep
    /// details" is ticked or an item was being edited, else empty.
    /// </summary>
    [RelayCommand]
    private Task SaveAndNewAsync() => RunAsync(async () =>
    {
        var keep = KeepDetails || !IsNew;
        await SaveProductAsync();
        SavedAny = true;
        var savedName = Name.Trim();

        _id = 0;
        _newPhoto = null; // the photo is of the item just saved, also when the next one keeps its details
        _photoChanged = false;
        Photo = null;
        Code = Barcode = null;
        OpeningStock = 0;
        CostFromRecipe = false;
        if (!keep)
        {
            Description = null;
            Price = Cost = 0;
            TakeawayPrice = DeliveryPrice = null;
            AgeRestricted = IsCombo = false;
            IsActive = true;
            SoldOut = TrackStock = false;
            ReorderLevel = 2;
            SelectedCategory = Categories.FirstOrDefault(c => c.IsActive) ?? Categories.FirstOrDefault();
            SelectedSupplier = null;
            foreach (var link in Groups) link.IsChecked = false;
            Parts.Clear();
        }
        else
        {
            // The same parts for the next combo, as its own.
            var copies = Parts.Select(p => p.ToEntity()).ToList();
            var names = Parts.SelectMany(p => p.Choices).DistinctBy(c => c.ProductId).ToDictionary(c => c.ProductId, c => c.Name);
            Parts.Clear();
            foreach (var part in copies)
            {
                var row = new ComboPartRow(_menu) { Name = part.Name };
                foreach (var c in part.Choices) row.Choices.Add(new ComboChoiceRow(c.ProductId, names[c.ProductId]) { ExtraPrice = c.ExtraPrice });
                Parts.Add(row);
            }
        }
        Name = "";
        SavedMessage = Loc.T("ProductEditor.SavedNext", savedName);
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(IsNew));
        OnPropertyChanged(nameof(SaveAndNewText));
        FocusNameRequested?.Invoke(this, EventArgs.Empty);
    });

    private async Task SaveProductAsync()
    {
        if (SelectedCategory is null) throw new BusinessRuleException(Loc.T("ProductEditor.NeedCategory"));
        var product = new Product
        {
            Id = _id,
            Name = Name ?? "",
            Description = Description,
            Sku = Code ?? "",
            Barcode = Barcode,
            Price = Price,
            Cost = Cost,
            TakeawayPrice = TakeawayPrice,
            DeliveryPrice = DeliveryPrice,
            AgeRestricted = AgeRestricted,
            IsCombo = IsCombo,
            ComboParts = IsCombo ? Parts.Select(p => p.ToEntity()).ToList() : [],
            IsActive = IsActive,
            SoldOut = SoldOut,
            TrackStock = TrackStock,
            StockQuantity = Math.Max(0, OpeningStock),
            ReorderLevel = ReorderLevel,
            CategoryId = SelectedCategory.Id,
            SupplierId = SelectedSupplier?.Id,
            StationId = SelectedStation is { Id: > 0 } station ? station.Id : null,
            ModifierGroups = Groups.Where(g => g.IsChecked).Select(g => new ProductModifierGroup { ModifierGroupId = g.Group.Id }).ToList(),
        };
        var saved = await _products.SaveAsync(product, _session.User.Id);
        if (!_photoChanged) return;
        // The item is saved by now: should its photo fail, saving again changes that item instead of adding it twice.
        _id = saved.Id;
        SavedAny = true;
        OnPropertyChanged(nameof(IsNew));
        OnPropertyChanged(nameof(SaveAndNewText));
        await _photos.SetAsync(saved.Id, _newPhoto, _session.User.Id);
        _photoChanged = false;
    }

    [RelayCommand]
    private void Cancel() => Close(false);
}
