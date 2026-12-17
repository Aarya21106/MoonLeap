using MoonLeap.Core.Ui;
using MoonLeap.Platform.Windows.Ui;

namespace MoonLeap.TrayHost;

/// <summary>
/// Sends everything the notch is told to the Moon companion as well, so the companion follows the same states without any
/// change to the places that update the notch. A companion that fails never affects the notch.
/// </summary>
internal sealed class CompanionTee(INotch notch, CompanionWindow companion) : INotch
{
    public void Show(NotchKind kind, string title = "", string detail = "")
    {
        notch.Show(kind, title, detail);
        try { companion.Show(kind, kind == NotchKind.Listening ? "" : title); }
        catch (Exception) { /* the companion is decoration: never let it break a command */ }
    }

    public void SetLevel(float level)
    {
        notch.SetLevel(level);
        companion.SetLevel(level);
    }
}
