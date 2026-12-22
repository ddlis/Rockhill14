using System.Numerics;
using Content.Client.Popups;
using Content.Shared.Humanoid;
using Content.Shared.Rockhill;
using Content.Shared.Verbs;
using Robust.Client.Player;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Configuration;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Client.Lobby;

public sealed partial class RockhillInvitationSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _config = default!;
    [Dependency] private IClientPreferencesManager _preferences = default!;
    [Dependency] private IPlayerManager _players = default!;
    [Dependency] private PopupSystem _popup = default!;
    [Dependency] private IGameTiming _time = default!;

    private readonly record struct Pending(NetEntity Other, RockhillScene Scene, TimeSpan Until);
    private readonly Dictionary<uint, Pending> _incoming = new();
    private readonly Dictionary<uint, Pending> _outgoing = new();
    private readonly Dictionary<uint, Pending> _acceptedLocally = new();
    private DefaultWindow? _window;
    private BoxContainer? _contents;
    private EntityUid? _target;
    private string? _status;
    private (EntityUid Owner, int Slot, string Character, int Age)? _context;
    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(30);
    private TimeSpan _nextFilterCheck;

    public override void Initialize()
    {
        SubscribeNetworkEvent<RockhillInvitation>(OnInvitation);
        SubscribeNetworkEvent<RockhillInvitationSent>(OnSent);
        SubscribeNetworkEvent<RockhillInvitationAccepted>(OnAccepted);
        SubscribeLocalEvent<HumanoidProfileComponent, GetVerbsEvent<Verb>>(OnVerbs);
        SubscribeLocalEvent<Robust.Shared.Player.LocalPlayerDetachedEvent>(_ => Reset());
    }

    private bool IsAdult(EntityUid entity) =>
        TryComp<HumanoidProfileComponent>(entity, out var profile) &&
        profile.Age >= RockhillPrivateProfile.Adult;

    private bool CanUsePanel()
    {
        if (!_config.GetCVar(RockhillGameplayCVars.MedievalMode) ||
            _players.LocalEntity is not { } me || !HasComp<RockhillCharacterStatsComponent>(me) || !IsAdult(me) ||
            _preferences.Preferences is not { } prefs || prefs.SelectedCharacter.Age < RockhillPrivateProfile.Adult)
            return false;

        var context = (me, prefs.SelectedCharacterIndex, prefs.SelectedCharacter.Name, prefs.SelectedCharacter.Age);
        if (_context != context)
        {
            Reset();
            _context = context;
        }
        return true;
    }

    private bool Allows(RockhillScene scene)
    {
        return CanUsePanel() && _preferences.Preferences is { } prefs &&
            _preferences.PrivateProfiles.Read(prefs.SelectedCharacterIndex, prefs.SelectedCharacter).Allows(scene);
    }

    private void OnInvitation(RockhillInvitation invitation)
    {
        if (!Allows(invitation.Scene) || !TryGetEntity(invitation.Sender, out var sender) ||
            !IsAdult(sender.Value) || invitation.Id == 0 || _incoming.ContainsKey(invitation.Id))
            return;

        _incoming[invitation.Id] = new Pending(invitation.Sender, invitation.Scene, _time.CurTime + Lifetime);
        // The dialog is local and the request alone does not constitute consent.
        OpenPanel();
    }

    private void OnSent(RockhillInvitationSent sent)
    {
        if (!CanUsePanel() || !RockhillScenePolicy.IsSupportedScene(sent.Scene) || sent.Id == 0)
            return;

        _outgoing[sent.Id] = new Pending(sent.Recipient, sent.Scene, _time.CurTime + Lifetime);
        _status = Loc.GetString("rockhill-social-sent");
        Refresh();
    }

    private void OnAccepted(RockhillInvitationAccepted accepted)
    {
        if (!CanUsePanel())
            return;

        if (!_outgoing.Remove(accepted.Id, out var pending) && !_acceptedLocally.Remove(accepted.Id, out pending))
            return;

        if (pending.Other != accepted.Other || pending.Scene != accepted.Scene)
            return;

        // Narrate this mutual, consented interaction only for the two participating clients.
        // Missing translations fall back to confirmation, never an invented action.
        _status = Loc.TryGetString($"rockhill-social-complete-{pending.Scene}", out var narration,
            ("name", OtherName(pending.Other)))
            ? narration
            : Loc.GetString("rockhill-social-accepted", ("scene", SceneName(pending.Scene)));
        if (_players.LocalEntity is {} me)
            _popup.PopupEntity(_status, me);
        Refresh();
    }

    internal bool HasIncoming(uint id) => _incoming.ContainsKey(id);
    internal bool HasOutgoing(uint id) => _outgoing.ContainsKey(id);
    internal int PendingIncomingCount => _incoming.Count;
    internal int PendingOutgoingCount => _outgoing.Count;
    internal IReadOnlyCollection<uint> PendingOutgoingIds => _outgoing.Keys;

    internal bool AcceptIncoming(uint id)
    {
        if (!CanUsePanel() || !_incoming.Remove(id, out var pending))
            return false;

        if (pending.Until <= _time.CurTime || !Allows(pending.Scene))
        {
            Refresh();
            return false;
        }

        _acceptedLocally[id] = pending;
        RaiseNetworkEvent(new RockhillInvitationAccept(id));
        _status = Loc.GetString("rockhill-social-confirming");
        Refresh();
        return true;
    }

    internal bool DeclineIncoming(uint id)
    {
        // Explicit refusals invalidate the token server-side, but never produce a sender receipt.
        if (!CanUsePanel() || !_incoming.Remove(id))
            return false;
        RaiseNetworkEvent(new RockhillInvitationDecline(id));
        _status = Loc.GetString("rockhill-social-dismissed");
        Refresh();
        return true;
    }

    internal bool CancelOutgoing(uint id)
    {
        if (!CanUsePanel() || !_outgoing.Remove(id))
            return false;

        RaiseNetworkEvent(new RockhillInvitationCancel(id));
        _status = Loc.GetString("rockhill-social-withdrawn");
        Refresh();
        return true;
    }

    internal bool RequestScene(EntityUid target, RockhillScene scene)
    {
        if (!CanUsePanel() || target == _players.LocalEntity || !IsAdult(target) ||
            !RockhillScenePolicy.IsSupportedScene(scene))
            return false;

        RaiseNetworkEvent(new RockhillInvitationRequest(GetNetEntity(target), scene));
        return true;
    }

    private void OnVerbs(EntityUid uid, HumanoidProfileComponent profile, GetVerbsEvent<Verb> args)
    {
        if (args.User != _players.LocalEntity || profile.Age < RockhillPrivateProfile.Adult || !CanUsePanel())
            return;

        if (uid == args.User)
        {
            args.Verbs.Add(new Verb
            {
                ClientExclusive = true,
                Text = Loc.GetString("rockhill-social-panel"),
                Act = () => OpenPanel(),
            });
            args.Verbs.Add(new Verb
            {
                ClientExclusive = true,
                Text = Loc.GetString("rockhill-private-revoke"),
                Act = RevokeAll,
            });
        }
        else if (args.CanAccess && args.CanInteract && IsAdult(uid))
        {
            // No lookup of the other player's private preference bits. The same menu is offered to every valid target.
            args.Verbs.Add(new Verb
            {
                ClientExclusive = true,
                Text = Loc.GetString("rockhill-social-panel"),
                Act = () => OpenSocialPanel(uid),
            });
        }
    }

    internal DefaultWindow? OpenSocialPanel(EntityUid target)
    {
        if (!CanUsePanel() || !IsAdult(target) || target == _players.LocalEntity)
            return null;
        _target = target;
        return OpenPanel();
    }

    private DefaultWindow? OpenPanel()
    {
        if (!CanUsePanel())
            return null;

        if (_window == null)
        {
            _window = new DefaultWindow
            {
                Name = "RockhillSocialWindow",
                Title = Loc.GetString("rockhill-social-panel"),
                SetSize = new Vector2(430, 520),
                MinSize = new Vector2(360, 300),
            };
            var scroll = new ScrollContainer { HScrollEnabled = false };
            _contents = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 8 };
            scroll.AddChild(_contents);
            _window.Contents.AddChild(scroll);
        }

        Refresh();
        if (!_window.IsOpen)
            _window.OpenCentered();
        return _window;
    }

    private string SceneName(RockhillScene scene) => Loc.GetString($"rockhill-scene-{scene}");

    private string OtherName(NetEntity other) =>
        TryGetEntity(other, out var uid) && TryComp<MetaDataComponent>(uid, out var metadata)
            ? metadata.EntityName
            : Loc.GetString("rockhill-social-other");

    private void Refresh()
    {
        if (_contents == null)
            return;

        _contents.RemoveAllChildren();
        var info = new RichTextLabel { HorizontalExpand = true };
        info.SetMessage(Loc.GetString("rockhill-social-help"));
        _contents.AddChild(info);

        if (_target is { } target && IsAdult(target))
        {
            _contents.AddChild(new Label { Text = Loc.GetString("rockhill-social-target", ("name", OtherName(GetNetEntity(target)))), ClipText = true });
            foreach (var scene in Enum.GetValues<RockhillScene>())
                AddButton(_contents, SceneName(scene), () => RequestScene(target, scene));
        }
        else
        {
            _contents.AddChild(new Label { Text = Loc.GetString("rockhill-social-choose-target"), ClipText = true });
        }

        AddHeading("rockhill-social-incoming");
        foreach (var (id, pending) in _incoming)
        {
            var captured = id;
            var row = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 6 };
            _contents.AddChild(new Label { Text = $"{OtherName(pending.Other)}: {SceneName(pending.Scene)}", ClipText = true });
            AddButton(row, Loc.GetString("rockhill-social-accept"), () => AcceptIncoming(captured));
            AddButton(row, Loc.GetString("rockhill-social-decline"), () => DeclineIncoming(captured));
            _contents.AddChild(row);
        }
        if (_incoming.Count == 0)
            AddHeading("rockhill-social-none");

        AddHeading("rockhill-social-outgoing");
        foreach (var (id, pending) in _outgoing)
        {
            var captured = id;
            _contents.AddChild(new Label { Text = $"{OtherName(pending.Other)}: {SceneName(pending.Scene)}", ClipText = true });
            AddButton(_contents, Loc.GetString("rockhill-social-cancel"), () => CancelOutgoing(captured));
        }
        if (_outgoing.Count == 0)
            AddHeading("rockhill-social-none");

        if (_status != null)
            _contents.AddChild(new Label { Text = _status, ClipText = true });
        AddButton(_contents, Loc.GetString("rockhill-private-revoke"), RevokeAll);
    }

    private void AddHeading(string loc) => _contents?.AddChild(new Label { Text = Loc.GetString(loc) });

    private static void AddButton(BoxContainer owner, string text, Action action)
    {
        var button = new Button { Text = text, MinHeight = 30, HorizontalExpand = true };
        button.OnPressed += _ => action();
        owner.AddChild(button);
    }

    private void RevokeAll()
    {
        if (_preferences.Preferences is not { } prefs)
            return;

        var slot = prefs.SelectedCharacterIndex;
        var profile = prefs.SelectedCharacter;
        var settings = _preferences.PrivateProfiles.Read(slot, profile);
        var saved = _preferences.PrivateProfiles.Write(slot, profile, settings with { Invitations = 0 });
        _incoming.Clear();
        _outgoing.Clear();
        _acceptedLocally.Clear();
        RaiseNetworkEvent(new RockhillInvitationRevokeAll());
        _status = Loc.GetString(saved ? "rockhill-private-revoked" : "rockhill-private-error");
        if (_players.LocalEntity is {} me)
            _popup.PopupEntity(_status, me);
        Refresh();
    }

    public override void Update(float frameTime)
    {
        if (!CanUsePanel())
        {
            if (_window != null || _incoming.Count > 0 || _outgoing.Count > 0 || _acceptedLocally.Count > 0)
                Reset();
            return;
        }

        var changed = Expire(_incoming) | Expire(_outgoing) | Expire(_acceptedLocally);
        // Read once a second while requests are pending rather than doing local storage
        // I/O per game frame. Acceptance still immediately revalidates the filter.
        if (_incoming.Count > 0 && _time.CurTime >= _nextFilterCheck &&
            _preferences.Preferences is { } prefs)
        {
            _nextFilterCheck = _time.CurTime + TimeSpan.FromSeconds(1);
            var settings = _preferences.PrivateProfiles.Read(prefs.SelectedCharacterIndex, prefs.SelectedCharacter);
            foreach (var (id, pending) in _incoming)
            {
                if (!settings.Allows(pending.Scene))
                {
                    _incoming.Remove(id);
                    changed = true;
                }
            }
        }
        if (changed)
            Refresh();
    }

    private bool Expire(Dictionary<uint, Pending> entries)
    {
        var changed = false;
        foreach (var (id, pending) in entries)
        {
            if (pending.Until > _time.CurTime)
                continue;
            entries.Remove(id);
            changed = true;
        }
        return changed;
    }

    private void Reset()
    {
        _window?.Close();
        _window?.Dispose();
        _window = null;
        _contents = null;
        _incoming.Clear();
        _outgoing.Clear();
        _acceptedLocally.Clear();
        _target = null;
        _status = null;
        _context = null;
        _nextFilterCheck = TimeSpan.Zero;
    }

    public override void Shutdown()
    {
        Reset();
        base.Shutdown();
    }
}
