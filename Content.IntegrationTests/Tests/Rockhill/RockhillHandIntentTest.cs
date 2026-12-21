using System.Linq;
using System.Numerics;
using System.Reflection;
using Content.Client.UserInterface.Screens;
using Content.Client.UserInterface.Systems.Rockhill;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.Rockhill;
using Content.Shared.CombatMode;
using Content.Shared.Input;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Interaction;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Movement.Pulling.Systems;
using Robust.Client.Input;
using Content.Shared.Rockhill;
using Content.Shared.Standing;
using Content.Shared.Stunnable;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Events;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillHandIntentTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [Test]
    public async Task NormalInteractionUsesSelectedEmptyHandModeWithOrWithoutCombat()
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        await RunSeconds(1.2f);
        await Server.WaitAssertion(() =>
        {
            var target = STarget!.Value;
            var targetPoint = SEntMan.GetCoordinates(TargetCoords);
            var actions = Server.System<RockhillHandIntentSystem>();
            var interact = Server.System<SharedInteractionSystem>();
            var combat = Server.System<SharedCombatModeSystem>();
            var damage = Server.System<DamageableSystem>();

            Assert.That(actions.TrySelect(SPlayer, (RockhillHandIntent) byte.MaxValue), Is.False);
            Assert.That(actions.TrySelect(SPlayer, RockhillHandIntent.Touch), Is.True);
            combat.SetInCombatMode(SPlayer, true);
            interact.UserInteraction(SPlayer, targetPoint, target);
            Assert.That(damage.GetAllDamage(target).GetTotal(), Is.EqualTo(FixedPoint2.Zero),
                "Touch must not become damage just because Combat is on.");

            Assert.That(actions.TrySelect(SPlayer, RockhillHandIntent.Punch), Is.True);
            combat.SetInCombatMode(SPlayer, false);
            interact.UserInteraction(SPlayer, targetPoint, target);
            Assert.That(damage.GetAllDamage(target).GetTotal(), Is.GreaterThan(FixedPoint2.Zero),
                "The selected empty-hand Punch should use regular melee without a blanket Combat gate.");
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ControlClickOnHumanoidDoesNothingAndNormalGrabAndObjectPullStillWork(bool combatMode)
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        var ctrl = new KeyEventArgs(Keyboard.Key.Control, false, false, true, false, false, 224);
        var previousEnabled = false;
        await Client.WaitPost(() =>
        {
            previousEnabled = InputManager.Enabled;
            InputManager.Enabled = true;
            InputManager.KeyDown(ctrl);
        });
        try
        {
            foreach (var intent in System.Enum.GetValues<RockhillHandIntent>())
            {
                await Server.WaitAssertion(() =>
                {
                    Server.System<SharedCombatModeSystem>().SetInCombatMode(SPlayer, combatMode);
                    Assert.That(Server.System<RockhillHandIntentSystem>().TrySelect(SPlayer, intent), Is.True);
                });
                await RunTicks(8);
                await PressKey(ContentKeyFunctions.TryPullObject);
                // Reproduce a duplicate ordinary Use command while the same physical Ctrl is held.
                await PressKey(EngineKeyFunctions.Use);
                await RunTicks(3);
                await Server.WaitAssertion(() =>
                {
                    Assert.That(Server.System<PullingSystem>().GetPulling(SPlayer), Is.Null);
                    Assert.That(Server.System<SharedHandsSystem>().GetActiveItem(SPlayer), Is.Null);
                    Assert.That(Server.System<DamageableSystem>().GetAllDamage(STarget!.Value).GetTotal(), Is.EqualTo(FixedPoint2.Zero));
                    Assert.That(Server.System<StandingStateSystem>().IsDown(STarget.Value), Is.False);
                });
            }
        }
        finally
        {
            await Client.WaitPost(() =>
            {
                InputManager.KeyUp(ctrl);
                InputManager.Enabled = previousEnabled;
            });
        }

        await Server.WaitAssertion(() =>
            Assert.That(Server.System<RockhillHandIntentSystem>().TrySelect(SPlayer, RockhillHandIntent.Grab), Is.True));
        await PressKey(EngineKeyFunctions.Use);
        await RunTicks(4);
        await Server.WaitAssertion(() => Assert.That(Server.System<PullingSystem>().IsRockhillGrapple(SPlayer, STarget!.Value), Is.True));
        await PressKey(ContentKeyFunctions.TryPullObject);
        await RunTicks(4);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<PullingSystem>().IsRockhillGrapple(SPlayer, STarget!.Value), Is.True);
            var grip = Server.System<SharedHandsSystem>().GetActiveItem(SPlayer)!.Value;
            Assert.That(Server.System<RockhillGrappleSystem>().Release(SPlayer, grip), Is.True);
        });

        await SpawnTarget("CrateGenericSteel");
        await PressKey(ContentKeyFunctions.TryPullObject);
        await RunTicks(4);
        await Server.WaitAssertion(() => Assert.That(Server.System<PullingSystem>().GetPulling(SPlayer), Is.EqualTo(STarget)));
    }

    [Test]
    public async Task TouchStartsARealStandWithoutHealingDamage()
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        await Server.WaitAssertion(() =>
        {
            var target = STarget!.Value;
            var stun = Server.System<SharedStunSystem>();
            Assert.That(stun.TryRockhillRest(target), Is.True);
            var actions = Server.System<RockhillHandIntentSystem>();
            Assert.That(actions.TrySelect(SPlayer, RockhillHandIntent.Touch), Is.True);
            Server.System<SharedInteractionSystem>().UserInteraction(SPlayer, SEntMan.GetCoordinates(TargetCoords), target);
            Assert.That(Server.System<StandingStateSystem>().IsDown(target), Is.True,
                "Assisting must not bypass the Rockhill rise animation and timing.");
        });
        await RunSeconds(2.4f);
        await Server.WaitAssertion(() =>
            Assert.That(Server.System<StandingStateSystem>().IsDown(STarget!.Value), Is.False));
    }

    [Test]
    public async Task ActiveTorsoGripChangesTheRailOnlyAfterNativeUpgrade()
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        var item = EntityUid.Invalid;
        await Server.WaitAssertion(() =>
        {
            var hands = Server.System<SharedHandsSystem>();
            var hand = hands.GetActiveHand(SPlayer);
            Assert.That(hands.TryGetHand(SPlayer, hand, out var active), Is.True);
            SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer).Aim = RockhillHitZone.Chest;
            Assert.That(Server.System<RockhillGrappleSystem>().TryGrab(SPlayer, STarget!.Value, active!.Value.Location), Is.True);
            item = hands.GetActiveItem(SPlayer)!.Value;
            Assert.That(Server.System<RockhillHandIntentSystem>().TrySelectGripMode(SPlayer, item, RockhillGripAction.Shove), Is.False);
        });
        await RunTicks(8);
        await Client.WaitAssertion(() =>
        {
            var rail = GripRail();
            Assert.That(GripCell(rail, "touch").ToolTip, Is.EqualTo(Loc.GetString("rockhill-grip-ui-upgrade")));
            Assert.That(GripCell(rail, "shove").Disabled, Is.True);
        });

        await RunSeconds(1.3f);
        await Server.WaitAssertion(() =>
            Assert.That(Server.System<RockhillGrappleSystem>().TryUpgrade(SPlayer, item, noise: 0, roll: 0f), Is.True));
        await RunTicks(8);
        await Client.WaitAssertion(() =>
        {
            var rail = GripRail();
            Assert.That(GripCell(rail, "touch").ToolTip, Is.EqualTo(Loc.GetString("rockhill-grip-ui-move")));
            var shove = GripCell(rail, "shove");
            Assert.That(shove.Disabled, Is.False);
            Assert.That(shove.ToolTip, Is.EqualTo(Loc.GetString("rockhill-grip-ui-shove")));
            Assert.That(GripCell(rail, "grab").Disabled, Is.True);
            Assert.That(GripCell(rail, "punch").Disabled, Is.True);
            ClickGripCell(shove);
        });
        await RunTicks(8);
        await Server.WaitAssertion(() =>
        {
            var system = Server.System<RockhillHandIntentSystem>();
            Assert.That(system.TrySelectGripMode(STarget!.Value, item, RockhillGripAction.Move), Is.False);
            Assert.That(system.TryGetActiveGripAction(SPlayer, out var activeItem, out var action), Is.True);
            Assert.That(activeItem, Is.EqualTo(item));
            Assert.That(action, Is.EqualTo(RockhillGripAction.Shove));
        });
        await Client.WaitAssertion(() => Assert.That(GripRail().IsItemModeCellSelected(1), Is.True));
        await Server.WaitAssertion(() => Assert.That(Server.System<RockhillGrappleSystem>().Release(SPlayer, item), Is.True));
        await RunTicks(8);
        await Client.WaitAssertion(() =>
            Assert.That(GripCell(GripRail(), "shove").ToolTip, Is.Not.EqualTo(Loc.GetString("rockhill-grip-ui-shove"))));
    }

    [Test]
    public async Task HeldGripIconsTrackEachHandAndNativeUpgrade()
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        var left = EntityUid.Invalid;
        var right = EntityUid.Invalid;
        await Server.WaitAssertion(() =>
            Assert.That(Server.System<RockhillHandIntentSystem>().TrySelect(SPlayer, RockhillHandIntent.Grab), Is.True));
        await RunTicks(8);
        await Client.WaitAssertion(() => AssertHandGripIcons(null, null));

        await Server.WaitAssertion(() => left = GrabIn(HandLocation.Left, RockhillHitZone.Chest));
        await RunTicks(8);
        await Client.WaitAssertion(() => AssertHandGripIcons("mode-pulling", null));

        await RunSeconds(1.3f);
        await Server.WaitAssertion(() => right = GrabIn(HandLocation.Right, RockhillHitZone.RightHand));
        await RunTicks(8);
        await Client.WaitAssertion(() => AssertHandGripIcons("mode-pulling", "mode-pulling"));

        await RunSeconds(1.3f);
        await Server.WaitAssertion(() =>
            Assert.That(Server.System<RockhillGrappleSystem>().TryUpgrade(SPlayer, right, noise: 0, roll: 0f), Is.True));
        await RunTicks(8);
        await Client.WaitAssertion(() => AssertHandGripIcons("mode-pulling", "mode-pulling"));

        await Client.WaitAssertion(() => ClickGripHandCell(GripRail(), "l", EngineKeyFunctions.UIRightClick));
        await RunTicks(8);
        await Client.WaitAssertion(() => AssertHandGripIcons(null, "mode-pulling"));

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<RockhillGripItemComponent>(left), Is.False);
            Assert.That(Server.System<SharedHandsSystem>().GetActiveItem(SPlayer), Is.EqualTo(right));
        });
        await Client.WaitAssertion(() => ClickGripHandCell(GripRail(), "r", EngineKeyFunctions.UIRightClick));
        await RunTicks(8);
        await Client.WaitAssertion(() => AssertHandGripIcons(null, null));

        EntityUid GrabIn(HandLocation side, RockhillHitZone zone)
        {
            var hands = Server.System<SharedHandsSystem>();
            var hand = hands.EnumerateHands(SPlayer)
                .First(id => hands.TryGetHand(SPlayer, id, out var actual) && actual.Value.Location == side);
            hands.TrySetActiveHand(SPlayer, hand);
            SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer).Aim = zone;
            Assert.That(Server.System<RockhillGrappleSystem>().TryGrab(SPlayer, STarget!.Value, side), Is.True);
            return hands.GetActiveItem(SPlayer)!.Value;
        }
    }

    [Test]
    public async Task SwitchingOccupiedHandsRefreshesActiveGripProfileAndRetainsIndependentModes()
    {
        await AddAtmosphere();
        await AddGravity();
        await SpawnTarget("MobHuman");
        var chest = EntityUid.Invalid;
        var limb = EntityUid.Invalid;
        NetEntity target = default;
        NetCoordinates point = default;

        await Server.WaitAssertion(() => chest = Grab(HandLocation.Right, RockhillHitZone.Chest));
        await RunSeconds(1.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<RockhillGrappleSystem>().TryUpgrade(SPlayer, chest, noise: 0, roll: 0f), Is.True);
            Assert.That(Server.System<RockhillHandIntentSystem>().TrySelectGripMode(SPlayer, chest, RockhillGripAction.Shove), Is.True);
        });
        await RunSeconds(1.5f);
        await PressKey(ContentKeyFunctions.SwapHands);
        await Server.WaitAssertion(() => limb = Grab(HandLocation.Left, RockhillHitZone.RightHand));
        await RunSeconds(1.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<RockhillGrappleSystem>().TryUpgrade(SPlayer, limb, noise: 0, roll: 0f), Is.True);
            Assert.That(Server.System<RockhillHandIntentSystem>().TrySelectGripMode(SPlayer, limb, RockhillGripAction.Smash), Is.True);
        });
        await RunSeconds(1.5f);

        await Client.WaitAssertion(() =>
        {
            GripRail(); // Establish the upgraded limb profile before exercising the actual swap event.
            AssertGripMode("rockhill-grip-ui-smash");
        });
        await PressKey(ContentKeyFunctions.SwapHands);
        await Client.WaitAssertion(() => AssertGripMode("rockhill-grip-ui-shove"));
        await PressKey(ContentKeyFunctions.SwapHands);
        await Client.WaitAssertion(() =>
        {
            AssertGripMode("rockhill-grip-ui-smash");
            ClickGripHandCell(GripRail(refresh: false), "r", EngineKeyFunctions.UIClick);
        });
        await RunTicks(8);
        await Client.WaitAssertion(() => AssertGripMode("rockhill-grip-ui-shove"));
        await Server.WaitAssertion(() =>
        {
            var victim = STarget!.Value;
            var intents = Server.System<RockhillHandIntentSystem>();
            Assert.That(intents.TryGetActiveGripAction(SPlayer, out var active, out var action), Is.True);
            Assert.That(active, Is.EqualTo(chest));
            Assert.That(action, Is.EqualTo(RockhillGripAction.Shove));
            Assert.That(intents.TrySelectGripMode(SPlayer, limb, RockhillGripAction.Smash), Is.False);

            Assert.That(Server.System<StandingStateSystem>().Down(victim, playSound: false, dropHeldItems: false, force: true), Is.True);
            var current = SEntMan.GetCoordinates(TargetCoords);
            var transform = Server.System<SharedTransformSystem>();
            transform.SetCoordinates(victim, current);
            transform.SetCoordinates(SPlayer, current.Offset(new Vector2(-0.15f, 0f)));
            target = SEntMan.GetNetEntity(victim);
            point = SEntMan.GetNetCoordinates(current);
        });
        await RunTicks(4);
        await PressKey(EngineKeyFunctions.Use, coordinates: point, cursorEntity: target);
        await RunTicks(8);
        await Server.WaitAssertion(() =>
        {
            var victim = STarget!.Value;
            var transform = Server.System<SharedTransformSystem>();
            var actorXform = SEntMan.GetComponent<TransformComponent>(SPlayer);
            var victimXform = SEntMan.GetComponent<TransformComponent>(victim);
            Assert.That(transform.GetGridOrMapTilePosition(SPlayer, actorXform),
                Is.EqualTo(transform.GetGridOrMapTilePosition(victim, victimXform)), "Pin needs the same tile after receiving the real Use command.");
            if (!SEntMan.HasComponent<StunnedComponent>(victim))
            {
                var standing = Server.System<StandingStateSystem>();
                var interaction = Server.System<SharedInteractionSystem>();
                var blocker = Server.System<Content.Shared.ActionBlocker.ActionBlockerSystem>();
                var pool = SEntMan.GetComponent<RockhillSprintComponent>(SPlayer);
                var next = SEntMan.GetComponent<RockhillGrapplerComponent>(SPlayer).NextAction;
                var now = Server.ResolveDependency<Robust.Shared.Timing.IGameTiming>().CurTime;
                var canInteract = blocker.CanInteract(SPlayer, victim) && blocker.CanComplexInteract(SPlayer);
                var canReach = interaction.InRangeUnobstructed(SPlayer, victim, range: 1.5f);
                var direct = Server.System<RockhillGrappleSystem>().TryTorsoShove(SPlayer, chest, noise: 0, roll: 0f);
                Assert.Fail($"World Pin not applied: actor down {standing.IsDown(SPlayer)}, victim down {standing.IsDown(victim)}, matching grid {actorXform.GridUid == victimXform.GridUid}, interact {canInteract}, reach {canReach}, stamina {pool.Current}, next/now {next}/{now}, direct {direct}.");
            }
            Assert.That(Server.System<DamageableSystem>().GetAllDamage(victim).GetTotal(), Is.EqualTo(FixedPoint2.Zero));
        });

        EntityUid Grab(HandLocation side, RockhillHitZone zone)
        {
            var hands = Server.System<SharedHandsSystem>();
            var handId = hands.EnumerateHands(SPlayer)
                .First(id => hands.TryGetHand(SPlayer, id, out var hand) && hand.Value.Location == side);
            if (chest == EntityUid.Invalid)
                hands.TrySetActiveHand(SPlayer, handId);
            Assert.That(hands.GetActiveHand(SPlayer), Is.EqualTo(handId));
            SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer).Aim = zone;
            Assert.That(Server.System<RockhillGrappleSystem>().TryGrab(SPlayer, STarget!.Value, side), Is.True);
            return hands.GetActiveItem(SPlayer)!.Value;
        }

        void AssertGripMode(string description)
        {
            var rail = GripRail(refresh: false);
            Assert.That(GripCell(rail, "touch").ToolTip, Is.EqualTo(Loc.GetString("rockhill-grip-ui-move")));
            Assert.That(GripCell(rail, "shove").ToolTip, Is.EqualTo(Loc.GetString(description)));
            Assert.That(rail.IsItemModeCellSelected(1), Is.True);
        }
    }

    [Test]
    public async Task RapidRailGrabSelectionCannotBecomeACombatAttack()
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        NetEntity target = default;
        NetCoordinates point = default;
        var beforeAttack = TimeSpan.Zero;
        await Server.WaitAssertion(() =>
        {
            var victim = STarget!.Value;
            target = SEntMan.GetNetEntity(victim);
            point = SEntMan.GetNetCoordinates(SEntMan.GetComponent<TransformComponent>(victim).Coordinates);
            Server.System<SharedCombatModeSystem>().SetInCombatMode(SPlayer, true);
            Assert.That(Server.System<RockhillHandIntentSystem>().TrySelect(SPlayer, RockhillHandIntent.Shove), Is.True);
            beforeAttack = SEntMan.GetComponent<MeleeWeaponComponent>(SPlayer).NextAttack;
        });
        await RunTicks(8);
        await Client.WaitAssertion(() => ClickGripCell(GripCell(GripRail(), "grab")));
        await PressKey(EngineKeyFunctions.Use, coordinates: point, cursorEntity: target);
        await RunTicks(8);
        await Server.WaitAssertion(() =>
        {
            var victim = STarget!.Value;
            var held = Server.System<SharedHandsSystem>().GetActiveItem(SPlayer);
            Assert.That(Server.System<RockhillHandIntentSystem>().Selected(SPlayer), Is.EqualTo(RockhillHandIntent.Grab));
            Assert.That(held, Is.Not.Null, "The first world click after changing intent must grab, not shove.");
            Assert.That(SEntMan.HasComponent<RockhillGripItemComponent>(held), Is.True);
            Assert.That(Server.System<DamageableSystem>().GetAllDamage(victim).GetTotal(), Is.EqualTo(FixedPoint2.Zero));
            Assert.That(SEntMan.HasComponent<RockhillShoveRecoveryComponent>(victim), Is.False);
            Assert.That(SEntMan.GetComponent<MeleeWeaponComponent>(SPlayer).NextAttack, Is.EqualTo(beforeAttack));
            Assert.That(Server.System<RockhillGrappleSystem>().Release(SPlayer, held!.Value), Is.True);
        });

        // Legacy melee notifications must not act after returning to empty GRAB.
        await RunTicks(8);
        await Client.WaitPost(() =>
        {
            var self = CEntMan.GetNetEntity(CPlayer);
            CEntMan.RaisePredictiveEvent(new LightAttackEvent(target, self, point));
            CEntMan.RaisePredictiveEvent(new HeavyAttackEvent(self, [target], point));
        });
        await RunTicks(8);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<DamageableSystem>().GetAllDamage(STarget!.Value).GetTotal(), Is.EqualTo(FixedPoint2.Zero));
            Assert.That(SEntMan.GetComponent<MeleeWeaponComponent>(SPlayer).NextAttack, Is.EqualTo(beforeAttack));
        });
    }

    private static void ClickGripHandCell(RockhillRail rail, string side, BoundKeyFunction key)
    {
        var hand = rail.FindControl<LayoutContainer>("Modes").Children.Single(c => c.Name == $"Hand_{side}");
        var point = new ScreenCoordinates(hand.GlobalPixelPosition + Vector2.One, hand.ScreenCoordinates.Window);
        var input = new GUIBoundKeyEventArgs(key, BoundKeyState.Down, point,
            true, Vector2.One, Vector2.One);
        typeof(Control).GetMethod("KeyBindDown", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(hand, new object[] { input });
    }

    private void AssertHandGripIcons(string? left, string? right)
    {
        var rail = GripRail();
        rail.RefreshHands(CPlayer);
        var modes = rail.FindControl<LayoutContainer>("Modes");
        var resources = Client.ResolveDependency<IResourceCache>();
        Check("l", left, "rockhill-rail-zone-chest");
        Check("r", right, "rockhill-rail-zone-right-hand");

        void Check(string side, string? state, string zoneKey)
        {
            var hand = modes.Children.Single(c => c.Name == $"Hand_{side}");
            var icon = hand.Children.OfType<TextureRect>().Single(c => c.Name == $"HandItemIcon_{side}");
            Assert.That(icon.Visible, Is.EqualTo(state != null));
            Assert.That(hand.ToolTip, Is.EqualTo(state == null ? null
                : Loc.GetString("rockhill-grip-ui-release", ("zone", Loc.GetString(zoneKey)))));
            Assert.That(icon.Texture, Is.SameAs(state == null
                ? null
                : resources.GetResource<TextureResource>($"/Textures/Rockhill/Hud/redmoon/{state}.png").Texture));
        }
    }

    private RockhillRail GripRail(bool refresh = true)
    {
        var screen = (InGameScreen) Client.ResolveDependency<IUserInterfaceManager>().ActiveScreen!;
        var host = screen is SeparatedChatGameScreen ? screen.FindControl<LayoutContainer>("WorldAndRail") : screen;
        var rail = host.Children.OfType<RockhillRail>().Single();
        if (refresh)
            rail.RefreshItemModeCells(CPlayer);
        return rail;
    }

    private static ContainerButton GripCell(RockhillRail rail, string id) =>
        rail.FindControl<LayoutContainer>("Modes").Children.OfType<ContainerButton>().Single(c => c.Name == $"Mode_{id}");

    private static void ClickGripCell(BaseButton button)
    {
        button.Measure(new Vector2(120, 40));
        button.Arrange(UIBox2.FromDimensions(button.Position, new Vector2(120, 40)));
        var point = new ScreenCoordinates(button.GlobalPixelPosition + Vector2.One, button.ScreenCoordinates.Window);
        foreach (var (name, state) in new[] { ("KeyBindDown", BoundKeyState.Down), ("KeyBindUp", BoundKeyState.Up) })
        {
            var input = new GUIBoundKeyEventArgs(EngineKeyFunctions.UIClick, state, point, true, Vector2.One, Vector2.One);
            typeof(BaseButton).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(button, new object[] { input });
        }
    }

    [Test]
    public async Task ShoveMovesOneClearGridStepAndDoesNotDealDamage()
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        await Server.WaitAssertion(() =>
        {
            var target = STarget!.Value;
            var transform = Server.System<SharedTransformSystem>();
            var before = transform.GetMapCoordinates(target);
            Assert.That(Server.System<RockhillHandIntentSystem>().TrySelect(SPlayer, RockhillHandIntent.Shove), Is.True);
            Assert.That(Server.System<RockhillHandShoveSystem>().TryShove(SPlayer, target, roll: 0f), Is.True);
            var after = transform.GetMapCoordinates(target);
            Assert.That(after.Position.X - before.Position.X, Is.EqualTo(1f).Within(0.01f));
            Assert.That(after.Position.Y, Is.EqualTo(before.Position.Y).Within(0.01f));
            Assert.That(Server.System<DamageableSystem>().GetAllDamage(target).GetTotal(), Is.EqualTo(FixedPoint2.Zero));
            Assert.That(SEntMan.HasComponent<RockhillShoveRecoveryComponent>(target), Is.True);
        });
    }

    [Test]
    public void ShoveUsesTheNativeStatDeadband()
    {
        Assert.That(RockhillHandShoveSystem.DisplacementChance(10, 10), Is.EqualTo(0.30f));
        Assert.That(RockhillHandShoveSystem.DisplacementChance(11, 10), Is.EqualTo(0.30f));
        Assert.That(RockhillHandShoveSystem.DisplacementChance(9, 10), Is.EqualTo(0.30f));
        Assert.That(RockhillHandShoveSystem.DisplacementChance(12, 10), Is.EqualTo(0.50f));
        Assert.That(RockhillHandShoveSystem.DisplacementChance(8, 10), Is.EqualTo(0.10f));
    }
}
