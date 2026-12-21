using Content.Client.UserInterface.Systems.Rockhill;
using Content.IntegrationTests.Tests.Interaction;
using Robust.Shared.Localization;
using Content.Shared.Alert;
using Content.Shared.Body.Components;
using Content.Shared.Body.Systems;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Rockhill;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillBleedingTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    private void Apply(EntityUid target, string type, int amount, RockhillHitZone? zone, bool ignoreResistances = true)
    {
        var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(target);
        anatomy.ScopedMeleeZone = zone;
        try
        {
            Server.System<DamageableSystem>().ChangeDamage(target,
                new DamageSpecifier { DamageDict = { [type] = FixedPoint2.New(amount) } },
                ignoreResistances: ignoreResistances, ignoreGlobalModifiers: true);
        }
        finally
        {
            anatomy.ScopedMeleeZone = null;
        }
    }

    [Test]
    public async Task WoundsAreNotBleedAndArmorMitigatesSmallCutBeforeAttribution()
    {
        await Server.WaitAssertion(() =>
        {
            var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
            var blood = SEntMan.GetComponent<BloodstreamComponent>(SPlayer);
            Apply(SPlayer, "Blunt", 24, RockhillHitZone.LeftArm);
            Assert.That(anatomy.GetWoundOpacity(RockhillHitZone.LeftArm), Is.GreaterThan(0));
            Assert.That(anatomy.IsBleedingAt(RockhillHitZone.LeftArm), Is.False);
            Assert.That(blood.BleedAmount, Is.Zero);

            Server.System<DamageableSystem>().SetDamageModifierSetId(SPlayer, "SlimePet");
            Apply(SPlayer, "Slash", 5, RockhillHitZone.RightArm, ignoreResistances: false);
            Assert.That(blood.BleedAmount, Is.EqualTo(0.2f).Within(0.01f), "5 slash x 0.8 post-armor damage remains a small 0.2 cut.");
            Assert.That(anatomy.GetWoundOpacity(RockhillHitZone.RightArm), Is.EqualTo(20));
            Assert.That(anatomy.IsBleedingAt(RockhillHitZone.RightArm), Is.True);
            Assert.That(anatomy.IsBleedingAt(RockhillHitZone.LeftArm), Is.False);
            Assert.That(anatomy.HasUnlocalizedBleeding, Is.False);
        });
        await RunTicks(8);
        await Client.WaitAssertion(() =>
        {
            var anatomy = CEntMan.GetComponent<RockhillVitalityComponent>(CPlayer);
            Assert.That(anatomy.IsBleedingAt(RockhillHitZone.RightArm), Is.True);
            Assert.That(anatomy.IsBleedingAt(RockhillHitZone.LeftArm), Is.False);
            Assert.That(anatomy.LocalBleeding, Is.Empty, "No raw rate ledger is sent to the client.");
        });
    }

    [Test]
    public async Task ArteryRuptureReportReplicatesOnlyTheActualZones()
    {
        await Server.WaitAssertion(() =>
        {
            var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
            var bloodstream = Server.System<BloodstreamSystem>();
            Apply(SPlayer, "Slash", 5, RockhillHitZone.LeftArm);
            Apply(SPlayer, "Slash", 5, RockhillHitZone.RightArm);
            foreach (var zone in new[] { RockhillHitZone.RightArm, RockhillHitZone.RightLeg })
            {
                anatomy.ScopedMeleeZone = zone;
                try
                {
                    Assert.That(bloodstream.TryModifyBleedAmount(SPlayer, 0f, arterialChange: 20f), Is.True);
                }
                finally
                {
                    anatomy.ScopedMeleeZone = null;
                }
            }
            Assert.That(anatomy.HasArterialBleedingAt(RockhillHitZone.RightArm), Is.True);
            Assert.That(anatomy.HasArterialBleedingAt(RockhillHitZone.RightLeg), Is.True);
            Assert.That(anatomy.HasArterialBleedingAt(RockhillHitZone.LeftArm), Is.False);
        });
        await RunTicks(8);
        await Client.WaitAssertion(() =>
        {
            var anatomy = CEntMan.GetComponent<RockhillVitalityComponent>(CPlayer);
            var rupture = Loc.GetString("rockhill-self-artery-rupture");
            var ordinary = Loc.GetString("rockhill-self-bleeding");
            Assert.That(anatomy.LocalArterialBleeding, Is.Empty, "No raw artery ledger is sent to clients.");
            foreach (var zone in new[] { RockhillHitZone.RightArm, RockhillHitZone.RightLeg })
            {
                var report = RockhillRail.BuildSelfInjuryReport(anatomy, zone);
                Assert.That(report.ToString(), Does.Contain(rupture).And.Contain(ordinary));
                Assert.That(report.ToMarkup(), Does.Contain($"[bold]{rupture}[/bold]"));
            }
            var ordinaryReport = RockhillRail.BuildSelfInjuryReport(anatomy, RockhillHitZone.LeftArm).ToString();
            Assert.That(ordinaryReport, Does.Contain(ordinary).And.Not.Contain(rupture));
            var full = RockhillRail.BuildSelfInjuryReport(anatomy).ToString();
            Assert.That(full.Split(rupture).Length, Is.EqualTo(3));
        });
        await Server.WaitAssertion(() =>
        {
            var bloodstream = Server.System<BloodstreamSystem>();
            Assert.That(bloodstream.TryModifyBleedAmount(SPlayer, 0f, arterialChange: -40f), Is.True);
        });
        await RunTicks(8);
        await Client.WaitAssertion(() =>
        {
            var anatomy = CEntMan.GetComponent<RockhillVitalityComponent>(CPlayer);
            Assert.That(anatomy.ArterialBleedingZones, Is.Zero);
        });
    }

    [Test]
    public async Task MultipleBleedsHealingOneAndUnlocalizedNativeBloodlossRemainDistinct()
    {
        await Server.WaitAssertion(() =>
        {
            var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
            var bloodstream = Server.System<BloodstreamSystem>();
            var blood = SEntMan.GetComponent<BloodstreamComponent>(SPlayer);
            Apply(SPlayer, "Slash", 12, RockhillHitZone.LeftArm);
            Apply(SPlayer, "Piercing", 10, RockhillHitZone.RightLeg);
            Assert.That(anatomy.IsBleedingAt(RockhillHitZone.LeftArm), Is.True);
            Assert.That(anatomy.IsBleedingAt(RockhillHitZone.RightLeg), Is.True);

            var total = blood.BleedAmount;
            bloodstream.TryBleedOut(SPlayer, 10);
            Assert.That(blood.BleedAmount, Is.EqualTo(total));
            Assert.That(anatomy.HasUnlocalizedBleeding, Is.False);
            bloodstream.TryModifyBleedAmount(SPlayer, 1f);
            Assert.That(anatomy.HasUnlocalizedBleeding, Is.True);
            Assert.That(anatomy.IsBleedingAt(RockhillHitZone.Chest), Is.False);

            Apply(SPlayer, "Slash", -12, null);
            Assert.That(anatomy.IsBleedingAt(RockhillHitZone.LeftArm), Is.False);
            Assert.That(anatomy.IsBleedingAt(RockhillHitZone.RightLeg), Is.True);
            Assert.That(anatomy.HasUnlocalizedBleeding, Is.True);
            Assert.That(blood.BleedAmount, Is.EqualTo(1.4f).Within(0.01f));

            bloodstream.TryModifyBleedAmount(SPlayer, -blood.BleedAmount);
            Assert.That(anatomy.BleedingZones, Is.Zero);
            Assert.That(anatomy.HasUnlocalizedBleeding, Is.False);
            Assert.That(anatomy.GetWoundOpacity(RockhillHitZone.RightLeg), Is.GreaterThan(0),
                "Hemostasis does not remove remaining tissue damage.");
        });
    }

    [Test]
    public async Task NewOpenSiteIsVisibleWithoutIncreasingNativeRatePastCap()
    {
        await Server.WaitAssertion(() =>
        {
            var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
            var blood = SEntMan.GetComponent<BloodstreamComponent>(SPlayer);
            Apply(SPlayer, "Slash", 44, RockhillHitZone.LeftArm);
            Server.System<BloodstreamSystem>().TryModifyBleedAmount(SPlayer, 9f);
            var cap = blood.BleedAmount;
            Assert.That(cap, Is.EqualTo(10f));
            Apply(SPlayer, "Piercing", 25, RockhillHitZone.RightLeg);
            Assert.That(blood.BleedAmount, Is.EqualTo(cap));
            Assert.That(anatomy.IsBleedingAt(RockhillHitZone.LeftArm), Is.True);
            Assert.That(anatomy.IsBleedingAt(RockhillHitZone.RightLeg), Is.True);
            Assert.That(anatomy.HasUnlocalizedBleeding, Is.True);
        });
    }

    [Test]
    public async Task RealGauzeStopsNativeBleedingAndLeavesTheWoundTint()
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        await PlaceInHands("Gauze1");
        await Server.WaitAssertion(() =>
        {
            var target = STarget!.Value;
            Apply(target, "Slash", 26, RockhillHitZone.RightArm);
            Assert.That(Server.System<AlertsSystem>().IsShowingAlert(target, "Bleed"), Is.True);
            Assert.That(SEntMan.GetComponent<RockhillVitalityComponent>(target).IsBleedingAt(RockhillHitZone.RightArm), Is.True);
        });
        await Interact();
        await RunSeconds(3);
        await Server.WaitAssertion(() =>
        {
            var target = STarget!.Value;
            var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(target);
            Assert.That(SEntMan.GetComponent<BloodstreamComponent>(target).BleedAmount, Is.Zero);
            Assert.That(Server.System<AlertsSystem>().IsShowingAlert(target, "Bleed"), Is.False);
            Assert.That(anatomy.IsBleedingAt(RockhillHitZone.RightArm), Is.False);
            Assert.That(anatomy.GetWoundOpacity(RockhillHitZone.RightArm), Is.GreaterThan(0));
        });
    }
}
