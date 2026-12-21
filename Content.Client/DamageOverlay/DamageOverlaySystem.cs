using System.Numerics;
using Content.Shared.CCVar;
using Content.Shared.DamageOverlay;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Rockhill;
using Robust.Client.Audio;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Audio;
using Robust.Shared.Configuration;
using Robust.Shared.Graphics;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Client.DamageOverlay;

/// <inheritdoc />
public sealed partial class DamageOverlaySystem : SharedDamageOverlaySystem
{
    [Dependency] private IOverlayManager _overlayManager = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private IResourceCache _resources = default!;
    [Dependency] private IUserInterfaceManager _ui = default!;

    [Dependency] private AudioSystem _audio = default!;
    [Dependency] private IConfigurationManager _config = default!;
    [Dependency] private IGameTiming _timing = default!;

    internal const string DeathSoundPath = "/Audio/Rockhill/death.ogg";
    private static readonly SoundPathSpecifier DeathSound = new(DeathSoundPath);

    private DamageOverlay _overlay = default!;
    private RockhillCriticalOverlay _critical = default!;
    private RockhillGameOverScreen _gameOver = default!;
    private EntityUid? _lastGameOverOwner;
    private bool _ownerWasDead;
    private TimeSpan? _deathStarted;
    private EntityUid? _deathAudio;
    internal bool RockhillGameOverIsShowing => _gameOver.Parent != null;
    internal bool RockhillGameOverUsesReducedFade => _gameOver.ReduceFade;
    private readonly RockhillImpactPresentation _impact = new();
    internal RockhillImpactPresentation RockhillImpact => _impact;

    /// <inheritdoc />
    public override void Initialize()
    {
        base.Initialize();

        _overlay = new DamageOverlay(_impact);
        _critical = new RockhillCriticalOverlay();
        _gameOver = new RockhillGameOverScreen(_resources);
        SubscribeNetworkEvent<RockhillImpactFeedbackEvent>(OnRockhillImpact);
        Subs.CVar(_config, CCVars.ReducedMotion, _ => _impact.StopShake());
    }

    [SubscribeLocalEvent]
    private void OnComponentShutdown(Entity<DamageOverlayComponent> entity, ref ComponentShutdown args)
    {
        if (_player.LocalEntity != entity)
            return;

        ResetSurrenderControl();
        _overlay.ResetForOwner();
        ResetGameOver();
        _lastGameOverOwner = null;
        _overlayManager.RemoveOverlay(_overlay);
        _overlayManager.RemoveOverlay(_critical);
    }

    [SubscribeLocalEvent]
    private void OnPlayerAttached(Entity<DamageOverlayComponent> ent, ref LocalPlayerAttachedEvent args)
    {
        ResetSurrenderControl();
        _overlay.ResetForOwner();
        _overlayManager.AddOverlay(_overlay);
        if (!_overlayManager.HasOverlay<RockhillCriticalOverlay>())
            _overlayManager.AddOverlay(_critical);
    }

    [SubscribeLocalEvent]
    private void OnPlayerDetached(LocalPlayerDetachedEvent args)
    {
        ResetSurrenderControl();
        _overlay.ResetForOwner();
        ResetGameOver();
        _lastGameOverOwner = null;
        _overlayManager.RemoveOverlay(_overlay);
        _overlayManager.RemoveOverlay(_critical);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (_player.LocalEntity is not { } owner || !HasComp<RockhillVitalityComponent>(owner) ||
            !HasComp<DamageOverlayComponent>(owner) || !TryComp<MobStateComponent>(owner, out var state))
        {
            ResetGameOver();
            _lastGameOverOwner = null;
            return;
        }

        var dead = state.CurrentState == MobState.Dead;
        if (owner != _lastGameOverOwner || !dead)
        {
            ResetGameOver();
        }
        else if (!_ownerWasDead)
        {
            _deathStarted = _timing.RealTime;
            // Client-only playback follows the owner's confirmed death, independently of drawing
            // or accessibility settings. Use the normal game audio bus/mute and a restrained mix.
            _deathAudio = _audio.PlayGlobal(DeathSound, Filter.Local(), false,
                AudioParams.Default.WithVolume(-5f))?.Entity;
        }

        _lastGameOverOwner = owner;
        _ownerWasDead = dead;
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);
        UpdateSurrenderControl();
        if (_deathStarted is not { } start)
            return;

        _gameOver.Elapsed = (_timing.RealTime - start).TotalSeconds;
        _gameOver.ReduceFade = _config.GetCVar(CCVars.ReducedMotion) || _config.GetCVar(CCVars.DisableFlashEffect);
        if (_gameOver.Elapsed >= RockhillGameOverScreen.EndAt(_gameOver.ReduceFade))
        {
            ResetGameOver();
            return;
        }

        if (_gameOver.Parent == null)
        {
            _ui.PopupRoot.AddChild(_gameOver);
            LayoutContainer.SetAnchorPreset(_gameOver, LayoutContainer.LayoutPreset.Wide);
        }
    }

    private void ResetGameOver()
    {
        _deathStarted = null;
        _deathAudio = _audio.Stop(_deathAudio);
        _gameOver.Orphan();
    }

    private void OnRockhillImpact(RockhillImpactFeedbackEvent ev)
    {
        if (_player.LocalEntity is not { } local || GetNetEntity(local) != ev.Target ||
            !HasComp<RockhillVitalityComponent>(local) || !HasComp<DamageOverlayComponent>(local) ||
            !TryComp<MobStateComponent>(local, out var state) || state.CurrentState == MobState.Dead)
            return;

        _impact.Begin(ev, _timing.CurTime, !_config.GetCVar(CCVars.ReducedMotion), _timing.RealTime);
    }

    internal Vector2 GetViewportShake(IEye eye)
    {
        if (_player.LocalEntity is not { } uid ||
            !TryComp<EyeComponent>(uid, out var playerEye) || !ReferenceEquals(playerEye.Eye, eye) ||
            !TryComp<MobStateComponent>(uid, out var state) || state.CurrentState == MobState.Dead)
            return Vector2.Zero;

        eye.GetViewMatrixNoOffset(out var view, Vector2.One);
        return _impact.ScreenShake(_timing.CurTime, _config.GetCVar(CCVars.ScreenShakeIntensity),
            _config.GetCVar(CCVars.ReducedMotion), view);
    }

    [SubscribeLocalEvent]
    private void OnMobDied(Entity<RockhillVitalityComponent> ent, ref MobStateChangedEvent args)
    {
        if (_player.LocalEntity == ent && args.Component.CurrentState == MobState.Dead)
            _impact.Clear();
    }

    protected override void EnsureOverlay(Entity<DamageOverlayComponent> entity)
    {
        base.EnsureOverlay(entity);

        if (_player.LocalEntity != entity)
            return;

        if (!_overlayManager.HasOverlay<DamageOverlay>())
            _overlayManager.AddOverlay(_overlay);
        if (!_overlayManager.HasOverlay<RockhillCriticalOverlay>())
            _overlayManager.AddOverlay(_critical);
    }
}
