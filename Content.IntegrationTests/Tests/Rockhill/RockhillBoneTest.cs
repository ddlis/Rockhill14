using System.Numerics;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.Rockhill;
using Content.Shared.ActionBlocker;
using Content.Shared.Body;
using Content.Shared.Body.Components;
using Content.Shared.Gibbing;
using Content.Shared.Chat;
using Content.Shared.CombatMode;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Weapons.Melee;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Hands.Components;
using Content.Shared.Input;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Rockhill;
using Content.Shared.Standing;
using Robust.Shared.GameObjects;
using Robust.Shared.Audio.Components;
using Robust.Shared.Maths;
using Robust.Shared.Random;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillBoneTest : InteractionTest
{
    private RockhillVitalityComponent Body => SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
    private MobState State => SEntMan.GetComponent<MobStateComponent>(SPlayer).CurrentState;
    private ActionBlockerSystem Blocker => Server.System<ActionBlockerSystem>();
    protected override string PlayerPrototype => "MobHuman";

    [TestPrototypes]
    private const string Prototypes = """
- type: damageModifierSet
  id: RockhillTestNoBlunt
  coefficients:
    Blunt: 0
""";

    [Test]
    public async Task DefaultCriticalHasNoInventedBloodCrawlBandAndTheExplicitSoftOptionStillWorks()
    {
        await AddAtmosphere();
        await Server.WaitAssertion(() =>
        {
            var damage = Server.System<DamageableSystem>();
            damage.ChangeDamage(SPlayer, Damage("Poison", 100), ignoreResistances: true, ignoreGlobalModifiers: true);
            Assert.That(State, Is.EqualTo(MobState.Critical));
            Assert.That(Body.SoftCritical, Is.False);
            Assert.That(Blocker.CanMove(SPlayer), Is.False);
            Assert.That(Blocker.CanSpeak(SPlayer, localWhisper: true), Is.False);

            damage.ClearAllDamage(SPlayer);
            Body.AllowSoftCriticalHealth = true;
            damage.ChangeDamage(SPlayer, Damage("Poison", 100), ignoreResistances: true, ignoreGlobalModifiers: true);
            Assert.That(State, Is.EqualTo(MobState.Critical));
            Assert.That(Body.SoftCritical, Is.True);
            Assert.That(Blocker.CanMove(SPlayer), Is.True);
            Assert.That(Blocker.CanSpeak(SPlayer, localWhisper: true), Is.True);
        });
    }

    [Test]
    public async Task NativeLegInjuryForcesConsciousCrawlAndCaneRestoresStanceWithoutHealing()
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        // A grounded attacker can reach a standing victim's leg with bare hands.
        await Server.WaitPost(() => Server.System<StandingStateSystem>().Down(STarget!.Value));
        await HitUntil(RockhillHitZone.LeftLeg, RockhillBoneAttack.Blunt, 42, () => Body.HasFracture(RockhillHitZone.LeftLeg));
        await RunSeconds(1.05f);
        var origin = Vector2.Zero;
        await Server.WaitAssertion(() =>
        {
            Assert.That(Body.HasFracture(RockhillHitZone.RightLeg), Is.False);
            Assert.That(Body.PainPercent, Is.GreaterThanOrEqualTo(100));
            Assert.That(Body.BoneCrawl, Is.True);
            Assert.That(State, Is.EqualTo(MobState.Alive));
            Assert.That(Body.SoftCritical, Is.False);
            Assert.That(Body.Health.Float(), Is.EqualTo(100f));
            Assert.That(SEntMan.GetComponent<BloodstreamComponent>(SPlayer).BleedAmount, Is.Zero);
            Assert.That(Blocker.CanMove(SPlayer), Is.True);
            Assert.That(Blocker.CanSpeak(SPlayer, localWhisper: true), Is.True);
            Assert.That(Server.System<StandingStateSystem>().IsDown(SPlayer), Is.True);
            Assert.That(Server.System<StandingStateSystem>().Stand(SPlayer), Is.False);
            origin = SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates.Position;
        });
        await Move(DirectionFlag.West, 0.5f);
        await Server.WaitAssertion(() => Assert.That(
            Vector2.Distance(SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates.Position, origin),
            Is.GreaterThan(0.03f)));
        await PlaceInHands("Cane");
        await RunTicks(8);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Body.BoneCrawl, Is.False);
            Assert.That(Body.HasFracture(RockhillHitZone.LeftLeg), Is.True);
            Assert.That(Server.System<StandingStateSystem>().IsDown(SPlayer), Is.True, "A cane permits standing, not auto-standing.");
        });
        await PressKey(ContentKeyFunctions.ToggleKnockdown);
        await RunSeconds(2.2f);
        await Server.WaitAssertion(() =>
            Assert.That(Server.System<StandingStateSystem>().IsDown(SPlayer), Is.False));
    }

    [Test]
    public async Task NeckInjuryParalyzesWithoutUnconsciousnessAndHealingReleasesIt()
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        await HitUntil(RockhillHitZone.Neck, RockhillBoneAttack.Blunt, 50, () => Body.SkeletalParalysis);
        await RunSeconds(1.05f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(State, Is.EqualTo(MobState.Alive));
            Assert.That(Body.Health.Float(), Is.EqualTo(100f));
            Assert.That(Body.SkeletalParalysis, Is.True);
            Assert.That(Blocker.CanMove(SPlayer), Is.False);
            Assert.That(Blocker.CanAttack(SPlayer), Is.False);
            Assert.That(Blocker.CanSpeak(SPlayer, localWhisper: true), Is.True);
            Assert.That(Server.System<StandingStateSystem>().Stand(SPlayer), Is.False);
            var damage = Server.System<DamageableSystem>();
            damage.ChangeDamage(SPlayer, Damage("Blunt", -5), ignoreResistances: true, ignoreGlobalModifiers: true);
            Assert.That(Body.SkeletalParalysis, Is.True, "A small dose cannot erase a cervical injury.");
            damage.ClearAllDamage(SPlayer);
            Assert.That(Body.SkeletalParalysis, Is.False);
            Assert.That(Body.Fractures | Body.Dislocations, Is.Zero);
            Assert.That(Blocker.CanMove(SPlayer), Is.True);
            Assert.That(State, Is.EqualTo(MobState.Alive));
        });
    }

    [Test]
    public async Task JawFractureChangesSpeechAndIsIndependentOfNeck()
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        await HitUntil(RockhillHitZone.Jaw, RockhillBoneAttack.Blunt, 50, () => Body.HasFracture(RockhillHitZone.Jaw));
        await RunSeconds(1.1f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Body.HasFracture(RockhillHitZone.Neck), Is.False);
            Assert.That(Body.SkeletalParalysis, Is.False);
            Assert.That(State, Is.EqualTo(MobState.Alive));
            Assert.That(Blocker.CanSpeak(SPlayer, localWhisper: true), Is.True);
            var speech = new TransformSpeechEvent(SPlayer, "такой тест");
            SEntMan.EventBus.RaiseLocalEvent(SPlayer, speech, true);
            Assert.That(speech.Message, Is.Not.EqualTo("такой тест"));
            Server.System<DamageableSystem>().ClearAllDamage(SPlayer);
            speech = new TransformSpeechEvent(SPlayer, "такой тест");
            SEntMan.EventBus.RaiseLocalEvent(SPlayer, speech, true);
            Assert.That(speech.Message, Is.EqualTo("такой тест"));
        });
    }

    [Test]
    public async Task TwistCanDislocateAndBothDistinctWoundsCanCoexistWithoutDuplicatingPain()
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        var arm = RockhillHitZone.LeftArm;
        await HitUntil(arm, RockhillBoneAttack.Twist, 32, () => Body.HasDislocation(arm));
        await Server.WaitAssertion(() =>
        {
            Assert.That(Body.HasFracture(arm), Is.False);
            Assert.That(Body.BoneInjuries[arm].Dislocation, Is.EqualTo(40f));
            Assert.That(CountBoneSounds("fracturedry-"), Is.EqualTo(1));
            Assert.That(Body.PainPercent, Is.GreaterThanOrEqualTo(40));
        });
        await RunSeconds(2.25f);
        await Server.WaitAssertion(() => Assert.That(Body.BoneInjuries[arm].Dislocation, Is.EqualTo(39.75f)));
        await HitUntil(arm, RockhillBoneAttack.Blunt, 32, () => Body.HasFracture(arm));
        await Server.WaitAssertion(() =>
        {
            Assert.That(Body.BoneInjuries, Has.Count.EqualTo(1));
            Assert.That(Body.HasDislocation(arm), Is.True);
            Assert.That(Body.HasFracture(arm), Is.True);
            Assert.That(CountBoneSounds("fracturewet-"), Is.EqualTo(1));
            Assert.That(Body.PainPercent, Is.EqualTo(100), "The original caps combined tissue and wound pain at 100 per part.");
            Assert.That(Body.BoneInjuries[arm].Fracture, Is.EqualTo(40f));
        });
        await RunSeconds(2.25f);
        await Server.WaitAssertion(() => Assert.That(Body.BoneInjuries[arm].Fracture, Is.EqualTo(40f),
            "Unlike a dislocation, an unset fracture does not heal by time alone."));
    }

    [Test]
    public async Task ArmorAndAttackClassPreventBoneWoundsAndDwarfUsesTheNativeModel()
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        await Server.WaitAssertion(() =>
        {
            var damage = Server.System<DamageableSystem>();
            // A bare-handed attacker can reach the legs of a prone target without bypassing height rules.
            Server.System<StandingStateSystem>().Down(SPlayer);
            damage.SetDamageModifierSetId(SPlayer, "RockhillTestNoBlunt");
            Strike(STarget!.Value, RockhillHitZone.LeftLeg, RockhillBoneAttack.Blunt, "Blunt", 120, SPlayer);
            Assert.That(Body.BoneInjuries, Is.Empty);
            Assert.That(RockhillVitalitySystem.TotalPhysical(Body, RockhillHitZone.LeftLeg), Is.Zero);
            damage.SetDamageModifierSetId(SPlayer, null);
        });
        await RunSeconds(1.1f);
        await Server.WaitAssertion(() =>
        {
            Strike(STarget!.Value, RockhillHitZone.LeftLeg, RockhillBoneAttack.Cut, "Slash", 85, SPlayer);
            Assert.That(Body.BoneInjuries, Is.Empty);
            Assert.That(RockhillVitalitySystem.TotalPhysical(Body, RockhillHitZone.LeftLeg), Is.EqualTo(85f));
            var dwarf = SEntMan.SpawnAttachedTo("MobDwarf", SEntMan.GetCoordinates(PlayerCoords));
            Assert.That(SEntMan.HasComponent<RockhillVitalityComponent>(dwarf), Is.False);
        });
        Assert.That(RockhillVitalitySystem.BoneCriticalChance(0.5f, 30f, false, false), Is.EqualTo(0.2f).Within(0.001f));
    }

    [Test]
    public async Task SelfSledgehammerUsesLocalizedBonesButNeverVanillaStaminaOrGibs()
    {
        await AddAtmosphere();
        await PlaceInHands("Sledgehammer");
        await RunSeconds(2f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<StaminaComponent>(SPlayer), Is.False);
            var damage = Server.System<DamageableSystem>();
            var rockhill = SEntMan.GetComponent<RockhillSprintComponent>(SPlayer);
            Server.System<SharedCombatModeSystem>().SetInCombatMode(SPlayer, true);
            Body.Aim = RockhillHitZone.LeftLeg;
            Assert.That(SMelee.TryGetWeapon(SPlayer, out var hammer, out var weapon), Is.True);
            Assert.That(hammer, Is.Not.EqualTo(SPlayer));

            for (var i = 0; i < 50; i++)
            {
                Server.ResolveDependency<IRobustRandom>().SetSeed(300 + i);
                weapon!.NextAttack = TimeSpan.Zero;
                Assert.That(SMelee.AttemptLightAttack(SPlayer, hammer, weapon, SPlayer), Is.True, $"Strike {i}");
            }

            Assert.That(damage.GetAllDamage(SPlayer).DamageDict["Blunt"].Float(), Is.GreaterThanOrEqualTo(400f));
            Assert.That(State, Is.EqualTo(MobState.Alive));
            Assert.That(SEntMan.HasComponent<BodyComponent>(SPlayer), Is.True);
            Assert.That(SEntMan.IsQueuedForDeletion(SPlayer), Is.False);
            Assert.That(rockhill.Current, Is.GreaterThan(0f).And.LessThan(100f));
            Assert.That(rockhill.Energy, Is.GreaterThan(0f).And.LessThan(1000f));
            Assert.That(Body.HasFracture(RockhillHitZone.LeftLeg), Is.True);
            Assert.That(Body.HasFracture(RockhillHitZone.RightLeg), Is.False);
            Assert.That(CountBoneSounds("fracturewet-"), Is.EqualTo(1), "Repeated blows do not replay an existing fracture.");
            Assert.That(CountBoneSounds("fracturedry-"), Is.LessThanOrEqualTo(1));
            Assert.That(Body.ImpactPainBlocksMovement, Is.False, "Self-melee should not trigger ordinary impact shock.");

            damage.ChangeDamage(SPlayer, Damage("Poison", 100), ignoreResistances: true, ignoreGlobalModifiers: true);
            Assert.That(State, Is.EqualTo(MobState.Critical));
            damage.ChangeDamage(SPlayer, Damage("Poison", 100), ignoreResistances: true, ignoreGlobalModifiers: true);
            Assert.That(State, Is.EqualTo(MobState.Dead));
            Assert.That(SEntMan.HasComponent<BodyComponent>(SPlayer), Is.True);
            Assert.That(SEntMan.IsQueuedForDeletion(SPlayer), Is.False);
            var dwarf = SEntMan.SpawnEntity("MobDwarf", SEntMan.GetCoordinates(PlayerCoords));
            Assert.That(SEntMan.HasComponent<StaminaComponent>(dwarf), Is.True);
            damage.ChangeDamage(dwarf, Damage("Blunt", 400), ignoreResistances: true, ignoreGlobalModifiers: true);
            Assert.That(SEntMan.IsQueuedForDeletion(dwarf), Is.True, "The inherited threshold remains intact for non-Rockhill entities.");

            var explicitTarget = SEntMan.SpawnEntity("MobHuman", SEntMan.GetCoordinates(PlayerCoords));
            Assert.That(Server.System<GibbingSystem>().Gib(explicitTarget), Is.Not.Empty);
            Assert.That(SEntMan.IsQueuedForDeletion(explicitTarget), Is.True, "Explicit admin-style gib still works.");
        });
    }

    private int CountBoneSounds(string prefix)
    {
        var sounds = SEntMan.EntityQueryEnumerator<AudioComponent, TransformComponent>();
        var count = 0;
        while (sounds.MoveNext(out var audio, out var xf))
        {
            var file = audio.FileName;
            if (xf.ParentUid == SPlayer && file.Contains("/Audio/Rockhill/" + prefix))
                count++;
        }
        return count;
    }

    private async Task HitUntil(RockhillHitZone zone, RockhillBoneAttack kind, int amount, Func<bool> effect)
    {
        var happened = false;
        for (var index = 0; index < 30 && !happened; index++)
        {
            var seed = 100 + index;
            await Server.WaitAssertion(() =>
            {
                Server.ResolveDependency<IRobustRandom>().SetSeed(seed);
                Strike(STarget!.Value, zone, kind, "Blunt", amount, SPlayer);
                happened = effect();
            });
            if (!happened)
                await RunSeconds(1.15f);
        }
        Assert.That(happened, Is.True);
    }

    private static DamageSpecifier Damage(string type, float amount) =>
        new() { DamageDict = { [type] = FixedPoint2.New(amount) } };

    private void Strike(EntityUid attacker, RockhillHitZone zone, RockhillBoneAttack kind,
        string type, int amount, EntityUid victim)
    {
        SEntMan.GetComponent<RockhillVitalityComponent>(attacker).Aim = zone;
        Server.System<SharedCombatModeSystem>().SetInCombatMode(attacker, true);
        Assert.That(SMelee.TryGetWeapon(attacker, out var weapon, out var melee), Is.True);
        if (weapon == attacker)
            Assert.That(Server.System<RockhillHandIntentSystem>().TrySelect(attacker, RockhillHandIntent.Punch), Is.True);
        SEntMan.EnsureComponent<RockhillBoneStrikeComponent>(weapon).Class = kind;
        var previous = melee!.Damage;
        var staminaFactor = melee.BluntStaminaDamageFactor;
        try
        {
            melee.Damage = Damage(type, amount);
            melee.BluntStaminaDamageFactor = FixedPoint2.Zero;
            Assert.That(SMelee.AttemptLightAttack(attacker, weapon, melee, victim), Is.True);
        }
        finally
        {
            melee.Damage = previous;
            melee.BluntStaminaDamageFactor = staminaFactor;
        }
    }
}