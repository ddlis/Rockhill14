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
using Content.Shared.Damage.Systems;
using Content.Shared.NPC;
using Content.Shared.Rockhill;
using Content.Shared.Weapons.Melee;
using Robust.Shared.GameObjects;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillNpcMeleeTest : InteractionTest
{
    private const string TestAttacker = "RockhillAiBiteFixture";
    private const string BiteImmune = "RockhillAiBiteArmorFixture";

    protected override string PlayerPrototype => "MobHuman";

    // A representative 17 Slash from the original 15–20 cutting-bite range. Only a test fixture:
    // no existing mob's damage is modified and no new wolf is shipped or placed on maps.
    [TestPrototypes]
    private const string Prototypes = """
- type: entity
  parent: MobSpaceBasic
  id: RockhillAiBiteFixture
  save: false
  components:
  - type: HTN
    rootTask:
      task: SimpleHostileCompound
    enabled: false
  - type: MeleeWeapon
    range: 2
    attackRate: 1
    damage:
      types:
        Blunt: 0
        Slash: 17

- type: damageModifierSet
  id: RockhillAiBiteArmorFixture
  coefficients:
    Slash: 0
""";

    [Test]
    public void AiZoneSelectorRetainsSevenTargetsAtEightyPercentAndUsesOriginalSpread()
    {
        var preferred = new[]
        {
            RockhillHitZone.Head, RockhillHitZone.Chest, RockhillHitZone.Neck,
            RockhillHitZone.LeftArm, RockhillHitZone.RightArm, RockhillHitZone.LeftLeg, RockhillHitZone.RightLeg,
        };
        for (var i = 0; i < preferred.Length; i++)
        {
            Assert.That(SharedMeleeWeaponSystem.RockhillNpcMeleeZoneForRolls(i, 0, 0), Is.EqualTo(preferred[i]));
            Assert.That(SharedMeleeWeaponSystem.RockhillNpcMeleeZoneForRolls(i, 79, 17), Is.EqualTo(preferred[i]));
        }

        var spread = Enumerable.Range(0, 18)
            .Select(roll => SharedMeleeWeaponSystem.RockhillNpcMeleeZoneForRolls(2, 80, roll))
            .GroupBy(zone => zone)
            .ToDictionary(group => group.Key, group => group.Count());
        Assert.That(spread.ContainsKey(RockhillHitZone.Neck), Is.False);
        Assert.That(spread[RockhillHitZone.Head], Is.EqualTo(1));
        Assert.That(spread[RockhillHitZone.Chest], Is.EqualTo(1));
        foreach (var limb in preferred.Skip(3))
            Assert.That(spread[limb], Is.EqualTo(4), limb.ToString());
    }

    [Test]
    public async Task NativeNpcCombatTickAppliesNormalBiteToExactlyOneRockhillZone()
    {
        await SpawnTarget(TestAttacker);
        var attacker = STarget!.Value;
        await Server.WaitAssertion(() =>
        {
            var ai = Server.System<NPCSystem>();
            ai.WakeNPC(attacker);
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
            Assert.That(zones[0].Value.GetTotal().Float(), Is.EqualTo(17f));
            Assert.That(zones[0].Value.DamageDict["Slash"].Float(), Is.EqualTo(17f));
            Assert.That(vitality.GetWoundVisual(zones[0].Key).Kind, Is.EqualTo(RockhillWoundKind.Cut));
            Assert.That(vitality.ScopedMeleeZone, Is.Null);
        });
    }

    [Test]
    public async Task SeededNativeAiOperatorCanSelectNeckAndArmorBlocksAllLocalDamage()
    {
        await SpawnTarget(TestAttacker);
        await Server.WaitAssertion(() =>
        {
            var coords = SEntMan.GetCoordinates(TargetCoords);
            var random = Server.ResolveDependency<IRobustRandom>();
            var vitality = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
            var ai = Server.System<NPCSystem>();
            var damage = Server.System<DamageableSystem>();
            var zones = new HashSet<RockhillHitZone>();
            var melee = Server.System<SharedMeleeWeaponSystem>();
            var currentTime = Server.ResolveDependency<IGameTiming>().CurTime;

            HTNOperatorStatus Strike(EntityUid attacker, int seed)
            {
                ai.WakeNPC(attacker);
                var blackboard = new NPCBlackboard();
                blackboard.SetValue(NPCBlackboard.Owner, attacker);
                blackboard.SetValue("TestVictim", SPlayer);
                var op = new MeleeAttackOperator { TargetKey = "TestVictim" };
                op.Initialize(SEntMan.EntitySysManager.DependencyCollection);
                random.SetSeed(seed);
                return op.Update(blackboard, 0);
            }

            for (var seed = 0; seed < 32; seed++)
            {
                var attacker = SEntMan.SpawnEntity(TestAttacker, coords);
                Assert.That(Strike(attacker, seed), Is.EqualTo(HTNOperatorStatus.Finished), $"seed: {seed}");
                var injured = vitality.LocalDamage.Where(kv => kv.Value.GetTotal().Float() > 0).ToArray();
                Assert.That(injured, Has.Length.EqualTo(1), $"seed: {seed}");
                zones.Add(injured[0].Key);
                damage.ClearAllDamage(SPlayer);
                SEntMan.DeleteEntity(attacker);
                if (zones.Contains(RockhillHitZone.Neck) && zones.Count > 2)
                    break;
            }
            Assert.That(zones, Does.Contain(RockhillHitZone.Neck));
            Assert.That(zones.Count, Is.GreaterThan(2));

            damage.SetDamageModifierSetId(SPlayer, BiteImmune);
            var blockedAttacker = SEntMan.SpawnEntity(TestAttacker, coords);
            Assert.That(Strike(blockedAttacker, 1), Is.EqualTo(HTNOperatorStatus.Finished));
            Assert.That(melee.TryGetWeapon(blockedAttacker, out _, out var weapon), Is.True);
            Assert.That(weapon!.NextAttack, Is.GreaterThan(currentTime), "Armor blocked a real swing, not an unattempted attack.");
            Assert.That(vitality.LocalDamage.Values.Sum(value => value.GetTotal().Float()), Is.Zero);
            Assert.That(vitality.ScopedMeleeZone, Is.Null);
        });
    }
}
