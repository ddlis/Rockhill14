using System.Numerics;
using Content.Client.UserInterface.Systems.Actions.Controls;
using Content.Client.UserInterface.Systems.Alerts.Widgets;
using Content.Client.UserInterface.Systems.Chat.Widgets;
using Content.Client.UserInterface.Controls;
using Content.Client.UserInterface.Systems.Rockhill;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace Content.Client.UserInterface.Screens;

/// <summary>
///     Screens that are considered to be 'in-game'.
/// </summary>
public abstract class InGameScreen : UIScreen
{
    public Action<Vector2>? OnChatResized;

    public abstract ChatBox ChatBox { get; }

    public abstract void SetChatSize(Vector2 size);

    protected static void InstallRockhillDock(LayoutContainer host, LayoutContainer world, MainViewport viewport,
        AlertsUI alerts, ActionButtonContainer actions, BoxContainer topLeft)
    {
        var rail = new RockhillRail();
        rail.DockTo(host, world, viewport.Viewport);
        var panel = rail.FindControl<ScrollContainer>("RailPanel");
        alerts.RockhillRailPanel = panel;
        var survival = new BoxContainer
        {
            Name = "RockhillSurvivalStatuses",
            HorizontalAlignment = HAlignment.Left,
            Margin = new Thickness(-4, -4, 0, 4),
        };
        topLeft.AddChild(survival);
        survival.SetPositionInParent(0);
        var conditions = new BoxContainer { Name = "RockhillConditionStatuses" };
        world.AddChild(conditions);
        LayoutContainer.SetAnchorAndMarginPreset(conditions, LayoutContainer.LayoutPreset.BottomRight, margin: 10);
        LayoutContainer.SetGrowHorizontal(conditions, LayoutContainer.GrowDirection.Begin);
        LayoutContainer.SetGrowVertical(conditions, LayoutContainer.GrowDirection.Begin);
        alerts.RockhillSurvival = survival;
        alerts.RockhillConditions = conditions;
        actions.RockhillRailPanel = panel;
    }
}
