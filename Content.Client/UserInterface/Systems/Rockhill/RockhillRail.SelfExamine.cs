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

        if (selected == null)
            BodyWounds.BeginSelfExam(anatomy);

        var report = BuildSelfInjuryReport(anatomy, selected);
        UserInterfaceManager.GetUIController<ChatUIController>().ProcessChatMessage(
            new ChatMessage(ChatChannel.Visual, report.ToString(), report.ToMarkup(), NetEntity.Invalid, null),
            speechBubble: false);
    }

    internal static FormattedMessage BuildSelfInjuryReport(RockhillVitalityComponent anatomy, RockhillHitZone? selected = null)
    {
        if (selected is { } aim)
            selected = RockhillVitalityComponent.HandToArm(RockhillVitalityComponent.FootToLeg(
                RockhillVitalityComponent.SkullToHead(aim)));

        var report = new FormattedMessage();
        report.AddText(selected is { } region
            ? Loc.GetString("rockhill-self-selected-zone", ("zone", Loc.GetString(InjuryZoneName(region))))
            : Loc.GetString("rockhill-self-injuries"));
        var hasInjury = false;
        foreach (var zone in Enum.GetValues<RockhillHitZone>())
        {
            if (selected is { } selection && selection != zone)
                continue;
            var (brute, burn) = anatomy.GetExaminationInjury(zone);
            var findings = new List<InjuryFinding>();
            var arterial = anatomy.HasArterialBleedingAt(zone);
            if (brute != RockhillWoundSeverity.None)
                findings.Add(StyledInjury("brute", brute));
            if (burn != RockhillWoundSeverity.None)
                findings.Add(StyledInjury("burn", burn));
            if (anatomy.HasFracture(zone))
            {
                var fracture = zone switch
                {
                    RockhillHitZone.Head => "rockhill-self-skullcrack",
                    RockhillHitZone.Chest => "rockhill-self-rib-fracture",
                    _ => "rockhill-self-fracture",
                };
                findings.Add(new(Loc.GetString(fracture), Color.FromHex("#ff7971"), Bold: zone == RockhillHitZone.Head));
            }
            if (anatomy.HasDislocation(zone))
                findings.Add(new(Loc.GetString("rockhill-self-dislocation"), Color.FromHex("#ffc36b")));
            if (anatomy.IsBleedingAt(zone))
                findings.Add(new(Loc.GetString("rockhill-self-bleeding"), Color.FromHex("#ff929c")));
            var abdomen = zone == RockhillHitZone.Stomach && anatomy.HasAbdominalRupture;
            if (findings.Count == 0 && !arterial && !abdomen)
                continue;

            hasInjury = true;
            var name = InjuryZoneName(zone);
            report.PushNewline();
            report.AddText(Loc.GetString(name) + ": ");
            for (var i = 0; i < findings.Count; i++)
            {
                if (i > 0)
                    report.AddText(", ");
                report.PushColor(findings[i].Color);
                var finding = findings[i];
                if (finding.Size is { } size)
                    report.AddMarkupOrThrow($"[font size={size}]{FormattedMessage.EscapeText(finding.Text)}[/font]");
                else if (finding.Bold)
                    report.AddMarkupOrThrow($"[bold]{FormattedMessage.EscapeText(finding.Text)}[/bold]");
                else
                    report.AddText(finding.Text);
                report.Pop();
            }
            if (arterial || abdomen)
            {
                if (findings.Count > 0)
                    report.AddText(", ");
                report.PushColor(Color.FromHex("#ff7770"));
                report.AddMarkupOrThrow($"[bold]{FormattedMessage.EscapeText(Loc.GetString(arterial ? "rockhill-self-artery-rupture" : "rockhill-self-abdominal-rupture"))}[/bold]");
                report.Pop();
            }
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
            report.PushColor(Color.FromHex("#a7d783"));
            report.AddText(Loc.GetString(selected == null ? "rockhill-self-no-injury" : "rockhill-self-selected-no-injury"));
            report.Pop();
        }
        return report;
    }

    private readonly record struct InjuryFinding(string Text, Color Color, int? Size = null, bool Bold = false);

    private static InjuryFinding StyledInjury(string kind, RockhillWoundSeverity severity)
    {
        var (color, size) = severity switch
        {
            RockhillWoundSeverity.Minor => ("#f3d66c", 11),
            RockhillWoundSeverity.Moderate => ("#ff7770", 14),
            RockhillWoundSeverity.Severe => (kind == "brute" ? "#b884e7" : "#d4a2ff", 19),
            _ => throw new ArgumentOutOfRangeException(nameof(severity)),
        };
        return new(Loc.GetString($"rockhill-self-{kind}-{severity.ToString().ToLowerInvariant()}"), Color.FromHex(color), size);
    }

    private static string InjuryZoneName(RockhillHitZone zone) => zone switch
    {
        RockhillHitZone.LeftArm => "rockhill-rail-zone-left-arm",
        RockhillHitZone.RightArm => "rockhill-rail-zone-right-arm",
        RockhillHitZone.LeftLeg => "rockhill-rail-zone-left-leg",
        RockhillHitZone.RightLeg => "rockhill-rail-zone-right-leg",
        RockhillHitZone.LeftEye => "rockhill-rail-zone-left-eye",
        RockhillHitZone.RightEye => "rockhill-rail-zone-right-eye",
        RockhillHitZone.Stomach => "rockhill-rail-zone-abdomen",
        RockhillHitZone.Jaw => "rockhill-self-zone-jaw",
        _ => $"rockhill-rail-zone-{zone.ToString().ToLowerInvariant()}",
    };
}
