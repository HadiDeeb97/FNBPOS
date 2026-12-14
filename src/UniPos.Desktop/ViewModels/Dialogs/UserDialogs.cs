using UniPos.Core;
using UniPos.Core.Entities;
using UniPos.Core.Localization;
using UniPos.Data.Services;
using UniPos.Desktop.Infrastructure;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace UniPos.Desktop.ViewModels.Dialogs;

/// <summary>A person to press.</summary>
public sealed partial class UserChoice(User user, bool selected = false) : ObservableObject
{
    public User User { get; } = user;
    public string Name => User.FullName;
    public string RoleText => Loc.EnumText(User.Role);

    [ObservableProperty]
    public partial bool IsSelected { get; set; } = selected;
}

/// <summary>Who looks after an order.</summary>
public sealed partial class PickUserViewModel(IDialogService dialogs, IReadOnlyList<User> users, int? current) : DialogViewModelBase(dialogs)
{
    public override string Title => Loc.T("Orders.ServerTitle");
    public string Message => Loc.T("Orders.ServerPick");
    public IReadOnlyList<UserChoice> Users { get; } = users.Select(u => new UserChoice(u, u.Id == current)).ToList();
    public User? Chosen { get; private set; }

    [RelayCommand]
    private void Pick(UserChoice choice)
    {
        Chosen = choice.User;
        Close(true);
    }

    [RelayCommand]
    private void Cancel() => Close(false);
}

/// <summary>Somebody else takes over the till for a moment: press your name, type your PIN.</summary>
public sealed partial class SwitchUserViewModel(IDialogService dialogs, UserService users, int currentUserId) : DialogViewModelBase(dialogs)
{
    public override string Title => Loc.T("Pin.Switch");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNobody))]
    public partial List<UserChoice> Users { get; set; } = [];

    [ObservableProperty]
    public partial bool IsLoaded { get; set; }

    public bool HasNobody => IsLoaded && Users.Count == 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Dots))]
    public partial string Pin { get; set; } = "";

    /// <summary>The digits typed, hidden.</summary>
    public string Dots => new('●', Pin.Length);

    [ObservableProperty]
    public partial string? ErrorMessage { get; set; }

    public User? SwitchedTo { get; private set; }

    private UserChoice? Selected => Users.FirstOrDefault(u => u.IsSelected);

    public override async Task OnOpenedAsync()
    {
        try
        {
            Users = (await users.GetPinUsersAsync()).Where(u => u.Id != currentUserId).Select(u => new UserChoice(u)).ToList();
            if (Users.Count == 1) Users[0].IsSelected = true;
            IsLoaded = true;
            OnPropertyChanged(nameof(HasNobody));
        }
        catch (Exception ex)
        {
            ReportLoadError(Loc.T("Users.LoadFailed"), ex);
        }
    }

    [RelayCommand]
    private void Pick(UserChoice choice)
    {
        foreach (var u in Users) u.IsSelected = u == choice;
        Pin = "";
        ErrorMessage = null;
    }

    [RelayCommand]
    private void Digit(string digit)
    {
        if (Pin.Length < 8) Pin += digit;
        ErrorMessage = null;
    }

    [RelayCommand]
    private void Clear() => Pin = "";

    [RelayCommand]
    private void Back() => Pin = Pin.Length == 0 ? "" : Pin[..^1];

    [RelayCommand]
    private async Task EnterAsync()
    {
        if (Selected is not { } who)
        {
            ErrorMessage = Loc.T("Pin.SwitchHint");
            return;
        }
        if (Pin.Length == 0) return;
        var pin = Pin;
        Pin = "";
        User? user = null;
        if (!await RunAsync(async () => user = await users.AuthenticatePinAsync(who.User.Id, pin))) return;
        if (user is null)
        {
            ErrorMessage = Loc.T("Pin.Wrong");
            return;
        }
        SwitchedTo = user;
        Close(true);
    }

    [RelayCommand]
    private void Cancel() => Close(false);
}

/// <summary>Set or remove your own PIN.</summary>
public sealed partial class OwnPinViewModel(IDialogService dialogs, UserService users, Session session) : DialogViewModelBase(dialogs)
{
    public override string Title => Loc.T("Pin.Change");
    public string Hint { get; } = Loc.T("Pin.Hint", UserService.MinPinLength(session.User.Role));

    public string Password { get; set; } = "";
    public string Pin { get; set; } = "";

    [RelayCommand]
    private Task SaveAsync() => RunAsync(async () =>
    {
        await users.SetOwnPinAsync(session.User.Id, Password, Pin);
        Close(true);
    });

    [RelayCommand]
    private void Cancel() => Close(false);
}
