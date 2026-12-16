using System.Collections.ObjectModel;
using System.Globalization;
using UniPos.Core;
using UniPos.Core.Entities;
using UniPos.Core.Localization;
using UniPos.Core.Menu;
using UniPos.Core.Pricing;
using UniPos.Data.Services;
using UniPos.Desktop.Converters;
using UniPos.Desktop.Infrastructure;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace UniPos.Desktop.ViewModels;

/// <summary>Something to tick: a day, or a category.</summary>
public sealed partial class TickBox<T>(T value, string name) : ObservableObject
{
    public T Value { get; } = value;
    public string Name { get; } = name;

    [ObservableProperty]
    public partial bool IsChecked { get; set; }
}

/// <summary>A rule in the list on the left.</summary>
public sealed record TimeRuleRow(TimeRule Rule)
{
    public string Name => Rule.Name;
    public string What => Rule.Kind switch
    {
        TimeRuleKind.PercentOff => Loc.T("TimeRules.PercentOffText", Rule.Value),
        TimeRuleKind.FixedPrice => Loc.T("TimeRules.FixedPriceText", CurrencyFormat.Typed.Format(Rule.Value)),
        _ => Loc.EnumText(Rule.Kind),
    };

    public string When => (Rule.Days == WeekDays.All ? Loc.T("TimeRules.EveryDay") : string.Join(" ", TimeRulesViewModel.Week.Where(d => Rule.Days.HasFlag(d)).Select(TimeRulesViewModel.ShortDay)))
                          + " · " + TimeRules.Hours(Rule);
    public string Covers => string.Join(", ", Rule.Targets.Select(t => t.Category?.Name ?? t.Product?.Name).OfType<string>().Order(StringComparer.CurrentCulture));
    public bool IsRunning => TimeRules.IsRunning(Rule, DateTime.Now);
}

/// <summary>
/// Happy hours (a percentage off or a fixed price) and time menus (only served at certain hours): which days, which hours,
/// and for which categories and items.
/// </summary>
public sealed partial class TimeRulesViewModel(IDialogService dialogs, TimeRuleService rules, CategoryService categories, ProductService products)
    : ViewModelBase(dialogs), IPageViewModel
{
    internal static readonly WeekDays[] Week =
        [WeekDays.Monday, WeekDays.Tuesday, WeekDays.Wednesday, WeekDays.Thursday, WeekDays.Friday, WeekDays.Saturday, WeekDays.Sunday];

    /// <summary>"Mon", in the screen's language.</summary>
    internal static string ShortDay(WeekDays day) => new DateTime(2024, 1, 1 + Array.IndexOf(Week, day)).ToString("ddd", CultureInfo.GetCultureInfo(Loc.Language)); // 1 January 2024 was a Monday

    public string Title => Loc.T("Nav.TimeRules");

    [ObservableProperty]
    public partial List<TimeRuleRow> Rules { get; set; } = [];

    [ObservableProperty]
    public partial TimeRuleRow? SelectedRule { get; set; }

    // The form on the right.
    private int _editingId;

    [ObservableProperty] public partial string Name { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasValue), nameof(ValueLabel), nameof(KindHint), nameof(ValueText))]
    public partial TimeRuleKind Kind { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ValueText))]
    public partial decimal Value { get; set; }

    /// <summary>The value as typed: a percentage, or a price in the currency the store types prices in.</summary>
    public string ValueText
    {
        get => _badValue ?? (Kind == TimeRuleKind.FixedPrice ? CurrencyFormat.Typed.Text(Value) : Value.ToString("0.##", CultureInfo.InvariantCulture));
        set
        {
            var ok = Kind == TimeRuleKind.FixedPrice ? CurrencyFormat.Typed.TryParse(value, out var typed) : PriceRules.TryParsePrice(value, out typed);
            _badValue = ok ? null : value;
            if (ok) Value = typed;
            OnPropertyChanged();
        }
    }

    /// <summary>What was typed when it isn't a number: it stays in the box, and can't be saved.</summary>
    private string? _badValue;

    // 20 percent is not a price of 20: start again, rather than leave a price nobody typed.
    partial void OnKindChanged(TimeRuleKind oldValue, TimeRuleKind newValue)
    {
        _badValue = null;
        if (CurrencyFormat.Typed.IsLbp && (oldValue == TimeRuleKind.FixedPrice) != (newValue == TimeRuleKind.FixedPrice)) Value = 0;
    }

    [ObservableProperty] public partial bool AllDay { get; set; }
    [ObservableProperty] public partial string StartText { get; set; } = "";
    [ObservableProperty] public partial string EndText { get; set; } = "";
    [ObservableProperty] public partial bool IsActive { get; set; } = true;

    public IReadOnlyList<TimeRuleKind> Kinds { get; } = Enum.GetValues<TimeRuleKind>();
    public bool HasValue => Kind != TimeRuleKind.OnlyThen;
    public string ValueLabel => Kind == TimeRuleKind.FixedPrice ? Loc.T("TimeRules.FixedPrice") + CurrencyFormat.PriceSuffix : Loc.T("TimeRules.Percent");
    public string KindHint => Loc.T($"TimeRules.Hint.{Kind}");

    public IReadOnlyList<TickBox<WeekDays>> Days { get; } = Week.Select(d => new TickBox<WeekDays>(d, ShortDay(d))).ToList();

    [ObservableProperty]
    public partial List<TickBox<int>> Categories { get; set; } = [];

    /// <summary>The items covered by themselves, and the menu to add one from.</summary>
    public ObservableCollection<ItemChoice> Items { get; } = [];

    [ObservableProperty]
    public partial List<ItemChoice> Menu { get; set; } = [];

    [ObservableProperty]
    public partial ItemChoice? ItemToAdd { get; set; }

    public async Task OnNavigatedToAsync() => await LoadAsync();

    partial void OnSelectedRuleChanged(TimeRuleRow? value)
    {
        if (value is not null) Edit(value.Rule);
    }

    private void Edit(TimeRule? rule)
    {
        _editingId = rule?.Id ?? 0;
        _badValue = null;
        Name = rule?.Name ?? "";
        Kind = rule?.Kind ?? TimeRuleKind.PercentOff;
        Value = rule?.Value ?? 0;
        IsActive = rule?.IsActive ?? true;
        AllDay = rule is not null && rule.StartMinute == rule.EndMinute;
        StartText = TimeRules.Clock(AllDay ? 0 : rule?.StartMinute ?? 17 * 60);
        EndText = TimeRules.Clock(AllDay ? 0 : rule?.EndMinute ?? 19 * 60);
        foreach (var day in Days) day.IsChecked = (rule?.Days ?? WeekDays.All).HasFlag(day.Value);
        foreach (var category in Categories) category.IsChecked = rule?.Targets.Any(t => t.CategoryId == category.Value) ?? false;
        Items.Clear();
        foreach (var target in rule?.Targets.Where(t => t.ProductId is not null) ?? [])
            Items.Add(new ItemChoice(target.ProductId!.Value, target.Product?.Name ?? "", target.Product?.IsCombo ?? false));
        ItemToAdd = null;
    }

    private async Task LoadAsync(int? selectId = null)
    {
        try
        {
            Categories = (await categories.GetAllAsync()).Select(c => new TickBox<int>(c.Id, c.Name)).ToList();
            Menu = await products.GetChoicesAsync();
            Rules = (await rules.GetAllAsync()).Select(r => new TimeRuleRow(r)).ToList();
            SelectedRule = Rules.FirstOrDefault(r => r.Rule.Id == (selectId ?? _editingId)) ?? Rules.FirstOrDefault();
            if (SelectedRule is null) Edit(null);
        }
        catch (Exception ex)
        {
            ReportLoadError(Loc.T("TimeRules.LoadFailed"), ex);
        }
    }

    [RelayCommand]
    private void New()
    {
        SelectedRule = null;
        Edit(null);
    }

    [RelayCommand]
    private void AddItem()
    {
        if (ItemToAdd is not { } item) return;
        if (Items.All(i => i.Id != item.Id)) Items.Add(item);
        ItemToAdd = null;
    }

    [RelayCommand]
    private void RemoveItem(ItemChoice? item)
    {
        if (item is not null) Items.Remove(item);
    }

    [RelayCommand]
    private Task SaveAsync() => RunAsync(async () =>
    {
        if (HasValue && _badValue is not null) throw new BusinessRuleException(Loc.T("Prompt.InvalidNumber"));
        AddItem(); // one chosen but not added yet was meant to be
        var targets = Categories.Where(c => c.IsChecked).Select(c => new TimeRuleTarget { CategoryId = c.Value })
            .Concat(Items.Select(i => new TimeRuleTarget { ProductId = i.Id })).ToList();
        // A category switched off isn't listed, but it stays covered.
        if (SelectedRule?.Rule is { } before)
            targets.AddRange(before.Targets.Where(t => t.CategoryId is { } id && Categories.All(c => c.Value != id)).Select(t => new TimeRuleTarget { CategoryId = t.CategoryId }));

        var start = AllDay ? 0 : ParseTime(StartText);
        var end = AllDay ? 0 : ParseTime(EndText);
        if (!AllDay && start == end) throw new BusinessRuleException(Loc.T("TimeRules.SameTimes"));
        var saved = await rules.SaveAsync(new TimeRule
        {
            Id = _editingId, Name = Name ?? "", Kind = Kind, Value = Value, IsActive = IsActive,
            Days = Days.Where(d => d.IsChecked).Aggregate(WeekDays.None, (all, d) => all | d.Value),
            StartMinute = start, EndMinute = end,
            Targets = targets,
        });
        _editingId = saved.Id;
        await LoadAsync(saved.Id);
        Dialogs.Toast(Loc.T("Common.Saved"));
    });

    [RelayCommand]
    private Task DeleteAsync() => RunAsync(async () =>
    {
        if (SelectedRule is not { } row || _editingId == 0 || !Dialogs.Confirm(Loc.T("TimeRules.DeleteConfirm", row.Name))) return;
        await rules.DeleteAsync(row.Rule.Id);
        _editingId = 0;
        await LoadAsync();
    });

    /// <summary>"17:30", "5:30 PM", "17" or "5 pm": however the PC writes times, and the usual short forms.</summary>
    internal static int ParseTime(string? text)
    {
        var t = (text ?? "").Trim();
        if (int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out var hour)) t = $"{hour}:00";
        foreach (var culture in new[] { CultureInfo.CurrentCulture, CultureInfo.InvariantCulture })
            if (TimeOnly.TryParse(t, culture, DateTimeStyles.AllowWhiteSpaces, out var time))
                return time.Hour * 60 + time.Minute;
        throw new BusinessRuleException(Loc.T("TimeRules.BadTime", t));
    }
}
