using System.Collections.ObjectModel;
using System.Globalization;
using UniPos.Core;
using UniPos.Core.Entities;
using UniPos.Core.Pricing;
using UniPos.Data.Services;
using UniPos.Desktop.Converters;
using UniPos.Desktop.Infrastructure;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UniPos.Core.Localization;

namespace UniPos.Desktop.ViewModels.Dialogs;

public sealed partial class DiscountViewModel(IDialogService dialogs, string title, decimal baseAmount, DiscountType type, decimal value)
    : DialogViewModelBase(dialogs)
{
    public override string Title { get; } = title;
    public decimal BaseAmount { get; } = baseAmount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Preview))]
    public partial DiscountType DiscountType { get; set; } = type == DiscountType.None ? DiscountType.Percent : type;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Preview))]
    public partial string ValueText { get; set; } =
        value == 0 ? "" : type == DiscountType.Amount ? CurrencyFormat.Typed.Text(value) : value.ToString("0.##");

    /// <summary>"Fixed amount", with the currency to type it in where that is pounds.</summary>
    public string FixedLabel { get; } = Loc.T("Discount.Fixed") + CurrencyFormat.PriceSuffix;

    public decimal Value { get; private set; }

    public string Preview => TryParse(out var v)
        ? Loc.T("Discount.Preview", CurrencyFormat.Shown.Format(CartCalculator.ResolveDiscount(BaseAmount, DiscountType, v, CurrencyFormat.Typed.Unit)), CurrencyFormat.Shown.Format(BaseAmount))
        : "";

    public decimal[] QuickPercents { get; } = [5, 10, 15, 20, 25, 50];

    [RelayCommand]
    private void QuickPercent(decimal percent)
    {
        DiscountType = DiscountType.Percent;
        ValueText = percent.ToString("0.##");
    }

    [RelayCommand]
    private void Apply()
    {
        if (!TryParse(out var v) || v < 0 || (DiscountType == DiscountType.Percent && v > 100))
        {
            Dialogs.Warning(Loc.T("Discount.Invalid"));
            return;
        }
        Value = v;
        if (v == 0) DiscountType = DiscountType.None;
        Close(true);
    }

    [RelayCommand]
    private void Remove()
    {
        DiscountType = DiscountType.None;
        Value = 0;
        Close(true);
    }

    [RelayCommand]
    private void Cancel() => Close(false);

    private bool TryParse(out decimal v) =>
        DiscountType == DiscountType.Amount ? CurrencyFormat.Typed.TryParse(ValueText, out v) :
        decimal.TryParse(ValueText, NumberStyles.Number, CultureInfo.CurrentCulture, out v) ||
        decimal.TryParse(ValueText, NumberStyles.Number, CultureInfo.InvariantCulture, out v);
}

/// <param name="canTip">Tips are switched on: one can be added to a card payment.</param>
/// <param name="typed">How a tip is typed; dollars when not given.</param>
public sealed partial class TenderViewModel(PaymentMethod method, decimal amount, string? reference, bool canTip = false, TypedMoney? typed = null) : ObservableObject
{
    private readonly TypedMoney _typed = typed ?? new TypedMoney(MoneyUnit.Cents, CurrencyFormat.Symbol);

    public string TipMark => _typed.IsLbp ? Loc.T("Currency.Lbp") : _typed.Symbol;

    public PaymentMethod Method { get; } = method;
    public decimal Amount { get; } = amount;
    public string AmountShown => _typed.Format(Amount);

    /// <summary>Card / wallet slip number or the delivery invoice; it can still be typed or corrected in the list until the sale is done.</summary>
    [ObservableProperty]
    public partial string? Reference { get; set; } = reference;

    public bool TakesReference => Takes(Method);

    public bool TakesTip { get; } = canTip && method == PaymentMethod.Card;

    /// <summary>Added to what the card is charged; it isn't part of the sale.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Tip), nameof(ChargeText))]
    public partial string TipText { get; set; } = "";

    /// <summary>The tip typed; null when it isn't an amount.</summary>
    public decimal? Tip =>
        !TakesTip || string.IsNullOrWhiteSpace(TipText) ? 0
        : _typed.TryParse(TipText, out var tip) && tip >= 0 ? tip
        : null;

    /// <summary>"Charge the card $23.00": what to key into the card machine, once there is a tip.</summary>
    public string ChargeText => Tip is > 0 and var tip ? Loc.T("Payment.ChargeCard", _typed.Format(Amount + tip)) : "";

    public static bool Takes(PaymentMethod method) => method is PaymentMethod.Card or PaymentMethod.MobileWallet or PaymentMethod.Delivery;
}

public sealed record QuickCash(string Label, decimal Amount);

/// <summary>
/// Tender screen. Cash is typed straight into a dollar box and a pound box (customers often pay with both);
/// card, wallet, store credit and points are added as separate tenders. Change can go back in dollars, pounds or both.
/// </summary>
public sealed partial class PaymentViewModel : DialogViewModelBase
{
    private readonly StoreSettings _settings;
    private CashSettlement _cash = new();
    private readonly bool _allowTips, _canSplit;
    private readonly decimal _usedCredit, _usedPoints;

    /// <param name="allowTips">Tips are switched on at this till.</param>
    /// <param name="canSplit">Offers to split the bill evenly (<see cref="SplitInto"/>).</param>
    /// <param name="partText">"Part 2 of 3", while a bill split evenly is paid; null otherwise.</param>
    /// <param name="usedCredit">Store credit and points (in dollars) already used on the other parts.</param>
    public PaymentViewModel(
        IDialogService dialogs, decimal total, Customer? customer, StoreSettings settings, bool allowDelivery = false, bool allowTips = false,
        bool canSplit = false, string? partText = null, decimal usedCredit = 0, decimal usedPoints = 0) : base(dialogs)
    {
        _allowTips = allowTips;
        _canSplit = canSplit;
        _usedCredit = usedCredit;
        _usedPoints = usedPoints;
        PartText = partText;
        AllowDelivery = allowDelivery;
        Total = total;
        Customer = customer;
        _settings = settings;
        Rate = settings.ActiveLbpRate;
        Shown = SaleMoney.For(settings);
        Typed = TypedMoney.For(settings);
        Rounding = Math.Max(1, settings.LbpRounding);
        ChangeIn = LbpEnabled ? ChangeCurrency.Mixed : ChangeCurrency.Usd;
        Tenders.CollectionChanged += (_, _) => OnTendersChanged();
        OnTendersChanged();
    }

    public override string Title => Loc.T("Payment.Title");
    public decimal Total { get; }

    /// <summary>Online orders can be paid through the delivery company, which pays the store later.</summary>
    public bool AllowDelivery { get; }
    public Customer? Customer { get; }

    /// <summary>LBP per dollar shown to the customer; sent with the sale so a rate change in between is caught.</summary>
    public decimal Rate { get; }
    public int Rounding { get; }
    public bool LbpEnabled => Rate > 0;
    public decimal TotalLbp => Lbp.ToPay(Total, Rate, Rounding);
    public string RateText => LbpEnabled ? Loc.T("Rate.Short", Rate.ToString("N0")) : "";

    /// <summary>The currency amounts are shown in, and the one typed for a card payment or tip, as the settings were when it opened.</summary>
    public SaleMoney Shown { get; }
    public TypedMoney Typed { get; }

    /// <summary>The total in the currency the store shows, and in the other one under it (null without pounds).</summary>
    public string TotalText => Shown.Total(Total);
    public string? OtherTotalText => Shown.OtherTotal(Total);
    public string CashDueText => Shown.Total(CashDue);
    public string? OtherCashDueText => Shown.OtherTotal(CashDue);
    public string NonCashPaidText => Shown.Format(NonCashPaid);
    public string CreditText => Loc.T("Payment.UseCredit", Shown.Format(StoreCreditAvailable));

    /// <summary>"CARD, WALLET AND CREDIT (IN DOLLARS)", or in pounds.</summary>
    public string OtherCaption => Loc.T(Typed.IsLbp ? "Payment.OtherCaptionLbp" : "Payment.OtherCaption");

    /// <summary>Card, wallet, store credit and points.</summary>
    public ObservableCollection<TenderViewModel> Tenders { get; } = [];
    public decimal NonCashPaid => Tenders.Sum(t => t.Amount);
    public decimal CashDue => Typed.Unit.Round(Math.Max(0, Total - NonCashPaid));
    public decimal CashDueLbp => Lbp.ToPay(CashDue, Rate, Rounding);

    // ---- A bill split evenly ---------------------------------------------------------------

    public string? PartText { get; }

    /// <summary>Until something is paid on it: then it is this one payment.</summary>
    public bool ShowSplit => _canSplit && Tenders.Count == 0;

    /// <summary>The cashier asked to split the bill between this many people: the window closes and each part is paid on its own.</summary>
    public int? SplitInto { get; private set; }

    [RelayCommand]
    private void SplitEvenly(int people)
    {
        if (people == 0) // "Other…"
        {
            if (Dialogs.PromptInt(Loc.T("Orders.Split"), Loc.T("Payment.SplitPrompt")) is not { } typed) return;
            people = typed;
        }
        if (people is < 2 or > 50 || Total < people * 0.01m)
        {
            Dialogs.Warning(Loc.T("Payment.SplitRange"));
            return;
        }
        SplitInto = people;
        Close(false);
    }

    /// <summary>What was paid here, as one part of the sale (all of it when the bill isn't split).</summary>
    public PaymentPart ToPart() => new(Total, Payments)
    {
        ChangeIn = EffectiveChangeIn, GiveChangeUsd = GiveChangeUsd, GiveChangeLbp = GiveChangeLbp,
    };

    public decimal CreditUsed => Used(PaymentMethod.StoreCredit);
    public decimal PointsUsed => Used(PaymentMethod.LoyaltyPoints);

    // ---- Cash ------------------------------------------------------------------------------

    [ObservableProperty]
    public partial string UsdText { get; set; } = "";

    [ObservableProperty]
    public partial string LbpText { get; set; } = "";

    [ObservableProperty]
    public partial ChangeCurrency ChangeIn { get; set; }

    public decimal TenderedUsd => ParseOrZero(UsdText);
    public decimal TenderedLbp => Math.Round(ParseOrZero(LbpText), 0, MidpointRounding.AwayFromZero);

    /// <summary>What the pounds typed are worth in dollars, under the LBP box.</summary>
    public string LbpWorth => LbpEnabled && TenderedLbp > 0 ? "≈ " + CurrencyFormat.Format(Money.Round(TenderedLbp / Rate)) : "";

    public bool IsFullyPaid => _cash.IsCovered;
    public decimal RemainingUsd => _cash.ShortUsd;
    public decimal RemainingLbp => _cash.ShortLbp;
    public bool HasRemaining => !_cash.IsCovered;
    public decimal ChangeUsd => _cash.ChangeUsd;
    public decimal ChangeLbp => _cash.ChangeLbp;
    public bool HasChange => _cash.IsCovered && (ChangeUsd > 0 || ChangeLbp > 0);

    /// <summary>
    /// Change currency to send with the sale. When no pounds change hands it is plain dollars (same result), so a rate
    /// change on another till doesn't stop a dollar-only sale.
    /// </summary>
    public ChangeCurrency EffectiveChangeIn => LbpEnabled && (TenderedLbp > 0 || ChangeLbp > 0) ? ChangeIn : ChangeCurrency.Usd;

    /// <summary>"$28.00 + 44,000 LBP", or just one of them.</summary>
    public string ChangeText => FormatPair(ChangeUsd, ChangeLbp);
    public string RemainingText => LbpEnabled
        ? Shown.InLbp
            ? Loc.T("Payment.RemainingPair", CurrencyFormat.Lbp(RemainingLbp), CurrencyFormat.Format(RemainingUsd))
            : Loc.T("Payment.RemainingPair", CurrencyFormat.Format(RemainingUsd), CurrencyFormat.Lbp(RemainingLbp))
        : CurrencyFormat.Format(RemainingUsd);

    [ObservableProperty]
    public partial List<QuickCash> QuickUsd { get; set; } = [];

    [ObservableProperty]
    public partial List<QuickCash> QuickLbp { get; set; } = [];

    partial void OnUsdTextChanged(string value) => RefreshCash();
    partial void OnLbpTextChanged(string value) => RefreshCash();
    partial void OnChangeInChanged(ChangeCurrency value) => RefreshCash();

    // ---- Cashier's own split of the change ("I only have $20") -----------------------------
    // Typing dollars to give back works out the rest in pounds, and the other way round. Empty: change follows "Change in".

    private enum SplitSide { None, Usd, Lbp }
    private SplitSide _split;
    private bool _fillingSplit;

    [ObservableProperty]
    public partial string GiveUsdText { get; set; } = "";

    [ObservableProperty]
    public partial string GiveLbpText { get; set; } = "";

    /// <summary>Why the split typed can't be used (more than the change, cents...); empty when fine.</summary>
    [ObservableProperty]
    public partial string SplitError { get; set; } = "";

    /// <summary>Dollars the cashier chose to give back, sent with the sale (null when not splitting).</summary>
    public decimal? GiveChangeUsd => LbpEnabled && _split == SplitSide.Usd ? ParseOrZero(GiveUsdText) : null;

    /// <summary>Pounds the cashier chose to give back, sent with the sale (null when not splitting).</summary>
    public decimal? GiveChangeLbp => LbpEnabled && _split == SplitSide.Lbp ? Math.Round(ParseOrZero(GiveLbpText), 0, MidpointRounding.AwayFromZero) : null;

    /// <summary>Greyed hints in the split boxes: the change as it would be given without a split.</summary>
    public string GiveUsdHint => ChangeUsd.ToString("0", CultureInfo.CurrentCulture);
    public string GiveLbpHint => ChangeLbp.ToString("N0", CultureInfo.CurrentCulture);

    partial void OnGiveUsdTextChanged(string value) => OnSplitTyped(SplitSide.Usd, value);
    partial void OnGiveLbpTextChanged(string value) => OnSplitTyped(SplitSide.Lbp, value);

    private void OnSplitTyped(SplitSide side, string value)
    {
        if (_fillingSplit) return;
        if (!string.IsNullOrWhiteSpace(value)) _split = side;
        else if (_split == side)
        {
            _split = SplitSide.None;
            FillSplit("", ""); // the other box only showed the worked-out amount
        }
        RefreshCash();
    }

    /// <summary>Shows the worked-out side of the split (or clears both boxes) without counting as typing.</summary>
    private void FillSplit(string usd, string lbp)
    {
        _fillingSplit = true;
        try
        {
            GiveUsdText = usd;
            GiveLbpText = lbp;
        }
        finally
        {
            _fillingSplit = false;
        }
    }

    [RelayCommand]
    private void SetUsd(QuickCash option) => UsdText = option.Amount.ToString("0.##", CultureInfo.CurrentCulture);

    [RelayCommand]
    private void SetLbp(QuickCash option) => LbpText = option.Amount.ToString("#,0", CultureInfo.CurrentCulture);

    [RelayCommand]
    private void ClearCash()
    {
        _split = SplitSide.None;
        FillSplit("", "");
        UsdText = "";
        LbpText = "";
    }

    // ---- Card, wallet, credit, points ------------------------------------------------------

    public decimal StoreCreditAvailable => Math.Max(0, (Customer?.StoreCredit ?? 0) - _usedCredit);
    public decimal LoyaltyValueAvailable => Customer is null ? 0
        : Math.Max(0, Money.Round(Math.Floor(Customer.LoyaltyPoints * _settings.LoyaltyPointValue * 100) / 100) - _usedPoints);
    public bool CanUseStoreCredit => StoreCreditAvailable > 0;
    public bool CanUseLoyalty => LoyaltyValueAvailable > 0 && _settings.LoyaltyPointValue > 0;
    public string LoyaltyInfo => Customer is null ? "" : Loc.T("Payment.LoyaltyInfo", Customer.LoyaltyPoints, Shown.Format(LoyaltyValueAvailable));

    /// <summary>Amount for the next card / wallet tender, in the currency the store types prices in.</summary>
    [ObservableProperty]
    public partial string AmountText { get; set; } = "";

    [ObservableProperty]
    public partial string? Reference { get; set; }

    public IReadOnlyList<PaymentInput> Payments
    {
        get
        {
            var list = Tenders.Select(t => new PaymentInput(t.Method, t.Amount, Clean(t.Reference), t.Tip ?? 0)).ToList();
            if (TenderedUsd > 0) list.Add(new PaymentInput(PaymentMethod.Cash, Money.Round(TenderedUsd)));
            if (TenderedLbp > 0) list.Add(new PaymentInput(PaymentMethod.CashLbp, TenderedLbp));
            return list;
        }
    }

    [RelayCommand]
    private void AddTender(PaymentMethod method)
    {
        if (!TryParseAmount(out var amount) || amount <= 0)
        {
            Dialogs.Warning(Loc.T("Payment.EnterAmount"));
            return;
        }
        if (CashDue == 0)
        {
            Dialogs.Warning(Loc.T("Payment.AlreadyPaid"));
            return;
        }
        if (amount > CashDue)
        {
            Dialogs.Warning(Loc.T("Payment.CantExceed", Loc.EnumText(method), Shown.Format(CashDue)));
            return;
        }
        if (method == PaymentMethod.StoreCredit && !Typed.Unit.Covers(StoreCreditAvailable - Used(PaymentMethod.StoreCredit), amount))
        {
            Dialogs.Warning(Loc.T("Payment.CreditAvailable", Shown.Format(StoreCreditAvailable)));
            return;
        }
        if (method == PaymentMethod.LoyaltyPoints && !Typed.Unit.Covers(LoyaltyValueAvailable - Used(PaymentMethod.LoyaltyPoints), amount))
        {
            Dialogs.Warning(Loc.T("Payment.PointsWorth", Shown.Format(LoyaltyValueAvailable)));
            return;
        }

        if (method == PaymentMethod.Delivery && !AllowDelivery) return;
        var takesReference = TenderViewModel.Takes(method);
        Tenders.Add(new TenderViewModel(method, amount, takesReference ? Clean(Reference) : null, _allowTips, Typed));
        if (takesReference) Reference = null;
    }

    [RelayCommand]
    private void UseFullStoreCredit()
    {
        AmountText = Typed.Text(Math.Min(StoreCreditAvailable - Used(PaymentMethod.StoreCredit), CashDue));
        AddTender(PaymentMethod.StoreCredit);
    }

    [RelayCommand]
    private void UseFullLoyalty()
    {
        AmountText = Typed.Text(Math.Min(LoyaltyValueAvailable - Used(PaymentMethod.LoyaltyPoints), CashDue));
        AddTender(PaymentMethod.LoyaltyPoints);
    }

    [RelayCommand]
    private void RemoveTender(TenderViewModel tender) => Tenders.Remove(tender);

    [RelayCommand]
    private void Complete()
    {
        if (!IsFullyPaid)
        {
            Dialogs.Warning(Loc.T("Payment.StillToPay", RemainingText));
            return;
        }
        if (SplitError.Length > 0)
        {
            Dialogs.Warning(SplitError);
            return;
        }
        // A reference typed after pressing Card (or Wallet / Delivery) belongs to that payment, not to a next one.
        if (Clean(Reference) is { } pending && Tenders.LastOrDefault(t => t.TakesReference && Clean(t.Reference) is null) is { } open)
        {
            open.Reference = pending;
            Reference = null;
        }
        foreach (var tender in Tenders)
        {
            if (tender.Tip is not { } tip)
            {
                Dialogs.Warning(Loc.T("Prompt.InvalidNumber"));
                return;
            }
            // A slip of the finger (50 for 5.0) is caught before the card is charged.
            if (tip > tender.Amount / 2
                && !Dialogs.Confirm(Loc.T("Payment.TipHigh", Typed.Format(tip), Typed.Format(tender.Amount))))
                return;
        }
        if (CashDue == 0 && (TenderedUsd > 0 || TenderedLbp > 0))
        {
            // Card, wallet or delivery already cover everything: this cash would all be "change" and is refused.
            Dialogs.Warning(Loc.T("Err.CashNotNeeded"));
            ClearCash();
            return;
        }
        Close(true);
    }

    [RelayCommand]
    private void Cancel() => Close(false);

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private decimal Used(PaymentMethod method) => Tenders.Where(t => t.Method == method).Sum(t => t.Amount);

    private void OnTendersChanged()
    {
        OnPropertyChanged(nameof(NonCashPaid));
        OnPropertyChanged(nameof(ShowSplit));
        OnPropertyChanged(nameof(CashDue));
        OnPropertyChanged(nameof(CashDueLbp));
        OnPropertyChanged(nameof(CashDueText));
        OnPropertyChanged(nameof(OtherCashDueText));
        OnPropertyChanged(nameof(NonCashPaidText));
        AmountText = Typed.Text(CashDue);
        // Card, wallet or delivery now cover everything: cash typed earlier is not being taken, so it must not
        // turn into "change" on the receipt and in the drawer count.
        if (CashDue == 0 && (UsdText.Length > 0 || LbpText.Length > 0)) ClearCash();
        RefreshCash();
    }

    private void RefreshCash()
    {
        var tender = new CashTender(TenderedUsd, LbpEnabled ? TenderedLbp : 0, LbpEnabled ? ChangeIn : ChangeCurrency.Usd);
        try
        {
            _cash = CashSettlement.Calculate(CashDue, tender, Rate, Rounding);
        }
        catch (BusinessRuleException)
        {
            _cash = new CashSettlement { ShortUsd = CashDue };
        }
        var plain = _cash;

        // No change to split any more: forget the split typed earlier.
        if (_split != SplitSide.None && !(LbpEnabled && HasChange))
        {
            _split = SplitSide.None;
            FillSplit("", "");
        }
        SplitError = "";
        if (_split != SplitSide.None)
        {
            try
            {
                _cash = CashSettlement.Calculate(CashDue, tender with { GiveUsd = GiveChangeUsd, GiveLbp = GiveChangeLbp }, Rate, Rounding);
                if (_split == SplitSide.Usd) FillSplit(GiveUsdText, _cash.ChangeLbp.ToString("N0", CultureInfo.CurrentCulture));
                else FillSplit(_cash.ChangeUsd.ToString("0", CultureInfo.CurrentCulture), GiveLbpText);
            }
            catch (BusinessRuleException ex)
            {
                SplitError = ex.Message;
                _cash = plain;
                if (_split == SplitSide.Usd) FillSplit(GiveUsdText, "");
                else FillSplit("", GiveLbpText);
            }
        }
        OnPropertyChanged(nameof(GiveUsdHint));
        OnPropertyChanged(nameof(GiveLbpHint));

        foreach (var name in new[]
                 {
                     nameof(TenderedUsd), nameof(TenderedLbp), nameof(LbpWorth), nameof(IsFullyPaid), nameof(RemainingUsd),
                     nameof(RemainingLbp), nameof(HasRemaining), nameof(ChangeUsd), nameof(ChangeLbp), nameof(HasChange),
                     nameof(ChangeText), nameof(RemainingText),
                 })
            OnPropertyChanged(name);

        BuildQuickButtons();
    }

    private void BuildQuickButtons()
    {
        // Dollars still needed after the pounds typed so far, and the other way round.
        // What is due in pounds may stand for part of a cent: the cents on the screen pay it.
        var usdNeeded = TenderedLbp == 0 ? Money.Round(CashDue) : LbpEnabled ? Math.Max(0, Math.Ceiling((CashDue - TenderedLbp / Rate) * 100m) / 100m) : CashDue;
        var lbpNeeded = Lbp.ToPay(CashDue - TenderedUsd, Rate, Rounding);

        var usd = new List<QuickCash>();
        if (usdNeeded > 0)
        {
            usd.Add(new QuickCash(Loc.T("Payment.Exact"), usdNeeded));
            foreach (var note in new[] { 1m, 5m, 10m, 20m, 50m, 100m })
            {
                var rounded = Math.Ceiling(usdNeeded / note) * note;
                if (rounded > usdNeeded && usd.All(o => o.Amount != rounded))
                    usd.Add(new QuickCash(CurrencyFormat.Format(rounded), rounded));
                if (usd.Count >= 6) break;
            }
        }
        QuickUsd = usd;

        var lbp = new List<QuickCash>();
        if (LbpEnabled && lbpNeeded > 0)
        {
            lbp.Add(new QuickCash(Loc.T("Payment.Exact"), lbpNeeded));
            foreach (var note in new[] { 100_000m, 500_000m, 1_000_000m, 5_000_000m, 10_000_000m })
            {
                var rounded = Math.Ceiling(lbpNeeded / note) * note;
                if (rounded > lbpNeeded && lbp.All(o => o.Amount != rounded))
                    lbp.Add(new QuickCash(rounded.ToString("N0"), rounded));
                if (lbp.Count >= 6) break;
            }
        }
        QuickLbp = lbp;
    }

    private static string FormatPair(decimal usd, decimal lbp) => (usd, lbp) switch
    {
        ( > 0, > 0) => $"{CurrencyFormat.Format(usd)} + {CurrencyFormat.Lbp(lbp)}",
        (_, > 0) => CurrencyFormat.Lbp(lbp),
        _ => CurrencyFormat.Format(usd),
    };

    private static decimal ParseOrZero(string? text) =>
        string.IsNullOrWhiteSpace(text) ? 0
        : decimal.TryParse(text, NumberStyles.Number, CultureInfo.CurrentCulture, out var v) && v > 0 ? v
        : decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out v) && v > 0 ? v
        : 0;

    private bool TryParseAmount(out decimal amount) => Typed.TryParse(AmountText, out amount);
}
