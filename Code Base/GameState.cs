using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using MonoGame.Extended;
using Newtonsoft.Json;
using Pixel_Simulations.Data;
using Pixel_Simulations.UI;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Pixel_Simulations
{
    public enum GameBool
    {
        IsPaused,
        ShowCollision,
        ShowControlNodes,
        ShowPlayerBounds,
        ShowLinks,
        ShowShapes,
        EnableParallax,
        ExtendedZoom,

        ShowDebugText,
        ShowMemoryDebug,
        ShowGrassDebug,
        ShowWeatherDebug,
        ShowPhysicsDebug,
        ShowEntityDebug,
        ShowBuildingDebug,
        ShowWaterDebug,
        ShowMaskDebug,
        ShowAutoTileDebug,
        ShowAudioDebug
    }

    public class GameState
    {
        // ==========================================================
        // 1. CORE DATA, SAVE & SCENE ENTITIES
        // ==========================================================
        public Map CurrentMap { get; set; }
        public EntityManager _entityManager { get; set; }
        public GraphicsDevice _gd { get; set; }
        public MapSaveData ActiveSave { get; private set; } = new MapSaveData();
        public EventBus Bus { get; private set; }
        public NewPlayer Player { get; private set; }
        public string gameMapPath { get; set; }
        public string ContentRoot { get; set; } = "Content";
        public int WorldSeed { get; set; } = 42;

        // ==========================================================
        // 2. MANAGERS & SYSTEM SERVICES
        // ==========================================================
        public Camera GameCamera { get; set; }
        public AssetLibrary Assets { get; }
        public TilesetManager TilesetManager { get; }
        public PrefabManager PrefabManager { get; }
        public ItemManager ItemManager { get; }
        public AutoTileManager autoTileManager { get; } = new AutoTileManager();
        public PlantManager plantManager { get; } = new PlantManager();
        public LootManager LootManager { get; private set; }
        public BuildingManager BuildingManager { get; } = new BuildingManager();
        public TagManager tagManager { get; private set; }
        public MaskDataManager MaskData { get; } = new MaskDataManager();
        public AudioManager audioManager { get; private set; }
        public WeatherSimulator Weather { get; set; }
        public WaterManager WaterSystem { get; private set; }
        public ShaderManager Shaders { get; private set; }
        public TimeManager Calendar { get; private set; }
        public DayTimeManager TimeSystem { get; private set; }
        public InteractionManager Interactions { get; }
        public PhysicsManager Physics { get; }
        public InputManager input { get; }
        public MapWarpManager WarpManager { get; private set; }
        public GrassSystem Grass { get; private set; }
        public NoiseManager ns { get; set; }

        // ==========================================================
        // 3. TERRAIN CHUNK DATA CACHES
        // ==========================================================
        public Dictionary<Point, Texture2D> TerrainMaskChunks { get; set; } = new();
        public Dictionary<Point, Texture2D> TerrainNormalChunks { get; set; } = new();
        public Dictionary<Point, Texture2D> TerrainWaterChunks { get; set; } = new();
        public Vector2 MaskOffset { get; set; }

        // ==========================================================
        // 4. PLAYER, UI & INTERACTION STATE FLAGS
        // ==========================================================
        public bool IsInventoryOpen { get; set; } = false;
        public ActiveMenuType UIState_ActiveMenu { get; set; } = ActiveMenuType.None;
        public bool IsInsideBuilding { get; set; } = false;
        public GameEntity ActiveBuildingInterior { get; set; } = null;
        public float InteriorFadeAlpha { get; set; } = 0.0f;
        public float PlayerMagnetRadius { get; set; } = 48f;
        public float ParallaxStrength { get; set; } = 0.15f;
        public GameEntity HoveredEntity { get; set; }

        // Clean query: true when any menu or full inventory modal is open
        public bool IsGameplayInputBlocked =>
            DebugPool[GameBool.IsPaused] ||
            UIState_ActiveMenu != ActiveMenuType.None ||
            IsInventoryOpen;

        public bool IsPaused => DebugPool[GameBool.IsPaused] || UIState_ActiveMenu != ActiveMenuType.None;

        // Diagnostic Telemetry Strings
        public string Debug_LastPayload { get; set; } = "None";
        public string Debug_FarmableStatus { get; set; } = "Unknown";
        public string Debug_LastCommand { get; set; } = "None";

        public Dictionary<GameBool, bool> DebugPool { get; } = new();

        public GameState(EntityManager entityManager, EventBus eventBus)
        {
            GameCamera = new Camera();
            Assets = new AssetLibrary();
            ns = new NoiseManager();
            Bus = eventBus;
            TilesetManager = new TilesetManager();
            PrefabManager = new PrefabManager();
            Weather = new WeatherSimulator();
            Calendar = new TimeManager();
            TimeSystem = new DayTimeManager();
            input = new InputManager();
            Physics = new PhysicsManager();
            tagManager = new TagManager();
            ItemManager = new ItemManager();
            WarpManager = new MapWarpManager(this);
            Interactions = new InteractionManager();
            plantManager = new PlantManager();
            LootManager = new LootManager(this);
            audioManager = new AudioManager(Bus);
            _entityManager = entityManager;
        }

        public void LoadContent(ContentManager content, GraphicsDevice graphicsDevice, RenderPipeline pipeline)
        {
            _gd = graphicsDevice;

            // 1. Initialize Debug Flags
            InitializeDebugFlags();

            // 2. Load Core Registries & Assets
            Assets.LoadCoreContent(content);
            ns.LoadContent(content);
            PathHelper.LogConfiguration("Pixel Game");

            string readData = PathHelper.GetReadDataPath();
            PrefabManager.Load(Path.Combine(readData, "objects.json"));
            tagManager.Load(Path.Combine(readData, "tags.json"));
            ItemManager.Load(Path.Combine(readData, "items.json"), Path.Combine(readData, "physical_items.json"));
            Interactions.Load(Path.Combine(readData, "interactions.json"));
            LootManager.Load(Path.Combine(readData, "loottables.json"));
            TimeSystem.LoadContent(Path.Combine(readData, "TimeOfDay.json"));

            string autoTilesPath = Path.Combine(readData, "autotiles.json");
            autoTileManager.Load(autoTilesPath);
            autoTileManager.InitializeAtlases(_gd, Assets, TilesetManager);

            plantManager.Load(Path.Combine(readData, "plants.json"));
            foreach (var p in plantManager.Plants.Values)
            {
                if (!string.IsNullOrWhiteSpace(p.AtlasName))
                    Assets.LoadAtlas(p.AtlasName, AtlasType.Universal);
            }

            BuildingManager.Load(PathHelper.GetRuntimeAssetsPath());
            MaskData.Load(Path.Combine(readData, "mask_data.json"));
            audioManager.LoadContent(content);

            // 3. Shaders & GPU Systems
            Shaders = new ShaderManager(_gd);
            Shaders.PipelineReference = pipeline;
            Shaders.LoadContent(content, ns);
            WaterSystem = new WaterManager(_gd, pipeline);

            // 4. Map & Environment Assets
            LoadLevelAndEnvironmentAssets(content);

            // 5. Simulation & Runtime
            Calendar.OnDayChanged += () => {
                Weather.GenerateDailyForecast(WorldSeed, Calendar.Year, Calendar.CurrentSeason, Calendar.Day);
                Bus.Publish(new DayAdvancedCommand { DaysPassed = 1 });
            };
            Weather.GenerateDailyForecast(WorldSeed, Calendar.Year, Calendar.CurrentSeason, Calendar.Day);

            InitializeTilesets(_gd);
            Grass = new GrassSystem(_gd);
            Grass.LoadContent(content, ns, this);

            Physics.LoadMapData(CurrentMap, PrefabManager);
            foreach (var bldg in CurrentMap.Layers.OfType<ObjectLayer>().SelectMany(l => l.Objects.OfType<ModularBuildingInstance>()))
            {
                Physics.LoadModularBuildingBarriers(bldg);
            }

            Player = new NewPlayer("Hero", new Vector2(200, 200), _gd);
            Player.LoadContent(content, Physics);
        }

        private void InitializeDebugFlags()
        {
            DebugPool[GameBool.ShowCollision] = false;
            DebugPool[GameBool.ShowControlNodes] = false;
            DebugPool[GameBool.ShowLinks] = false;
            DebugPool[GameBool.ShowShapes] = true;
            DebugPool[GameBool.ShowPlayerBounds] = false;
            DebugPool[GameBool.IsPaused] = false;
            DebugPool[GameBool.EnableParallax] = true;
            DebugPool[GameBool.ExtendedZoom] = true;
            DebugPool[GameBool.ShowDebugText] = true;
            DebugPool[GameBool.ShowMemoryDebug] = false;
            DebugPool[GameBool.ShowGrassDebug] = false;
            DebugPool[GameBool.ShowWeatherDebug] = false;
            DebugPool[GameBool.ShowPhysicsDebug] = false;
            DebugPool[GameBool.ShowEntityDebug] = false;
            DebugPool[GameBool.ShowBuildingDebug] = false;
            DebugPool[GameBool.ShowWaterDebug] = false;
            DebugPool[GameBool.ShowMaskDebug] = false;
            DebugPool[GameBool.ShowAutoTileDebug] = false;
            DebugPool[GameBool.ShowAudioDebug] = false;
        }

        private void LoadLevelAndEnvironmentAssets(ContentManager content)
        {
            string mapsPath = PathHelper.GetReadMapsPath();
            string mapName = "CoastTown";
            gameMapPath = Path.Combine(mapsPath, $"{mapName}.map");

            CurrentMap = MapSerializer.Read(gameMapPath);

            var maskLayer = CurrentMap.Layers.FirstOrDefault(l => l.Type == LayerType.Mask) as MaskLayer;
            if (maskLayer != null)
            {
                string maskPath = Path.Combine(mapsPath, $"{mapName}_mask.png");
                string normalPath = Path.Combine(mapsPath, $"{mapName}_normals.png");
                string waterPath = Path.Combine(mapsPath, $"{mapName}_water.png");

                TerrainMaskChunks = MapSerializer.LoadGameChunks(maskPath, _gd, maskLayer.OffsetX, maskLayer.OffsetY);
                TerrainNormalChunks = MapSerializer.LoadGameChunks(normalPath, _gd, maskLayer.OffsetX, maskLayer.OffsetY);
                TerrainWaterChunks = MapSerializer.LoadGameChunks(waterPath, _gd, maskLayer.OffsetX, maskLayer.OffsetY);

                MaskOffset = new Vector2(maskLayer.OffsetX, maskLayer.OffsetY);
                WaterSystem.CacheTerrainElevationData(TerrainMaskChunks);
                WaterSystem.CacheWaterDepthData(TerrainWaterChunks);
            }

            Assets.LoadMapAssets(CurrentMap, PrefabManager, content);

            string savePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Saves", "CoastTown_Save.json");
            if (File.Exists(savePath))
            {
                string json = File.ReadAllText(savePath);
                ActiveSave = JsonConvert.DeserializeObject<MapSaveData>(json) ?? new MapSaveData();
            }
            else
            {
                ActiveSave = new MapSaveData();
            }
        }

        public void InitializeTilesets(GraphicsDevice graphicsDevice)
        {
            TilesetManager.Clear();

            string[] core = { "Base", "BaseWorld", "Wild", "Farm" };
            foreach (var c in core)
            {
                var tex = Assets.GetAtlas(c);
                if (tex != null)
                    TilesetManager.RegisterTileSet(new TileSet(c, tex, 16, graphicsDevice));
            }

            autoTileManager.InitializeAtlases(graphicsDevice, Assets, TilesetManager);
        }

        // ==========================================================
        // 5. SIMULATION UPDATE ROUTINES (CALLED BY CONTROLLER)
        // ==========================================================
        public void UpdateSimulation(GameTime gameTime)
        {
            float dt = (float)gameTime.ElapsedGameTime.TotalSeconds;

            // 1. Time & Calendar Progression
            float prevTime = TimeSystem.TimeOfDay;
            TimeSystem.Update(gameTime, Calendar.CurrentSeason, Calendar.GetCurrentPhase());
            if (prevTime > 23f && TimeSystem.TimeOfDay < 1f)
            {
                Calendar.AdvanceDay();
            }

            // 2. Weather & Atmospheric Shaders
            Weather.Update(gameTime, TimeSystem.TimeOfDay);
            Shaders.UpdateParticles(gameTime, Weather, GameCamera.Position, new Vector2(960, 540));
            Shaders.UpdatePostProcessing(Weather, TimeSystem, gameTime);

            // 3. Foliage & Physical World Systems
            Grass.Update(gameTime, Player.Foot);
            UpdateBuildingCutaways(dt);
            UpdateDroppedItems(dt);

            // 4. Audio Listener Positioning
            Vector2 listenerPos = Player != null ? Player.Position : GameCamera.Position;
            audioManager.Update(gameTime, listenerPos);
        }

        public void UpdateBuildingCutaways(float dt)
        {
            if (Player == null || CurrentMap == null) return;

            ModularBuildingInstance activeModBldg = null;

            foreach (var bldg in CurrentMap.Layers.OfType<ObjectLayer>().SelectMany(l => l.Objects.OfType<ModularBuildingInstance>()))
            {
                var bp = bldg.BlueprintRef;
                if (bp == null || bp.floors.Count == 0) continue;

                int localX = (int)Math.Floor((Player.Foot.X - bldg.Position.X) / 16f);
                int localY = (int)Math.Floor((Player.Foot.Y - bldg.Position.Y) / 16f);

                var floor = bp.floors[Math.Clamp(bldg.ActiveStory, 0, bp.floors.Count - 1)];
                bool inRoomCell = localX >= 0 && localX < bp.gridDimension &&
                                  localY >= 0 && localY < bp.gridDimension &&
                                  floor.grid != null && floor.grid[localX][localY].roomType != "Void";

                bool inFloorPlate = floor.floorPlates.Any(fp =>
                    localX >= fp.x && localX < fp.x + fp.w &&
                    localY >= fp.y && localY < fp.y + fp.h);

                if (inRoomCell || inFloorPlate)
                {
                    bldg.IsPlayerInside = true;
                    bldg.RoofAlpha = MathHelper.Lerp(bldg.RoofAlpha, 0f, dt * 10f);
                    activeModBldg = bldg;
                }
                else
                {
                    bldg.IsPlayerInside = false;
                    bldg.RoofAlpha = MathHelper.Lerp(bldg.RoofAlpha, 1f, dt * 10f);
                }
            }

            IsInsideBuilding = (activeModBldg != null) || (ActiveBuildingInterior != null);
        }

        // ==========================================================
        // 6. DROPPED WORLD ITEMS (WITH INTERIOR/EXTERIOR TAGGING)
        // ==========================================================
        public void DropItemInWorld(int itemId, int count, Vector2 worldPos, Vector2 initialVelocity)
        {
            ActiveSave.DroppedItems.Add(new DroppedItemInstance
            {
                ItemID = itemId,
                Count = count,
                Position = worldPos,
                Velocity = initialVelocity,
                PickupDelay = 4.5f,
                IsIndoors = IsInsideBuilding,
                BuildingID = ActiveBuildingInterior?.BaseData?.ID
            });
        }

        public void UpdateDroppedItems(float dt)
        {
            if (Player == null) return;

            Vector2 foot = Player.Foot;
            for (int i = ActiveSave.DroppedItems.Count - 1; i >= 0; i--)
            {
                var item = ActiveSave.DroppedItems[i];

                // Environmental isolation: only attract items in the same interior/exterior context
                if (item.IsIndoors != IsInsideBuilding) continue;
                if (IsInsideBuilding && item.BuildingID != ActiveBuildingInterior?.BaseData?.ID) continue;

                item.Update(dt, foot, PlayerMagnetRadius, (collected) =>
                {
                    int remaining = Player.Inventory.AddItem(collected.ItemID, collected.Count, ItemManager);
                    int pickedUp = collected.Count - remaining;

                    if (pickedUp > 0)
                    {
                        audioManager?.SFX?.PlaySpatial("harvest", collected.Position, volume: 0.9f);
                        var def = ItemManager.GetItem(collected.ItemID);
                        Debug_LastCommand = $"Picked up {pickedUp}x {def?.Name ?? "Item"}";
                    }

                    if (remaining <= 0)
                    {
                        ActiveSave.DroppedItems.RemoveAt(i);
                    }
                    else
                    {
                        collected.Count = remaining;
                        collected.PickupDelay = 1.0f;
                    }
                });
            }
        }

        // ==========================================================
        // 7. DATA HELPERS
        // ==========================================================
        public RectangleF GetStreamingBounds(int nativeWidth, int nativeHeight)
        {
            Rectangle simBounds = GameCamera.SimViewBounds;
            float pad = 120f;
            return new RectangleF(simBounds.X - pad, simBounds.Y - pad, simBounds.Width + (pad * 2), simBounds.Height + (pad * 2));
        }

        public void SaveGame()
        {
            string savePath = Path.Combine(PathHelper.GetReadDataPath(), "Saves", "CoastTown_Save.json");
            Directory.CreateDirectory(Path.GetDirectoryName(savePath));
            string json = JsonConvert.SerializeObject(ActiveSave, Formatting.Indented);
            File.WriteAllText(savePath, json);
            System.Diagnostics.Debug.WriteLine("Game Progress Saved!");
        }

        public bool IsDebug(GameBool flag) => DebugPool.TryGetValue(flag, out bool val) && val;
        public void ToggleDebug(GameBool flag) => DebugPool[flag] = !IsDebug(flag);

        public Color GetMaskColorAt(Vector2 worldPos)
        {
            int chunkSize = MaskLayer.CHUNK_PIXEL_SIZE;
            int chunkX = (int)Math.Floor(worldPos.X / (double)chunkSize);
            int chunkY = (int)Math.Floor(worldPos.Y / (double)chunkSize);
            Point chunkCoord = new Point(chunkX, chunkY);

            if (TerrainMaskChunks.TryGetValue(chunkCoord, out var maskTex))
            {
                int lx = Math.Clamp((int)(worldPos.X - chunkX * chunkSize), 0, chunkSize - 1);
                int ly = Math.Clamp((int)(worldPos.Y - chunkY * chunkSize), 0, chunkSize - 1);

                Color[] pixel = new Color[1];
                maskTex.GetData(0, new Rectangle(lx, ly, 1, 1), pixel, 0, 1);
                return pixel[0];
            }
            return Color.Transparent;
        }

        public bool IsFarmZone(Vector2 worldPos)
        {
            Color maskCol = GetMaskColorAt(worldPos);
            if (Math.Abs(maskCol.R - SystemTags.BIOME_FARM_ZONE_VALUE) <= 5)
                return true;

            if (CurrentMap != null)
            {
                foreach (var layer in CurrentMap.Layers.OfType<ControlLayer>())
                {
                    if (!layer.IsVisible) continue;
                    foreach (var shape in layer.Shapes)
                    {
                        if (shape.HasTag(SystemTags.FARMABLE) && shape.Shape.Contains(worldPos))
                            return true;
                    }
                }
            }
            return false;
        }
    }
}