using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client.Rockhill;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.Rockhill;
using Content.Shared.CombatMode;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Rockhill;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Events;
using Content.Shared.Wieldable;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillIronMaceTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [Test]
    public async Task MaceGripsStrongAndOrdinarySweepUseTheirOwnRules()
    {
        await AddAtmosphere();
        var target = await SpawnTarget("MobHuman");
        var mace = await PlaceInHands("RockhillIronMace");
        var bystander = NetEntity.Invalid;
        var secondBystander = NetEntity.Invalid;
        var outOfRange = NetEntity.Invalid;
        await Server.WaitPost(() =>
        {
            NetEntity SpawnOffset(Vector2 offset) => SEntMan.GetNetEntity(SEntMan.SpawnAtPosition("MobHuman",
                SEntMan.GetCoordinates(TargetCoords).Offset(offset)));
            bystander = SpawnOffset(new Vector2(0.03f, 0.45f));
            secondBystander = SpawnOffset(new Vector2(0.03f, -0.45f));
            outOfRange = SpawnOffset(new Vector2(4f, 0f));
        });
        await RunSeconds(2);

        await CheckLight(20, 1);
        await SetStrong(true);
        await CheckLight(22, 11);
        await Server.WaitAssertion(() =>
            Assert.That(Server.System<SharedWieldableSystem>().TryWield(SEntMan.GetEntity(mace), SPlayer), Is.True));
        await CheckLight(33, 11);
        await SetStrong(false);
        await CheckLight(30, 1);

        await SetStrong(true); // selected Strong must not change ordinary RMB.
        await RunSeconds(1.2f);
        var oldTarget = FixedPoint2.Zero;
        var beforeStamina = 0f;
        await Server.WaitAssertion(() =>
        {
            oldTarget = Blunt();
            beforeStamina = SEntMan.GetComponent<RockhillSprintComponent>(SPlayer).Current;
            SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer).Aim = RockhillHitZone.Head;
        });
        await Client.WaitPost(() => CEntMan.RaisePredictiveEvent(
            new HeavyAttackEvent(mace, new() { target, bystander, secondBystander, outOfRange }, TargetCoords)));
        await RunTicks(8);
        await Server.WaitAssertion(() =>
        {
            var expected = FixedPoint2.New(25.5f);
            Assert.That(Blunt() - oldTarget, Is.EqualTo(expected));
            foreach (var side in new[] { bystander, secondBystander })
            {
                var uid = SEntMan.GetEntity(side);
                Assert.That(Blunt(uid), Is.EqualTo(expected));
                var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(uid);
                Assert.That(anatomy.LocalDamage.Values.Single().DamageDict["Blunt"], Is.EqualTo(expected));
                Assert.That(anatomy.ScopedRockhillSweep, Is.False, "A later targeted hit must not inherit sweep context.");
            }

            Assert.That(Blunt(SEntMan.GetEntity(outOfRange)), Is.EqualTo(FixedPoint2.Zero), "Server rejects targets beyond weapon reach.");
            Assert.That(SEntMan.GetComponent<RockhillSprintComponent>(SPlayer).Current, Is.EqualTo(beforeStamina - 1f));
        });
    }

    [Test]
    public void SweepAimsIndependentlyAndScattersOnlyToBroadDifferentZones()
    {
        var select = SharedMeleeWeaponSystem.SelectRockhillSweepZone;
        Assert.That(select(RockhillHitZone.Stomach, 0.349f), Is.EqualTo(RockhillHitZone.Stomach));
        Assert.That(select(RockhillHitZone.Stomach, 0.35f), Is.EqualTo(RockhillHitZone.Chest));
        Assert.That(select(RockhillHitZone.Stomach, 0.99f), Is.EqualTo(RockhillHitZone.RightLeg));
        Assert.That(select(RockhillHitZone.Chest, 0.35f), Is.EqualTo(RockhillHitZone.LeftArm));
        Assert.That(select(RockhillHitZone.Chest, 0.8f), Is.EqualTo(RockhillHitZone.LeftLeg));
    }

    [Test]
    public void SweepRetainsAQuarterOfLocalizedCriticalChance()
    {
        var anatomy = new RockhillVitalityComponent();
        var aimedChance = RockhillVitalitySystem.BoneCriticalChance(0.5f, 30f, false, false);
        Assert.That(anatomy.ScopedLocalizedCriticalMultiplier, Is.EqualTo(1f));
        anatomy.ScopedRockhillSweep = true;
        var sweep = anatomy.ScopedLocalizedCriticalMultiplier;
        Assert.That(aimedChance * sweep, Is.EqualTo(0.05f).Within(0.0001f));
        const float fraction = 0.5f;
        const float damage = 20f; // baseline abdominal chance is 15%; the sweep retains 3.75%.
        Assert.That(RockhillVitalitySystem.SelectAbdominalCritical(fraction, damage, 0.1f, true, true, true),
            Is.EqualTo(RockhillVitalitySystem.AbdominalCritical.Rupture));
        Assert.That(RockhillVitalitySystem.SelectAbdominalCritical(fraction, damage, 0.1f, true, true, true, sweep),
            Is.EqualTo(RockhillVitalitySystem.AbdominalCritical.None));
        Assert.That(RockhillVitalitySystem.SelectAbdominalCritical(fraction, damage, 0.03f, true, true, false, sweep),
            Is.EqualTo(RockhillVitalitySystem.AbdominalCritical.Artery));
    }

    [Test]
    public async Task StockWeaponUsesStrongWithoutChangingStrengthOrChargingWhiffs()
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        await PlaceInHands("Sledgehammer");
        await RunSeconds(2);
        await CheckLight(10, 1);
        await SetStrong(true);
        await CheckLight(11, 11);
        await RunSeconds(1.2f);
        await Server.WaitAssertion(() =>
        {
            var stats = SEntMan.GetComponent<RockhillCharacterStatsComponent>(SPlayer);
            Assert.That(stats.Strength, Is.EqualTo(10));
            var melee = Server.System<SharedMeleeWeaponSystem>();
            var pool = SEntMan.GetComponent<RockhillSprintComponent>(SPlayer);
            var stamina = pool.Current;
            Assert.That(melee.TryGetWeapon(SPlayer, out var item, out var weapon), Is.True);
            melee.AttemptLightAttackMiss(SPlayer, item, weapon!, SEntMan.GetCoordinates(TargetCoords));
            Assert.That(pool.Current, Is.EqualTo(stamina - 2f));
            Assert.That(RockhillVitalitySystem.BoneCriticalChance(0.5f, 30f, false, false, true),
                Is.EqualTo(0.3f).Within(0.001f));
        });
    }

    private async Task SetStrong(bool enabled)
    {
        await Client.WaitPost(() => Client.System<RockhillMovementInputSystem>().SelectStrongIntent(enabled));
        await RunTicks(8);
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.GetComponent<RockhillCharacterStatsComponent>(SPlayer).StrongIntentSelected, Is.EqualTo(enabled)));
    }

    private async Task CheckLight(int amount, float cost)
    {
        await RunSeconds(1.2f);
        await Server.WaitAssertion(() =>
        {
            Server.System<SharedCombatModeSystem>().SetInCombatMode(SPlayer, true);
            SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer).Aim = RockhillHitZone.Chest;
            var melee = Server.System<SharedMeleeWeaponSystem>();
            var old = Blunt();
            var pool = SEntMan.GetComponent<RockhillSprintComponent>(SPlayer);
            var before = (pool.Current, pool.Energy);
            Assert.That(melee.TryGetWeapon(SPlayer, out var item, out var weapon), Is.True);
            Assert.That(melee.AttemptLightAttack(SPlayer, item, weapon!, STarget!.Value), Is.True);
            Assert.That(Blunt() - old, Is.EqualTo(FixedPoint2.New(amount)));
            Assert.That(pool.Current, Is.EqualTo(before.Current - cost));
            Assert.That(pool.Energy, Is.EqualTo(before.Energy - cost));
        });
    }

    private FixedPoint2 Blunt(EntityUid? target = null) => Server.System<DamageableSystem>()
        .GetAllDamage(target ?? STarget!.Value).DamageDict.GetValueOrDefault("Blunt");
}
