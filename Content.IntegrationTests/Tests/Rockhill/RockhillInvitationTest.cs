using System.Linq;
using System.Numerics;
using System.Reflection;
using Content.Client.IoC;
using Content.Client.Lobby;
using Content.Client.Parallax.Managers;
using Content.Client.Verbs;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.Rockhill;
using Content.Shared.Chat;
using Content.Shared.Examine;
using Content.Shared.Humanoid;
using Content.Shared.Preferences;
using Content.Shared.Rockhill;
using Content.Shared.Verbs;
using Robust.Client;
using Robust.Client.Player;
using Robust.Shared.Configuration;
using Robust.Shared.ContentPack;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Localization;
using Robust.Shared.Log;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.UnitTesting;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillInvitationTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [Test]
    public void RemovedSocialPanelHasNoServerOrNetworkImplementationAndPrivacyRemainsLocal()
    {
        // No hidden request path or dormant network handler remains.
        var assemblies = new[]
        {
            typeof(RockhillVitalityComponent).Assembly,
            typeof(RockhillVitalitySystem).Assembly,
            typeof(RockhillPrivateProfile).Assembly,
        };
        foreach (var assembly in assemblies)
            Assert.That(assembly.GetTypes().Any(t => t.Name.StartsWith("RockhillInvitation", StringComparison.Ordinal)), Is.False,
                $"Removed invitation types in {assembly.GetName().Name}");
        Assert.That(typeof(RockhillScene).Assembly, Is.SameAs(typeof(RockhillPrivateProfile).Assembly));
        Assert.That(Enum.GetValues<RockhillScene>(), Is.EquivalentTo(new[]
        {
            RockhillScene.Conversation, RockhillScene.Contact, RockhillScene.Romance,
        }));

        // Preserve the old persisted three bits for the local lobby editor.
        var closed = default(RockhillPrivateProfile);
        Assert.That(Enum.GetValues<RockhillScene>().All(scene => !closed.Allows(scene)), Is.True);
        var value = closed.Toggle(RockhillScene.Conversation).Toggle(RockhillScene.Contact);
        Assert.That(value.Allows(RockhillScene.Conversation), Is.True);
        Assert.That(value.Allows(RockhillScene.Contact), Is.True);
        Assert.That(value.Allows(RockhillScene.Romance), Is.False);
        Assert.That(value.Allows((RockhillScene) 255), Is.False);
        var old = RockhillPrivateProfile.Parse("1\nAda\n00003", "Ada", 18);
        Assert.That(old, Is.EqualTo(value));
        Assert.That(RockhillPrivateProfile.Parse(old.Encode("Ada"), "Ada", 18), Is.EqualTo(old));
        Assert.That(RockhillPrivateProfile.Parse(old.Encode("Ada"), "Ada", 17), Is.EqualTo(closed));
        Assert.That(RockhillPrivateProfile.Parse(old.Encode("Ada"), "Other", 18), Is.EqualTo(closed));
        Assert.That(old with { Invitations = 0 }, Is.EqualTo(closed));
        Assert.That(typeof(HumanoidCharacterProfile).GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .Any(f => f.FieldType == typeof(RockhillPrivateProfile) || f.Name.Contains("Invitations", StringComparison.OrdinalIgnoreCase)), Is.False);
    }

    [Test]
    public async Task NearbyAdultPlayersKeepOrdinaryVerbsAndEmotesWithoutInvitationPanel()
    {
        await AddAtmosphere();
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
        await Server.WaitPost(() => Server.CfgMan.SetCVar(RockhillGameplayCVars.MedievalMode, true));
        await RunTicks(6);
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

        EntityUid recipient = default;
        NetEntity recipientNet = default;
        NetEntity senderNet = default;

        try
        {
            await TickBoth(60);
            await Server.WaitAssertion(() =>
            {
                Assert.That(observer.Session, Is.Not.Null);
                Assert.That(observer.Session!.UserId, Is.Not.EqualTo(ServerSession!.UserId));
                senderNet = SEntMan.GetNetEntity(SPlayer);
                var near = SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates.Offset(new Vector2(0.65f, 0));
                recipient = SEntMan.SpawnAttachedTo("MobHuman", near);
                recipientNet = SEntMan.GetNetEntity(recipient);
                Server.PlayerMan.SetAttachedEntity(Server.PlayerMan.GetSessionById(observer.Session.UserId), recipient);
                var profile = Server.System<HumanoidProfileSystem>();
                profile.ApplyProfileTo(SPlayer, HumanoidCharacterProfile.DefaultWithSpecies().WithAge(26));
                profile.ApplyProfileTo(recipient, HumanoidCharacterProfile.DefaultWithSpecies().WithAge(26));

                // Ordinary in-world emotes must continue to execute through the standard chat path.
                var chat = Server.System<SharedChatSystem>();
                Assert.That(chat.TryEmoteWithChat(SPlayer, "Clap"), Is.True);
                Assert.That(chat.TryEmoteWithChat(recipient, "Clap"), Is.True);

                // Server sight/range checks must remain real for both ordinary players. The
                // client fixture separately bypasses only the unavailable headless viewport.
                var examine = Server.System<Content.Server.Examine.ExamineSystem>();
                Assert.That(examine.CanExamine(SPlayer, recipient), Is.True);
                Assert.That(examine.CanExamine(recipient, SPlayer), Is.True);
                var verbs = Server.System<SharedVerbSystem>();
                AssertNoRemovedVerbs(verbs.GetLocalVerbs(recipient, SPlayer, Verb.VerbTypes));
                AssertNoRemovedVerbs(verbs.GetLocalVerbs(SPlayer, recipient, Verb.VerbTypes));
            });
            await TickBoth(24);

            await Client.WaitAssertion(() =>
            {
                Assert.That(Client.CfgMan.GetCVar(RockhillGameplayCVars.MedievalMode), Is.True);
                Assert.That(Client.ResolveDependency<IPlayerManager>().LocalEntity, Is.EqualTo(CPlayer));
                var target = CEntMan.GetEntity(recipientNet);
                Assert.That(CEntMan.GetComponent<HumanoidProfileComponent>(target).Age, Is.EqualTo(26));
                AssertOrdinaryClientVerbsAndLocalPreferences(CEntMan, Client.System<VerbSystem>(), CPlayer, target,
                    Client.ResolveDependency<IClientPreferencesManager>());
            });

            await observer.WaitAssertion(() =>
            {
                Assert.That(observer.ResolveDependency<IConfigurationManager>().GetCVar(RockhillGameplayCVars.MedievalMode), Is.True);
                var body = observer.EntMan.GetEntity(recipientNet);
                Assert.That(observer.ResolveDependency<IPlayerManager>().LocalEntity, Is.EqualTo(body));
                var other = observer.EntMan.GetEntity(senderNet);
                Assert.That(observer.EntMan.GetComponent<HumanoidProfileComponent>(body).Age, Is.EqualTo(26));
                AssertOrdinaryClientVerbsAndLocalPreferences(observer.EntMan, observer.System<VerbSystem>(), body, other,
                    observer.ResolveDependency<IClientPreferencesManager>());
            });
            await TickBoth(8);
        }
        finally
        {
            await Server.WaitPost(() =>
            {
                Server.CfgMan.SetCVar(RockhillGameplayCVars.MedievalMode, false);
            });
            await observer.WaitPost(() => ((IClientNetManager) observer.NetMan).ClientDisconnect("test complete"));
            await TickBoth(5);
        }
    }

    private static void AssertOrdinaryClientVerbsAndLocalPreferences(IEntityManager entities, VerbSystem verbs, EntityUid owner,
        EntityUid other, IClientPreferencesManager preferences)
    {
        var prefs = preferences.Preferences!;
        var slot = prefs.SelectedCharacterIndex;
        var profile = prefs.SelectedCharacter;
        Assert.That(profile.Age, Is.GreaterThanOrEqualTo(18));
        var previous = preferences.PrivateProfiles.Read(slot, profile);
        var examiner = entities.GetComponent<ExaminerComponent>(owner);
        var checkOcclusion = examiner.CheckInRangeUnOccluded;
        try
        {
            // As in RockhillExamineChatTest, a headless integration client has no rendered
            // camera bounds to test against. Do not alter the real server's normal checks.
            examiner.CheckInRangeUnOccluded = false;
            Assert.That(preferences.PrivateProfiles.Write(slot, profile, previous with { Invitations = 0 }), Is.True);
            var baseline = verbs.GetLocalVerbs(other, owner, Verb.VerbTypes);
            AssertNoRemovedVerbs(baseline);
            Assert.That(baseline.OfType<ExamineVerb>().Any(verb => verb.Text == Loc.GetString("examine-verb-name")), Is.True,
                "The normal player context menu must still expose Examine.");
            var before = baseline.Select(verb => (verb.GetType(), verb.Text, verb.Category?.Text)).ToArray();

            Assert.That(preferences.PrivateProfiles.Write(slot, profile, previous with { Invitations = 7 }), Is.True);
            Assert.That(preferences.PrivateProfiles.Read(slot, profile).Invitations, Is.EqualTo(7));
            var after = verbs.GetLocalVerbs(other, owner, Verb.VerbTypes);
            AssertNoRemovedVerbs(after);
            Assert.That(after.Select(verb => (verb.GetType(), verb.Text, verb.Category?.Text)),
                Is.EquivalentTo(before), "Lobby privacy fields are now inert in-game and cannot reveal hidden context verbs.");
            AssertNoRemovedVerbs(verbs.GetLocalVerbs(owner, owner, Verb.VerbTypes));
        }
        finally
        {
            examiner.CheckInRangeUnOccluded = checkOcclusion;
            Assert.That(preferences.PrivateProfiles.Write(slot, profile, previous), Is.True);
        }
    }

    private static void AssertNoRemovedVerbs(System.Collections.Generic.IEnumerable<Verb> verbs)
    {
        var forbidden = new[]
        {
            "Social interactions", "Invite to a scene", "Withdraw invitation", "Revoke all invitations",
            "Общение", "Предложить сцену", "Отозвать приглашение", "Отозвать все приглашения",
            "rockhill-social-panel", "rockhill-invite", "rockhill-private-revoke",
        };
        Assert.That(verbs.Any(verb => forbidden.Contains(verb.Text) ||
            (verb.Category is { } category && forbidden.Contains(category.Text))), Is.False,
            "The ordinary context menu must not expose removed invitation actions.");
    }
}
