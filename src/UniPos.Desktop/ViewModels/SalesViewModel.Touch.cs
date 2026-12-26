using System.Globalization;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UniPos.Core.Entities;
using UniPos.Core.Localization;
using UniPos.Core.Menu;
using UniPos.Desktop.Converters;
using UniPos.Desktop.Infrastructure;

namespace UniPos.Desktop.ViewModels;

/// <summary>An item card on the touch register: its photo or its category's colour, its price, and how many are in the order.</summary>
public sealed partial class ProductCard(ProductRow row) : ObservableObject
{
    [ObservableProperty]
    public partial ProductRow Row { get; set; } = row;

    public int ProductId => Row.Product.Id;

    /// <summary>The colour of its category, for an item without a photo.</summary>
    public SolidColorBrush Color { get; } = CategoryBrush.For(row.Product.CategoryId, row.Product.Category);

    public SolidColorBrush TextColor { get; } = CategoryBrush.TextFor(row.Product.CategoryId, row.Product.Category);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPhoto))]
    public partial Brush? Photo { get; set; }

    public bool HasPhoto => Photo is not null;

    /// <summary>How many are in the order now (the number on the card).</summary>
    [ObservableProperty]
    public partial int InOrder { get; set; }

    /// <summary>Why it can't be ordered now, written on the card; null when it can. Tapping it still says so in full.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUnavailable))]
    public partial string? Unavailable { get; set; }

    public bool IsUnavailable => Unavailable is not null;
}

/// <summary>The touch register (item cards and an order made for fingers), on top of the same sale as the keyboard one.</summary>
public sealed partial class SalesViewModel
{
    private readonly ProductPhotos _photos;

    // ---- Item cards ---------------------------------------------------------------------------------

    /// <summary>The items of the category shown, as cards.</summary>
    [ObservableProperty]
    public partial List<ProductCard> Cards { get; private set; } = [];

    /// <summary>What the search found, as cards.</summary>
    [ObservableProperty]
    public partial List<ProductCard> ResultCards { get; private set; } = [];

    /// <summary>The category has more items than are shown: the rest is found in its own category or by searching.</summary>
    [ObservableProperty]
    public partial bool IsMenuCut { get; private set; }

    partial void OnBrowseProductsChanged(List<ProductRow> value) => Cards = ToCards(value, Cards);

    partial void OnSearchResultsChanged(List<ProductRow> value) => ResultCards = ToCards(value, ResultCards);

    private List<ProductCard> ToCards(List<ProductRow> rows, List<ProductCard> shown)
    {
        // The same items with new prices or stock keep their cards, so the list stays where it was scrolled to.
        var same = shown.Count == rows.Count && shown.Zip(rows).All(x => x.First.ProductId == x.Second.Product.Id
            && x.First.Row.Product.CategoryId == x.Second.Product.CategoryId && x.First.Row.Product.Category?.Color == x.Second.Product.Category?.Color);
        var cards = same ? shown : rows.Select(r => new ProductCard(r)).ToList();
        for (var i = 0; i < cards.Count; i++)
        {
            cards[i].Row = rows[i];
            cards[i].Unavailable = WhyNotShort(rows[i]);
            cards[i].Photo = PhotoOf(cards[i]);
        }
        CountCards(cards);
        if (rows.Count > 0 && LocalPreferences.Current.TouchRegister) _ = LoadPhotosAsync(cards);
        return cards;
    }

    /// <summary>The photo cut to the card's shape; the same brush as before when the photo is the same.</summary>
    private Brush? PhotoOf(ProductCard card)
    {
        if (_photos.For(card.ProductId) is not { } photo) return null;
        if (card.Photo is ImageBrush { ImageSource: { } shown } same && ReferenceEquals(shown, photo)) return same;
        var brush = new ImageBrush(photo) { Stretch = Stretch.UniformToFill };
        brush.Freeze();
        return brush;
    }

    private string? WhyNotShort(ProductRow row) =>
        row.Product.SoldOut ? Loc.T("Menu.SoldOut")
        : row.NotServed is { } hours ? hours
        : row.Stock is <= 0 && !_settings.Current.AllowNegativeStock ? Loc.T("Touch.OutOfStock")
        : null;

    private async Task LoadPhotosAsync(List<ProductCard> cards)
    {
        try
        {
            await _photos.RefreshAsync(cards.Select(c => c.ProductId).ToList(), () =>
            {
                foreach (var card in cards) card.Photo = PhotoOf(card);
            });
        }
        catch
        {
            // Offline for a moment: the cards show their colours, and the photos are asked for again with the next refresh.
        }
    }

    /// <summary>The numbers on the cards, after anything in the order changed.</summary>
    private void UpdateCards()
    {
        CountCards(Cards);
        CountCards(ResultCards);
        OnPropertyChanged(nameof(ShowSubtotal));
    }

    private void CountCards(List<ProductCard> cards)
    {
        var counts = Items.GroupBy(i => i.ProductId).ToDictionary(g => g.Key, g => g.Sum(i => i.Quantity));
        foreach (var card in cards) card.InOrder = counts.GetValueOrDefault(card.ProductId);
    }

    [RelayCommand]
    private void PickCategory(Category? category)
    {
        if (category is null) return;
        if (IsSearchOpen || SearchText.Length > 0)
        {
            SearchText = "";
            CloseSearch();
        }
        BrowseCategory = category;
    }

    // ---- The order ----------------------------------------------------------------------------------

    /// <summary>The customer has a line of their own: one is chosen, or the line with the name to call isn't shown.</summary>
    public bool ShowCustomerRow => HasCustomer || !ShowOrderDetails;

    /// <summary>The subtotal says something the total doesn't: there is a discount, tax, service or a delivery fee.</summary>
    public bool ShowSubtotal => Totals.Subtotal != GrandTotal;

    partial void OnSelectedItemChanged(CartItemViewModel? oldValue, CartItemViewModel? newValue)
    {
        if (oldValue is not null) oldValue.IsOpen = false;
    }

    /// <summary>A line was tapped: shows what can be done with it under it, or hides that again.</summary>
    [RelayCommand]
    private void ToggleLine(CartItemViewModel? item)
    {
        if (item is null) return;
        var open = !item.IsOpen;
        SelectedItem = item;
        item.IsOpen = open;
    }

    /// <summary>Asks for the selected line's price; the same checks follow as for one typed in its price box.</summary>
    [RelayCommand]
    private void ChangePrice()
    {
        if (IsBusy || SelectedItem is not { } item) return;
        var now = decimal.TryParse(item.PriceText, NumberStyles.Number, CultureInfo.CurrentCulture, out var price) ? price : (decimal?)null;
        if (Dialogs.PromptDecimal(Loc.T("Common.Price"), Loc.T("Touch.PriceFor", item.ProductName), now) is { } typed && typed != now)
            OnPriceTyped(item, typed.ToString(CultureInfo.CurrentCulture));
    }

    /// <summary>What is used less, over the order: resume, clear, drawer, online order and the sale's note.</summary>
    [ObservableProperty]
    public partial bool IsMoreOpen { get; set; }

    [RelayCommand]
    private void ToggleMore()
    {
        IsMoreOpen = !IsMoreOpen;
        FocusSearchRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>One of the buttons under More: closes it, then does what the button says.</summary>
    [RelayCommand]
    private void RunMore(IRelayCommand? command)
    {
        IsMoreOpen = false;
        if (command?.CanExecute(null) == true) command.Execute(null);
    }
}
