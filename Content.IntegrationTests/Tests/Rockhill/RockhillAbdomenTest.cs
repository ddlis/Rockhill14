using System;
using System.Linq;
using Content.Client.UserInterface.Systems.Rockhill;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.Rockhill;
using Content.Shared.Body;
using Content.Shared.Body.Components;
using Content.Shared.Body.Systems;
using Content.Shared.Chemistry.Components;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Rockhill;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Random;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillAbdomenTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [Test]
    public void PreciseAimAndNativeSingleCriticalArbitration()
    {
        Assert.That(RockhillRail.BodyTargetFor("abdomen"), Is.EqualTo(RockhillHitZone.Stomach));
        Assert.That((int) RockhillHitZone.RightEye, Is.EqualTo(9));
        Assert.That((int) RockhillHitZone.Stomach, Is.EqualTo(10));
        Assert.That(RockhillVitalitySystem.SelectAbdominalCritical(.25f, 20f, .09f, true, true, true),
            Is.EqualTo(RockhillVitalitySystem.AbdominalCritical.Rupture));
        Assert.That(RockhillVitalitySystem.SelectAbdominalCritical(.25f, 20f, .09f, true, true, false),
            Is.EqualTo(RockhillVitalitySystem.AbdominalCritical.Artery));
        Assert.That(RockhillVitalitySystem.SelectAbdominalCritical(.25f, 20f, .09f, false, true, true),
            Is.EqualTo(RockhillVitalitySystem.AbdominalCritical.Artery));
        Assert.That(RockhillVitalitySystem.SelectAbdominalCritical(.25f, 20f, .11f, true, true, true),
            Is.EqualTo(RockhillVitalitySystem.AbdominalCritical.None));
    }

    [Test]
    public async Task CommittedNativeSharpHitRequiresStomachAndRollsOnlyOneCritical()
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        await PlaceInHands("KitchenKnife");
        await SetCombatMode(true);
        await Server.WaitAssertion(() =>
        {
            var playerBody = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
            var playerStats = SEntMan.GetComponent<RockhillCharacterStatsComponent>(SPlayer);
            Assert.That(SMelee.TryGetWeapon(SPlayer, out var weapon, out var melee), Is.True);
            var previous = melee!.Damage;
            try
            {
                playerBody.Aim = RockhillHitZone.Chest;
                melee.Damage = new DamageSpecifier { DamageDict = { ["Slash"] = 75 } };
                melee.NextAttack = TimeSpan.Zero;
                Assert.That(SMelee.AttemptLightAttack(SPlayer, weapon, melee, STarget!.Value), Is.True);
                Assert.That(SEntMan.GetComponent<RockhillVitalityComponent>(STarget.Value).HasAbdominalRupture, Is.False);

                playerBody.Aim = RockhillHitZone.Stomach;
                var model = SEntMan.GetCoordinates(TargetCoords);
                var hammerTarget = SEntMan.SpawnEntity("MobHuman", model);
                melee.Damage = new DamageSpecifier { DamageDict = { ["Blunt"] = 120 } };
                melee.NextAttack = TimeSpan.Zero;
                playerStats.Stamina = playerStats.MaxStamina;
                Assert.That(SMelee.AttemptLightAttack(SPlayer, weapon, melee, hammerTarget), Is.True);
                var hammered = SEntMan.GetComponent<RockhillVitalityComponent>(hammerTarget);
                Assert.That(hammered.HasAbdominalRupture || hammered.HasFracture(RockhillHitZone.Chest), Is.False);
                SEntMan.DeleteEntity(hammerTarget);

                var found = false;
                melee.Damage = new DamageSpecifier { DamageDict = { ["Slash"] = 75 } };
                for (var seed = 0; seed < 40 && !found; seed++)
                {
                    var target = SEntMan.SpawnEntity("MobHuman", model);
                    Server.ResolveDependency<IRobustRandom>().SetSeed(seed);
                    playerStats.Stamina = playerStats.MaxStamina;
                    melee.NextAttack = TimeSpan.Zero;
                    Assert.That(SMelee.AttemptLightAttack(SPlayer, weapon, melee, target), Is.True);
                    var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(target);
                    found = anatomy.HasAbdominalRupture;
                    if (found)
                    {
                        Assert.That(anatomy.LocalArterialBleeding.ContainsKey(RockhillHitZone.Chest), Is.False);
                        Assert.That(anatomy.AbdominalBleedRate, Is.EqualTo(20f));
                        Assert.That(SEntMan.GetComponent<MobStateComponent>(target).CurrentState, Is.EqualTo(MobState.Alive));
                    }
                    SEntMan.DeleteEntity(target);
                }
                Assert.That(found, Is.True, "An eligible committed melee hit produced the separately rolled rupture.");
            }
            finally
            {
                melee.Damage = previous;
            }
        });
    }

    [Test]
    public async Task RuptureIsLocalizedNonStackingAndDropsOnlyStomachAndLiver()
    {
        await Server.WaitAssertion(() =>
        {
            var vitality = Server.System<RockhillVitalitySystem>();
            var body = Server.System<BodySystem>();
            var blood = Server.System<BloodstreamSystem>();
            var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
            var bloodstream = SEntMan.GetComponent<BloodstreamComponent>(SPlayer);
            var before = body.EnumerateOrgans<OrganComponent>(SPlayer).ToArray();
            Assert.That(before.Count(o => o.Comp1.Category == "Stomach" || o.Comp1.Category == "Liver"), Is.EqualTo(2));

            Assert.That(vitality.ResolveZone(SPlayer, RockhillHitZone.Stomach), Is.EqualTo(RockhillHitZone.Chest));
            var damage = new DamageSpecifier { DamageDict = { ["Slash"] = 12 } };
            anatomy.ScopedMeleeZone = RockhillHitZone.Chest;
            vitality.ApplyCommittedAbdominalInjury(SPlayer, SPlayer, anatomy, damage);
            Assert.That(anatomy.HasAbdominalRupture, Is.False);
            anatomy.ScopedMeleeZone = RockhillHitZone.Stomach;
            try
            {
                Server.System<DamageableSystem>().ChangeDamage(SPlayer, damage, ignoreResistances: true, ignoreGlobalModifiers: true);
            }
            finally
            {
                anatomy.ScopedMeleeZone = null;
            }
            Assert.That(anatomy.LocalDamage.ContainsKey(RockhillHitZone.Chest), Is.True);
            Assert.That(anatomy.LocalDamage.ContainsKey(RockhillHitZone.Stomach), Is.False);
            Assert.That(vitality.TryOpenAbdominalRupture(SPlayer, anatomy, "Slash"), Is.True);
            Assert.That(vitality.TryOpenAbdominalRupture(SPlayer, anatomy, "Slash"), Is.False);
            Assert.That(anatomy.AbdominalBleedRate, Is.EqualTo(20f));
            Assert.That(anatomy.AbdominalWoundTreatmentRemaining, Is.EqualTo(100f));
            Assert.That(bloodstream.ArterialBleedAmount, Is.Zero);
            Assert.That(anatomy.IsBleedingAt(RockhillHitZone.Stomach), Is.True);
            Assert.That(anatomy.HasFracture(RockhillHitZone.Chest), Is.False);
            Assert.That(SEntMan.GetComponent<MobStateComponent>(SPlayer).CurrentState, Is.EqualTo(MobState.Alive));
            var expected = before.Where(o => o.Comp1.Category != "Stomach" && o.Comp1.Category != "Liver").Select(o => o.Owner);
            Assert.That(body.EnumerateOrgans<OrganComponent>(SPlayer).Select(o => o.Owner), Is.EquivalentTo(expected));

            blood.TryModifyBleedAmount(SPlayer, -bloodstream.BleedAmount);
            Assert.That(bloodstream.BleedAmount, Is.Zero);
            Assert.That(anatomy.AbdominalBleedRate, Is.EqualTo(20f), "Ordinary bleeding treatment is not surgical closure.");
            var beforeVolume = blood.GetRockhillBloodFraction(SPlayer);
            blood.TickBleed((SPlayer, bloodstream));
            Assert.That(anatomy.AbdominalBleedRate, Is.EqualTo(19.98f).Within(0.0001f));
            Assert.That(beforeVolume - blood.GetRockhillBloodFraction(SPlayer), Is.EqualTo(20f / 560f).Within(0.002f));
        });
        await RunTicks(5);
        await Client.WaitAssertion(() =>
        {
            var anatomy = CEntMan.GetComponent<RockhillVitalityComponent>(CPlayer);
            var text = Loc.GetString("rockhill-self-abdominal-rupture");
            Assert.That(RockhillRail.BuildSelfInjuryReport(anatomy, RockhillHitZone.Stomach).ToString(), Does.Contain(text));
            Assert.That(RockhillRail.BuildSelfInjuryReport(anatomy, RockhillHitZone.Chest).ToString(), Does.Not.Contain(text));
        });
        await Server.WaitAssertion(() =>
            Assert.That(Server.System<BloodstreamSystem>().TryAddToBloodstream(SPlayer, new Solution("Bicaridine", 12)), Is.True));
        await RunSeconds(20);
        await RunTicks(5);
        await Client.WaitAssertion(() =>
        {
            var anatomy = CEntMan.GetComponent<RockhillVitalityComponent>(CPlayer);
            Assert.That(anatomy.HasAbdominalRupture, Is.False);
            Assert.That(anatomy.IsBleedingAt(RockhillHitZone.Stomach), Is.False);
        });
    }
}
