using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client.Rockhill;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Rockhill;
using Content.Shared.Weapons.Melee.Events;
using Content.Shared.Wieldable;
using Robust.Shared.Audio.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillSectorSmashTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [Test]
    public async Task UsesCompletionPositionsAndHitsOneMobWithoutStrongOrSweep()
    {
        var first = await SpawnTarget("MobHuman");
        var (mace, point) = await PrepareSmash();
        var center = EntityUid.Invalid;
        var side = EntityUid.Invalid;
        await Server.WaitAssertion(() =>
        {
            var original = SEntMan.GetEntity(first);
            var transform = Server.System<SharedTransformSystem>();
            transform.SetCoordinates(original, Along(1.14f));
            center = SEntMan.SpawnAtPosition("MobHuman", Along(2.8f));
            side = SEntMan.SpawnAtPosition("MobHuman", Along(0.91f, 0.43f));
        });

        // Intentionally claim the first mob and omit the other eventual targets in the client payload.
        await Client.WaitPost(() => CEntMan.RaisePredictiveEvent(new HeavyAttackEvent(mace, new HashSet<NetEntity> { first }, point)));
        await RunSeconds(0.28f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Blunt(SEntMan.GetEntity(first)), Is.EqualTo(FixedPoint2.Zero));
            Assert.That(MaceAudio(SEntMan), Is.Empty);
            var transform = Server.System<SharedTransformSystem>();
            transform.SetCoordinates(SEntMan.GetEntity(first), Along(2.8f));
            transform.SetCoordinates(center, Along(1.14f));
        });
        await RunSeconds(0.45f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Blunt(SEntMan.GetEntity(first)), Is.EqualTo(FixedPoint2.Zero));
            Assert.That(Blunt(center), Is.EqualTo(FixedPoint2.New(33)));
            Assert.That(Blunt(side), Is.EqualTo(FixedPoint2.Zero), "More central beats the closer side mob; only one is hit.");
            var body = SEntMan.GetComponent<RockhillVitalityComponent>(center);
            Assert.That(body.LocalDamage[RockhillHitZone.Chest].DamageDict["Blunt"], Is.EqualTo(FixedPoint2.New(33)));
            Assert.That(body.ScopedRockhillSweep, Is.False);
            AssertFeedback(SEntMan, hits: 1);
        });
        await Client.WaitAssertion(() => AssertFeedback(CEntMan, hits: 1));
    }

    [Test]
    public async Task SectorWindupFollowsMovingWielderWithoutReaiming()
    {
        var first = await SpawnTarget("MobHuman");
        var (mace, point) = await PrepareSmash();
        var newTarget = EntityUid.Invalid;
        var moved = default(EntityCoordinates);
        await Server.WaitAssertion(() =>
        {
            Server.System<SharedTransformSystem>().SetCoordinates(SEntMan.GetEntity(first), Along(1.14f));
            moved = Along(0f, 2f);
            newTarget = SEntMan.SpawnAtPosition("MobHuman", moved.Offset(new Vector2(1.14f, 0)));
        });

        await Client.WaitPost(() => CEntMan.RaisePredictiveEvent(new HeavyAttackEvent(mace, new() { first }, point)));
        await RunSeconds(0.25f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Blunt(newTarget), Is.EqualTo(FixedPoint2.Zero));
            Assert.That(MaceAudio(SEntMan), Is.Empty);
            // Change the actual attacker transform while the charge is active.
            Server.System<SharedTransformSystem>().SetCoordinates(SPlayer, moved);
        });
        await RunSeconds(0.48f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Blunt(SEntMan.GetEntity(first)), Is.EqualTo(FixedPoint2.Zero));
            Assert.That(Blunt(newTarget), Is.EqualTo(FixedPoint2.New(33)));
            AssertFeedback(SEntMan, hits: 1);
        });
    }

    [Test]
    public async Task EmptyReleaseSwingsOnceWithoutDamageAndModeChangeCancelsTheWindup()
    {
        var first = await SpawnTarget("MobHuman");
        var (mace, point) = await PrepareSmash();
        var original = EntityUid.Invalid;
        await Server.WaitAssertion(() =>
        {
            original = SEntMan.GetEntity(first);
            Server.System<SharedTransformSystem>().SetCoordinates(original, Along(1.14f));
        });

        await Client.WaitPost(() => CEntMan.RaisePredictiveEvent(new HeavyAttackEvent(mace, new() { first }, point)));
        await RunSeconds(0.24f);
        await Server.WaitAssertion(() =>
            Server.System<SharedTransformSystem>().SetCoordinates(original, Along(3f)));
        await RunSeconds(0.50f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Blunt(original), Is.EqualTo(FixedPoint2.Zero));
            AssertFeedback(SEntMan, hits: 0);
        });
        await Client.WaitAssertion(() => AssertFeedback(CEntMan, hits: 0));

        await RunSeconds(1.2f);
        await Client.WaitPost(() => CEntMan.RaisePredictiveEvent(new HeavyAttackEvent(mace, new(), point)));
        await RunSeconds(0.24f);
        await Server.WaitAssertion(() =>
        {
            Server.System<SharedTransformSystem>().SetCoordinates(original, Along(1.14f));
            var modes = Server.System<RockhillItemModeSystem>();
            Assert.That(modes.TryGetActiveModes(SPlayer, out var current), Is.True);
            Assert.That(modes.TrySelect(SPlayer, current.Item, current.Hand, current.Wielded, 0), Is.True);
        });
        await RunSeconds(0.50f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Blunt(original), Is.EqualTo(FixedPoint2.Zero));
            Assert.That(MaceAudio(SEntMan), Is.Empty);
        });
    }

    private async Task<(NetEntity, NetCoordinates)> PrepareSmash()
    {
        await AddAtmosphere();
        var mace = await PlaceInHands("RockhillIronMace");
        await SetCombatMode(true);
        await Client.WaitPost(() => Client.System<RockhillMovementInputSystem>().SelectStrongIntent(true));
        await RunSeconds(1.2f);
        var point = NetCoordinates.Invalid;
        await Server.WaitAssertion(() =>
        {
            SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer).Aim = RockhillHitZone.Chest;
            Assert.That(SEntMan.GetComponent<RockhillCharacterStatsComponent>(SPlayer).StrongIntentSelected, Is.True);
            Assert.That(Server.System<SharedWieldableSystem>().TryWield(SEntMan.GetEntity(mace), SPlayer), Is.True);
            var modes = Server.System<RockhillItemModeSystem>();
            Assert.That(modes.TryGetActiveModes(SPlayer, out var current), Is.True);
            Assert.That(modes.TrySelect(SPlayer, current.Item, current.Hand, current.Wielded, 1), Is.True);
            point = SEntMan.GetNetCoordinates(Along(1.14f));
        });
        await RunTicks(8);
        return (mace, point);
    }

    private EntityCoordinates Along(float east, float north = 0) =>
        SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates.Offset(new Vector2(east, north));

    private FixedPoint2 Blunt(EntityUid entity) =>
        Server.System<DamageableSystem>().GetAllDamage(entity).DamageDict.GetValueOrDefault("Blunt");

    private static (string FileName, EntityUid? ExcludedEntity)[] MaceAudio(IEntityManager entities) =>
        entities.EntityQuery<AudioComponent>().Select(sound => (sound.FileName, sound.ExcludedEntity))
            .Where(sound => sound.FileName.Contains("/Audio/Rockhill/iron-mace-")).ToArray();

    private static void AssertFeedback(IEntityManager entities, int hits)
    {
        var sounds = MaceAudio(entities);
        Assert.That(sounds.Count(sound => sound.FileName.Contains("iron-mace-swing-")), Is.EqualTo(1));
        Assert.That(sounds.Count(sound => sound.FileName.Contains("iron-mace-hit-")), Is.EqualTo(hits));
        Assert.That(sounds.All(sound => sound.ExcludedEntity == null), Is.True);
    }
}
