using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoGame.Extended;
using Pixel_Simulations.Data;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Pixel_Simulations
{

    public class EntityManager
    {
        private readonly List<GameEntity> _allEntities = new List<GameEntity>();
        private readonly Dictionary<string, GameEntity> _entitiesById = new Dictionary<string, GameEntity>();
        private readonly Dictionary<int, List<GameEntity>> _entitiesByTag = new Dictionary<int, List<GameEntity>>();

        public IReadOnlyList<GameEntity> AllEntities => _allEntities;

        public readonly List<RenderableSprite> _staticSprites = new List<RenderableSprite>();
        public readonly List<RenderableSprite> _simulationSprites = new List<RenderableSprite>();
        public readonly List<RenderableSprite> _drawList = new List<RenderableSprite>();
        public readonly List<FallingTreeInstance> _fallingTrees = new List<FallingTreeInstance>();

        public Dictionary<string, Texture2D> _compositeCache = new Dictionary<string, Texture2D>();

        private const int MAX_SPRITES = 4096;
        private readonly VertexPositionColorTexture[] _vertices = new VertexPositionColorTexture[MAX_SPRITES * 4];
        private readonly short[] _indices = new short[MAX_SPRITES * 6];
        private BasicEffect _basicEffect;
        private bool _isFirstLoad = true;
        public int builtCount = 0;
        public void LoadFromMap(Map map, PrefabManager prefabManager, GameState state, GraphicsDevice gd)
        {
            Clear();

            // Pre-calculate quad indices (0,1,2, 1,3,2)
            for (int i = 0; i < MAX_SPRITES; i++)
            {
                _indices[i * 6 + 0] = (short)(i * 4 + 0);
                _indices[i * 6 + 1] = (short)(i * 4 + 1);
                _indices[i * 6 + 2] = (short)(i * 4 + 2);
                _indices[i * 6 + 3] = (short)(i * 4 + 1);
                _indices[i * 6 + 4] = (short)(i * 4 + 3);
                _indices[i * 6 + 5] = (short)(i * 4 + 2);
            }

            if (_basicEffect == null)
            {
                _basicEffect = new BasicEffect(gd) { TextureEnabled = true, VertexColorEnabled = true };
            }

            if (map == null) return;

            // 1. Load Object Layers
            foreach (var layer in map.Layers)
            {
                if (layer is ObjectLayer objLayer && layer.Type == LayerType.Object)
                {
                    foreach (var obj in objLayer.Objects)
                    {
                        if (state.ActiveSave.DestroyedBaseIDs.Contains(obj.ID)) continue;
                        RegisterObject(obj, prefabManager);
                    }
                }
                else if (layer is ControlLayer ctrlLayer)
                {
                    foreach (var rect in ctrlLayer.Rectangles) { if (!state.ActiveSave.DestroyedBaseIDs.Contains(rect.ID)) RegisterObject(rect, prefabManager); }
                    foreach (var shape in ctrlLayer.Shapes) { if (!state.ActiveSave.DestroyedBaseIDs.Contains(shape.ID)) RegisterObject(shape, prefabManager); }
                    foreach (var pt in ctrlLayer.Points) { if (!state.ActiveSave.DestroyedBaseIDs.Contains(pt.ID)) RegisterObject(pt, prefabManager); }
                }
            }

            // 2. Load Placed Items
            foreach (var placedItem in state.ActiveSave.PlacedItems)
            {
                RegisterObject(placedItem, prefabManager);
            }

            RebuildStaticSprites(state);
        }
        // TREE CHOPPING & HIT PHYSICS

        public void TriggerHitShake(GameEntity entity, float playerWorldX)
        {
            float direction = playerWorldX < entity.Position.X ? 1f : -1f;
            entity.ShakeTimer = 0.35f;
            entity.ShakeDirection = direction;
        }

        public void SpawnFallingTree(GameEntity entity, ItemDefinition tool, NewPlayer player, GameState state)
        {
            if (entity?.Prefab == null) return;

            // Composite Trunk, Canopy and Overlays (excluding the Base stump which stays planted)
            var fallingLayers = entity.Prefab.AlternateStates.Keys
                .Where(k => !k.Equals("Base", StringComparison.OrdinalIgnoreCase))
                .OrderBy(k => entity.Prefab.AlternateStates[k].ZIndex)
                .ToList();

            Texture2D fallingTex = GetOrCreateComposite(entity.Prefab, fallingLayers, state);

            float fallDir = (player != null && player.Position.X > entity.Position.X) ? -1f : 1f;

            _fallingTrees.Add(new FallingTreeInstance
            {
                Texture = fallingTex,
                Position = entity.Position,
                Origin = entity.Prefab.Pivot,
                Direction = fallDir,
                Rotation = 0f,
                Timer = 0f,
                SourceEntity = entity,
                Tool = tool,
                Player = player
            });
        }

        public void Update(GameTime gameTime, GameState state)
        {
            float dt = (float)gameTime.ElapsedGameTime.TotalSeconds;

            // 1. Update Hit Shake Timers
            for (int i = 0; i < _allEntities.Count; i++)
            {
                var entity = _allEntities[i];
                if (entity.ShakeTimer > 0f)
                {
                    entity.ShakeTimer = Math.Max(0f, entity.ShakeTimer - dt);
                }
            }

            // 2. Update Physical Falling Trees
            for (int i = _fallingTrees.Count - 1; i >= 0; i--)
            {
                var tree = _fallingTrees[i];
                tree.Timer += dt;
                float progress = Math.Clamp(tree.Timer / FallingTreeInstance.DURATION, 0f, 1f);

                // Cubic Gravity Ease-In Curve (Starts slow, accelerates rapidly to ground)
                float gravityCurve = progress * progress * progress;
                tree.Rotation = gravityCurve * (MathHelper.PiOver2 * tree.Direction);

                state.Bus.Publish(new TreeImpactGameCommand
                {
                    Entity = tree.SourceEntity,
                    Position = tree.Position
                });

                // Ground Impact Slam
                if (progress >= 1.0f)
                {
                    _fallingTrees.RemoveAt(i);

                    // Award loot through LootManager on ground contact
                    string lootSummary = state.LootManager.AwardLoot(tree.SourceEntity, tree.Tool, "Chop", tree.Player);
                    state.Debug_LastCommand = $"Tree Fell! {lootSummary}";
                }
            }

            // 3. Dynamic Building Cutaway Detection
            if (state.Player != null)
            {
                Vector2 playerFoot = state.Player.Foot;

                foreach (var entity in _allEntities)
                {
                    if (!entity.IsActive || entity.Prefab == null) continue;

                    string type = entity.GetProperty("Type", "Prop");
                    if (type == "Building")
                    {
                        float left = entity.Position.X - entity.Prefab.Pivot.X;
                        float top = entity.Position.Y - entity.Prefab.Pivot.Y;
                        float width = entity.Prefab.CanvasSize.X;
                        float height = entity.Prefab.CanvasSize.Y;

                        RectangleF interiorZone = new RectangleF(left + 8f, top + 16f, Math.Max(1f, width - 16f), Math.Max(1f, height - 24f));
                        bool isPlayerInside = interiorZone.Contains(playerFoot);
                        bool wasInside = entity.GetProperty("PlayerInside", "False").Equals("True", StringComparison.OrdinalIgnoreCase);

                        if (isPlayerInside != wasInside)
                        {
                            entity.BaseData.Properties["PlayerInside"] = new MapProperty(PropertyType.Boolean, isPlayerInside.ToString());
                            RefreshEntityVisuals(entity.BaseData.ID, state);
                        }
                    }
                }
            }
        }






        // --- LAYER LOGIC ---
        private List<string> GetActiveLayersForEntity(GameEntity entity, GameState state)
        {
            var activeLayers = new List<string>();
            string type = entity.GetProperty("Type", "Prop");
            bool isChopped = entity.GetProperty("Chopped", "False").Equals("True", StringComparison.OrdinalIgnoreCase);

            if (type == "Tree")
            {
                if (entity.Prefab.AlternateStates.ContainsKey("Base")) activeLayers.Add("Base");

                if (!isChopped)
                {
                    if (entity.Prefab.AlternateStates.ContainsKey("Trunk")) activeLayers.Add("Trunk");

                    // Seasonal Canopy with Single "Canopy" Fallback
                    string seasonCanopy = "Canopy_" + state.Calendar.CurrentSeason;
                    if (entity.Prefab.AlternateStates.ContainsKey(seasonCanopy))
                        activeLayers.Add(seasonCanopy);
                    else if (entity.Prefab.AlternateStates.ContainsKey("Canopy"))
                        activeLayers.Add("Canopy");
                    else if (entity.Prefab.AlternateStates.ContainsKey("Canopy_Summer"))
                        activeLayers.Add("Canopy_Summer");

                    // Overlays
                    if (state.Calendar.CurrentSeason == Season.Winter && entity.Prefab.AlternateStates.ContainsKey("Overlay_Snow"))
                        activeLayers.Add("Overlay_Snow");
                    if (entity.Prefab.AlternateStates.ContainsKey("Overlay_Moss") && entity.GetProperty("HasMoss", "True") == "True")
                        activeLayers.Add("Overlay_Moss");
                    if (entity.Prefab.AlternateStates.ContainsKey("Overlay_Fruits") && entity.GetProperty("HasFruit", "False") == "True")
                        activeLayers.Add("Overlay_Fruits");
                }
            }
            else if (type == "Building")
            {
                bool playerInside = entity.GetProperty("PlayerInside", "False").Equals("True", StringComparison.OrdinalIgnoreCase);

                if (!playerInside)
                {
                    if (entity.Prefab.AlternateStates.ContainsKey("Exterior")) activeLayers.Add("Exterior");
                    if (entity.Prefab.AlternateStates.ContainsKey("Roof")) activeLayers.Add("Roof");
                    if (state.Calendar.CurrentSeason == Season.Winter && entity.Prefab.AlternateStates.ContainsKey("Overlay_Snow")) activeLayers.Add("Overlay_Snow");
                }
                else
                {
                    if (entity.Prefab.AlternateStates.ContainsKey("InteriorBG")) activeLayers.Add("InteriorBG");
                    if (entity.Prefab.AlternateStates.ContainsKey("InteriorFG")) activeLayers.Add("InteriorFG");
                }
            }
            else
            {
                foreach (var kvp in entity.Prefab.AlternateStates)
                {
                    if (entity.GetProperty(kvp.Key, "True") == "True") activeLayers.Add(kvp.Key);
                }
            }

            activeLayers.Sort((a, b) => entity.Prefab.AlternateStates[a].ZIndex.CompareTo(entity.Prefab.AlternateStates[b].ZIndex));
            return activeLayers;
        }

        // --- COMPOSITOR & PALETTE SWAPPER ---
        private Color ParseHex(string hex)
        {
            if (string.IsNullOrEmpty(hex)) return Color.White;
            if (hex.StartsWith("#")) hex = hex.Substring(1);
            if (hex.Length != 6) return Color.White;

            byte r = Convert.ToByte(hex.Substring(0, 2), 16);
            byte g = Convert.ToByte(hex.Substring(2, 2), 16);
            byte b = Convert.ToByte(hex.Substring(4, 2), 16);
            return new Color((int)r, (int)g, (int)b, 255);
        }

        private Texture2D ApplyPaletteSwap(Texture2D source, Rectangle srcRect, Dictionary<string, string> paletteMap, GraphicsDevice gd)
        {
            if (paletteMap == null || paletteMap.Count == 0) return source;

            Color[] data = new Color[srcRect.Width * srcRect.Height];
            source.GetData(0, srcRect, data, 0, data.Length);

            var fastMap = new Dictionary<Color, Color>();
            foreach (var kvp in paletteMap)
            {
                Color orig = ParseHex(kvp.Key);
                Color repl = ParseHex(kvp.Value);
                fastMap[new Color((int)orig.R, orig.G, orig.B, 255)] = new Color((int)repl.R, repl.G, repl.B, 255);
            }

            for (int i = 0; i < data.Length; i++)
            {
                if (data[i].A < 10) continue;

                Color rawRGB = new Color((int)data[i].R, (int)data[i].G, (int)data[i].B, 255);

                if (fastMap.TryGetValue(rawRGB, out Color newColor))
                {
                    data[i] = new Color(newColor.R, newColor.G, newColor.B, data[i].A);
                }
            }

            Texture2D newTex = new Texture2D(gd, srcRect.Width, srcRect.Height);
            newTex.SetData(data);
            return newTex;
        }

        public Texture2D GetOrCreateComposite(ObjectPrefab prefab, List<string> activeStates, GameState state)
        {
            string cacheKey = prefab.ID + "_" + string.Join("_", activeStates);
            if (_compositeCache.TryGetValue(cacheKey, out var existingTex) && existingTex != null && !existingTex.IsDisposed)
                return existingTex;

            var gd = state?._gd ?? _basicEffect.GraphicsDevice;
            var oldTargets = gd.GetRenderTargets();

            int width = Math.Max(16, prefab.CanvasSize.X);
            int height = Math.Max(16, prefab.CanvasSize.Y);

            RenderTarget2D rt = new RenderTarget2D(gd, width, height, false, SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents);

            gd.SetRenderTarget(rt);
            gd.Clear(Color.Transparent);

            var tempTextures = new List<Texture2D>();

            using (var sb = new SpriteBatch(gd))
            {
                sb.Begin(samplerState: SamplerState.PointClamp, blendState: BlendState.AlphaBlend);

                foreach (var stateKey in activeStates)
                {
                    if (prefab.AlternateStates.TryGetValue(stateKey, out var layerData))
                    {
                        if (!layerData.Visible) continue;

                        var layerTex = state?.Assets.GetAtlas(layerData.AtlasName);
                        if (layerTex != null)
                        {
                            Vector2 drawPos = layerData.Offset.ToVector2() - layerData.Pivot.ToVector2();

                            Dictionary<string, string> activePalette = layerData.PaletteMap;
                            if (layerData.Variants != null && !string.IsNullOrEmpty(layerData.ActiveVariant) &&
                                layerData.Variants.TryGetValue(layerData.ActiveVariant, out var vData) && vData.PaletteMap != null)
                            {
                                activePalette = vData.PaletteMap;
                            }

                            if (activePalette != null && activePalette.Count > 0)
                            {
                                Texture2D swappedTex = ApplyPaletteSwap(layerTex, layerData.SourceRect, activePalette, gd);
                                sb.Draw(swappedTex, drawPos, Color.White);
                                tempTextures.Add(swappedTex);
                            }
                            else
                            {
                                sb.Draw(layerTex, drawPos, layerData.SourceRect, Color.White);
                            }
                        }
                    }
                }
                sb.End();
            }

            foreach (var temp in tempTextures) temp.Dispose();
            gd.SetRenderTargets(oldTargets);

            _compositeCache[cacheKey] = rt;
            return rt;
        }

        // STATIC SPRITE BUILDER & SORTING
        public void RebuildStaticSprites(GameState state)
        {
            _staticSprites.Clear();
            _simulationSprites.Clear();

            foreach (var entity in _allEntities)
            {
                if (!entity.IsActive) continue;

                if (entity.BaseData is PropObject prop && entity.Prefab != null)
                {
                    List<string> activeLayers = GetActiveLayersForEntity(entity, state);
                    Texture2D finalTexture = GetOrCreateComposite(entity.Prefab, activeLayers, state);

                    string type = entity.GetProperty("Type", "Prop");
                    bool isChopped = entity.GetProperty("Chopped", "False").Equals("True", StringComparison.OrdinalIgnoreCase);

                    bool hasSway = activeLayers.Any(l => entity.Prefab.AlternateStates.ContainsKey(l) && entity.Prefab.AlternateStates[l].Sway);

                    float pMask = 0f;
                    if (type == "Tree" && !isChopped)
                    {
                        float rawHeight = entity.Prefab.CanvasSize.Y;
                        pMask = MathHelper.Clamp((rawHeight - 64f) / (320f - 64f), 0f, 1f);
                    }
                    if (hasSway) pMask += 0.5f;

                    string atlasName = "Building";
                    if (type == "Tree") atlasName = "Trees";
                    else if (entity.Prefab.AlternateStates.Count > 0)
                    {
                        var first = entity.Prefab.AlternateStates.Values.FirstOrDefault();
                        if (first != null && !string.IsNullOrEmpty(first.AtlasName))
                            atlasName = System.IO.Path.GetFileNameWithoutExtension(first.AtlasName);
                    }

                    float feetY = entity.Position.Y + (finalTexture.Height - entity.Prefab.Pivot.Y) * prop.Scale.Y;

                    _staticSprites.Add(new RenderableSprite
                    {
                        Entity = entity,
                        AtlasName = atlasName,
                        Texture = finalTexture,
                        Position = entity.Position,
                        SourceRect = new Rectangle(0, 0, finalTexture.Width, finalTexture.Height),
                        Origin = entity.Prefab.Pivot,
                        Scale = prop.Scale,
                        Rotation = prop.Rotation,
                        BaseWorldY = feetY,
                        DrawDepth = DepthUtil.Calculate(feetY),
                        ParallaxMask = Math.Min(pMask, 1.0f),
                        HasWindSway = hasSway,
                        StripHeight = entity.Prefab.GetStripHeight(),
                        Stiffness = entity.Prefab.GetStiffness(),
                        WaveLength = entity.Prefab.GetWaveLength(),
                        FlutterStr = entity.Prefab.GetFlutterStr()
                    });
                }
                else if (entity.BaseData is PlacedItemObject placedItem)
                {
                    var physDef = state.ItemManager.GetPhysicalDef(placedItem.ItemID);
                    if (physDef != null && physDef.Stages.Count > 0)
                    {
                        var tex = state.Assets.GetAtlas(physDef.AtlasName);
                        if (tex != null)
                        {
                            int stageIdx = Math.Min(placedItem.CurrentStageIndex, physDef.Stages.Count - 1);
                            var stage = physDef.Stages[stageIdx];
                            Rectangle srcRect = new Rectangle(stage.SpriteX * 16, stage.SpriteY * 16, physDef.CellWidth * 16, physDef.CellHeight * 16);
                            Vector2 pivot = new Vector2((physDef.CellWidth * 16) / 2f, physDef.CellHeight * 16);

                            _simulationSprites.Add(new RenderableSprite
                            {
                                Entity = entity,
                                AtlasName = physDef.AtlasName,
                                Texture = tex,
                                Position = entity.Position,
                                SourceRect = srcRect,
                                Origin = pivot,
                                Scale = Vector2.One,
                                Rotation = 0f,
                                BaseWorldY = entity.Position.Y,
                                DrawDepth = DepthUtil.Calculate(entity.Position.Y),
                                ParallaxMask = 0f,
                                HasWindSway = false
                            });
                        }
                    }
                }
            }

            // Plants & Crops
            foreach (var plant in state.ActiveSave.ActivePlants)
            {
                var def = state.plantManager.GetPlant(plant.PlantID);
                if (def == null || plant.CurrentStageIndex >= def.Stages.Count) continue;

                var stage = def.Stages[plant.CurrentStageIndex];
                var tex = state.Assets.GetAtlas(def.AtlasName);
                if (tex == null) continue;

                int w = def.CellWidth * 16;
                int h = def.CellHeight * 16;
                Rectangle srcRect = new Rectangle(stage.SpriteX * 16, stage.SpriteY * 16, w, h);
                Vector2 pivot = new Vector2(w / 2f, h);

                _staticSprites.Add(new RenderableSprite
                {
                    AtlasName = def.AtlasName,
                    Texture = tex,
                    Position = plant.Position,
                    SourceRect = srcRect,
                    Origin = pivot,
                    Scale = Vector2.One,
                    Rotation = 0f,
                    BaseWorldY = plant.Position.Y,
                    DrawDepth = DepthUtil.Calculate(plant.Position.Y),
                    ParallaxMask = 0f
                });
            }

            _isFirstLoad = true;
        }

        public void UpdateRenderList(GameState state)
        {
            _drawList.Clear();
            _drawList.AddRange(_staticSprites);
            _drawList.AddRange(_simulationSprites);

            // Add Player with submergence water cropping
            if (state.Player != null)
            {
                var P = state.Player;
                float groundHeight = state.WaterSystem.GetTerrainHeightAt(P.Foot);
                float shorelineWaterLevel = 100f / 255f;
                float submergeAmount = Math.Max(0.0f, shorelineWaterLevel - groundHeight);

                int sinkOffset = 0;
                if (submergeAmount > 0.0f)
                {
                    if (groundHeight <= (40f / 255f)) sinkOffset = 26;
                    else sinkOffset = (int)(submergeAmount * 16f);
                }

                Rectangle croppedSource = new Rectangle(P.SourceRect.X, P.SourceRect.Y, P.SourceRect.Width, P.SourceRect.Height - sinkOffset);
                Vector2 adjustedOrigin = new Vector2(P.Origin.X, P.Origin.Y - sinkOffset);

                _drawList.Add(new RenderableSprite
                {
                    AtlasName = "Player",
                    Texture = P.Texture,
                    Position = P.Position,
                    SourceRect = croppedSource,
                    Origin = adjustedOrigin,
                    Scale = Vector2.One,
                    Rotation = 0f,
                    ParallaxMask = 0.0f
                });
            }

            // Recalculate foot depth
            for (int i = 0; i < _drawList.Count; i++)
            {
                var sprite = _drawList[i];
                float physicalFeetY = sprite.Position.Y + (sprite.SourceRect.Height - sprite.Origin.Y) * sprite.Scale.Y;
                sprite.BaseWorldY = physicalFeetY;
                sprite.DrawDepth = DepthUtil.Calculate(physicalFeetY);
                _drawList[i] = sprite;
            }

            SpriteSorter.Sort(_drawList, !_isFirstLoad);
            _isFirstLoad = false;
        }


        // DEDICATED ALBEDO PASS WITH SHAKE & FALLING TIMBER

        public void DrawAlbedoPass(GraphicsDevice gd, Camera camera, bool enableParallax, float parallaxStrength, List<RenderableSprite> renderList, WeatherSimulator weather = null, GameTime gameTime = null)
        {
            if (renderList.Count == 0 && _fallingTrees.Count == 0) return;
            SetupRenderState(gd, camera);

            float totalSec = gameTime != null ? (float)gameTime.TotalGameTime.TotalSeconds : 0f;
            WindWaveSample wind = weather != null
                ? weather.SampleWindWave(totalSec, 12.0f)
                : new WindWaveSample { Direction = new Vector2(1, 0), Velocity = 2.5f, GustAmplitude = 6f, TimeStepped = totalSec };

            int spriteCount = 0;
            Texture2D currentTexture = null;

            // 1. Draw Sprites with Multi-Strip Sway and Decaying Hit Shake
            foreach (var sprite in renderList)
            {
                // Calculate elastic hit shake
                float shakeOffset = 0f;
                if (sprite.Entity != null && sprite.Entity.ShakeTimer > 0f)
                {
                    shakeOffset = MathF.Sin(sprite.Entity.ShakeTimer * 45f) * (sprite.Entity.ShakeTimer * 10f) * sprite.Entity.ShakeDirection;
                }

                if (sprite.HasWindSway && sprite.Rotation == 0f)
                {
                    int stripH = Math.Max(1, sprite.StripHeight);
                    int totalH = sprite.SourceRect.Height;
                    float pivotY = sprite.Origin.Y * sprite.Scale.Y;

                    for (int y = 0; y < totalH; y += stripH)
                    {
                        if (spriteCount >= MAX_SPRITES || (currentTexture != null && currentTexture != sprite.Texture))
                        {
                            FlushBatch(gd, _basicEffect, currentTexture, spriteCount);
                            spriteCount = 0;
                        }
                        currentTexture = sprite.Texture;

                        int currentStripH = Math.Min(stripH, totalH - y);
                        float localY = y * sprite.Scale.Y;

                        // Canopy flex ratio
                        float flex = (localY < pivotY) ? MathF.Pow((pivotY - localY) / Math.Max(1f, pivotY), 1.6f) : 0f;

                        // Calculate displacement combining wind wave and axe strike wobble
                        float horizontalShift = CalculateStripDisplacement(
                            sprite.Position, localY, pivotY,
                            sprite.Stiffness, sprite.WaveLength, sprite.FlutterStr, wind) + (shakeOffset * flex);

                        float left = -sprite.Origin.X * sprite.Scale.X + horizontalShift;
                        float right = (sprite.SourceRect.Width - sprite.Origin.X) * sprite.Scale.X + horizontalShift;
                        float top = -sprite.Origin.Y * sprite.Scale.Y + localY;
                        float bottom = top + (currentStripH * sprite.Scale.Y);

                        Vector2 tl = new Vector2(sprite.Position.X + left, sprite.Position.Y + top);
                        Vector2 tr = new Vector2(sprite.Position.X + right, sprite.Position.Y + top);
                        Vector2 bl = new Vector2(sprite.Position.X + left, sprite.Position.Y + bottom);
                        Vector2 br = new Vector2(sprite.Position.X + right, sprite.Position.Y + bottom);

                        float texW = 1f / currentTexture.Width;
                        float texH = 1f / currentTexture.Height;
                        float u0 = (sprite.SourceRect.X * texW) + (0.1f * texW);
                        float u1 = ((sprite.SourceRect.Right) * texW) - (0.1f * texW);
                        float v0 = ((sprite.SourceRect.Y + y) * texH) + (0.1f * texH);
                        float v1 = ((sprite.SourceRect.Y + y + currentStripH) * texH) - (0.1f * texH);

                        int vIdx = spriteCount * 4;
                        _vertices[vIdx + 0] = new VertexPositionColorTexture(new Vector3(tl, 0), Color.White, new Vector2(u0, v0));
                        _vertices[vIdx + 1] = new VertexPositionColorTexture(new Vector3(tr, 0), Color.White, new Vector2(u1, v0));
                        _vertices[vIdx + 2] = new VertexPositionColorTexture(new Vector3(bl, 0), Color.White, new Vector2(u0, v1));
                        _vertices[vIdx + 3] = new VertexPositionColorTexture(new Vector3(br, 0), Color.White, new Vector2(u1, v1));
                        spriteCount++;
                    }
                }
                else
                {
                    if (spriteCount >= MAX_SPRITES || (currentTexture != null && currentTexture != sprite.Texture))
                    {
                        FlushBatch(gd, _basicEffect, currentTexture, spriteCount);
                        spriteCount = 0;
                    }
                    currentTexture = sprite.Texture;

                    CalculateSpriteGeometry(sprite, camera, enableParallax, parallaxStrength, out Vector2 tl, out Vector2 tr, out Vector2 bl, out Vector2 br);

                    if (shakeOffset != 0f)
                    {
                        var sVec = new Vector2(shakeOffset, 0);
                        tl += sVec; tr += sVec; bl += sVec; br += sVec;
                    }

                    float texW = 1f / currentTexture.Width; float texH = 1f / currentTexture.Height;
                    float u0 = (sprite.SourceRect.X * texW) + (0.1f * texW); float v0 = (sprite.SourceRect.Y * texH) + (0.1f * texH);
                    float u1 = ((sprite.SourceRect.Right) * texW) - (0.1f * texW); float v1 = ((sprite.SourceRect.Bottom) * texH) - (0.1f * texH);

                    int vIdx = spriteCount * 4;
                    _vertices[vIdx + 0] = new VertexPositionColorTexture(new Vector3(tl, 0), Color.White, new Vector2(u0, v0));
                    _vertices[vIdx + 1] = new VertexPositionColorTexture(new Vector3(tr, 0), Color.White, new Vector2(u1, v0));
                    _vertices[vIdx + 2] = new VertexPositionColorTexture(new Vector3(bl, 0), Color.White, new Vector2(u0, v1));
                    _vertices[vIdx + 3] = new VertexPositionColorTexture(new Vector3(br, 0), Color.White, new Vector2(u1, v1));
                    spriteCount++;
                }
            }

            // 2. Draw Falling Tree Canopies (90-Degree Gravity Arc)
            foreach (var falling in _fallingTrees)
            {
                if (spriteCount >= MAX_SPRITES || (currentTexture != null && currentTexture != falling.Texture))
                {
                    FlushBatch(gd, _basicEffect, currentTexture, spriteCount);
                    spriteCount = 0;
                }
                currentTexture = falling.Texture;

                CalculateSpriteGeometry(
                    new RenderableSprite
                    {
                        Position = falling.Position,
                        Origin = falling.Origin,
                        Rotation = falling.Rotation,
                        Scale = Vector2.One,
                        SourceRect = new Rectangle(0, 0, falling.Texture.Width, falling.Texture.Height)
                    },
                    camera, false, 0f,
                    out Vector2 ftl, out Vector2 ftr, out Vector2 fbl, out Vector2 fbr
                );

                int vIdx = spriteCount * 4;
                _vertices[vIdx + 0] = new VertexPositionColorTexture(new Vector3(ftl, 0), Color.White, new Vector2(0, 0));
                _vertices[vIdx + 1] = new VertexPositionColorTexture(new Vector3(ftr, 0), Color.White, new Vector2(1, 0));
                _vertices[vIdx + 2] = new VertexPositionColorTexture(new Vector3(fbl, 0), Color.White, new Vector2(0, 1));
                _vertices[vIdx + 3] = new VertexPositionColorTexture(new Vector3(fbr, 0), Color.White, new Vector2(1, 1));
                spriteCount++;
            }

            if (spriteCount > 0) FlushBatch(gd, _basicEffect, currentTexture, spriteCount);
        }

        // UTILITIES & GEOMETRY

        private void SetupRenderState(GraphicsDevice gd, Camera camera)
        {
            gd.BlendState = BlendState.AlphaBlend;
            gd.DepthStencilState = DepthStencilState.None;
            gd.RasterizerState = RasterizerState.CullNone;
            gd.SamplerStates[0] = SamplerState.PointClamp;

            _basicEffect.World = Matrix.Identity;
            _basicEffect.View = Matrix.Identity;
            _basicEffect.Projection = camera.SimWVP;
        }

        private void CalculateSpriteGeometry(RenderableSprite sprite, Camera camera, bool enableParallax, float parallaxStrength, out Vector2 tl, out Vector2 tr, out Vector2 bl, out Vector2 br)
        {
            float left = -sprite.Origin.X * sprite.Scale.X;
            float right = (sprite.SourceRect.Width - sprite.Origin.X) * sprite.Scale.X;
            float top = -sprite.Origin.Y * sprite.Scale.Y;
            float bottom = (sprite.SourceRect.Height - sprite.Origin.Y) * sprite.Scale.Y;

            float cos = 1f, sin = 0f;
            if (sprite.Rotation != 0f)
            {
                cos = (float)Math.Cos(sprite.Rotation);
                sin = (float)Math.Sin(sprite.Rotation);
            }

            tl = new Vector2(sprite.Position.X + (left * cos - top * sin), sprite.Position.Y + (left * sin + top * cos));
            tr = new Vector2(sprite.Position.X + (right * cos - top * sin), sprite.Position.Y + (right * sin + top * cos));
            bl = new Vector2(sprite.Position.X + (left * cos - bottom * sin), sprite.Position.Y + (left * sin + bottom * cos));
            br = new Vector2(sprite.Position.X + (right * cos - bottom * sin), sprite.Position.Y + (right * sin + bottom * cos));

            if (enableParallax && sprite.ParallaxMask > 0)
            {
                Vector2 camOffset = sprite.Position - camera.Position;
                Vector2 shift = camOffset * parallaxStrength * sprite.ParallaxMask;
                tl += shift; tr += shift;
            }
        }

        private void FlushBatch(GraphicsDevice gd, Effect effect, Texture2D texture, int spriteCount)
        {
            if (spriteCount == 0 || texture == null) return;
            if (effect is BasicEffect basic) basic.Texture = texture;

            foreach (var pass in effect.CurrentTechnique.Passes)
            {
                pass.Apply();
                gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, _vertices, 0, spriteCount * 4, _indices, 0, spriteCount * 2);
            }
        }

        public static float CalculateStripDisplacement(Vector2 worldPos, float localY, float pivotY, float stiffness, float waveLength, float flutterStr, WindWaveSample wind)
        {
            if (localY >= pivotY) return 0f;

            float normHeight = (pivotY - localY) / Math.Max(1f, pivotY);
            float flex = MathF.Pow(normHeight, 1.6f) * (1.0f - stiffness * 0.75f);

            float spatialCoord = Vector2.Dot(worldPos, wind.Direction);
            float wavePhase = ((spatialCoord + (localY * 0.35f)) / Math.Max(waveLength, 1.0f)) - (wind.TimeStepped * wind.Velocity);

            float objHash = Hash(worldPos.X, worldPos.Y);
            float phaseJitter = (objHash - 0.5f) * 1.5f;

            float gust = MathF.Sin(wavePhase + phaseJitter) * wind.GustAmplitude;
            float microFlutter = MathF.Sin(wind.TimeStepped * 7.5f + (localY * 0.15f) + (objHash * 6.283f)) * flutterStr * 4.0f;

            return MathF.Round((gust + microFlutter) * flex);
        }

        private static float Hash(float x, float y)
        {
            float n = MathF.Sin(x * 12.9898f + y * 78.233f) * 43758.5453f;
            return n - MathF.Floor(n);
        }

        public void RefreshEntityVisuals(string entityId, GameState state)
        {
            var entity = GetById(entityId);
            if (entity?.Prefab == null) return;

            for (int i = 0; i < _staticSprites.Count; i++)
            {
                if (_staticSprites[i].Position == entity.Position)
                {
                    var sprite = _staticSprites[i];
                    List<string> activeLayers = GetActiveLayersForEntity(entity, state);
                    sprite.Texture = GetOrCreateComposite(entity.Prefab, activeLayers, state);
                    sprite.SourceRect = new Rectangle(0, 0, sprite.Texture.Width, sprite.Texture.Height);

                    bool hasSway = activeLayers.Any(l => entity.Prefab.AlternateStates.ContainsKey(l) && entity.Prefab.AlternateStates[l].Sway);
                    sprite.ParallaxMask = hasSway ? 1.0f : 0f;

                    _staticSprites[i] = sprite;
                    break;
                }
            }
            _isFirstLoad = true;
        }

        private void RegisterObject(MapObject obj, PrefabManager prefabManager)
        {
            var entity = new GameEntity
            {
                BaseData = obj,
                Position = obj.Position,
                Prefab = (obj is PropObject prop) ? prefabManager.GetPrefab(prop.PrefabID) : null
            };
            entity.ActiveTags = obj.Tags ?? new HashSet<int>();
            if (entity.Prefab != null) entity.ActiveTags.UnionWith(entity.Prefab.Tags);
            _allEntities.Add(entity);
            _entitiesById[obj.ID] = entity;

            foreach (var tag in entity.ActiveTags)
            {
                if (!_entitiesByTag.ContainsKey(tag)) _entitiesByTag[tag] = new List<GameEntity>();
                _entitiesByTag[tag].Add(entity);
            }
        }

        public void RemoveEntity(string id)
        {
            if (_entitiesById.TryGetValue(id, out var entity))
            {
                _allEntities.Remove(entity);
                _entitiesById.Remove(id);
                foreach (var list in _entitiesByTag.Values) list.Remove(entity);
            }
        }

        public void AddDynamicEntity(MapObject obj, GameState state)
        {
            RegisterObject(obj, state.PrefabManager);
            RebuildStaticSprites(state);
        }

        public GameEntity GetById(string id) => _entitiesById.TryGetValue(id, out var e) ? e : null;
        public IReadOnlyList<GameEntity> GetByTag(int tag) => _entitiesByTag.TryGetValue(tag, out var list) ? list : new List<GameEntity>();

        public void Clear()
        {
            _allEntities.Clear();
            _entitiesById.Clear();
            _entitiesByTag.Clear();
            _fallingTrees.Clear();
        }
    




        public GameEntity GetEntity(string id) => _entitiesById.TryGetValue(id, out var e) ? e : null;
      
        // NEW: Type-safe CodeName tag query
        public IReadOnlyList<GameEntity> GetByTag(string codeName)
        {
            int id = TagManager.Instance?.GetId(codeName) ?? -1;
            if (id != -1 && _entitiesByTag.TryGetValue(id, out var list))
            {
                return list;
            }
            return new List<GameEntity>();
        }
        
        public void DrawDebugOverlays(SpriteBatch sb, GameState state)
        {
            float lineThickness = 1f / state.GameCamera.Zoom;

            foreach (var entity in _allEntities)
            {
                Color tagColor = Color.Magenta;
                if (entity.BaseData.Tags.Count > 0)
                {
                    var tagDef = state.tagManager.GetTag(entity.BaseData.Tags.First());
                    if (tagDef != null) tagColor = tagDef.TagColor;
                }

                if (state.DebugPool[GameBool.ShowShapes] || state.DebugPool[GameBool.ShowCollision])
                {
                    if (entity.BaseData is RectangleObject r)
                    {
                        var bounds = new RectangleF(r.Position, r.Size);
                        sb.DrawRectangle(bounds, tagColor, lineThickness);
                    }
                    else if (entity.BaseData is ShapeObject s)
                    {
                        var verts = s.Shape.Vertices;
                        for (int i = 0; i < verts.Count; i++) sb.DrawLine(verts[i], verts[(i + 1) % verts.Count], tagColor, lineThickness * 2);
                    }
                    else if (entity.BaseData is PointObject p)
                    {
                        sb.DrawCircle(p.Position, p.Radius, 16, tagColor, lineThickness);
                    }
                    else if (entity.BaseData is PropObject prop)
                    {
                        if (entity.Prefab != null)
                        {
                            int w = Math.Max(entity.Prefab.SourceRect.Width, entity.Prefab.CanvasSize.X);
                            int h = Math.Max(entity.Prefab.SourceRect.Height, entity.Prefab.CanvasSize.Y);
                            RectangleF bounds = new RectangleF(prop.Position.X - entity.Prefab.Pivot.X, prop.Position.Y - entity.Prefab.Pivot.Y, w * prop.Scale.X, h * prop.Scale.Y);
                            sb.DrawRectangle(bounds, tagColor, lineThickness);
                        }
                        else
                        {
                            // Draw an error box if the prefab is missing!
                            sb.DrawRectangle(new RectangleF(prop.Position.X - 8, prop.Position.Y - 8, 16, 16), Color.Red, lineThickness * 2);
                        }
                    }
                }
            }
        }

        // ==========================================
        // DEDICATED NORMAL PASS
        // ==========================================
        public void DrawNormalPass(GraphicsDevice gd, Camera camera, AssetLibrary assets, bool enableParallax, float parallaxStrength, List<RenderableSprite> renderList)
        {
            if (renderList.Count == 0) return;
            SetupRenderState(gd, camera);

            int spriteCount = 0;
            Texture2D currentTexture = null;

            foreach (var sprite in renderList)
            {
                Texture2D targetTex = assets.GetNormalAtlas(sprite.AtlasName);
                if (targetTex == null) continue;

                if (spriteCount >= MAX_SPRITES || (currentTexture != null && currentTexture != targetTex))
                {
                    FlushBatch(gd, _basicEffect, currentTexture, spriteCount);
                    spriteCount = 0;
                }
                currentTexture = targetTex;

                CalculateSpriteGeometry(sprite, camera, enableParallax, parallaxStrength, out Vector2 tl, out Vector2 tr, out Vector2 bl, out Vector2 br);

                float texW = 1f / currentTexture.Width; float texH = 1f / currentTexture.Height;
                float u0 = (sprite.SourceRect.X * texW) + (0.1f * texW); float v0 = (sprite.SourceRect.Y * texH) + (0.1f * texH);
                float u1 = ((sprite.SourceRect.Right) * texW) - (0.1f * texW); float v1 = ((sprite.SourceRect.Bottom) * texH) - (0.1f * texH);

                int vIdx = spriteCount * 4;
                _vertices[vIdx + 0] = new VertexPositionColorTexture(new Vector3(tl, 0), Color.White, new Vector2(u0, v0));
                _vertices[vIdx + 1] = new VertexPositionColorTexture(new Vector3(tr, 0), Color.White, new Vector2(u1, v0));
                _vertices[vIdx + 2] = new VertexPositionColorTexture(new Vector3(bl, 0), Color.White, new Vector2(u0, v1));
                _vertices[vIdx + 3] = new VertexPositionColorTexture(new Vector3(br, 0), Color.White, new Vector2(u1, v1));
                spriteCount++;
            }
            if (spriteCount > 0) FlushBatch(gd, _basicEffect, currentTexture, spriteCount);
        }

        // ==========================================
        // DEDICATED VOLUME DEPTH PASS
        // ==========================================
        public void DrawDepthPass(GraphicsDevice gd, Camera camera, bool enableParallax, float parallaxStrength, List<RenderableSprite> renderList)
        {
            if (renderList.Count == 0) return;

            // Overwrite G (Sorting) and B (Altitude). R is left 0. Alpha is 255.
            gd.BlendState = BlendState.Opaque;
            gd.DepthStencilState = DepthStencilState.None;
            gd.RasterizerState = RasterizerState.CullNone;
            gd.SamplerStates[0] = SamplerState.PointClamp;

            SetupRenderState(gd, camera);

            const float MAX_WORLD_ALTITUDE = 350f;
            float camTop = camera.SimViewBounds.Top;
            float camHeight = camera.SimViewBounds.Height;

            int spriteCount = 0;
            Texture2D currentTexture = null;

            foreach (var sprite in renderList)
            {
                if (spriteCount >= MAX_SPRITES || (currentTexture != null && currentTexture != sprite.Texture))
                {
                    FlushBatch(gd, _basicEffect, currentTexture, spriteCount);
                    spriteCount = 0;
                }
                currentTexture = sprite.Texture;

                CalculateSpriteGeometry(sprite, camera, enableParallax, parallaxStrength, out Vector2 tl, out Vector2 tr, out Vector2 bl, out Vector2 br);

                float texW = 1f / currentTexture.Width;
                float texH = 1f / currentTexture.Height;
                float u0 = (sprite.SourceRect.X * texW) + (0.1f * texW);
                float v0 = (sprite.SourceRect.Y * texH) + (0.1f * texH);
                float u1 = (sprite.SourceRect.Right * texW) - (0.1f * texW);
                float v1 = (sprite.SourceRect.Bottom * texH) - (0.1f * texH);

                // 1. GREEN CHANNEL: Constant Screen Depth across the entire quad face
                float screenDepth = DepthUtil.CalculateScreenDepth(sprite.BaseWorldY, camTop, camHeight);
                byte depthGreen = (byte)(screenDepth * 255f);

                // 2. BLUE CHANNEL: Pixel Altitude gradient (0 at feet, max at top of sprite)
                float physicalHeight = sprite.SourceRect.Height * sprite.Scale.Y;
                byte topAltBlue = (byte)MathHelper.Clamp((physicalHeight / MAX_WORLD_ALTITUDE) * 255f, 0f, 255f);

                // Vertex Colors: R=0, G=ScreenDepth, B=Altitude, A=255
                Color topColor = new Color(0, (int)depthGreen, topAltBlue, 255);
                Color botColor = new Color(0, (int)depthGreen, 0, 255); // Ground contact = 0 altitude

                int vIdx = spriteCount * 4;
                _vertices[vIdx + 0] = new VertexPositionColorTexture(new Vector3(tl, 0), topColor, new Vector2(u0, v0));
                _vertices[vIdx + 1] = new VertexPositionColorTexture(new Vector3(tr, 0), topColor, new Vector2(u1, v0));
                _vertices[vIdx + 2] = new VertexPositionColorTexture(new Vector3(bl, 0), botColor, new Vector2(u0, v1));
                _vertices[vIdx + 3] = new VertexPositionColorTexture(new Vector3(br, 0), botColor, new Vector2(u1, v1));
                spriteCount++;
            }

            if (spriteCount > 0) FlushBatch(gd, _basicEffect, currentTexture, spriteCount);
        }
     
    }
}