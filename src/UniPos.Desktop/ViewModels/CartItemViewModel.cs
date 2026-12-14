using UniPos.Core;
using UniPos.Core.Entities;
using UniPos.Core.Menu;
using UniPos.Core.Pricing;
using UniPos.Core.Localization;
using UniPos.Desktop.Converters;
using CommunityToolkit.Mvvm.ComponentModel;

namespace UniPos.Desktop.ViewModels;

public sealed partial class CartItemViewModel : ObservableObject
{
    /// <param name="options">The options picked, in the item's order (see <see cref="ModifierRules.Ordered"/>).</param>
    public CartItemViewModel(Product product, IReadOnlyList<Modifier> options, int quantity = 1)
    {
        ProductId = product.Id;
        ProductName = product.Name;
        OptionIds = options.Select(o => o.Id).ToList();
        Options = ModifierRules.Describe(options);
        Sku = product.Sku;
        UnitPrice = ShelfPrice = ModifierRules.Price(product, options);
        UnitCost = ModifierRules.Cost(product, options);
        TrackStock = product.TrackStock;
        StockOnHand = product.StockQuantity;
        Quantity = quantity;
        Course = UsualCourse = product.Category?.Course ?? Course.None;
    }

    /// <summary>An item already on an open order, at the price it was ordered at: its quantity only changes by taking it off.</summary>
    public CartItemViewModel(OrderLine line)
    {
        OrderLineId = line.Id;
        ProductId = line.ProductId;
        ProductName = line.ProductName;
        OptionIds = line.Modifiers.Select(m => m.ModifierId).OfType<int>().ToList();
        Options = line.Options;
        Sku = "";
        UnitPrice = line.UnitPrice;
        ShelfPrice = line.MenuPrice;
        UnitCost = line.UnitCost;
        Quantity = line.Quantity;
        Note = line.Note;
        DiscountType = line.DiscountType;
        DiscountValue = line.DiscountValue;
        BelowCostApprovedAt = line.BelowCostApprovedAt;
        Course = UsualCourse = line.Course;
        _sent = line;
    }

    private readonly OrderLine? _sent;

    /// <summary>The open order's line this shows; null for an item not sent yet.</summary>
    public int? OrderLineId { get; }

    /// <summary>Already on an open order: sent to the kitchen, or on hold there (<see cref="IsHeld"/>).</summary>
    public bool IsSent => OrderLineId is not null;

    /// <summary>On the open order but waiting for its course: the kitchen doesn't have it yet.</summary>
    public bool IsHeld => _sent is { IsHeld: true };
    public bool IsAtKitchen => IsSent && !IsHeld;

    // ---- Course ----

    private Course UsualCourse { get; }

    /// <summary>When it is served; starts as its category's.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CourseText), nameof(HasCourse))]
    public partial Course Course { get; set; }

    public string CourseText => Loc.EnumText(Course);
    public bool HasCourse => Course != Course.None;

    /// <summary>Send now (false) or hold (true) as the waiter chose; null: what its course suggests.</summary>
    [ObservableProperty]
    public partial bool? HoldChoice { get; set; }

    /// <summary>A new item that will wait for its course when the order is sent (worked out by the register).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HoldText))]
    public partial bool WillHold { get; set; }

    public string HoldText => Loc.T(WillHold ? "Orders.HeldItem" : "Orders.SendNow");

    /// <summary>Its price or discount was changed here since the order was saved.</summary>
    public bool IsEdited => _sent is { } line
        && (line.UnitPrice != UnitPrice || line.DiscountType != DiscountType || line.DiscountValue != DiscountValue);

    public int ProductId { get; }
    public string ProductName { get; }

    /// <summary>The options picked (modifier ids), sent with the sale.</summary>
    public IReadOnlyList<int> OptionIds { get; }

    /// <summary>"Large · Oat · No sugar", shown under the item; empty when none.</summary>
    public string Options { get; }
    public bool HasOptions => Options.Length > 0;
    public string Sku { get; }

    /// <summary>The same item with the same options and no note of its own: another one goes on this line.</summary>
    public bool IsSame(int productId, IReadOnlyCollection<int> optionIds) =>
        !IsSent && Course == UsualCourse && HoldChoice is null && ProductId == productId && Note is null && OptionIds.Count == optionIds.Count && OptionIds.All(optionIds.Contains);

    /// <summary>A note for the kitchen on this item ("well done"); printed on its ticket.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNote))]
    public partial string? Note { get; set; }

    public bool HasNote => !string.IsNullOrEmpty(Note);
    /// <summary>The price charged: the shelf price, or the one the cashier typed in the price box.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PriceText), nameof(PriceChanged))]
    public partial decimal UnitPrice { get; private set; }

    /// <summary>Shelf price when added; refreshed before payment in case it was changed meanwhile.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PriceChanged))]
    public partial decimal ShelfPrice { get; private set; }

    public decimal UnitCost { get; private set; }

    public bool PriceChanged => UnitPrice != ShelfPrice;

    /// <summary>Managers see what the item cost next to the "below cost" warning; cashiers only see the warning.</summary>
    public bool ShowCost { get; init; }

    /// <summary>What the price box shows; typing in it asks the register to change the price (<see cref="PriceTyped"/>).</summary>
    public string PriceText
    {
        get => UnitPrice.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        set
        {
            // Handled once the box has finished saving: the approval window that may open takes the focus, and the box
            // losing it would otherwise start a second save of the same price while this one is still running.
            void Handle()
            {
                PriceTyped?.Invoke(this, value);
                OnPropertyChanged(nameof(PriceText)); // shows the price that was kept, even when the typed one was refused
            }
            if (System.Windows.Application.Current?.Dispatcher is { } dispatcher) dispatcher.BeginInvoke(Handle);
            else Handle();
        }
    }

    public event EventHandler<string>? PriceTyped;

    public void SetPrice(decimal price) => UnitPrice = price;

    /// <summary>
    /// Takes the current shelf price and cost; true when the price charged changed with it. A price the cashier typed
    /// stays as it is.
    /// </summary>
    public bool Reprice(decimal shelfPrice, decimal cost)
    {
        UnitCost = cost;
        var typed = PriceChanged;
        var changed = !typed && shelfPrice != UnitPrice;
        ShelfPrice = shelfPrice;
        if (!typed) UnitPrice = shelfPrice;
        return changed;
    }

    /// <summary>The line brings in less than it cost (after its discounts, without tax).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BelowCostText))]
    public partial bool IsBelowCost { get; private set; }

    public string BelowCostText => ShowCost
        ? Loc.T("Register.BelowCostWithCost", CurrencyFormat.Format(UnitCost))
        : Loc.T("Register.BelowCost");

    /// <summary>What one sold for (after discounts, without tax) when a manager approved selling it below cost.</summary>
    public decimal? BelowCostApprovedAt { get; set; }

    /// <summary>What one brings in now, after its discounts and without tax.</summary>
    public decimal NetEach { get; private set; }

    public bool NeedsBelowCostApproval => IsBelowCost && !PriceRules.IsStillApproved(NetEach, BelowCostApprovedAt);

    /// <summary>Counted in stock (packaged goods); items made to order have no stock to check.</summary>
    public bool TrackStock { get; }
    public int StockOnHand { get; }

    [ObservableProperty]
    public partial int Quantity { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DiscountDisplay))]
    public partial DiscountType DiscountType { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DiscountDisplay))]
    public partial decimal DiscountValue { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DiscountDisplay))]
    public partial decimal Discount { get; private set; }

    [ObservableProperty]
    public partial decimal Total { get; private set; }

    public string DiscountDisplay => Discount == 0
        ? ""
        : DiscountType == DiscountType.Percent
            ? $"-{CurrencyFormat.Format(Discount)} ({DiscountValue:0.##}%)"
            : $"-{CurrencyFormat.Format(Discount)}";

    public CartLineInput ToInput() => new(UnitPrice, Quantity, DiscountType, DiscountValue);

    public void Apply(CartLineResult result)
    {
        Discount = result.Discount;
        Total = result.Total;
        NetEach = PriceRules.NetEach(result, Quantity);
        IsBelowCost = PriceRules.IsBelowCost(result, Quantity, UnitCost);
    }
}
