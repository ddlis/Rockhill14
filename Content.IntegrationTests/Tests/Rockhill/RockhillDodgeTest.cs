using System.Numerics;
using System.Linq;
using Content.Client.Rockhill;
using Content.Client.UserInterface.Systems.Rockhill;
using Robust.Client.UserInterface.Controls;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.Rockhill;
using Content.Shared.CombatMode;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Rockhill;
using Content.Shared.Weapons.Melee;
using Robust.Shared.Random;
using Robust.Shared.Audio.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillDodgeTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    private async Task PrepareFloor()
    {
        await Server.WaitPost(() =>
        {
            var tile = new Tile(TileMan[Plating].TileId);
            var start = SEntMan.GetCoordinates(PlayerCoords);
            for (var y = -2; y <= 2; y++)
            for (var x = -1; x <= 2; x++)
                MapSystem.SetTile(MapData.Grid, start.Offset(new Vector2(x, y)), tile);
        });
        await AddGravity(MapData.MapUid);
        await AddGravity();
    }

    [Test]
    public async Task DodgeSelectionRoundTripsAndChangesTheRailStyle()
    {
        await RunTicks(5);
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.GetComponent<RockhillCharacterStatsComponent>(CPlayer).DodgeSelected, Is.False);
            Client.System<RockhillMovementInputSystem>().SelectDodge(true);
        });
        await RunTicks(10);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<RockhillCharacterStatsComponent>(SPlayer).DodgeSelected, Is.True);
            Assert.That(Server.System<SharedCombatModeSystem>().IsInCombatMode(SPlayer), Is.False);
        });
        await Client.WaitAssertion(() =>
        {
            var selection = CEntMan.GetComponent<RockhillCharacterStatsComponent>(CPlayer).DodgeSelected;
            Assert.That(selection, Is.True);
            using var rail = new RockhillRail();
            var button = rail.FindControl<LayoutContainer>("Modes").Children.OfType<ContainerButton>()
                .Single(child => child.Name == "Mode_dodge");
            var icon = button.Children.OfType<TextureRect>().Single();
            var idle = icon.Texture;
            rail.RefreshDodgeSelection(selection);
            Assert.That(icon.Texture, Is.Not.SameAs(idle));
            Assert.That(icon.Texture!.Width, Is.EqualTo(32));
            Assert.That(icon.Texture.Height, Is.EqualTo(16));
            Client.System<RockhillMovementInputSystem>().SelectDodge(false);
        });
        await RunTicks(10);
        await Client.WaitAssertion(() =>
        {
            var selection = CEntMan.GetComponent<RockhillCharacterStatsComponent>(CPlayer).DodgeSelected;
            Assert.That(selection, Is.False);
            using var rail = new RockhillRail();
            var button = rail.FindControl<LayoutContainer>("Modes").Children.OfType<ContainerButton>()
                .Single(child => child.Name == "Mode_dodge");
            var icon = button.Children.OfType<TextureRect>().Single();
            var idle = icon.Texture;
            rail.RefreshDodgeSelection(true);
            rail.RefreshDodgeSelection(selection);
            Assert.That(icon.Texture, Is.SameAs(idle));
        });
    }

    [TestCase(false, false, -1)]
    [TestCase(true, false, 1)]
    [TestCase(true, true, 0)]
    public async Task DodgeSelectsClearSideAndMovesWithoutTeleport(bool blockSouth, bool blockNorth, int sign)
    {
        await PrepareFloor();
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        Vector2 initial = default;
        await Server.WaitAssertion(() =>
        {
            var dodge = Server.System<RockhillDodgeSystem>();
            var combat = Server.System<SharedCombatModeSystem>();
            var transform = Server.System<SharedTransformSystem>();
            var attacker = STarget!.Value;
            var stats = SEntMan.GetComponent<RockhillCharacterStatsComponent>(SPlayer);
            var pool = SEntMan.GetComponent<RockhillSprintComponent>(SPlayer);
            var body = SEntMan.GetComponent<PhysicsComponent>(SPlayer);
            var coords = SEntMan.GetCoordinates(PlayerCoords);
            initial = transform.GetWorldPosition(SPlayer);
            if (blockSouth)
                SEntMan.SpawnEntity("WallSolid", coords.Offset(new Vector2(0, -1)));
            if (blockNorth)
                SEntMan.SpawnEntity("WallSolid", coords.Offset(new Vector2(0, 1)));

            Assert.That(stats.DodgeSelected, Is.False);
            Assert.That(dodge.TryDodge(SPlayer, attacker, 0f), Is.False);
            dodge.SetIntent(SPlayer, true);
            Assert.That(stats.DodgeSelected, Is.True);
            Assert.That(combat.IsInCombatMode(SPlayer), Is.False);
            Assert.That(dodge.TryDodge(SPlayer, attacker, 0f), Is.False);
            combat.SetInCombatMode(SPlayer, true);
            Assert.That(dodge.TryDodge(SPlayer, attacker, 0f), Is.EqualTo(sign != 0));
            Assert.That(pool.Current, Is.EqualTo(sign == 0 ? 100 : 90));
            Assert.That(pool.Energy, Is.EqualTo(sign == 0 ? 1000 : 990));
            Assert.That(transform.GetWorldPosition(SPlayer), Is.EqualTo(initial), "A dodge must not teleport.");
            Assert.That(Math.Sign(body.LinearVelocity.Y), Is.EqualTo(sign));
            Assert.That(dodge.TryDodge(SPlayer, attacker, 0f), Is.False, "Blocked or already performing the sidestep.");
            var sounds = SEntMan.EntityQueryEnumerator<AudioComponent>();
            var count = 0;
            while (sounds.MoveNext(out var sound))
            {
                var file = sound.FileName;
                if (file.Contains("/Audio/Rockhill/dodge.ogg"))
                    count++;
            }
            Assert.That(count, Is.EqualTo(sign == 0 ? 0 : 1));
        });

        await RunSeconds(.3f);
        await Server.WaitAssertion(() =>
        {
            var traveled = Server.System<SharedTransformSystem>().GetWorldPosition(SPlayer) - initial;
            if (sign != 0)
                Assert.That(traveled.Y * sign, Is.GreaterThan(.25f), "Physics should visibly move the defender.");
            else
                Assert.That(traveled.Length(), Is.LessThan(.05f));
        });
    }

    [Test]
    public async Task OpposingMovementDoesNotCancelInitialSidestep()
    {
        await PrepareFloor();
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        Vector2 initial = default;
        await Server.WaitAssertion(() =>
        {
            initial = Server.System<SharedTransformSystem>().GetWorldPosition(SPlayer);
            var dodge = Server.System<RockhillDodgeSystem>();
            dodge.SetIntent(SPlayer, true);
            Server.System<SharedCombatModeSystem>().SetInCombatMode(SPlayer, true);
            SEntMan.GetComponent<InputMoverComponent>(SPlayer).HeldMoveButtons = MoveButtons.Up;
            Assert.That(dodge.TryDodge(SPlayer, STarget!.Value, 0f), Is.True);
        });
        await RunTicks(5);
        await Server.WaitAssertion(() =>
        {
            SEntMan.GetComponent<InputMoverComponent>(SPlayer).HeldMoveButtons = MoveButtons.None;
            var traveled = Server.System<SharedTransformSystem>().GetWorldPosition(SPlayer) - initial;
            Assert.That(traveled.Y, Is.LessThan(-.12f));
        });
    }

    [Test]
    public async Task SpendingLastStaminaFailsTheDodgeAndExhaustsDefender()
    {
        await PrepareFloor();
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        await Server.WaitAssertion(() =>
        {
            var dodge = Server.System<RockhillDodgeSystem>();
            dodge.SetIntent(SPlayer, true);
            Server.System<SharedCombatModeSystem>().SetInCombatMode(SPlayer, true);
            var pool = SEntMan.GetComponent<RockhillSprintComponent>(SPlayer);
            pool.Current = 10f;
            Assert.That(dodge.TryDodge(SPlayer, STarget!.Value, 0f), Is.False);
            Assert.That(pool.Current, Is.Zero);
            Assert.That(pool.Energy, Is.EqualTo(990f));
            Assert.That(pool.ExhaustionAge, Is.Zero);
            Assert.That(SEntMan.GetComponent<PhysicsComponent>(SPlayer).LinearVelocity, Is.EqualTo(Vector2.Zero));
        });
    }

    [Test]
    public async Task WolfBiteThatIsDodgedHasNoWoundOrHitSound()
    {
        await PrepareFloor();
        await AddAtmosphere();
        await SpawnTarget("MobRockhillVolf");
        await Server.WaitAssertion(() =>
        {
            var attacker = STarget!.Value;
            var melee = Server.System<SharedMeleeWeaponSystem>();
            var dodge = Server.System<RockhillDodgeSystem>();
            var vitality = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
            var pool = SEntMan.GetComponent<RockhillSprintComponent>(SPlayer);
            SEntMan.GetComponent<RockhillCharacterStatsComponent>(SPlayer).Speed = 20;
            dodge.SetIntent(SPlayer, true);
            Server.System<SharedCombatModeSystem>().SetInCombatMode(SPlayer, true);
            Server.System<SharedCombatModeSystem>().SetInCombatMode(attacker, true);
            Server.ResolveDependency<IRobustRandom>().SetSeed(42);
            Assert.That(melee.TryGetWeapon(attacker, out var held, out var weapon), Is.True);
            Assert.That(melee.AttemptLightAttack(attacker, held, weapon!, SPlayer), Is.True);
            Assert.That(pool.Current, Is.EqualTo(90));
            Assert.That(vitality.LocalArterialBleeding, Is.Empty);
            foreach (var local in vitality.LocalDamage.Values)
                Assert.That(local.GetTotal().Float(), Is.Zero);
            var sounds = SEntMan.EntityQueryEnumerator<AudioComponent>();
            while (sounds.MoveNext(out var sound))
            {
                var file = sound.FileName;
                Assert.That(file, Does.Not.Contain("/Audio/Rockhill/volf-bite-"));
            }
        });
    }

    [Test]
    public void DodgeOddsUseRelativeSpeedAndNoFacingInput()
    {
        Assert.That(RockhillDodgeSystem.Chance(10, 10), Is.EqualTo(.5f));
        Assert.That(RockhillDodgeSystem.Chance(10, 13, 35), Is.EqualTo(.05f));
        Assert.That(RockhillDodgeSystem.Chance(12, 10), Is.EqualTo(.7f));
        Assert.That(RockhillDodgeSystem.Chance(10, 12), Is.EqualTo(.3f));
        Assert.That(RockhillDodgeSystem.Chance(1, 20), Is.EqualTo(.05f));
        Assert.That(RockhillDodgeSystem.Chance(20, 1), Is.EqualTo(.9f));
    }
}
