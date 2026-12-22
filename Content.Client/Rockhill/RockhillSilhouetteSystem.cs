using Content.Client.Lobby;
using Content.Shared.Clothing;
using Content.Shared.Humanoid;
using Content.Shared.Rockhill;
using Robust.Client.GameObjects;
using Robust.Client.Player;
using Robust.Shared.Configuration;
using Robust.Shared.Player;
using Robust.Shared.Utility;

namespace Content.Client.Rockhill;

/// <summary>Only the owner and their local preview dolls receive contour variants.
/// Replace native RSI states in place so clothing order, skin tint and visibility survive.</summary>
public sealed partial class RockhillSilhouetteSystem : EntitySystem
{
    private static readonly ResPath Shapes = new("Rockhill/Mobs/Species/RedmoonHuman/silhouettes.rsi");
    private static readonly ResPath Parts = new("Rockhill/Mobs/Species/RedmoonHuman/parts.rsi");
    private static readonly ResPath Outfit = new("Rockhill/Clothing/Civilian/tunic-trousers.rsi");
    private const string Suit = "rockhill-civilian-outfit";
    private const string Original = "222";

    [Dependency] private SpriteSystem _sprites = default!;
    [Dependency] private IClientPreferencesManager _preferences = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IPlayerManager _players = default!;

    private EntityUid? _wearer;
    private string _contour = Original;
    private bool _activeOwner;

    public override void Initialize()
    {
        SubscribeLocalEvent<LocalPlayerAttachedEvent>(OnAttached);
        SubscribeLocalEvent<LocalPlayerDetachedEvent>(OnDetached);
        SubscribeLocalEvent<RockhillNativeClothingVisualsComponent, EquipmentVisualsUpdatedEvent>(OnEquipped);
        Subs.CVar(_cfg, RockhillGameplayCVars.MedievalMode, _ => RefreshOwner());
        _preferences.OnServerDataLoaded += RefreshOwner;
    }

    public override void Shutdown()
    {
        _preferences.OnServerDataLoaded -= RefreshOwner;
        base.Shutdown();
    }

    private void OnAttached(LocalPlayerAttachedEvent args)
    {
        _wearer = args.Entity;
        RefreshOwner();
    }

    private void OnDetached(LocalPlayerDetachedEvent args)
    {
        var uid = args.Entity;
        if (_wearer != uid)
            return;
        _wearer = null;
        if (_activeOwner)
            Apply(uid, Original, femaleNeutral: false);
        _contour = Original;
        _activeOwner = false;
    }

    private void RefreshOwner()
    {
        if (_wearer is not { } uid)
            return;

        var wasActive = _activeOwner;
        _activeOwner = false;
        _contour = Original;
        if (_cfg.GetCVar(RockhillGameplayCVars.MedievalMode) && HasComp<RockhillCharacterStatsComponent>(uid) && _preferences.Preferences is { } prefs &&
            TryComp<HumanoidProfileComponent>(uid, out var body) && body.Age >= RockhillPrivateProfile.Adult)
        {
            _activeOwner = true;
            _contour = _preferences.PrivateProfiles.Read(prefs.SelectedCharacterIndex, prefs.SelectedCharacter).Contour;
        }

        if (_activeOwner)
            Apply(uid, _contour);
        else if (wasActive)
            Apply(uid, Original, femaleNeutral: false);
    }

    private void OnEquipped(EntityUid uid, RockhillNativeClothingVisualsComponent clothing, EquipmentVisualsUpdatedEvent args)
    {
        if (args.RevealedLayers.Contains(Suit))
            Reapply(args.Equipee);
    }

    internal void Reapply(EntityUid uid)
    {
        if (_wearer != uid || _players.LocalEntity != uid)
            return;

        // The body may receive its first organ/profile state after LocalPlayerAttached.
        if (!_activeOwner)
            RefreshOwner();
        else
            Apply(uid, _contour);
    }

    internal void Apply(EntityUid uid, string contour, bool femaleNeutral = true)
    {
        if (!ValidContour(contour) || !TryComp<SpriteComponent>(uid, out var sprite) ||
            !_sprites.LayerMapTryGet((uid, sprite), HumanoidVisualLayers.Chest, out var torso, false))
            return;

        var state = _sprites.LayerGetRsiState((uid, sprite), torso).Name;
        var rsi = _sprites.LayerGetEffectiveRsi((uid, sprite), torso)?.Path;
        char sex;
        if (MatchesResource(rsi, Parts) && state is ("torso_m" or "torso_f"))
            sex = state[6];
        else if (MatchesResource(rsi, Shapes) &&
                 (ValidShapeState(state, "torso-m-") || ValidShapeState(state, "torso-f-")))
            sex = state![6];
        else
            return; // Do not replace another species or an unrelated torso state.

        // The default female side profile receives the corrected neutral silhouette,
        // while the male neutral uses the existing native sheet.
        var original = contour == Original && (sex != 'f' || !femaleNeutral);
        _sprites.LayerSetRsi((uid, sprite), torso, original ? Parts : Shapes,
            original ? $"torso_{sex}" : $"torso-{sex}-{contour}");

        if (!_sprites.LayerMapTryGet((uid, sprite), Suit, out var suit, false))
            return;

        var suitRsi = _sprites.LayerGetEffectiveRsi((uid, sprite), suit)?.Path;
        var suitState = _sprites.LayerGetRsiState((uid, sprite), suit).Name;
        if (!(MatchesResource(suitRsi, Outfit) &&
              suitState is (RockhillNativeClothingSystem.MaleState or RockhillNativeClothingSystem.FemaleState)) &&
            !(MatchesResource(suitRsi, Shapes) &&
              (ValidShapeState(suitState, "tunic-m-") || ValidShapeState(suitState, "tunic-f-"))))
            return;

        var native = sex == 'f' ? RockhillNativeClothingSystem.FemaleState : RockhillNativeClothingSystem.MaleState;
        _sprites.LayerSetRsi((uid, sprite), suit, original ? Outfit : Shapes,
            original ? native : $"tunic-{sex}-{contour}");
    }

    // RSIResource records the actual loader path; sprite specifiers use paths relative to
    // /Textures, and preload paths can include that root. Accept only the complete matching
    // resource ID in either representation, not matching filenames or state names alone.
    private static bool MatchesResource(ResPath? actual, ResPath relative)
    {
        if (actual is not { } path)
            return false;

        var rooted = SpriteSystem.TextureRoot / relative;
        var canonical = path.ToRelativePath();
        return canonical == relative.ToRelativePath() || canonical == rooted.ToRelativePath();
    }

    private static bool ValidContour(string? value) =>
        value is { Length: 3 } && value[0] is >= '1' and <= '3' &&
        value[1] is >= '1' and <= '3' && value[2] is >= '1' and <= '3';

    private static bool ValidShapeState(string? value, string prefix) =>
        value != null && value.StartsWith(prefix, StringComparison.Ordinal) && ValidContour(value[prefix.Length..]);
}
