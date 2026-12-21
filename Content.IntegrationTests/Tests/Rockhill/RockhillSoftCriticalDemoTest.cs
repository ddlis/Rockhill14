#if DEBUG
using System.Net;
using System.Collections.Generic;
using Content.Client.DamageOverlay;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.Rockhill;
using Content.Shared.ActionBlocker;
using Content.Shared.Chat;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Rockhill;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillSoftCriticalDemoTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [Test]
    public void OnlyDirectIpv4OrIpv6LoopbackCanUseTheDemo()
    {
        Assert.That(RockhillTestSoftCriticalCommand.IsLoopback(IPAddress.Loopback), Is.True);
        Assert.That(RockhillTestSoftCriticalCommand.IsLoopback(IPAddress.IPv6Loopback), Is.True);
        Assert.That(RockhillTestSoftCriticalCommand.IsLoopback(IPAddress.Parse("::ffff:127.0.0.1")), Is.True);
        Assert.That(RockhillTestSoftCriticalCommand.IsLoopback(IPAddress.Parse("192.168.1.2")), Is.False);
        Assert.That(RockhillTestSoftCriticalCommand.IsLoopback(IPAddress.Parse("::ffff:192.168.1.2")), Is.False);
    }

    [Test]
    public async Task ActualSoftCriticalWhispersStaysConsciousAndRestoresOnlyTestPoison()
    {
        await AddAtmosphere();
        await Server.WaitAssertion(() =>
        {
            var demo = Server.System<RockhillSoftCriticalDemoSystem>();
            var body = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
            var blocker = Server.System<ActionBlockerSystem>();
            Assert.That(body.AllowSoftCriticalHealth, Is.False);
            Assert.That(demo.Start(SPlayer), Is.EqualTo(RockhillSoftCriticalDemoSystem.Result.Started));
            Assert.That(body.SoftCritical, Is.True);
            Assert.That(blocker.CanSpeak(SPlayer), Is.False);
            Assert.That(blocker.CanSpeak(SPlayer, localWhisper: true), Is.True);
            Assert.That(blocker.CanMove(SPlayer), Is.True);
            Assert.That(SharedChatSystem.WhisperPrefix, Is.EqualTo(','));
        });
        await RunTicks(8);
        await Client.WaitAssertion(() =>
        {
            var body = CEntMan.GetComponent<RockhillVitalityComponent>(CPlayer);
            var state = CEntMan.GetComponent<MobStateComponent>(CPlayer).CurrentState;
            var view = RockhillCriticalOverlay.Describe(state, body);
            Assert.That(body.SoftCritical, Is.True);
            Assert.That(view.Dying, Is.True);
            Assert.That(view.Hint, Is.EqualTo("rockhill-critical-crawl-and-whisper"));
            Assert.That(view.Mask, Is.LessThan(10));
        });
        await Server.WaitAssertion(() =>
        {
            var demo = Server.System<RockhillSoftCriticalDemoSystem>();
            var damage = Server.System<DamageableSystem>();
            var body = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
            Damage(SPlayer, "Blunt", 10);
            Assert.That(demo.Stop(SPlayer), Is.EqualTo(RockhillSoftCriticalDemoSystem.Result.Stopped));
            Assert.That(body.AllowSoftCriticalHealth, Is.False);
            Assert.That(body.SoftCritical, Is.False);
            var allDamage = damage.GetAllDamage(SPlayer).DamageDict;
            Assert.That(allDamage.GetValueOrDefault("Poison"), Is.EqualTo(FixedPoint2.Zero));
            Assert.That(allDamage["Blunt"], Is.GreaterThan(FixedPoint2.Zero));
            Assert.That(demo.Start(SPlayer), Is.EqualTo(RockhillSoftCriticalDemoSystem.Result.NotHealthy));
        });
    }

    [Test]
    public async Task ResetDoesNotResurrectCharacterOrRemoveChangedPoison()
    {
        await AddAtmosphere();
        await Server.WaitAssertion(() =>
        {
            var demo = Server.System<RockhillSoftCriticalDemoSystem>();
            var damage = Server.System<DamageableSystem>();
            Assert.That(demo.Start(SPlayer), Is.EqualTo(RockhillSoftCriticalDemoSystem.Result.Started));
            Damage(SPlayer, "Poison", 100);
            Assert.That(SEntMan.GetComponent<MobStateComponent>(SPlayer).CurrentState, Is.EqualTo(MobState.Dead));
            Assert.That(demo.Stop(SPlayer), Is.EqualTo(RockhillSoftCriticalDemoSystem.Result.RestoredOptionOnly));
            Assert.That(SEntMan.GetComponent<MobStateComponent>(SPlayer).CurrentState, Is.EqualTo(MobState.Dead));
            Assert.That(damage.GetAllDamage(SPlayer).DamageDict["Poison"], Is.EqualTo(FixedPoint2.New(210)));
            Assert.That(SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer).AllowSoftCriticalHealth, Is.False);
        });
    }

    private void Damage(EntityUid uid, string type, int amount)
    {
        var damage = new DamageSpecifier { DamageDict = { [type] = amount } };
        Server.System<DamageableSystem>().ChangeDamage(uid, damage, ignoreResistances: true, ignoreGlobalModifiers: true);
    }
}
#endif
