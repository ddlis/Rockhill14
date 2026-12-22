using System.Linq;
using Robust.Shared.Audio.Components;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.Rockhill;
using Content.Shared.CombatMode;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Inventory;
using Content.Shared.Rockhill;
using Content.Shared.Weapons.Melee;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillArmorTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    private static DamageSpecifier Hit(string type, int amount) => new()
    {
        DamageDict = { [type] = FixedPoint2.New(amount) },
    };

    [Test]
    public async Task NativeCoverageWearPenetrationAndBreakage()
    {
        await Server.WaitAssertion(() =>
        {
            var coords = SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates;
            var plate = SEntMan.SpawnAttachedTo("RockhillArmorHalfPlate", coords);
            var hat = SEntMan.SpawnAttachedTo("RockhillNasalHelmet", coords);
            var mace = SEntMan.SpawnAttachedTo("RockhillIronMace", coords);
            var inventory = Server.System<InventorySystem>();
            var armor = Server.System<RockhillArmorSystem>();
            var plateState = SEntMan.GetComponent<RockhillArmorComponent>(plate);
            var hatState = SEntMan.GetComponent<RockhillArmorComponent>(hat);
            var anatomy = Server.System<RockhillVitalitySystem>();
            Assert.That(plateState.Integrity, Is.EqualTo(FixedPoint2.New(500)));
            Assert.That(hatState.Integrity, Is.EqualTo(FixedPoint2.New(200)));

            FixedPoint2 Damage(RockhillHitZone zone, int value, string type = "Blunt",
                RockhillBoneAttack attack = RockhillBoneAttack.Blunt, bool bypass = false) =>
                armor.ApplyScopedHit(SPlayer, mace, zone, attack, Hit(type, value), bypass).GetTotal();

            // Merely carrying an item never protects.
            Assert.That(Damage(RockhillHitZone.Chest, 20), Is.EqualTo(FixedPoint2.New(20)));
            Assert.That(inventory.TryEquip(SPlayer, plate, "outerClothing", silent: true), Is.True);
            Assert.That(inventory.TryEquip(SPlayer, hat, "head", silent: true), Is.True);

            // Native Redmoon chooses the matching armor, takes raw wear and subtracts a flat rating
            // (half-plate's 80, less mace strike penetration 15). An ordinary 20 hit is stopped.
            Assert.That(Damage(RockhillHitZone.Chest, 20), Is.EqualTo(FixedPoint2.Zero));
            Assert.That(plateState.Integrity, Is.EqualTo(FixedPoint2.New(480)));
            Assert.That(hatState.Integrity, Is.EqualTo(FixedPoint2.New(200)));
            Assert.That(Damage(RockhillHitZone.LeftArm, 100), Is.EqualTo(FixedPoint2.New(35)));
            Assert.That(Damage(RockhillHitZone.Stomach, 30, "Slash", RockhillBoneAttack.Chop), Is.EqualTo(FixedPoint2.Zero));
            Assert.That(plateState.Integrity, Is.EqualTo(FixedPoint2.New(350)));
            // Smash has the native 80 penetration, therefore plate absorbs no direct blunt damage from it.
            Assert.That(Damage(RockhillHitZone.Chest, 33, attack: RockhillBoneAttack.Smash), Is.EqualTo(FixedPoint2.New(33)));
            Assert.That(plateState.Integrity, Is.EqualTo(FixedPoint2.New(317)));

            // Helmet protects scalp, but leaves precise eyes, jaw and neck exposed.
            Assert.That(Damage(RockhillHitZone.Skull, 20), Is.EqualTo(FixedPoint2.Zero));
            Assert.That(Damage(RockhillHitZone.LeftEye, 20), Is.EqualTo(FixedPoint2.New(20)));
            Assert.That(Damage(RockhillHitZone.Jaw, 20), Is.EqualTo(FixedPoint2.New(20)));
            Assert.That(Damage(RockhillHitZone.Neck, 20), Is.EqualTo(FixedPoint2.New(20)));
            Assert.That(Damage(RockhillHitZone.RightLeg, 20), Is.EqualTo(FixedPoint2.New(20)));
            Assert.That(Damage(RockhillHitZone.Head, 20, bypass: true), Is.EqualTo(FixedPoint2.New(20)));
            Assert.That(Damage(RockhillHitZone.Head, 20, "Heat"), Is.EqualTo(FixedPoint2.New(20)));
            Assert.That(hatState.Integrity, Is.EqualTo(FixedPoint2.New(180)));
            Assert.That(anatomy.HasBoneCriticalGuard(SPlayer, RockhillHitZone.Head, RockhillBoneAttack.Blunt), Is.True);
            Assert.That(anatomy.HasBoneCriticalGuard(SPlayer, RockhillHitZone.Jaw, RockhillBoneAttack.Blunt), Is.False);

            // Original clothes break when integrity reaches 10%; the hit crossing that threshold still
            // receives pre-impact protection. Broken gear remains present, loses both guards and future wear.
            Assert.That(Damage(RockhillHitZone.Head, 160), Is.EqualTo(FixedPoint2.New(85)));
            Assert.That(hatState.Integrity, Is.EqualTo(FixedPoint2.New(20)));
            Assert.That(hatState.Broken, Is.True);
            Assert.That(anatomy.HasBoneCriticalGuard(SPlayer, RockhillHitZone.Head, RockhillBoneAttack.Blunt), Is.False);
            Assert.That(Damage(RockhillHitZone.Head, 20), Is.EqualTo(FixedPoint2.New(20)));
            Assert.That(hatState.Integrity, Is.EqualTo(FixedPoint2.New(20)));
            Assert.That(inventory.TryGetSlotEntity(SPlayer, "head", out var stillWorn), Is.True);
            Assert.That(stillWorn, Is.EqualTo(hat));

            Assert.That(inventory.TryUnequip(SPlayer, "outerClothing", out _, force: true), Is.True);
            Assert.That(Damage(RockhillHitZone.Chest, 20), Is.EqualTo(FixedPoint2.New(20)));
            Assert.That(plateState.Integrity, Is.EqualTo(FixedPoint2.New(317)));
        });
    }

    [Test]
    public async Task ActualMeleeAttackUsesArmorBeforeLocalizedDamage()
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        await PlaceInHands("RockhillIronMace");
        await RunSeconds(2);
        await Server.WaitAssertion(() =>
        {
            var victim = STarget!.Value;
            var coord = SEntMan.GetComponent<TransformComponent>(victim).Coordinates;
            var plate = SEntMan.SpawnAttachedTo("RockhillArmorHalfPlate", coord);
            var inventory = Server.System<InventorySystem>();
            Assert.That(inventory.TryEquip(victim, plate, "outerClothing", silent: true), Is.True);
            Server.System<SharedCombatModeSystem>().SetInCombatMode(SPlayer, true);
            SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer).Aim = RockhillHitZone.Chest;
            var melee = Server.System<SharedMeleeWeaponSystem>();
            var damage = Server.System<DamageableSystem>();
            var previous = damage.GetAllDamage(victim).GetTotal();
            Assert.That(melee.TryGetWeapon(SPlayer, out var item, out var weapon), Is.True);
            Assert.That(melee.AttemptLightAttack(SPlayer, item, weapon!, victim), Is.True);
            Assert.That(damage.GetAllDamage(victim).GetTotal() - previous, Is.EqualTo(FixedPoint2.Zero));
            Assert.That(SEntMan.GetComponent<RockhillArmorComponent>(plate).Integrity, Is.EqualTo(FixedPoint2.New(480)));

            var sounds = SEntMan.EntityQuery<AudioComponent>().Select(audio => (audio.FileName, audio.ExcludedEntity)).ToArray();
            Assert.That(sounds.Count(sound => sound.FileName.Contains("/Audio/Rockhill/plate-hit-blunt-")), Is.EqualTo(1));
            Assert.That(sounds.Single(sound => sound.FileName.Contains("/Audio/Rockhill/plate-hit-blunt-")).ExcludedEntity, Is.Null);
            Assert.That(sounds.Any(sound => sound.FileName.Contains("/Audio/Rockhill/iron-mace-hit-")), Is.False);
        });
    }

    [Test]
    public async Task ArmorSoundUsesNativeAttackClassAndOnlyIntactCoveredHits()
    {
        await Server.WaitAssertion(() =>
        {
            var coords = SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates;
            var helm = SEntMan.SpawnAttachedTo("RockhillNasalHelmet", coords);
            var inventory = Server.System<InventorySystem>();
            var armor = Server.System<RockhillArmorSystem>();
            Assert.That(inventory.TryEquip(SPlayer, helm, "head", silent: true), Is.True);

            string? Sound(RockhillHitZone zone, RockhillBoneAttack attack, string type, int amount)
            {
                armor.ApplyScopedHit(SPlayer, SPlayer, zone, attack, Hit(type, amount), out var impact);
                return impact;
            }

            Assert.That(Sound(RockhillHitZone.Head, RockhillBoneAttack.Chop, "Slash", 1), Is.EqualTo("RockhillPlateHitSlash"));
            Assert.That(Sound(RockhillHitZone.Head, RockhillBoneAttack.Stab, "Piercing", 1), Is.EqualTo("RockhillPlateHitStab"));
            Assert.That(Sound(RockhillHitZone.Head, RockhillBoneAttack.Blunt, "Blunt", 1), Is.EqualTo("RockhillPlateHitBlunt"));
            // Binding to native attack class instead of SS14 type: BITE is stab audio even for Slash damage.
            Assert.That(Sound(RockhillHitZone.Head, RockhillBoneAttack.Bite, "Slash", 1), Is.EqualTo("RockhillPlateHitStab"));
            Assert.That(Sound(RockhillHitZone.Head, RockhillBoneAttack.Blunt, "Piercing", 1), Is.EqualTo("RockhillPlateHitBlunt"));
            Assert.That(Sound(RockhillHitZone.Jaw, RockhillBoneAttack.Blunt, "Blunt", 5), Is.Null);
            Assert.That(Sound(RockhillHitZone.Head, RockhillBoneAttack.Blunt, "Blunt", 0), Is.Null);
            Assert.That(Sound(RockhillHitZone.Head, RockhillBoneAttack.Blunt, "Blunt", 190), Is.EqualTo("RockhillPlateHitBlunt"));
            Assert.That(Sound(RockhillHitZone.Head, RockhillBoneAttack.Blunt, "Blunt", 5), Is.Null);
        });
    }
}
