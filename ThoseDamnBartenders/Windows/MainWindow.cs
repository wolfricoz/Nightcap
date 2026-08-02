using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using ThoseDamnBartenders.Services;
using ThoseDamnBartenders.Windows.Tabs;

namespace ThoseDamnBartenders.Windows;

public enum BartenderTab
{
    Menu,
    Orders,
    Tips,
    Macros,
    Schedule,
    Announcer,
    Settings,
}

public sealed class MainWindow : Window, IDisposable
{
    private readonly MenuTab menuTab;
    private readonly OrdersTab ordersTab;
    private readonly TipsTab tipsTab;
    private readonly MacrosTab macrosTab;
    private readonly ScheduleTab scheduleTab;
    private readonly AnnouncerTab announcerTab;
    private readonly SettingsTab settingsTab;

    private readonly Action<Guid> switchProfile;

    /// <summary>Set by <see cref="SelectTab"/>; consumed by the next draw to force tab focus.</summary>
    private BartenderTab? pendingTab;

    public MainWindow(
        Ledger ledger,
        MacroRunner runner,
        AnnouncerService announcer,
        VenueClient venues,
        ShiftReminderService reminders,
        Action<Guid> switchProfile)
        : base("Those Damn Bartenders###TdbMain")
    {
        this.switchProfile = switchProfile;

        ordersTab = new OrdersTab(ledger, runner);
        menuTab = new MenuTab(runner, ordersTab.AddToOrder);
        tipsTab = new TipsTab(ledger);
        macrosTab = new MacrosTab(runner);
        scheduleTab = new ScheduleTab(venues, reminders);
        announcerTab = new AnnouncerTab(announcer);
        settingsTab = new SettingsTab(switchProfile);

        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(580, 420),
            MaximumSize = new Vector2(2400, 1800),
        };

        Size = new Vector2(880, 600);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public void Dispose() => settingsTab.Dispose();

    public void SelectTab(BartenderTab tab) => pendingTab = tab;

    public override void Draw()
    {
        DrawProfileBar();

        using var tabBar = ImRaii.TabBar("##TdbTabs");
        if (!tabBar) return;

        DrawTab(BartenderTab.Menu, "Menu", menuTab.Draw);
        DrawTab(BartenderTab.Orders, "Orders", ordersTab.Draw);
        DrawTab(BartenderTab.Tips, "Tips", tipsTab.Draw);
        DrawTab(BartenderTab.Macros, "Macros", macrosTab.Draw);
        DrawTab(BartenderTab.Schedule, "Schedule", scheduleTab.Draw);
        DrawTab(BartenderTab.Announcer, "Announcer", announcerTab.Draw);
        DrawTab(BartenderTab.Settings, "Settings", settingsTab.Draw);
    }

    /// <summary>
    /// A profile switcher, shown only when there is more than one — with a single venue it would
    /// be a permanent row of clutter for a choice that never changes.
    /// </summary>
    private void DrawProfileBar()
    {
        var profiles = Plugin.Config.Profiles;
        if (profiles.Count <= 1) return;

        var current = Math.Max(0, profiles.FindIndex(p => p.Id == Plugin.Config.ActiveProfileId));

        ImGui.SetNextItemWidth(220f);
        if (ImGui.Combo("##profile", ref current, string.Join('\0', profiles.Select(p => p.Name)) + '\0'))
            switchProfile(profiles[current].Id);

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Switch venue profile. Each keeps its own menu, macros, adverts and rota.");

        ImGui.SameLine();
        UiHelpers.TextColoured(UiHelpers.Muted, Plugin.Profile.VenueDisplayName);

        ImGui.Separator();
    }

    private void DrawTab(BartenderTab tab, string label, Action body)
    {
        var flags = ImGuiTabItemFlags.None;
        if (pendingTab == tab)
        {
            flags |= ImGuiTabItemFlags.SetSelected;
            pendingTab = null;
        }

        using var item = ImRaii.TabItem($"{label}###tab{tab}", flags);
        if (!item) return;

        using var child = ImRaii.Child($"##body{tab}", Vector2.Zero, false);
        if (!child) return;

        body();
    }
}
