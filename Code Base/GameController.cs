using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using MonoGame.Extended;
using Pixel_Simulations.Data;
using Pixel_Simulations.UI;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Pixel_Simulations
{
    public class GameController
    {
        private readonly GameState _state;
        private readonly EntityManager _entityManager;
        private readonly EventBus _bus;
        private readonly InteractionEngine _interactionEngine;
        private readonly GameCommandHandler _commandHandler;

        public GameController(GameState state, EntityManager entityManager, EventBus bus)
        {
            _state = state;
            _entityManager = entityManager;
            _bus = bus;
            _commandHandler = new GameCommandHandler(state, entityManager, bus);
            _interactionEngine = new InteractionEngine(state, entityManager, bus);

            _bus.Subscribe<DayAdvancedCommand>(OnNewDay);
        }

        public void Update(GameTime gameTime)
        {
            float dt = (float)gameTime.ElapsedGameTime.TotalSeconds;

            // 1. Process Hardware Input First
            _state.input.Update(gameTime, _state.GameCamera);

            // 2. Handle Menu & Modal Toggles (ESC, Ctrl+ESC, TAB, I)
            HandleMenuNavigation();

            // 3. Branching Input Processing: Block gameplay movement when UI is open
            if (_state.IsGameplayInputBlocked)
            {
                // Halt player pathfinding/movement immediately
                _state.Player?.StopMoving();

                // If inventory is open, handle inventory slot clicks
                if (_state.IsInventoryOpen && _state.Player != null)
                {
                    HandleInventoryMouseInteraction();
                }
            }
            else
            {
                // Gameplay Active: Process player movement, camera, hotkeys, and world clicks
                HandleDebugHotkeys();
                HandlePlayerDropItem();
                HandleCameraInput(gameTime);
                HandleGameplayInteractions();

                _state.Player?.Update(gameTime);
                UpdateDoorwayTransitions();
            }

            // 4. Advance World Simulation & Entities (Paused only if hard-paused)
            if (!_state.DebugPool[GameBool.IsPaused] && _state.UIState_ActiveMenu != ActiveMenuType.Pause)
            {
                _state.UpdateSimulation(gameTime);
                _entityManager.Update(gameTime, _state);
            }

            // 5. Always Update Telemetry
            _interactionEngine.UpdateDebugState();
        }

        // ==============================================================
        // 1. MENU & MODAL NAVIGATION
        // ==============================================================
        private void HandleMenuNavigation()
        {
            var kbs = _state.input.CurrentKeyboard;
            var prevKbs = _state.input.PreviousKeyboard;

            // Left Ctrl + Esc does same as pressing windows key in windows 11. So replacing it with Left Shift + Esc
            bool isCtrl = kbs.IsKeyDown(Keys.LeftShift) || kbs.IsKeyDown(Keys.RightControl);

            // A. CTRL + ESC -> Developer Cheats Menu
            if (isCtrl && kbs.IsKeyDown(Keys.Escape) && prevKbs.IsKeyUp(Keys.Escape))
            {
                _state.IsInventoryOpen = false;
                _state.UIState_ActiveMenu = _state.UIState_ActiveMenu == ActiveMenuType.Developer
                    ? ActiveMenuType.None
                    : ActiveMenuType.Developer;

                _state.DebugPool[GameBool.IsPaused] = (_state.UIState_ActiveMenu != ActiveMenuType.None);
                return;
            }

            // B. ESC -> Player Pause Menu (or closes open modals)
            if (!isCtrl && kbs.IsKeyDown(Keys.Escape) && prevKbs.IsKeyUp(Keys.Escape))
            {
                if (_state.IsInventoryOpen)
                {
                    _state.IsInventoryOpen = false;
                }
                else if (_state.UIState_ActiveMenu != ActiveMenuType.None)
                {
                    _state.UIState_ActiveMenu = ActiveMenuType.None;
                    _state.DebugPool[GameBool.IsPaused] = false;
                }
                else
                {
                    _state.UIState_ActiveMenu = ActiveMenuType.Pause;
                    _state.DebugPool[GameBool.IsPaused] = true;
                }
                return;
            }

            // C. TAB -> In-Game Info / Journal Menu
            if (kbs.IsKeyDown(Keys.Tab) && prevKbs.IsKeyUp(Keys.Tab) && !_state.IsInventoryOpen && _state.UIState_ActiveMenu != ActiveMenuType.Developer)
            {
                _state.UIState_ActiveMenu = _state.UIState_ActiveMenu == ActiveMenuType.InfoJournal
                    ? ActiveMenuType.None
                    : ActiveMenuType.InfoJournal;

                _state.DebugPool[GameBool.IsPaused] = (_state.UIState_ActiveMenu != ActiveMenuType.None);
                return;
            }

            // D. 'I' -> Full Inventory Toggle
            if (kbs.IsKeyDown(Keys.I) && prevKbs.IsKeyUp(Keys.I) && _state.UIState_ActiveMenu == ActiveMenuType.None)
            {
                _state.IsInventoryOpen = !_state.IsInventoryOpen;
            }

            // Quick Save (F5)
            if (kbs.IsKeyDown(Keys.F5) && prevKbs.IsKeyUp(Keys.F5))
            {
                _state.SaveGame();
            }
        }

        // ==============================================================
        // 2. INVENTORY MOUSE INTERACTIONS (NO WORLD CLICKS)
        // ==============================================================
        private void HandleInventoryMouseInteraction()
        {
            Point mouseScreen = _state.input.MouseScreenPosition.ToPoint();
            Vector2 screenRes = new Vector2(_state.GameCamera.ScreenRect.Width, _state.GameCamera.ScreenRect.Height);

            if (_state.input.NewLeftClick)
            {
                _state.Player.Inventory.HandleMouseInteraction(mouseScreen, true, screenRes, _state.IsInventoryOpen);
            }
        }

        // ==============================================================
        // 3. GAMEPLAY INTERACTIONS (TOOLS, AUTOTILE, HARVESTING)
        // ==============================================================
        private void HandleGameplayInteractions()
        {
            // Left Click: World Interaction / Tool
            if (_state.input.NewLeftClick)
            {
                QueueOrExecuteInteraction(false);
            }
            else if (_state.input.IsKeyPressed(Keys.F))
            {
                QueueOrExecuteInteraction(false);
            }

            // Right Click: Place Flooring / Seeds / Physical Items
            if (_state.input.NewRightClick)
            {
                QueueOrExecuteInteraction(true);
            }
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

        private void TryInteract(bool isRightClick, Vector2 lookPos)
        {
            RectangleF interactBox = _state.Player.GetInteractionBox();
            Point targetGridCell = GridHelper.GetTileCell(lookPos);

            var heldStack = _state.Player.Inventory.GetSelectedItem();
            ItemDefinition heldItem = (heldStack != null && heldStack.Count > 0) ? _state.ItemManager.GetItem(heldStack.ItemID) : null;

            // ==========================================================
            // A. RIGHT CLICK: PLACEMENT & AUTOTILING
            // ==========================================================
            if (isRightClick)
            {
                if (heldStack == null || heldStack.Count <= 0 || heldItem == null) return;

                // 1. Flooring / Paths / Fences Auto-Tiling
                bool isTilingItem = (heldItem.Category != null && heldItem.Category.Equals("Floor", StringComparison.OrdinalIgnoreCase)) ||
                                    heldItem.ItemTags.Contains("flooring") ||
                                    heldItem.ItemTags.Contains("path") ||
                                    heldItem.ItemTags.Contains("fence");

                if (isTilingItem)
                {
                    var ruleset = _state.autoTileManager.ResolveRulesetForItem(heldItem);
                    if (ruleset != null)
                    {
                        _bus.Publish(new PlaceAutoTileGameCommand
                        {
                            TargetCell = targetGridCell,
                            Ruleset = ruleset,
                            SourceStack = heldStack,
                            Player = _state.Player
                        });
                        return;
                    }
                }

                // 2. Seed Sowing
                var plantDef = _state.plantManager.GetPlantBySeedItem(heldStack.ItemID) ?? _state.plantManager.FindPlantBySeed(heldItem);
                if (plantDef != null)
                {
                    var tilledLayer = _state.CurrentMap.Layers.OfType<TileLayer>().FirstOrDefault(l => l.Name == "Tilled_Dirt");
                    var soilTile = tilledLayer?.GetTileAt(targetGridCell);

                    if (soilTile != null && (soilTile.TileID == 2 || soilTile.TileID == 3))
                    {
                        if (!_state.ActiveSave.ActivePlants.Any(p => p.SoilCell == targetGridCell))
                        {
                            Vector2 snapPos = GridHelper.GetPlacementPosition(new Vector2(targetGridCell.X * 16 + 8, targetGridCell.Y * 16 + 8), false);
                            _bus.Publish(new PlantSeedGameCommand
                            {
                                TargetCell = targetGridCell,
                                SnapPosition = snapPos,
                                PlantDef = plantDef,
                                SeedStack = heldStack,
                                Player = _state.Player
                            });
                            return;
                        }
                    }
                }

                // 3. Physical Props / Machines
                var physDef = _state.ItemManager.GetPhysicalDef(heldStack.ItemID);
                if (physDef != null && physDef.IsPlaceable && physDef.Stages.Count >= 1)
                {
                    Vector2 snapPos = GridHelper.GetPlacementPosition(lookPos, physDef.PrecisionPlacement);
                    _bus.Publish(new PlacePhysicalItemGameCommand
                    {
                        ItemID = heldStack.ItemID,
                        WorldPosition = snapPos,
                        PhysicalDef = physDef,
                        SourceStack = heldStack
                    });
                    return;
                }
                return;
            }

            // ==========================================================
            // B. LEFT CLICK: TOOLS, HARVESTING & OBJECT INTERACTION
            // ==========================================================
            // 1. Plant Harvest Check
            var hitPlant = _interactionEngine.FindPlantAt(lookPos) ?? _interactionEngine.FindPlantAtCell(targetGridCell);
            if (hitPlant != null)
            {
                var def = _state.plantManager.GetPlant(hitPlant.PlantID);
                var stage = (def != null && hitPlant.CurrentStageIndex < def.Stages.Count) ? def.Stages[hitPlant.CurrentStageIndex] : null;

                if (stage != null && (stage.IsHarvestable || stage.IsMature || (stage.Drops != null && stage.Drops.Count > 0)))
                {
                    _bus.Publish(new HarvestPlantGameCommand { Plant = hitPlant, Player = _state.Player });
                    return;
                }
            }

            // 2. Target Object Check (Only trees/rocks intersecting trunk or footprint)
            GameEntity targetEntity = _entityManager.AllEntities.FirstOrDefault(e =>
            {
                if (e.Prefab != null)
                {
                    if (e.IsChoppable())
                    {
                        RectangleF trunkBox = e.GetTrunkHitbox();
                        return trunkBox.Contains(lookPos) || trunkBox.Intersects(interactBox);
                    }

                    RectangleF fullBounds = new RectangleF(
                        e.Position.X - e.Prefab.Pivot.X,
                        e.Position.Y - e.Prefab.Pivot.Y,
                        e.Prefab.CanvasSize.X,
                        e.Prefab.CanvasSize.Y
                    );
                    return fullBounds.Contains(lookPos) || fullBounds.Intersects(interactBox);
                }
                return false;
            });

            if (targetEntity != null)
            {
                if (targetEntity.IsChoppable())
                {
                    if (heldItem.HasToolUsage("chopping"))
                    {
                        _bus.Publish(new ChopObjectGameCommand { TargetEntity = targetEntity, ToolItem = heldItem, Player = _state.Player });
                        return;
                    }
                    else
                    {
                        _state.Debug_LastCommand = $"{targetEntity.BaseData.Name} requires an axe with 'chopping' usage!";
                        return;
                    }
                }

                if (targetEntity.IsMineable())
                {
                    if (heldItem.HasToolUsage("mining"))
                    {
                        _bus.Publish(new MineObjectGameCommand { TargetEntity = targetEntity, ToolItem = heldItem, Player = _state.Player });
                        return;
                    }
                    else
                    {
                        _state.Debug_LastCommand = $"{targetEntity.BaseData.Name} requires a pickaxe with 'mining' usage!";
                        return;
                    }
                }

                if (targetEntity.IsDiggable())
                {
                    if (heldItem.HasToolUsage("digging"))
                    {
                        _bus.Publish(new DigObjectGameCommand { TargetEntity = targetEntity, ToolItem = heldItem, Player = _state.Player });
                        return;
                    }
                }
            }

            // 3. Fallback: Soil Tools (Tilling & Watering)
            if (heldItem != null)
            {
                Vector2 cellCenter = new Vector2(targetGridCell.X * 16 + 8, targetGridCell.Y * 16 + 8);
                bool inFarmZone = _state.IsFarmZone(cellCenter);

                if (heldItem.HasToolUsage("tilling") && inFarmZone)
                {
                    _bus.Publish(new TillSoilGameCommand { TargetCell = targetGridCell, ToolItem = heldItem });
                    return;
                }

                if (heldItem.HasToolUsage("watering"))
                {
                    _bus.Publish(new WaterSoilGameCommand { TargetCell = targetGridCell, ToolItem = heldItem });
                    return;
                }
            }
        }

        // ==============================================================
        // 4. ITEM DROPPING (X KEY)
        // ==============================================================
        private void HandlePlayerDropItem()
        {
            var kbs = _state.input.CurrentKeyboard;
            var prevKbs = _state.input.PreviousKeyboard;

            // Press 'X' to toss 1 item from active hotbar slot
            if (kbs.IsKeyDown(Keys.X) && prevKbs.IsKeyUp(Keys.X))
            {
                var slot = _state.Player.Inventory.GetSelectedItem();
                if (slot != null && slot.Count > 0)
                {
                    Vector2 tossDir = _state.Player.FacingDirection switch
                    {
                        Direction.North => new Vector2(0, -1),
                        Direction.South => new Vector2(0, 1),
                        Direction.West => new Vector2(-1, 0),
                        Direction.East => new Vector2(1, 0),
                        _ => new Vector2(0, 1)
                    };

                    Vector2 spawnPos = _state.Player.Foot + tossDir * 12f;
                    Vector2 velocity = tossDir * 110f;

                    _state.DropItemInWorld(slot.ItemID, 1, spawnPos, velocity);

                    slot.Count--;
                    if (slot.Count <= 0)
                        _state.Player.Inventory.Slots[_state.Player.Inventory.SelectedSlot] = null;

                    _state.audioManager?.SFX?.PlaySpatial("item_place", spawnPos, volume: 0.8f);
                }
            }
        }

        // ==============================================================
        // 5. CAMERA CONTROLS
        // ==============================================================
        private void HandleCameraInput(GameTime gameTime)
        {
            _state.GameCamera.AllowExtendedZoom = _state.DebugPool.TryGetValue(GameBool.ExtendedZoom, out bool allowExt) && allowExt;

            if (_state.input.IsKeyPressed(Keys.OemPlus) || _state.input.IsKeyPressed(Keys.Add) || _state.input.GetScrollDelta() > 0)
                _state.GameCamera.ChangeZoomStep(true);

            if (_state.input.IsKeyPressed(Keys.OemMinus) || _state.input.IsKeyPressed(Keys.Subtract) || _state.input.GetScrollDelta() < 0)
                _state.GameCamera.ChangeZoomStep(false);

            if (_state.input.IsKeyDown(Keys.Space))
            {
                _state.GameCamera.SetFocusPoint(_state.input.MouseWorldPosition, 0.7f);
            }
            else
            {
                _state.GameCamera.SetFocusPoint(Vector2.Zero, 0f);
            }

            _state.GameCamera.Update(gameTime, _state.Player.Position);
        }

        // ==============================================================
        // 6. DOORWAY & TRANSITION TRIGGERS
        // ==============================================================
        private void UpdateDoorwayTransitions()
        {
            var player = _state.Player;
            if (player == null || _state.CurrentMap == null) return;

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

                            _bus.Publish(new DoorwayUsedGameCommand { Position = player.Position, Entering = true });
                            return;
                        }
                        else if (_state.IsInsideBuilding && player.FacingDirection.ToString().Equals(exitDir, StringComparison.OrdinalIgnoreCase))
                        {
                            _state.IsInsideBuilding = false;
                            building.BaseData.Properties["PlayerInside"] = new MapProperty(PropertyType.Boolean, "False");
                            _entityManager.RefreshEntityVisuals(building.BaseData.ID, _state);
                            _state.ActiveBuildingInterior = null;
                            player.Position += new Vector2(0, 12);

                            _bus.Publish(new DoorwayUsedGameCommand { Position = player.Position, Entering = false });
                            return;
                        }
                    }
                }
            }
        }

        // ==============================================================
        // 7. DEBUG HOTKEYS & CALENDAR STEPPERS
        // ==============================================================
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
                if (_state.input.IsKeyPressed(Keys.A)) _state.ToggleDebug(GameBool.ShowAutoTileDebug);
                if (_state.input.IsKeyPressed(Keys.H)) _state.ToggleDebug(GameBool.ShowAudioDebug);
            }

            if (_state.input.IsKeyPressed(Keys.K))
            {
                int count = _state.plantManager.ForceSpawnForages(_state);
                _state.Debug_LastCommand = $"FORCE SPAWN: Generated {count} wild forages across map!";
            }
        }

        private void OnNewDay(DayAdvancedCommand cmd)
        {
            string curSeason = _state.Calendar.CurrentSeason.ToString().ToLower();
            string curPhase = _state.Calendar.GetCurrentPhase().ToString().ToLower();
            string phaseKey = $"{curSeason}_{curPhase}";

            var tilledLayer = _state.CurrentMap.Layers.OfType<TileLayer>().FirstOrDefault(l => l.Name == "Tilled_Dirt");
            var plantsToRemove = new List<PlantInstance>();

            foreach (var plant in _state.ActiveSave.ActivePlants)
            {
                var def = _state.plantManager.GetPlant(plant.PlantID);
                if (def == null || plant.CurrentStageIndex >= def.Stages.Count) continue;

                var stage = def.Stages[plant.CurrentStageIndex];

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

                bool canGrow = plant.IsWildForage || (def.Category != BotanicalClass.DomesticCrop) || plant.IsWateredToday;

                if (canGrow && stage.DaysToGrow > 0)
                {
                    plant.DaysInStage += cmd.DaysPassed;
                    if (plant.DaysInStage >= stage.DaysToGrow && stage.NextStageIndex >= 0)
                    {
                        _bus.Publish(new GrowPlantGameCommand { Plant = plant, NextStageIndex = stage.NextStageIndex });
                    }
                }
            }

            foreach (var dead in plantsToRemove)
                _state.ActiveSave.ActivePlants.Remove(dead);

            // Soil Moisture Decay directly on chunk data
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
                                chunk.Tiles[x, y] = new TileInfo("Farm", InteractionEngine.TILE_TILLED_DIRT);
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
    }
}