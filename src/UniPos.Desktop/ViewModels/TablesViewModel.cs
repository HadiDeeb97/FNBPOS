using System.Collections.ObjectModel;
using UniPos.Core;
using UniPos.Core.Entities;
using UniPos.Core.Localization;
using UniPos.Core.Security;
using UniPos.Data.Services;
using UniPos.Desktop.Converters;
using UniPos.Desktop.Infrastructure;
using UniPos.Desktop.ViewModels.Dialogs;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace UniPos.Desktop.ViewModels;

/// <summary>A table on the floor plan, with who sits at it now.</summary>
public sealed partial class TableTile : ObservableObject
{
    public TableTile(DiningTable table)
    {
        Id = table.Id;
        Name = table.Name;
        Seats = table.Seats;
        Shape = table.Shape;
        X = table.X;
        Y = table.Y;
    }

    /// <summary>0 for a table not saved yet.</summary>
    public int Id { get; }

    [ObservableProperty]
    public partial string Name { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Width), nameof(Height), nameof(SeatsText), nameof(Corner))]
    public partial int Seats { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Width), nameof(Height), nameof(Corner))]
    public partial TableShape Shape { get; set; }

    [ObservableProperty]
    public partial int X { get; set; }

    [ObservableProperty]
    public partial int Y { get; set; }

    /// <summary>Being edited, moved or joined.</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>The bills open at it; more than one when the bill was split.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy), nameof(IsBillPrinted), nameof(StatusText), nameof(TotalText), nameof(GuestsText), nameof(ServerText), nameof(HeldText))]
    public partial IReadOnlyList<OpenOrderRow> Orders { get; set; } = [];

    public int Width => ToTable().Width;
    public int Height => ToTable().Height;
    public System.Windows.CornerRadius Corner => new(Shape == TableShape.Round ? Width / 2.0 : 16);

    public bool IsBusy => Orders.Count > 0;

    /// <summary>Every bill of the table is printed: they are about to pay.</summary>
    public bool IsBillPrinted => IsBusy && Orders.All(o => o.Order.BillPrintedAt is not null);

    public string SeatsText => Loc.T("Tables.SeatsShort", Seats);

    /// <summary>"45 min" since they sat down; "Free" otherwise.</summary>
    public string StatusText => !IsBusy ? Loc.T("Tables.Free") : Elapsed(DateTime.Now - Orders.Min(o => o.Order.OpenedAt));
    public string TotalText => IsBusy ? CurrencyFormat.Shown.Total(Orders.Sum(o => o.Total)) : "";
    public string GuestsText => IsBusy && Orders.Select(o => o.Order.Guests).FirstOrDefault(g => g is not null) is { } n ? $"{n}/{Seats}" : "";
    public string ServerText => IsBusy ? Orders[0].Order.Server?.FullName ?? "" : "";

    /// <summary>"Main on hold", so nobody forgets to fire it; empty when nothing waits.</summary>
    public string HeldText => Orders.Select(o => o.Order.NextHeldCourse).Where(c => c is not null).Min() is { } course
        ? Loc.T("Tables.HeldCourse", Loc.EnumText(course)) : "";

    /// <summary>The minutes go on without anything else changing.</summary>
    public void Tick() => OnPropertyChanged(nameof(StatusText));

    private static string Elapsed(TimeSpan time) => time.TotalMinutes < 60
        ? Loc.T("Tables.Minutes", Math.Max(0, (int)time.TotalMinutes))
        : Loc.T("Tables.Hours", (int)time.TotalHours, time.Minutes);

    public DiningTable ToTable() => new() { Id = Id, Name = Name ?? "", Seats = Seats, Shape = Shape, X = X, Y = Y };

    /// <summary>Puts it there, on a grid and inside the plan, so tables line up easily.</summary>
    public void MoveTo(double x, double y)
    {
        const int grid = 10;
        X = (int)Math.Round(Math.Clamp(x, 0, DiningTable.PlanWidth - Width) / grid) * grid;
        Y = (int)Math.Round(Math.Clamp(y, 0, DiningTable.PlanHeight - Height) / grid) * grid;
    }
}

/// <summary>An area (Inside, Terrace) and its tables.</summary>
public sealed partial class AreaTab(int id, string name) : ObservableObject
{
    public int Id { get; } = id;

    [ObservableProperty]
    public partial string Name { get; set; } = name;

    public ObservableCollection<TableTile> Tables { get; } = [];

    /// <summary>Tables with guests, next to the area's name.</summary>
    [ObservableProperty]
    public partial int BusyCount { get; set; }
}

public enum FloorMode
{
    /// <summary>Pressing a table opens its order, or seats guests at it.</summary>
    Use,
    MoveFrom,
    MoveTo,
    MergeFrom,
    MergeInto,
    Edit,
}

/// <summary>
/// The floor plan: which tables are free, busy or about to pay. Pressing one opens its order on the register; tables can be
/// moved and joined, and a manager arranges the plan itself.
/// </summary>
public sealed partial class TablesViewModel(
    IDialogService dialogs, FloorPlanService plan, OrderService orders, SalesViewModel register, Session session, INavigationService navigation)
    : ViewModelBase(dialogs), IPageViewModel
{
    public string Title => Loc.T("Nav.Tables");
    public int PlanWidth => DiningTable.PlanWidth;
    public int PlanHeight => DiningTable.PlanHeight;
    public TableShape[] Shapes { get; } = Enum.GetValues<TableShape>();

    public ObservableCollection<AreaTab> Areas { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial AreaTab? SelectedArea { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditing), nameof(IsUsing), nameof(ModeText), nameof(IsChoosing), nameof(CanEdit))]
    public partial FloorMode Mode { get; private set; }

    /// <summary>The table being edited, or the one that moves or joins another.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection), nameof(ModeText))]
    public partial TableTile? Selected { get; private set; }

    public bool HasSelection => Selected is not null;
    public bool IsEditing => Mode == FloorMode.Edit;
    public bool IsUsing => Mode == FloorMode.Use;

    /// <summary>Waiting for a table to be pressed, to move or join it.</summary>
    public bool IsChoosing => !IsEditing && !IsUsing;
    public bool CanManage => session.Can(Permission.ManageTables);
    public bool CanEdit => CanManage && IsUsing;
    public bool IsEmpty => SelectedArea is null || SelectedArea.Tables.Count == 0;
    public string EmptyText => Loc.T(CanManage ? "Tables.EmptyManager" : "Tables.Empty");

    public string ModeText => Mode switch
    {
        FloorMode.MoveFrom => Loc.T("Tables.MoveFrom"),
        FloorMode.MoveTo => Loc.T("Tables.MoveTo", Selected?.Name ?? ""),
        FloorMode.MergeFrom => Loc.T("Tables.MergeFrom"),
        FloorMode.MergeInto => Loc.T("Tables.MergeInto", Selected?.Name ?? ""),
        FloorMode.Edit => Loc.T("Tables.EditHint"),
        _ => "",
    };

    public string BusyText
    {
        get
        {
            var tables = Areas.SelectMany(a => a.Tables).ToList();
            return tables.Count == 0 ? "" : Loc.T("Tables.Busy", tables.Count(t => t.IsBusy), tables.Count);
        }
    }

    /// <summary>This PC opens on the floor plan after signing in (the waiters' till).</summary>
    public bool StartHere
    {
        get => LocalPreferences.Current.StartOnTables;
        set
        {
            LocalPreferences.Current.StartOnTables = value;
            LocalPreferences.Current.Save();
            OnPropertyChanged();
        }
    }

    public async Task OnNavigatedToAsync()
    {
        if (IsEditing) return; // the manager went to look at something else: the plan being arranged stays as it is
        SetMode(FloorMode.Use);
        OnPropertyChanged(nameof(CanManage));
        await RefreshAsync();
    }

    /// <summary>Also run every few seconds while the plan is on screen, so it follows what other tills do.</summary>
    [RelayCommand]
    public async Task RefreshAsync()
    {
        if (IsEditing || IsBusy) return;
        try
        {
            await LoadAsync();
        }
        catch (Exception ex)
        {
            ReportLoadError(Loc.T("Tables.LoadFailed"), ex);
        }
    }

    /// <summary>The same without a message when the database is away for a moment: the next one tries again.</summary>
    public async Task RefreshQuietlyAsync()
    {
        if (IsEditing || IsBusy) return;
        try { await LoadAsync(); } catch { /* shown as it was */ }
    }

    private async Task LoadAsync()
    {
        var areas = await plan.GetAreasAsync();
        var open = (await orders.GetOpenAsync(session.TillId)).Where(o => o.Order.TableId is not null).ToLookup(o => o.Order.TableId!.Value);
        if (IsEditing) return; // editing started while it loaded

        // The same tables as before are kept and only told who sits there, so the plan doesn't flicker.
        if (!SamePlan(areas))
        {
            var area = SelectedArea?.Id;
            Areas.Clear();
            foreach (var a in areas)
            {
                var tab = new AreaTab(a.Id, a.Name);
                foreach (var t in a.Tables) tab.Tables.Add(new TableTile(t));
                Areas.Add(tab);
            }
            SelectedArea = Areas.FirstOrDefault(a => a.Id == area) ?? Areas.FirstOrDefault();
        }
        foreach (var tab in Areas)
        {
            foreach (var tile in tab.Tables)
            {
                var rows = open[tile.Id].ToList();
                if (rows.Count > 0 || tile.Orders.Count > 0) tile.Orders = rows;
                tile.Tick();
            }
            tab.BusyCount = tab.Tables.Count(t => t.IsBusy);
        }
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(BusyText));
    }

    private bool SamePlan(List<DiningArea> areas) =>
        areas.Select(a => (a.Id, a.Name)).SequenceEqual(Areas.Select(a => (a.Id, a.Name)))
        && areas.SelectMany(a => a.Tables.Select(t => (a.Id, t.Id, t.Name, t.Seats, t.Shape, t.X, t.Y)))
            .SequenceEqual(Areas.SelectMany(a => a.Tables.Select(t => (a.Id, t.Id, t.Name, t.Seats, t.Shape, t.X, t.Y))));

    private void SetMode(FloorMode mode, TableTile? selected = null)
    {
        if (Selected is { } old) old.IsSelected = false;
        Selected = selected;
        if (selected is not null) selected.IsSelected = true;
        Mode = mode;
    }

    // ---- Pressing a table ---------------------------------------------------------------------------

    [RelayCommand]
    private async Task PressAsync(TableTile? tile)
    {
        if (tile is null || IsBusy) return;
        switch (Mode)
        {
            case FloorMode.Use:
                await OpenTableAsync(tile);
                break;
            case FloorMode.Edit:
                SetMode(FloorMode.Edit, tile);
                break;
            case FloorMode.MoveFrom or FloorMode.MergeFrom when !tile.IsBusy:
                Dialogs.Toast(Loc.T("Tables.PressBusy"), ToastKind.Info);
                break;
            case FloorMode.MoveFrom:
                SetMode(FloorMode.MoveTo, tile);
                break;
            case FloorMode.MergeFrom:
                SetMode(FloorMode.MergeInto, tile);
                break;
            case FloorMode.MoveTo when tile != Selected:
                await MoveToAsync(Selected!, tile);
                break;
            case FloorMode.MergeInto when tile != Selected:
                await MergeIntoAsync(Selected!, tile);
                break;
        }
    }

    /// <summary>Guests for a free table, then the register; the order of a busy one (or which of its bills).</summary>
    private async Task OpenTableAsync(TableTile tile)
    {
        if (!tile.IsBusy)
        {
            if (Dialogs.PromptInt(tile.Name, Loc.T("Orders.GuestsPrompt"), tile.Seats) is not { } guests) return;
            if (guests is < 1 or > 500)
            {
                Dialogs.Warning(Loc.T("Err.Guests"));
                return;
            }
            if (!register.CanReplaceCart()) return;
            register.StartTable(tile.ToTable(), guests);
            await navigation.NavigateToAsync<SalesViewModel>();
            return;
        }

        var id = tile.Orders[0].Order.Id;
        if (tile.Orders.Count > 1)
        {
            var picker = new OpenOrdersViewModel(Dialogs, orders, session.TillId, tile.Id, Loc.T("Tables.ChooseBill", tile.Name));
            if (!Dialogs.ShowDialog(picker) || picker.ChosenId is not { } chosen) return;
            id = chosen;
        }
        if (!register.CanReplaceCart()) return;
        if (await register.OpenOrderAsync(id)) await navigation.NavigateToAsync<SalesViewModel>();
        else await RefreshAsync(); // paid or moved a moment ago
    }

    // ---- Move and join ------------------------------------------------------------------------------

    [RelayCommand]
    private void Move() => SetMode(FloorMode.MoveFrom);

    [RelayCommand]
    private void Merge() => SetMode(FloorMode.MergeFrom);

    [RelayCommand]
    private void Cancel() => SetMode(FloorMode.Use);

    private async Task MoveToAsync(TableTile from, TableTile to)
    {
        if (to.IsBusy)
        {
            Dialogs.Warning(Loc.T("Err.TableBusy", to.Name));
            return;
        }
        IReadOnlyList<int> tickets = [];
        var moved = await RunAsync(async () => tickets = await orders.MoveTableAsync(from.Id, to.Id, session.User.Id, session.TillId));
        SetMode(FloorMode.Use);
        if (moved)
        {
            Dialogs.Toast(Loc.T("Tables.Moved", from.Name, to.Name));
            await register.PrintTicketsAsync(tickets);
        }
        await RefreshAsync();
    }

    private async Task MergeIntoAsync(TableTile from, TableTile into)
    {
        if (!into.IsBusy)
        {
            Dialogs.Toast(Loc.T("Tables.PressBusy"), ToastKind.Info);
            return;
        }
        if (!Dialogs.Confirm(Loc.T("Tables.MergeConfirm", from.Name, into.Name), Loc.T("Tables.Merge"))) return;
        OrderResult? result = null;
        var merged = await RunAsync(async () => result = await orders.MergeTablesAsync(from.Id, into.Id, session.User.Id, session.TillId));
        SetMode(FloorMode.Use);
        if (merged && result is not null)
        {
            Dialogs.Toast(Loc.T("Tables.Merged", from.Name, into.Name));
            await register.PrintTicketsAsync(result.TicketIds);
        }
        await RefreshAsync();
    }

    // ---- Arranging the plan (managers) ----------------------------------------------------------------

    [RelayCommand]
    private async Task EditAsync()
    {
        if (!CanEdit) return;
        await RefreshAsync(); // start from the plan as saved
        SetMode(FloorMode.Edit);
    }

    [RelayCommand]
    private async Task DiscardEditAsync()
    {
        if (!Dialogs.Confirm(Loc.T("Tables.DiscardEdit"))) return;
        Areas.Clear();
        SetMode(FloorMode.Use);
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task SavePlanAsync()
    {
        var areas = Areas.Select(a => new DiningArea { Id = a.Id, Name = a.Name, Tables = a.Tables.Select(t => t.ToTable()).ToList() }).ToList();
        if (!await RunAsync(() => plan.SaveAsync(areas, session.User.Id))) return;
        Dialogs.Toast(Loc.T("Tables.Saved"));
        var shown = SelectedArea?.Name;
        Areas.Clear(); // loaded again with the ids of the new tables
        SetMode(FloorMode.Use);
        await RefreshAsync();
        SelectedArea = Areas.FirstOrDefault(a => a.Name == shown) ?? SelectedArea;
    }

    [RelayCommand]
    private void AddArea()
    {
        if (Dialogs.Prompt(Loc.T("Tables.AddArea"), Loc.T("Tables.AreaNamePrompt"))?.Trim() is not { Length: > 0 } name) return;
        var area = new AreaTab(0, name);
        Areas.Add(area);
        SelectedArea = area;
        SetMode(FloorMode.Edit);
    }

    [RelayCommand]
    private void RenameArea()
    {
        if (SelectedArea is not { } area) return;
        if (Dialogs.Prompt(Loc.T("Tables.RenameArea"), Loc.T("Tables.AreaNamePrompt"), area.Name)?.Trim() is { Length: > 0 } name) area.Name = name;
    }

    [RelayCommand]
    private void RemoveArea()
    {
        if (SelectedArea is not { } area) return;
        if (area.Tables.Count > 0)
        {
            Dialogs.Warning(Loc.T("Tables.AreaNotEmpty", area.Name));
            return;
        }
        Areas.Remove(area);
        SelectedArea = Areas.FirstOrDefault();
    }

    /// <summary>A new table in the first free spot, with the next number.</summary>
    [RelayCommand]
    private void AddTable()
    {
        if (SelectedArea is null)
        {
            var first = new AreaTab(0, Loc.T("Tables.DefaultArea"));
            Areas.Add(first);
            SelectedArea = first;
        }
        var names = Areas.SelectMany(a => a.Tables).Select(t => t.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var number = 1;
        while (names.Contains(Loc.T("Tables.DefaultName", number))) number++;
        var tile = new TableTile(new DiningTable { Name = Loc.T("Tables.DefaultName", number), Seats = Selected?.Seats ?? 4, Shape = Selected?.Shape ?? TableShape.Square });
        var (x, y) = FreeSpot(SelectedArea!, tile);
        tile.MoveTo(x, y);
        SelectedArea!.Tables.Add(tile);
        OnPropertyChanged(nameof(IsEmpty));
        SetMode(FloorMode.Edit, tile);
    }

    private static (int X, int Y) FreeSpot(AreaTab area, TableTile tile)
    {
        const int gap = 30;
        for (var y = gap; y + tile.Height <= DiningTable.PlanHeight; y += 40)
            for (var x = gap; x + tile.Width <= DiningTable.PlanWidth; x += 40)
                if (area.Tables.All(t => x + tile.Width + gap <= t.X || t.X + t.Width + gap <= x || y + tile.Height + gap <= t.Y || t.Y + t.Height + gap <= y))
                    return (x, y);
        return (gap, gap);
    }

    [RelayCommand]
    private void RemoveTable()
    {
        if (Selected is not { } tile || SelectedArea is not { } area) return;
        if (tile.IsBusy)
        {
            Dialogs.Warning(Loc.T("Err.TableHasOrder", tile.Name));
            return;
        }
        area.Tables.Remove(tile);
        OnPropertyChanged(nameof(IsEmpty));
        SetMode(FloorMode.Edit);
    }
}
