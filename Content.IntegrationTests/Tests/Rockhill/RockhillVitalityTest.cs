using System.Linq;
using Content.Client.Rockhill;
using Content.Client.UserInterface.Screens;
using Content.Client.UserInterface.Systems.Rockhill;
using Content.Shared.Input;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.Rockhill;
using Content.Shared.Body.Components;
using Content.Shared.Body.Systems;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Rockhill;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillVitalityTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    private static DamageSpecifier Pack(string type, float amount) => new()
    {
        DamageDict = { [type] = FixedPoint2.New(amount) }
    };

    private RockhillVitalityComponent Vital(EntityUid entity) => SEntMan.GetComponent<RockhillVitalityComponent>(entity);
    private MobState State(EntityUid entity) => SEntMan.GetComponent<MobStateComponent>(entity).CurrentState;

    [Test]
    public async Task CharacterVitalityUsesWorstChannelAndNativeCriticalDeath()
    {
        await Server.WaitAssertion(() =>
        {
            var damage = Server.System<DamageableSystem>();
            var total = new DamageSpecifier() + Pack("Heat", 80) + Pack("Poison", 40) + Pack("Asphyxiation", 30);
            damage.ChangeDamage(SPlayer, total, ignoreGlobalModifiers: true);
            Assert.That(Vital(SPlayer).Health.Float(), Is.EqualTo(40f).Within(0.01f));
            Assert.That(State(SPlayer), Is.EqualTo(MobState.Alive));
            Assert.That(RockhillVitalitySystem.TotalPhysical(Vital(SPlayer), RockhillHitZone.Chest),
                Is.EqualTo(80f).Within(0.01f));

            damage.ChangeDamage(SPlayer, Pack("Asphyxiation", 46), ignoreGlobalModifiers: true);
            Assert.That(Vital(SPlayer).Health.Float(), Is.EqualTo(24f).Within(0.01f));
            Assert.That(State(SPlayer), Is.EqualTo(MobState.Critical), "Oxygen alone can knock out a character before HP reaches zero.");
            damage.ChangeDamage(SPlayer, Pack("Asphyxiation", -46), ignoreGlobalModifiers: true);
            Assert.That(State(SPlayer), Is.EqualTo(MobState.Alive));

            damage.ChangeDamage(SPlayer, Pack("Poison", 60), ignoreGlobalModifiers: true);
            Assert.That(Vital(SPlayer).Health.Float(), Is.EqualTo(0f).Within(0.01f));
            Assert.That(State(SPlayer), Is.EqualTo(MobState.Critical));
            damage.ChangeDamage(SPlayer, Pack("Poison", 100), ignoreGlobalModifiers: true);
            Assert.That(Vital(SPlayer).Health.Float(), Is.EqualTo(-100f).Within(0.01f));
            Assert.That(State(SPlayer), Is.EqualTo(MobState.Dead));
        });
    }

    [Test]
    public async Task OwnerReceivesVitalityFromServer()
    {
        await Server.WaitAssertion(() =>
        {
            Server.System<DamageableSystem>().ChangeDamage(SPlayer, Pack("Poison", 40), ignoreGlobalModifiers: true);
        });
        await RunTicks(8);
        await Client.WaitAssertion(() =>
        {
            var anatomy = CEntMan.GetComponent<RockhillVitalityComponent>(CPlayer);
            Assert.That(anatomy.Health.Float(), Is.EqualTo(60f));
        });
    }

    [Test]
    public async Task ScopedPhysicalInjuriesRespectArmorAndHealWithoutConsumingVitality()
    {
        await Server.WaitAssertion(() =>
        {
            var damage = Server.System<DamageableSystem>();
            var anatomy = Vital(SPlayer);
            damage.SetDamageModifierSetId(SPlayer, "SlimePet");
            anatomy.ScopedMeleeZone = RockhillHitZone.Head;
            damage.ChangeDamage(SPlayer, Pack("Blunt", 40), ignoreGlobalModifiers: true);
            Assert.That(RockhillVitalitySystem.TotalPhysical(anatomy, RockhillHitZone.Head), Is.EqualTo(20f));
            Assert.That(anatomy.Health.Float(), Is.EqualTo(100f));
            Assert.That(State(SPlayer), Is.EqualTo(MobState.Alive));

            damage.SetDamageModifierSetId(SPlayer, null);
            anatomy.ScopedMeleeZone = RockhillHitZone.LeftArm;
            damage.ChangeDamage(SPlayer, Pack("Blunt", 140), ignoreResistances: true, ignoreGlobalModifiers: true);
            Assert.That(State(SPlayer), Is.EqualTo(MobState.Alive), "A local arm injury does not directly empty vitality.");
            Assert.That(anatomy.Health.Float(), Is.EqualTo(100f));
            damage.ChangeDamage(SPlayer, Pack("Blunt", -135), ignoreResistances: true, ignoreGlobalModifiers: true);
            Assert.That(RockhillVitalitySystem.TotalPhysical(anatomy, RockhillHitZone.LeftArm), Is.EqualTo(5f));
            Assert.That(RockhillVitalitySystem.TotalPhysical(anatomy, RockhillHitZone.Head), Is.EqualTo(20f));

            anatomy.ScopedMeleeZone = RockhillHitZone.LeftLeg;
            damage.ChangeDamage(SPlayer, Pack("Blunt", 100), ignoreResistances: true, ignoreGlobalModifiers: true);
            Assert.That(anatomy.ImpairedLeg, Is.True);
            damage.ChangeDamage(SPlayer, Pack("Blunt", -2), ignoreResistances: true, ignoreGlobalModifiers: true);
            Assert.That(anatomy.ImpairedLeg, Is.False);

            anatomy.ScopedMeleeZone = RockhillHitZone.Head;
            damage.ChangeDamage(SPlayer, Pack("Blunt", 120), ignoreResistances: true, ignoreGlobalModifiers: true);
            Assert.That(State(SPlayer), Is.EqualTo(MobState.Critical), "Repeated head trauma can independently knock out.");
            Assert.That(anatomy.Health.Float(), Is.EqualTo(100f));
            damage.ChangeDamage(SPlayer, Pack("Blunt", -30), ignoreResistances: true, ignoreGlobalModifiers: true);
            Assert.That(State(SPlayer), Is.EqualTo(MobState.Alive));
            damage.ChangeDamage(SPlayer, Pack("Blunt", 90), ignoreResistances: true, ignoreGlobalModifiers: true);
            Assert.That(State(SPlayer), Is.EqualTo(MobState.Dead), "Severe deterministic vital trauma can independently kill.");
            Assert.That(anatomy.Health.Float(), Is.EqualTo(100f));

            anatomy.ScopedMeleeZone = null;
            damage.ClearAllDamage(SPlayer);
            Assert.That(RockhillVitalitySystem.TotalPhysical(anatomy, RockhillHitZone.Head), Is.EqualTo(0f));
            Assert.That(RockhillVitalitySystem.TotalPhysical(anatomy, RockhillHitZone.LeftLeg), Is.EqualTo(0f));
            Assert.That(State(SPlayer), Is.EqualTo(MobState.Dead), "Do not bypass native revival rules.");
        });
    }

    [Test]
    public async Task AimSelectionChangesNativeMeleeHit()
    {
        await SpawnTarget("MobHuman");
        await Client.WaitPost(() => Client.System<RockhillMovementInputSystem>().SelectHitZone(RockhillHitZone.RightArm));
        await RunTicks(6);
        await Server.WaitAssertion(() => Assert.That(Vital(SPlayer).Aim, Is.EqualTo(RockhillHitZone.RightArm)));
        await Client.WaitPost(() => Client.System<RockhillMovementInputSystem>().SelectHitZone((RockhillHitZone) 255));
        await RunTicks(6);
        await Server.WaitAssertion(() => Assert.That(Vital(SPlayer).Aim, Is.EqualTo(RockhillHitZone.RightArm)));
        await SetCombatMode(true);
        await Server.WaitAssertion(() =>
        {
            var target = STarget!.Value;
            var anatomy = Vital(target);
            var rightArmBefore = RockhillVitalitySystem.TotalPhysical(anatomy, RockhillHitZone.RightArm);
            var chestBefore = RockhillVitalitySystem.TotalPhysical(anatomy, RockhillHitZone.Chest);
            var healthBefore = anatomy.Health;
            Assert.That(SMelee.TryGetWeapon(SPlayer, out var weapon, out var weaponComp), Is.True);
            SMelee.AttemptLightAttack(SPlayer, weapon, weaponComp!, target);

            Assert.That(RockhillVitalitySystem.TotalPhysical(anatomy, RockhillHitZone.RightArm), Is.GreaterThan(rightArmBefore));
            Assert.That(RockhillVitalitySystem.TotalPhysical(anatomy, RockhillHitZone.Chest),
                Is.EqualTo(chestBefore), "The melee impact must not also be written to the chest.");
            Assert.That(anatomy.ScopedMeleeZone, Is.Null, "No stale attack context may leak to later environmental hits.");
            Assert.That(anatomy.Health, Is.EqualTo(healthBefore), "The melee blunt impact does not reduce general HP.");
        });
    }

    [Test]
    public async Task NativeCombatHotkeyUpdatesOriginalLeftTile()
    {
        string ExpectedTexture(bool active) =>
            active ? "/Textures/Rockhill/Hud/redmoon/combat1.png" : "/Textures/Rockhill/Hud/redmoon/combat0.png";

        void AssertTexture(bool active)
        {
            var screen = Client.ResolveDependency<IUserInterfaceManager>().ActiveScreen!;
            var host = screen is SeparatedChatGameScreen ? screen.FindControl<LayoutContainer>("WorldAndRail") : screen;
            var rail = host.Children.OfType<RockhillRail>().Single();
            var modes = rail.FindControl<LayoutContainer>("Modes");
            var tile = modes.Children.Single(control => control.Name == "Mode_combat");
            var icon = tile.Children.OfType<TextureRect>().Single().Texture;
            var resources = Client.ResolveDependency<IResourceCache>();
            Assert.That(icon, Is.SameAs(resources.GetResource<TextureResource>(ExpectedTexture(active)).Texture));
        }

        await SetCombatMode(false);
        await RunTicks(12);
        await Client.WaitAssertion(() => AssertTexture(false));
        await PressKey(ContentKeyFunctions.Hotbar1);
        await RunTicks(15);
        await Server.WaitAssertion(() => Assert.That(IsInCombatMode(), Is.True));
        await Client.WaitAssertion(() => AssertTexture(true));
        await SetCombatMode(false);
        await RunTicks(12);
        await Client.WaitAssertion(() => AssertTexture(false));
    }

    [Test]
    public async Task BloodCollapseIsIndependentAndOtherSpeciesKeepVanillaThresholds()
    {
        await Server.WaitAssertion(() =>
        {
            var dwarf = SEntMan.SpawnAttachedTo("MobDwarf", SEntMan.GetCoordinates(TargetCoords));
            Assert.That(SEntMan.HasComponent<RockhillVitalityComponent>(dwarf), Is.False);
            Server.System<DamageableSystem>().ChangeDamage(dwarf, Pack("Blunt", 105), ignoreResistances: true, ignoreGlobalModifiers: true);
            Assert.That(State(dwarf), Is.EqualTo(MobState.Critical));

            var blood = Server.System<BloodstreamSystem>();
            Server.System<DamageableSystem>().ChangeDamage(SPlayer, Pack("Slash", 15), ignoreResistances: true, ignoreGlobalModifiers: true);
            Assert.That(SEntMan.GetComponent<BloodstreamComponent>(SPlayer).BleedAmount, Is.GreaterThan(0f));
            Assert.That(Vital(SPlayer).Health.Float(), Is.EqualTo(100f));

            Assert.That(blood.TryRegulateBloodLevel(SPlayer, 500, referenceFactor: 0.10f), Is.True);
            Server.System<MobThresholdSystem>().VerifyThresholds(SPlayer);
            Assert.That(blood.GetBloodLevel(SPlayer), Is.LessThan(122f / 560f));
            Assert.That(State(SPlayer), Is.EqualTo(MobState.Critical));
            Assert.That(Vital(SPlayer).Health.Float(), Is.EqualTo(100f), "Blood collapse isn't a second HP subtraction.");
            blood.TryRegulateBloodLevel(SPlayer, 500);
            Server.System<MobThresholdSystem>().VerifyThresholds(SPlayer);
            Assert.That(State(SPlayer), Is.EqualTo(MobState.Alive));
        });
    }
}
