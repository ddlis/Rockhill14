using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.NPC;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks.Operators.Combat.Melee;
using Content.Server.NPC.Systems;
using Content.Server.Rockhill;
using Content.Shared.ActionBlocker;
using Content.Shared.Body.Components;
using Content.Shared.Body.Systems;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Movement.Components;
using Content.Shared.NPC;
using Content.Shared.Rockhill;
using Content.Shared.Weapons.Melee;
using Robust.Shared.Audio.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillVolfTest : InteractionTest
{
    private const string Wolf = "MobRockhillVolf";
    private const string Blocking = "RockhillVolfBlockTest";
    private const string Padding = "RockhillVolfPaddingTest";

    protected override string PlayerPrototype => "MobHuman";

    [TestPrototypes]
    private const string Prototypes = """
- type: damageModifierSet
  id: RockhillVolfBlockTest
  coefficients:
    Slash: 0
- type: damageModifierSet
  id: RockhillVolfPaddingTest
  coefficients:
    Slash: 0.5
""";

    [Test]
    public async Task ForestWolfUsesItsTrueNativeNpcMeleeCombatTick()
    {
        await SpawnTarget(Wolf);
        var attacker = STarget!.Value;
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<RockhillVolfBiteComponent>(attacker), Is.True);
            Server.System<NPCSystem>().WakeNPC(attacker);
            Assert.That(SEntMan.HasComponent<ActiveNPCComponent>(attacker), Is.True);
            var combat = SEntMan.EnsureComponent<NPCMeleeCombatComponent>(attacker);
            combat.Target = SPlayer;
            combat.MissChance = 0f;
        });

        await RunTicks(6);
        await Server.WaitAssertion(() =>
        {
            var vitality = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
            var zones = vitality.LocalDamage.Where(kv => kv.Value.GetTotal().Float() > 0).ToArray();
            Assert.That(zones, Has.Length.EqualTo(1));
            var cut = zones[0].Value.DamageDict["Slash"].Float();
            Assert.That(cut, Is.InRange(15f, 20f));
            Assert.That(zones[0].Value.GetTotal().Float(), Is.EqualTo(cut));
            Assert.That(vitality.GetWoundVisual(zones[0].Key).Kind, Is.EqualTo(RockhillWoundKind.Cut));
            Assert.That(vitality.IsBleedingAt(zones[0].Key), Is.True);
            Assert.That(vitality.ScopedMeleeZone, Is.Null);
            var audio = SEntMan.EntityQueryEnumerator<AudioComponent>();
            var foundBite = false;
            while (audio.MoveNext(out var sound))
            {
                var fileName = sound.FileName;
                foundBite |= fileName.Contains("/Audio/Rockhill/volf-bite-");
            }
            Assert.That(foundBite, Is.True, "The real bite must publish a Rockhill audio entity.");
        });
    }

    [Test]
    public async Task SeededWolfBitesVaryAndLocalizedSeriousBleedRespectsArmor()
    {
        await AddAtmosphere();
        await Server.WaitAssertion(() =>
        {
            var coords = SEntMan.GetCoordinates(TargetCoords);
            var random = Server.ResolveDependency<IRobustRandom>();
            var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
            var blood = SEntMan.GetComponent<BloodstreamComponent>(SPlayer);
            var ai = Server.System<NPCSystem>();
            var damage = Server.System<DamageableSystem>();
            var bleed = Server.System<BloodstreamSystem>();
            var melee = Server.System<SharedMeleeWeaponSystem>();
            var zoneSet = new HashSet<RockhillHitZone>();
            var rolls = new HashSet<float>();
            var foundSevere = false;
            var currentTime = Server.ResolveDependency<IGameTiming>().CurTime;

            void Strike(int seed)
            {
                var attacker = SEntMan.SpawnEntity(Wolf, coords);
                ai.WakeNPC(attacker);
                var blackboard = new NPCBlackboard();
                blackboard.SetValue(NPCBlackboard.Owner, attacker);
                blackboard.SetValue("TestVictim", SPlayer);
                var op = new MeleeAttackOperator { TargetKey = "TestVictim" };
                op.Initialize(SEntMan.EntitySysManager.DependencyCollection);
                random.SetSeed(seed);
                Assert.That(op.Update(blackboard, 0), Is.EqualTo(HTNOperatorStatus.Finished));
                Assert.That(melee.TryGetWeapon(attacker, out _, out var weapon), Is.True);
                Assert.That(weapon!.NextAttack, Is.GreaterThan(currentTime), $"The wolf attempted a real bite; seed {seed}.");
                SEntMan.DeleteEntity(attacker);
            }

            // A recycled test map may already have applied environmental damage.
            // Start clean and inspect the actual bite's Slash, not unrelated wounds.
            damage.ClearAllDamage(SPlayer);
            bleed.TryModifyBleedAmount(SPlayer, -blood.BleedAmount);
            for (var seed = 0; seed < 180; seed++)
            {
                Strike(seed);
                var site = anatomy.LocalDamage.Single(kv => kv.Value.DamageDict.GetValueOrDefault("Slash").Float() > 0);
                var amount = site.Value.DamageDict["Slash"].Float();
                Assert.That(amount, Is.InRange(15f, 20f));
                Assert.That(anatomy.IsBleedingAt(site.Key), Is.True);
                Assert.That(anatomy.HasUnlocalizedBleeding, Is.False);
                Assert.That(blood.BleedAmount - blood.ArterialBleedAmount, Is.InRange(0.39f, 1.01f));
                Assert.That(blood.ArterialBleedAmount, Is.EqualTo(0f).Or.EqualTo(20f).Or.EqualTo(50f));
                rolls.Add(amount);
                zoneSet.Add(site.Key);
                if (!foundSevere && blood.ArterialBleedAmount > 0f)
                {
                    var audio = SEntMan.EntityQueryEnumerator<AudioComponent, TransformComponent>();
                    var foundCritSound = false;
                    while (audio.MoveNext(out var sound, out var transform))
                    {
                        var fileName = sound.FileName;
                        if (transform.ParentUid == SPlayer && fileName.EndsWith("/Audio/Rockhill/crit.ogg"))
                            foundCritSound = true;
                    }
                    Assert.That(foundCritSound, Is.True, "A fresh artery wound plays the critical cue spatially at the victim.");
                    foundSevere = true;
                }
                damage.ClearAllDamage(SPlayer);
                bleed.TryModifyBleedAmount(SPlayer, -blood.BleedAmount);
                if (foundSevere && rolls.Contains(15f) && rolls.Contains(20f) && zoneSet.Contains(RockhillHitZone.Neck))
                    break;
            }

            Assert.That(foundSevere, Is.True);
            Assert.That(zoneSet, Does.Contain(RockhillHitZone.Neck));
            Assert.That(zoneSet.Count, Is.GreaterThan(2));
            Assert.That(rolls, Does.Contain(15f).And.Contain(20f));

            damage.SetDamageModifierSetId(SPlayer, Padding);
            Strike(1);
            Assert.That(anatomy.LocalDamage.Sum(kv => kv.Value.GetTotal().Float()), Is.InRange(7.5f, 10f));
            damage.ClearAllDamage(SPlayer);
            bleed.TryModifyBleedAmount(SPlayer, -blood.BleedAmount);

            damage.SetDamageModifierSetId(SPlayer, Blocking);
            Strike(1);
            Assert.That(anatomy.LocalDamage.Sum(kv => kv.Value.GetTotal().Float()), Is.Zero);
            Assert.That(blood.BleedAmount, Is.Zero);
            Assert.That(anatomy.BleedingZones, Is.Zero);
            Assert.That(anatomy.ScopedMeleeZone, Is.Null);
        });
    }

    [Test]
    public async Task FirstNativeVolfBiteSlowsBothWalkAndSprintWithoutStunning()
    {
        await AddAtmosphere();
        await SpawnTarget(Wolf);
        var attacker = STarget!.Value;
        var baselineSprint = 0f;
        await Server.WaitAssertion(() =>
        {
            var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
            var mover = SEntMan.GetComponent<MovementSpeedModifierComponent>(SPlayer);
            var sprint = SEntMan.GetComponent<RockhillSprintComponent>(SPlayer);
            var timing = Server.ResolveDependency<IGameTiming>();
            SEntMan.EventBus.RaiseLocalEvent(SPlayer, new RockhillSprintActionEvent());
            Assert.That(sprint.Active, Is.True);
            baselineSprint = mover.CurrentSprintSpeed;
            Assert.That(baselineSprint, Is.GreaterThan(mover.BaseSprintSpeed));

            StrikeForPain(attacker);
            var applied = anatomy.LocalDamage.Values.Sum(damage => damage.DamageDict.GetValueOrDefault("Slash").Float());
            Assert.That(applied, Is.InRange(15f, 20f));
            Assert.That((anatomy.AcutePainEnds - timing.CurTime).TotalSeconds, Is.EqualTo(applied / 100f).Within(0.005));
            Assert.That(mover.CurrentWalkSpeed, Is.EqualTo(mover.BaseWalkSpeed * 0.85f).Within(0.01f));
            Assert.That(mover.CurrentSprintSpeed, Is.EqualTo(baselineSprint * 0.75f).Within(0.01f));
            Assert.That(sprint.Active, Is.True);
            Assert.That(anatomy.ImpactPainBlocksMovement, Is.False);
            Assert.That(anatomy.PainShock, Is.EqualTo(RockhillPainShock.None));
            Assert.That(Server.System<ActionBlockerSystem>().CanMove(SPlayer), Is.True);
        });

        await RunSeconds(0.4f);
        await Server.WaitAssertion(() =>
        {
            var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
            var mover = SEntMan.GetComponent<MovementSpeedModifierComponent>(SPlayer);
            Assert.That(anatomy.AcutePainEnds, Is.EqualTo(TimeSpan.Zero));
            Assert.That(mover.CurrentWalkSpeed, Is.EqualTo(mover.BaseWalkSpeed).Within(0.01f));
            Assert.That(mover.CurrentSprintSpeed, Is.EqualTo(baselineSprint).Within(0.01f));
        });
    }

    [Test]
    public async Task PacedOrdinaryWolfBitesAccumulateCutPainWithoutAnArterialStop()
    {
        await AddAtmosphere();
        await SpawnTarget(Wolf);
        var attacker = STarget!.Value;
        byte previousPain = 0;
        foreach (var seed in new[] { 42, 23, 90 })
        {
            await Server.WaitAssertion(() =>
            {
                StrikeForPain(attacker, seed);
                var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
                Assert.That(anatomy.LocalArterialBleeding, Is.Empty, $"Fixture seed {seed} should be an ordinary bite.");
                Assert.That(anatomy.PainPercent, Is.GreaterThan(previousPain));
                Assert.That(anatomy.ArterialSlowEnds, Is.EqualTo(TimeSpan.Zero));
                Assert.That(anatomy.PainShock, Is.EqualTo(RockhillPainShock.None));
                Assert.That(Server.System<ActionBlockerSystem>().CanMove(SPlayer), Is.True);
                previousPain = anatomy.PainPercent;
            });
            await RunSeconds(1.2f);
            await Server.WaitAssertion(() => Assert.That(
                SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer).AcutePainEnds, Is.EqualTo(TimeSpan.Zero)));
        }
    }

    [Test]
    public async Task StoppedVolfBiteAndNonBruteDamageDoNotCauseImpactPain()
    {
        await AddAtmosphere();
        await SpawnTarget(Wolf);
        var attacker = STarget!.Value;
        await Server.WaitAssertion(() =>
        {
            var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
            var mover = SEntMan.GetComponent<MovementSpeedModifierComponent>(SPlayer);
            var damage = Server.System<DamageableSystem>();
            damage.SetDamageModifierSetId(SPlayer, Blocking);

            StrikeForPain(attacker);
            Assert.That(anatomy.LocalDamage, Is.Empty);
            Assert.That(anatomy.AcutePainEnds, Is.EqualTo(TimeSpan.Zero));

            damage.ChangeDamage(SPlayer,
                new DamageSpecifier { DamageDict = { ["Heat"] = FixedPoint2.New(20), ["Poison"] = FixedPoint2.New(20) } },
                ignoreResistances: true, ignoreGlobalModifiers: true, origin: attacker);
            Assert.That(anatomy.AcutePainEnds, Is.EqualTo(TimeSpan.Zero));
            Assert.That(anatomy.ImpactPainBlocksMovement, Is.False);
            Assert.That(Server.System<ActionBlockerSystem>().CanMove(SPlayer), Is.True);
            Assert.That(mover.CurrentWalkSpeed, Is.EqualTo(mover.BaseWalkSpeed).Within(0.01f));
        });
    }

    [Test]
    public async Task PiercingAboveConstitutionImpactThresholdStopsBrieflyWithoutBluntCollapse()
    {
        await AddAtmosphere();
        await SpawnTarget(Wolf);
        var attacker = STarget!.Value;
        await Server.WaitAssertion(() =>
        {
            Server.System<NPCSystem>().SleepNPC(attacker);
            var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
            var damage = Server.System<DamageableSystem>();
            anatomy.ScopedMeleeZone = RockhillHitZone.LeftArm;
            try
            {
                damage.ChangeDamage(SPlayer, new DamageSpecifier { DamageDict = { ["Piercing"] = FixedPoint2.New(40) } },
                    ignoreResistances: true, ignoreGlobalModifiers: true, origin: attacker);
            }
            finally
            {
                anatomy.ScopedMeleeZone = null;
            }

            Assert.That(anatomy.ImpactPainBlocksMovement, Is.True);
            Assert.That(anatomy.PainShock, Is.EqualTo(RockhillPainShock.None));
            Assert.That(anatomy.ConcussionVision, Is.Zero);
            Assert.That(Server.System<ActionBlockerSystem>().CanMove(SPlayer), Is.False);
        });
        await RunSeconds(1);
        await Server.WaitAssertion(() => Assert.That(Server.System<ActionBlockerSystem>().CanMove(SPlayer), Is.True));
    }

    private void StrikeForPain(EntityUid attacker, int seed = 42)
    {
        var ai = Server.System<NPCSystem>();
        ai.WakeNPC(attacker);
        var rng = Server.ResolveDependency<IRobustRandom>();
        rng.SetSeed(seed);
        var board = new NPCBlackboard();
        board.SetValue(NPCBlackboard.Owner, attacker);
        board.SetValue("PainTarget", SPlayer);
        var op = new MeleeAttackOperator { TargetKey = "PainTarget" };
        op.Initialize(SEntMan.EntitySysManager.DependencyCollection);
        Assert.That(op.Update(board, 0f), Is.EqualTo(HTNOperatorStatus.Finished));
        var melee = Server.System<SharedMeleeWeaponSystem>();
        Assert.That(melee.TryGetWeapon(attacker, out _, out var weapon), Is.True);
        Assert.That(weapon!.NextAttack, Is.GreaterThan(Server.ResolveDependency<IGameTiming>().CurTime));
        ai.SleepNPC(attacker);
    }

    [Test]
    public void NativeArteryChanceUsesCommittedWoundAndSharesTheHeadBodypart()
    {
        var anatomy = new RockhillVitalityComponent();
        void Blunt(RockhillHitZone zone, int points) =>
            anatomy.LocalDamage[zone] = new DamageSpecifier { DamageDict = { ["Blunt"] = points } };

        Blunt(RockhillHitZone.LeftLeg, 22);
        var before = RockhillVolfBiteSystem.CommittedBodypartFraction(anatomy, RockhillHitZone.LeftLeg, 10);
        Blunt(RockhillHitZone.LeftLeg, 40); // Existing 22 + newly committed 18.
        var after = RockhillVolfBiteSystem.CommittedBodypartFraction(anatomy, RockhillHitZone.LeftLeg, 10);
        Assert.That(before, Is.EqualTo(.22f).Within(.0001f));
        Assert.That(after, Is.EqualTo(.40f).Within(.0001f));
        Assert.That(RockhillVolfBiteSystem.ArterialRate(RockhillHitZone.LeftLeg, 18f, before, .12f), Is.Zero);
        Assert.That(RockhillVolfBiteSystem.ArterialRate(RockhillHitZone.LeftLeg, 18f, after, .12f), Is.EqualTo(20f));

        Blunt(RockhillHitZone.Head, 40);
        Blunt(RockhillHitZone.Neck, 18);
        Blunt(RockhillHitZone.Jaw, 8);
        Blunt(RockhillHitZone.LeftEye, 4);
        Blunt(RockhillHitZone.Chest, 18);
        var neck = RockhillVolfBiteSystem.CommittedBodypartFraction(anatomy, RockhillHitZone.Neck, 10);
        var head = RockhillVolfBiteSystem.CommittedBodypartFraction(anatomy, RockhillHitZone.Head, 10);
        Assert.That(neck, Is.EqualTo(.35f).Within(.0001f));
        Assert.That(head, Is.EqualTo(neck));
        Assert.That(RockhillVolfBiteSystem.CommittedBodypartFraction(anatomy, RockhillHitZone.Chest, 10), Is.EqualTo(.09f).Within(.0001f));
        Assert.That(RockhillVolfBiteSystem.ArterialRate(RockhillHitZone.Neck, 18f, neck, .12f), Is.EqualTo(50f));
    }

    [Test]
    public void BiteUsesCutSeverityAndChanceFromPostArmorDamage()
    {
        Assert.That(BloodstreamSystem.RockhillWoundRate(7f, false), Is.EqualTo((0.2f, 0.1f)));
        Assert.That(BloodstreamSystem.RockhillWoundRate(18f, false), Is.EqualTo((0.4f, 0.2f)));
        Assert.That(BloodstreamSystem.RockhillWoundRate(20f, false), Is.EqualTo((1f, 0.4f)));
        Assert.That(RockhillVolfBiteSystem.ArterialRate(RockhillHitZone.Neck, 0f, 1f, 0f), Is.Zero);
        Assert.That(RockhillVolfBiteSystem.ArterialRate(RockhillHitZone.LeftLeg, 18f, 0.5f, 0.12f), Is.EqualTo(20f));
        Assert.That(RockhillVolfBiteSystem.ArterialRate(RockhillHitZone.Neck, 18f, 0.5f, 0.12f), Is.EqualTo(50f));
        Assert.That(RockhillVolfBiteSystem.ArterialRate(RockhillHitZone.Chest, 18f, 0.5f, 0.12f), Is.EqualTo(50f));
        Assert.That(RockhillVolfBiteSystem.ArterialRate(RockhillHitZone.Neck, 18f, 0f, 0.12f), Is.Zero);
    }
}
