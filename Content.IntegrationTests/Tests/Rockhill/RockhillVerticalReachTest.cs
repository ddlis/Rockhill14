using Content.Client.UserInterface.Systems.Rockhill;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.CombatMode;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Rockhill;
using Content.Shared.Standing;
using Content.Shared.Weapons.Melee;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillVerticalReachTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [Test]
    public void NativeReachTableAndFootSelectionUseDistinctPreciseZones()
    {
        var canReach = SharedMeleeWeaponSystem.CanReachRockhillZone;
        var foot = RockhillHitZone.LeftFoot;
        var leg = RockhillHitZone.LeftLeg;
        Assert.That(RockhillRail.BodyTargetFor("left-foot"), Is.EqualTo(foot));
        Assert.That(RockhillRail.BodyTargetFor("right-foot"), Is.EqualTo(RockhillHitZone.RightFoot));
        Assert.That(RockhillRail.FootZoneBounds(foot, false).Width, Is.EqualTo(12f));
        Assert.That(RockhillRail.FootZoneBounds(foot, true).Width, Is.EqualTo(7f));
        Assert.That(new RockhillWoundVisual(RockhillWoundKind.Bruise, RockhillWoundSeverity.Severe).Pack(foot), Is.Zero);
        Assert.That(canReach(foot, false, false, null), Is.False);
        Assert.That(canReach(leg, false, false, null), Is.False);
        Assert.That(canReach(leg, false, false, RockhillWeaponLength.Normal), Is.True);
        Assert.That(canReach(foot, false, false, RockhillWeaponLength.Short), Is.False);
        Assert.That(canReach(foot, false, false, RockhillWeaponLength.Normal), Is.False);
        Assert.That(canReach(foot, false, false, RockhillWeaponLength.Long), Is.True);
        Assert.That(canReach(foot, true, false, null), Is.True);
        Assert.That(canReach(RockhillHitZone.LeftArm, true, false, null), Is.False);
        Assert.That(canReach(RockhillHitZone.LeftArm, true, false, RockhillWeaponLength.Normal), Is.True);
        Assert.That(canReach(RockhillHitZone.Stomach, true, false, RockhillWeaponLength.Short), Is.True);
        Assert.That(canReach(RockhillHitZone.Chest, true, false, RockhillWeaponLength.Normal), Is.False);
        Assert.That(canReach(RockhillHitZone.Head, true, false, RockhillWeaponLength.Great), Is.True);
        Assert.That(canReach(foot, false, true, null), Is.True);
        Assert.That(canReach(RockhillHitZone.LeftHand, false, true, null), Is.True);
        Assert.That(canReach(RockhillHitZone.RightHand, false, false, RockhillWeaponLength.Long), Is.True);
        Assert.That(canReach(RockhillHitZone.LeftHand, true, false, RockhillWeaponLength.Short), Is.True);
        Assert.That(canReach(RockhillHitZone.RightHand, true, false, RockhillWeaponLength.Normal), Is.True);
        Assert.That(canReach(RockhillHitZone.LeftHand, true, false, null), Is.False);
    }

    [Test]
    public async Task MaceChecksActualPostureAndRoutesReachableFootToLegLedger()
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        await PlaceInHands("RockhillIronMace");
        await RunSeconds(1.2f);
        await Server.WaitAssertion(() =>
        {
            var victim = STarget!.Value;
            var melee = Server.System<SharedMeleeWeaponSystem>();
            var standing = Server.System<StandingStateSystem>();
            var attacker = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
            var body = SEntMan.GetComponent<RockhillVitalityComponent>(victim);
            var damage = Server.System<DamageableSystem>();
            Server.System<SharedCombatModeSystem>().SetInCombatMode(SPlayer, true);
            Assert.That(melee.TryGetWeapon(SPlayer, out var item, out var weapon), Is.True);
            attacker.Aim = RockhillHitZone.LeftFoot;
            Assert.That(melee.AttemptLightAttack(SPlayer, item, weapon!, victim), Is.False);
            Assert.That(damage.GetAllDamage(victim).GetTotal(), Is.EqualTo(FixedPoint2.Zero));

            Assert.That(standing.Down(SPlayer, playSound: false, dropHeldItems: false, force: true), Is.True);
            attacker.Aim = RockhillHitZone.Head;
            Assert.That(melee.AttemptLightAttack(SPlayer, item, weapon!, victim), Is.False);

            attacker.Aim = RockhillHitZone.LeftFoot;
            Assert.That(melee.AttemptLightAttack(SPlayer, item, weapon!, victim), Is.True);
            Assert.That(body.LocalDamage.ContainsKey(RockhillHitZone.LeftFoot), Is.False);
            Assert.That(body.LocalDamage[RockhillHitZone.LeftLeg].DamageDict["Blunt"], Is.EqualTo(FixedPoint2.New(20)));
            Assert.That(body.GetWoundVisual(RockhillHitZone.Chest).Severity, Is.EqualTo(RockhillWoundSeverity.None));
        });
    }
}
