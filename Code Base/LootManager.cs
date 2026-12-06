using Microsoft.Xna.Framework;
using Newtonsoft.Json;
using Pixel_Simulations.Data;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Pixel_Simulations
{
    [JsonObject(MemberSerialization.OptIn)]
    public class LootTableData
    {
        [JsonProperty("ID")] public string ID { get; set; }
        [JsonProperty("Name")] public string Name { get; set; }
        [JsonProperty("Category")] public string Category { get; set; }
        [JsonProperty("Action")] public string Action { get; set; }
        [JsonProperty("RequiredToolUsage")] public string RequiredToolUsage { get; set; }
        [JsonProperty("TargetTag")] public string TargetTag { get; set; }
        [JsonProperty("Drops")] public List<LootDropEntry> Drops { get; set; } = new List<LootDropEntry>();
    }

    [JsonObject(MemberSerialization.OptIn)]
    public class LootDropEntry
    {
        [JsonProperty("Label")] public string Label { get; set; }
        [JsonProperty("ItemID")] public int ItemID { get; set; }
        [JsonProperty("MinCount")] public int MinCount { get; set; } = 1;
        [JsonProperty("MaxCount")] public int MaxCount { get; set; } = 1;
        [JsonProperty("Chance")] public float Chance { get; set; } = 1.0f;
        [JsonProperty("RequiredGrade")] public string RequiredGrade { get; set; } = "";
    }

    public class LootManager
    {
        private readonly GameState _state;
        private readonly Random _random = new Random();

        public Dictionary<string, LootTableData> Tables { get; private set; }
            = new Dictionary<string, LootTableData>(StringComparer.OrdinalIgnoreCase);

        public LootManager(GameState state)
        {
            _state = state;
        }

        public void Load(string path)
        {
            Tables.Clear();
            if (!File.Exists(path))
            {
                string srcPath = Path.Combine(PathHelper.GetWriteDataPath(), "loottables.json");
                if (File.Exists(srcPath)) path = srcPath;
            }

            if (!File.Exists(path))
            {
                System.Diagnostics.Debug.WriteLine($"[LootManager] Notice: loottables.json not found at {path}");
                return;
            }

            try
            {
                string json = File.ReadAllText(path);
                if (!string.IsNullOrWhiteSpace(json))
                {
                    var list = JsonConvert.DeserializeObject<List<LootTableData>>(json);
                    if (list != null)
                    {
                        foreach (var table in list)
                        {
                            Tables[table.ID] = table;
                        }
                        System.Diagnostics.Debug.WriteLine($"[LootManager] Loaded {Tables.Count} tables from {path}");
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[LootManager] Error parsing loottables.json: {ex.Message}");
            }
        }

        /// <summary>
        /// Rolls loot using the table referenced by the target object or matched by action & tags.
        /// </summary>
        public List<ItemStack> GenerateLoot(GameEntity target, ItemDefinition tool, string action)
        {
            var results = new List<ItemStack>();
            if (target == null) return results;

            // 1. Explicit Loot Table Reference on Entity / Template
            string tableKey = action.Equals("ChopStump", StringComparison.OrdinalIgnoreCase)
                ? target.GetProperty("StumpLootTable", null)
                : target.GetProperty("LootTable", null);

            LootTableData table = null;

            if (!string.IsNullOrEmpty(tableKey))
            {
                Tables.TryGetValue(tableKey, out table);
            }

            // 2. Fallback: Match table by Action & Target Tag
            if (table == null)
            {
                table = Tables.Values.FirstOrDefault(t =>
                    t.Action.Equals(action, StringComparison.OrdinalIgnoreCase) &&
                    (string.IsNullOrEmpty(t.TargetTag) || target.HasTag(t.TargetTag)));
            }

            if (table != null && table.Drops != null)
            {
                foreach (var entry in table.Drops)
                {
                    if (RollDrop(entry, tool, out int count))
                    {
                        results.Add(new ItemStack { ItemID = entry.ItemID, Count = count });
                    }
                }
            }

            return results;
        }

        private bool RollDrop(LootDropEntry entry, ItemDefinition tool, out int count)
        {
            count = 0;

            if (!string.IsNullOrEmpty(entry.RequiredGrade))
            {
                if (tool == null || !tool.HasToolGrade(entry.RequiredGrade))
                    return false;
            }

            // Calculate grade bonus
            int yieldBonus = 0;
            float luckBonus = 0f;
            if (tool != null)
            {
                if (tool.HasToolGrade("pro")) { yieldBonus += 1; luckBonus += 0.05f; }
                if (tool.HasToolGrade("master")) { yieldBonus += 2; luckBonus += 0.10f; }
            }

            if (_random.NextDouble() <= (entry.Chance + luckBonus))
            {
                int min = entry.MinCount;
                int max = entry.MaxCount + yieldBonus;
                count = _random.Next(min, max + 1);
                return count > 0;
            }

            return false;
        }

        public string AwardLoot(GameEntity target, ItemDefinition tool, string action, NewPlayer player)
        {
            var drops = GenerateLoot(target, tool, action);
            if (drops.Count == 0 || player == null) return "No items gathered.";

            var summary = new List<string>();
            Vector2 spawnOrigin = target != null ? target.Position : (player != null ? player.Position : Vector2.Zero);

            foreach (var stack in drops)
            {
                // 1. Pop items physically into the world
                float angle = (float)(_random.NextDouble() * MathHelper.TwoPi);
                float speed = (float)_random.Next(60, 140);
                Vector2 velocity = new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * speed;

                _state.DropItemInWorld(stack.ItemID, stack.Count, spawnOrigin, velocity);

                var itemDef = _state.ItemManager.GetItem(stack.ItemID);
                string itemName = itemDef != null ? itemDef.Name : $"Item #{stack.ItemID}";
                summary.Add($"{stack.Count}x {itemName}");
                System.Diagnostics.Debug.WriteLine($"[LootManager] Giving Loot {summary}");
            }
            return string.Join(", ", summary);
        }
    }
}