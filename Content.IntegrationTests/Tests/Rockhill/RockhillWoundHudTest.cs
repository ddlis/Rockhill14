using Content.Client.UserInterface.Systems.Rockhill;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Rockhill;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillWoundHudTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [TestCase(0, false, "redmoon-dam0")]
    [TestCase(9, false, "redmoon-dam0")]
    [TestCase(10, false, "redmoon-dam10")]
    [TestCase(87, false, "redmoon-dam80")]
    [TestCase(90, false, "redmoon-damelse")]
    [TestCase(0, true, "redmoon-damelse")]
    public void HeartUsesOriginalTenPointFrames(int damage, bool dead, string frame)
    {
        Assert.That(RockhillRail.HeartFrameForDamage(damage, dead), Is.EqualTo(frame));
    }

    [Test]
    public async Task CriticalHeartbeatAndWoundsUseNativeFramesAndTiming()
    {
        await Client.WaitAssertion(() =>
        {
            Assert.That(RockhillRail.HeartAnimationFrame("redmoon-dam60", 1.2), Is.Zero);
            foreach (var frame in new[] { "redmoon-dam70", "redmoon-dam80" })
            {
                Assert.That(RockhillRail.HeartAnimationFrame(frame, 0.99), Is.Zero);
                Assert.That(RockhillRail.HeartAnimationFrame(frame, 1), Is.EqualTo(1));
                Assert.That(RockhillRail.HeartAnimationFrame(frame, 1.1), Is.Zero);
                Assert.That(SelectArt($"{frame}-1").Size, Is.EqualTo(SelectArt(frame).Size));
            }

            for (var frame = 1; frame <= 3; frame++)
            {
                Assert.That(RockhillRail.HeartAnimationFrame("redmoon-damelse", 0.9 + frame * 0.1), Is.EqualTo(frame));
                Assert.That(SelectArt($"redmoon-damelse-{frame}").Size, Is.EqualTo(SelectArt("redmoon-damelse").Size));
            }
            Assert.That(RockhillRail.HeartAnimationFrame("redmoon-damelse", 1.3), Is.Zero);

            foreach (var sex in new[] { "m", "f" })
            {
                foreach (var part in new[] { "head", "chest", "l_arm", "r_arm", "l_leg", "r_leg" })
                {
                    var wound = SelectArt($"wounds/wound-{sex}-{part}");
                    Assert.That(wound.Width, Is.EqualTo(64), part);
                    Assert.That(wound.Height, Is.EqualTo(64), part);
                    var frameCount = part is "head" or "l_arm" ? 4 : 5;
                    Assert.That(RockhillWoundMarks.BleedFrameAt(frameCount, 0.49), Is.Zero);
                    Assert.That(RockhillWoundMarks.BleedFrameAt(frameCount, 0.50), Is.EqualTo(1));
                    Assert.That(RockhillWoundMarks.BleedFrameAt(frameCount, 0.60), Is.EqualTo(2));
                    Assert.That(RockhillWoundMarks.BleedFrameAt(frameCount, (frameCount + 4) / 10d), Is.Zero);
                    for (var frame = 0; frame < frameCount; frame++)
                        Assert.That(SelectArt($"wounds/bleed-{sex}-{part}-{frame}").Size, Is.EqualTo(wound.Size));
                }
            }
        });
    }

    [Test]
    public async Task LocalWoundsAndHeadTraumaUpdateSeparateOwnerOverlays()
    {
        RockhillRail? rail = null;
        RockhillWoundMarks? wounds = null;
        TextureRect? targeting = null;
        TextureRect? heart = null;
        Texture? selectedZone = null;
        try
        {
            await Client.WaitAssertion(() =>
            {
                rail = new RockhillRail();
                var body = rail.FindControl<TextureRect>("BodyIcon");
                wounds = rail.FindControl<RockhillWoundMarks>("BodyWounds");
                targeting = rail.FindControl<TextureRect>("BodyHighlight");
                heart = rail.FindControl<TextureRect>("HeartIcon");
                var hitboxes = rail.FindControl<LayoutContainer>("BodyZones");
                Assert.That(wounds.MouseFilter, Is.EqualTo(Control.MouseFilterMode.Ignore));
                Assert.That(wounds.GetPositionInParent(), Is.LessThan(targeting.GetPositionInParent()));
                Assert.That(wounds.GetPositionInParent(), Is.LessThan(hitboxes.GetPositionInParent()));
                rail.ConfigureViewport(new System.Numerics.Vector2(640, 350));
                Assert.That(wounds.GetValue<float>(LayoutContainer.MarginLeftProperty),
                    Is.EqualTo(body.GetValue<float>(LayoutContainer.MarginLeftProperty)).Within(0.01));
                Assert.That(wounds.GetValue<float>(LayoutContainer.MarginTopProperty),
                    Is.EqualTo(body.GetValue<float>(LayoutContainer.MarginTopProperty)).Within(0.01));
                selectedZone = SelectArt("m_r_arm");
                targeting.Texture = selectedZone;
                rail.UpdateHealth(CPlayer);
                Assert.That(wounds.Visible, Is.False);
                Assert.That(heart.Texture, Is.SameAs(SelectArt("redmoon-dam0")));
            });

            await Server.WaitAssertion(() => ApplyScopedDamage(RockhillHitZone.LeftArm, "Slash", 10));
            await RunTicks(8);
            await Client.WaitAssertion(() =>
            {
                rail!.UpdateHealth(CPlayer);
                Assert.That(wounds!.Visible, Is.True);
                Assert.That(wounds.WoundAt(RockhillHitZone.LeftArm),
                    Is.EqualTo(new RockhillWoundVisual(RockhillWoundKind.Cut, RockhillWoundSeverity.Minor)));
                Assert.That(wounds.WoundAt(RockhillHitZone.RightArm).Severity, Is.EqualTo(RockhillWoundSeverity.None));
                Assert.That(wounds.DisplayOpacityAt(RockhillHitZone.LeftArm), Is.EqualTo(51), "Native 2 × damage/capacity opacity.");
                Assert.That(wounds.DisplaysBleedingAt(RockhillHitZone.LeftArm), Is.True);
                Assert.That(wounds.DisplaysBleedingAt(RockhillHitZone.RightArm), Is.False);
                Assert.That(targeting!.Texture, Is.SameAs(selectedZone));
                Assert.That(heart!.Texture, Is.SameAs(SelectArt("redmoon-dam0")));
            });

            await Server.WaitAssertion(() =>
            {
                ApplyScopedDamage(RockhillHitZone.Head, "Blunt", 40);
                ApplyScopedDamage(RockhillHitZone.Neck, "Piercing", 10);
            });
            await RunTicks(8);
            await Client.WaitAssertion(() =>
            {
                rail!.UpdateHealth(CPlayer);
                var vitality = CEntMan.GetComponent<RockhillVitalityComponent>(CPlayer);
                Assert.That(vitality.Health.Float(), Is.EqualTo(100f), "A head bruise can change the heart without changing HP.");
                Assert.That(vitality.HeartDamage, Is.GreaterThanOrEqualTo(10));
                Assert.That(wounds!.WoundAt(RockhillHitZone.Head).Kind, Is.EqualTo(RockhillWoundKind.Bruise));
                Assert.That(vitality.IsBleedingAt(RockhillHitZone.Head), Is.False);
                Assert.That(vitality.IsBleedingAt(RockhillHitZone.Neck), Is.True);
                Assert.That(wounds.DisplayOpacityAt(RockhillHitZone.Head), Is.EqualTo(127));
                Assert.That(wounds.DisplayOpacityAt(RockhillHitZone.Neck), Is.Zero);
                Assert.That(wounds.DisplaysBleedingAt(RockhillHitZone.Head), Is.True);
                Assert.That(wounds.DisplaysBleedingAt(RockhillHitZone.Neck), Is.False);
                Assert.That(heart!.Texture, Is.SameAs(SelectArt(RockhillRail.HeartFrameForDamage(vitality.HeartDamage, false))));
                Assert.That(heart.Texture, Is.Not.SameAs(SelectArt("redmoon-dam0")));
                Assert.That(targeting!.Texture, Is.SameAs(selectedZone));
            });

            await Server.WaitAssertion(() => Server.System<DamageableSystem>().ClearAllDamage(SPlayer));
            await RunTicks(8);
            await Client.WaitAssertion(() =>
            {
                rail!.UpdateHealth(CPlayer);
                Assert.That(wounds!.Visible, Is.False);
                Assert.That(heart!.Texture, Is.SameAs(SelectArt("redmoon-dam0")));
                Assert.That(targeting!.Texture, Is.SameAs(selectedZone));
            });
        }
        finally
        {
            if (rail != null)
                await Client.WaitPost(rail.Dispose);
        }
    }

    private Texture SelectArt(string name) =>
        Client.ResolveDependency<IResourceCache>()
            .GetResource<TextureResource>($"/Textures/Rockhill/Hud/redmoon/{name}.png").Texture;

    private void ApplyScopedDamage(RockhillHitZone zone, string damage, int amount)
    {
        var vitality = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
        vitality.ScopedMeleeZone = zone;
        try
        {
            Server.System<DamageableSystem>().ChangeDamage(SPlayer,
                new DamageSpecifier { DamageDict = { [damage] = FixedPoint2.New(amount) } },
                ignoreResistances: true,
                ignoreGlobalModifiers: true);
        }
        finally
        {
            vitality.ScopedMeleeZone = null;
        }
    }
}
