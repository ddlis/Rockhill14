using System.Linq;
using Content.Client.Rockhill;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.ActionBlocker;
using Content.Shared.Body;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Rockhill;
using Content.Server.Rockhill;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillNeckWoundTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    private void Apply(EntityUid target, string type, float amount, RockhillHitZone? zone = null)
    {
        var vitality = SEntMan.GetComponent<RockhillVitalityComponent>(target);
        var previous = vitality.ScopedMeleeZone;
        vitality.ScopedMeleeZone = zone;
        try
        {
            Server.System<DamageableSystem>().ChangeDamage(target,
                new DamageSpecifier { DamageDict = { [type] = FixedPoint2.New(amount) } },
                ignoreResistances: true, ignoreGlobalModifiers: true);
        }
        finally
        {
            vitality.ScopedMeleeZone = previous;
        }
    }

    [Test]
    public async Task NativeNeckAimDoesNotAssignImpactToHeadOrTorso()
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        await Client.WaitPost(() => Client.System<RockhillMovementInputSystem>().SelectHitZone(RockhillHitZone.Neck));
        await RunTicks(8);
        await SetCombatMode(true);
        await Server.WaitAssertion(() =>
        {
            var attacker = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
            Assert.That(attacker.Aim, Is.EqualTo(RockhillHitZone.Neck));
            var target = STarget!.Value;
            var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(target);
            var headBefore = RockhillVitalitySystem.TotalPhysical(anatomy, RockhillHitZone.Head);
            var chestBefore = RockhillVitalitySystem.TotalPhysical(anatomy, RockhillHitZone.Chest);
            var hpBefore = anatomy.Health;
            Assert.That(SMelee.TryGetWeapon(SPlayer, out var weapon, out var weaponComp), Is.True);
            SMelee.AttemptLightAttack(SPlayer, weapon, weaponComp!, target);

            Assert.That(RockhillVitalitySystem.TotalPhysical(anatomy, RockhillHitZone.Neck), Is.GreaterThan(0));
            Assert.That(RockhillVitalitySystem.TotalPhysical(anatomy, RockhillHitZone.Head), Is.EqualTo(headBefore));
            Assert.That(RockhillVitalitySystem.TotalPhysical(anatomy, RockhillHitZone.Chest), Is.EqualTo(chestBefore));
            Assert.That(anatomy.Health, Is.EqualTo(hpBefore));
        });
    }

    [Test]
    public async Task NeckHealingIsSeparateAndSevereNeckTraumaOnlyRestrictsSoftCriticalCrawling()
    {
        await AddAtmosphere();
        await Server.WaitAssertion(() =>
        {
            var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
            var mob = SEntMan.GetComponent<MobStateComponent>(SPlayer);
            var blocker = Server.System<ActionBlockerSystem>();
            Apply(SPlayer, "Blunt", 185, RockhillHitZone.Neck);
            Apply(SPlayer, "Heat", 24, RockhillHitZone.Head);
            Assert.That(anatomy.GetWoundVisual(RockhillHitZone.Neck),
                Is.EqualTo(new RockhillWoundVisual(RockhillWoundKind.Bruise, RockhillWoundSeverity.Severe)));
            Assert.That(anatomy.GetWoundVisual(RockhillHitZone.Head).Kind, Is.EqualTo(RockhillWoundKind.Burn));
            Assert.That(anatomy.NeckTraumaPreventsCrawl, Is.True);
            Assert.That(mob.CurrentState, Is.EqualTo(MobState.Alive));
            Assert.That(blocker.CanMove(SPlayer), Is.True);
            anatomy.AllowSoftCriticalHealth = true;
            Apply(SPlayer, "Poison", 110);
            Assert.That(anatomy.SoftCritical, Is.True);
            Assert.That(blocker.CanMove(SPlayer), Is.False);
            Assert.That(blocker.CanSpeak(SPlayer, localWhisper: true), Is.True);
        });
        await RunTicks(8);
        await Client.WaitAssertion(() =>
        {
            var anatomy = CEntMan.GetComponent<RockhillVitalityComponent>(CPlayer);
            Assert.That(anatomy.GetWoundVisual(RockhillHitZone.Neck).Kind, Is.EqualTo(RockhillWoundKind.Bruise));
            Assert.That(anatomy.GetWoundVisual(RockhillHitZone.Head).Kind, Is.EqualTo(RockhillWoundKind.Burn));
            Assert.That(anatomy.NeckTraumaPreventsCrawl, Is.True);
        });
        await Server.WaitAssertion(() =>
        {
            Apply(SPlayer, "Blunt", -185);
            var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
            Assert.That(anatomy.GetWoundVisual(RockhillHitZone.Neck).Severity, Is.EqualTo(RockhillWoundSeverity.None));
            Assert.That(anatomy.GetWoundVisual(RockhillHitZone.Head).Kind, Is.EqualTo(RockhillWoundKind.Burn));
            Assert.That(anatomy.SoftCritical, Is.True);
            Assert.That(Server.System<ActionBlockerSystem>().CanMove(SPlayer), Is.True);
        });
    }

    [Test]
    public async Task MissingHeadSocketRoutesNewNeckDamageToChest()
    {
        await Server.WaitAssertion(() =>
        {
            var body = Server.System<BodySystem>();
            var container = Server.System<SharedContainerSystem>();
            var head = body.EnumerateOrgans<OrganComponent>(SPlayer).Single(organ => organ.Comp1.Category == "Head");
            Assert.That(container.TryGetContainer(SPlayer, BodyComponent.ContainerID, out var organs), Is.True);
            Assert.That(container.Remove(head.Owner, organs!, force: true), Is.True);

            var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
            var chestBefore = RockhillVitalitySystem.TotalPhysical(anatomy, RockhillHitZone.Chest);
            Apply(SPlayer, "Blunt", 20, RockhillHitZone.Neck);
            Assert.That(RockhillVitalitySystem.TotalPhysical(anatomy, RockhillHitZone.Neck), Is.Zero);
            Assert.That(RockhillVitalitySystem.TotalPhysical(anatomy, RockhillHitZone.Chest), Is.EqualTo(chestBefore + 20f));
        });
    }
}
