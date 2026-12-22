using System.Linq;
using System.Security.Cryptography;
using Content.Server.Preferences.Managers;
using Content.Shared.ActionBlocker;
using Content.Shared.GameTicking;
using Content.Shared.Humanoid;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Systems;
using Content.Shared.Rockhill;
using Robust.Shared.Configuration;
using Robust.Shared.Enums;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server.Rockhill;

/// <summary>
/// Offers short-lived invitations for ordinary, non-explicit roleplay. Both attached players
/// must explicitly participate. No preferences, decline reason, read receipt or broadcast exists.
/// </summary>
public sealed partial class RockhillInvitationSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _config = default!;
    [Dependency] private IServerPreferencesManager _preferences = default!;
    [Dependency] private IGameTiming _time = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private MobStateSystem _mobs = default!;
    [Dependency] private ActionBlockerSystem _blocker = default!;

    internal const float InvitationRange = 1.5f;
    internal static readonly TimeSpan InvitationCooldown = TimeSpan.FromSeconds(20);
    internal static readonly TimeSpan InvitationLifetime = TimeSpan.FromSeconds(30);

    private sealed record Pending(EntityUid Sender, EntityUid Recipient, NetUserId From,
        NetUserId To, INetChannel FromChannel, INetChannel ToChannel, RockhillScene Scene, TimeSpan Expires, bool Declined = false);

    private readonly Dictionary<NetUserId, TimeSpan> _next = new();
    private readonly Dictionary<uint, Pending> _pending = new();
    private TimeSpan _nextCleanup;
    internal int PendingCount => _pending.Values.Count(p => !p.Declined);

    public override void Initialize()
    {
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ =>
        {
            _next.Clear();
            _pending.Clear();
            _nextCleanup = default;
        });
        SubscribeLocalEvent<PlayerDetachedEvent>(ev => RevokeUser(ev.Player.UserId));
        SubscribeNetworkEvent<RockhillInvitationRequest>((msg, args) =>
        {
            if (args.SenderSession.AttachedEntity is { } sender &&
                TryGetEntity(msg.Target, out var recipient) && recipient is { } target)
                TryInvite(sender, target, msg.Scene);
        });
        SubscribeNetworkEvent<RockhillInvitationAccept>((msg, args) =>
        {
            if (args.SenderSession.AttachedEntity is { } recipient)
                TryAccept(recipient, msg.Id);
        });
        SubscribeNetworkEvent<RockhillInvitationDecline>((msg, args) =>
        {
            if (args.SenderSession.AttachedEntity is { } recipient)
                TryDecline(recipient, msg.Id);
        });
        SubscribeNetworkEvent<RockhillInvitationCancel>((msg, args) =>
        {
            if (args.SenderSession.AttachedEntity is { } sender)
                TryCancel(sender, msg.Id);
        });
        SubscribeNetworkEvent<RockhillInvitationRevokeAll>((_, args) =>
        {
            if (args.SenderSession.AttachedEntity is { } actor)
                RevokeAll(actor);
        });
    }

    // Cleanup/refusal only requires an authentic live connection: never force a character
    // to remain eligible (alive, in range, adult profile) in order to revoke.
    private bool TryAuthenticatedActor(EntityUid uid, out ICommonSession session)
    {
        session = default!;
        if (!TryComp<ActorComponent>(uid, out var actor) ||
            actor.PlayerSession.AttachedEntity != uid ||
            actor.PlayerSession.Status != SessionStatus.InGame || actor.PlayerSession.Channel == null)
            return false;
        session = actor.PlayerSession;
        return true;
    }

    private bool TryActor(EntityUid uid, out ICommonSession session)
    {
        return TryAuthenticatedActor(uid, out session) &&
            HasComp<RockhillCharacterStatsComponent>(uid) &&
            TryComp<HumanoidProfileComponent>(uid, out var profile) && profile.Age >= 18 &&
            _preferences.GetPreferencesOrNull(session.UserId)?.SelectedCharacter.Age >= 18 &&
            _mobs.IsAlive(uid);
    }

    private bool EligiblePair(EntityUid sender, EntityUid recipient, out ICommonSession from, out ICommonSession to)
    {
        from = to = default!;
        if (sender == recipient ||
            !_config.GetCVar(RockhillGameplayCVars.MedievalMode) ||
            !TryActor(sender, out from) || !TryActor(recipient, out to) || from.UserId == to.UserId ||
            Transform(sender).MapID != Transform(recipient).MapID ||
            !_blocker.CanInteract(sender, recipient) || !_blocker.CanInteract(recipient, sender) ||
            !_interaction.IsAccessible(sender, recipient) ||
            !_interaction.IsAccessible(recipient, sender) ||
            !_interaction.InRangeUnobstructed(sender, recipient, range: InvitationRange))
            return false;
        return true;
    }

    internal static bool IsSupportedScene(RockhillScene scene) => RockhillScenePolicy.IsSupportedScene(scene);

    internal uint? TryInvite(EntityUid sender, EntityUid recipient, RockhillScene scene)
    {
        if (!IsSupportedScene(scene) || !EligiblePair(sender, recipient, out var from, out var to))
            return null;

        Cleanup();
        if (_next.TryGetValue(from.UserId, out var next) && next > _time.CurTime)
            return null;

        _next[from.UserId] = _time.CurTime + InvitationCooldown;
        // Limit both sides to one unresolved invitation. Even a flood from multiple senders
        // cannot stack prompts on a recipient. This state is never sent to another player.
        if (_pending.Values.Any(p => p.From == from.UserId || p.To == from.UserId ||
                                    p.From == to.UserId || p.To == to.UserId))
            return null;

        uint id;
        do
            id = (uint) RandomNumberGenerator.GetInt32(1, int.MaxValue);
        while (_pending.ContainsKey(id));

        _pending.Add(id, new Pending(sender, recipient, from.UserId, to.UserId, from.Channel, to.Channel, scene,
            _time.CurTime + InvitationLifetime));
        RaiseNetworkEvent(new RockhillInvitation(GetNetEntity(sender), scene, id), to);
        RaiseNetworkEvent(new RockhillInvitationSent(GetNetEntity(recipient), scene, id), from);
        return id;
    }

    internal bool TryAccept(EntityUid recipient, uint id)
    {
        if (!_pending.TryGetValue(id, out var pending) || pending.Declined || pending.Recipient != recipient ||
            !TryActor(recipient, out var current) || current.UserId != pending.To ||
            !ReferenceEquals(current.Channel, pending.ToChannel))
            return false;

        // Consume exactly once before validation/network sends; no response on expiry, revoke or stale actor.
        _pending.Remove(id);
        if (pending.Expires <= _time.CurTime ||
            !EligiblePair(pending.Sender, recipient, out var from, out var to) ||
            from.UserId != pending.From || to.UserId != pending.To ||
            !ReferenceEquals(from.Channel, pending.FromChannel) || !ReferenceEquals(to.Channel, pending.ToChannel))
            return false;

        RaiseNetworkEvent(new RockhillInvitationAccepted(GetNetEntity(recipient), pending.Scene, id), from);
        RaiseNetworkEvent(new RockhillInvitationAccepted(GetNetEntity(pending.Sender), pending.Scene, id), to);
        return true;
    }

    internal bool TryDecline(EntityUid recipient, uint id)
    {
        if (!_pending.TryGetValue(id, out var pending) || pending.Declined || pending.Recipient != recipient ||
            pending.Expires <= _time.CurTime ||
            !TryAuthenticatedActor(recipient, out var actor) || actor.UserId != pending.To ||
            !ReferenceEquals(actor.Channel, pending.ToChannel))
            return false;

        // Invalidate acceptance immediately, but retain a silent tombstone until the original
        // expiry. Otherwise the sender could probe the cooldown to distinguish decline from ignore.
        _pending[id] = pending with { Declined = true };
        return true;
    }

    internal bool TryCancel(EntityUid sender, uint id)
    {
        if (!_pending.TryGetValue(id, out var pending) || pending.Sender != sender ||
            !TryAuthenticatedActor(sender, out var actor) || actor.UserId != pending.From ||
            !ReferenceEquals(actor.Channel, pending.FromChannel))
            return false;
        return _pending.Remove(id);
    }

    internal void RevokeAll(EntityUid entity)
    {
        if (!TryAuthenticatedActor(entity, out var actor))
            return;
        foreach (var (id, pending) in _pending.ToArray())
        {
            if (pending.From == actor.UserId && pending.Sender == entity &&
                ReferenceEquals(actor.Channel, pending.FromChannel))
                _pending.Remove(id);
            else if (pending.To == actor.UserId && pending.Recipient == entity &&
                     ReferenceEquals(actor.Channel, pending.ToChannel))
                _pending[id] = pending with { Declined = true };
        }
    }

    private void RevokeUser(NetUserId user)
    {
        foreach (var (id, pending) in _pending.ToArray())
            if (pending.From == user || pending.To == user)
                _pending.Remove(id);
    }

    private void Cleanup()
    {
        foreach (var (id, pending) in _pending.ToArray())
            if (pending.Expires <= _time.CurTime ||
                !EligiblePair(pending.Sender, pending.Recipient, out var from, out var to) ||
                from.UserId != pending.From || to.UserId != pending.To ||
                !ReferenceEquals(from.Channel, pending.FromChannel) || !ReferenceEquals(to.Channel, pending.ToChannel))
                _pending.Remove(id);
        foreach (var (id, next) in _next.ToArray())
            if (next <= _time.CurTime)
                _next.Remove(id);
    }

    public override void Update(float frameTime)
    {
        if (_time.CurTime < _nextCleanup)
            return;
        _nextCleanup = _time.CurTime + TimeSpan.FromSeconds(1);
        Cleanup();
    }
}
