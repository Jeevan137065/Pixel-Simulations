using Microsoft.Xna.Framework;
using MonoGame.Extended;
using Pixel_Simulations.Data;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Pixel_Simulations
{
    public class InteractionEngine
    {
        private readonly GameState _state;
        private readonly EntityManager _entityManager;
        private readonly EventBus _bus;

        public const int TILE_TILLED_DIRT = 2;
        public const int TILE_WATERED_DIRT = 3;

        public InteractionEngine(GameState state, EntityManager entityManager, EventBus bus)
        {
            _state = state;
            _entityManager = entityManager;
            _bus = bus;
        }

        // ==============================================================
        // 1. EXACT BOUNDING BOX & SPATIAL HELPERS
        // ==============================================================
        public RectangleF GetPlantBounds(PlantInstance plant)
        {
            var def = _state.plantManager.GetPlant(plant.PlantID);
            float w = (def != null ? def.CellWidth : 1) * 16f;
            float h = (def != null ? def.CellHeight : 1) * 16f;

            // Position is bottom-center (Feet contact)
            return new RectangleF(plant.Position.X - (w / 2f), plant.Position.Y - h, w, h);
        }

        public PlantInstance FindPlantAt(Vector2 worldPos)
        {
            Point targetCell = GridHelper.GetTileCell(worldPos);

            for (int i = _state.ActiveSave.ActivePlants.Count - 1; i >= 0; i--)
            {
                var plant = _state.ActiveSave.ActivePlants[i];
                var bounds = GetPlantBounds(plant);

                // Generous 6px hit padding for smooth clicking
                bounds.Inflate(6f, 6f);

                if (bounds.Contains(worldPos) || plant.SoilCell == targetCell || Vector2.Distance(plant.Position, worldPos) <= 18f)
                {
                    return plant;
                }
            }
            return null;
        }

        public PlantInstance FindPlantAtCell(Point cell)
        {
            return _state.ActiveSave.ActivePlants.LastOrDefault(p => p.SoilCell == cell);
        }

        public PlantInstance FindPlantInArea(RectangleF area)
        {
            for (int i = _state.ActiveSave.ActivePlants.Count - 1; i >= 0; i--)
            {
                var plant = _state.ActiveSave.ActivePlants[i];
                var bounds = GetPlantBounds(plant);

                if (bounds.Intersects(area) || area.Contains(plant.Position) || area.Contains(new Vector2(plant.SoilCell.X * 16 + 8, plant.SoilCell.Y * 16 + 8)))
                {
                    return plant;
                }
            }
            return null;
        }

        // ==============================================================
        // 2. FORAGING & HARVEST INTERACTION
        // ==============================================================
        public bool TryInteractWithPlant(PlantInstance plant)
        {
            if (plant == null) return false;

            var def = _state.plantManager.GetPlant(plant.PlantID);
            if (def == null || plant.CurrentStageIndex >= def.Stages.Count) return false;

            var curStage = def.Stages[plant.CurrentStageIndex];

            // HARVEST GATE: Harvest if marked harvestable, or mature, or if drops are present
            bool isHarvestable = curStage.IsHarvestable || curStage.IsMature || (curStage.Drops != null && curStage.Drops.Count > 0);

            if (isHarvestable)
            {
                HarvestPlant(plant, def, curStage);
                return true;
            }
            else
            {
                string info = $"{def.Name} is still growing (Stage {plant.CurrentStageIndex + 1}/{def.Stages.Count} - Day {plant.DaysInStage}/{curStage.DaysToGrow}).";
                _state.Debug_LastCommand = info;
                System.Diagnostics.Debug.WriteLine($"[Plant] {info}");
                return false;
            }
        }

        public void HarvestPlant(PlantInstance instance, PlantDefinition def, PlantStage stage)
        {
            Random rand = new Random();
            int itemsAwarded = 0;

            // ITEM FALLBACK: Default to Item 0 if drops table is empty
            var drops = stage.Drops;
            if (drops == null || drops.Count == 0)
            {
                drops = new List<PlantDrop>
                {
                    new PlantDrop { ItemID = 0, MinCount = 1, MaxCount = 1, Chance = 1.0f }
                };
            }

            foreach (var drop in drops)
            {
                if (rand.NextDouble() <= drop.Chance)
                {
                    int targetItemId = drop.ItemID;

                    // Fallback to Item ID 0 if undefined in items.json
                    if (_state.ItemManager.GetItem(targetItemId) == null)
                    {
                        targetItemId = 0;
                    }

                    int count = rand.Next(drop.MinCount, drop.MaxCount + 1);
                    int remaining = _state.Player.Inventory.AddItem(targetItemId, count, _state.ItemManager);
                    itemsAwarded += (count - remaining);

                    var itemDef = _state.ItemManager.GetItem(targetItemId);
                    string itemName = itemDef != null ? itemDef.Name : $"Item #{targetItemId}";
                    string msg = $"Harvested {count}x {itemName}!";
                    _state.Debug_LastCommand = msg;
                    System.Diagnostics.Debug.WriteLine($"[Harvest] {msg}");
                }
            }

            // Lifecycle Revert / Removal
            if (stage.HarvestRevertIndex >= 0 && def.HarvestBehavior == HarvestDynamic.RegrowToStage)
            {
                instance.CurrentStageIndex = stage.HarvestRevertIndex;
                instance.DaysInStage = 0;
            }
            else
            {
                _state.ActiveSave.ActivePlants.Remove(instance);
            }

            _entityManager.RebuildStaticSprites(_state);
        }

        // ==============================================================
        // 3. HARD TOOL & SEED LOGIC
        // ==============================================================
        public void SendPayload(GameEntity targetEntity, InteractionPayload payload)
        {
            Vector2 cellCenter = new Vector2(payload.TargetCell.X * 16 + 8, payload.TargetCell.Y * 16 + 8);
            var heldItem = payload.Medium;

            var hitPlant = FindPlantAt(cellCenter) ?? FindPlantAtCell(payload.TargetCell);
            if (hitPlant != null)
            {
                if (TryInteractWithPlant(hitPlant)) return;
            }

            if (payload.ActionType == "Use" && heldItem != null)
            {
                var tilledLayer = GetOrCreateTilledLayer();
                var existingTile = tilledLayer.GetTileAt(payload.TargetCell);
                bool inFarmZone = IsFarmZone(cellCenter);

                if (heldItem.ItemTags.Contains("tilling") && inFarmZone)
                {
                    if (existingTile != null && (existingTile.TileID == TILE_TILLED_DIRT || existingTile.TileID == TILE_WATERED_DIRT)) return;

                    _state.Debug_LastCommand = "Tilled Soil (ID 2)";
                    _bus.Publish(new PlaceTileCommand(tilledLayer, payload.TargetCell, new TileInfo("Farm", TILE_TILLED_DIRT)));
                    return;
                }

                if (heldItem.ItemTags.Contains("watering"))
                {
                    if (existingTile != null && existingTile.TileID == TILE_TILLED_DIRT)
                    {
                        _state.Debug_LastCommand = "Watered Soil (ID 3)";
                        _bus.Publish(new PlaceTileCommand(tilledLayer, payload.TargetCell, new TileInfo("Farm", TILE_WATERED_DIRT)));

                        if (hitPlant != null) hitPlant.IsWateredToday = true;
                        return;
                    }
                }
            }
        }

        public bool IsFarmZone(Vector2 worldPos)
        {
            int chunkSize = MaskLayer.CHUNK_PIXEL_SIZE;
            int chunkX = (int)Math.Floor(worldPos.X / chunkSize);
            int chunkY = (int)Math.Floor(worldPos.Y / chunkSize);
            Point chunkCoord = new Point(chunkX, chunkY);

            if (_state.TerrainMaskChunks.TryGetValue(chunkCoord, out var maskTex))
            {
                int lx = Math.Clamp((int)(worldPos.X - chunkX * chunkSize), 0, chunkSize - 1);
                int ly = Math.Clamp((int)(worldPos.Y - chunkY * chunkSize), 0, chunkSize - 1);

                Color[] singlePixel = new Color[1];
                maskTex.GetData(0, new Rectangle(lx, ly, 1, 1), singlePixel, 0, 1);

                if (Math.Abs(singlePixel[0].R - SystemTags.BIOME_FARM_ZONE_VALUE) <= 5)
                    return true;
            }

            foreach (var layer in _state.CurrentMap.Layers.OfType<ControlLayer>())
            {
                if (!layer.IsVisible) continue;
                foreach (var shape in layer.Shapes)
                {
                    if (shape.HasTag(SystemTags.FARMABLE) && shape.Shape.Contains(worldPos))
                        return true;
                }
            }

            return false;
        }

        private TileLayer GetOrCreateTilledLayer()
        {
            var layer = _state.CurrentMap.Layers.OfType<TileLayer>().FirstOrDefault(l => l.Name == "Tilled_Dirt");
            if (layer == null)
            {
                layer = new TileLayer("Tilled_Dirt");
                _state.CurrentMap.Layers.Insert(1, layer);
            }
            return layer;
        }

        public void UpdateDebugState()
        {
            Vector2 lookPos = _state.Player.GetInteractionBox().Center;
            _state.Debug_FarmableStatus = IsFarmZone(lookPos) ? "FARM ZONE: YES" : "FARM ZONE: NO";
        }
    }
}