using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace ThoseDamnBartenders.Services;

/// <summary>
/// Dalamud service locator. Populated once from <c>PluginInterface.Create&lt;Svc&gt;()</c>
/// so the rest of the plugin can reach services without threading them through constructors.
/// </summary>
public class Svc
{
    [PluginService] public static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] public static ICommandManager Commands { get; private set; } = null!;
    [PluginService] public static IChatGui Chat { get; private set; } = null!;
    [PluginService] public static IFramework Framework { get; private set; } = null!;
    [PluginService] public static IPluginLog Log { get; private set; } = null!;
    [PluginService] public static IClientState ClientState { get; private set; } = null!;
    [PluginService] public static IObjectTable Objects { get; private set; } = null!;
    [PluginService] public static ICondition Condition { get; private set; } = null!;
    [PluginService] public static INotificationManager Notifications { get; private set; } = null!;
    [PluginService] public static IDtrBar DtrBar { get; private set; } = null!;
    [PluginService] public static IGameInteropProvider Interop { get; private set; } = null!;
    [PluginService] public static ISigScanner SigScanner { get; private set; } = null!;
    [PluginService] public static IDataManager Data { get; private set; } = null!;

    /// <summary>Used to notice gil arriving, so a tip handed over in a trade can be logged for you.</summary>
    [PluginService] public static IGameInventory Inventory { get; private set; } = null!;

    /// <summary>Used to tell whether the trade window is open.</summary>
    [PluginService] public static IGameGui GameGui { get; private set; } = null!;

    /// <summary>Best-effort guess at who a trade was with.</summary>
    [PluginService] public static ITargetManager Targets { get; private set; } = null!;
}
