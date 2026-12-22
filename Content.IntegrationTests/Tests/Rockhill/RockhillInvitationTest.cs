using System.Linq;
using System.Numerics;
using System.Reflection;
using Content.Client.IoC;
using Content.Client.Lobby;
using Content.Client.Parallax.Managers;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.Preferences.Managers;
using Content.Shared.Humanoid;
using Content.Shared.Preferences;
using Content.Shared.Rockhill;
using Robust.Client;
using Robust.Client.Player;
using Robust.Shared.Configuration;
using Robust.Shared.ContentPack;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Log;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Timing;
using Robust.UnitTesting;
using ClientInvites = Content.Client.Lobby.RockhillInvitationSystem;
using ServerInvites = Content.Server.Rockhill.RockhillInvitationSystem;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillInvitationTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [Test]
    public void ExistingPrivacyBitsStayPrivateAndMapToNewSafeSocialChoices()
    {
        var closed = default(RockhillPrivateProfile);
        foreach (var scene in Enum.GetValues<RockhillScene>())
            Assert.That(closed.Allows(scene), Is.False, $"{scene} must default to closed");

        var conversation = closed.Toggle(RockhillScene.Conversation);
        Assert.That(conversation.Allows(RockhillScene.Conversation), Is.True);
        Assert.That(conversation.Allows(RockhillScene.Greet), Is.True);
        Assert.That(conversation.Allows(RockhillScene.Wave), Is.True);
        Assert.That(conversation.Allows(RockhillScene.Handshake), Is.False);
        var contact = closed.Toggle(RockhillScene.Contact);
        Assert.That(contact.Allows(RockhillScene.Handshake), Is.True);
        Assert.That(contact.Allows(RockhillScene.Hug), Is.True);
        Assert.That(contact.Allows(RockhillScene.HighFive), Is.True);
        Assert.That(contact.Allows(RockhillScene.Romance), Is.False);
        Assert.That(contact.Allows((RockhillScene) 255), Is.False);

        // The previous format remains valid and only the owning adult character can load its choices.
        var old = RockhillPrivateProfile.Parse("1\nAda\n00003", "Ada", 18);
        Assert.That(old.Allows(RockhillScene.Greet) && old.Allows(RockhillScene.HighFive), Is.True);
        Assert.That(RockhillPrivateProfile.Parse(old.Encode("Ada"), "Ada", 17), Is.EqualTo(closed));
        Assert.That(RockhillPrivateProfile.Parse(old.Encode("Ada"), "Other", 18), Is.EqualTo(closed));
        Assert.That(old with { Invitations = 0 }, Is.EqualTo(closed));

        var fields = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        Assert.That(typeof(RockhillInvitationRequest).GetFields(fields).Select(f => f.Name),
            Is.EquivalentTo(new[] { "Target", "Scene" }));
        Assert.That(typeof(RockhillInvitation).GetFields(fields).Select(f => f.Name),
            Is.EquivalentTo(new[] { "Sender", "Scene", "Id" }));
        Assert.That(typeof(RockhillInvitationSent).GetFields(fields).Select(f => f.Name),
            Is.EquivalentTo(new[] { "Recipient", "Scene", "Id" }));
        Assert.That(typeof(RockhillInvitationAccepted).GetFields(fields).Select(f => f.Name),
            Is.EquivalentTo(new[] { "Other", "Scene", "Id" }));
        Assert.That(typeof(HumanoidCharacterProfile).GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .Any(f => f.FieldType == typeof(RockhillPrivateProfile)), Is.False);
    }

    [Test]
    public async Task InvitationsRequireEligibleAdultsAndExplicitAcceptanceWithoutRevealingFilters()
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

        // Use the replicated mode before the second client connects instead of changing the
        // same CVar three times in one server tick.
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
        EntityCoordinates near = default;
        var system = Server.System<ServerInvites>();
        uint blocked = 0;
        uint declined = 0;
        uint accepted = 0;
        uint expired = 0;

        // Advance only the server's test clock for immediate policy boundary checks without hours
        // of gameplay and unrelated health/atmosphere changes. Restore before running world ticks.
        void After(TimeSpan duration, Action assertions)
        {
            var time = Server.ResolveDependency<IGameTiming>();
            var original = time.TimeBase;
            try
            {
                time.TimeBase = (original.Item1 + duration, original.Item2);
                assertions();
            }
            finally
            {
                time.TimeBase = original;
            }
        }

        try
        {
            await TickBoth(60);
            await Server.WaitAssertion(() =>
            {
                Assert.That(observer.Session, Is.Not.Null);
                var prefs = Server.ResolveDependency<IServerPreferencesManager>();
                Assert.That(prefs.GetPreferencesOrNull(ServerSession!.UserId)?.SelectedCharacter.Age, Is.GreaterThanOrEqualTo(18));
                Assert.That(prefs.GetPreferencesOrNull(observer.Session!.UserId)?.SelectedCharacter.Age, Is.GreaterThanOrEqualTo(18));

                near = SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates.Offset(new Vector2(0.45f, 0));
                recipient = SEntMan.SpawnAttachedTo("MobHuman", near);
                recipientNet = SEntMan.GetNetEntity(recipient);
                Server.PlayerMan.SetAttachedEntity(Server.PlayerMan.GetSessionById(observer.Session.UserId), recipient);
                var profile = Server.System<HumanoidProfileSystem>();
                profile.ApplyProfileTo(SPlayer, HumanoidCharacterProfile.DefaultWithSpecies().WithAge(26));
                profile.ApplyProfileTo(recipient, HumanoidCharacterProfile.DefaultWithSpecies().WithAge(26));
                var transform = Server.System<SharedTransformSystem>();

                Assert.That(system.TryInvite(SPlayer, SPlayer, RockhillScene.Conversation), Is.Null);
                Assert.That(system.TryInvite(SPlayer, recipient, (RockhillScene) 255), Is.Null);
                profile.ApplyProfileTo(recipient, HumanoidCharacterProfile.DefaultWithSpecies().WithAge(17));
                Assert.That(system.TryInvite(SPlayer, recipient, RockhillScene.Greet), Is.Null);
                profile.ApplyProfileTo(recipient, HumanoidCharacterProfile.DefaultWithSpecies().WithAge(26));
                transform.SetCoordinates(recipient, near.Offset(new Vector2(5, 0)));
                Assert.That(system.TryInvite(SPlayer, recipient, RockhillScene.Greet), Is.Null);
                transform.SetCoordinates(recipient, near);
                var unattended = SEntMan.SpawnAttachedTo("MobHuman", near);
                Assert.That(system.TryInvite(SPlayer, unattended, RockhillScene.Greet), Is.Null);
                SEntMan.DeleteEntity(unattended);


            });
            await TickBoth(24);

            await Client.WaitAssertion(() =>
            {
                var mgr = Client.ResolveDependency<IClientPreferencesManager>();
                Assert.That(Client.CfgMan.GetCVar(RockhillGameplayCVars.MedievalMode), Is.True, "Sender mode replicated");
                Assert.That(Client.ResolveDependency<IPlayerManager>().LocalEntity, Is.EqualTo(CPlayer), "Sender attached");
                Assert.That(CEntMan.HasComponent<RockhillCharacterStatsComponent>(CPlayer), Is.True, "Sender character stats");
                Assert.That(CEntMan.GetComponent<HumanoidProfileComponent>(CPlayer).Age, Is.GreaterThanOrEqualTo(18), "Sender body age");
                Assert.That(mgr.Preferences, Is.Not.Null, "Sender profile loaded");
                var prefs = mgr.Preferences!;
                Assert.That(prefs.SelectedCharacter.Age, Is.GreaterThanOrEqualTo(18), "Sender selected age");
                Assert.That(mgr.PrivateProfiles.Write(prefs.SelectedCharacterIndex, prefs.SelectedCharacter,
                    default(RockhillPrivateProfile).Toggle(RockhillScene.Conversation)), Is.True);
            });
            await observer.WaitAssertion(() =>
            {
                var mgr = observer.ResolveDependency<IClientPreferencesManager>();
                Assert.That(observer.ResolveDependency<IConfigurationManager>().GetCVar(RockhillGameplayCVars.MedievalMode), Is.True, "Recipient mode replicated");
                var body = observer.EntMan.GetEntity(recipientNet);
                Assert.That(observer.ResolveDependency<IPlayerManager>().LocalEntity, Is.EqualTo(body), "Recipient attached");
                Assert.That(observer.EntMan.HasComponent<RockhillCharacterStatsComponent>(body), Is.True, "Recipient character stats");
                Assert.That(observer.EntMan.GetComponent<HumanoidProfileComponent>(body).Age, Is.GreaterThanOrEqualTo(18), "Recipient body age");
                Assert.That(mgr.Preferences, Is.Not.Null, "Recipient profile loaded");
                var prefs = mgr.Preferences!;
                Assert.That(prefs.SelectedCharacter.Age, Is.GreaterThanOrEqualTo(18), "Recipient selected age");
                Assert.That(mgr.PrivateProfiles.Write(prefs.SelectedCharacterIndex, prefs.SelectedCharacter, default), Is.True);
            });

            // Exercise the same actual request path as the social panel's button.
            await Client.WaitAssertion(() =>
            {
                var localTarget = CEntMan.GetEntity(recipientNet);
                var panel = Client.System<ClientInvites>();
                Assert.That(panel.OpenSocialPanel(localTarget), Is.Not.Null, "Client can open the invitation panel");
                Assert.That(panel.RequestScene(localTarget, RockhillScene.Greet), Is.True);
            });
            await TickBoth(8);
            await Client.WaitAssertion(() =>
            {
                var panel = Client.System<ClientInvites>();
                Assert.That(panel.PendingOutgoingCount, Is.EqualTo(1), "Creation acknowledgment reached sender");
                blocked = panel.PendingOutgoingIds.Single();
            });
            await Server.WaitAssertion(() =>
            {
                Assert.That(system.PendingCount, Is.EqualTo(1));
                Assert.That(system.TryInvite(SPlayer, recipient, RockhillScene.Wave), Is.Null);
                Assert.That(system.TryAccept(SPlayer, blocked), Is.False, "Sender cannot consent as recipient.");
                Assert.That(system.TryCancel(recipient, blocked), Is.False);
                Assert.That(system.TryDecline(SPlayer, blocked), Is.False);
            });

            // Sender sees a private creation acknowledgment, not whether the receiver's filter is open.
            await Client.WaitAssertion(() => Assert.That(Client.System<ClientInvites>().HasOutgoing(blocked), Is.True));
            await observer.WaitAssertion(() =>
            {
                Assert.That(observer.System<ClientInvites>().HasIncoming(blocked), Is.False);
                Assert.That(observer.System<ClientInvites>().AcceptIncoming(blocked), Is.False);
            });

            await Server.WaitAssertion(() =>
            {
                Assert.That(system.TryCancel(SPlayer, blocked), Is.True);
                Assert.That(system.TryAccept(recipient, blocked), Is.False);
                declined = system.TryInvite(recipient, SPlayer, RockhillScene.Wave)!.Value;
            });
            await TickBoth(12);

            await Client.WaitAssertion(() =>
            {
                var invitation = Client.System<ClientInvites>();
                Assert.That(invitation.HasIncoming(declined), Is.True);
                Assert.That(invitation.DeclineIncoming(declined), Is.True);
                Assert.That(invitation.HasIncoming(declined), Is.False);
                Assert.That(invitation.AcceptIncoming(declined), Is.False);
            });
            await observer.WaitAssertion(() => Assert.That(observer.System<ClientInvites>().HasOutgoing(declined), Is.True));
            await TickBoth(4);

            await Server.WaitAssertion(() =>
            {
                // Declining consumes active consent without sending any reply/read signal.
                Assert.That(system.PendingCount, Is.Zero);
                Assert.That(system.TryAccept(SPlayer, declined), Is.False);
                After(ServerInvites.InvitationCooldown + TimeSpan.FromSeconds(1), () =>
                    Assert.That(system.TryInvite(recipient, SPlayer, RockhillScene.Greet), Is.Null,
                        "Decline cannot become a read receipt via re-invitation during the original lifetime."));
                system.RevokeAll(SPlayer);
                Assert.That(system.PendingCount, Is.Zero);
                Assert.That(system.TryAccept(SPlayer, declined), Is.False);
            });

            await observer.WaitAssertion(() =>
            {
                var mgr = observer.ResolveDependency<IClientPreferencesManager>();
                var prefs = mgr.Preferences!;
                Assert.That(mgr.PrivateProfiles.Write(prefs.SelectedCharacterIndex, prefs.SelectedCharacter,
                    default(RockhillPrivateProfile).Toggle(RockhillScene.Contact)), Is.True);
            });
            await Server.WaitAssertion(() =>
            {
                After(ServerInvites.InvitationLifetime + TimeSpan.FromSeconds(1), () =>
                {
                    accepted = system.TryInvite(SPlayer, recipient, RockhillScene.Handshake)!.Value;
                });
            });
            await TickBoth(12);

            await Client.WaitAssertion(() => Assert.That(Client.System<ClientInvites>().HasOutgoing(accepted), Is.True));
            await observer.WaitAssertion(() =>
            {
                var invitation = observer.System<ClientInvites>();
                Assert.That(invitation.HasIncoming(accepted), Is.True);
                Assert.That(invitation.AcceptIncoming(accepted), Is.True);
                Assert.That(invitation.AcceptIncoming(accepted), Is.False);
            });
            await TickBoth(12);
            await Client.WaitAssertion(() => Assert.That(Client.System<ClientInvites>().HasOutgoing(accepted), Is.False));
            await observer.WaitAssertion(() => Assert.That(observer.System<ClientInvites>().HasIncoming(accepted), Is.False));
            await Server.WaitAssertion(() =>
            {
                Assert.That(system.PendingCount, Is.Zero, "Explicit acceptance consumes the request exactly once.");
                Assert.That(system.TryAccept(recipient, accepted), Is.False, "A replay cannot perform a second acceptance.");
                Assert.That(SEntMan.GetComponent<TransformComponent>(recipient).MapID, Is.EqualTo(MapId));
                // Revoke an active invitation, not merely a dismissed one.
                After(TimeSpan.FromSeconds(70), () =>
                {
                    var revoked = system.TryInvite(recipient, SPlayer, RockhillScene.Greet)!.Value;
                    Assert.That(system.PendingCount, Is.EqualTo(1));
                    system.RevokeAll(SPlayer);
                    Assert.That(system.TryAccept(SPlayer, revoked), Is.False);
                });
                Assert.That(system.PendingCount, Is.Zero);

                // Re-validate reach at the moment of acceptance. A genuine but stale token
                // cannot cause a remote or unsolicited effect.
                After(TimeSpan.FromSeconds(110), () =>
                {
                    var stale = system.TryInvite(SPlayer, recipient, RockhillScene.Handshake)!.Value;
                    var transform = Server.System<SharedTransformSystem>();
                    var oldPosition = SEntMan.GetComponent<TransformComponent>(recipient).Coordinates;
                    transform.SetCoordinates(recipient, oldPosition.Offset(new Vector2(5, 0)));
                    Assert.That(system.TryAccept(recipient, stale), Is.False);
                    transform.SetCoordinates(recipient, oldPosition);
                });
                Assert.That(system.PendingCount, Is.Zero);

                // An expired opaque token cannot be accepted even if still displayed by a client.
                After(TimeSpan.FromSeconds(150), () =>
                {
                    expired = system.TryInvite(recipient, SPlayer, RockhillScene.Greet)!.Value;
                    After(ServerInvites.InvitationLifetime, () =>
                        Assert.That(system.TryAccept(SPlayer, expired), Is.False));
                });
                Assert.That(system.PendingCount, Is.Zero);
                Server.CfgMan.SetCVar(RockhillGameplayCVars.MedievalMode, false);
                Assert.That(system.TryInvite(SPlayer, recipient, RockhillScene.Greet), Is.Null);
            });
        }
        finally
        {
            await Server.WaitPost(() =>
            {
                if (recipient.IsValid())
                    system.RevokeAll(recipient);
                Server.CfgMan.SetCVar(RockhillGameplayCVars.MedievalMode, false);
            });
            await observer.WaitPost(() => ((IClientNetManager) observer.NetMan).ClientDisconnect("test complete"));
            await TickBoth(5);
        }
    }
}
