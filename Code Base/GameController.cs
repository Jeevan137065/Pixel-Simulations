 using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using MonoGame.Extended;
using Pixel_Simulations.Data;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Pixel_Simulations
{
    public class GameController
    {
        private readonly GameState _state;
        private readonly EntityManager _entityManager;
        private EventBus _bus;
        private readonly InteractionEngine _interactionEngine;

        public GameController(GameState state, EntityManager entityManager, EventBus bus)
        {
            _state = state;
            _entityManager = entityManager;
            _bus = bus;
            _interactionEngine = new InteractionEngine(state, entityManager,bus);

            // SUBSCRIBER: Listen for the New Day!
            _bus.Subscribe<DayAdvancedCommand>(OnNewDay);
            bus.Subscribe<PlaceTileCommand>(OnPlaceTile);
            bus.Subscribe<EraseTileCommand>(OnEraseTile);
        }

        public void Update(GameTime gameTime)
        {
            _state.Update(gameTime);
            HandleDebugHotkeys();
            HandleInteractions();
            UpdateEntities(gameTime);
            UpdateDoorwayTransitions();
            _interactionEngine.UpdateDebugState();
        }

        // Inside GameController.cs
        private void TryInteract(bool isRightClick, Vector2 lookPos)
        {
            RectangleF interactBox = _state.Player.GetInteractionBox();
            Point targetGridCell = GridHelper.GetTileCell(lookPos);

            var heldStack = _state.Player.Inventory.GetSelectedItem();
            ItemDefinition heldItem = (heldStack != null && heldStack.Count > 0) ? _state.ItemManager.GetItem(heldStack.ItemID) : null;

            // ==========================================
            // 1. RIGHT CLICK: PLACEMENT & FLOORING
            // ==========================================
            if (isRightClick)
            {
                if (heldStack != null && heldStack.Count > 0 && heldItem != null)
                {
                    // A. FLOORING / PATH PLACEMENT
                    if (heldItem.ItemTags.Contains("flooring") || heldItem.ItemTags.Contains("path"))
                    {
                        var floorLayer = _state.CurrentMap.Layers.OfType<TileLayer>().FirstOrDefault(l => l.Name == "Flooring");
                        if (floorLayer == null)
                        {
                            floorLayer = new TileLayer("Flooring");

                            // In the Count-1 down to 0 loop, smaller indices draw LATER (on top).
                            // Find Ground layer index and insert Flooring at or before it so Flooring renders on top of Ground.
                            int groundIdx = _state.CurrentMap.Layers.FindIndex(l => l.Name.Equals("Ground", StringComparison.OrdinalIgnoreCase));
                            int insertIdx = groundIdx >= 0 ? groundIdx : 0;
                            _state.CurrentMap.Layers.Insert(insertIdx, floorLayer);
                        }

                        var ruleset = _state.autoTileManager.ResolveRulesetForItem(heldItem);
                        string targetAtlas = ruleset != null ? ruleset.TargetAtlas : "Farm";

                        // Safety fallback: ensure targetAtlas is registered with TilesetManager
                        if (!_state.TilesetManager._tileSets.ContainsKey(targetAtlas))
                        {
                            _state.Assets.LoadAtlas(targetAtlas, AtlasType.Tile);
                            var tex = _state.Assets.GetAtlas(targetAtlas);
                            if (tex != null)
                            {
                                _state.TilesetManager.RegisterTileSet(new TileSet(targetAtlas, tex, 16, _state._gd));
                            }
                        }

                        var existingTile = floorLayer.GetTileAt(targetGridCell);

                        if (existingTile == null || !string.Equals(existingTile.TilesetName, targetAtlas, StringComparison.OrdinalIgnoreCase))
                        {
                            floorLayer.PlaceTile(targetGridCell, new TileInfo(targetAtlas, 0, 0));
                            _state.autoTileManager.RefreshTileArea(floorLayer, targetGridCell, targetAtlas);

                            heldStack.Count--;
                            if (heldStack.Count <= 0) _state.Player.Inventory.Slots[_state.Player.Inventory.SelectedSlot] = null;
                            return;
                        }
                    }

                    // B. PHYSICAL ITEM / CROP / PROP PLACEMENT
                    var physDef = _state.ItemManager.GetPhysicalDef(heldStack.ItemID);
                    if (physDef != null && physDef.IsPlaceable && physDef.Stages.Count >= 1) // FIX 1: >= 1 instead of > 1
                    {
                        Vector2 snapPos = GridHelper.GetPlacementPosition(lookPos, physDef.PrecisionPlacement);
                        Vector2 pivot = new Vector2((physDef.CellWidth * 16) / 2f, physDef.CellHeight * 16);
                        RectangleF placementBounds = new RectangleF(snapPos.X - pivot.X, snapPos.Y - pivot.Y, physDef.CellWidth * 16, physDef.CellHeight * 16);

                        // FIX 2: Only block if an existing item intersects THIS exact placement footprint
                        bool isOccupied = _entityManager.AllEntities.Any(e => {
                            if (e.BaseData is PlacedItemObject placed)
                            {
                                var otherDef = _state.ItemManager.GetPhysicalDef(placed.ItemID);
                                if (otherDef != null)
                                {
                                    Vector2 oPivot = new Vector2((otherDef.CellWidth * 16) / 2f, otherDef.CellHeight * 16);
                                    RectangleF oBounds = new RectangleF(e.Position.X - oPivot.X, e.Position.Y - oPivot.Y, otherDef.CellWidth * 16, otherDef.CellHeight * 16);
                                    return placementBounds.Intersects(oBounds);
                                }
                            }
                            return false;
                        });

                        if (!isOccupied)
                        {
                            // Crop validation (Requires tilled soil)
                            if (physDef.Type == PlacementType.Crop)
                            {
                                var tilledLayer = _state.CurrentMap.Layers.OfType<TileLayer>().FirstOrDefault(l => l.Name == "Tilled_Dirt");
                                var soilTile = tilledLayer?.GetTileAt(targetGridCell);

                                if (soilTile == null || (soilTile.TileID != 2 && soilTile.TileID != 3))
                                {
                                    System.Diagnostics.Debug.WriteLine("[Farming] Cannot plant crop: Soil is not tilled.");
                                    return;
                                }
                            }

                            PlaceNewItem(heldStack.ItemID, snapPos, physDef);
                            heldStack.Count--;
                            if (heldStack.Count <= 0) _state.Player.Inventory.Slots[_state.Player.Inventory.SelectedSlot] = null;
                            return;
                        }
                    }
                }
                return; // Consumed right-click
            }

            // ==========================================
            // 2. LEFT CLICK: TOOL & HARVEST INTERACTION
            // ==========================================
            GameEntity targetEntity = _entityManager.AllEntities.FirstOrDefault(e => {
                if (e.Prefab != null)
                {
                    RectangleF bounds = new RectangleF(e.Position.X - e.Prefab.Pivot.X, e.Position.Y - e.Prefab.Pivot.Y, e.Prefab.CanvasSize.X, e.Prefab.CanvasSize.Y);
                    return bounds.Intersects(interactBox);
                }
                if (e.BaseData is PlacedItemObject placed)
                {
                    var pDef = _state.ItemManager.GetPhysicalDef(placed.ItemID);
                    if (pDef != null)
                    {
                        Vector2 pivot = new Vector2((pDef.CellWidth * 16) / 2f, pDef.CellHeight * 16);
                        RectangleF pBounds = new RectangleF(e.Position.X - pivot.X, e.Position.Y - pivot.Y, pDef.CellWidth * 16, pDef.CellHeight * 16);
                        return pBounds.Intersects(interactBox);
                    }
                }
                return false;
            });

            TileLayer groundLayer = _state.CurrentMap.Layers.OfType<TileLayer>().FirstOrDefault(l => l.Name == "Ground");
            TileInfo targetTile = groundLayer?.GetTileAt(targetGridCell);

            var payload = new InteractionPayload
            {
                ActionType = "Use",
                Medium = heldItem,
                TargetCell = targetGridCell,
                TargetTile = targetTile
            };

            _interactionEngine.SendPayload(targetEntity, payload);
        }

        private void HandleDebugHotkeys()
        {
            bool isAlt = _state.input.IsKeyDown(Keys.LeftAlt) || _state.input.IsKeyDown(Keys.RightAlt);

            if (!isAlt && _state.input.IsKeyPressed(Keys.L))
                _state.ToggleDebug(GameBool.ShowDebugText);

            if (isAlt)
            {
                if (_state.input.IsKeyPressed(Keys.M)) _state.ToggleDebug(GameBool.ShowMemoryDebug);
                if (_state.input.IsKeyPressed(Keys.G)) _state.ToggleDebug(GameBool.ShowGrassDebug);
                if (_state.input.IsKeyPressed(Keys.W)) _state.ToggleDebug(GameBool.ShowWeatherDebug);
                if (_state.input.IsKeyPressed(Keys.P)) _state.ToggleDebug(GameBool.ShowPhysicsDebug);
                if (_state.input.IsKeyPressed(Keys.E)) _state.ToggleDebug(GameBool.ShowEntityDebug);
                if (_state.input.IsKeyPressed(Keys.B)) _state.ToggleDebug(GameBool.ShowBuildingDebug);
                if (_state.input.IsKeyPressed(Keys.T)) _state.ToggleDebug(GameBool.ShowWaterDebug);
                if (_state.input.IsKeyPressed(Keys.C)) _state.ToggleDebug(GameBool.ShowCollision);
                if (_state.input.IsKeyPressed(Keys.N)) _state.ToggleDebug(GameBool.ShowMaskDebug);
                if (_state.input.IsKeyPressed(Keys.A)) _state.ToggleDebug(GameBool.ShowAutoTileDebug); // Alt + A
            }

            if (_state.input.IsKeyPressed(Keys.K))
            {
                int count = _state.plantManager.ForceSpawnForages(_state);
                _state.Debug_LastCommand = $"FORCE SPAWN: Generated {count} wild forages across map!";
            }
        }

        private void HandleInteractions()
        {
            if (_state.input.IsKeyPressed(Keys.Escape))
            {
                if (_state.IsInventoryOpen) _state.IsInventoryOpen = false;
                else _state.DebugPool[GameBool.IsPaused] = !_state.DebugPool[GameBool.IsPaused];
            }

            if (_state.input.IsKeyPressed(Keys.F5)) _state.SaveGame();
            if (_state.input.IsKeyPressed(Keys.I)) _state.IsInventoryOpen = !_state.IsInventoryOpen;

            if (_state.DebugPool[GameBool.IsPaused]) return;

            // Left Click: Use / Interact / UI
            if (_state.input.NewLeftClick)
            {
                if (_state.IsInventoryOpen)
                    _state.Player.Inventory.HandleMouseInteraction(_state.input.MouseScreenPosition.ToPoint(), true, new Vector2(1920, 1080), _state.IsInventoryOpen);
                else
                    QueueOrExecuteInteraction(false);
            }
            else if (_state.input.IsKeyPressed(Keys.F))
            {
                QueueOrExecuteInteraction(false);
            }

            // Right Click: Place Item / Floor (ONLY CALLED ONCE)
            if (_state.input.NewRightClick && !_state.IsInventoryOpen)
            {
                QueueOrExecuteInteraction(true);
            }
        }
        private void HandleRightClickWorldPlacement()
        {
            var heldStack = _state.Player.Inventory.GetSelectedItem();
            if (heldStack == null || heldStack.Count <= 0) return;

            Vector2 lookPos = _state.Player.GetInteractionBox().Center;
            Point targetGridCell = GridHelper.GetTileCell(lookPos);

            // A. Seed Sowing
            var plantDef = _state.plantManager.GetPlantBySeedItem(heldStack.ItemID);
            if (plantDef == null)
            {
                var heldItemDef = _state.ItemManager.GetItem(heldStack.ItemID);
                if (heldItemDef != null && (heldItemDef.Category == "Seed" || heldItemDef.ItemTags.Contains("seed")))
                    plantDef = _state.plantManager.FindPlantBySeed(heldItemDef);
            }

            if (plantDef != null)
            {
                var tilledLayer = _state.CurrentMap.Layers.OfType<TileLayer>().FirstOrDefault(l => l.Name == "Tilled_Dirt");
                var soilTile = tilledLayer?.GetTileAt(targetGridCell);

                if (soilTile != null && (soilTile.TileID == 2 || soilTile.TileID == 3))
                {
                    Vector2 cellCenter = new Vector2(targetGridCell.X * 16 + 8, targetGridCell.Y * 16 + 8);

                    if (_interactionEngine.IsFarmZone(cellCenter))
                    {
                        if (!_state.ActiveSave.ActivePlants.Any(p => p.SoilCell == targetGridCell))
                        {
                            Vector2 snapPos = GridHelper.GetPlacementPosition(cellCenter, false);
                            var plantInstance = new PlantInstance
                            {
                                PlantID = plantDef.ID,
                                Position = snapPos,
                                CurrentStageIndex = 0,
                                DaysInStage = 0,
                                IsWildForage = false,
                                IsWateredToday = soilTile.TileID == 3,
                                SoilCell = targetGridCell
                            };

                            _state.ActiveSave.ActivePlants.Add(plantInstance);
                            _entityManager.RebuildStaticSprites(_state);

                            heldStack.Count--;
                            if (heldStack.Count <= 0)
                                _state.Player.Inventory.Slots[_state.Player.Inventory.SelectedSlot] = null;

                            return;
                        }
                    }
                }
            }

            // B. Physical Item Placement (Piles, Machines)
            var physDef = _state.ItemManager.GetPhysicalDef(heldStack.ItemID);
            if (physDef != null && physDef.IsPlaceable && physDef.Stages.Count > 1)
            {
                Vector2 snapPos = GridHelper.GetPlacementPosition(lookPos, physDef.PrecisionPlacement);
                Vector2 pivot = new Vector2((physDef.CellWidth * 16) / 2f, physDef.CellHeight * 16);
                RectangleF placementBounds = new RectangleF(snapPos.X - pivot.X, snapPos.Y - pivot.Y, physDef.CellWidth * 16, physDef.CellHeight * 16);

                bool isBlocked = _entityManager.AllEntities.Any(e =>
                {
                    if (e.BaseData is PlacedItemObject placed)
                    {
                        var oDef = _state.ItemManager.GetPhysicalDef(placed.ItemID);
                        if (oDef != null)
                        {
                            Vector2 oPivot = new Vector2((oDef.CellWidth * 16) / 2f, oDef.CellHeight * 16);
                            return placementBounds.Intersects(new RectangleF(e.Position.X - oPivot.X, e.Position.Y - oPivot.Y, oDef.CellWidth * 16, oDef.CellHeight * 16));
                        }
                    }
                    return false;
                });

                if (!isBlocked)
                {
                    PlaceNewItem(heldStack.ItemID, snapPos, physDef);
                    heldStack.Count--;
                    if (heldStack.Count <= 0)
                        _state.Player.Inventory.Slots[_state.Player.Inventory.SelectedSlot] = null;
                }
            }
        }
        private void UpdateDoorwayTransitions()
        {
            var player = _state.Player;
            RectangleF footBox = player.FootBounds;

            foreach (var ctrlLayer in _state.CurrentMap.Layers.OfType<ControlLayer>())
            {
                if (!ctrlLayer.IsVisible) continue;

                foreach (var rect in ctrlLayer.Rectangles)
                {
                    RectangleF triggerBounds = new RectangleF(rect.Position.X, rect.Position.Y, rect.Size.X, rect.Size.Y);
                    if (!triggerBounds.Intersects(footBox)) continue;

                    if (rect.HasTag(SystemTags.WARP_MAP))
                    {
                        string targetMap = rect.GetProperty("TargetMap", null);
                        if (!string.IsNullOrEmpty(targetMap))
                        {
                            string targetSpawn = rect.GetProperty("TargetSpawn", null);
                            _state.WarpManager.TriggerMapWarp(targetMap, targetSpawn);
                            return;
                        }
                    }

                    if (rect.HasTag(SystemTags.WARP_INTERIOR) || rect.GetProperty("TriggerType") == "Doorway")
                    {
                        var building = _entityManager.AllEntities.FirstOrDefault(e =>
                            e.Prefab != null && e.GetProperty("Type") == "Building" &&
                            new RectangleF(e.Position.X - e.Prefab.Pivot.X, e.Position.Y - e.Prefab.Pivot.Y, e.Prefab.CanvasSize.X, e.Prefab.CanvasSize.Y).Intersects(triggerBounds));

                        if (building == null) continue;

                        string entryDir = rect.GetProperty("EntryDir", "North");
                        string exitDir = rect.GetProperty("ExitDir", "South");

                        if (!_state.IsInsideBuilding && player.FacingDirection.ToString().Equals(entryDir, StringComparison.OrdinalIgnoreCase))
                        {
                            _state.IsInsideBuilding = true;
                            _state.ActiveBuildingInterior = building;
                            building.BaseData.Properties["PlayerInside"] = new MapProperty(PropertyType.Boolean, "True");
                            _entityManager.RefreshEntityVisuals(building.BaseData.ID, _state);
                            player.Position += new Vector2(0, -12);
                            return;
                        }
                        else if (_state.IsInsideBuilding && player.FacingDirection.ToString().Equals(exitDir, StringComparison.OrdinalIgnoreCase))
                        {
                            _state.IsInsideBuilding = false;
                            building.BaseData.Properties["PlayerInside"] = new MapProperty(PropertyType.Boolean, "False");
                            _entityManager.RefreshEntityVisuals(building.BaseData.ID, _state);
                            _state.ActiveBuildingInterior = null;
                            player.Position += new Vector2(0, 12);
                            return;
                        }
                    }
                }
            }
        }

        private GameEntity FindAssociatedBuilding(RectangleF doorBounds)
        {
            // 1. Look for explicit Link
            var linkedEntity = _entityManager.AllEntities.FirstOrDefault(e =>
                e.BaseData.Links.Any(l => l.TargetID == e.BaseData.ID || l.SourcePort == "Door"));
            if (linkedEntity != null) return linkedEntity;

            // 2. Proximity search: find building directly above or intersecting this doorway
            return _entityManager.AllEntities.FirstOrDefault(e => {
                if (e.Prefab == null || e.GetProperty("Type") != "Building") return false;
                RectangleF bBounds = new RectangleF(e.Position.X - e.Prefab.Pivot.X, e.Position.Y - e.Prefab.Pivot.Y, e.Prefab.CanvasSize.X, e.Prefab.CanvasSize.Y);
                return bBounds.Intersects(doorBounds) || (doorBounds.Center.X >= bBounds.Left && doorBounds.Center.X <= bBounds.Right && Math.Abs(doorBounds.Top - bBounds.Bottom) < 32);
            });
        }

        private void QueueOrExecuteInteraction(bool isRightClick)
        {
            Vector2 mouseWorld = _state.input.MouseWorldPosition;
            Vector2 targetPoint = _state.Player.GetTargetInteractionPoint(mouseWorld);
            float dist = Vector2.Distance(_state.Player.Foot, targetPoint);

            if (dist <= 35f)
            {
                TryInteract(isRightClick, targetPoint);
            }
            else
            {
                _state.Player.TargetWalkPos = targetPoint;
                _state.Player.PendingInteraction = () => TryInteract(isRightClick, targetPoint);
            }
        }

        private void PlaceNewItem(int itemID, Vector2 pos, PhysicalItemDefinition physDef)
        {
            var placedObj = new PlacedItemObject
            {
                ID = Guid.NewGuid().ToString().Substring(0, 8),
                Name = $"Placed_{itemID}",
                ItemID = itemID,
                Position = pos,
                Amount = 1,
                DaysInCurrentStage = 0,
                CurrentStageIndex = 1
            };

            if (physDef.HasCollision)
                placedObj.AddTag(SystemTags.SOLID);

            _state.ActiveSave.PlacedItems.Add(placedObj);
            _entityManager.AddDynamicEntity(placedObj, _state);
        }
        private void SimulateMachines(GameTime gameTime)
        {
            float inGameHoursPassed = (float)gameTime.ElapsedGameTime.TotalSeconds * _state.TimeSystem.TimeScale;
            bool visualsNeedsRefresh = false;

            foreach (var placed in _state.ActiveSave.PlacedItems)
            {
                var physDef = _state.ItemManager.GetPhysicalDef(placed.ItemID);
                if (physDef != null && physDef.Type == PlacementType.Machine)
                {
                    // If not in the final stage (Finished state)
                    if (placed.CurrentStageIndex < physDef.Stages.Count - 1)
                    {
                        var stage = physDef.Stages[placed.CurrentStageIndex];

                        // Int1 = Processing Time (In-Game Hours)
                        if (stage.ThresholdInt1 > 0)
                        {
                            placed.ProcessingTimer += inGameHoursPassed;

                            if (placed.ProcessingTimer >= stage.ThresholdInt1)
                            {
                                placed.ProcessingTimer = 0f;
                                placed.CurrentStageIndex++;
                                visualsNeedsRefresh = true;
                                _entityManager.RefreshEntityVisuals(placed.ID,_state);
                            }
                        }
                    }
                }
            }
        }
        private void OnPlaceTile(PlaceTileCommand cmd)
        {
            // PlaceTileCommand is an IUndoableCommand, so we call Execute() to actually do the work.
            // (In the editor, the HistoryController calls Execute. Here in the game, we do it directly).
            cmd.Execute();
        }

        private void OnEraseTile(EraseTileCommand cmd)
        {
            cmd.Execute();
        }
        private void OnNewDay(DayAdvancedCommand cmd)
        {
            string curSeason = _state.Calendar.CurrentSeason.ToString().ToLower();
            string curPhase = _state.Calendar.GetCurrentPhase().ToString().ToLower();
            string phaseKey = $"{curSeason}_{curPhase}";

            var tilledLayer = _state.CurrentMap.Layers.OfType<TileLayer>().FirstOrDefault(l => l.Name == "Tilled_Dirt");
            List<PlantInstance> plantsToRemove = new List<PlantInstance>();

            foreach (var plant in _state.ActiveSave.ActivePlants)
            {
                var def = _state.plantManager.GetPlant(plant.PlantID);
                if (def == null || plant.CurrentStageIndex >= def.Stages.Count) continue;

                var stage = def.Stages[plant.CurrentStageIndex];

                // 1. Seasonal Schedule Check
                bool inSeason = (def.Schedule != null && def.Schedule.Contains(phaseKey)) ||
                                (def.AllowedSeasons != null && def.AllowedSeasons.Contains(curSeason));

                if (!inSeason)
                {
                    if (stage.IsMature && stage.RottenStageIndex >= 0)
                    {
                        plant.CurrentStageIndex = stage.RottenStageIndex;
                        plant.DaysInStage = 0;
                    }
                    else
                    {
                        plantsToRemove.Add(plant);
                    }
                    continue;
                }

                // 2. Growth Check: Wild forages grow naturally without watering cans!
                bool canGrow = plant.IsWildForage || (def.Category != BotanicalClass.DomesticCrop) || plant.IsWateredToday;

                if (canGrow && stage.DaysToGrow > 0)
                {
                    plant.DaysInStage += cmd.DaysPassed;

                    if (plant.DaysInStage >= stage.DaysToGrow)
                    {
                        if (stage.NextStageIndex >= 0 && stage.NextStageIndex < def.Stages.Count)
                        {
                            plant.CurrentStageIndex = stage.NextStageIndex;
                            plant.DaysInStage = 0;
                        }
                    }
                }
            }

            foreach (var dead in plantsToRemove)
                _state.ActiveSave.ActivePlants.Remove(dead);

            // Soil Moisture Decay (Watered -> Tilled)
            if (tilledLayer != null)
            {
                foreach (var chunkKvp in tilledLayer.Chunks)
                {
                    var chunk = chunkKvp.Value;
                    for (int x = 0; x < Chunk.CHUNK_SIZE; x++)
                    {
                        for (int y = 0; y < Chunk.CHUNK_SIZE; y++)
                        {
                            var tile = chunk.Tiles[x, y];
                            if (tile != null && tile.TilesetName == "Farm" && tile.TileID == InteractionEngine.TILE_WATERED_DIRT)
                            {
                                Point cell = new Point(chunkKvp.Key.X * Chunk.CHUNK_SIZE + x, chunkKvp.Key.Y * Chunk.CHUNK_SIZE + y);
                                _bus.Publish(new PlaceTileCommand(tilledLayer, cell, new TileInfo("Farm", InteractionEngine.TILE_TILLED_DIRT)));
                            }
                        }
                    }
                }
            }

            foreach (var p in _state.ActiveSave.ActivePlants)
                p.IsWateredToday = false;

            _state.plantManager.StepDailyWildForageSpawning(_state);
            _entityManager.RebuildStaticSprites(_state);
        }


        private void UpdateEntities(GameTime gameTime)
        {
            // Example: Make things with #vegetation sway based on wind
            var plants = _entityManager.GetByTag(SystemTags.VEGETATION);
            float windSpeed = _state.Weather.Visuals.WindVector.X;
            //SimulateMachines(gameTime);
        }

    }
}