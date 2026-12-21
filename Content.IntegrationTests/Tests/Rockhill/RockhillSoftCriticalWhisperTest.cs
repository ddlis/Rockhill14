using System.Linq;
using Content.IntegrationTests.Tests.Helpers;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.Chat.Systems;
using Content.Server.Rockhill;
using Content.Shared.Chat;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Rockhill;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillSoftCriticalWhisperTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [Test]
    public void PausesPreserveShortCallsAndNeverTruncateWords()
    {
        Assert.That(RockhillSoftCriticalWhisper.Fragment("Помогите!"), Is.EqualTo("Помогите…"));
        Assert.That(RockhillSoftCriticalWhisper.Fragment("Помогите, мне больно!"), Is.EqualTo("Помогите… мне больно…"));
        Assert.That(RockhillSoftCriticalWhisper.Fragment("Please bring my medicine quickly"),
            Is.EqualTo("Please bring… my medicine… quickly…"));
        Assert.That(RockhillSoftCriticalWhisper.Fragment("Антигистаминное средство!"),
            Is.EqualTo("Антигистаминное… средство…"));
        Assert.That(RockhillSoftCriticalWhisper.Fragment("Помогите… мне больно…"), Is.EqualTo("Помогите… мне больно…"));
    }

    [Test]
    public async Task OnlyRealConsciousCriticalLocalWhisperComesOutInFragments()
    {
        await AddAtmosphere();
        await Server.WaitAssertion(() =>
        {
            SEntMan.EnsureComponent<TestListenerComponent>(SPlayer);
            var chat = Server.System<ChatSystem>();
            var vitality = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
            var damage = Server.System<DamageableSystem>();
            const string original = "Помогите, мне больно!";
            const string fragment = "Помогите… мне больно…";

            chat.TrySendInGameICMessage(SPlayer, original, InGameICChatType.Whisper, hideChat: false);
            Assert.That(GetEvents<EntitySpokeEvent>(SPlayer).Select(ev => ev.Message), Is.EqualTo(new[] { original }));

            vitality.AllowSoftCriticalHealth = true;
            damage.ChangeDamage(SPlayer, Poison(110), ignoreResistances: true, ignoreGlobalModifiers: true);
            Assert.That(vitality.SoftCritical, Is.True);
            var health = vitality.Health;
            chat.TrySendInGameICMessage(SPlayer, original, InGameICChatType.Speak, hideChat: false);
            chat.TrySendInGameICMessage(SPlayer, original, InGameICChatType.Whisper, hideChat: false);
            Assert.That(GetEvents<EntitySpokeEvent>(SPlayer).Select(ev => ev.Message), Is.EqualTo(new[] { original, fragment }));
            Assert.That(vitality.Health, Is.EqualTo(health), "Whispering isn't last words and cannot drain life.");
            Assert.That(SEntMan.GetComponent<MobStateComponent>(SPlayer).CurrentState, Is.EqualTo(MobState.Critical));

            damage.ChangeDamage(SPlayer, Poison(60), ignoreResistances: true, ignoreGlobalModifiers: true);
            Assert.That(vitality.SoftCritical, Is.False);
            chat.TrySendInGameICMessage(SPlayer, original, InGameICChatType.Whisper, hideChat: false);
            Assert.That(GetEvents<EntitySpokeEvent>(SPlayer).Select(ev => ev.Message), Is.EqualTo(new[] { original, fragment }));
        });
    }

    private static DamageSpecifier Poison(int amount) => new() { DamageDict = { ["Poison"] = FixedPoint2.New(amount) } };
}
