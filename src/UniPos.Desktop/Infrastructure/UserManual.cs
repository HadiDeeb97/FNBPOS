using System.Diagnostics;
using System.IO;
using UniPos.Core.Localization;

namespace UniPos.Desktop.Infrastructure;

/// <summary>The user manual that comes with the program: one PDF per language, in the Manual folder next to UniPOS.exe.</summary>
public static class UserManual
{
    /// <summary>Opens the manual in the language on screen, in the PC's own PDF viewer.</summary>
    public static void Open(IDialogService dialogs)
    {
        var file = Path.Combine(AppContext.BaseDirectory, "Manual", $"UniPOS-Manual-{Loc.Language}.pdf");
        if (!File.Exists(file))
        {
            // Somebody copied UniPOS.exe without the rest of the release.
            dialogs.Warning(Loc.T("Shell.ManualMissing", file));
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo(file) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            dialogs.Error(Loc.T("Shell.ManualOpenFailed"), ex);
        }
    }
}
