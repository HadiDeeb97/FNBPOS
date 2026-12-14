namespace UniPos.Core.Entities;

public class User : Entity
{
    public string Username { get; set; } = "";
    public string FullName { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public UserRole Role { get; set; } = UserRole.Cashier;
    public bool IsActive { get; set; } = true;
    public bool MustChangePassword { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime? LastLoginAt { get; set; }

    /// <summary>A short code to switch to this user on a till somebody else is signed in at; null when they have none.</summary>
    public string? PinHash { get; set; }

    /// <summary>Wrong PINs since the last good sign-in; after a few, only the password works.</summary>
    public int PinFailures { get; set; }

    public bool HasPin => PinHash is not null;

    /// <summary>"en" or "ar"; null = whatever the sign-in screen was set to.</summary>
    public string? PreferredLanguage { get; set; }
}
