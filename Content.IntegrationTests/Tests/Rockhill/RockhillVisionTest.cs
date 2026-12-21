using System.Linq;
using System.Collections.Generic;
using Robust.Client.GameObjects;
using System.Numerics;
using Content.Client.Rockhill;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.Rockhill;
using Content.Shared.Body;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Mobs;
using Content.Shared.Rockhill;
using Robust.Shared.ContentPack;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Enums;
using Robust.Client.Graphics;
using Robust.Shared.Maths;
using Robust.Shared.Random;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillVisionTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [Test]
    public async Task StandingConeUsesOpaqueNativeAlphaAndAnatomicallyCorrectSides()
    {
        Assert.That(RockhillVisionOverlay.CanDrawCone(true, true, MobState.Alive, false, false), Is.True);
        Assert.That(RockhillVisionOverlay.CanDrawCone(true, true, MobState.Alive, true, false), Is.False);
        Assert.That(RockhillVisionOverlay.CanDrawCone(false, true, MobState.Alive, false, false), Is.False);
        Assert.That(RockhillVisionOverlay.CanDrawCone(true, false, MobState.Alive, false, false), Is.False);
        Assert.That(RockhillVisionOverlay.CanDrawCone(true, true, MobState.Critical, false, false), Is.False);
        Assert.That(RockhillVisionOverlay.SelectMask(RockhillEyeLoss.None, 10), Is.EqualTo(RockhillEyeLoss.None));
        Assert.That(RockhillVisionOverlay.SelectMask(RockhillEyeLoss.Left, 10), Is.EqualTo(RockhillEyeLoss.Left));
        Assert.That(RockhillVisionOverlay.SelectMask(RockhillEyeLoss.Right, 10), Is.EqualTo(RockhillEyeLoss.Right));
        Assert.That(RockhillVisionOverlay.SelectMask(RockhillEyeLoss.None, 4), Is.EqualTo(RockhillEyeLoss.Both));
        await Client.WaitAssertion(() =>
        {
            var overlays = Client.ResolveDependency<IOverlayManager>();
            Assert.That(overlays.GetOverlay<RockhillVisionOverlay>().Space, Is.EqualTo(OverlaySpace.ScreenSpace),
                "Only screen-space overlay draws carry a non-null viewport control.");
            var viewport = new UIBox2i((256, 0), (1536, 720));
            var source = RockhillVisionOverlay.NativeMaskSource(viewport, new Vector2(896f, 360f));
            Assert.That(source.Left, Is.Zero);
            Assert.That(source.Right, Is.EqualTo(480f));
            Assert.That(source.Top, Is.EqualTo(105f));
            Assert.That(source.Bottom, Is.EqualTo(375f));
            var resources = Client.ResolveDependency<IResourceManager>();
            Image<Rgba32> Read(string name)
            {
                using var stream = resources.ContentFileRead($"{RockhillVisionOverlay.ArtPath}{name}.png");
                return Image.Load<Rgba32>(stream);
            }
            using var baseMask = Read("combat_v-south");
            using var left = Read("left_v-south");
            using var right = Read("right_v-south");
            using var north = Read("combat_v-north");
            Assert.That(baseMask.Width, Is.EqualTo(480));
            Assert.That(baseMask[240, 25].A, Is.EqualTo(255), "Off-cone pixels are blocked, not merely shaded.");
            Assert.That(baseMask[240, 450].A, Is.Zero);
            Assert.That(north[240, 25].A, Is.Zero);
            Assert.That(north[240, 450].A, Is.EqualTo(255));
            Assert.That(left[430, 285].A, Is.EqualTo(255), "Facing south, the actor's left is screen-right.");
            Assert.That(left[50, 285].A, Is.Zero);
            Assert.That(right[430, 285].A, Is.Zero);
            Assert.That(right[50, 285].A, Is.EqualTo(255));
            var (sin, cos) = MathF.SinCos(MathF.PI / 4f);
            var rotated = RockhillVisionOverlay.MaskVertex(Vector2.Zero, new Vector2(0, 0), sin, cos);
            Assert.That(rotated.Position, Is.EqualTo(Vector2.Zero), "The viewport geometry is never rotated.");
            Assert.That(rotated.UV.X, Is.LessThan(0f), "An extreme diagonal samples the clamped source edge without a gap.");
            var (oppositeSin, oppositeCos) = MathF.SinCos(-MathF.PI / 4f);
            var opaqueCorner = RockhillVisionOverlay.MaskVertex(Vector2.Zero, Vector2.Zero, oppositeSin, oppositeCos);
            Assert.That(opaqueCorner.UV.Y, Is.GreaterThan(1f));
            var alpha = new byte[480 * 480];
            for (var y = 0; y < 480; y++)
            for (var x = 0; x < 480; x++)
                alpha[480 * y + x] = baseMask[x, y].A;
            Assert.That(RockhillVisionOverlay.BlockedAt(opaqueCorner.UV, alpha), Is.True);
            using var dim = Read("combat-south");
            Assert.That(dim[240, 25].A, Is.EqualTo(89), "The native rear dimming is separate from the opaque actor blocker.");
            Assert.That(dim[240, 450].A, Is.Zero);
            var anchor = RockhillVisionOverlay.MaskVertex(Vector2.One, new Vector2(240f), sin, cos);
            Assert.That(anchor.UV, Is.EqualTo(new Vector2(0.5f)));
        });
    }

    [Test]
    public async Task ConeTurnsQuicklyAlongShortestArc()
    {
        static float Rad(float degrees) => MathF.PI * degrees / 180f;
        Assert.That(RockhillVisionOverlay.StepFacing(0, Rad(90), 0.035f), Is.EqualTo(Rad(45)).Within(0.0001f));
        Assert.That(RockhillVisionOverlay.StepFacing(0, Rad(90), 0.07f), Is.EqualTo(Rad(90)).Within(0.0001f));
        Assert.That(RockhillVisionOverlay.StepFacing(Rad(170), Rad(-170), 0.01f), Is.LessThan(Rad(-170)));
        Assert.That(RockhillVisionOverlay.StepFacing(Rad(-170), Rad(170), 0.01f), Is.GreaterThan(Rad(170)));
        Assert.That(RockhillVisionOverlay.StepFacing(0, -MathF.PI, 0.035f), Is.EqualTo(Rad(45)).Within(0.0001f));
        await Task.CompletedTask;
    }

    [Test]
    public async Task ActorLayersAreRestoredEvenWhenViewportDrawFails()
    {
        await Client.WaitAssertion(() =>
        {
            var sprites = CEntMan.System<SpriteSystem>();
            var sprite = CEntMan.GetComponent<SpriteComponent>(CPlayer);
            var visibleLayers = sprite.LayerData.Where(layer => layer.Visible).ToArray();
            Assert.That(visibleLayers, Is.Not.Empty);
            var scoped = new List<SpriteComponent.Layer>(visibleLayers);
            Assert.Throws<InvalidOperationException>(() => RockhillVisionOverlay.RenderWithHiddenLayers(sprites, scoped,
                () =>
                {
                    Assert.That(visibleLayers.All(layer => !layer.Visible), Is.True);
                    throw new InvalidOperationException("Simulated failed viewport render");
                }));
            Assert.That(scoped, Is.Empty);
            Assert.That(visibleLayers.All(layer => layer.Visible), Is.True);
        });
    }

    [Test]
    public async Task PreciseCommittedStabCanDestroyOneEyeButAnOrdinaryHitDoesNot()
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        await PlaceInHands("Scalpel");
        await SetCombatMode(true);
        await Server.WaitAssertion(() =>
        {
            var body = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
            Assert.That(SMelee.TryGetWeapon(SPlayer, out var weapon, out var melee), Is.True);
            var originalDamage = melee!.Damage;
            try
            {
                body.Aim = RockhillHitZone.LeftEye;
                melee.Damage = new DamageSpecifier { DamageDict = { ["Blunt"] = 52 } };
                melee.NextAttack = TimeSpan.Zero;
                Assert.That(SMelee.AttemptLightAttack(SPlayer, weapon, melee, STarget!.Value), Is.True);
                Assert.That(SEntMan.HasComponent<RockhillVisionLossComponent>(STarget.Value), Is.False);

                melee.Damage = new DamageSpecifier { DamageDict = { ["Piercing"] = 55 } };
                var position = SEntMan.GetCoordinates(TargetCoords);
                var found = false;
                for (var seed = 0; seed < 50 && !found; seed++)
                {
                    var victim = SEntMan.SpawnAttachedTo("MobHuman", position);
                    Server.ResolveDependency<IRobustRandom>().SetSeed(seed);
                    melee.NextAttack = TimeSpan.Zero;
                    Assert.That(SMelee.AttemptLightAttack(SPlayer, weapon, melee, victim), Is.True);
                    if (SEntMan.TryGetComponent<RockhillVisionLossComponent>(victim, out var loss))
                    {
                        found = true;
                        Assert.That(loss.EyesLost, Is.EqualTo(RockhillEyeLoss.Left));
                        Assert.That(loss.IsBlind, Is.False);
                        Assert.That(FindEyes(victim), Is.Not.Null);
                        var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(victim);
                        Assert.That(anatomy.LocalArterialBleeding.ContainsKey(RockhillHitZone.LeftEye), Is.False,
                            "The exact same critical roll cannot award both wounds.");
                    }
                    SEntMan.DeleteEntity(victim);
                }
                Assert.That(found, Is.True, "A real eligible melee hit must reach the new persistent loss path.");
            }
            finally
            {
                melee.Damage = originalDamage;
            }
        });
    }

    [Test]
    public async Task BothSidesDropThePairedOrganAndInsertionRestoresOwnerVision()
    {
        await AddAtmosphere();
        var weapon = await PlaceInHands("Scalpel");
        EntityUid eye = default;
        await Server.WaitAssertion(() =>
        {
            eye = FindEyes(SPlayer)!.Value;
            var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
            var injuries = Server.System<RockhillEyeLossSystem>();
            var dealt = new DamageSpecifier { DamageDict = { ["Piercing"] = 30 } };

            anatomy.ScopedMeleeZone = RockhillHitZone.RightEye;
            Assert.That(injuries.ApplyCommittedEyeInjury(SPlayer, ToServer(weapon), anatomy,
                RockhillHitZone.RightEye, dealt, roll: 0f, pickEyeFirst: true), Is.True);
            Assert.That(FindEyes(SPlayer), Is.EqualTo(eye));
            Assert.That(SEntMan.GetComponent<RockhillVisionLossComponent>(SPlayer).EyesLost, Is.EqualTo(RockhillEyeLoss.Right));
            Assert.That(injuries.ApplyCommittedEyeInjury(SPlayer, ToServer(weapon), anatomy,
                RockhillHitZone.RightEye, dealt, roll: 0f, pickEyeFirst: true), Is.False);
            Assert.That(SEntMan.GetComponent<RockhillVisionLossComponent>(SPlayer).EyesLost, Is.EqualTo(RockhillEyeLoss.Right));

            anatomy.ScopedMeleeZone = RockhillHitZone.LeftEye;
            Assert.That(injuries.ApplyCommittedEyeInjury(SPlayer, ToServer(weapon), anatomy,
                RockhillHitZone.LeftEye, dealt, roll: 0f, pickEyeFirst: true), Is.True);
            anatomy.ScopedMeleeZone = null;
            Assert.That(FindEyes(SPlayer), Is.Null);
            Assert.That(SEntMan.EntityExists(eye), Is.True, "Both wounds drop the real paired organ rather than deleting it.");
            Assert.That(SEntMan.GetComponent<RockhillVisionLossComponent>(SPlayer).IsBlind, Is.True);
        });
        await RunTicks(8);
        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.GetComponent<RockhillVisionLossComponent>(CPlayer).IsBlind, Is.True));

        await Server.WaitAssertion(() =>
        {
            var container = Server.System<SharedContainerSystem>().GetContainer(SPlayer, BodyComponent.ContainerID);
            Assert.That(Server.System<SharedContainerSystem>().Insert(eye, container), Is.True);
            Assert.That(SEntMan.GetComponent<RockhillVisionLossComponent>(SPlayer).IsBlind, Is.False);
            Assert.That(SEntMan.GetComponent<RockhillVisionLossComponent>(SPlayer).EyesLost, Is.EqualTo(RockhillEyeLoss.None));
        });
        await RunTicks(8);
        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.GetComponent<RockhillVisionLossComponent>(CPlayer).IsBlind, Is.False));
    }

    private EntityUid? FindEyes(EntityUid owner) => Server.System<BodySystem>().EnumerateOrgans<OrganComponent>(owner)
        .Where(x => x.Comp1.Category == "Eyes").Select(x => (EntityUid?) x.Owner).SingleOrDefault();
}
