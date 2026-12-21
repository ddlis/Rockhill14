using System;
using System.Linq;
using Content.Client.DoAfter;
using Content.Shared.DoAfter;
using Content.Shared.Standing;
using Content.Shared.Stunnable;
using Robust.Shared.GameObjects;
using Content.IntegrationTests.Tests.Interaction;
using Robust.Client.ResourceManagement;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillDoAfterProgressTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [Test]
    public async Task OverheadDotsUseOriginalLeftToRightFramesAndFreezeOnCancel()
    {
        await Client.WaitAssertion(() =>
        {
            var duration = TimeSpan.FromSeconds(2);
            var cache = Client.ResolveDependency<IResourceCache>();
            var previous = Array.Empty<int>();
            for (var step = 0; step < DoAfterOverlay.RockhillFrameCount; step++)
            {
                var elapsed = TimeSpan.FromMilliseconds(step * 100);
                Assert.That(DoAfterOverlay.SampleRockhillProgress(elapsed, duration, null, 1f).Frame, Is.EqualTo(step));

                using var stream = cache.ContentFileRead($"/Textures/Rockhill/Hud/redmoon/progress/prog_bar_{step * 5}.png");
                using var image = Image.Load<Rgba32>(stream);
                Assert.That((image.Width, image.Height), Is.EqualTo((32, 32)));
                var thisFrame = Enumerable.Range(0, image.Width).Where(x => image[x, 28].A != 0).ToArray();
                Assert.That(thisFrame.Take(previous.Length).ToArray(), Is.EqualTo(previous),
                    "Existing dots must remain on the left as new dots light up on the right.");
                previous = thisFrame;
            }
            Assert.That(previous, Is.EqualTo(Enumerable.Range(0, 11).Select(i => 6 + i * 2)));

            var cancelledAt = TimeSpan.FromMilliseconds(750);
            var interrupted = DoAfterOverlay.SampleRockhillProgress(TimeSpan.FromSeconds(1), duration, cancelledAt, 1f);
            Assert.That(interrupted.Frame, Is.EqualTo(8));
            Assert.That(interrupted.Alpha, Is.EqualTo(0.5f));
            Assert.That(DoAfterOverlay.SampleRockhillProgress(TimeSpan.FromSeconds(1.25), duration, cancelledAt, 1f).Alpha, Is.Zero);
            Assert.That(DoAfterOverlay.SampleRockhillProgress(duration, duration, null, 0.5f).Alpha, Is.EqualTo(0.5f));
            Assert.That(DoAfterOverlay.SampleRockhillProgress(duration + TimeSpan.FromSeconds(0.5), duration, null, 1f).Alpha, Is.Zero);
        });
    }

    [Test]
    public async Task RemoteRockhillStandUsesDotsWithoutChangingOrdinaryProgress()
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        await Server.WaitAssertion(() =>
            Assert.That(Server.System<SharedStunSystem>().TryRockhillRest(STarget!.Value), Is.True));
        await RunSeconds(0.8f);
        await Server.WaitAssertion(() =>
            Assert.That(Server.System<SharedStunSystem>().TryStanding(STarget!.Value), Is.True));
        await RunTicks(9);
        await Client.WaitAssertion(() =>
        {
            var remote = CTarget!.Value;
            Assert.That(remote, Is.Not.EqualTo(CPlayer));
            Assert.That(Client.System<StandingStateSystem>().IsDown(remote), Is.True);
            var stanceProgress = CEntMan.GetComponent<DoAfterComponent>(remote).DoAfters.Values.Single();
            Assert.That(stanceProgress.Args.Event, Is.TypeOf<TryStandDoAfterEvent>());
            Assert.That(DoAfterOverlay.UsesRockhillProgress(false, stanceProgress.Args.Event), Is.True);
            Assert.That(DoAfterOverlay.UsesRockhillProgress(false, new TryStandDoAfterEvent()), Is.False);
            Assert.That(DoAfterOverlay.UsesRockhillProgress(true, new TryStandDoAfterEvent()), Is.True);
        });
        await RunSeconds(2.1f);
        await Server.WaitAssertion(() =>
            Assert.That(Server.System<StandingStateSystem>().IsDown(STarget!.Value), Is.False));
    }
}
