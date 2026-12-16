using UniPos.Core;
using UniPos.Core.Entities;
using UniPos.Core.Localization;
using UniPos.Core.Menu;
using UniPos.Core.Pricing;
using UniPos.Data.Services;
using UniPos.Desktop.Infrastructure;
using UniPos.Desktop.ViewModels.Dialogs;

namespace UniPos.Desktop.ViewModels;

/// <summary>The register's menu at this moment: prices by order type and time of day, what is served now, combos, and the age check.</summary>
public sealed partial class SalesViewModel
{
    // ---- Prices -----------------------------------------------------------------------------------

    /// <summary>Happy hours and time menus, as last read.</summary>
    private IReadOnlyList<TimeRule> _rules = [];

    /// <summary>
    /// The moment the prices shown are for. Sent with the sale, so a happy hour ending between the total and the payment
    /// doesn't change what the customer was told.
    /// </summary>
    private DateTime _pricedAt = DateTime.Now;

    /// <summary>The payment window is open: the total the customer is paying stays as it is.</summary>
    private bool _paying;

    private MenuPricing Pricing => new(Session.Features, _rules, IsOnline ? OrderType.Delivery : RegisterOrderType, _pricedAt, _settings.Current.PriceUnit);

    /// <summary>Reads the happy hours again, so a change made at another till counts here too. Keeps the old ones when offline.</summary>
    private async Task RefreshRulesAsync()
    {
        if (!Session.Features.HappyHour) return;
        try
        {
            _rules = await _timeRules.GetActiveAsync();
        }
        catch
        {
            // Offline for a moment: the next minute tries again, and checkout reads them itself.
        }
    }

    /// <summary>Run every minute: a happy hour that starts or ends changes the menu and what is in the cart (not what was sent).</summary>
    public async Task RefreshPricesAsync()
    {
        await RefreshRulesAsync();
        if (_paying || IsBusy) return;
        if (RepriceCart() > 0) Dialogs.Toast(Loc.T("TimeRules.CartRepriced"), ToastKind.Info);
        RepriceTiles();
    }

    /// <summary>Gives the items not sent yet the menu's prices now; returns how many changed. Typed prices stay.</summary>
    private int RepriceCart()
    {
        _pricedAt = DateTime.Now;
        var pricing = Pricing;
        var changed = Items.Where(i => !i.IsSent).ToList().Count(i => i.Reprice(pricing));
        if (changed > 0) Recalculate();
        return changed;
    }

    private void RepriceTiles()
    {
        var pricing = Pricing;
        var rows = BrowseProducts.Select(r => new ProductRow(r.Product, pricing)).ToList();
        // Only when something looks different: replacing the tiles puts the list back at its top.
        if (!rows.Select(r => (r.PriceText, r.NotServed)).SequenceEqual(BrowseProducts.Select(r => (r.PriceText, r.NotServed)))) BrowseProducts = rows;
    }

    /// <summary>Takeaway, delivery or a feature changed: every price may be another.</summary>
    private void OnPricingChanged()
    {
        RepriceCart();
        RepriceTiles();
        Recalculate(); // the service charge follows too
    }

    /// <summary>Items as rows of the menu, without combos where they are switched off.</summary>
    private List<ProductRow> ToRows(IEnumerable<Product> products)
    {
        var pricing = Pricing;
        return products.Where(p => !p.IsCombo || Session.Features.Combos).Select(p => new ProductRow(p, pricing)).ToList();
    }

    // ---- Choosing options and combos ----------------------------------------------------------------

    /// <summary>Asks what an item needs (its options, or the items of a combo); false when the cashier cancelled.</summary>
    private bool AskOptions(Product product, out IReadOnlyList<Modifier> options, out IReadOnlyList<PickedPart> parts)
    {
        options = [];
        parts = [];
        if (product.IsCombo)
        {
            var combo = new ComboPickerViewModel(Dialogs, product, Pricing);
            if (!Dialogs.ShowDialog(combo)) return false;
            parts = combo.Picked;
        }
        else if (ModifierRules.ActiveGroups(product).Any())
        {
            var picker = new ModifierPickerViewModel(Dialogs, product, Pricing);
            if (!Dialogs.ShowDialog(picker)) return false;
            options = picker.Picked;
        }
        return true;
    }

    /// <summary>Why an item can't be ordered now, or null.</summary>
    private string? WhyNotNow(Product product)
    {
        if (product.SoldOut) return Loc.T("Err.ItemSoldOut", product.Name);
        if (product.IsCombo && !Session.Features.Combos) return Loc.T("Err.CombosOff");
        return Pricing.NotServed(product) is { } hours ? Loc.T("Err.NotServedNow", product.Name, hours) : null;
    }

    /// <summary>The cart item with the menu as it is now; false when it can't be ordered like this any more.</summary>
    private bool UpdateItem(CartItemViewModel item, Product? product)
    {
        if (product is not { IsActive: true } || product.IsCombo != item.IsCombo || WhyNotNow(product) is not null) return false;
        if (item.IsCombo)
        {
            if (ComboRules.Problem(product, item.ComboPicks) is not null) return false;
            var parts = ComboRules.Resolve(product, item.ComboPicks);
            if (parts.Any(p => Pricing.NotServed(p.Product) is not null)) return false;
            item.Update(product, [], parts);
            return true;
        }
        if (ModifierRules.Problem(product, item.OptionIds) is not null) return false;
        item.Update(product, ModifierRules.Ordered(product, item.OptionIds), []);
        return true;
    }

    // ---- Age check ----------------------------------------------------------------------------------

    /// <summary>The cashier confirmed the customer's age for what is on the register.</summary>
    private bool _ageChecked;

    /// <summary>Asks once per order, the first time something for adults is added; false when the customer isn't old enough.</summary>
    private bool EnsureAge(bool restricted) =>
        !restricted || !Session.Features.AgeCheck || _ageChecked || ActiveOrder?.AgeCheckedAt is not null || AskAge();

    private bool EnsureAgeForCart() => EnsureAge(Items.Any(i => !i.IsSent && i.IsAgeRestricted));

    private bool AskAge()
    {
        _ageChecked = Dialogs.Choose(Loc.T("Age.Question", _settings.Current.MinimumAge), Loc.T("Age.Title"), Loc.T("Age.Yes"), Loc.T("Age.No"));
        return _ageChecked;
    }
}
