using Content.Client.Alerts;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Input;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Standing;
using Content.Shared.Stunnable;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillProneTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    private bool IsDown => Server.System<StandingStateSystem>().IsDown(SPlayer);

    [Test]
    public async Task KeyboardAndAlertShareOneTwoSecondStandAndCrawlingDoesNotCancelIt()
    {
        await AddAtmosphere();
        // The default grid is tiny; map-level gravity keeps S from exiting into zero-g.
        await AddGravity(MapData.MapUid);
        await AddGravity();
        await RunTicks(3);
        await PressKey(ContentKeyFunctions.ToggleKnockdown);
        await Server.WaitAssertion(() => Assert.That(IsDown, Is.True));
        await RunSeconds(2.2f);
        await Move(DirectionFlag.South, 0.35f);
        await Server.WaitAssertion(() => Assert.That(IsDown, Is.True, "Movement alone must not stand."));

        await ClickProneAlert();
        await PressKey(ContentKeyFunctions.ToggleKnockdown);
        await ClickProneAlert();
        await Move(DirectionFlag.South, 0.4f);
        await RunSeconds(0.4f);
        await Server.WaitAssertion(() => Assert.That(IsDown, Is.True, "Neither S nor repeated requests skip the two seconds."));

        await RunSeconds(1.3f);
        await Server.WaitAssertion(() => Assert.That(IsDown, Is.False, "Movement did not interrupt the original stand request."));
    }

    [Test]
    public async Task NativeKnockdownAndStunRecoveryRequireAnotherRequest()
    {
        await AddAtmosphere();
        await AddGravity(MapData.MapUid);
        await AddGravity();
        await RunTicks(3);
        await Server.WaitAssertion(() =>
            Assert.That(Server.System<SharedStunSystem>().TryKnockdown(SPlayer, TimeSpan.FromSeconds(0.35f)), Is.True));
        await RunSeconds(2.8f);
        await Server.WaitAssertion(() => Assert.That(IsDown, Is.True, "Native knockdown no longer automatically stands a Human."));

        await PressKey(ContentKeyFunctions.ToggleKnockdown);
        await RunSeconds(0.35f);
        await Server.WaitAssertion(() =>
            Assert.That(Server.System<SharedStunSystem>().TryUpdateStunDuration(SPlayer, TimeSpan.FromSeconds(0.4f)), Is.True));
        await RunSeconds(2.4f);
        await Server.WaitAssertion(() => Assert.That(IsDown, Is.True, "A brief stun cancels rather than pauses standing."));

        await ClickProneAlert();
        await RunSeconds(1.4f);
        await Server.WaitAssertion(() => Assert.That(IsDown, Is.True));
        await RunSeconds(0.8f);
        await Server.WaitAssertion(() => Assert.That(IsDown, Is.False));
    }

    [Test]
    public async Task BeingDraggedCancelsStandUntilReleasedAndRequestedAgain()
    {
        await AddAtmosphere();
        await AddGravity(MapData.MapUid);
        await AddGravity();
        await RunTicks(3);
        await SpawnTarget("MobHuman");
        var puller = STarget!.Value;
        await PressKey(ContentKeyFunctions.ToggleKnockdown);
        await PressKey(ContentKeyFunctions.ToggleKnockdown);
        await RunSeconds(0.2f);
        await Server.WaitAssertion(() =>
            Assert.That(Server.System<PullingSystem>().TryStartPull(puller, SPlayer), Is.True));
        await RunSeconds(0.4f);
        await ClickProneAlert();
        await Server.WaitAssertion(() =>
            Assert.That(Server.System<PullingSystem>().TryStopPull(SPlayer, SEntMan.GetComponent<PullableComponent>(SPlayer)), Is.True));
        await RunSeconds(2.1f);
        await Server.WaitAssertion(() => Assert.That(IsDown, Is.True, "Being dragged interrupted the first attempt."));
        // Crawl clear of the other character's standing collision before starting a fresh request.
        await Move(DirectionFlag.West, 0.6f);
        await PressKey(ContentKeyFunctions.ToggleKnockdown);
        await RunSeconds(2.2f);
        await Server.WaitAssertion(() => Assert.That(IsDown, Is.False));
    }

    private async Task ClickProneAlert()
    {
        await Client.WaitPost(() => Client.System<ClientAlertsSystem>().AlertClicked(SharedStunSystem.KnockdownAlert));
        await RunTicks(3);
    }
}
