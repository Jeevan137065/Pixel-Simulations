using Microsoft.Xna.Framework;
using Pixel_Simulations.Data;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Pixel_Simulations
{
    public class GameCommandHandler
    {
        private readonly GameState _state;
        private readonly EntityManager _entityManager;
        private readonly EventBus _bus;
        private readonly Random _random = new Random();

        public GameCommandHandler(GameState state, EntityManager entityManager, EventBus bus)
        {
            _state = state;
            _entityManager = entityManager;
            _bus = bus;

            // Register game actions
            _bus.Subscribe<PlaceAutoTileGameCommand>(OnPlaceAutoTile);
            _bus.Subscribe<PlacePhysicalItemGameCommand>(OnPlacePhysicalItem);
            _bus.Subscribe<RemovePlacedItemGameCommand>(OnRemovePlacedItem);
            _bus.Subscribe<TillSoilGameCommand>(OnTillSoil);
            _bus.Subscribe<WaterSoilGameCommand>(OnWaterSoil);
            _bus.Subscribe<PlantSeedGameCommand>(OnPlantSeed);
            _bus.Subscribe<HarvestPlantGameCommand>(OnHarvestPlant);
            _bus.Subscribe<GrowPlantGameCommand>(OnGrowPlant);
            _bus.Subscribe<SpawnForageGameCommand>(OnSpawnForage);
            _bus.Subscribe<RemovePlantGameCommand>(OnRemovePlant);

            _bus.Subscribe<ChopObjectGameCommand>(OnChopObject);
            _bus.Subscribe<MineObjectGameCommand>(OnMineObject);
            _bus.Subscribe<DigObjectGameCommand>(OnDigObject);
        }

        private void OnPlaceAutoTile(PlaceAutoTileGameCommand cmd)
        {
            var ruleset = cmd.Ruleset;
            if (ruleset == null || _state.CurrentMap == null) return;

            string targetLayerName = !string.IsNullOrEmpty(ruleset.TargetLayer) ? ruleset.TargetLayer : "Flooring";
            var targetLayer = GetOrCreateTileLayer(targetLayerName, insertAbove: "Ground");

            EnsureAtlasRegistered(ruleset.TargetAtlas);

            targetLayer.PlaceTile(cmd.TargetCell, new TileInfo(ruleset.TargetAtlas, 0, 0));
            AutoTilePinSolver.RefreshNeighbors(targetLayer, cmd.TargetCell, ruleset);

            if (cmd.SourceStack != null)
            {
                cmd.SourceStack.Count--;
                if (cmd.SourceStack.Count <= 0 && cmd.Player != null)
                    cmd.Player.Inventory.Slots[cmd.Player.Inventory.SelectedSlot] = null;
            }

            _bus.Publish(new ItemPlacedGameCommand
            {
                ItemID = 0,
                WorldPosition = new Vector2(cmd.TargetCell.X * 16 + 8, cmd.TargetCell.Y * 16 + 8)
            });
        }

        private void OnPlacePhysicalItem(PlacePhysicalItemGameCommand cmd)
        {
            var placedObj = new PlacedItemObject
            {
                ID = Guid.NewGuid().ToString().Substring(0, 8),
                Name = $"Placed_{cmd.ItemID}",
                ItemID = cmd.ItemID,
                Position = cmd.WorldPosition,
                Amount = 1,
                DaysInCurrentStage = 0,
                CurrentStageIndex = 1
            };

            if (cmd.PhysicalDef.HasCollision)
                placedObj.AddTag(SystemTags.SOLID);

            _state.ActiveSave.PlacedItems.Add(placedObj);
            _entityManager.AddDynamicEntity(placedObj, _state);

            if (cmd.SourceStack != null)
            {
                cmd.SourceStack.Count--;
                if (cmd.SourceStack.Count <= 0 && _state.Player != null)
                    _state.Player.Inventory.Slots[_state.Player.Inventory.SelectedSlot] = null;
            }

            _bus.Publish(new ItemPlacedGameCommand
            {
                ItemID = cmd.ItemID,
                WorldPosition = cmd.WorldPosition
            });
        }

        private void OnRemovePlacedItem(RemovePlacedItemGameCommand cmd)
        {
            _state.ActiveSave.PlacedItems.Remove(cmd.PlacedItem);
            _entityManager.RemoveEntity(cmd.PlacedItem.ID);

            if (cmd.RefundToPlayer && _state.Player != null)
                _state.Player.Inventory.AddItem(cmd.PlacedItem.ItemID, 1, _state.ItemManager);

            if (cmd.PlacedItem.HasTag(SystemTags.SOLID))
                _state.Physics.LoadMapData(_state.CurrentMap, _state.PrefabManager);
        }

        private void OnTillSoil(TillSoilGameCommand cmd)
        {
            var tilledLayer = GetOrCreateTileLayer("Tilled_Dirt", insertAbove: "Ground");
            var existing = tilledLayer.GetTileAt(cmd.TargetCell);

            if (existing != null && (existing.TileID == InteractionEngine.TILE_TILLED_DIRT || existing.TileID == InteractionEngine.TILE_WATERED_DIRT))
                return;

            tilledLayer.PlaceTile(cmd.TargetCell, new TileInfo("Farm", InteractionEngine.TILE_TILLED_DIRT));
            _state.Debug_LastCommand = "Tilled Soil (ID 2)";

            _bus.Publish(new SoilTilledGameCommand
            {
                Cell = cmd.TargetCell,
                WorldPosition = new Vector2(cmd.TargetCell.X * 16 + 8, cmd.TargetCell.Y * 16 + 8)
            });
        }

        private void OnWaterSoil(WaterSoilGameCommand cmd)
        {
            var tilledLayer = GetOrCreateTileLayer("Tilled_Dirt", insertAbove: "Ground");
            var existing = tilledLayer.GetTileAt(cmd.TargetCell);

            if (existing != null && existing.TileID == InteractionEngine.TILE_TILLED_DIRT)
            {
                tilledLayer.PlaceTile(cmd.TargetCell, new TileInfo("Farm", InteractionEngine.TILE_WATERED_DIRT));
                var plant = _state.ActiveSave.ActivePlants.FirstOrDefault(p => p.SoilCell == cmd.TargetCell);
                if (plant != null) plant.IsWateredToday = true;

                _state.Debug_LastCommand = "Watered Soil (ID 3)";

                _bus.Publish(new SoilWateredGameCommand
                {
                    Cell = cmd.TargetCell,
                    WorldPosition = new Vector2(cmd.TargetCell.X * 16 + 8, cmd.TargetCell.Y * 16 + 8)
                });
            }
        }

        private void OnPlantSeed(PlantSeedGameCommand cmd)
        {
            var plantInstance = new PlantInstance
            {
                PlantID = cmd.PlantDef.ID,
                Position = cmd.SnapPosition,
                CurrentStageIndex = 0,
                DaysInStage = 0,
                IsWildForage = false,
                IsWateredToday = false,
                SoilCell = cmd.TargetCell
            };

            _state.ActiveSave.ActivePlants.Add(plantInstance);
            _entityManager.RebuildStaticSprites(_state);

            if (cmd.SeedStack != null)
            {
                cmd.SeedStack.Count--;
                if (cmd.SeedStack.Count <= 0 && _state.Player != null)
                    cmd.Player.Inventory.Slots[_state.Player.Inventory.SelectedSlot] = null;
            }

            _bus.Publish(new SeedPlantedGameCommand
            {
                Cell = cmd.TargetCell,
                WorldPosition = cmd.SnapPosition,
                PlantDef = cmd.PlantDef
            });
        }

        private void OnHarvestPlant(HarvestPlantGameCommand cmd)
        {
            var plant = cmd.Plant;
            var def = _state.plantManager.GetPlant(plant.PlantID);
            if (def == null || plant.CurrentStageIndex >= def.Stages.Count) return;

            var curStage = def.Stages[plant.CurrentStageIndex];
            var drops = curStage.Drops ?? new List<PlantDrop> { new PlantDrop { ItemID = 0, MinCount = 1, MaxCount = 1, Chance = 1.0f } };

            foreach (var drop in drops)
            {
                if (_random.NextDouble() <= drop.Chance)
                {
                    int itemId = _state.ItemManager.GetItem(drop.ItemID) != null ? drop.ItemID : 0;
                    int count = _random.Next(drop.MinCount, drop.MaxCount + 1);
                    cmd.Player.Inventory.AddItem(itemId, count, _state.ItemManager);

                    var itemDef = _state.ItemManager.GetItem(itemId);
                    string name = itemDef?.Name ?? $"Item #{itemId}";
                    _state.Debug_LastCommand = $"Harvested {count}x {name}!";
                }
            }

            if (curStage.HarvestRevertIndex >= 0 && def.HarvestBehavior == HarvestDynamic.RegrowToStage)
            {
                plant.CurrentStageIndex = curStage.HarvestRevertIndex;
                plant.DaysInStage = 0;
            }
            else
            {
                _state.ActiveSave.ActivePlants.Remove(plant);
            }

            _entityManager.RebuildStaticSprites(_state);

            _bus.Publish(new PlantHarvestedGameCommand
            {
                Plant = plant,
                WorldPosition = plant.Position
            });
        }

        private void OnGrowPlant(GrowPlantGameCommand cmd)
        {
            cmd.Plant.CurrentStageIndex = cmd.NextStageIndex;
            cmd.Plant.DaysInStage = 0;
            _entityManager.RebuildStaticSprites(_state);
        }

        private void OnSpawnForage(SpawnForageGameCommand cmd)
        {
            var instance = new PlantInstance
            {
                PlantID = cmd.PlantDef.ID,
                Position = cmd.WorldPosition,
                CurrentStageIndex = cmd.StartingStage,
                DaysInStage = 0,
                IsWildForage = true,
                SoilCell = cmd.SoilCell
            };

            _state.ActiveSave.ActivePlants.Add(instance);
            _entityManager.RebuildStaticSprites(_state);
        }

        private void OnRemovePlant(RemovePlantGameCommand cmd)
        {
            _state.ActiveSave.ActivePlants.Remove(cmd.Plant);
            _entityManager.RebuildStaticSprites(_state);
        }

        private void OnChopObject(ChopObjectGameCommand cmd)
        {
            var entity = cmd.TargetEntity;
            if (entity == null || entity.BaseData == null) return;

            bool hasStumpLayer = entity.Prefab != null && entity.Prefab.AlternateStates.ContainsKey("Base");
            bool isAlreadyChopped = entity.GetProperty("Chopped", "False").Equals("True", StringComparison.OrdinalIgnoreCase);

            // ==========================================================
            // 1. STANDING TREE: HIT HEALTH, WOBBLE SHAKE & FELLING
            // ==========================================================
            if (hasStumpLayer && !isAlreadyChopped)
            {
                if (entity.CurrentHealth <= 0)
                    entity.CurrentHealth = entity.GetInt("MaxHealth", 5);

                int damage = 1;
                if (cmd.ToolItem != null)
                {
                    if (cmd.ToolItem.HasToolGrade("experienced")) damage = 2;
                    else if (cmd.ToolItem.HasToolGrade("pro")) damage = 3;
                    else if (cmd.ToolItem.HasToolGrade("master")) damage = 5;
                }

                entity.CurrentHealth -= damage;
                _entityManager.TriggerHitShake(entity, cmd.Player.Position.X);

                // Publish Granular Tree Hit Event
                _bus.Publish(new TreeHitGameCommand
                {
                    Entity = entity,
                    Tool = cmd.ToolItem,
                    Position = entity.Position,
                    RemainingHealth = entity.CurrentHealth
                });

                if (entity.CurrentHealth > 0)
                {
                    _state.Debug_LastCommand = $"Chopping {entity.BaseData.Name}! (HP: {entity.CurrentHealth})";
                    return;
                }

                // Publish Granular Tree Fell Event
                float fallDir = (cmd.Player != null && cmd.Player.Position.X > entity.Position.X) ? -1f : 1f;
                _bus.Publish(new TreeFellGameCommand
                {
                    Entity = entity,
                    Tool = cmd.ToolItem,
                    Position = entity.Position,
                    Direction = fallDir
                });

                entity.BaseData.Properties["Chopped"] = new MapProperty(PropertyType.Boolean, "True");
                _entityManager.RefreshEntityVisuals(entity.BaseData.ID, _state);
                _entityManager.SpawnFallingTree(entity, cmd.ToolItem, cmd.Player, _state);

                _state.Debug_LastCommand = $"Timber! {entity.BaseData.Name} fell!";
            }
            // ==========================================================
            // 2. STUMP REMOVAL
            // ==========================================================
            else
            {
                _state.ActiveSave.DestroyedBaseIDs.Add(entity.BaseData.ID);
                _entityManager.RemoveEntity(entity.BaseData.ID);

                if (entity.BaseData.Links != null)
                {
                    foreach (var link in entity.BaseData.Links)
                        _state.ActiveSave.DestroyedBaseIDs.Add(link.TargetID);
                }

                string lootSummary = _state.LootManager.AwardLoot(entity, cmd.ToolItem, "ChopStump", cmd.Player);

                _state.Physics.LoadMapData(_state.CurrentMap, _state.PrefabManager);
                _entityManager.RebuildStaticSprites(_state);

                _state.Debug_LastCommand = $"Cleared stump {entity.BaseData.Name}! {lootSummary}";
            }
        }

        private void OnMineObject(MineObjectGameCommand cmd)
        {
            var entity = cmd.TargetEntity;
            if (entity == null || entity.BaseData == null) return;

            if (entity.CurrentHealth <= 0)
                entity.CurrentHealth = entity.GetInt("MaxHealth", 4);

            int damage = 1;
            if (cmd.ToolItem != null)
            {
                if (cmd.ToolItem.HasToolGrade("experienced")) damage = 2;
                else if (cmd.ToolItem.HasToolGrade("pro")) damage = 3;
                else if (cmd.ToolItem.HasToolGrade("master")) damage = 4;
            }

            entity.CurrentHealth -= damage;
            _entityManager.TriggerHitShake(entity, cmd.Player.Position.X);

            _bus.Publish(new RockHitGameCommand
            {
                Entity = entity,
                Tool = cmd.ToolItem,
                Position = entity.Position,
                RemainingHealth = entity.CurrentHealth
            });

            if (entity.CurrentHealth > 0)
            {
                _state.Debug_LastCommand = $"Mining {entity.BaseData.Name}! (HP: {entity.CurrentHealth})";
                return;
            }

            _bus.Publish(new RockBrokenGameCommand
            {
                Entity = entity,
                Tool = cmd.ToolItem,
                Position = entity.Position
            });

            _state.ActiveSave.DestroyedBaseIDs.Add(entity.BaseData.ID);
            _entityManager.RemoveEntity(entity.BaseData.ID);

            if (entity.BaseData.Links != null)
            {
                foreach (var link in entity.BaseData.Links)
                    _state.ActiveSave.DestroyedBaseIDs.Add(link.TargetID);
            }

            string lootSummary = _state.LootManager.AwardLoot(entity, cmd.ToolItem, "Mine", cmd.Player);

            _state.Physics.LoadMapData(_state.CurrentMap, _state.PrefabManager);
            _entityManager.RebuildStaticSprites(_state);

            _state.Debug_LastCommand = $"Mined {entity.BaseData.Name}! {lootSummary}";
        }

        private void OnDigObject(DigObjectGameCommand cmd)
        {
            var entity = cmd.TargetEntity;
            if (entity == null || entity.BaseData == null) return;

            _state.ActiveSave.DestroyedBaseIDs.Add(entity.BaseData.ID);
            _entityManager.RemoveEntity(entity.BaseData.ID);

            _state.Physics.LoadMapData(_state.CurrentMap, _state.PrefabManager);
            _entityManager.RebuildStaticSprites(_state);

            _state.Debug_LastCommand = $"Dug up {entity.BaseData.Name}!";
        }

        private TileLayer GetOrCreateTileLayer(string layerName, string insertAbove = "Ground")
        {
            var layer = _state.CurrentMap.Layers.OfType<TileLayer>().FirstOrDefault(l => l.Name.Equals(layerName, StringComparison.OrdinalIgnoreCase));
            if (layer == null)
            {
                layer = new TileLayer(layerName);
                int groundIdx = _state.CurrentMap.Layers.FindIndex(l => l.Name.Equals(insertAbove, StringComparison.OrdinalIgnoreCase));
                int insertIdx = groundIdx >= 0 ? groundIdx : 0;
                _state.CurrentMap.Layers.Insert(insertIdx, layer);
            }
            return layer;
        }

        private void EnsureAtlasRegistered(string atlasName)
        {
            if (!_state.TilesetManager._tileSets.ContainsKey(atlasName))
            {
                _state.Assets.LoadAtlas(atlasName, AtlasType.Tile);
                var tex = _state.Assets.GetAtlas(atlasName);
                if (tex != null)
                {
                    _state.TilesetManager.RegisterTileSet(new TileSet(atlasName, tex, 16, _state._gd));
                }
            }
        }
    }
}