using System.Linq;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Examine;
using Content.Shared.Rockhill;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillArmorExamineTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [Test]
    public void ExactNativeGradeBoundariesAndColors()
    {
        var expected = new (int From, int To, string Grade, string Color)[]
        {
            (0, 0, "F", "#f81a1a"),
            (1, 19, "D", "#680d0d"),
            (20, 39, "D+", "#753e11"),
            (40, 49, "C", "#c0a739"),
            (50, 59, "C+", "#e3e63c"),
            (60, 69, "B", "#425c33"),
            (70, 79, "B+", "#1a9c00"),
            (80, 89, "A", "#0fe021"),
            (90, 99, "A+", "#ffffff"),
            (100, 100, "S", "#339dff"),
        };

        foreach (var (from, to, grade, color) in expected)
        {
            for (var rating = from; rating <= to; rating++)
                Assert.That(RockhillArmorSystem.NativeRating(rating), Is.EqualTo((grade, color)), $"Rating {rating}");
        }

        Assert.That(RockhillArmorSystem.NativeRating(-1).Grade, Is.EqualTo("?"));
        Assert.That(RockhillArmorSystem.NativeRating(101).Grade, Is.EqualTo("?"));
    }

    [Test]
    public async Task RealArmorDisplaysNativeRatingsClassAndCondition()
    {
        await Server.WaitAssertion(() =>
        {
            var coords = SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates;
            var examine = Server.System<ExamineSystemShared>();
            foreach (var (prototype, armorClass, classLoc, blunt, slash, stab, integrity) in new[]
            {
                ("RockhillArmorHalfPlate", RockhillArmorClass.Heavy, "rockhill-armor-class-heavy", 80, 100, 80, 500),
                ("RockhillNasalHelmet", RockhillArmorClass.Light, "rockhill-armor-class-light", 90, 100, 80, 200),
            })
            {
                var item = SEntMan.SpawnAttachedTo(prototype, coords);
                var armor = SEntMan.GetComponent<RockhillArmorComponent>(item);
                Assert.That(armor.ArmorClass, Is.EqualTo(armorClass));
                Assert.That((armor.Blunt, armor.Slash, armor.Stab), Is.EqualTo((blunt, slash, stab)));
                Assert.That(armor.MaxIntegrity, Is.EqualTo(integrity));

                var message = examine.GetExamineText(item, SPlayer);
                var plain = message.ToString();
                Assert.That(plain, Does.Contain(Loc.GetString(classLoc)));
                Assert.That(plain, Does.Contain(Loc.GetString("rockhill-armor-condition",
                    ("current", integrity), ("maximum", integrity))));
                foreach (var rating in new[] { blunt, slash, stab })
                {
                    var (grade, color) = RockhillArmorSystem.NativeRating(rating);
                    Assert.That(plain, Does.Contain($"({grade})"));
                    Assert.That(message.Any(n => n.Name == "color" && n.Value.ColorValue == Color.FromHex(color)),
                        Is.True, $"Native color for {rating}");
                }
            }
        });
    }
}
