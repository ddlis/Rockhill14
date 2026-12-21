using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.Rockhill;
using Content.Shared.ActionBlocker;
using Content.Shared.CombatMode;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Rockhill;
using Content.Shared.Input;
using Content.Shared.Throwing;
using Content.Shared.Weapons.Melee;
using Robust.Shared.Map;
using Content.Shared.Standing;
using Content.Shared.Stunnable;
using Robust.Shared.GameObjects;
using Robust.Shared.Audio.Components;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillGrappleTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";
    private RockhillGrappleSystem Grip => Server.System<RockhillGrappleSystem>();
    private SharedHandsSystem Hands => Server.System<SharedHandsSystem>();
    private ActionBlockerSystem Blocker => Server.System<ActionBlockerSystem>();
    private PullingSystem Pulling => Server.System<PullingSystem>();

    [Test]
    public async Task TwoSameZoneGripsRemainSeparateAndInjuringOneArmReleasesOnlyItsGrip()
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        var first = EntityUid.Invalid;
        var second = EntityUid.Invalid;
        await Server.WaitAssertion(() =>
        {
            var victim = STarget!.Value;
            SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer).Aim = RockhillHitZone.LeftHand;
            SetHand(HandLocation.Left);
            var stamina = SEntMan.GetComponent<RockhillSprintComponent>(SPlayer);
            var before = stamina.Current;
            Assert.That(Grip.TryGrab(SPlayer, victim, HandLocation.Left), Is.True);
            Assert.That(stamina.Current, Is.EqualTo(before - 8f)); // no legacy double-charge
            first = Hands.GetActiveItem(SPlayer)!.Value;
            Assert.That(SEntMan.GetComponent<RockhillGripItemComponent>(first).Zone, Is.EqualTo(RockhillHitZone.LeftHand));
            Assert.That(Blocker.CanMove(victim), Is.False);
            Assert.That(Blocker.CanMove(SPlayer), Is.True);
            Assert.That(Grip.TryGrab(SPlayer, victim, HandLocation.Left), Is.False);
        });

        await RunSeconds(1.3f);
        await Server.WaitAssertion(() =>
        {
            SetHand(HandLocation.Right);
            Assert.That(Grip.TryGrab(SPlayer, STarget!.Value, HandLocation.Right), Is.True);
            second = Hands.GetActiveItem(SPlayer)!.Value;
            Assert.That(second, Is.Not.EqualTo(first));
            Assert.That(SEntMan.GetComponent<RockhillGripItemComponent>(second).Zone, Is.EqualTo(RockhillHitZone.LeftHand));
            Assert.That(SEntMan.GetComponent<RockhillGripItemComponent>(first).Aggressive, Is.False);
            Assert.That(SEntMan.GetComponent<RockhillGripItemComponent>(second).Aggressive, Is.False);
            Assert.That(Grip.Release(STarget.Value, second), Is.False, "Cannot release somebody else's grip item.");
            var body = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
            body.ScopedMeleeZone = RockhillHitZone.LeftArm;
            Server.System<DamageableSystem>().ChangeDamage(SPlayer,
                new DamageSpecifier { DamageDict = { ["Blunt"] = 100 } },
                ignoreResistances: true, ignoreGlobalModifiers: true);
            body.ScopedMeleeZone = null;
        });

        await RunTicks(4);
        await Server.WaitAssertion(() =>
        {
            var victim = STarget!.Value;
            Assert.That(Hands.GetHeldItem(SPlayer, Hand(HandLocation.Left)), Is.Null);
            Assert.That(Hands.GetActiveItem(SPlayer), Is.EqualTo(second));
            Assert.That(Pulling.IsRockhillGrapple(SPlayer, victim), Is.True);
            Assert.That(Grip.Release(SPlayer, second), Is.True);
            Assert.That(Pulling.IsRockhillGrapple(SPlayer, victim), Is.False);
            Assert.That(Blocker.CanMove(victim), Is.True);
        });
    }

    [Test]
    public async Task CombatBraceRequiresAnUpgradeAndResistIsExplicit()
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        var item = EntityUid.Invalid;
        await Server.WaitAssertion(() =>
        {
            var victim = STarget!.Value;
            Server.System<SharedCombatModeSystem>().SetInCombatMode(victim, true);
            SetHand(HandLocation.Right);
            Assert.That(Grip.TryGrab(SPlayer, victim, HandLocation.Right), Is.True);
            item = Hands.GetActiveItem(SPlayer)!.Value;
            Assert.That(Blocker.CanMove(SPlayer), Is.False);
            Assert.That(Blocker.CanMove(victim), Is.False);
            Assert.That(Pulling.IsRockhillGrapple(SPlayer, victim), Is.True);
        });
        await RunSeconds(1.3f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Grip.TryUpgrade(SPlayer, item, noise: 0, roll: 0f), Is.True);
            Assert.That(SEntMan.GetComponent<RockhillGripItemComponent>(item).Aggressive, Is.True);
            Assert.That(Blocker.CanMove(SPlayer), Is.True);
            Assert.That(Grip.TryResist(STarget!.Value, noise: 0, roll: 1f), Is.False);
            Assert.That(Pulling.IsRockhillGrapple(SPlayer, STarget.Value), Is.True);
            Assert.That(Grip.TryResist(STarget.Value, noise: 0, roll: 0f), Is.False, "No same-tick reroll.");
        });
        await RunSeconds(2.1f);
        await Server.WaitAssertion(() =>
        {
            var victim = STarget!.Value;
            Assert.That(Grip.TryResist(victim, noise: 0, roll: 0f), Is.True);
            Assert.That(Pulling.IsRockhillGrapple(SPlayer, victim), Is.False);
            Assert.That(Blocker.CanMove(victim), Is.True);
        });
        await RunTicks(4);
        await Server.WaitAssertion(() =>
            Assert.That(Grip.TryGrab(SPlayer, STarget!.Value, HandLocation.Right), Is.False, "Native escape grace."));
    }

    [Test]
    public async Task MoveRepositionsAValidGripUsingPhysicsAndRefusesAnOutOfReachPoint()
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        var item = EntityUid.Invalid;
        var initial = Vector2.Zero;
        await Server.WaitAssertion(() =>
        {
            SetHand(HandLocation.Right);
            var victim = STarget!.Value;
            Assert.That(Grip.TryGrab(SPlayer, victim, HandLocation.Right), Is.True);
            item = Hands.GetActiveItem(SPlayer)!.Value;
            initial = Server.System<SharedTransformSystem>().GetWorldPosition(victim);
        });
        await RunSeconds(1.3f);
        await Server.WaitAssertion(() =>
        {
            var coords = SEntMan.GetCoordinates(TargetCoords);
            Assert.That(Grip.TryMove(SPlayer, item, coords), Is.False, "Passive grip shows Upgrade, not Move.");
            Assert.That(Grip.TryUpgrade(SPlayer, item, noise: 0, roll: 0f), Is.True);
        });
        await RunSeconds(1.5f);
        await Server.WaitAssertion(() =>
        {
            var coords = SEntMan.GetCoordinates(TargetCoords);
            Assert.That(Grip.TryMove(SPlayer, item, coords.Offset(new Vector2(6, 0))), Is.False);
            Assert.That(Grip.TryMove(SPlayer, item, coords.Offset(new Vector2(0, 0.45f))), Is.True);
        });
        await RunSeconds(0.55f);
        await Server.WaitAssertion(() =>
        {
            var current = Server.System<SharedTransformSystem>().GetWorldPosition(STarget!.Value);
            Assert.That(current.Y, Is.GreaterThan(initial.Y + 0.1f));
            Assert.That(Pulling.IsRockhillGrapple(SPlayer, STarget.Value), Is.True);
        });
    }

    [Test]
    public async Task NormalPullDoesNotCreateRockhillGripOrInheritItsResistRules()
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        await Server.WaitAssertion(() =>
        {
            var target = STarget!.Value;
            Assert.That(Pulling.TryStartPull(SPlayer, target), Is.True);
            Assert.That(Pulling.IsRockhillGrapple(SPlayer, target), Is.False);
            Assert.That(Blocker.CanMove(target), Is.True);
            var held = Hands.EnumerateHeld(SPlayer).Single();
            Assert.That(SEntMan.HasComponent<RockhillGripItemComponent>(held), Is.False);
            Assert.That(Pulling.GetPuller(target), Is.EqualTo(SPlayer));
        });
    }

    [Test]
    public async Task TorsoShoveKnocksDownAndPinRequiresTheSameTileWithoutDamage()
    {
        await AddAtmosphere();
        await AddGravity();
        await SpawnTarget("MobHuman");
        var item = EntityUid.Invalid;
        await Server.WaitAssertion(() =>
        {
            var victim = STarget!.Value;
            SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer).Aim = RockhillHitZone.Chest;
            SetHand(HandLocation.Right);
            Assert.That(Grip.TryGrab(SPlayer, victim, HandLocation.Right), Is.True);
            item = Hands.GetActiveItem(SPlayer)!.Value;
            Assert.That(Grip.TryTorsoShove(SPlayer, item, noise: 0, roll: 0), Is.False);
            Assert.That(GripLocked(SPlayer), Is.False);
            Assert.That(GripLocked(victim), Is.True);
        });
        await RunSeconds(1.1f);
        await Server.WaitAssertion(() => Assert.That(Grip.TryUpgrade(SPlayer, item, noise: 0, roll: 0), Is.True));
        await RunSeconds(1.5f);
        await Server.WaitAssertion(() =>
        {
            var victim = STarget!.Value;
            Assert.That(Grip.TryTorsoShove(SPlayer, item, noise: 0, roll: 0), Is.True);
            Assert.That(Server.System<StandingStateSystem>().IsDown(victim), Is.True);
            Assert.That(Pulling.IsRockhillGrapple(SPlayer, victim), Is.True);
        });
        await RunSeconds(1.5f);
        await Server.WaitAssertion(() =>
        {
            var victim = STarget!.Value;
            var pool = SEntMan.GetComponent<RockhillSprintComponent>(SPlayer);
            var current = pool.Current;
            var clips = GripConfirmationAudioCount();
            Assert.That(Grip.TryTorsoShove(SPlayer, item, noise: 0, roll: 0), Is.False, "Pin needs the same tile.");
            Assert.That(GripConfirmationAudioCount(), Is.EqualTo(clips));
            Assert.That(pool.Current, Is.EqualTo(current));
            var xforms = Server.System<SharedTransformSystem>();
            xforms.SetCoordinates(SPlayer, SEntMan.GetComponent<TransformComponent>(victim).Coordinates);
            Assert.That(Grip.TryTorsoShove(SPlayer, item, noise: 0, roll: 0), Is.True);
            Assert.That(SEntMan.HasComponent<StunnedComponent>(victim), Is.True);
            Assert.That(GripConfirmationAudioCount(), Is.EqualTo(clips + 1));
            Assert.That(GripLocked(SPlayer), Is.True);
            Assert.That(GripLocked(victim), Is.True);
            Assert.That(Blocker.CanMove(SPlayer), Is.False);
            Assert.That(Server.System<DamageableSystem>().GetAllDamage(victim).GetTotal().Float(), Is.Zero);
            Assert.That(Grip.Release(SPlayer, item), Is.True);
            Assert.That(Blocker.CanMove(SPlayer), Is.False, "Native short recovery outlasts releasing the hand.");
            Assert.That(GripLocked(SPlayer), Is.True);
            Assert.That(GripLocked(victim), Is.False);
        });
        await RunSeconds(2.1f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Blocker.CanMove(SPlayer), Is.True);
            Assert.That(GripLocked(SPlayer), Is.False);
        });
    }

    [Test]
    public async Task RealThrowKeyReleasesAPassiveGripAndThrowsAnAggressiveGripAtTheNativeRange()
    {
        await AddAtmosphere();
        await AddGravity();
        var floor = SEntMan.GetCoordinates(TargetCoords);
        for (var i = 0; i <= 3; i++)
            await SetTile(Plating, SEntMan.GetNetCoordinates(floor.Offset(new Vector2(i, 0))), MapData.Grid);
        await SpawnTarget("MobHuman");
        var coords = default(NetCoordinates);
        var start = Vector2.Zero;
        await Server.WaitAssertion(() =>
        {
            SetHand(HandLocation.Right);
            var victim = STarget!.Value;
            coords = SEntMan.GetNetCoordinates(SEntMan.GetCoordinates(TargetCoords).Offset(new Vector2(6, 0)));
            start = Server.System<SharedTransformSystem>().GetWorldPosition(victim);
            Assert.That(Grip.TryGrab(SPlayer, victim, HandLocation.Right), Is.True);
        });
        await RunSeconds(1.1f);
        await PressKey(ContentKeyFunctions.ThrowItemInHand, coordinates: coords);
        await RunTicks(4);
        await Server.WaitAssertion(() =>
        {
            var victim = STarget!.Value;
            Assert.That(Pulling.IsRockhillGrapple(SPlayer, victim), Is.False);
            Assert.That(SEntMan.HasComponent<ThrownItemComponent>(victim), Is.False);
            Assert.That(Server.System<SharedTransformSystem>().GetWorldPosition(victim).X, Is.EqualTo(start.X).Within(0.05f));
            Assert.That(Grip.TryGrab(SPlayer, victim, HandLocation.Right), Is.True);
        });
        await RunSeconds(1.1f);
        await Server.WaitAssertion(() =>
        {
            var item = Hands.GetActiveItem(SPlayer)!.Value;
            Assert.That(Grip.TryThrowGrip(STarget!.Value, item, SEntMan.GetCoordinates(coords)), Is.False);
            Assert.That(Grip.TryUpgrade(SPlayer, item, noise: 0, roll: 0), Is.True);
        });
        await RunSeconds(1.5f);
        await PressKey(ContentKeyFunctions.ThrowItemInHand, coordinates: coords);
        await Server.WaitAssertion(() =>
        {
            var victim = STarget!.Value;
            Assert.That(Pulling.IsRockhillGrapple(SPlayer, victim), Is.False);
            Assert.That(SEntMan.HasComponent<ThrownItemComponent>(victim), Is.True);
        });
        await RunSeconds(0.7f);
        await Server.WaitAssertion(() =>
        {
            var distance = Server.System<SharedTransformSystem>().GetWorldPosition(STarget!.Value).X - start.X;
            Assert.That(distance, Is.InRange(1.4f, 2.2f));
            Assert.That(RockhillGrappleSystem.GameThrowDistance(10, 10), Is.EqualTo(2f));
            Assert.That(Server.System<DamageableSystem>().GetAllDamage(STarget!.Value).GetTotal().Float(), Is.Zero);
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ControlledThrowIntoASolidWallAppliesTenBluntExactlyOnce(bool twoGrips)
    {
        await AddAtmosphere();
        await AddGravity();
        var floor = SEntMan.GetCoordinates(TargetCoords);
        for (var i = 0; i <= 3; i++)
            await SetTile(Plating, SEntMan.GetNetCoordinates(floor.Offset(new Vector2(i, 0))), MapData.Grid);
        await SpawnTarget("MobHuman");
        var wall = EntityUid.Invalid;
        var forward = SEntMan.GetNetCoordinates(floor.Offset(new Vector2(6, 0)));

        await Server.WaitAssertion(() =>
        {
            wall = SEntMan.SpawnAtPosition("WallSolid", floor.Offset(new Vector2(2, 0)));
            SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer).Aim = RockhillHitZone.Neck;
            SetHand(HandLocation.Right);
            Assert.That(Grip.TryGrab(SPlayer, STarget!.Value, HandLocation.Right), Is.True);
        });
        if (twoGrips)
        {
            await RunSeconds(1.1f);
            await Server.WaitAssertion(() =>
            {
                SetHand(HandLocation.Left);
                Assert.That(Grip.TryGrab(SPlayer, STarget!.Value, HandLocation.Left), Is.True);
                SetHand(HandLocation.Right);
            });
        }

        await RunSeconds(1.1f);
        await Server.WaitAssertion(() => Assert.That(Grip.TryUpgrade(SPlayer, Hands.GetActiveItem(SPlayer)!.Value, noise: 0, roll: 0), Is.True));
        await RunSeconds(1.5f);
        await PressKey(ContentKeyFunctions.ThrowItemInHand, coordinates: forward);
        await RunSeconds(0.8f);
        await Server.WaitAssertion(() =>
        {
            var victim = STarget!.Value;
            var damage = Server.System<DamageableSystem>();
            Assert.That(SEntMan.HasComponent<RockhillGripFlightComponent>(victim), Is.False);
            Assert.That(damage.GetAllDamage(victim).DamageDict["Blunt"].Float(), Is.EqualTo(10));
            Assert.That(damage.GetAllDamage(wall).GetTotal().Float(), Is.Zero);
            var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(victim);
            Assert.That(anatomy.LocalDamage.Values.Count(d => d.DamageDict.TryGetValue("Blunt", out var blunt) && blunt.Float() > 0), Is.EqualTo(1));
            Assert.That(anatomy.LocalDamage.ContainsKey(RockhillHitZone.Neck), Is.False);
        });

        await RunSeconds(0.7f);
        await Server.WaitAssertion(() =>
            Assert.That(Server.System<DamageableSystem>().GetAllDamage(STarget!.Value).GetTotal().Float(), Is.EqualTo(10)));
    }

    [TestCase(HandLocation.Left, RockhillHitZone.LeftHand, RockhillHitZone.LeftArm)]
    [TestCase(HandLocation.Right, RockhillHitZone.RightHand, RockhillHitZone.RightArm)]
    public async Task PassiveAndUpgradedSameSideGripsStopMeleeWithoutDroppingTheVictimsItem(
        HandLocation affected, RockhillHitZone precise, RockhillHitZone broad)
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        var other = affected == HandLocation.Left ? HandLocation.Right : HandLocation.Left;
        var first = EntityUid.Invalid;
        var second = EntityUid.Invalid;
        var item = EntityUid.Invalid;
        await Server.WaitAssertion(() =>
        {
            var holder = STarget!.Value;
            var holderAnatomy = SEntMan.GetComponent<RockhillVitalityComponent>(holder);
            holderAnatomy.Aim = precise;
            SetHand(affected);
            item = SEntMan.SpawnEntity("Sledgehammer", SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates);
            Assert.That(Hands.TryPickup(SPlayer, item, Hand(affected)), Is.True);
            Server.System<SharedCombatModeSystem>().SetInCombatMode(SPlayer, true);
            Hands.TrySetActiveHand(holder, Hands.EnumerateHands(holder)
                .First(name => Hands.TryGetHand(holder, name, out var hand) && hand.Value.Location == HandLocation.Left));
            Assert.That(Grip.TryGrab(holder, SPlayer, HandLocation.Left), Is.True);
            first = Hands.GetActiveItem(holder)!.Value;
            Assert.That(Hands.GetActiveItem(SPlayer), Is.EqualTo(item));
            Assert.That(Hands.IsRockhillHandUsable(SPlayer, Hand(affected)), Is.True, "A held wrist is not an injury.");
            Assert.That(Hands.CanUseActiveHandForRockhillWorldAction(SPlayer), Is.False);
            var melee = Server.System<SharedMeleeWeaponSystem>();
            Assert.That(melee.TryGetWeapon(SPlayer, out var weapon, out var component), Is.True);
            Assert.That(melee.AttemptLightAttack(SPlayer, weapon, component!, holder), Is.False);
            SetHand(other);
            Assert.That(Hands.CanUseActiveHandForRockhillWorldAction(SPlayer), Is.True);
            SetHand(affected);
        });

        await RunSeconds(1.3f);
        await Server.WaitAssertion(() =>
        {
            var holder = STarget!.Value;
            SEntMan.GetComponent<RockhillVitalityComponent>(holder).Aim = broad;
            Hands.TrySetActiveHand(holder, Hands.EnumerateHands(holder)
                .First(name => Hands.TryGetHand(holder, name, out var hand) && hand.Value.Location == HandLocation.Right));
            Assert.That(Grip.TryGrab(holder, SPlayer, HandLocation.Right), Is.True);
            second = Hands.GetActiveItem(holder)!.Value;
        });

        await RunSeconds(1.3f);
        await Server.WaitAssertion(() =>
        {
            var holder = STarget!.Value;
            Assert.That(Grip.TryUpgrade(holder, second, noise: 0, roll: 0), Is.True);
            Assert.That(Grip.Release(holder, first), Is.True);
            Assert.That(Hands.CanUseActiveHandForRockhillWorldAction(SPlayer), Is.False);
            Assert.That(Hands.GetActiveItem(SPlayer), Is.EqualTo(item));
            Assert.That(Grip.Release(holder, second), Is.True);
            Assert.That(Hands.CanUseActiveHandForRockhillWorldAction(SPlayer), Is.True);
            var melee = Server.System<SharedMeleeWeaponSystem>();
            Assert.That(melee.TryGetWeapon(SPlayer, out var weapon, out var component), Is.True);
            Assert.That(melee.AttemptLightAttack(SPlayer, weapon, component!, holder), Is.True);
        });
    }

    [Test]
    public void SourceProbabilitiesApplyAsymmetricCombatAndBoundRandomRoll()
    {
        Assert.That(RockhillGrappleSystem.UpgradeChance(10, 10, false, false, false, false, 0), Is.EqualTo(0.4f));
        Assert.That(RockhillGrappleSystem.UpgradeChance(10, 10, false, true, false, false, 0), Is.EqualTo(0.28f).Within(0.001f));
        Assert.That(RockhillGrappleSystem.ResistChance(10, 10, true, false, false, false, 0), Is.EqualTo(0.52f).Within(0.001f));
        Assert.That(RockhillGrappleSystem.ResistChance(1, 20, false, true, true, false, -5), Is.EqualTo(0.05f));
        Assert.That(RockhillGrappleSystem.ResistChance(20, 1, true, false, false, true, 10), Is.EqualTo(0.95f));
    }

    private bool GripLocked(EntityUid actor) =>
        SEntMan.GetComponent<RockhillCharacterStatsComponent>(actor).GripMovementLocked;

    private int GripConfirmationAudioCount()
    {
        var count = 0;
        var audio = SEntMan.EntityQueryEnumerator<AudioComponent>();
        while (audio.MoveNext(out var uid, out _))
        {
            if (SEntMan.GetComponent<MetaDataComponent>(uid).EntityName == "Audio (/Audio/Rockhill/grip-upgrade.ogg)")
                count++;
        }
        return count;
    }

    private string Hand(HandLocation side) => Hands.EnumerateHands(SPlayer)
        .First(hand => Hands.TryGetHand(SPlayer, hand, out var actual) && actual.Value.Location == side);

    private void SetHand(HandLocation side) => Hands.TrySetActiveHand(SPlayer, Hand(side));
}
