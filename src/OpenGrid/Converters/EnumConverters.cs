using Avalonia.Data.Converters;
using OpenGrid.Models;

namespace OpenGrid.Converters;

public static class EnumConverters
{
    public static readonly FuncValueConverter<BassShakerEffectType, string> TelemetryInputToString = new(x => x.GetDisplayName());

    public static readonly FuncValueConverter<LedEffectType, string> LedEffectTypeToString = new(x => x.GetDisplayName());

    public static readonly FuncValueConverter<DashboardLaunchTrigger, string> DashboardLaunchTriggerToString =
        new(GetDashboardLaunchTriggerName);

    public static string GetDashboardLaunchTriggerName(DashboardLaunchTrigger trigger)
    {
        return trigger switch
        {
            DashboardLaunchTrigger.None => "None",
            DashboardLaunchTrigger.OnAppStart => "Application Start",
            DashboardLaunchTrigger.OnGameStart => "Game Start",
            DashboardLaunchTrigger.OnTelemetryConnected => "Game Connected",
            _ => throw new ArgumentOutOfRangeException(nameof(trigger), trigger, string.Empty),
        };
    }
}
