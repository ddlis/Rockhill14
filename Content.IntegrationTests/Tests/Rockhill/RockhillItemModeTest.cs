using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using Content.Client.Animations;
using Content.Client.UserInterface.Screens;
using Content.Client.UserInterface.Systems.Rockhill;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Hands.Components;
using Content.Shared.Rockhill;
using Content.Shared.Wieldable;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Audio.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillItemModeTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [Test]
    public async Task RailSelectsActualGripModeAndRejectsStaleAndEmptySlots()
    {
        await AddAtmosphere();
        await RunTicks(6);
        await Client.WaitAssertion(() =>
        {
            var rail = Rail();
            Assert.That(Cell(rail, "touch").ToolTip, Is.EqualTo(Loc.GetString("rockhill-rail-mode-touch-info")));
            Assert.That(Cell(rail, "punch").Disabled, Is.False);
        });
        var mace = await PlaceInHands("RockhillIronMace");
        await RunTicks(8);
        await Server.WaitAssertion(() =>
        {
            var system = SEntMan.System<RockhillItemModeSystem>();
            Assert.That(system.TryGetActiveModes(SPlayer, out var modes), Is.True);
            Assert.That(modes.Count, Is.EqualTo(1));
            Assert.That(system.TrySelect(SPlayer, modes.Item, modes.Hand, false, 1), Is.False);
            Assert.That(system.TrySelect(SPlayer, modes.Item, modes.Hand, true, 0), Is.False);
            Assert.That(system.TrySelect(SPlayer, SPlayer, modes.Hand, false, 0), Is.False);
            Assert.That(system.TrySelect(SPlayer, modes.Item, "not-the-active-hand", false, 0), Is.False);
            Assert.That(Server.System<SharedWieldableSystem>().TryWield(ToServer(mace), SPlayer), Is.True);
        });
        await RunTicks(8);
        await Client.WaitAssertion(() =>
        {
            var rail = Rail();
            Assert.That(Cell(rail, "touch").ToolTip, Is.EqualTo(Loc.GetString("rockhill-rail-item-mode-strike")));
            Assert.That(Cell(rail, "shove").ToolTip, Is.EqualTo(Loc.GetString("rockhill-rail-item-mode-smash")));
            Assert.That(Cell(rail, "grab").Disabled, Is.True);
            Assert.That(Cell(rail, "punch").Disabled, Is.True);
            Assert.That(rail.IsItemModeCellSelected(0), Is.True);
            Click(Cell(rail, "shove"));
        });
        await RunTicks(8);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<RockhillItemModeSystem>().TryGetActiveModes(SPlayer, out var modes), Is.True);
            Assert.That(modes.Current, Is.EqualTo(RockhillItemMode.Smash));
            var memory = SEntMan.GetComponent<RockhillItemModeMemoryComponent>(SPlayer);
            Assert.That((memory.Left, memory.Right), Is.EqualTo(modes.Side == HandLocation.Left ? ((byte) 1, (byte) 0) : ((byte) 0, (byte) 1)));
            Assert.That(SEntMan.GetComponent<RockhillCharacterStatsComponent>(SPlayer).StrongIntentSelected, Is.False);
        });
        await Client.WaitAssertion(() => Assert.That(Rail().IsItemModeCellSelected(1), Is.True));
        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<SharedWieldableSystem>().TryUnwield(ToServer(mace), SPlayer), Is.True);
        });
        await RunTicks(8);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<SharedWieldableSystem>().TryWield(ToServer(mace), SPlayer), Is.True);
            Assert.That(SEntMan.System<RockhillItemModeSystem>().TryGetActiveModes(SPlayer, out var modes), Is.True);
            Assert.That(modes.Current, Is.EqualTo(RockhillItemMode.Strike));
            Assert.That(HandSys.TryDrop(SPlayer, ToServer(mace)), Is.True);
        });
        await PlaceInHands("Crowbar");
        await RunTicks(8);
        await Client.WaitAssertion(() =>
        {
            var rail = Rail();
            Assert.That(Cell(rail, "touch").ToolTip, Is.EqualTo(Loc.GetString("rockhill-rail-item-mode-use")));
            Assert.That(Cell(rail, "shove").Disabled, Is.True);
        });
    }

    [Test]
    public async Task SmashHitsOneTargetAfterWindupCombinesWithStrongAndCancelsWhenUnwielded()
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        var mace = await PlaceInHands("RockhillIronMace");
        await SetCombatMode(true);
        await RunSeconds(1.2f);
        var witness = EntityUid.Invalid;
        await Server.WaitAssertion(() =>
        {
            SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer).Aim = RockhillHitZone.Chest;
            witness = SEntMan.SpawnAtPosition("MobHuman", SEntMan.GetCoordinates(TargetCoords).Offset(new Vector2(0.1f, 0.45f)));
            Assert.That(Server.System<SharedWieldableSystem>().TryWield(ToServer(mace), SPlayer), Is.True);
            SelectSmash();
            Attack();
            Assert.That(Blunt(STarget!.Value), Is.EqualTo(FixedPoint2.Zero));
        });
        await RunSeconds(0.4f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Blunt(STarget!.Value), Is.EqualTo(FixedPoint2.Zero));
            Assert.That(MaceSounds(SEntMan), Is.Empty);
        });
        await RunSeconds(0.34f);
        await Client.WaitAssertion(() =>
        {
            var tracks = CEntMan.EntityQuery<TrackUserComponent>().Where(track => track.User == CPlayer);
            Assert.That(tracks, Is.Not.Empty, "The initiating client must receive the standard swing animation.");
            AssertSounds(CEntMan);
        });
        await Server.WaitAssertion(() =>
        {
            Assert.That(Blunt(STarget!.Value), Is.EqualTo(FixedPoint2.New(33)));
            AssertSounds(SEntMan);
            Assert.That(Blunt(witness), Is.EqualTo(FixedPoint2.Zero));
        });
        await RunSeconds(1.2f);
        await Client.WaitPost(() => Client.System<Content.Client.Rockhill.RockhillMovementInputSystem>().SelectStrongIntent(true));
        await RunTicks(8);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<RockhillCharacterStatsComponent>(SPlayer).StrongIntentSelected, Is.True);
            Attack();
        });
        await RunSeconds(1.15f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Blunt(STarget!.Value), Is.EqualTo(FixedPoint2.New(69)));
            Assert.That(Blunt(witness), Is.EqualTo(FixedPoint2.Zero));
        });
        await RunSeconds(1.2f);
        await Server.WaitAssertion(() =>
        {
            Attack();
            Assert.That(Server.System<SharedWieldableSystem>().TryUnwield(ToServer(mace), SPlayer), Is.True);
        });
        await RunSeconds(1.15f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Blunt(STarget!.Value), Is.EqualTo(FixedPoint2.New(69)));
            Assert.That(MaceSounds(SEntMan), Is.Empty, "An unfinished swing must not play swing or hit audio.");
        });
    }

    private static (string FileName, EntityUid? ExcludedEntity)[] MaceSounds(IEntityManager entities) =>
        entities.EntityQuery<AudioComponent>()
            .Select(sound => (sound.FileName, sound.ExcludedEntity))
            .Where(sound => sound.FileName.Contains("/Audio/Rockhill/iron-mace-"))
            .ToArray();

    private static void AssertSounds(IEntityManager entities)
    {
        var sounds = MaceSounds(entities);
        Assert.That(sounds.Count(sound => sound.FileName.Contains("iron-mace-swing-")), Is.EqualTo(1));
        Assert.That(sounds.Count(sound => sound.FileName.Contains("iron-mace-hit-")), Is.EqualTo(1));
        Assert.That(sounds.All(sound => sound.ExcludedEntity == null), Is.True);
    }

    private void Attack()
    {
        Assert.That(SMelee.TryGetWeapon(SPlayer, out var weapon, out var melee), Is.True);
        Assert.That(SMelee.AttemptLightAttack(SPlayer, weapon, melee!, STarget!.Value), Is.True);
    }

    private void SelectSmash()
    {
        var system = SEntMan.System<RockhillItemModeSystem>();
        Assert.That(system.TryGetActiveModes(SPlayer, out var modes), Is.True);
        Assert.That(system.TrySelect(SPlayer, modes.Item, modes.Hand, modes.Wielded, 1), Is.True);
    }

    private FixedPoint2 Blunt(EntityUid target) =>
        Server.System<DamageableSystem>().GetAllDamage(target).DamageDict.GetValueOrDefault("Blunt");

    private RockhillRail Rail()
    {
        var screen = (InGameScreen) Client.ResolveDependency<IUserInterfaceManager>().ActiveScreen!;
        var host = screen is SeparatedChatGameScreen ? screen.FindControl<LayoutContainer>("WorldAndRail") : screen;
        var rail = host.Children.OfType<RockhillRail>().Single();
        rail.RefreshItemModeCells(CPlayer);
        return rail;
    }

    private static ContainerButton Cell(RockhillRail rail, string id) =>
        rail.FindControl<LayoutContainer>("Modes").Children.OfType<ContainerButton>().Single(c => c.Name == $"Mode_{id}");

    private static void Click(BaseButton button)
    {
        button.Measure(new Vector2(120, 40));
        button.Arrange(UIBox2.FromDimensions(button.Position, new Vector2(120, 40)));
        var point = new ScreenCoordinates(button.GlobalPixelPosition + Vector2.One, button.ScreenCoordinates.Window);
        foreach (var (name, state) in new[] { ("KeyBindDown", BoundKeyState.Down), ("KeyBindUp", BoundKeyState.Up) })
        {
            var args = new GUIBoundKeyEventArgs(EngineKeyFunctions.UIClick, state, point, true, Vector2.One, Vector2.One);
            typeof(BaseButton).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(button, new object[] { args });
        }
    }
}
