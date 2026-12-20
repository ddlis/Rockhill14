using Content.Client.UserInterface.Systems.Chat;
using Content.Shared.Chat;
using Content.Shared.Rockhill;
using Robust.Client.UserInterface;
using Robust.Shared.Utility;

namespace Content.Client.UserInterface.Systems.Rockhill;

public sealed partial class RockhillRail
{
    internal void InspectOwnWounds(RockhillHitZone? selected = null)
    {
        if (_players.LocalEntity is not {} owner ||
            !_entities.TryGetComponent<RockhillVitalityComponent>(owner, out var anatomy))
            return;

        var report = BuildSelfInjuryReport(anatomy, selected);
        UserInterfaceManager.GetUIController<ChatUIController>().ProcessChatMessage(
            new ChatMessage(ChatChannel.Visual, report.ToString(), report.ToMarkup(), NetEntity.Invalid, null),
            speechBubble: false);
    }

    internal static FormattedMessage BuildSelfInjuryReport(RockhillVitalityComponent anatomy, RockhillHitZone? selected = null)
    {
        var report = new FormattedMessage();
        report.AddText(selected is { } region
            ? Loc.GetString("rockhill-self-selected-zone", ("zone", Loc.GetString(InjuryZoneName(region))))
            : Loc.GetString("rockhill-self-injuries"));
        var hasInjury = false;
        foreach (var zone in Enum.GetValues<RockhillHitZone>())
        {
            if (selected is { } selection && selection != zone)
                continue;
            var wound = anatomy.GetWoundVisual(zone);
            var findings = new List<string>();
            if (wound.Kind != RockhillWoundKind.None && wound.Severity != RockhillWoundSeverity.None)
                findings.Add(Loc.GetString("rockhill-self-wound",
                    ("kind", Loc.GetString($"rockhill-self-kind-{wound.Kind.ToString().ToLowerInvariant()}")),
                    ("severity", Loc.GetString($"rockhill-self-severity-{wound.Severity.ToString().ToLowerInvariant()}"))));
            if (anatomy.HasFracture(zone))
                findings.Add(Loc.GetString("rockhill-self-fracture"));
            if (anatomy.HasDislocation(zone))
                findings.Add(Loc.GetString("rockhill-self-dislocation"));
            if (anatomy.IsBleedingAt(zone))
                findings.Add(Loc.GetString("rockhill-self-bleeding"));
            if (findings.Count == 0)
                continue;

            hasInjury = true;
            var name = InjuryZoneName(zone);
            report.PushNewline();
            report.AddText(Loc.GetString("rockhill-self-zone-line", ("zone", Loc.GetString(name)),
                ("findings", string.Join(", ", findings))));
        }
        if (selected == null && anatomy.HasUnlocalizedBleeding)
        {
            hasInjury = true;
            report.PushNewline();
            report.AddText(Loc.GetString("rockhill-self-unlocalized"));
        }
        if (!hasInjury)
        {
            report.PushNewline();
            report.AddText(Loc.GetString(selected == null ? "rockhill-self-no-injury" : "rockhill-self-selected-no-injury"));
        }
        return report;
    }

    private static string InjuryZoneName(RockhillHitZone zone) => zone switch
    {
        RockhillHitZone.LeftArm => "rockhill-rail-zone-left-arm",
        RockhillHitZone.RightArm => "rockhill-rail-zone-right-arm",
        RockhillHitZone.LeftLeg => "rockhill-rail-zone-left-leg",
        RockhillHitZone.RightLeg => "rockhill-rail-zone-right-leg",
        RockhillHitZone.LeftEye => "rockhill-rail-zone-left-eye",
        RockhillHitZone.RightEye => "rockhill-rail-zone-right-eye",
        RockhillHitZone.Jaw => "rockhill-self-zone-jaw",
        _ => $"rockhill-rail-zone-{zone.ToString().ToLowerInvariant()}",
    };
}
