using Microsoft.Xna.Framework;
using Newtonsoft.Json;
using Pixel_Simulations.Data;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Pixel_Simulations
{
    public class PlantManager
    {
        public Dictionary<string, PlantDefinition> Plants { get; private set; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<int, List<PlantDefinition>> ForagesByMaskValue { get; private set; } = new();
        public Dictionary<int, PlantDefinition> PlantsBySeedItemId { get; private set; } = new();

        public void Load(string plantsJsonPath)
        {
            Plants.Clear();
            ForagesByMaskValue.Clear();
            PlantsBySeedItemId.Clear();

            if (!File.Exists(plantsJsonPath))
            {
                System.Diagnostics.Debug.WriteLine($"[PlantManager] Notice: {plantsJsonPath} not found.");
                return;
            }

            try
            {
                string json = File.ReadAllText(plantsJsonPath);
                var list = JsonConvert.DeserializeObject<List<PlantDefinition>>(json);

                if (list != null)
                {
                    foreach (var p in list)
                    {
                        Plants[p.ID] = p;
                        if (p.SeedItemID > 0)
                        {
                            PlantsBySeedItemId[p.SeedItemID] = p;
                        }
                        if (p.MaskSpawnValue > 0)
                        {
                            if (!ForagesByMaskValue.ContainsKey(p.MaskSpawnValue))
                                ForagesByMaskValue[p.MaskSpawnValue] = new List<PlantDefinition>();

                            ForagesByMaskValue[p.MaskSpawnValue].Add(p);
                        }
                    }
                    System.Diagnostics.Debug.WriteLine($"[PlantManager] Loaded {Plants.Count} plants and {ForagesByMaskValue.Count} spawn zones.");
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[PlantManager] Error loading plants.json: {ex.Message}");
            }
        }

        public PlantDefinition GetPlant(string id) =>
            Plants.TryGetValue(id, out var def) ? def : null;

        public PlantDefinition GetPlantBySeedItem(int seedItemId) =>
            PlantsBySeedItemId.TryGetValue(seedItemId, out var def) ? def : null;

        public PlantDefinition FindPlantBySeed(ItemDefinition seedItem)
        {
            if (seedItem == null) return null;

            var plantTag = seedItem.ItemTags.FirstOrDefault(t => t.StartsWith("plant:", StringComparison.OrdinalIgnoreCase));
            if (plantTag != null)
            {
                string pid = plantTag.Substring(6);
                if (Plants.TryGetValue(pid, out var p)) return p;
            }

            string cleanName = seedItem.Name.Replace("Seeds", "").Replace("Seed", "").Trim();
            return Plants.Values.FirstOrDefault(p => p.Name.Equals(cleanName, StringComparison.OrdinalIgnoreCase) ||
                                                    p.ID.Equals(cleanName, StringComparison.OrdinalIgnoreCase));
        }

        public void StepDailyWildForageSpawning(GameState state)
        {
            if (state.CurrentMap == null || state.TerrainMaskChunks == null || state.TerrainMaskChunks.Count == 0) return;

            string curSeason = state.Calendar.CurrentSeason.ToString().ToLower();
            string curPhase = state.Calendar.GetCurrentPhase().ToString().ToLower();
            string phaseKey = $"{curSeason}_{curPhase}";

            Random rand = new Random();
            const int MAX_ZONE_CAPACITY = 24;
            const float MIN_DISTANCE_PIXELS = 40f;

            var plantsByZone = state.ActiveSave.ActivePlants
                .Where(p => p.IsWildForage)
                .GroupBy(p => (int)state.GetMaskColorAt(p.Position).G)
                .ToDictionary(g => g.Key, g => g.Count());

            foreach (var kvp in ForagesByMaskValue)
            {
                int zoneId = kvp.Key;
                if (zoneId <= 0) continue;

                int currentCount = plantsByZone.GetValueOrDefault(zoneId, 0);
                if (currentCount >= MAX_ZONE_CAPACITY) continue;

                int dailyAttempts = rand.Next(1, 4);

                var activeEligible = kvp.Value.Where(p =>
                    p.Category != BotanicalClass.DomesticCrop &&
                    p.Schedule != null && p.Schedule.Contains(phaseKey)
                ).ToList();

                if (activeEligible.Count == 0) continue;

                int totalWeight = activeEligible.Sum(p => Math.Max(1, p.SpawnWeight));

                for (int i = 0; i < dailyAttempts; i++)
                {
                    if (currentCount >= MAX_ZONE_CAPACITY) break;

                    int roll = rand.Next(totalWeight);
                    PlantDefinition chosen = activeEligible[0];
                    int acc = 0;
                    foreach (var p in activeEligible)
                    {
                        acc += Math.Max(1, p.SpawnWeight);
                        if (roll <= acc) { chosen = p; break; }
                    }

                    Vector2? spawnTile = FindRandomOpenZoneTile(state, zoneId, MIN_DISTANCE_PIXELS);
                    if (!spawnTile.HasValue) continue;

                    // FIX A: Uses SpawnMature boolean cleanly
                    int startStage = chosen.SpawnMature
                        ? Math.Max(0, chosen.Stages.FindIndex(s => s.IsHarvestable))
                        : 0;

                    Point soilCell = new Point((int)Math.Floor(spawnTile.Value.X / 16f), (int)Math.Floor((spawnTile.Value.Y - 8f) / 16f));

                    var instance = new PlantInstance
                    {
                        PlantID = chosen.ID,
                        Position = spawnTile.Value,
                        CurrentStageIndex = startStage,
                        DaysInStage = 0,
                        IsWildForage = true,
                        SoilCell = soilCell
                    };

                    state.ActiveSave.ActivePlants.Add(instance);
                    currentCount++;
                }
            }

            state._entityManager.RebuildStaticSprites(state);
        }

        public void SpawnSeasonalWildForages(GameState state)
        {
            if (state.CurrentMap == null || state.TerrainMaskChunks == null || state.TerrainMaskChunks.Count == 0) return;

            string curSeason = state.Calendar.CurrentSeason.ToString().ToLower();
            string curPhase = state.Calendar.GetCurrentPhase().ToString().ToLower();
            string phaseKey = $"{curSeason}_{curPhase}";

            int chunkSize = MaskLayer.CHUNK_PIXEL_SIZE;
            Random rand = new Random(state.WorldSeed + state.Calendar.Year * 100 + state.Calendar.Day);

            foreach (var kvp in state.TerrainMaskChunks)
            {
                Point chunkCoord = kvp.Key;
                var maskTex = kvp.Value;
                Color[] maskPixels = new Color[chunkSize * chunkSize];
                maskTex.GetData(maskPixels);

                float chunkWorldX = chunkCoord.X * chunkSize;
                float chunkWorldY = chunkCoord.Y * chunkSize;

                for (int py = 0; py < chunkSize; py += 16)
                {
                    for (int px = 0; px < chunkSize; px += 16)
                    {
                        Color maskCol = maskPixels[py * chunkSize + px];
                        int greenByte = maskCol.G;

                        if (greenByte > 0 && ForagesByMaskValue.TryGetValue(greenByte, out var eligiblePlants))
                        {
                            var forages = eligiblePlants.Where(p => p.Category != BotanicalClass.DomesticCrop).ToList();
                            if (forages.Count == 0) continue;

                            // Tile center and bottom pivot
                            Point soilCell = new Point((int)((chunkWorldX + px) / 16), (int)((chunkWorldY + py) / 16));
                            Vector2 worldPos = new Vector2(soilCell.X * 16f + 8f, soilCell.Y * 16f + 16f);

                            if (state.ActiveSave.ActivePlants.Any(p => p.SoilCell == soilCell)) continue;

                            var activeMatches = forages.Where(p =>
                                (p.Schedule != null && p.Schedule.Contains(phaseKey)) ||
                                (p.AllowedSeasons != null && p.AllowedSeasons.Contains(curSeason))
                            ).ToList();

                            if (activeMatches.Count == 0) continue;

                            if (rand.NextDouble() < 0.25)
                            {
                                var chosenPlant = activeMatches[rand.Next(activeMatches.Count)];

                                // FIX A: Uses SpawnMature boolean cleanly
                                int startingStage = chosenPlant.SpawnMature
                                    ? Math.Max(0, chosenPlant.Stages.FindIndex(s => s.IsHarvestable))
                                    : 0;

                                var instance = new PlantInstance
                                {
                                    PlantID = chosenPlant.ID,
                                    Position = worldPos,
                                    CurrentStageIndex = startingStage,
                                    DaysInStage = 0,
                                    IsWildForage = true,
                                    IsWateredToday = true,
                                    SoilCell = soilCell
                                };

                                state.ActiveSave.ActivePlants.Add(instance);
                            }
                        }
                    }
                }
            }

            state._entityManager.RebuildStaticSprites(state);
        }

        public int ForceSpawnForages(GameState state)
        {
            if (state.CurrentMap == null || state.TerrainMaskChunks == null || state.TerrainMaskChunks.Count == 0) return 0;

            int spawnedCount = 0;
            int chunkSize = MaskLayer.CHUNK_PIXEL_SIZE;

            foreach (var kvp in state.TerrainMaskChunks)
            {
                Point chunkCoord = kvp.Key;
                var maskTex = kvp.Value;
                Color[] maskPixels = new Color[chunkSize * chunkSize];
                maskTex.GetData(maskPixels);

                float chunkWorldX = chunkCoord.X * chunkSize;
                float chunkWorldY = chunkCoord.Y * chunkSize;

                for (int py = 0; py < chunkSize; py += 32)
                {
                    for (int px = 0; px < chunkSize; px += 32)
                    {
                        Color maskCol = maskPixels[py * chunkSize + px];
                        int greenByte = maskCol.G;

                        if (greenByte > 0 && ForagesByMaskValue.TryGetValue(greenByte, out var eligiblePlants))
                        {
                            Point soilCell = new Point((int)((chunkWorldX + px) / 16), (int)((chunkWorldY + py) / 16));
                            Vector2 worldPos = new Vector2(soilCell.X * 16f + 8f, soilCell.Y * 16f + 16f);

                            if (state.ActiveSave.ActivePlants.Any(p => p.SoilCell == soilCell)) continue;

                            var chosenPlant = eligiblePlants.FirstOrDefault(p => p.Category != BotanicalClass.DomesticCrop);
                            if (chosenPlant == null) continue;

                            // Spawn directly as mature/harvestable during force-spawn testing
                            int startStage = chosenPlant.Stages.FindIndex(s => s.IsHarvestable);
                            if (startStage < 0) startStage = chosenPlant.Stages.Count - 1;

                            var instance = new PlantInstance
                            {
                                PlantID = chosenPlant.ID,
                                Position = worldPos,
                                CurrentStageIndex = startStage,
                                DaysInStage = 0,
                                IsWildForage = true,
                                SoilCell = soilCell
                            };

                            state.ActiveSave.ActivePlants.Add(instance);
                            spawnedCount++;
                        }
                    }
                }
            }

            state._entityManager.RebuildStaticSprites(state);
            return spawnedCount;
        }

        private Vector2? FindRandomOpenZoneTile(GameState state, int targetZone, float minDistance)
        {
            Random rand = new Random();
            int chunkSize = MaskLayer.CHUNK_PIXEL_SIZE;
            var chunkList = state.TerrainMaskChunks.ToList();
            if (chunkList.Count == 0) return null;

            for (int t = 0; t < 15; t++)
            {
                var kvp = chunkList[rand.Next(chunkList.Count)];
                int lx = (rand.Next(chunkSize / 16)) * 16;
                int ly = (rand.Next(chunkSize / 16)) * 16;

                Point soilCell = new Point((int)((kvp.Key.X * chunkSize + lx) / 16), (int)((kvp.Key.Y * chunkSize + ly) / 16));
                Vector2 worldPos = new Vector2(soilCell.X * 16f + 8f, soilCell.Y * 16f + 16f);

                Color maskCol = state.GetMaskColorAt(new Vector2(worldPos.X, worldPos.Y - 8f));

                if (maskCol.G == targetZone)
                {
                    bool tooClose = state.ActiveSave.ActivePlants.Any(p => Vector2.Distance(p.Position, worldPos) < minDistance);
                    if (!tooClose) return worldPos;
                }
            }

            return null;
        }
    }
}