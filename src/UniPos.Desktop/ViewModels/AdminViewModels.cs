using UniPos.Core.Text;
using UniPos.Core;
using UniPos.Core.Entities;
using UniPos.Core.Features;
using UniPos.Core.Security;
using UniPos.Data.Services;
using UniPos.Desktop.Infrastructure;
using UniPos.Desktop.Services;
using UniPos.Desktop.ViewModels.Dialogs;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UniPos.Core.Localization;

namespace UniPos.Desktop.ViewModels;

/// <summary>
/// User accounts. Admins manage everyone; managers can add cashiers and edit, reset or deactivate cashier accounts.
/// </summary>
public sealed partial class UsersViewModel(IDialogService dialogs, UserService users, Session session) : ViewModelBase(dialogs), IPageViewModel
{
    public string Title => Loc.T("Nav.Users");

    /// <summary>Admins: every account. Managers: cashiers only.</summary>
    public bool CanManageAll => session.Can(Permission.ManageUsers);
    public string ScopeHint => CanManageAll ? Loc.T("Users.AdminHint") : Loc.T("Users.ManagerHint");

    [ObservableProperty]
    public partial List<User> Users { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToggleActiveText))]
    [NotifyCanExecuteChangedFor(nameof(EditCommand), nameof(ResetPasswordCommand), nameof(ToggleActiveCommand), nameof(DeleteCommand))]
    public partial User? SelectedUser { get; set; }

    public string ToggleActiveText => SelectedUser is { IsActive: false } ? Loc.T("Users.Activate") : Loc.T("Users.Deactivate");

    public async Task OnNavigatedToAsync() => await RefreshAsync();

    [RelayCommand]
    private async Task RefreshAsync()
    {
        var selectedId = SelectedUser?.Id;
        try
        {
            Users = await users.GetAllAsync();
            SelectedUser = Users.FirstOrDefault(u => u.Id == selectedId) ?? Users.FirstOrDefault();
        }
        catch (Exception ex)
        {
            ReportLoadError(Loc.T("Users.LoadFailed"), ex);
        }
    }

    [RelayCommand]
    private async Task NewAsync()
    {
        var editor = new UserEditorViewModel(Dialogs, users, session, null);
        if (!Dialogs.ShowDialog(editor)) return;
        Dialogs.Toast(Loc.T("Users.Created", editor.Username));
        await RefreshAsync();
        SelectedUser = Users.FirstOrDefault(u => u.Username.Equals(editor.Username.Trim(), StringComparison.OrdinalIgnoreCase)) ?? SelectedUser;
    }

    /// <summary>Managers can only act on cashier accounts.</summary>
    private bool CanManageSelected() => SelectedUser is { } u && (CanManageAll || UserService.IsStaff(u.Role));
    private bool CanManageOther() => CanManageSelected() && SelectedUser!.Id != session.User.Id;

    [RelayCommand(CanExecute = nameof(CanManageSelected))]
    private async Task EditAsync()
    {
        if (SelectedUser is null) return;
        if (Dialogs.ShowDialog(new UserEditorViewModel(Dialogs, users, session, SelectedUser)))
        {
            Dialogs.Toast(SelectedUser.Id == session.User.Id ? Loc.T("Users.OwnAccountNextSignIn") : Loc.T("Common.Saved"));
            await RefreshAsync();
        }
    }

    /// <summary>For a forgotten password: a temporary one the person must change when they sign in.</summary>
    [RelayCommand(CanExecute = nameof(CanManageOther))]
    private async Task ResetPasswordAsync()
    {
        if (SelectedUser is not { } user) return;
        var temporary = Dialogs.Prompt(Loc.T("Users.ResetTitle"), Loc.T("Users.ResetPrompt", user.FullName, UserService.MinPasswordLength));
        if (temporary is null) return;
        if (await RunAsync(() => users.ResetPasswordAsync(user.Id, temporary, session.User.Id)))
            Dialogs.Info(Loc.T("Users.ResetDone", user.Username));
    }

    [RelayCommand(CanExecute = nameof(CanManageOther))]
    private async Task ToggleActiveAsync()
    {
        if (SelectedUser is not { } user) return;
        var activate = !user.IsActive;
        if (!activate && !Dialogs.Confirm(Loc.T("Users.DeactivateConfirm", user.FullName))) return;
        if (await RunAsync(() => users.SetActiveAsync(user.Id, activate, session.User.Id)))
        {
            Dialogs.Toast(Loc.T(activate ? "Users.Activated" : "Users.Deactivated", user.Username), activate ? ToastKind.Success : ToastKind.Info);
            await RefreshAsync();
        }
    }

    [RelayCommand(CanExecute = nameof(CanManageOther))]
    private async Task DeleteAsync()
    {
        if (SelectedUser is not { } user) return;
        if (!Dialogs.Confirm(Loc.T("Users.DeleteConfirm", user.FullName))) return;
        if (await RunAsync(() => users.DeleteAsync(user.Id, session.User.Id)))
        {
            Dialogs.Toast(Loc.T("Users.Deleted", user.Username), ToastKind.Info);
            SelectedUser = null;
            await RefreshAsync();
        }
    }
}

public sealed partial class UserEditorViewModel : DialogViewModelBase
{
    private readonly UserService _users;
    private readonly Session _session;

    public UserEditorViewModel(IDialogService dialogs, UserService users, Session session, User? existing) : base(dialogs)
    {
        _users = users;
        _session = session;
        Id = existing?.Id ?? 0;
        Username = existing?.Username ?? "";
        FullName = existing?.FullName ?? "";
        Role = existing?.Role ?? UserRole.Cashier;
        IsActive = existing?.IsActive ?? true;
        MustChangePassword = existing is null;
        // Managers create cashiers and waiters only; the server checks this too.
        Roles = session.Can(Permission.ManageUsers)
            ? [UserRole.Waiter, UserRole.Cashier, UserRole.Manager, UserRole.Admin]
            : [UserRole.Waiter, UserRole.Cashier];
        HasPin = existing?.HasPin ?? false;
    }

    public override string Title => Id == 0 ? Loc.T("Users.New") : Loc.T("Users.Edit", Username);
    public int Id { get; private set; }
    public bool IsNew => Id == 0;
    public UserRole[] Roles { get; }
    public bool CanChooseRole => Roles.Length > 1;

    [ObservableProperty] public partial string Username { get; set; }
    [ObservableProperty] public partial string FullName { get; set; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(PinHint))] public partial UserRole Role { get; set; }
    [ObservableProperty] public partial bool IsActive { get; set; }
    [ObservableProperty] public partial bool MustChangePassword { get; set; }

    public string Password { get; set; } = "";

    // ---- PIN to switch user ----

    public bool HasPin { get; }
    public string Pin { get; set; } = "";

    [ObservableProperty] public partial bool RemovePin { get; set; }

    public string PinHint => HasPin ? Loc.T("Users.PinKeep") : Loc.T("Users.PinOptional", UserService.MinPinLength(Role));

    [RelayCommand]
    private Task SaveAsync() => RunAsync(async () =>
    {
        var saved = await _users.SaveAsync(new User
        {
            Id = Id, Username = Username, FullName = FullName, Role = Role, IsActive = IsActive, MustChangePassword = MustChangePassword,
        }, string.IsNullOrEmpty(Password) ? null : Password, _session.User.Id);
        Id = saved.Id; // a PIN refused below leaves the account saved: saving again changes it instead of adding another
        if (RemovePin) await _users.SetPinAsync(saved.Id, null, _session.User.Id);
        else if (!string.IsNullOrWhiteSpace(Pin)) await _users.SetPinAsync(saved.Id, Pin, _session.User.Id);
        Close(true);
    });

    [RelayCommand]
    private void Cancel() => Close(false);
}

public sealed record LanguageOption(string Code, string Name);

/// <summary>A printer to pick in Settings; an empty <see cref="Name"/> means "ask every time" (Windows print dialog).</summary>
public sealed record PrinterChoice(string Name, string Display);

public sealed partial class SettingsViewModel(IDialogService dialogs, SettingsService settings, BackupService backup, Session session, BrandingService branding,
    PrintService print, OnlineReportsViewModel online, FeatureService features, KitchenService kitchen) : ViewModelBase(dialogs), IPageViewModel, IDisposable
{
    // ---- Kitchen and bar printers (stations) ----

    /// <summary>Shown where kitchen tickets are switched on.</summary>
    public bool ShowStations => session.Features.KitchenTickets;

    public System.Collections.ObjectModel.ObservableCollection<StationRow> Stations { get; } = [];
    private readonly List<int> _removedStations = [];

    /// <summary>Printers for a station for every till ("" = none yet), and this PC's own ("" = the store's).</summary>
    [ObservableProperty]
    public partial List<PrinterChoice> StationPrinters { get; set; } = [];

    [ObservableProperty]
    public partial List<PrinterChoice> PcStationPrinters { get; set; } = [];

    private async Task LoadStationsAsync()
    {
        _removedStations.Clear();
        Stations.Clear();
        foreach (var s in await kitchen.GetStationsAsync(includeInactive: true))
        {
            Stations.Add(new StationRow
            {
                Id = s.Id, Name = s.Name, StorePrinter = s.PrinterName ?? "", IsActive = s.IsActive,
                PcPrinter = LocalPreferences.Current.StationPrinters.GetValueOrDefault(s.Id) ?? "",
            });
        }
    }

    [RelayCommand]
    private void AddStation() => Stations.Add(new StationRow { Name = Stations.Count == 0 ? Loc.T("Kitchen.DefaultStation") : "" });

    [RelayCommand]
    private void RemoveStation(StationRow? row)
    {
        if (row is null) return;
        if (row.Id != 0) _removedStations.Add(row.Id);
        Stations.Remove(row);
    }

    /// <summary>A short test ticket at the printer this PC would use for the station.</summary>
    [RelayCommand]
    private void TestStation(StationRow? row)
    {
        if (row is null) return;
        var printer = string.IsNullOrEmpty(row.PcPrinter) ? row.StorePrinter : row.PcPrinter;
        string[] lines = [row.Name.ToUpperInvariant(), "", Loc.T("Print.TestLine"), DateTime.Now.ToString("g"), "", new string('-', 32)];
        if (PrintService.PrintTo(lines, printer, Loc.T("Print.TestTitle")) is { } error) Dialogs.Warning(error);
        else Dialogs.Toast(Loc.T("Print.Sent", 1));
    }

    private async Task SaveStationsAsync()
    {
        if (!ShowStations) return;
        foreach (var id in _removedStations)
        {
            await kitchen.DeleteStationAsync(id);
            LocalPreferences.Current.StationPrinters.Remove(id);
        }
        _removedStations.Clear();
        foreach (var row in Stations)
        {
            var saved = await kitchen.SaveStationAsync(row.ToEntity());
            row.Id = saved.Id;
            if (string.IsNullOrEmpty(row.PcPrinter)) LocalPreferences.Current.StationPrinters.Remove(saved.Id);
            else LocalPreferences.Current.StationPrinters[saved.Id] = row.PcPrinter;
        }
        LocalPreferences.Current.Save();
    }

    /// <summary>The Online reports section.</summary>
    public OnlineReportsViewModel Online { get; } = online;

    // ---- Features (for the store, and this till's own) ----

    public IReadOnlyList<Venue> Venues => Presets.All;

    [ObservableProperty]
    public partial Venue Venue { get; set; }

    [ObservableProperty]
    public partial List<FeatureRow> FeatureRows { get; set; } = [];

    public string ThisTillText => Loc.T("Features.ThisTill", session.TillName);

    private bool _loadingFeatures;

    // Another kind of place: its defaults, which the manager can then change one by one.
    partial void OnVenueChanged(Venue value)
    {
        if (!_loadingFeatures) ResetToVenue();
    }

    [RelayCommand]
    private void ResetToVenue()
    {
        foreach (var row in FeatureRows) row.StoreOn = Presets.IsOn(Venue, row.Feature);
    }

    private async Task LoadFeaturesAsync()
    {
        var overview = await features.GetOverviewAsync(session.TillId);
        _loadingFeatures = true;
        try
        {
            Venue = overview.Venue ?? Venue.Custom;
            FeatureRows = overview.Features.Select(f => new FeatureRow(f)).ToList();
        }
        finally
        {
            _loadingFeatures = false;
        }
    }

    private async Task SaveFeaturesAsync()
    {
        await features.SaveAsync(new FeatureChoices(
            Venue,
            FeatureRows.ToDictionary(r => r.Feature, r => (bool?)r.StoreOn),
            session.TillId,
            FeatureRows.Where(r => r.CanVaryByTill).ToDictionary(r => r.Feature, r => r.TillValue)), session.User.Id);
        session.Features = await features.GetAsync(session.TillId);
    }

    public string Title => Loc.T("Nav.Settings");
    public string DatabaseName => App.DatabaseName;

    /// <summary>Choices for the language printed on receipts.</summary>
    public IReadOnlyList<LanguageOption> ReceiptLanguages { get; } =
        Loc.Languages.Select(l => new LanguageOption(l, Loc.DisplayName(l))).ToList();

    [ObservableProperty]
    public partial StoreSettings Settings { get; set; } = new();

    /// <summary>How many backups the Settings page lists (newest first, in a scrolling table).</summary>
    private const int BackupsShown = 50;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoBackups), nameof(BackupSummary), nameof(HasFailedBackups))]
    public partial List<BackupRecord> Backups { get; set; } = [];

    public bool HasNoBackups => Backups.Count == 0;
    public bool HasFailedBackups => Backups.Any(b => !b.Succeeded);

    /// <summary>"Last good backup: 14 Oct 2026 18:20 · 2 failed in the last 50".</summary>
    public string BackupSummary
    {
        get
        {
            var last = Backups.FirstOrDefault(b => b.Succeeded);
            var text = last is null ? Loc.T("Settings.NoGoodBackup") : Loc.T("Settings.LastGoodBackup", DateText.DateTime(last.StartedAt));
            var failed = Backups.Count(b => !b.Succeeded);
            return failed == 0 ? text : text + "  ·  " + Loc.T("Settings.FailedBackups", failed, Backups.Count);
        }
    }

    /// <summary>Opens the backup folder in Explorer (it is a folder on the PC that runs SQL Server).</summary>
    [RelayCommand]
    private void OpenBackupFolder()
    {
        var folder = Settings.BackupFolder;
        if (string.IsNullOrWhiteSpace(folder) || !System.IO.Directory.Exists(folder))
        {
            Dialogs.Warning(Loc.T("Settings.BackupFolderNotHere", folder ?? ""));
            return;
        }
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
    }

    /// <summary>Double-click on a backup: shows its file selected in Explorer (or, for a failed one, why it failed).</summary>
    [RelayCommand]
    private void ShowBackupFile(BackupRecord? record)
    {
        if (record is null) return;
        if (!record.Succeeded)
        {
            Dialogs.Warning(record.Error ?? Loc.T("Settings.Failed"), Loc.T("Settings.Failed"));
            return;
        }
        if (string.IsNullOrWhiteSpace(record.FilePath) || !System.IO.File.Exists(record.FilePath))
        {
            Dialogs.Warning(Loc.T("Settings.BackupFileNotHere", record.FilePath ?? ""));
            return;
        }
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"/select,\"{record.FilePath}\"") { UseShellExecute = true });
    }

    /// <summary>LBP rounding steps offered (amounts collected round up to it, change and refunds to the nearest).</summary>
    public int[] LbpRoundings { get; } = [1, 100, 250, 500, 1_000, 5_000, 10_000];

    public string RateText => Loc.T("Rate.Short", Settings.LbpRate.ToString("N0"));
    public bool CanChangeRate => session.Can(Permission.ChangeExchangeRate);

    partial void OnSettingsChanged(StoreSettings value) => OnPropertyChanged(nameof(RateText));

    // ---- Printers (this PC only, kept in LocalPreferences) -------------------------------------

    [ObservableProperty]
    public partial List<PrinterChoice> Printers { get; set; } = [];

    [ObservableProperty]
    public partial string ReceiptPrinter { get; set; } = "";

    [ObservableProperty]
    public partial int ReceiptCopies { get; set; } = 1;

    // ---- Cash drawer on this PC's receipt printer ----

    [ObservableProperty]
    public partial bool CashDrawer { get; set; }

    [ObservableProperty]
    public partial CashDrawerSignal DrawerSignal { get; set; }

    public IReadOnlyList<KeyValuePair<CashDrawerSignal, string>> DrawerSignals { get; } =
        Enum.GetValues<CashDrawerSignal>().Select(s => new KeyValuePair<CashDrawerSignal, string>(s, Loc.T($"Drawer.Signal.{s}"))).ToList();

    [ObservableProperty]
    public partial bool DrawerOnCashSale { get; set; }

    [ObservableProperty]
    public partial bool DrawerOnCashRefund { get; set; }

    [ObservableProperty]
    public partial bool DrawerOnCashMovement { get; set; }

    [ObservableProperty]
    public partial bool DrawerOnShift { get; set; }

    // ---- Customer display on a second screen (this PC) ----

    [ObservableProperty]
    public partial bool ShowCustomerDisplay { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSecondScreen))]
    public partial List<ScreenInfo> DisplayScreens { get; set; } = [];

    [ObservableProperty]
    public partial string? DisplayScreen { get; set; }

    public bool HasSecondScreen => DisplayScreens.Count > 0;

    private bool _loadingScreens;

    [RelayCommand]
    private void RefreshScreens()
    {
        _loadingScreens = true;
        try
        {
            ShowCustomerDisplay = LocalPreferences.Current.CustomerDisplay;
            DisplayScreens = Screens.All().Where(s => !s.IsPrimary).ToList();
            DisplayScreen = Screens.ForCustomerDisplay(LocalPreferences.Current.CustomerDisplayScreen)?.DeviceName;
        }
        finally
        {
            _loadingScreens = false;
        }
        Infrastructure.CustomerDisplay.Apply();
    }

    // Takes effect at once (no need to save), so it can be checked on the customer's screen while setting it up.
    partial void OnShowCustomerDisplayChanged(bool value) => ApplyDisplay();
    partial void OnDisplayScreenChanged(string? value) => ApplyDisplay();

    private void ApplyDisplay()
    {
        if (_loadingScreens) return;
        var prefs = LocalPreferences.Current;
        prefs.CustomerDisplay = ShowCustomerDisplay;
        if (DisplayScreen is not null) prefs.CustomerDisplayScreen = DisplayScreen; // an unplugged choice is kept for when it's back
        prefs.Save();
        Infrastructure.CustomerDisplay.Apply();
    }

    [RelayCommand]
    private void IdentifyScreens() => Infrastructure.CustomerDisplay.Identify();

    [RelayCommand]
    private void TestDrawer()
    {
        SavePrinters();
        if (Infrastructure.CashDrawer.Open(out var error)) Dialogs.Toast(Loc.T("Drawer.TestSent"));
        else Dialogs.Warning(Loc.T("Drawer.Failed", error ?? ""));
    }

    [RelayCommand]
    private void RefreshPrinters()
    {
        var installed = PrintService.InstalledPrinters();
        var list = new List<PrinterChoice> { new("", Loc.T("Print.AskEveryTime")) };
        list.AddRange(installed.Select(n => new PrinterChoice(n, n)));
        StationPrinters = [new("", Loc.T("Kitchen.NoPrinterSet")), .. installed.Select(n => new PrinterChoice(n, n))];
        PcStationPrinters = [new("", Loc.T("Kitchen.SameAsStore")), .. installed.Select(n => new PrinterChoice(n, n))];
        // A saved printer that is unplugged or renamed stays visible, so it isn't silently forgotten.
        foreach (var saved in new[] { LocalPreferences.Current.ReceiptPrinter })
            if (!string.IsNullOrEmpty(saved) && list.All(c => !string.Equals(c.Name, saved, StringComparison.OrdinalIgnoreCase)))
                list.Add(new PrinterChoice(saved, Loc.T("Print.NotFound", saved)));
        Printers = list;
        ReceiptPrinter = LocalPreferences.Current.ReceiptPrinter ?? "";
        ReceiptCopies = Math.Clamp(LocalPreferences.Current.ReceiptCopies, 1, 99);
        var prefs = LocalPreferences.Current;
        CashDrawer = prefs.CashDrawer;
        DrawerSignal = prefs.DrawerSignal;
        DrawerOnCashSale = prefs.DrawerOnCashSale;
        DrawerOnCashRefund = prefs.DrawerOnCashRefund;
        DrawerOnCashMovement = prefs.DrawerOnCashMovement;
        DrawerOnShift = prefs.DrawerOnShift;
        RefreshScreens();
    }

    private void SavePrinters()
    {
        var prefs = LocalPreferences.Current;
        prefs.ReceiptPrinter = string.IsNullOrEmpty(ReceiptPrinter) ? null : ReceiptPrinter;
        prefs.ReceiptCopies = Math.Clamp(ReceiptCopies, 1, 99);
        prefs.CashDrawer = CashDrawer;
        prefs.DrawerSignal = DrawerSignal;
        prefs.DrawerOnCashSale = DrawerOnCashSale;
        prefs.DrawerOnCashRefund = DrawerOnCashRefund;
        prefs.DrawerOnCashMovement = DrawerOnCashMovement;
        prefs.DrawerOnShift = DrawerOnShift;
        prefs.Save();
    }

    [RelayCommand]
    private void TestReceiptPrinter()
    {
        SavePrinters();
        try
        {
            string[] lines = [Settings.StoreName, "", Loc.T("Print.TestLine"), DateTime.Now.ToString("g"), "", new string('-', 32)];
            if (print.PrintText(lines, Loc.T("Print.TestTitle")))
                Dialogs.Toast(Loc.T("Print.Sent", 1));
        }
        catch (Exception ex)
        {
            Dialogs.Error(Loc.T("Common.PrintFailed"), ex);
        }
    }

    public async Task OnNavigatedToAsync()
    {
        if (!_watchingTextSize)
        {
            // Also follows changes made from the user menu or with Ctrl +/−. The page is kept for the whole sign-in.
            _watchingTextSize = true;
            UiScale.Changed += OnUiScaleChanged;
        }
        OnTextSizeChanged();
        await ReloadAsync();
        await Online.LoadAsync();
    }

    // ---- Register of this PC ----

    /// <summary>Item cards for a touch screen, or the list for keyboard and mouse; the register changes the next time it is opened.</summary>
    public bool TouchRegister
    {
        get => LocalPreferences.Current.TouchRegister;
        set
        {
            if (value == LocalPreferences.Current.TouchRegister) return;
            LocalPreferences.Current.TouchRegister = value;
            LocalPreferences.Current.Save();
            OnPropertyChanged();
        }
    }

    // ---- Font of this PC ----

    private List<FontChoice>? _fonts;

    /// <summary>The app's own font, Windows' clearest fonts, then every installed font (each shown in itself).</summary>
    public List<FontChoice> Fonts => _fonts ??= UiFont.Choices(Loc.T("Display.FontDefault"));

    /// <summary>The chosen font; changing it changes every open screen at once.</summary>
    public FontChoice? SelectedFont
    {
        get => Fonts.FirstOrDefault(f => f.Name == LocalPreferences.Current.UiFont) ?? Fonts[0];
        set
        {
            if (value is null || value.Name == LocalPreferences.Current.UiFont) return;
            UiFont.Set(value.Name);
            OnPropertyChanged();
        }
    }

    [RelayCommand]
    private void FontReset() => SelectedFont = Fonts[0];

    // ---- Text size of this PC ----

    private bool _watchingTextSize;

    private void OnUiScaleChanged(object? sender, EventArgs e) => OnTextSizeChanged();

    /// <summary>Signing out: stop following the text size, so this page can be let go.</summary>
    public void Dispose() => UiScale.Changed -= OnUiScaleChanged;

    public string TextSizeText => $"{UiScale.Percent}%";

    [RelayCommand(CanExecute = nameof(CanTextLarger))]
    private void TextLarger() => UiScale.Larger();

    [RelayCommand(CanExecute = nameof(CanTextSmaller))]
    private void TextSmaller() => UiScale.Smaller();

    [RelayCommand]
    private void TextReset() => UiScale.Reset();

    private static bool CanTextLarger() => UiScale.CanGrow;
    private static bool CanTextSmaller() => UiScale.CanShrink;

    private void OnTextSizeChanged()
    {
        OnPropertyChanged(nameof(TextSizeText));
        TextLargerCommand.NotifyCanExecuteChanged();
        TextSmallerCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private Task ReloadAsync() => RunAsync(async () =>
    {
        RefreshPrinters();
        Settings = (await settings.GetAsync()).Clone();
        await LoadFeaturesAsync();
        OnPropertyChanged(nameof(ShowStations));
        if (ShowStations) await LoadStationsAsync();
        Backups = await backup.GetRecentAsync(BackupsShown);
    });

    /// <summary>
    /// Typing prices in the other currency turns every price on the menu into it, so it is asked first; true to go on.
    /// </summary>
    private bool ConfirmPriceCurrency()
    {
        var toLbp = Settings is { LbpEnabled: true, PriceCurrency: PriceCurrency.Lbp };
        if (toLbp == settings.Current.PriceUnit.IsLbp) return true;
        return Dialogs.Confirm(
            toLbp ? Loc.T("Settings.PricesToLbp", settings.Current.LbpRate.ToString("N0"), Settings.LbpRounding.ToString("N0")) : Loc.T("Settings.PricesToUsd"),
            Loc.T("Settings.PriceCurrency"));
    }

    [RelayCommand]
    private Task SaveAsync() => RunAsync(async () =>
    {
        if (!ConfirmPriceCurrency()) return;
        SavePrinters();
        // Features first: switching one off can be refused (work still waiting), and then nothing else is saved either.
        await SaveFeaturesAsync();
        await SaveStationsAsync();
        // Kitchen tickets may have just been switched on or off.
        OnPropertyChanged(nameof(ShowStations));
        if (ShowStations) await LoadStationsAsync();
        await settings.SaveAsync(Settings.Clone());
        Settings = (await settings.GetAsync()).Clone();
        Dialogs.Toast(Loc.T("Settings.Saved"));
    });

    public Branding Branding => Branding.Instance;

    [RelayCommand]
    private void ChangeLogo() => Dialogs.ShowDialog(new StoreLogoViewModel(Dialogs, branding, session));

    [RelayCommand]
    private void ChangeRate()
    {
        if (!Dialogs.ShowDialog(new ExchangeRateViewModel(Dialogs, settings, session))) return;
        Settings.LbpRate = settings.Current.LbpRate; // the rest of the form keeps its unsaved edits
        OnPropertyChanged(nameof(RateText));
        Dialogs.Toast(Loc.T("Rate.Changed", settings.Current.LbpRate.ToString("N0")));
    }

    [RelayCommand]
    private async Task BackupAsync()
    {
        BackupRecord? record = null;
        var ok = await RunAsync(async () => record = await backup.BackupAsync(BackupKind.Manual, session.User.Id));
        Backups = await backup.GetRecentAsync(BackupsShown); // shows failures too
        if (ok)
            Dialogs.Info(Loc.T("Settings.BackupDone", record!.FilePath));
    }
}
