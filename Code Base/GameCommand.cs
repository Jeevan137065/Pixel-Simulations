using Microsoft.Xna.Framework;
using Pixel_Simulations.Data;

namespace Pixel_Simulations
{
    // ==========================================================
    // GAME WORLD & PLAYER COMMAND CONTRACTS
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
        public PhysicalItemDefinition PhysicalDef ;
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
}