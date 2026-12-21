using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Examine;
using Content.Shared.Rockhill;
using System.Numerics;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillWeaponConditionTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [Test]
    public async Task IronMaceExamineReadsActualItemConditionAtDetailsRange()
    {
        await Server.WaitAssertion(() =>
        {
            var near = SEntMan.GetCoordinates(TargetCoords);
            var item = SEntMan.SpawnAtPosition("RockhillIronMace", near);
            var far = SEntMan.SpawnAtPosition("RockhillIronMace", near.Offset(new Vector2(10, 0)));
            var examine = Server.System<ExamineSystemShared>();
            var damage = Server.System<DamageableSystem>();
            var condition = SEntMan.GetComponent<RockhillWeaponConditionComponent>(item);
            Assert.That(condition.MaxIntegrity, Is.EqualTo(200));
            Assert.That(examine.IsInDetailsRange(SPlayer, item), Is.True);
            Assert.That(examine.IsInDetailsRange(SPlayer, far), Is.False);

            string Read() => examine.GetExamineText(item, SPlayer).ToString();
            string Durability(int percentage) => Loc.GetString("rockhill-weapon-condition", ("percent", percentage));

            Assert.That(Read(), Does.Contain(Durability(100)));
            Assert.That(Read(), Does.Contain(Loc.GetString("rockhill-weapon-balance-heavy")));
            Assert.That(Read(), Does.Contain(Loc.GetString("rockhill-weapon-two-handed")));
            Assert.That(Read(), Does.Contain(Loc.GetString("rockhill-weapon-native-reference", ("strength", 7), ("defense", 2))));
            Assert.That(examine.GetExamineText(far, SPlayer).ToString(), Does.Not.Contain(Durability(100)));
            damage.ChangeDamage(item, new DamageSpecifier { DamageDict = { ["Blunt"] = 50 } });
            Assert.That(Read(), Does.Contain(Durability(75)));
            damage.ChangeDamage(item, new DamageSpecifier { DamageDict = { ["Blunt"] = 200 } });
            Assert.That(Read(), Does.Contain(Durability(0)));
            Assert.That(SEntMan.EntityExists(item), Is.True);
        });
    }
}
