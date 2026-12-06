using Microsoft.Xna.Framework;
using Pixel_Simulations.Data;

namespace Pixel_Simulations
{
    // ==========================================================
    // 1. PRIMARY GAME ACTION COMMANDS
    // ==========================================================
    public struct PlaceAutoTileGameCommand : ICommand
    {
        public Point TargetCell;
        public AutoTileRuleset Ruleset;
        public ItemStack SourceStack;
        public NewPlayer Player;
    }

    public struct PlacePhysicalItemGameCommand : ICommand
    {
        public int ItemID;
        public Vector2 WorldPosition;
        public PhysicalItemDefinition PhysicalDef;
        public ItemStack SourceStack;
    }

    public struct RemovePlacedItemGameCommand : ICommand
    {
        public PlacedItemObject PlacedItem;
        public bool RefundToPlayer;
    }

    public struct TillSoilGameCommand : ICommand
    {
        public Point TargetCell;
        public ItemDefinition ToolItem;
    }

    public struct WaterSoilGameCommand : ICommand
    {
        public Point TargetCell;
        public ItemDefinition ToolItem;
    }

    public struct PlantSeedGameCommand : ICommand
    {
        public Point TargetCell;
        public Vector2 SnapPosition;
        public PlantDefinition PlantDef;
        public ItemStack SeedStack;
        public NewPlayer Player;
    }

    public struct HarvestPlantGameCommand : ICommand
    {
        public PlantInstance Plant;
        public NewPlayer Player;
    }

    public struct GrowPlantGameCommand : ICommand
    {
        public PlantInstance Plant;
        public int NextStageIndex;
    }

    public struct SpawnForageGameCommand : ICommand
    {
        public PlantDefinition PlantDef;
        public Vector2 WorldPosition;
        public Point SoilCell;
        public int StartingStage;
    }

    public struct RemovePlantGameCommand : ICommand
    {
        public PlantInstance Plant;
    }

    public struct ChopObjectGameCommand : ICommand
    {
        public GameEntity TargetEntity;
        public ItemDefinition ToolItem;
        public NewPlayer Player;
    }

    public struct MineObjectGameCommand : ICommand
    {
        public GameEntity TargetEntity;
        public ItemDefinition ToolItem;
        public NewPlayer Player;
    }

    public struct DigObjectGameCommand : ICommand
    {
        public GameEntity TargetEntity;
        public ItemDefinition ToolItem;
        public NewPlayer Player;
    }

    // ==========================================================
    // 2. GRANULAR AUDIO & FEEDBACK EVENT COMMANDS
    // ==========================================================
    public struct TreeHitGameCommand : ICommand
    {
        public GameEntity Entity;
        public ItemDefinition Tool;
        public Vector2 Position;
        public int RemainingHealth;
    }

    public struct TreeFellGameCommand : ICommand
    {
        public GameEntity Entity;
        public ItemDefinition Tool;
        public Vector2 Position;
        public float Direction; // +1.0 Right, -1.0 Left
    }

    public struct TreeImpactGameCommand : ICommand
    {
        public GameEntity Entity;
        public Vector2 Position;
    }

    public struct RockHitGameCommand : ICommand
    {
        public GameEntity Entity;
        public ItemDefinition Tool;
        public Vector2 Position;
        public int RemainingHealth;
    }

    public struct RockBrokenGameCommand : ICommand
    {
        public GameEntity Entity;
        public ItemDefinition Tool;
        public Vector2 Position;
    }

    public struct SoilTilledGameCommand : ICommand
    {
        public Point Cell;
        public Vector2 WorldPosition;
    }

    public struct SoilWateredGameCommand : ICommand
    {
        public Point Cell;
        public Vector2 WorldPosition;
    }

    public struct SeedPlantedGameCommand : ICommand
    {
        public Point Cell;
        public Vector2 WorldPosition;
        public PlantDefinition PlantDef;
    }

    public struct PlantHarvestedGameCommand : ICommand
    {
        public PlantInstance Plant;
        public Vector2 WorldPosition;
    }

    public struct ItemPlacedGameCommand : ICommand
    {
        public int ItemID;
        public Vector2 WorldPosition;
    }

    public struct DoorwayUsedGameCommand : ICommand
    {
        public Vector2 Position;
        public bool Entering;
    }
}