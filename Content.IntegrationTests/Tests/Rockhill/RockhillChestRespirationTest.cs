using System.Collections.Generic;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Body.Systems;
using Content.Server.Rockhill;
using Content.Shared.Atmos;
using Content.Shared.CombatMode;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Components;
using Content.Shared.Rockhill;
using Content.Shared.Weapons.Melee;
using Robust.Shared.GameObjects;
using Robust.Shared.Random;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillChestRespirationTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [Test]
    public async Task RealChestMeleeFracturesARibAndCausesPainWithoutForcingUnconsciousness()
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        await PlaceInHands("Sledgehammer");
        await RunSeconds(2f);
        await Server.WaitAssertion(() =>
        {
            var victim = STarget!.Value;
            var melee = Server.System<SharedMeleeWeaponSystem>();
            var brain = SEntMan.GetComponent<RockhillVitalityComponent>(victim);
            var move = SEntMan.GetComponent<MovementSpeedModifierComponent>(victim);
            var speedBefore = move.CurrentSprintSpeed;
            SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer).Aim = RockhillHitZone.Chest;
            Server.System<SharedCombatModeSystem>().SetInCombatMode(SPlayer, true);
            Assert.That(melee.TryGetWeapon(SPlayer, out var hammer, out var weapon), Is.True);

            for (var i = 0; i < 20; i++)
            {
                Server.ResolveDependency<IRobustRandom>().SetSeed(100 + i);
                weapon!.NextAttack = TimeSpan.Zero;
                Assert.That(melee.AttemptLightAttack(SPlayer, hammer, weapon, victim), Is.True);
            }

            Assert.That(RockhillVitalitySystem.TotalPhysical(brain, RockhillHitZone.Chest), Is.GreaterThan(170f));
            Assert.That(SEntMan.GetComponent<MobStateComponent>(victim).CurrentState, Is.EqualTo(MobState.Alive));
            Assert.That(brain.HasFracture(RockhillHitZone.Chest), Is.True);
            Assert.That(brain.PainPercent, Is.GreaterThan(0));
            Assert.That(move.CurrentSprintSpeed, Is.LessThan(speedBefore));
        });

        await RunSeconds(12f);
        await Server.WaitAssertion(() =>
        {
            var victim = STarget!.Value;
            Assert.That(SEntMan.GetComponent<MobStateComponent>(victim).CurrentState, Is.EqualTo(MobState.Alive));
            Assert.That(DamageAmount(victim, "Asphyxiation"), Is.EqualTo(FixedPoint2.Zero));
        });
    }

    [Test]
    public async Task NormalRoomAirRecoversOxygenWithoutRemovingGenuineDyingCause()
    {
        await AddAtmosphere();
        await RunSeconds(4f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<RespiratorSystem>().CanMetabolizeInhaledAir(SPlayer), Is.True);
            Apply(SPlayer, "Asphyxiation", 90);
            var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
            Assert.That(State(SPlayer), Is.EqualTo(MobState.Critical));
            Assert.That(anatomy.IsDying, Is.False, "This is genuine standalone unconsciousness from low oxygen.");
        });

        await RunSeconds(36f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(DamageAmount(SPlayer, "Asphyxiation"), Is.LessThan(FixedPoint2.New(75)));
            Assert.That(State(SPlayer), Is.EqualTo(MobState.Alive));
            Apply(SPlayer, "Poison", 110);
            Assert.That(SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer).IsDying, Is.True);
        });
        await RunSeconds(10f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(DamageAmount(SPlayer, "Poison"), Is.EqualTo(FixedPoint2.New(110)));
            Assert.That(State(SPlayer), Is.EqualTo(MobState.Critical));
            Assert.That(SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer).IsDying, Is.True);
        });
    }

    [Test]
    public async Task RockhillUnconsciousInVacuumStillSuffocates()
    {
        await Server.WaitAssertion(() =>
        {
            Server.System<AtmosphereSystem>().SetMapAtmosphere(MapData.MapUid, false, GasMixture.SpaceGas);
            Assert.That(Server.System<RespiratorSystem>().CanMetabolizeInhaledAir(SPlayer), Is.False);
            Apply(SPlayer, "Asphyxiation", 90);
            Assert.That(State(SPlayer), Is.EqualTo(MobState.Critical));
        });
        await RunSeconds(14f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(DamageAmount(SPlayer, "Asphyxiation"), Is.GreaterThan(FixedPoint2.New(90)));
            Assert.That(State(SPlayer), Is.EqualTo(MobState.Critical));
        });
    }

    private MobState State(EntityUid uid) => SEntMan.GetComponent<MobStateComponent>(uid).CurrentState;

    private FixedPoint2 DamageAmount(EntityUid uid, string type) =>
        Server.System<DamageableSystem>().GetAllDamage(uid).DamageDict.GetValueOrDefault(type);

    private void Apply(EntityUid uid, string type, int amount) =>
        Server.System<DamageableSystem>().ChangeDamage(uid, new DamageSpecifier { DamageDict = { [type] = amount } },
            ignoreResistances: true, ignoreGlobalModifiers: true);
}
