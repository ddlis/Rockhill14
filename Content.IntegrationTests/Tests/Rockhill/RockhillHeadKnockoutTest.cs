using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Body.Systems;
using Content.Server.Rockhill;
using Content.Shared.CombatMode;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Rockhill;
using Content.Shared.Standing;
using Content.Shared.Stunnable;
using Content.Shared.Weapons.Melee;
using Robust.Shared.GameObjects;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillHeadKnockoutTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [Test]
    public async Task CommittedHeadStrikeWakesAfterFiveSecondsWithoutHealingOrRearming()
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        await PlaceInHands("RockhillIronMace");
        await RunSeconds(2);
        await Server.WaitAssertion(() =>
        {
            var victim = STarget!.Value;
            ApplyHead(victim, 130);
            Assert.That(State(victim), Is.EqualTo(MobState.Alive));
            Server.ResolveDependency<IRobustRandom>().SetSeed(110);
            Server.System<SharedCombatModeSystem>().SetInCombatMode(SPlayer, true);
            Anatomy(SPlayer).Aim = RockhillHitZone.Head;
            var melee = Server.System<SharedMeleeWeaponSystem>();
            Assert.That(melee.TryGetWeapon(SPlayer, out var mace, out var weapon), Is.True);
            Assert.That(melee.AttemptLightAttack(SPlayer, mace, weapon!, victim), Is.True);
            Assert.That(HeadDamage(victim), Is.EqualTo(150f));
            Assert.That(State(victim), Is.EqualTo(MobState.Critical));
            Assert.That(Anatomy(victim).IsDying, Is.False);
            Assert.That(Anatomy(victim).HeadTraumaKnockoutEnds - Server.ResolveDependency<IGameTiming>().CurTime,
                Is.EqualTo(TimeSpan.FromSeconds(5)));
            Assert.That(Server.System<StandingStateSystem>().IsDown(victim), Is.True);
        });

        await RunSeconds(4.5f);
        await Server.WaitAssertion(() => Assert.That(State(STarget!.Value), Is.EqualTo(MobState.Critical)));
        await RunSeconds(1f);
        await Server.WaitAssertion(() =>
        {
            var victim = STarget!.Value;
            Assert.That(State(victim), Is.EqualTo(MobState.Alive));
            Assert.That(HeadDamage(victim), Is.EqualTo(150f).Within(0.1f),
                "Waking does not remove the wound; ordinary metabolism may heal a fraction.");
            Assert.That(Server.System<SharedStunSystem>().TryStanding(victim), Is.True);
            Apply(victim, "Poison", 1); // another threshold evaluation does not rearm the same injury.
            Assert.That(State(victim), Is.EqualTo(MobState.Alive));
            Assert.That(Anatomy(victim).HeadTraumaKnockoutEnds, Is.EqualTo(TimeSpan.Zero));
        });
        await RunSeconds(2.4f);
        await Server.WaitAssertion(() =>
            Assert.That(Server.System<StandingStateSystem>().IsDown(STarget!.Value), Is.False));
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task BloodOrOxygenCanPreventWakeAfterTimedHeadKnockout(bool blood)
    {
        await AddAtmosphere();
        await Server.WaitAssertion(() =>
        {
            ApplyHead(SPlayer, 150);
            Assert.That(State(SPlayer), Is.EqualTo(MobState.Critical));
            if (blood)
                Server.System<BloodstreamSystem>().TryRegulateBloodLevel(SPlayer, 600, referenceFactor: 0.1f);
            else
                Apply(SPlayer, "Asphyxiation", 99);
        });
        await RunSeconds(5.6f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Anatomy(SPlayer).HeadTraumaKnockoutEnds, Is.EqualTo(TimeSpan.Zero));
            Assert.That(State(SPlayer), Is.EqualTo(MobState.Critical));
        });
    }

    [Test]
    public async Task LethalHeadTraumaRemainsLethal()
    {
        await AddAtmosphere();
        await Server.WaitAssertion(() => ApplyHead(SPlayer, 200));
        await RunSeconds(6f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(State(SPlayer), Is.EqualTo(MobState.Dead));
            Assert.That(HeadDamage(SPlayer), Is.EqualTo(200f));
        });
    }

    private RockhillVitalityComponent Anatomy(EntityUid uid) => SEntMan.GetComponent<RockhillVitalityComponent>(uid);
    private MobState State(EntityUid uid) => SEntMan.GetComponent<MobStateComponent>(uid).CurrentState;
    private float HeadDamage(EntityUid uid) => RockhillVitalitySystem.TotalPhysical(Anatomy(uid), RockhillHitZone.Head);

    private void ApplyHead(EntityUid uid, int amount)
    {
        var anatomy = Anatomy(uid);
        anatomy.ScopedMeleeZone = RockhillHitZone.Head;
        try
        {
            Apply(uid, "Blunt", amount);
        }
        finally
        {
            anatomy.ScopedMeleeZone = null;
        }
    }

    private void Apply(EntityUid uid, string kind, int amount) =>
        Server.System<DamageableSystem>().ChangeDamage(uid,
            new DamageSpecifier { DamageDict = { [kind] = amount } },
            ignoreResistances: true, ignoreGlobalModifiers: true);
}
