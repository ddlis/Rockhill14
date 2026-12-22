using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.Atmos.EntitySystems;
using Content.Server.GameTicking;
using Content.Shared.Atmos;
using Content.Shared.Gravity;
using Content.Shared.Light.Components;
using Content.Shared.Maps;
using Content.Shared.Spawners.Components;
using Content.Shared.Station.Components;
using Robust.Server.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillRogueTestMapTest : InteractionTest
{
    [Test]
    public async Task LoadsEntireRogueTestAsASeparateBreathableStation()
    {
        MapId id = default;
        EntityUid grid = default;
        await Server.WaitAssertion(() =>
        {
            var prototypes = Server.ResolveDependency<IPrototypeManager>();
            var source = prototypes.Index<GameMapPrototype>("RockhillRogueTest");
            Assert.That(source.MapPath.ToString(), Is.EqualTo("/Maps/Rockhill/roguetest.yml"));
            Assert.That(prototypes.Index<GameMapPrototype>("Dev").MapPath.ToString(), Is.EqualTo("/Maps/Test/dev_map.yml"));
            Assert.That(prototypes.Index<GameMapPoolPrototype>("DefaultMapPool").Maps, Does.Not.Contain(new ProtoId<GameMapPrototype>(source.ID)));

            var maps = Server.System<SharedMapSystem>();
            var found = Server.System<ServerGameTicker>().LoadGameMap(source, out id);
            Assert.That(found, Has.Count.EqualTo(1));
            grid = found.Single();
            maps.InitializeMap(id);
            var mapLight = SEntMan.GetComponent<MapLightComponent>(maps.GetMap(id));
            Assert.That(mapLight.AmbientLightColor, Is.EqualTo(Color.FromHex("#FFFFFFFF")),
                "The explicit Roguetest ambient must survive round map loading.");

            Assert.That(SEntMan.GetComponent<StationMemberComponent>(grid).Station, Is.Not.EqualTo(EntityUid.Invalid));
            var gravity = SEntMan.GetComponent<GravityComponent>(grid);
            Assert.That(gravity.Enabled && gravity.Inherent, Is.True);
            var gridComp = SEntMan.GetComponent<MapGridComponent>(grid);
            var tileDefs = Server.ResolveDependency<ITileDefinitionManager>();
            string TileAt(int x, int y) => tileDefs[maps.GetTileRef(grid, gridComp, new Vector2i(x - 1, y - 1)).Tile.TypeId].ID;
            Assert.That(TileAt(11, 44), Does.StartWith("RockhillRogueTestTileRoad"));
            Assert.That(TileAt(18, 39), Does.StartWith("RockhillRogueTestTileCobble"));
            Assert.That(TileAt(1, 1), Is.EqualTo("Space"));
            Assert.That(TileAt(254, 254), Is.EqualTo("Space"));
            Assert.That(maps.GetAllTiles(grid, gridComp).Count(), Is.EqualTo(1265));

            var points = SEntMan.EntityQuery<SpawnPointComponent, TransformComponent>()
                .Where(e => e.Item2.GridUid == grid).ToArray();
            Assert.That(points.Count(e => e.Item1.SpawnType == SpawnPointType.LateJoin), Is.EqualTo(9));
            Assert.That(points.Count(e => e.Item1.SpawnType == SpawnPointType.Job), Is.EqualTo(9));
            Assert.That(points.Any(e => e.Item2.Coordinates.Position == new Vector2(10.5f, 26.5f)), Is.True);

            var actors = SEntMan.EntityQuery<MetaDataComponent, TransformComponent>()
                .Where(e => e.Item2.GridUid == grid).ToArray();
            Assert.That(actors.Count(e => e.Item1.EntityPrototype?.ID == "RockhillRogueTestWallMossStone"), Is.EqualTo(32));
            Assert.That(actors.Any(e => e.Item1.EntityPrototype?.ID == "RockhillRogueTestWallMossStone" &&
                e.Item2.Coordinates.Position == new Vector2(18.5f, 30.5f) &&
                SEntMan.GetComponent<PhysicsComponent>(e.Item1.Owner).CanCollide), Is.True);
            Assert.That(actors.Count(e => e.Item1.EntityPrototype?.ID == "RockhillNasalHelmet" &&
                e.Item2.Coordinates.Position == new Vector2(10.5f, 34.5f)), Is.EqualTo(3));
            Assert.That(actors.Count(e => e.Item1.EntityPrototype?.ID == "RockhillArmorHalfPlate" &&
                e.Item2.Coordinates.Position == new Vector2(12.5f, 40.5f)), Is.EqualTo(4));
            var bedrock = actors.Where(e => e.Item1.EntityPrototype?.ID == "RockhillRogueTestWallBedrock").ToArray();
            Assert.That(bedrock, Has.Length.EqualTo(241));
            Assert.That(bedrock.All(e => SEntMan.GetComponent<PhysicsComponent>(e.Item1.Owner).CanCollide), Is.True);

            var mapLights = actors.Where(e => SEntMan.HasComponent<PointLightComponent>(e.Item1.Owner)).ToArray();
            Assert.That(mapLights, Has.Length.EqualTo(22));
            Assert.That(mapLights.Count(e => e.Item1.EntityPrototype?.ID == "RockhillRogueTestPropBrazier"), Is.EqualTo(14));
            Assert.That(mapLights.Count(e => e.Item1.EntityPrototype?.ID == "RockhillRogueTestPropForge"), Is.EqualTo(2));
            Assert.That(mapLights.Count(e => e.Item1.EntityPrototype?.ID == "RockhillRogueTestPropSmelter"), Is.EqualTo(3));
            Assert.That(mapLights.Count(e => e.Item1.EntityPrototype?.ID == "RockhillRogueTestPropGreatSmelter"), Is.EqualTo(3));
            foreach (var (metadata, _) in mapLights)
            {
                var light = SEntMan.GetComponent<PointLightComponent>(metadata.Owner);
                Assert.That(light.AddToTree && light.Enabled && light.CastShadows, Is.True);
                Assert.That(light.Color, Is.EqualTo(Color.FromHex("#F9AD80")));
                Assert.That(light.Radius, Is.EqualTo(5f));
                Assert.That(light.Energy, Is.InRange(2f, 2.25f));
            }

            var stockTorch = SEntMan.SpawnAttachedTo("Torch", new EntityCoordinates(grid, new Vector2(10.5f, 26.5f)));
            Assert.That(SEntMan.GetComponent<PointLightComponent>(stockTorch).Enabled, Is.False);
            SEntMan.DeleteEntity(stockTorch);

            Assert.That(actors.Count(e => e.Item1.EntityPrototype?.ID == "RockhillRogueTestPropAnvil"), Is.EqualTo(2));
            Assert.That(actors.Any(e => e.Item1.EntityPrototype?.ID == "RockhillRogueTestPropAnvil" &&
                e.Item2.Coordinates.Position == new Vector2(12.5f, 48.5f)), Is.True);
            Assert.That(actors.Any(e => e.Item1.EntityPrototype?.ID == "RockhillRogueTestDisplayCrossbow"), Is.True);
            Assert.That(actors.Count(e => e.Item1.EntityPrototype?.ID == "RockhillRogueTestDisplayHealthPotion"), Is.EqualTo(7));
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<ImplicitRoofComponent>(grid), Is.False, "An implicit roof would mask the ambient on every tile.");
            Assert.That(SEntMan.GetComponent<RoofComponent>(grid).Data, Is.Empty);
            var coordinates = new EntityCoordinates(grid, new Vector2(10.5f, 26.5f));
            var marker = SEntMan.SpawnAttachedTo(null, coordinates);
            var atmos = Server.System<AtmosphereSystem>();
            var air = atmos.GetTileMixture(marker);
            Assert.That(air, Is.Not.Null);
            Assert.That(air!.GetMoles(Gas.Oxygen), Is.GreaterThan(18f));
            Assert.That(air.Pressure, Is.InRange(80f, 120f));
            SEntMan.DeleteEntity(marker);
            Server.System<SharedMapSystem>().DeleteMap(id);
        });
    }
}
