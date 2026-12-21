using System.Linq;
using System.Numerics;
using Content.Client.Rockhill;
using Content.Client.UserInterface.Systems.Rockhill;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.Rockhill;
using Content.Shared.ActionBlocker;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction.Components;
using Content.Shared.Rockhill;
using Content.Shared.Wieldable;
using Content.Shared.Wieldable.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillArmFunctionTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [TestCase(true)]
    [TestCase(false)]
    public async Task ExactlyOneHandDropsAndCannotPickUpUntilItsSharedArmLedgerHeals(bool left)
    {
        await AddAtmosphere();
        await Server.WaitAssertion(() =>
        {
            var hands = Server.System<SharedHandsSystem>();
            var wield = Server.System<SharedWieldableSystem>();
            var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
            var (hurt, healthy) = HandPair(hands, left);
            var limb = left ? RockhillHitZone.LeftArm : RockhillHitZone.RightArm;
            var handAim = left ? RockhillHitZone.LeftHand : RockhillHitZone.RightHand;
            var wrench = Spawn("Wrench");
            var mace = Spawn("RockhillIronMace");
            Assert.That(hands.TryPickup(SPlayer, wrench, hurt), Is.True);
            Assert.That(hands.TryPickup(SPlayer, mace, healthy), Is.True);
            hands.TrySetActiveHand(SPlayer, hurt);
            Assert.That(hands.GetActiveHand(SPlayer), Is.EqualTo(hurt));

            Apply(handAim, "Heat", 40);
            Apply(limb, "Blunt", 59);
            Assert.That(hands.GetHeldItem(SPlayer, hurt), Is.EqualTo(wrench));
            Assert.That(hands.IsRockhillHandUsable(SPlayer, hurt), Is.True);
            Apply(handAim, "Blunt", 1);

            Assert.That(RockhillVitalitySystem.TotalPhysical(anatomy, limb), Is.EqualTo(100f));
            Assert.That(anatomy.LocalDamage.ContainsKey(handAim), Is.False);
            Assert.That(hands.GetHeldItem(SPlayer, hurt), Is.Null);
            Assert.That(hands.GetHeldItem(SPlayer, healthy), Is.EqualTo(mace));
            Assert.That(hands.GetActiveHand(SPlayer), Is.EqualTo(healthy));
            Assert.That(hands.TryPickup(SPlayer, wrench, hurt), Is.False);
            Assert.That(wield.TryWield(mace, SPlayer), Is.False);
            var blocker = Server.System<ActionBlockerSystem>();
            Assert.That(blocker.CanUseHeldEntity(SPlayer, mace), Is.True);
            Assert.That(blocker.CanAttack(SPlayer), Is.True);
            Assert.That(hands.TrySetActiveHand(SPlayer, hurt), Is.True);
            Assert.That(blocker.CanAttack(SPlayer), Is.False);
            Assert.That(hands.TrySetActiveHand(SPlayer, healthy), Is.True);

            Apply(limb, "Blunt", -1);
            Assert.That(hands.IsRockhillHandUsable(SPlayer, hurt), Is.True);
            Assert.That(hands.TryPickup(SPlayer, wrench, hurt), Is.True);
            Assert.That(wield.TryWield(mace, SPlayer), Is.True);
        });
    }

    [Test]
    public async Task DisabledHandUnwieldsButDoesNotForceDropAnUnremovableItem()
    {
        await AddAtmosphere();
        await Server.WaitAssertion(() =>
        {
            var hands = Server.System<SharedHandsSystem>();
            var wield = Server.System<SharedWieldableSystem>();
            var (left, right) = HandPair(hands, true);
            var mace = Spawn("RockhillIronMace");
            Assert.That(hands.TryPickup(SPlayer, mace, left), Is.True);
            hands.TrySetActiveHand(SPlayer, left);
            Assert.That(hands.GetActiveHand(SPlayer), Is.EqualTo(left));
            Assert.That(wield.TryWield(mace, SPlayer), Is.True);
            Assert.That(hands.GetHeldItem(SPlayer, right), Is.Not.Null);
            SEntMan.AddComponent<UnremoveableComponent>(mace);
            Apply(RockhillHitZone.LeftArm, "Blunt", 100);

            Assert.That(SEntMan.GetComponent<WieldableComponent>(mace).Wielded, Is.False);
            Assert.That(hands.GetHeldItem(SPlayer, left), Is.EqualTo(mace));
            Assert.That(Server.System<ActionBlockerSystem>().CanUseHeldEntity(SPlayer, mace), Is.False);
            Assert.That(hands.TryUseItemInHand(SPlayer, handName: left), Is.False);
            Assert.That(wield.CanWield(mace, SPlayer, quiet: true), Is.False);
        });
        // Wieldable queues its virtual support item for deletion at the end of the tick.
        await RunTicks(2);
        await Server.WaitAssertion(() =>
        {
            var hands = Server.System<SharedHandsSystem>();
            var (_, right) = HandPair(hands, true);
            Assert.That(hands.GetHeldItem(SPlayer, right), Is.Null);
        });
    }

    [Test]
    public async Task ArteryAndDislocationKeepTheirIndependentTenAndTwentySecondWindows()
    {
        await AddAtmosphere();
        await Server.WaitAssertion(() =>
        {
            Apply(RockhillHitZone.RightArm, "Blunt", 40);
            var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
            var now = Server.ResolveDependency<IGameTiming>().CurTime;
            anatomy.LocalArterialBleeding[RockhillHitZone.LeftArm] = new("Slash", 0, now + TimeSpan.FromSeconds(10));
            anatomy.BoneInjuries[RockhillHitZone.RightArm] = new(0, "Blunt", 40, "Blunt", now + TimeSpan.FromSeconds(20));
        });
        await RunTicks(2);
        await Server.WaitAssertion(() =>
        {
            var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
            Assert.That(anatomy.LeftHandDisabled && anatomy.RightHandDisabled, Is.True);
        });
        await RunSeconds(10.3f);
        await Server.WaitAssertion(() =>
        {
            var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
            Assert.That(anatomy.LeftHandDisabled, Is.False);
            Assert.That(anatomy.RightHandDisabled, Is.True);
        });
        await RunSeconds(10.1f);
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer).RightHandDisabled, Is.False));
    }

    [Test]
    public async Task HandAimHasNativeDistinctHudBoundsAndUsesTheExistingArmLedger()
    {
        var left = RockhillRail.BodyTargetFor("left-hand");
        var right = RockhillRail.BodyTargetFor("right-hand");
        Assert.That(left, Is.EqualTo(RockhillHitZone.LeftHand));
        Assert.That(right, Is.EqualTo(RockhillHitZone.RightHand));
        Assert.That(RockhillRail.HandZoneBounds(left, female: false).TopLeft, Is.EqualTo(new Vector2(47, 40)));
        Assert.That(RockhillRail.HandZoneBounds(right, female: true).TopLeft, Is.EqualTo(new Vector2(19, 43)));
        await Client.WaitPost(() => Client.System<RockhillMovementInputSystem>().SelectHitZone(left));
        await RunTicks(8);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer).Aim, Is.EqualTo(left));
            Assert.That(Server.System<RockhillVitalitySystem>().ResolveZone(SPlayer, left), Is.EqualTo(RockhillHitZone.LeftArm));
        });
    }

    private (string, string) HandPair(SharedHandsSystem hands, bool left)
    {
        var hurt = hands.EnumerateHands(SPlayer).First(hand => hands.TryGetHand(SPlayer, hand, out var info) &&
            info.Value.Location == (left ? HandLocation.Left : HandLocation.Right));
        var healthy = hands.EnumerateHands(SPlayer).First(hand => hands.TryGetHand(SPlayer, hand, out var info) &&
            info.Value.Location == (left ? HandLocation.Right : HandLocation.Left));
        return (hurt, healthy);
    }

    private EntityUid Spawn(string prototype) => SEntMan.SpawnAtPosition(prototype, SEntMan.GetCoordinates(TargetCoords));

    private void Apply(RockhillHitZone aim, string kind, int amount)
    {
        var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
        anatomy.ScopedMeleeZone = aim;
        try
        {
            Server.System<DamageableSystem>().ChangeDamage(SPlayer,
                new DamageSpecifier { DamageDict = { [kind] = amount } },
                ignoreResistances: true, ignoreGlobalModifiers: true);
        }
        finally
        {
            anatomy.ScopedMeleeZone = null;
        }
    }
}
