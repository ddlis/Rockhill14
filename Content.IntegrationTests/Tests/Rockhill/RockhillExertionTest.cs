using Content.IntegrationTests.Tests.Interaction;
using Content.Server.Rockhill;
using Content.Shared.ActionBlocker;
using Content.Shared.CombatMode;
using Content.Shared.Eye.Blinding.Components;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Movement.Components;
using Content.Shared.Rockhill;
using Content.Shared.Standing;
using Content.Shared.Weapons.Melee;
using Robust.Shared.Audio.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillExertionTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [Test]
    public async Task HumanGroundMovementMatchesRedmoonPace()
    {
        await AddAtmosphere();
        await AddGravity(MapData.MapUid);
        await AddGravity();
        await Server.WaitAssertion(() =>
        {
            var mover = SEntMan.GetComponent<MovementSpeedModifierComponent>(SPlayer);
            Assert.That(SEntMan.GetComponent<InputMoverComponent>(SPlayer).Sprinting, Is.True);
            Assert.That(mover.CurrentWalkSpeed, Is.EqualTo(2.5f).Within(0.01f));
            Assert.That(mover.CurrentSprintSpeed, Is.EqualTo(3.125f).Within(0.01f));
            SEntMan.EventBus.RaiseLocalEvent(SPlayer, new RockhillSprintActionEvent());
            Assert.That(mover.CurrentSprintSpeed, Is.EqualTo(4.545f).Within(0.01f));
            Assert.That(mover.CurrentWalkSpeed, Is.EqualTo(2.5f).Within(0.01f));
            SEntMan.EventBus.RaiseLocalEvent(SPlayer, new RockhillSprintActionEvent());
            Assert.That(mover.CurrentSprintSpeed, Is.EqualTo(3.125f).Within(0.01f));
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task GreenZeroPantsOnceAndLocksAfterDelay(bool emptyBlue)
    {
        await AddAtmosphere();
        await AddGravity(MapData.MapUid);
        await AddGravity();
        await Server.WaitAssertion(() =>
        {
            var system = Server.System<RockhillSprintSystem>();
            var blocker = Server.System<ActionBlockerSystem>();
            var standing = Server.System<StandingStateSystem>();
            var pool = SEntMan.GetComponent<RockhillSprintComponent>(SPlayer);
            var net = SEntMan.GetComponent<RockhillCharacterStatsComponent>(SPlayer);
            pool.Current = 2f;
            pool.Energy = emptyBlue ? 1f : 40f;
            SEntMan.EventBus.RaiseLocalEvent(SPlayer, new RockhillSprintActionEvent());
            Assert.That(pool.Active, Is.True);
            system.AdvanceResources(SPlayer, pool, .1f, emptyBlue ? .5f : 1f);
            if (emptyBlue)
            {
                Assert.That(pool.Current, Is.EqualTo(1));
                Assert.That(pool.ExhaustionAge, Is.LessThan(0), "Blue-only zero stops sprint without green fatigue.");
                Assert.That(system.TrySpendStamina(SPlayer, 5f), Is.True);
            }
            Assert.That(pool.Current, Is.Zero);
            Assert.That(pool.Active, Is.False);
            Assert.That(system.TrySpendStamina(SPlayer, 1), Is.False);
            Assert.That(net.ExhaustionPulseUntil, Is.GreaterThan(Server.ResolveDependency<IGameTiming>().CurTime));
            Assert.That(SEntMan.HasComponent<BlurryVisionComponent>(SPlayer), Is.True);
            var sounds = SEntMan.EntityQueryEnumerator<AudioComponent, TransformComponent>();
            var pants = 0;
            while (sounds.MoveNext(out var sound, out var xf))
            {
                var file = sound.FileName;
                if (xf.ParentUid == SPlayer && file.Contains("/Audio/Rockhill/fatigue-"))
                    pants++;
            }
            Assert.That(pants, Is.EqualTo(1));
            Assert.That(pool.RecoveryRemaining, Is.EqualTo(8));
            system.AdvanceResources(SPlayer, pool, .5f, 0f);
            Assert.That(blocker.CanMove(SPlayer), Is.True);
            system.AdvanceResources(SPlayer, pool, .6f, 0f);
            Assert.That(blocker.CanMove(SPlayer), Is.False);
            Assert.That(standing.IsDown(SPlayer), Is.EqualTo(emptyBlue));
            Assert.That(SEntMan.GetComponent<MobStateComponent>(SPlayer).CurrentState, Is.EqualTo(MobState.Alive));
            system.AdvanceResources(SPlayer, pool, 3f, 0f);
            Assert.That(net.ExhaustionMovementLocked, Is.False);
            Assert.That(pool.Current, Is.Zero);
            system.AdvanceResources(SPlayer, pool, 4f, 0f);
            Assert.That(pool.Current, Is.GreaterThan(0));
        });
    }

    [Test]
    public async Task AWeaponHittingAnObjectSpendsSixOnceAndAFurniturePullIsFree()
    {
        await AddAtmosphere();
        await SpawnTarget("CrateGenericSteel");
        await PlaceInHands("Crowbar");
        await RunSeconds(2f); // Selecting a melee weapon starts its equip cooldown.
        await Server.WaitAssertion(() =>
        {
            var target = STarget!.Value;
            var melee = Server.System<SharedMeleeWeaponSystem>();
            var pool = SEntMan.GetComponent<RockhillSprintComponent>(SPlayer);
            Server.System<SharedCombatModeSystem>().SetInCombatMode(SPlayer, true);
            Assert.That(melee.TryGetWeapon(SPlayer, out var held, out var weapon), Is.True);
            Assert.That(held, Is.Not.EqualTo(SPlayer));
            Assert.That(melee.AttemptLightAttack(SPlayer, held, weapon!, target), Is.True);
            Assert.That(pool.Current, Is.EqualTo(94));
            weapon!.NextAttack = TimeSpan.Zero;
            melee.AttemptLightAttackMiss(SPlayer, held, weapon, SEntMan.GetCoordinates(TargetCoords));
            Assert.That(pool.Current, Is.EqualTo(92));
            Assert.That(Server.System<PullingSystem>().TryStartPull(SPlayer, target), Is.True);
            Assert.That(pool.Current, Is.EqualTo(92));
        });
    }

    [Test]
    public async Task BareFistAgainstSolidObjectsKeepsPreviousCost()
    {
        await AddAtmosphere();
        await SpawnTarget("CrateGenericSteel");
        await Server.WaitAssertion(() =>
        {
            var melee = Server.System<SharedMeleeWeaponSystem>();
            Server.System<SharedCombatModeSystem>().SetInCombatMode(SPlayer, true);
            Assert.That(melee.TryGetWeapon(SPlayer, out var fist, out var weapon), Is.True);
            Assert.That(fist, Is.EqualTo(SPlayer));
            Assert.That(melee.AttemptLightAttack(SPlayer, fist, weapon!, STarget!.Value), Is.True);
            var pool = SEntMan.GetComponent<RockhillSprintComponent>(SPlayer);
            Assert.That(pool.Current, Is.EqualTo(90));
            Assert.That(pool.Energy, Is.EqualTo(990));
        });
    }

    [Test]
    public async Task RealMeleeHitsMissesAndGrabsChargeActorOnly()
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        await Server.WaitAssertion(() =>
        {
            var target = STarget!.Value;
            var pool = SEntMan.GetComponent<RockhillSprintComponent>(SPlayer);
            var targetPool = SEntMan.GetComponent<RockhillSprintComponent>(target);
            var melee = Server.System<SharedMeleeWeaponSystem>();
            Server.System<SharedCombatModeSystem>().SetInCombatMode(SPlayer, true);
            Assert.That(melee.TryGetWeapon(SPlayer, out var fist, out var weapon), Is.True);
            Assert.That(melee.AttemptLightAttack(SPlayer, fist, weapon!, target), Is.True);
            Assert.That(pool.Current, Is.EqualTo(97));
            Assert.That(pool.Energy, Is.EqualTo(997));
            Assert.That(melee.AttemptLightAttack(SPlayer, fist, weapon!, target), Is.False, "Cooldown rejects duplicate.");
            Assert.That(pool.Current, Is.EqualTo(97));
            Assert.That(pool.Energy, Is.EqualTo(997));
            weapon!.NextAttack = TimeSpan.Zero;
            melee.AttemptLightAttackMiss(SPlayer, fist, weapon, SEntMan.GetCoordinates(TargetCoords));
            Assert.That(pool.Current, Is.EqualTo(91));
            Assert.That(pool.Energy, Is.EqualTo(991));
            var pull = Server.System<PullingSystem>();
            Assert.That(pull.TryStartPull(SPlayer, target), Is.True);
            Assert.That(pool.Current, Is.EqualTo(83));
            Assert.That(pull.TryStartPull(SPlayer, target), Is.True);
            Assert.That(pool.Current, Is.EqualTo(83));
            Assert.That(pool.Energy, Is.EqualTo(983));
            Assert.That(targetPool.Current, Is.EqualTo(100));
        });
    }
}
