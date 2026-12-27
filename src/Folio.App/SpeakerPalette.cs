using System.Windows.Media;
using Folio.App.Ai;

namespace Folio.App;

internal static class SpeakerPalette
{
    internal static readonly Color RoleABack = Color.FromRgb(0xFF, 0xF8, 0xE7);
    internal static readonly Color RoleAInk = Color.FromRgb(0x7A, 0x4B, 0x00);
    internal static readonly Color RoleBBack = Color.FromRgb(0xE8, 0xF4, 0xFC);
    internal static readonly Color RoleBInk = Color.FromRgb(0x0B, 0x4F, 0x79);
    internal static readonly Color RoleCBack = Color.FromRgb(0xF3, 0xEC, 0xFA);
    internal static readonly Color RoleCInk = Color.FromRgb(0x5B, 0x3A, 0x8C);
    internal static readonly Color PersonBack = Color.FromRgb(0xEE, 0xF0, 0xF3);
    internal static readonly Color PersonInk = Color.FromRgb(0x1A, 0x23, 0x32);

    internal static Brush Background(RedTeamSpeaker speaker) => new SolidColorBrush(speaker switch
    {
        RedTeamSpeaker.User => PersonBack,
        RedTeamSpeaker.ModelA => RoleABack,
        RedTeamSpeaker.ModelC => RoleCBack,
        _ => RoleBBack,
    });

    internal static Brush Foreground(RedTeamSpeaker speaker) => new SolidColorBrush(speaker switch
    {
        RedTeamSpeaker.User => PersonInk,
        RedTeamSpeaker.ModelA => RoleAInk,
        RedTeamSpeaker.ModelC => RoleCInk,
        _ => RoleBInk,
    });

    internal static string Badge(RedTeamSpeaker speaker) => speaker switch
    {
        RedTeamSpeaker.ModelA => "A",
        RedTeamSpeaker.ModelB => "B",
        RedTeamSpeaker.ModelC => "C",
        _ => "",
    };
}
