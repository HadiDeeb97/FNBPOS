using UniPos.Core;
using UniPos.Core.Entities;
using UniPos.Core.Pricing;
using UniPos.Core.Security;
using Microsoft.EntityFrameworkCore;
using UniPos.Core.Localization;

namespace UniPos.Data.Services;

public class SettingsService(IDbContextFactory<PosDbContext> factory)
{
    private StoreSettings? _cached;

    /// <summary>Raised after settings are saved so open screens can refresh (tax rate, currency...).</summary>
    public event EventHandler? SettingsChanged;

    public StoreSettings Current => _cached ?? throw new InvalidOperationException("Settings not loaded yet.");

    public async Task<StoreSettings> GetAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var before = _cached;
        _cached = await db.Settings.AsNoTracking().OrderBy(s => s.Id).FirstOrDefaultAsync(ct) ?? new StoreSettings();
        // Changed at another till: what is on screen was priced and written in the old currency or rate.
        if (before is not null && Currency(before) != Currency(_cached)) SettingsChanged?.Invoke(this, EventArgs.Empty);
        return _cached;
    }

    private static (bool, decimal, int, PriceCurrency, PriceCurrency) Currency(StoreSettings s) =>
        (s.LbpEnabled, s.LbpRate, s.LbpRounding, s.PriceCurrency, s.DisplayCurrency);

    /// <summary>What prices are rounded to now, as saved (not this till's copy).</summary>
    internal static async Task<MoneyUnit> ReadPriceUnitAsync(PosDbContext db, CancellationToken ct) =>
        (await db.Settings.AsNoTracking().OrderBy(s => s.Id).FirstOrDefaultAsync(ct))?.PriceUnit ?? MoneyUnit.Cents;

    /// <summary>
    /// Saves the settings screen. Typing prices in the other currency from now on turns every price on the menu into it, at
    /// the store's rate: into pounds rounded to the notes there are, into dollars to the cent.
    /// </summary>
    public async Task SaveAsync(StoreSettings settings, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(settings.StoreName)) throw new BusinessRuleException(Loc.T("Err.StoreNameRequired"));
        if (settings.TaxRate is < 0 or > 100) throw new BusinessRuleException(Loc.T("Err.TaxRateRange"));
        if (settings.ServiceChargePercent is < 0 or > 100) throw new BusinessRuleException(Loc.T("Err.ServiceChargeRange"));
        if (settings.MaxCashierDiscountPercent is < 0 or > 100) throw new BusinessRuleException(Loc.T("Err.DiscountLimitRange"));
        if (settings.LoyaltyPointsPerUnit < 0 || settings.LoyaltyPointValue < 0) throw new BusinessRuleException(Loc.T("Err.LoyaltyNegative"));
        if (settings.MinimumAge is < 1 or > 99) throw new BusinessRuleException(Loc.T("Err.MinimumAge"));
        if (settings.ReturnWindowDays < 0) throw new BusinessRuleException(Loc.T("Err.ReturnWindowNegative"));
        if (string.IsNullOrWhiteSpace(settings.ReceiptPrefix) || settings.ReceiptPrefix.Length > 5)
            throw new BusinessRuleException(Loc.T("Err.ReceiptPrefixLength"));
        settings.ReceiptWidth = Math.Clamp(settings.ReceiptWidth, 24, 80);
        settings.BackupFolder = QueryHelpers.Clean(settings.BackupFolder);
        settings.CustomerDisplayMessage = QueryHelpers.Clean(settings.CustomerDisplayMessage);
        if (settings.CustomerDisplayMessage?.Length > 200) throw new BusinessRuleException(Loc.T("Err.DisplayMessageLength"));
        settings.ReceiptLanguage = Loc.Normalize(settings.ReceiptLanguage);
        if (settings.AutoBackupIntervalHours is < 1 or > 168)
            throw new BusinessRuleException(Loc.T("Err.BackupInterval"));
        if (settings.LbpRounding is < 1 or > 100_000)
            throw new BusinessRuleException(Loc.T("Err.LbpRounding"));
        if (!settings.LbpEnabled) (settings.PriceCurrency, settings.DisplayCurrency) = (PriceCurrency.Usd, PriceCurrency.Usd);

        await QueryHelpers.RetryOnTillConflictAsync(async () =>
        {
            await SaveOnceAsync(settings, ct);
            return true;
        }, ct);
        _cached = settings;
        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    private async Task SaveOnceAsync(StoreSettings settings, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var existing = await db.Settings.OrderBy(s => s.Id).FirstOrDefaultAsync(ct);
        if (existing is null)
        {
            settings.Id = 0;
            db.Settings.Add(settings);
        }
        else
        {
            // The rate has its own permission and history (SetExchangeRateAsync), so saving the settings
            // screen never puts back a rate someone changed while it was open.
            settings.Id = existing.Id;
            settings.LbpRate = existing.LbpRate;
            settings.Venue = existing.Venue; // likewise, FeatureService sets it
            var before = existing.PriceUnit;
            db.Entry(existing).CurrentValues.SetValues(settings);
            if (before.IsLbp != settings.PriceUnit.IsLbp)
                await StorePrices.ChangeMenuAsync(db, settings.PriceUnit.IsLbp ? StorePrices.ToLbp(settings.PriceUnit, settings.LbpRounding) : Money.Round, ct);
        }
        await StorePrices.SaveAsync(db, ct);
    }

    /// <summary>
    /// Changes the LBP rate for every till and records who changed it. Prices typed in pounds stay the same number of pounds,
    /// on the menu and on open orders; their dollar value follows the rate.
    /// </summary>
    public async Task SetExchangeRateAsync(decimal rate, int userId, CancellationToken ct = default)
    {
        rate = Math.Round(rate, 2, MidpointRounding.AwayFromZero);
        if (rate is < 1 or > 100_000_000) throw new BusinessRuleException(Loc.T("Err.RateRange"));

        var changed = await QueryHelpers.RetryOnTillConflictAsync(() => SetRateOnceAsync(rate, userId, ct), ct);
        if (!changed) return;
        if (_cached is not null) _cached.LbpRate = rate;
        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    private async Task<bool> SetRateOnceAsync(decimal rate, int userId, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId && u.IsActive, ct);
        if (user is null || !Permissions.Has(user.Role, Permission.ChangeExchangeRate))
            throw new BusinessRuleException(Loc.T("Err.RateNotAllowed"));

        var existing = await db.Settings.OrderBy(s => s.Id).FirstOrDefaultAsync(ct);
        if (existing is null)
        {
            existing = new StoreSettings();
            db.Settings.Add(existing);
        }
        if (existing.LbpRate == rate) return false;

        db.ExchangeRateChanges.Add(new ExchangeRateChange { ChangedAt = DateTime.Now, OldRate = existing.LbpRate, NewRate = rate, UserId = userId });
        var before = existing.PriceUnit;
        existing.LbpRate = rate;
        if (before.IsLbp)
        {
            var after = existing.PriceUnit;
            await StorePrices.ChangeMenuAsync(db, price => after.Convert(price, before), ct);
            await StorePrices.ChangeOpenOrdersAsync(db, price => after.Convert(price, before), ct);
        }
        await StorePrices.SaveAsync(db, ct);
        return true;
    }

    public async Task<List<ExchangeRateChange>> GetRateHistoryAsync(int take = 20, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.ExchangeRateChanges.AsNoTracking().Include(c => c.User)
            .OrderByDescending(c => c.ChangedAt).Take(take).ToListAsync(ct);
    }

    /// <summary>
    /// Picks up a rate or LBP setting changed on another till. Cheap (one row, five columns), so it can run on a timer.
    /// Returns true and raises <see cref="SettingsChanged"/> when something changed.
    /// </summary>
    public async Task<bool> RefreshCurrencyAsync(CancellationToken ct = default)
    {
        if (_cached is null) return false;
        await using var db = await factory.CreateDbContextAsync(ct);
        var latest = await db.Settings.AsNoTracking().OrderBy(s => s.Id)
            .Select(s => new { s.LbpEnabled, s.LbpRate, s.LbpRounding, s.PriceCurrency, s.DisplayCurrency })
            .FirstOrDefaultAsync(ct);
        if (latest is null) return false;
        if ((latest.LbpEnabled, latest.LbpRate, latest.LbpRounding, latest.PriceCurrency, latest.DisplayCurrency) == Currency(_cached)) return false;

        _cached.LbpEnabled = latest.LbpEnabled;
        _cached.LbpRate = latest.LbpRate;
        _cached.LbpRounding = latest.LbpRounding;
        _cached.PriceCurrency = latest.PriceCurrency;
        _cached.DisplayCurrency = latest.DisplayCurrency;
        SettingsChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }
}
