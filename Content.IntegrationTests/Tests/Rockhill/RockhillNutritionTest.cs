using Content.IntegrationTests.Tests.Interaction;
using Content.Server.Rockhill;
using Content.Shared.Buckle;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Movement.Components;
using Content.Shared.Nutrition.Components;
using Content.Shared.Nutrition.EntitySystems;
using Content.Shared.Rockhill;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillNutritionTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [Test]
    public void SharedBoundariesBelongToTheMilderTier()
    {
        Assert.That(RockhillNutritionTuning.HungerTier(100), Is.EqualTo(RockhillNutritionTier.None));
        Assert.That(RockhillNutritionTuning.HungerTier(99.99f), Is.EqualTo(RockhillNutritionTier.Mild));
        Assert.That(RockhillNutritionTuning.HungerTier(70), Is.EqualTo(RockhillNutritionTier.Mild));
        Assert.That(RockhillNutritionTuning.HungerTier(69.99f), Is.EqualTo(RockhillNutritionTier.Moderate));
        Assert.That(RockhillNutritionTuning.HungerTier(20), Is.EqualTo(RockhillNutritionTier.Moderate));
        Assert.That(RockhillNutritionTuning.HungerTier(19.99f), Is.EqualTo(RockhillNutritionTier.Severe));
        Assert.That(RockhillNutritionTuning.ThirstTier(360), Is.EqualTo(RockhillNutritionTier.None));
        Assert.That(RockhillNutritionTuning.ThirstTier(359.99f), Is.EqualTo(RockhillNutritionTier.Mild));
        Assert.That(RockhillNutritionTuning.ThirstTier(210), Is.EqualTo(RockhillNutritionTier.Mild));
        Assert.That(RockhillNutritionTuning.ThirstTier(209.99f), Is.EqualTo(RockhillNutritionTier.Moderate));
        Assert.That(RockhillNutritionTuning.ThirstTier(60), Is.EqualTo(RockhillNutritionTier.Moderate));
        Assert.That(RockhillNutritionTuning.ThirstTier(59.99f), Is.EqualTo(RockhillNutritionTier.Severe));
        Assert.That(RockhillNutritionTuning.Penalties(RockhillNutritionTier.Moderate, RockhillNutritionTier.None),
            Is.EqualTo(new RockhillNutritionPenalty(-1, -1, -2, -1, -4, -1)));
        Assert.That(RockhillNutritionTuning.Penalties(RockhillNutritionTier.None, RockhillNutritionTier.Moderate),
            Is.EqualTo(new RockhillNutritionPenalty(-1, -1, -2, -1, -4, 0)));
    }

    [Test]
    public async Task EmptyWaterPreventsActualBedHealingUntilDrinking()
    {
        await AddAtmosphere();
        var starting = FixedPoint2.Zero;
        await Server.WaitAssertion(() =>
        {
            var bed = SEntMan.SpawnEntity("Bed", SEntMan.GetCoordinates(PlayerCoords));
            Assert.That(Server.System<SharedBuckleSystem>().TryBuckle(SPlayer, SPlayer, bed), Is.True);
            var damage = Server.System<DamageableSystem>();
            damage.ChangeDamage(SPlayer, new DamageSpecifier { DamageDict = { ["Poison"] = 10 } },
                ignoreResistances: true, ignoreGlobalModifiers: true);
            starting = damage.GetAllDamage(SPlayer).DamageDict["Poison"];
            var component = SEntMan.GetComponent<SatiationComponent>(SPlayer);
            Server.System<SatiationSystem>().SetValue((SPlayer, component), SatiationSystem.Thirst, 0f);
        });
        await RunSeconds(1.3f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<DamageableSystem>().GetAllDamage(SPlayer).DamageDict["Poison"], Is.EqualTo(starting));
            var component = SEntMan.GetComponent<SatiationComponent>(SPlayer);
            Server.System<SatiationSystem>().ModifyValue((SPlayer, component), SatiationSystem.Thirst, 50f);
        });
        await RunSeconds(1.3f);
        await Server.WaitAssertion(() =>
            Assert.That(Server.System<DamageableSystem>().GetAllDamage(SPlayer).DamageDict["Poison"], Is.LessThan(starting)));
    }

    [Test]
    public async Task NativeTickAndIntakeUpdateEffectiveStatsMovementAndPoolCaps()
    {
        await AddAtmosphere();
        await Server.WaitAssertion(() =>
        {
            var stats = SEntMan.GetComponent<RockhillCharacterStatsComponent>(SPlayer);
            var component = SEntMan.GetComponent<SatiationComponent>(SPlayer);
            var engine = Server.System<SatiationSystem>();
            var nutrition = Server.System<RockhillNutritionSystem>();
            var movement = SEntMan.GetComponent<MovementSpeedModifierComponent>(SPlayer);
            var speed = movement.CurrentSprintSpeed;
            Assert.That(stats.HungerTier, Is.EqualTo(RockhillNutritionTier.None));
            Assert.That(stats.ThirstTier, Is.EqualTo(RockhillNutritionTier.None));
            Assert.That(SEntMan.HasComponent<SatiationSpeedModifierComponent>(SPlayer), Is.False);

            engine.SetValue((SPlayer, component), SatiationSystem.Hunger, 150f);
            engine.SetValue((SPlayer, component), SatiationSystem.Thirst, 400f);
            nutrition.AdvanceNeeds((SPlayer, component), stats);
            Assert.That(engine.GetValueOrNull((SPlayer, component), SatiationSystem.Hunger), Is.EqualTo(149.97f).Within(.0001f));
            Assert.That(engine.GetValueOrNull((SPlayer, component), SatiationSystem.Thirst), Is.EqualTo(399.91f).Within(.0001f));

            engine.SetValue((SPlayer, component), SatiationSystem.Hunger, 65f);
            engine.SetValue((SPlayer, component), SatiationSystem.Thirst, 200f);
            Assert.That(stats.HungerTier, Is.EqualTo(RockhillNutritionTier.Moderate));
            Assert.That(stats.ThirstTier, Is.EqualTo(RockhillNutritionTier.Moderate));
            Assert.That(stats.Endurance, Is.EqualTo(10));
            Assert.That(stats.EffectiveStrength, Is.EqualTo(8));
            Assert.That(stats.EffectiveConstitution, Is.EqualTo(8));
            Assert.That(stats.EffectiveEndurance, Is.EqualTo(6));
            Assert.That(stats.EffectiveSpeed, Is.EqualTo(8));
            Assert.That(stats.EffectiveIntelligence, Is.EqualTo(2));
            Assert.That(stats.EffectivePerception, Is.EqualTo(9));
            Assert.That(stats.MaxStamina, Is.EqualTo(60));
            Assert.That(stats.MaxEnergy, Is.EqualTo(600));
            Assert.That(movement.CurrentSprintSpeed, Is.EqualTo(speed * (3.2f / 3.36f)).Within(.001f));

            var pool = SEntMan.GetComponent<RockhillSprintComponent>(SPlayer);
            var sprint = Server.System<RockhillSprintSystem>();
            engine.SetValue((SPlayer, component), SatiationSystem.Hunger, 0f);
            var energy = pool.Energy;
            sprint.AdvanceResources(SPlayer, pool, 10f, 0f, resting: true, sleeping: true);
            Assert.That(pool.Energy, Is.EqualTo(energy));
            engine.ModifyValue((SPlayer, component), SatiationSystem.Hunger, 120f);
            engine.ModifyValue((SPlayer, component), SatiationSystem.Thirst, 200f);
            Assert.That(stats.HungerTier, Is.EqualTo(RockhillNutritionTier.None));
            Assert.That(stats.ThirstTier, Is.EqualTo(RockhillNutritionTier.None));
            Assert.That(stats.MaxStamina, Is.EqualTo(100));
            Assert.That(stats.MaxEnergy, Is.EqualTo(1000));
            Assert.That(movement.CurrentSprintSpeed, Is.EqualTo(speed).Within(.001f));
            sprint.AdvanceResources(SPlayer, pool, 10f, 0f, resting: true, sleeping: true);
            Assert.That(pool.Energy, Is.GreaterThan(energy));
        });
    }
}
