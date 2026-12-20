using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Body.Systems;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Movement.Components;
using Content.Shared.Rockhill;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillWoundsTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    private static DamageSpecifier Pack(string type, float amount) => new()
    {
        DamageDict = { [type] = FixedPoint2.New(amount) }
    };

    [Test]
    public async Task PostArmorWoundsReplicateToTheOwnerAndHealingUpdatesHeart()
    {
        await Server.WaitAssertion(() =>
        {
            var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
            var damage = Server.System<DamageableSystem>();
            damage.SetDamageModifierSetId(SPlayer, "SlimePet");

            anatomy.ScopedMeleeZone = RockhillHitZone.Head;
            var hpBefore = anatomy.Health;
            damage.ChangeDamage(SPlayer, Pack("Blunt", 120), ignoreGlobalModifiers: true);
            Assert.That(anatomy.GetWoundVisual(RockhillHitZone.Head),
                Is.EqualTo(new RockhillWoundVisual(RockhillWoundKind.Bruise, RockhillWoundSeverity.Moderate)));
            Assert.That(anatomy.Health, Is.EqualTo(hpBefore), "Head bruising changes the trauma heart without subtracting global HP.");
            Assert.That(anatomy.HeartDamage, Is.EqualTo(30));

            damage.SetDamageModifierSetId(SPlayer, null);
            anatomy.ScopedMeleeZone = RockhillHitZone.RightArm;
            damage.ChangeDamage(SPlayer, Pack("Slash", 77), ignoreResistances: true, ignoreGlobalModifiers: true);
            anatomy.ScopedMeleeZone = RockhillHitZone.LeftLeg;
            damage.ChangeDamage(SPlayer, Pack("Piercing", 34), ignoreResistances: true, ignoreGlobalModifiers: true);
            anatomy.ScopedMeleeZone = RockhillHitZone.RightLeg;
            damage.ChangeDamage(SPlayer, Pack("Heat", 11), ignoreResistances: true, ignoreGlobalModifiers: true);
            anatomy.ScopedMeleeZone = null;
        });

        await RunTicks(8);
        await Client.WaitAssertion(() =>
        {
            var owner = CEntMan.GetComponent<RockhillVitalityComponent>(CPlayer);
            Assert.That(owner.GetWoundVisual(RockhillHitZone.Head),
                Is.EqualTo(new RockhillWoundVisual(RockhillWoundKind.Bruise, RockhillWoundSeverity.Moderate)));
            Assert.That(owner.GetWoundVisual(RockhillHitZone.RightArm),
                Is.EqualTo(new RockhillWoundVisual(RockhillWoundKind.Cut, RockhillWoundSeverity.Severe)));
            Assert.That(owner.GetWoundVisual(RockhillHitZone.LeftLeg),
                Is.EqualTo(new RockhillWoundVisual(RockhillWoundKind.Puncture, RockhillWoundSeverity.Moderate)));
            Assert.That(owner.GetWoundVisual(RockhillHitZone.RightLeg),
                Is.EqualTo(new RockhillWoundVisual(RockhillWoundKind.Burn, RockhillWoundSeverity.Minor)));
            Assert.That(owner.GetWoundVisual(RockhillHitZone.LeftArm).Severity, Is.EqualTo(RockhillWoundSeverity.None));
            Assert.That(owner.HeartDamage, Is.EqualTo(30));
            Assert.That(owner.LocalDamage, Is.Empty, "The complete server injury ledger is not replicated.");
        });

        await Server.WaitAssertion(() =>
        {
            var damage = Server.System<DamageableSystem>();
            damage.ChangeDamage(SPlayer, Pack("Blunt", -60), ignoreResistances: true, ignoreGlobalModifiers: true);
        });

        await RunTicks(8);
        await Client.WaitAssertion(() =>
        {
            var owner = CEntMan.GetComponent<RockhillVitalityComponent>(CPlayer);
            Assert.That(owner.GetWoundVisual(RockhillHitZone.Head).Severity, Is.EqualTo(RockhillWoundSeverity.None));
            Assert.That(owner.HeartDamage, Is.LessThan(30));
            Assert.That(owner.GetWoundVisual(RockhillHitZone.RightArm).Kind, Is.EqualTo(RockhillWoundKind.Cut));
        });
    }

    [Test]
    public async Task NativeMeleeAndWalkingReactToTheirOwnLimbAndRecoverWithTreatment()
    {
        await Server.WaitAssertion(() =>
        {
            var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
            var damage = Server.System<DamageableSystem>();
            var hands = Server.System<SharedHandsSystem>();
            Assert.That(hands.TryGetHand(SPlayer, hands.GetActiveHand(SPlayer), out var hand), Is.True);
            var active = hand!.Value.Location == HandLocation.Left ? RockhillHitZone.LeftArm : RockhillHitZone.RightArm;
            var offHand = active == RockhillHitZone.LeftArm ? RockhillHitZone.RightArm : RockhillHitZone.LeftArm;
            var walkSpeed = SEntMan.GetComponent<MovementSpeedModifierComponent>(SPlayer);
            var originalSpeed = walkSpeed.CurrentWalkSpeed;
            Assert.That(SMelee.TryGetWeapon(SPlayer, out var weapon, out var weaponComp), Is.True);
            var originalRate = SMelee.GetAttackRate(weapon, SPlayer, weaponComp);

            anatomy.ScopedMeleeZone = offHand;
            damage.ChangeDamage(SPlayer, Pack("Blunt", 65), ignoreResistances: true, ignoreGlobalModifiers: true);
            Assert.That(SMelee.GetAttackRate(weapon, SPlayer, weaponComp), Is.EqualTo(originalRate));

            anatomy.ScopedMeleeZone = active;
            damage.ChangeDamage(SPlayer, Pack("Blunt", 74), ignoreResistances: true, ignoreGlobalModifiers: true);
            Assert.That(SMelee.GetAttackRate(weapon, SPlayer, weaponComp), Is.EqualTo(originalRate * 0.70f).Within(0.001f));
            Assert.That(walkSpeed.CurrentWalkSpeed, Is.EqualTo(originalSpeed));

            anatomy.ScopedMeleeZone = RockhillHitZone.LeftLeg;
            damage.ChangeDamage(SPlayer, Pack("Piercing", 35), ignoreResistances: true, ignoreGlobalModifiers: true);
            Assert.That(walkSpeed.CurrentWalkSpeed, Is.EqualTo(originalSpeed * 0.85f).Within(0.001f));
            Assert.That(anatomy.ImpairedLeg, Is.False, "A moderate wound is not the original maximum-injury flag.");

            damage.ChangeDamage(SPlayer, Pack("Piercing", 65), ignoreResistances: true, ignoreGlobalModifiers: true);
            Assert.That(anatomy.ImpairedLeg, Is.True);
            Assert.That(walkSpeed.CurrentWalkSpeed, Is.EqualTo(originalSpeed * 0.65f).Within(0.001f));

            damage.ChangeDamage(SPlayer, Pack("Piercing", -100), ignoreResistances: true, ignoreGlobalModifiers: true);
            damage.ChangeDamage(SPlayer, Pack("Blunt", -60), ignoreResistances: true, ignoreGlobalModifiers: true);
            anatomy.ScopedMeleeZone = null;
            Assert.That(walkSpeed.CurrentWalkSpeed, Is.EqualTo(originalSpeed).Within(0.001f));
            Assert.That(SMelee.GetAttackRate(weapon, SPlayer, weaponComp), Is.EqualTo(originalRate).Within(0.001f));
            Assert.That(anatomy.GetWoundVisual(offHand).Severity, Is.EqualTo(RockhillWoundSeverity.Severe));

            damage.ChangeDamage(SPlayer, Pack("Poison", 70), ignoreResistances: true, ignoreGlobalModifiers: true);
            Assert.That(anatomy.Health.Float(), Is.EqualTo(30f).Within(0.01f));
            Assert.That(walkSpeed.CurrentWalkSpeed, Is.EqualTo(originalSpeed * 0.70f).Within(0.001f),
                "Rockhill Human keeps the native systemic slowdown when actual HP falls.");

            var dwarf = SEntMan.SpawnAttachedTo("MobDwarf", SEntMan.GetCoordinates(TargetCoords));
            var dwarfSpeed = SEntMan.GetComponent<MovementSpeedModifierComponent>(dwarf);
            var dwarfNormal = dwarfSpeed.CurrentWalkSpeed;
            Assert.That(SEntMan.HasComponent<RockhillVitalityComponent>(dwarf), Is.False);
            damage.ChangeDamage(dwarf, Pack("Blunt", 70), ignoreResistances: true, ignoreGlobalModifiers: true);
            Assert.That(dwarfSpeed.CurrentWalkSpeed, Is.EqualTo(dwarfNormal * 0.70f).Within(0.001f),
                "Non-Human species still slow on their original aggregate damage.");
        });
    }

    [Test]
    public async Task HeartRefreshesAfterChangingBloodWithoutAnInjury()
    {
        await Server.WaitAssertion(() =>
        {
            var blood = Server.System<BloodstreamSystem>();
            Assert.That(blood.TryRegulateBloodLevel(SPlayer, 500, referenceFactor: 0.45f), Is.True);
        });
        await RunTicks(24);
        await Client.WaitAssertion(() =>
        {
            var owner = CEntMan.GetComponent<RockhillVitalityComponent>(CPlayer);
            Assert.That(owner.HeartDamage, Is.GreaterThanOrEqualTo(45));
            Assert.That(owner.WoundVisuals, Is.Zero,
                "Circulation affects the heart but doesn't invent a wound in a body part.");
        });
    }
}
