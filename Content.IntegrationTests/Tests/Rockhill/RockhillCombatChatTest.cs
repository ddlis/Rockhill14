using System.Collections.Generic;
using System.Linq;
using Content.Client.UserInterface.Systems.Chat;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks.Operators.Combat.Melee;
using Content.Server.NPC.Systems;
using Content.Shared.Body.Components;
using Content.Shared.Body.Systems;
using Content.Shared.Chat;
using Content.Shared.Damage.Systems;
using Content.Shared.Rockhill;
using Robust.Client.UserInterface;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Random;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillCombatChatTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [Test]
    public async Task NativeVolfPublishesOnlyNewConfirmedArteryToTheVictimsVisualChat()
    {
        await AddAtmosphere();
        var messages = new List<ChatMessage>();
        void Receive(ChatMessage msg)
        {
            if (msg.Channel == ChatChannel.Visual)
                messages.Add(msg);
        }

        var ui = Client.ResolveDependency<IUserInterfaceManager>().GetUIController<ChatUIController>();
        await Client.WaitPost(() => ui.MessageAdded += Receive);
        try
        {
            const string attackerName = "Test Volf [bold]name[/bold]";
            var arterySeed = -1;
            var arteryZone = default(RockhillHitZone);
            var woundText = string.Empty;
            var biteText = string.Empty;
            var headline = string.Empty;

            await Server.WaitAssertion(() =>
            {
                woundText = Loc.GetString("rockhill-combat-wound-artery");
                biteText = Loc.GetString("rockhill-combat-action-bite");
                headline = Loc.GetString("rockhill-combat-critical-headline");
                var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
                var blood = SEntMan.GetComponent<BloodstreamComponent>(SPlayer);
                var bloodSystem = Server.System<BloodstreamSystem>();
                var damage = Server.System<DamageableSystem>();
                var ordinary = false;
                for (var seed = 0; seed < 128; seed++)
                {
                    Bite(seed, attackerName);
                    if (blood.ArterialBleedAmount > 0f)
                    {
                        arterySeed = seed;
                        arteryZone = anatomy.LocalArterialBleeding.Keys.Single();
                        Assert.That(ordinary, Is.True, "The preceding native bites must include an ordinary cut.");
                        break;
                    }

                    ordinary = true;
                    damage.ClearAllDamage(SPlayer);
                    bloodSystem.TryModifyBleedAmount(SPlayer, -blood.BleedAmount);
                }

                Assert.That(arterySeed, Is.GreaterThanOrEqualTo(0), "Find a real seeded artery through native NPC melee.");
            });
            await RunTicks(8);
            await Client.WaitAssertion(() =>
            {
                Assert.That(messages, Has.Count.EqualTo(1));
                var received = messages[0];
                var lines = received.Message.Split('\n');
                Assert.That(lines, Has.Length.EqualTo(3));
                Assert.That(lines[0], Does.Contain(attackerName).And.Contain(biteText));
                Assert.That(lines[1], Is.EqualTo(headline));
                Assert.That(lines[2], Does.Contain(woundText));

                var markup = FormattedMessage.FromMarkupOrThrow(received.WrappedMessage);
                Assert.That(markup.ToString(), Is.EqualTo(received.Message), "The server-supplied name remains literal.");
                var openTags = markup.Where(t => !t.IsPlainText && !t.Closing).ToArray();
                Assert.That(openTags.Select(t => t.Name), Is.EqualTo(new[] { "color", "font", "color", "font", "color", "font" }));
                var fonts = openTags.Where(t => t.Name == "font").ToArray();
                Assert.That(fonts.Select(t => t.Value.StringValue), Is.EqualTo(new[] { "Default", "DefaultBold", "DefaultBold" }));
                Assert.That(fonts.Select(t => t.Attributes["size"].LongValue), Is.EqualTo(new long[] { 11, 16, 14 }));
                var colors = openTags.Where(t => t.Name == "color").Select(t => t.Value.ColorValue!.Value).ToArray();
                Assert.That(colors[2].G, Is.LessThan(colors[0].G).And.LessThan(colors[1].G));
            });

            await Server.WaitAssertion(() =>
            {
                var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
                Assert.That(anatomy.LocalArterialBleeding.ContainsKey(arteryZone), Is.True);
                var blood = SEntMan.GetComponent<BloodstreamComponent>(SPlayer);
                var bleedBefore = blood.ArterialBleedAmount;
                Bite(arterySeed, attackerName);
                Assert.That(blood.ArterialBleedAmount, Is.EqualTo(bleedBefore),
                    "Another real hit at the same still-open artery does not open a new one.");
            });
            await RunTicks(12);
            await Client.WaitAssertion(() => Assert.That(messages, Has.Count.EqualTo(1),
                "Ordinary repeat hits and intervening bleed ticks must not send another visual combat message."));
        }
        finally
        {
            await Client.WaitPost(() => ui.MessageAdded -= Receive);
        }
    }

    private void Bite(int seed, string wolfName)
    {
        var wolf = SEntMan.SpawnEntity("MobRockhillVolf", SEntMan.GetCoordinates(TargetCoords));
        SEntMan.System<MetaDataSystem>().SetEntityName(wolf, wolfName);
        Server.System<NPCSystem>().WakeNPC(wolf);
        var board = new NPCBlackboard();
        board.SetValue(NPCBlackboard.Owner, wolf);
        board.SetValue("CombatChatTestTarget", SPlayer);
        var attack = new MeleeAttackOperator { TargetKey = "CombatChatTestTarget" };
        attack.Initialize(SEntMan.EntitySysManager.DependencyCollection);
        Server.ResolveDependency<IRobustRandom>().SetSeed(seed);
        Assert.That(attack.Update(board, 0), Is.EqualTo(HTNOperatorStatus.Finished));
        SEntMan.DeleteEntity(wolf);
    }
}
