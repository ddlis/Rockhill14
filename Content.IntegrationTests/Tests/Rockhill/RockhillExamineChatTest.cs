using System.Linq;
using Content.Client.IoC;
using Content.Client.Parallax.Managers;
using Content.Client.UserInterface.Systems.Chat;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Chat;
using Content.Shared.Body.Systems;
using Content.Shared.Damage;
using Content.Shared.Rockhill;
using Robust.Shared.Localization;
using Content.Shared.Input;
using Content.Shared.Inventory;
using Robust.Client;
using Robust.Client.UserInterface;
using Robust.Shared.ContentPack;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Log;
using Robust.Shared.Network;
using Robust.UnitTesting;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillExamineChatTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [Test]
    public async Task ExamineBindingShowsOnePrivateReportAndOnlyVisibleEquipment()
    {
        var options = new RobustIntegrationTest.ClientIntegrationOptions
        {
            ContentStart = true,
            LoadTestAssembly = false,
            FailureLogLevel = LogLevel.Error,
            ContentAssemblies = PoolManager.Instance.ClientAssemblies,
            Options = new GameControllerOptions { LoadConfigAndUserData = false },
        };
        options.BeforeStart += () =>
            IoCManager.Resolve<IModLoader>().SetModuleBaseCallbacks(new ClientModuleTestingCallbacks
            {
                ClientBeforeIoC = () => IoCManager.Register<IParallaxManager, DummyParallaxManager>(true),
            });
        using var observer = new RobustIntegrationTest.ClientIntegrationInstance(options);
        await observer.Connect(Server);
        async Task TickBoth(int ticks)
        {
            for (var i = 0; i < ticks; i++)
            {
                await RunTicks(1);
                await observer.WaitRunTicks(1);
            }
        }
        try
        {
            await TickBoth(30);
            var target = await SpawnTarget("MobHuman");
            var hat = await Spawn("ClothingHeadHatTophat");
            var hidden = await Spawn("Pen");
            var suit = await Spawn("ClothingUniformJumpsuitColorGrey");
            string hatName = "", hiddenName = "";
            await Server.WaitAssertion(() =>
            {
                var wearer = SEntMan.GetEntity(target);
                var gear = Server.System<InventorySystem>();
                Assert.That(gear.TryEquip(wearer, SEntMan.GetEntity(suit), "jumpsuit", silent: true, force: true), Is.True);
                Assert.That(gear.TryEquip(wearer, SEntMan.GetEntity(hat), "head", silent: true, force: true), Is.True);
                Assert.That(gear.TryEquip(wearer, SEntMan.GetEntity(hidden), "pocket1", silent: true, force: true), Is.True);
                hatName = SEntMan.GetComponent<MetaDataComponent>(SEntMan.GetEntity(hat)).EntityName;
                hiddenName = SEntMan.GetComponent<MetaDataComponent>(SEntMan.GetEntity(hidden)).EntityName;
                var watcher = SEntMan.SpawnAtPosition("MobHuman", SEntMan.GetCoordinates(PlayerCoords));
                Server.PlayerMan.SetAttachedEntity(Server.PlayerMan.GetSessionById(observer.Session!.UserId), watcher);
            });
            await TickBoth(25);
            var chat = Client.ResolveDependency<IUserInterfaceManager>().GetUIController<ChatUIController>();
            var otherChat = observer.ResolveDependency<IUserInterfaceManager>().GetUIController<ChatUIController>();
            var start = 0;
            var otherStart = 0;
            await Client.WaitAssertion(() =>
            {
                // A headless pair has no rendered camera; the server must still validate normal sight and distance.
                CEntMan.GetComponent<Content.Shared.Examine.ExaminerComponent>(CPlayer).CheckInRangeUnOccluded = false;
                Assert.That(Client.System<Content.Client.Examine.ExamineSystem>().CanExamine(CPlayer, CEntMan.GetEntity(target)), Is.True);
                start = chat.History.Count;
            });
            await Server.WaitAssertion(() =>
                Assert.That(Server.System<Content.Server.Examine.ExamineSystem>().CanExamine(SPlayer, SEntMan.GetEntity(target)), Is.True));
            await observer.WaitPost(() => otherStart = otherChat.History.Count);
            await PressKey(ContentKeyFunctions.ExamineEntity, cursorEntity: target);
            await TickBoth(12);
            await Client.WaitAssertion(() =>
            {
                var reports = chat.History.Skip(start).Where(h => h.Msg.Channel == ChatChannel.Visual).ToList();
                Assert.That(reports, Has.Count.EqualTo(1), "One click must not print both predicted and server results.");
                var text = reports.Single().Msg.Message;
                Assert.That(text, Does.Contain(hatName));
                Assert.That(text, Does.Not.Contain(hiddenName));
                Assert.That(text, Does.Not.Contain(Loc.GetString("rockhill-examine-injury-1")));
            });
            await observer.WaitAssertion(() =>
                Assert.That(otherChat.History.Skip(otherStart).Any(h => h.Msg.Message.Contains(hatName)), Is.False));

            async Task ReadRana(bool covered)
            {
                await Server.WaitPost(() =>
                {
                    var actor = SEntMan.GetEntity(target);
                    var body = SEntMan.GetComponent<RockhillVitalityComponent>(actor);
                    body.LocalDamage[RockhillHitZone.Head] = new DamageSpecifier { DamageDict = { ["Slash"] = 15 } };
                    var stream = SEntMan.GetComponent<Content.Shared.Body.Components.BloodstreamComponent>(actor);
                    var blood = Server.System<BloodstreamSystem>();
                    blood.TryModifyBleedAmount(actor, 2f - stream.BleedAmount);
                    body.LocalBleeding[RockhillHitZone.Head] = new() { ["Slash"] = new(2f, 2f, 0f) };
                    if (!covered)
                    {
                        var inv = Server.System<InventorySystem>();
                        Assert.That(inv.TryUnequip(actor, "head", out _, force: true), Is.True);
                    }
                    else
                    {
                        var inv = Server.System<InventorySystem>();
                        Assert.That(inv.TryEquip(actor, SEntMan.GetEntity(hat), "head", silent: true, force: true), Is.True);
                    }
                });
                await TickBoth(8);
                await Client.WaitPost(() => start = chat.History.Count);
                await PressKey(ContentKeyFunctions.ExamineEntity, cursorEntity: target);
                await TickBoth(12);
                await Client.WaitAssertion(() =>
                {
                    var text = chat.History.Skip(start).Single(h => h.Msg.Channel == ChatChannel.Visual).Msg.Message;
                    var severity = Loc.GetString("rockhill-examine-bleed-2");
                    var expected = covered
                        ? Loc.GetString("rockhill-examine-bleeding", ("severity", severity))
                        : Loc.GetString("rockhill-examine-bleeding-located", ("severity", severity), ("zones", Loc.GetString("rockhill-examine-zone-head")));
                    Assert.That(text, Does.Contain(expected));
                    Assert.That(text, Does.Contain(Loc.GetString("rockhill-examine-injury-1")));
                });
                await observer.WaitAssertion(() => Assert.That(otherChat.History.Skip(otherStart).Any(h =>
                    h.Msg.Channel == ChatChannel.Visual && h.Msg.Message.Contains(Loc.GetString("rockhill-examine-injury-1"))), Is.False));
            }

            await ReadRana(false);
            await ReadRana(true);

            var far = SEntMan.GetNetCoordinates(SEntMan.GetCoordinates(PlayerCoords).Offset(new System.Numerics.Vector2(30, 0)));
            var remote = await Spawn("Pen", far);
            await Client.WaitPost(() => start = chat.History.Count);
            await PressKey(ContentKeyFunctions.ExamineEntity, coordinates: far, cursorEntity: remote);
            await TickBoth(8);
            await Client.WaitAssertion(() => Assert.That(chat.History.Skip(start).Any(h =>
                h.Msg.Channel == ChatChannel.Visual && h.Msg.Message.Contains(hiddenName)), Is.False));
        }
        finally
        {
            await observer.WaitPost(() => ((IClientNetManager) observer.NetMan).ClientDisconnect("test complete"));
            await TickBoth(5);
        }
    }
}
