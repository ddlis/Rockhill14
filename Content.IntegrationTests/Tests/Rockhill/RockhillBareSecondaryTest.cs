using System.Numerics;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.Rockhill;
using Content.Shared.CombatMode;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Rockhill;
using Content.Shared.Standing;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillBareSecondaryTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [Test]
    public async Task BareSecondaryNeverBecomesLegacyDisarmRegardlessOfSelectedIntent()
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        var target = NetEntity.Invalid;
        var coordinates = default(NetCoordinates);
        var targetItem = EntityUid.Invalid;
        var initialTargetPosition = Vector2.Zero;
        var beforeStamina = 0f;
        var beforeNextAttack = TimeSpan.Zero;
        await Server.WaitAssertion(() =>
        {
            var victim = STarget!.Value;
            var transform = Server.System<SharedTransformSystem>();
            target = SEntMan.GetNetEntity(victim);
            coordinates = SEntMan.GetNetCoordinates(SEntMan.GetComponent<TransformComponent>(victim).Coordinates);
            Server.System<SharedCombatModeSystem>().SetInCombatMode(SPlayer, true);
            var hands = Server.System<SharedHandsSystem>();
            Assert.That(hands.GetActiveItem(SPlayer), Is.Null);
            targetItem = SEntMan.SpawnAtPosition("Screwdriver", SEntMan.GetCoordinates(coordinates));
            Assert.That(hands.TryPickupAnyHand(victim, targetItem), Is.True);
            initialTargetPosition = transform.GetWorldPosition(victim);
            beforeStamina = SEntMan.GetComponent<RockhillSprintComponent>(SPlayer).Current;
            beforeNextAttack = SEntMan.GetComponent<MeleeWeaponComponent>(SPlayer).NextAttack;
        });

        foreach (var intent in Enum.GetValues<RockhillHandIntent>())
        {
            await Server.WaitAssertion(() =>
                Assert.That(Server.System<RockhillHandIntentSystem>().TrySelect(SPlayer, intent), Is.True));
            await RunTicks(4);
            await PressKey(EngineKeyFunctions.UseSecondary, ticks: 3, coordinates: coordinates, cursorEntity: target);
            // Prove the authority also refuses a directly supplied old event, not only the normal client input.
            await Client.WaitPost(() => CEntMan.RaisePredictiveEvent(new DisarmAttackEvent(target, coordinates)));
            await RunTicks(4);
            await Server.WaitAssertion(() =>
            {
                var victim = STarget!.Value;
                Assert.That(Server.System<SharedTransformSystem>().GetWorldPosition(victim), Is.EqualTo(initialTargetPosition));
                Assert.That(Server.System<StandingStateSystem>().IsDown(victim), Is.False);
                Assert.That(Server.System<SharedHandsSystem>().GetActiveItem(victim), Is.EqualTo(targetItem));
                Assert.That(SEntMan.GetComponent<RockhillSprintComponent>(SPlayer).Current, Is.EqualTo(beforeStamina));
                Assert.That(SEntMan.GetComponent<MeleeWeaponComponent>(SPlayer).NextAttack, Is.EqualTo(beforeNextAttack));
                Assert.That(Server.System<RockhillHandIntentSystem>().Selected(SPlayer), Is.EqualTo(intent));
            });
        }

        // The identical legacy request still enters the old pipeline for a character without Rockhill hand intents.
        await Server.WaitAssertion(() => SEntMan.RemoveComponent<RockhillHandIntentStateComponent>(SPlayer));
        await RunTicks(4);
        await Client.WaitPost(() => CEntMan.RaisePredictiveEvent(new DisarmAttackEvent(target, coordinates)));
        await RunTicks(4);
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.GetComponent<MeleeWeaponComponent>(SPlayer).NextAttack, Is.GreaterThan(beforeNextAttack)));
    }
}
