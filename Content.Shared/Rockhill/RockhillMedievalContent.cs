using System.Collections.Generic;
using Content.Shared.Roles;
using Robust.Shared.Prototypes;

namespace Content.Shared.Rockhill;

/// <summary>Ordinary gameplay progression in the medieval server profile; prototypes still exist for Dev/admin.</summary>
public static class RockhillMedievalContent
{
    public static readonly ProtoId<StartingGearPrototype> StartingGear = "RockhillMedievalPassengerGear";

    // Allow only stock recipes with a period-appropriate result and a useful role on the test map.
    // Each new candidate must be reviewed explicitly, rather than trusting recipe category or name.
    private static readonly HashSet<string> ConstructionRecipes = new(StringComparer.Ordinal)
    {
        "ChairWood", "ChairWoodBench", "TableWood", "TableCounterWood", "ShelfWood", "ShelfRWood",
        "WoodWall", "WoodDoor", "FenceWood", "FenceWoodEnd", "FenceWoodCorner", "FenceWoodTJunction", "FenceWoodGate",
        "FenceWoodSmall", "FenceWoodEndSmall", "FenceWoodCornerSmall", "FenceWoodTJunctionSmall", "FenceWoodGateSmall",
        "LightTorch", "Bonfire", "ImprovisedBow", "ImprovisedArrow", "ClothingBeltQuiver", "SpearBone",
    };

    public static bool AllowsConstruction(bool medieval, string id) => !medieval || ConstructionRecipes.Contains(id);
}
