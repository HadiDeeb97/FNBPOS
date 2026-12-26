using System.Collections.ObjectModel;
using System.Windows.Threading;
using UniPos.Core.Features;
using UniPos.Core.Localization;
using UniPos.Core.Security;
using UniPos.Data.Services;
using UniPos.Desktop.Infrastructure;
using UniPos.Desktop.ViewModels.Dialogs;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace UniPos.Desktop.ViewModels;

public sealed partial class NavItem(string title, string glyph, Type pageType, Func<Task> navigate) : ObservableObject
{
    public string Title { get; } = title;
    public string Glyph { get; } = glyph;
    public Type PageType { get; } = pageType;
    public IAsyncRelayCommand NavigateCommand { get; } = new AsyncRelayCommand(navigate);

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>Number shown in a red bubble; 0 hides it.</summary>
    [ObservableProperty]
    public partial int Badge { get; set; }
}

public sealed class NavGroup(string title, IReadOnlyList<NavItem> items)
{
    public string Title { get; } = title;
    public IReadOnlyList<NavItem> Items { get; } = items;
}

public sealed partial class MainViewModel : ViewModelBase, IDisposable
{
    private readonly NavigationService _navigation;
    private readonly SettingsService _settings;
    private readonly UserService _users;
    private readonly BrandingService _branding;
    private readonly FeatureService _features;
    private readonly KitchenService _kitchen;
    private readonly DispatcherTimer _clock;

    private readonly SalesViewModel _register;

    public MainViewModel(
        IDialogService dialogs, NavigationService navigation, Session session, SettingsService settings, UserService users,
        BrandingService branding, LicenseManager license, SalesViewModel register, FeatureService features, KitchenService kitchen)
        : base(dialogs)
    {
        _register = register;
        License = license;
        _navigation = navigation;
        _settings = settings;
        _users = users;
        _branding = branding;
        _features = features;
        _kitchen = kitchen;
        Session = session;
        IsSidebarCollapsed = LocalPreferences.Current.SidebarCollapsed;
        UiScale.Changed += OnUiScaleChanged;

        BuildNav();
        _ = RefreshKitchenBadgeAsync();

        _navigation.Navigated += OnNavigated;
        _navigation.PropertyChanged += OnNavigationPropertyChanged;
        _settings.SettingsChanged += OnSettingsChanged;
        Session.PropertyChanged += OnSessionPropertyChanged;
        _register.KitchenTicketsChanged += OnKitchenTicketsChanged;
        KitchenViewModel.Printed += OnKitchenTicketsChanged;

        _clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        _clock.Tick += OnClockTick;
        _clock.Start();
    }

    public event EventHandler? SignOutRequested;

    /// <summary>The user picked another language; the app rebuilds its windows.</summary>
    public event EventHandler<string>? LanguageChangeRequested;

    /// <summary>The user asked for default panel sizes; the app rebuilds the window after forgetting them.</summary>
    public event EventHandler? LayoutResetRequested;

    public Session Session { get; }
    public ObservableCollection<NavGroup> NavGroups { get; } = [];
    public IEnumerable<NavItem> NavItems => NavGroups.SelectMany(g => g.Items);
    public IPageViewModel? CurrentPage => _navigation.CurrentPage;
    public bool IsPageLoading => _navigation.IsLoading;
    public string StoreName => _settings.Current.StoreName;
    public DateTime Now => DateTime.Now;
    public Branding Branding => Branding.Instance;
    public string RoleDisplay => Session.CurrentUser is { } u ? Loc.EnumText(u.Role) : "";
    public bool IsArabic => Loc.IsRightToLeft;

    /// <summary>LBP rate chip in the top bar.</summary>
    public bool ShowRate => _settings.Current.ActiveLbpRate > 0;
    public string RateText => Loc.T("Rate.Short", _settings.Current.LbpRate.ToString("N0"));
    public bool CanChangeRate => Session.Can(Permission.ChangeExchangeRate);
    public bool CanChangeLogo => Session.Can(Permission.ManageBranding);

    /// <summary>License status for the expiry banner.</summary>
    public LicenseManager License { get; }

    [ObservableProperty]
    public partial bool IsSidebarCollapsed { get; set; }

    [ObservableProperty]
    public partial bool IsUserMenuOpen { get; set; }

    partial void OnIsSidebarCollapsedChanged(bool value)
    {
        LocalPreferences.Current.SidebarCollapsed = value;
        LocalPreferences.Current.Save();
    }

    /// <summary>Opens the first screen this user may use (the register for sellers).</summary>
    public async Task StartAsync(Type? page = null)
    {
        page ??= LocalPreferences.Current.StartOnTables ? typeof(TablesViewModel) : null;
        var start = NavItems.FirstOrDefault(i => i.PageType == page) ?? NavItems.FirstOrDefault();
        if (start is not null) await start.NavigateCommand.ExecuteAsync(null);
        await OfferOtherDrawerAsync();
    }

    /// <summary>The menu: what this user may open, among the features switched on at this till.</summary>
    private void BuildNav()
    {
        NavGroups.Clear();
        AddGroup("Nav.Group.Sell",
            Nav<SalesViewModel>("Nav.Register", "", Permission.Sell),
            Nav<ReturnsViewModel>("Nav.Returns", "", Permission.ProcessReturns),
            Nav<TablesViewModel>("Nav.Tables", "\uE80A", Permission.Sell, Feature.Tables),
            Nav<SalesHistoryViewModel>("Nav.SalesHistory", "", Permission.TakePayments),
            Nav<KitchenViewModel>("Nav.Kitchen", "", Permission.Sell, Feature.KitchenTickets),
            Nav<DeliveriesViewModel>("Nav.Deliveries", "\uE7B8", Permission.TakePayments, Feature.Delivery),
            Nav<ShiftViewModel>("Nav.CashDrawer", "", Permission.TakePayments));
        AddGroup("Nav.Group.People",
            Nav<CustomersViewModel>("Nav.Customers", "", Permission.ManageCustomers));
        AddGroup("Nav.Group.Catalog",
            Nav<ProductsViewModel>("Nav.Products", "", Permission.ViewProducts),
            Nav<TimeRulesViewModel>("Nav.TimeRules", "\uE823", Permission.ManageProducts, Feature.HappyHour),
            Nav<ModifierGroupsViewModel>("Nav.Modifiers", "", Permission.ViewProducts),
            Nav<InventoryViewModel>("Nav.Inventory", "", Permission.ManageInventory),
            Nav<CategoriesViewModel>("Nav.Categories", "", Permission.ManageProducts));
        AddGroup("Nav.Group.Recipes",
            Nav<IngredientsViewModel>("Nav.Ingredients", "\uE807", Permission.ManageInventory, Feature.Recipes),
            Nav<RecipesViewModel>("Nav.Recipes", "\uE82D", Permission.ManageProducts, Feature.Recipes),
            Nav<WasteViewModel>("Nav.Waste", "\uE74D", Permission.ManageInventory, Feature.Recipes));
        AddGroup("Nav.Group.Purchasing",
            Nav<PurchaseOrdersViewModel>("Nav.PurchaseOrders", "", Permission.ManagePurchasing, Feature.Purchasing),
            Nav<SuppliersViewModel>("Nav.Suppliers", "", Permission.ManagePurchasing, Feature.Purchasing));
        AddGroup("Nav.Group.Insights",
            Nav<ReportsViewModel>("Nav.Reports", "", Permission.ViewReports));
        AddGroup("Nav.Group.Admin",
            Nav<UsersViewModel>("Nav.Users", "", Permission.ManageCashiers),
            Nav<SettingsViewModel>("Nav.Settings", "", Permission.ManageSettings));
    }

    private NavItem? Nav<TPage>(string titleKey, string glyph, Permission permission, Feature? feature = null) where TPage : IPageViewModel =>
        Session.Can(permission) && (feature is not { } f || Session.Features.IsOn(f))
            ? new NavItem(Loc.T(titleKey), glyph, typeof(TPage), () => _navigation.NavigateToAsync<TPage>())
            : null;

    /// <summary>The Kitchen menu item shows how many of today's tickets still have to print (any till's).</summary>
    private async Task RefreshKitchenBadgeAsync()
    {
        if (!Session.Features.KitchenTickets || NavItems.FirstOrDefault(i => i.PageType == typeof(KitchenViewModel)) is not { } item) return;
        try
        {
            item.Badge = await _kitchen.CountNotPrintedAsync();
        }
        catch
        {
            // Offline for a moment: the next minute tries again.
        }
    }

    private void OnKitchenTicketsChanged(object? sender, EventArgs e) => _ = RefreshKitchenBadgeAsync();

    /// <summary>Features changed (here or on another till): the menu follows, and a page switched off is left.</summary>
    private void OnSessionPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(Session.Features)) return;
        BuildNav();
        _ = RefreshKitchenBadgeAsync();
        OnNavigated(this, EventArgs.Empty);
        if (_navigation.CurrentPage is { } page && NavItems.All(i => i.PageType != page.GetType()))
            _ = NavItems.FirstOrDefault()?.NavigateCommand.ExecuteAsync(null);
    }

    private void AddGroup(string titleKey, params NavItem?[] items)
    {
        var visible = items.OfType<NavItem>().ToList();
        if (visible.Count > 0) NavGroups.Add(new NavGroup(Loc.T(titleKey), visible));
    }

    private void OnNavigated(object? sender, EventArgs e)
    {
        var type = _navigation.CurrentPage?.GetType();
        foreach (var item in NavItems) item.IsSelected = item.PageType == type;
    }

    private void OnNavigationPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(NavigationService.CurrentPage)) OnPropertyChanged(nameof(CurrentPage));
        else if (e.PropertyName == nameof(NavigationService.IsLoading)) OnPropertyChanged(nameof(IsPageLoading));
    }

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(StoreName));
        OnPropertyChanged(nameof(ShowRate));
        OnPropertyChanged(nameof(RateText));
    }

    private int _ticks;
    private bool _checkingLicense;

    private async void OnClockTick(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(Now));
        // The floor plan follows the other tills while it is on screen.
        if (CurrentPage is TablesViewModel tables) await tables.RefreshQuietlyAsync();

        // Every hour, re-check the license (the app may stay open for days).
        if (++_ticks % 240 == 0) await RecheckLicenseAsync();

        // Every minute, pick up a rate, logo or features changed on another till.
        if (_ticks % 4 != 0) return;
        try
        {
            var rate = _settings.Current.LbpRate;
            if (await _settings.RefreshCurrencyAsync())
                Dialogs.Toast(rate == _settings.Current.LbpRate
                    ? Loc.T("Rate.CurrencyChangedElsewhere")
                    : Loc.T("Rate.ChangedElsewhere", _settings.Current.LbpRate.ToString("N0")));
            await Branding.Instance.RefreshAsync(_branding, onlyIfChanged: true);
            var features = await _features.GetAsync(Session.TillId);
            if (!features.Equals(Session.Features)) Session.Features = features;
            await RefreshKitchenBadgeAsync();
            await _register.RefreshOpenOrdersAsync();
            await _register.RefreshPricesAsync();
        }
        catch
        {
            // Offline for a moment: the next tick tries again, and checkout re-checks the rate anyway.
        }
    }

    private async Task RecheckLicenseAsync()
    {
        // The clock keeps ticking while the activation window is open: never stack a second one.
        if (_checkingLicense) return;
        _checkingLicense = true;
        try
        {
            await CheckLicenseOnceAsync();
        }
        finally
        {
            _checkingLicense = false;
        }
    }

    private async Task CheckLicenseOnceAsync()
    {
        try
        {
            if ((await License.CheckAsync()).CanRun) return;
        }
        catch
        {
            return; // database unreachable for a moment: check again later
        }
        if (!Dialogs.ShowDialog(new ActivationViewModel(Dialogs, License, required: true)))
            System.Windows.Application.Current.Shutdown();
    }

    [RelayCommand]
    private void OpenManual()
    {
        IsUserMenuOpen = false;
        UserManual.Open(Dialogs);
    }

    [RelayCommand]
    private void ShowLicense()
    {
        IsUserMenuOpen = false;
        if (Dialogs.ShowDialog(new ActivationViewModel(Dialogs, License, required: false)))
            Dialogs.Toast(Loc.T("License.Activated"));
    }

    [RelayCommand]
    private void ChangeLogo()
    {
        IsUserMenuOpen = false;
        Dialogs.ShowDialog(new StoreLogoViewModel(Dialogs, _branding, Session));
    }

    [RelayCommand]
    private void ChangeRate()
    {
        if (Dialogs.ShowDialog(new ExchangeRateViewModel(Dialogs, _settings, Session)))
            Dialogs.Toast(Loc.T("Rate.Changed", _settings.Current.LbpRate.ToString("N0")));
    }

    [RelayCommand]
    private void ToggleSidebar() => IsSidebarCollapsed = !IsSidebarCollapsed;

    [RelayCommand]
    private void ChangePassword()
    {
        IsUserMenuOpen = false;
        if (Dialogs.ShowDialog(new ChangePasswordViewModel(Dialogs, _users, Session, forced: false)))
            Dialogs.Toast(Loc.T("Shell.PasswordChanged"));
    }

    [RelayCommand]
    private async Task SetLanguageAsync(string language)
    {
        IsUserMenuOpen = false;
        if (Loc.Normalize(language) == Loc.Language) return;
        try
        {
            await _users.SetPreferredLanguageAsync(Session.User.Id, language);
        }
        catch (Exception ex)
        {
            Dialogs.Error(Loc.T("Common.SomethingWentWrong"), ex);
            return;
        }
        LanguageChangeRequested?.Invoke(this, Loc.Normalize(language));
    }

    // ---- Text size of this PC (everyone can change it; also Ctrl +, Ctrl −, Ctrl 0) ----

    public string TextSizeText => $"{UiScale.Percent}%";

    [RelayCommand(CanExecute = nameof(CanTextLarger))]
    private void TextLarger() => UiScale.Larger();

    [RelayCommand(CanExecute = nameof(CanTextSmaller))]
    private void TextSmaller() => UiScale.Smaller();

    private static bool CanTextLarger() => UiScale.CanGrow;
    private static bool CanTextSmaller() => UiScale.CanShrink;

    private void OnUiScaleChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(TextSizeText));
        TextLargerCommand.NotifyCanExecuteChanged();
        TextSmallerCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void ResetLayout()
    {
        IsUserMenuOpen = false;
        if (Dialogs.Confirm(Loc.T("Shell.ResetLayoutConfirm"))) LayoutResetRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Closing the app with a sale in progress: ask before its items are lost.</summary>
    public bool ConfirmLeavingCart() =>
        !_register.HasUnsavedCart || Dialogs.Confirm(Loc.T("Shell.CloseConfirmCart", _register.Items.Count));

    [RelayCommand]
    private void SignOut()
    {
        IsUserMenuOpen = false;
        // Signing out clears the register, so say so when a sale is in progress (hold it with F9 to keep it).
        if (_register.HasUnsavedCart && !Dialogs.Confirm(Loc.T("Shell.SignOutConfirmCart", _register.Items.Count))) return;
        if (Session.HasOpenShift)
        {
            if (!ConfirmLeavingDrawerOpen()) return;
        }
        else if (!_register.HasUnsavedCart && !Dialogs.Confirm(Loc.T("Shell.SignOutConfirm")))
        {
            return;
        }
        SignOutRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Someone else signs in with their PIN (the window is built again for them).</summary>
    public event EventHandler<Core.Entities.User>? UserSwitched;

    public bool CanTakePayments => Session.Can(Permission.TakePayments);

    /// <summary>
    /// Another person takes over this till for a moment, without the sign-in screen. The drawer stays as it is: it still
    /// belongs to whoever runs it.
    /// </summary>
    [RelayCommand]
    private void SwitchUser()
    {
        IsUserMenuOpen = false;
        var dialog = new SwitchUserViewModel(Dialogs, _users, Session.User.Id);
        if (!Dialogs.ShowDialog(dialog) || dialog.SwitchedTo is not { } user) return;
        if (_register.HasUnsavedCart && !Dialogs.Confirm(Loc.T("Shell.SignOutConfirmCart", _register.Items.Count))) return;
        UserSwitched?.Invoke(this, user);
    }

    [RelayCommand]
    private void ChangePin()
    {
        IsUserMenuOpen = false;
        var dialog = new OwnPinViewModel(Dialogs, _users, Session);
        if (Dialogs.ShowDialog(dialog)) Dialogs.Toast(Loc.T(string.IsNullOrWhiteSpace(dialog.Pin) ? "Pin.Removed" : "Pin.Saved"));
    }

    /// <summary>
    /// Leaving with the drawer still open: leave it open for the next cashier (they can continue it or count it), or
    /// go and close it now. True to go ahead and leave.
    /// </summary>
    public bool ConfirmLeavingDrawerOpen()
    {
        if (!Session.HasOpenShift) return true;
        if (Dialogs.Choose(Loc.T("Shell.DrawerStillOpen"), Loc.T("Nav.CashDrawer"), Loc.T("Shell.LeaveDrawerOpen"), Loc.T("Shell.CloseDrawerNow")))
            return true;
        _ = _navigation.NavigateToAsync<ShiftViewModel>();
        return false;
    }

    /// <summary>
    /// Right after signing in: another cashier's drawer is still open on this PC. Continue it, or count and close it.
    /// </summary>
    private async Task OfferOtherDrawerAsync()
    {
        if (Session.OtherDrawer is not { } drawer || !Session.Can(Permission.TakePayments)) return;
        var name = (drawer.CurrentUser ?? drawer.User)?.FullName ?? "?";
        var keep = Dialogs.Choose(
            Loc.T("Shift.OtherDrawerOpen", name, drawer.OpenedAt.ToString("g")) + "\n\n" + Loc.T("Shift.OtherDrawerQuestion"),
            Loc.T("Shift.OtherDrawerTitle"), Loc.T("Shift.ContinueDrawer"), Loc.T("Shift.CountAndClose"));
        await _navigation.NavigateToAsync<ShiftViewModel>(async page =>
        {
            if (keep) await page.ContinueDrawerCommand.ExecuteAsync(null);
            else await page.CountOtherDrawerCommand.ExecuteAsync(null);
        });
    }

    public void Dispose()
    {
        _clock.Stop();
        _clock.Tick -= OnClockTick;
        _navigation.Navigated -= OnNavigated;
        _navigation.PropertyChanged -= OnNavigationPropertyChanged;
        _settings.SettingsChanged -= OnSettingsChanged;
        Session.PropertyChanged -= OnSessionPropertyChanged;
        _register.KitchenTicketsChanged -= OnKitchenTicketsChanged;
        KitchenViewModel.Printed -= OnKitchenTicketsChanged;
        UiScale.Changed -= OnUiScaleChanged;
    }
}
