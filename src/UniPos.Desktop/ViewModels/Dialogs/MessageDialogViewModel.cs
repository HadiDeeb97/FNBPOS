using UniPos.Core.Localization;
using UniPos.Desktop.Infrastructure;
using CommunityToolkit.Mvvm.Input;

namespace UniPos.Desktop.ViewModels.Dialogs;

public enum MessageKind
{
    Info,
    Warning,
    Error,
    Question,
}

/// <summary>Information, warning, error or yes/no question in the app's own style.</summary>
public sealed partial class MessageDialogViewModel(IDialogService dialogs, MessageKind kind, string title, string message, string? details = null)
    : DialogViewModelBase(dialogs)
{
    public override string Title { get; } = title;
    public MessageKind Kind { get; } = kind;
    public string Message { get; } = message;
    public string? Details { get; } = details;
    public bool IsQuestion => Kind == MessageKind.Question;

    public string Glyph => Kind switch
    {
        MessageKind.Warning => "",
        MessageKind.Error => "",
        MessageKind.Question => "",
        _ => "",
    };

    /// <summary>Button texts for a question with two named choices instead of Yes / No.</summary>
    public string? YesText { get; init; }
    public string? NoText { get; init; }

    public string PrimaryText => YesText ?? (IsQuestion ? Loc.T("Common.Yes") : Loc.T("Common.Ok"));
    public string SecondaryText => NoText ?? Loc.T("Common.No");

    /// <summary>One more button, apart from the others, which also closes the window; the caller then reads <see cref="ExtraChosen"/>.</summary>
    public string? ExtraText { get; init; }
    public bool ExtraChosen { get; private set; }

    [RelayCommand]
    private void ChooseExtra()
    {
        ExtraChosen = true;
        Close(false);
    }

    [RelayCommand]
    private void Accept() => Close(true);

    [RelayCommand]
    private void Decline() => Close(false);
}
