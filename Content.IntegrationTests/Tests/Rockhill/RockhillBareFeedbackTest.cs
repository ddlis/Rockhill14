using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.Rockhill;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Interaction;
using Content.Shared.Rockhill;
using Robust.Client.GameObjects;
using Robust.Shared.Audio.Components;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillBareFeedbackTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [Test]
    public async Task RejectedShoveIsInvisibleButAcceptedUnsuccessfulShoveStillAnimates()
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        await RunSeconds(1.2f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<RockhillHandIntentSystem>().TrySelect(SPlayer, RockhillHandIntent.Shove), Is.True);
            Assert.That(Server.System<RockhillHandShoveSystem>().TryShove(SPlayer, SPlayer, roll: 1f), Is.False);
        });
        await RunTicks(6);
        await Client.WaitAssertion(() => Assert.That(CountArcs("WeaponArcDisarm"), Is.Zero));

        await Server.WaitAssertion(() =>
        {
            var target = STarget!.Value;
            var transform = Server.System<SharedTransformSystem>();
            var before = transform.GetMapCoordinates(target);
            Assert.That(Server.System<RockhillHandShoveSystem>().TryShove(SPlayer, target, roll: 1f), Is.True);
            Assert.That(transform.GetMapCoordinates(target), Is.EqualTo(before),
                "The accepted shove must show a motion even when the displacement roll fails.");
        });
        await RunTicks(6);
        await Client.WaitAssertion(() => Assert.That(CountArcs("WeaponArcDisarm"), Is.EqualTo(1)));
    }

    [Test]
    public async Task PunchMovesOnlyTheActorsSpriteAndPlaysOneSwingAndOneImpactWithoutAFistArc()
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        await RunSeconds(1.2f);
        var standing = Vector2.Zero;
        var direction = Vector2.Zero;
        await Server.WaitAssertion(() =>
        {
            var target = STarget!.Value;
            var transform = Server.System<SharedTransformSystem>();
            standing = transform.GetWorldPosition(SPlayer);
            direction = Vector2.Normalize(transform.GetWorldPosition(target) - standing);
            Assert.That(Server.System<RockhillHandIntentSystem>().TrySelect(SPlayer, RockhillHandIntent.Touch), Is.True);
            Server.System<SharedInteractionSystem>().UserInteraction(SPlayer, SEntMan.GetCoordinates(TargetCoords), target);
            Assert.That(Server.System<DamageableSystem>().GetAllDamage(target).GetTotal(), Is.EqualTo(FixedPoint2.Zero));
        });
        await RunTicks(4);
        await Client.WaitAssertion(() =>
        {
            Assert.That(Client.System<AnimationPlayerSystem>().HasRunningAnimation(CPlayer, "melee-lunge"), Is.False);
            Assert.That(PunchSounds(CEntMan), Is.Empty);
        });

        await Server.WaitAssertion(() =>
        {
            var target = STarget!.Value;
            var point = SEntMan.GetCoordinates(TargetCoords);
            Assert.That(Server.System<RockhillHandIntentSystem>().TrySelect(SPlayer, RockhillHandIntent.Punch), Is.True);
            var interaction = Server.System<SharedInteractionSystem>();
            interaction.UserInteraction(SPlayer, point, target);
            interaction.UserInteraction(SPlayer, point, target); // Rejected by regular attack cooldown.
            Assert.That(Server.System<DamageableSystem>().GetAllDamage(target).GetTotal(), Is.GreaterThan(FixedPoint2.Zero));
        });

        var towardTarget = 0f;
        for (var i = 0; i < 6; i++)
        {
            await RunTicks(1);
            await Client.WaitAssertion(() =>
            {
                var spriteOffset = CEntMan.GetComponent<SpriteComponent>(CPlayer).Offset;
                towardTarget = MathF.Max(towardTarget, Vector2.Dot(spriteOffset, direction));
                Assert.That(CountArcs("WeaponArcFist") + CountArcs("WeaponArcPunch"), Is.Zero);
            });
        }
        await Client.WaitAssertion(() =>
        {
            Assert.That(towardTarget, Is.GreaterThan(0.01f), "The source receives and renders the directional body movement.");
            AssertOnePunchOfEachKind(CEntMan);
        });
        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<SharedTransformSystem>().GetWorldPosition(SPlayer), Is.EqualTo(standing),
                "Punch feedback must not move the authoritative actor or hitbox.");
            AssertOnePunchOfEachKind(SEntMan);
        });
    }

    private static (string FileName, EntityUid? ExcludedEntity)[] PunchSounds(IEntityManager entities) =>
        entities.EntityQuery<AudioComponent>()
            .Select(audio => (audio.FileName, audio.ExcludedEntity))
            .Where(sound => sound.FileName.StartsWith("/Audio/Weapons/punch"))
            .ToArray();

    private static void AssertOnePunchOfEachKind(IEntityManager entities)
    {
        var sounds = PunchSounds(entities);
        Assert.That(sounds, Has.Length.EqualTo(2));
        Assert.That(sounds.Count(sound => sound.FileName == "/Audio/Weapons/punchmiss.ogg"), Is.EqualTo(1));
        Assert.That(sounds.All(sound => sound.ExcludedEntity == null), Is.True);
    }

    private int CountArcs(string prototype) =>
        CEntMan.EntityQuery<MetaDataComponent>().Count(meta => meta.EntityPrototype?.ID == prototype);
}
