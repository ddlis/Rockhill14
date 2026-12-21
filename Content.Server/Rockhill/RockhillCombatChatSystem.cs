using System.Collections.Generic;
using Content.Server.Chat.Managers;
using Content.Shared.Chat;
using Content.Shared.Damage;
using Content.Shared.Examine;
using Content.Shared.Eye.Blinding.Components;
using Content.Shared.IdentityManagement;
using Content.Shared.Rockhill;
using Robust.Shared.Player;
using Robust.Shared.Utility;

namespace Content.Server.Rockhill;

public sealed class RockhillCombatChatSystem : EntitySystem
{
    private const float CombatRange = 3f; // COMBAT_MESSAGE_RANGE in the pinned Redmoon source.
    private static readonly Color HitColor = Color.FromHex("#c1ada9");
    private static readonly Color CriticalColor = Color.FromHex("#ffadaa");
    private static readonly Color WoundColor = Color.FromHex("#ff666e");

    [Dependency] private IChatManager _chat = default!;
    [Dependency] private ExamineSystemShared _examine = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private RockhillVitalitySystem _vitality = default!;

    internal WoundSnapshot ReadWounds(EntityUid victim, RockhillVitalityComponent anatomy, RockhillHitZone aimed)
    {
        var resolved = _vitality.ResolveZone(victim, aimed);
        var showPrecise = aimed == RockhillHitZone.Stomach ||
                          aimed == RockhillHitZone.Skull && resolved == RockhillHitZone.Head;
        return ReadZone(anatomy, showPrecise ? aimed : resolved);
    }

    private static bool IsSkullBoneZone(RockhillHitZone zone) =>
        zone is RockhillHitZone.Head or RockhillHitZone.Skull || RockhillVitalityComponent.IsEye(zone);

    private static WoundSnapshot ReadZone(RockhillVitalityComponent anatomy, RockhillHitZone zone)
    {
        var bone = anatomy.BoneInjuries.GetValueOrDefault(IsSkullBoneZone(zone) ? RockhillHitZone.Head : zone);
        var arteryZone = zone == RockhillHitZone.Stomach ? RockhillHitZone.Chest : RockhillVitalityComponent.SkullToHead(zone);
        return new(zone, anatomy.LocalArterialBleeding.ContainsKey(arteryZone), bone.Fracture > 0f, bone.Dislocation > 0f,
            zone == RockhillHitZone.Stomach && anatomy.HasAbdominalRupture);
    }

    internal void ShowNewWound(EntityUid victim, EntityUid attacker, EntityUid weapon, RockhillVitalityComponent anatomy,
        WoundSnapshot before)
    {
        var after = ReadZone(anatomy, before.Zone);
        var artery = after.Artery && !before.Artery;
        var fracture = after.Fracture && !before.Fracture;
        var skullFracture = fracture && IsSkullBoneZone(after.Zone);
        var dislocation = after.Dislocation && !before.Dislocation;
        var abdomen = after.Abdomen && !before.Abdomen;
        if (!artery && !fracture && !dislocation && !abdomen)
            return;

        var injuries = new List<string>(3);
        if (artery)
            injuries.Add(Loc.GetString("rockhill-combat-wound-artery"));
        if (fracture && !skullFracture)
            injuries.Add(Loc.GetString("rockhill-combat-wound-fracture"));
        if (dislocation)
            injuries.Add(Loc.GetString("rockhill-combat-wound-dislocation"));
        if (abdomen)
            injuries.Add(Loc.GetString("rockhill-combat-wound-abdominal-rupture"));

        var coords = _transform.GetMapCoordinates(victim);
        if (coords.MapId == Robust.Shared.Map.MapId.Nullspace)
            return;

        var region = Loc.GetString(ZoneTerm(after.Zone));
        var headline = Loc.GetString("rockhill-combat-critical-headline");
        var consequence = injuries.Count == 0 ? null :
            Loc.GetString("rockhill-combat-critical-consequence", ("injuries", string.Join("; ", injuries)));
        // Choose the prose without consuming the authoritative combat RNG.
        var skullMessage = skullFracture ? Loc.GetString($"rockhill-combat-skull-fracture-{Random.Shared.Next(1, 5)}") : null;
        var action = Loc.GetString(ActionTerm(attacker, weapon, anatomy.ScopedBoneAttack));
        var attackerName = Identity.Name(attacker, EntityManager);
        var victimName = Identity.Name(victim, EntityManager);
        var nearby = Filter.Empty().AddInRange(coords, CombatRange + 0.001f, entMan: EntityManager);
        foreach (var player in nearby.Recipients)
        {
            if (player.AttachedEntity is not { } listener)
                continue;

            string hit;
            if (listener == victim)
            {
                // The recipient can feel the impact, but must not learn the identity of an unseen attacker.
                hit = CanSee(listener, attacker)
                    ? Loc.GetString("rockhill-combat-hit-self", ("attacker", attackerName), ("action", action),
                        ("zone", region))
                    : Loc.GetString("rockhill-combat-hit-self-unseen", ("zone", region));
            }
            else
            {
                if (!CanSee(listener, victim) || !CanSee(listener, attacker))
                    continue;
                hit = Loc.GetString("rockhill-combat-hit-observer", ("attacker", attackerName), ("action", action),
                    ("victim", victimName), ("zone", region));
            }

            // Does not go through speech/emotes, create a bubble, or record a replay-visible combat log.
            var report = FormatCritical(hit, headline, consequence, skullMessage);
            _chat.ChatMessageToOne(ChatChannel.Visual, report.ToString(), report.ToMarkup(),
                victim, false, player.Channel);
        }
    }

    private static FormattedMessage FormatCritical(string hit, string headline, string? consequence, string? skullMessage)
    {
        var message = new FormattedMessage();
        AddLine(hit, HitColor, "Default", 11);
        message.PushNewline();
        AddLine(headline, CriticalColor, "DefaultBold", 16);
        if (skullMessage != null)
        {
            message.PushNewline();
            AddLine(skullMessage, WoundColor, "DefaultBold", 14);
        }
        if (consequence != null)
        {
            message.PushNewline();
            AddLine(consequence, WoundColor, "DefaultBold", 14);
        }
        return message;

        void AddLine(string text, Color color, string font, int size)
        {
            // Only trusted formatting becomes markup; even a markup-shaped name is literal text.
            message.PushColor(color);
            message.PushTag(new MarkupNode("font", new MarkupParameter(font),
                new Dictionary<string, MarkupParameter> { ["size"] = new((long) size) }));
            message.AddText(text);
            message.Pop();
            message.Pop();
        }
    }

    internal bool CanSee(EntityUid listener, EntityUid subject) =>
        listener == subject ||
        (!RockhillConcealmentComponent.IsConcealed(EntityManager, subject) &&
         !(TryComp<BlindableComponent>(listener, out var eyes) && eyes.IsBlind) &&
         _examine.InRangeUnOccluded(listener, subject, _examine.GetExaminerRange(listener), entity => entity == listener || entity == subject) &&
         _examine.CanExamine(listener, subject));

    private string ActionTerm(EntityUid attacker, EntityUid weapon, RockhillBoneAttack? attack) =>
        HasComp<RockhillVolfBiteComponent>(attacker) ? "rockhill-combat-action-bite" : attack switch
        {
            RockhillBoneAttack.Bite => "rockhill-combat-action-bite",
            RockhillBoneAttack.Cut or RockhillBoneAttack.Chop => "rockhill-combat-action-cut",
            RockhillBoneAttack.Stab or RockhillBoneAttack.Pick => "rockhill-combat-action-stab",
            RockhillBoneAttack.Twist => "rockhill-combat-action-twist",
            RockhillBoneAttack.Punch when attacker == weapon => "rockhill-combat-action-punch",
            _ => "rockhill-combat-action-hit",
        };

    private static string ZoneTerm(RockhillHitZone zone) => zone switch
    {
        RockhillHitZone.Head => "rockhill-combat-zone-head",
        RockhillHitZone.Skull => "rockhill-combat-zone-skull",
        RockhillHitZone.LeftEye => "rockhill-combat-zone-left-eye",
        RockhillHitZone.Stomach => "rockhill-combat-zone-stomach",
        RockhillHitZone.RightEye => "rockhill-combat-zone-right-eye",
        RockhillHitZone.Jaw => "rockhill-combat-zone-jaw",
        RockhillHitZone.Neck => "rockhill-combat-zone-neck",
        RockhillHitZone.LeftArm => "rockhill-combat-zone-left-arm",
        RockhillHitZone.RightArm => "rockhill-combat-zone-right-arm",
        RockhillHitZone.LeftLeg => "rockhill-combat-zone-left-leg",
        RockhillHitZone.RightLeg => "rockhill-combat-zone-right-leg",
        _ => "rockhill-combat-zone-chest",
    };

    internal readonly record struct WoundSnapshot(RockhillHitZone Zone, bool Artery, bool Fracture, bool Dislocation, bool Abdomen);
}
