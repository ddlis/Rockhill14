using System.Numerics;
using Content.Client.Rockhill;
using Content.Client.UserInterface.Systems.Rockhill;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.Rockhill;
using Content.Shared.Damage.Systems;
using Content.Shared.Rockhill;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillEyeTargetTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [Test]
    public void NativeSexSpecificEyePixelsKeepTheSidesApart()
    {
        Assert.That(RockhillRail.BodyTargetFor("left-eye"), Is.EqualTo(RockhillHitZone.LeftEye));
        Assert.That(RockhillRail.BodyTargetFor("right-eye"), Is.EqualTo(RockhillHitZone.RightEye));
        Assert.That(RockhillRail.BodyTargetFor("head"), Is.EqualTo(RockhillHitZone.Head));
        Assert.That(RockhillRail.EyeZoneBounds(RockhillHitZone.LeftEye, false).TopLeft, Is.EqualTo(new Vector2(33, 13)));
        Assert.That(RockhillRail.EyeZoneBounds(RockhillHitZone.RightEye, false).TopLeft, Is.EqualTo(new Vector2(29, 13)));
        Assert.That(RockhillRail.EyeZoneBounds(RockhillHitZone.LeftEye, true).TopLeft, Is.EqualTo(new Vector2(33, 15)));
        Assert.That(RockhillRail.EyeZoneBounds(RockhillHitZone.RightEye, true).TopLeft, Is.EqualTo(new Vector2(29, 15)));
        Assert.That(RockhillRail.EyeZoneBounds(RockhillHitZone.RightEye, true).Size, Is.EqualTo(new Vector2(3, 3)));
    }

    [Test]
    public void OriginalMouthPixelsKeepEyesAndHeadIndependent()
    {
        Assert.That(RockhillRail.BodyTargetFor("mouth"), Is.EqualTo(RockhillHitZone.Jaw));
        Assert.That(RockhillRail.MouthZoneBounds(false).TopLeft, Is.EqualTo(new Vector2(31, 20)));
        Assert.That(RockhillRail.MouthZoneBounds(true).TopLeft, Is.EqualTo(new Vector2(31, 21)));
        foreach (var female in new[] { false, true })
        {
            var mouth = RockhillRail.MouthZoneBounds(female);
            Assert.That(mouth.Size, Is.EqualTo(new Vector2(3, 3)));
            Assert.That(mouth.Top, Is.GreaterThan(RockhillRail.EyeZoneBounds(RockhillHitZone.LeftEye, female).Bottom));
        }
    }

    [Test]
    public async Task AimedMouthHitUsesJawAndNativeArmor()
    {
        await SpawnTarget("MobHuman");
        await AddAtmosphere();
        var victim = STarget!.Value;
        await Client.WaitPost(() => Client.System<RockhillMovementInputSystem>().SelectHitZone(RockhillHitZone.Jaw));
        await RunTicks(6);
        await SetCombatMode(true);
        await Server.WaitAssertion(() =>
        {
            var body = SEntMan.GetComponent<RockhillVitalityComponent>(victim);
            var damage = Server.System<DamageableSystem>();
            Assert.That(SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer).Aim, Is.EqualTo(RockhillHitZone.Jaw));
            damage.SetDamageModifierSetId(victim, "SlimePet");
            Assert.That(SMelee.TryGetWeapon(SPlayer, out var weapon, out var weaponComponent), Is.True);
            SMelee.AttemptLightAttack(SPlayer, weapon, weaponComponent!, victim);
            Assert.That(RockhillVitalitySystem.TotalPhysical(body, RockhillHitZone.Jaw), Is.GreaterThan(0));
            Assert.That(RockhillVitalitySystem.TotalPhysical(body, RockhillHitZone.Head), Is.Zero);
            Assert.That(RockhillVitalitySystem.TotalPhysical(body, RockhillHitZone.LeftEye), Is.Zero);
            Assert.That(RockhillVitalitySystem.TotalPhysical(body, RockhillHitZone.RightEye), Is.Zero);
            Assert.That(body.ScopedMeleeZone, Is.Null);
        });
    }

    [Test]
    public async Task ServerEyeHitFollowsSelectedSideAndStillHonorsNativeArmor()
    {
        await SpawnTarget("MobHuman");
        await AddAtmosphere();
        var victim = STarget!.Value;

        await Client.WaitPost(() => Client.System<RockhillMovementInputSystem>().SelectHitZone(RockhillHitZone.RightEye));
        await RunTicks(6);
        await SetCombatMode(true);
        var protectedDamage = 0f;
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer).Aim, Is.EqualTo(RockhillHitZone.RightEye));
            var body = SEntMan.GetComponent<RockhillVitalityComponent>(victim);
            Server.System<DamageableSystem>().SetDamageModifierSetId(victim, "SlimePet");
            Assert.That(SMelee.TryGetWeapon(SPlayer, out var weapon, out var weaponComponent), Is.True);
            SMelee.AttemptLightAttack(SPlayer, weapon, weaponComponent!, victim);

            protectedDamage = RockhillVitalitySystem.TotalPhysical(body, RockhillHitZone.RightEye);
            Assert.That(protectedDamage, Is.GreaterThan(0f));
            Assert.That(RockhillVitalitySystem.TotalPhysical(body, RockhillHitZone.LeftEye), Is.Zero);
            Assert.That(RockhillVitalitySystem.TotalPhysical(body, RockhillHitZone.Head), Is.Zero);
            Assert.That(body.GetWoundOpacity(RockhillHitZone.RightEye), Is.GreaterThan(0));
            Assert.That(body.GetWoundOpacity(RockhillHitZone.Chest), Is.Zero, "Bits for appended eyes must never wrap into the torso.");
            Assert.That(body.ScopedMeleeZone, Is.Null);
        });
        await RunSeconds(1.5f);

        await Client.WaitPost(() => Client.System<RockhillMovementInputSystem>().SelectHitZone(RockhillHitZone.LeftEye));
        await RunTicks(6);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer).Aim, Is.EqualTo(RockhillHitZone.LeftEye));
            var body = SEntMan.GetComponent<RockhillVitalityComponent>(victim);
            Server.System<DamageableSystem>().SetDamageModifierSetId(victim, null);
            Assert.That(SMelee.TryGetWeapon(SPlayer, out var weapon, out var weaponComponent), Is.True);
            SMelee.AttemptLightAttack(SPlayer, weapon, weaponComponent!, victim);

            Assert.That(RockhillVitalitySystem.TotalPhysical(body, RockhillHitZone.LeftEye),
                Is.EqualTo(protectedDamage * 2f).Within(0.02f));
            Assert.That(RockhillVitalitySystem.TotalPhysical(body, RockhillHitZone.RightEye), Is.EqualTo(protectedDamage));
            Assert.That(RockhillVitalitySystem.TotalPhysical(body, RockhillHitZone.Head), Is.Zero);
            Assert.That(RockhillVitalitySystem.TotalPhysical(body, RockhillHitZone.Chest), Is.Zero);
        });
    }
}
