using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Pixel_Simulations.Data
{
    [JsonObject(MemberSerialization.OptIn)]
    public class TileInfo : IEquatable<TileInfo>
    {
        [JsonProperty]
        public string TilesetName { get; private set; }

        [JsonProperty]
        public int TileID { get; private set; }
        [JsonProperty]
        public byte Rotation { get; set; } // 0=0, 1=90, 2=180, 3=270

        // Parameterless constructor for JSON deserialization
        private TileInfo() { }

        public TileInfo(string tilesetName, int tileId, byte rotation = 0)
        {
            TilesetName = tilesetName;
            TileID = tileId;
            Rotation = rotation;
        }

        // --- IEquatable Implementation for correct comparisons ---

        public bool Equals(TileInfo other)
        {
            if (other is null) return false;
            // Two TileInfo objects are the same if they come from the same tileset and have the same ID.
            return TilesetName == other.TilesetName && TileID == other.TileID;
        }

        public override bool Equals(object obj)
        {
            return Equals(obj as TileInfo);
        }

        public override int GetHashCode()
        {
            // A good hash code combines the hash codes of its members.
            return HashCode.Combine(TilesetName, TileID);
        }

        public static bool operator ==(TileInfo left, TileInfo right)
        {
            if (left is null)
                return right is null;
            return left.Equals(right);
        }

        public static bool operator !=(TileInfo left, TileInfo right)
        {
            return !(left == right);
        }
    }
    public class TileSet
    {
        public string Name { get; }
        public int TileSize { get; }
        public SliceMode SlicingMode { get; }

        // The sliced textures, indexed by a simple integer ID (0, 1, 2...).
        public IReadOnlyDictionary<int, Texture2D> SlicedAtlas => _slicedAtlas;
        private readonly Dictionary<int, Texture2D> _slicedAtlas;

        public TileSet(string name, Texture2D sourceTexture, int tileSize, GraphicsDevice graphicsDevice, SliceMode sliceMode = SliceMode.RowFirst)
        {
            Name = name;
            TileSize = tileSize;
            SlicingMode = sliceMode;
            _slicedAtlas = new Dictionary<int, Texture2D>();

            SliceFromTexture(sourceTexture, graphicsDevice);
        }

        private void SliceFromTexture(Texture2D sourceTexture, GraphicsDevice graphicsDevice)
        {
            int id = 0;
            int columns = sourceTexture.Width / TileSize;
            int rows = sourceTexture.Height / TileSize;

            if (SlicingMode == SliceMode.ColumnFirst)
            {
                for (int x = 0; x < columns; x++)
                {
                    for (int y = 0; y < rows; y++)
                    {
                        ProcessTile(x, y, id++, sourceTexture, graphicsDevice);
                    }
                }
            }
            else // RowFirst
            {
                for (int y = 0; y < rows; y++)
                {
                    for (int x = 0; x < columns; x++)
                    {
                        ProcessTile(x, y, id++, sourceTexture, graphicsDevice);
                    }
                }
            }
        }

        private void ProcessTile(int x, int y, int id, Texture2D sourceTexture, GraphicsDevice graphicsDevice)
        {
            var rect = new Rectangle(x * TileSize, y * TileSize, TileSize, TileSize);
            var data = new Color[TileSize * TileSize];
            sourceTexture.GetData(0, rect, data, 0, data.Length);

            if (data.All(c => c.A == 0)) return; // Skip empty tiles

            var tileTexture = new Texture2D(graphicsDevice, TileSize, TileSize);
            tileTexture.SetData(data);
            _slicedAtlas[id] = tileTexture;
        }

        public Texture2D GetTileTexture(int tileId)
        {
            return _slicedAtlas.TryGetValue(tileId, out var texture) ? texture : null;
        }
    }
    public class TilesetManager
    {
        public readonly Dictionary<string, TileSet> _tileSets;

        public TilesetManager()
        {
            _tileSets = new Dictionary<string, TileSet>();
        }


        /// Registers a new TileSet instance with the manager.
        public void RegisterTileSet(TileSet tileSet)
        {
            if (tileSet != null && !_tileSets.ContainsKey(tileSet.Name))
            {
                _tileSets[tileSet.Name] = tileSet;
            }
        }

        /// Clears all registered tilesets. Useful when loading a new map/project.
        public void Clear()
        {
            _tileSets.Clear();
        }

        /// The primary function: gets the correct Texture2D for a given TileInfo.
        public Texture2D GetTileTexture(TileInfo tileInfo)
        {
            if (tileInfo == null) return null;

            if (_tileSets.TryGetValue(tileInfo.TilesetName, out var tileSet))
            {
                return tileSet.GetTileTexture(tileInfo.TileID);
            }

            // Return null (or a default "missing" texture) if the tileset isn't found.
            return null;
        }
    }
    public class AutoTilePieceData
    {
        [JsonProperty("id")] public string ID { get; set; } = Guid.NewGuid().ToString().Substring(0, 8);
        [JsonProperty("name")] public string Name { get; set; }
        [JsonProperty("resolution")] public int Resolution { get; set; } = 3; // 3 or 4
        [JsonProperty("pins")] public int[][] Pins { get; set; }
        [JsonProperty("tileId")] public int TileID { get; set; }
        [JsonProperty("rotation")] public int Rotation { get; set; } = 0; // 0=0°, 1=90°, 2=180°, 3=270°

        /// <summary>
        /// Converts the N x N pin matrix into a deterministic string signature (e.g. "000111111").
        /// </summary>
        public string GetSignature()
        {
            if (Pins == null || Pins.Length == 0) return string.Empty;
            int len = Resolution * Resolution;
            var chars = new char[len];
            int idx = 0;

            for (int r = 0; r < Resolution; r++)
            {
                for (int c = 0; c < Resolution; c++)
                {
                    int val = (r < Pins.Length && c < Pins[r].Length) ? Pins[r][c] : 0;
                    chars[idx++] = (char)('0' + val);
                }
            }
            return new string(chars);
        }
    }

    public class AutoTileRuleset
    {
        [JsonProperty("name")] public string Name { get; set; } = "New_Ruleset";
        [JsonProperty("targetAtlas")] public string TargetAtlas { get; set; } = "Farm";
        [JsonProperty("pieces")] public List<AutoTilePieceData> Pieces { get; set; } = new List<AutoTilePieceData>();

        // Fast O(1) runtime lookup: Signature String -> Piece Data
        [JsonIgnore]
        private Dictionary<string, AutoTilePieceData> _lookup;

        public void BuildLookup()
        {
            _lookup = new Dictionary<string, AutoTilePieceData>(StringComparer.Ordinal);
            foreach (var piece in Pieces)
            {
                string sig = piece.GetSignature();
                if (!string.IsNullOrEmpty(sig) && !_lookup.ContainsKey(sig))
                {
                    _lookup[sig] = piece;
                }
            }
        }

        public AutoTilePieceData MatchPiece(string signature)
        {
            if (_lookup == null) BuildLookup();
            return _lookup.TryGetValue(signature, out var piece) ? piece : null;
        }

        public AutoTilePieceData GetFallbackPiece() => Pieces.FirstOrDefault();
    }

    // =========================================================================
    // 2. THE MANAGER (Handles Loading, Saving & Atlas Lookups)
    // =========================================================================

    public class AutoTileManager
    {
        // Indexed by Ruleset Name
        public Dictionary<string, AutoTileRuleset> Rulesets { get; private set; }
            = new Dictionary<string, AutoTileRuleset>(StringComparer.OrdinalIgnoreCase);

        // Indexed by Atlas Name for rapid gameplay tool queries
        private readonly Dictionary<string, AutoTileRuleset> _atlasToRuleset
            = new Dictionary<string, AutoTileRuleset>(StringComparer.OrdinalIgnoreCase);

        public HashSet<string> RequiredAtlases { get; private set; }
            = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>
        /// Loads one or more rulesets. Handles:
        /// 1. A single ruleset JSON object
        /// 2. An array of ruleset JSON objects
        /// 3. A directory containing multiple *.json rulesets
        /// </summary>
        public void Load(string path)
        {
            Rulesets.Clear();
            _atlasToRuleset.Clear();
            RequiredAtlases.Clear();

            if (string.IsNullOrWhiteSpace(path)) return;

            // 1. If path is a Directory, load every .json file inside it
            if (Directory.Exists(path))
            {
                foreach (var file in Directory.GetFiles(path, "*.json"))
                {
                    ParseJsonFile(file);
                }
                System.Diagnostics.Debug.WriteLine($"[AutoTileManager] Loaded {Rulesets.Count} rulesets from directory: {path}");
                return;
            }

            // 2. If path is a specific file (e.g. autotiles.json)
            if (File.Exists(path))
            {
                ParseJsonFile(path);
                System.Diagnostics.Debug.WriteLine($"[AutoTileManager] Loaded {Rulesets.Count} rulesets from file: {path}");
                return;
            }

            System.Diagnostics.Debug.WriteLine($"[AutoTileManager] Warning: File or directory not found at {path}");
        }

        private void ParseJsonFile(string filePath)
        {
            try
            {
                string json = File.ReadAllText(filePath);
                if (string.IsNullOrWhiteSpace(json)) return;

                var token = JToken.Parse(json);

                // Case A: Array of Rulesets [ { ... }, { ... } ]
                if (token is JArray)
                {
                    var list = JsonConvert.DeserializeObject<List<AutoTileRuleset>>(json);
                    if (list != null)
                    {
                        foreach (var ruleset in list) RegisterRuleset(ruleset);
                    }
                }
                // Case B: Single Ruleset Object { "name": "...", "pieces": [...] }
                else if (token is JObject)
                {
                    var single = JsonConvert.DeserializeObject<AutoTileRuleset>(json);
                    if (single != null && !string.IsNullOrEmpty(single.Name))
                    {
                        RegisterRuleset(single);
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[AutoTileManager] Error parsing JSON '{filePath}': {ex.Message}");
            }
        }

        public void RegisterRuleset(AutoTileRuleset ruleset)
        {
            if (ruleset == null || string.IsNullOrWhiteSpace(ruleset.Name)) return;

            ruleset.BuildLookup();
            Rulesets[ruleset.Name] = ruleset;

            if (!string.IsNullOrWhiteSpace(ruleset.TargetAtlas))
            {
                _atlasToRuleset[ruleset.TargetAtlas] = ruleset;
            }
        }
        /// <summary>
        /// Reads all atlases referenced by autotile rulesets, loads them into AssetLibrary,
        /// and slices them into TilesetManager so they are immediately renderable.
        /// </summary>
        public void InitializeAtlases(GraphicsDevice graphicsDevice, AssetLibrary assets, TilesetManager tilesetManager)
        {
            foreach (var atlasName in RequiredAtlases)
            {
                assets.LoadAtlas(atlasName, AtlasType.Tile);
                var tex = assets.GetAtlas(atlasName);

                if (tex != null && !tilesetManager._tileSets.ContainsKey(atlasName))
                {
                    tilesetManager.RegisterTileSet(new TileSet(atlasName, tex, 16, graphicsDevice));
                    System.Diagnostics.Debug.WriteLine($"[AutoTileManager] Loaded and registered tileset atlas: '{atlasName}' ({tex.Width}x{tex.Height})");
                }
            }
        }

        /// <summary>
        /// Retrieves a ruleset by its Target Atlas (e.g. "Farm" or "WoodFloor") or by its Name.
        /// </summary>
        public AutoTileRuleset GetRuleset(string nameOrAtlas)
        {
            if (string.IsNullOrWhiteSpace(nameOrAtlas)) return null;

            if (_atlasToRuleset.TryGetValue(nameOrAtlas, out var byAtlas)) return byAtlas;
            if (Rulesets.TryGetValue(nameOrAtlas, out var byName)) return byName;

            return null;
        }

        // Backwards compatibility alias for older engine calls
        public AutoTileRuleset GetRuleForAtlas(string atlasName) => GetRuleset(atlasName);

        public void Save(string path)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string json = JsonConvert.SerializeObject(Rulesets.Values.ToList(), Formatting.Indented);
                File.WriteAllText(path, json);
                System.Diagnostics.Debug.WriteLine($"[AutoTileManager] Saved {Rulesets.Count} rulesets to {path}");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[AutoTileManager] Failed to save rulesets: {ex.Message}");
            }
        }

        /// <summary>
        /// Convenience helper to refresh auto-tiling across an updated cell and its 8 neighbors.
        /// </summary>
        public void RefreshTileArea(TileLayer layer, Point centerCell, string targetAtlas)
        {
            var ruleset = GetRuleset(targetAtlas);
            if (ruleset != null && layer != null)
            {
                AutoTilePinSolver.RefreshNeighbors(layer, centerCell, ruleset);
            }
        }

        /// <summary>
        /// Resolves the matching ruleset for a given item by checking tags, item name, and target atlas.
        /// </summary>
        public AutoTileRuleset ResolveRulesetForItem(ItemDefinition item)
        {
            if (item == null) return null;

            // 1. Check item tags for explicit ruleset or atlas definitions (e.g., "autotile:WoodFloor", "atlas:Farm")
            foreach (var tag in item.ItemTags)
            {
                if (tag.StartsWith("autotile:", StringComparison.OrdinalIgnoreCase))
                {
                    var r = GetRuleset(tag.Substring(9));
                    if (r != null) return r;
                }
                if (tag.StartsWith("atlas:", StringComparison.OrdinalIgnoreCase))
                {
                    var r = GetRuleset(tag.Substring(6));
                    if (r != null) return r;
                }

                // Check if the tag itself matches a ruleset or target atlas name
                var directMatch = GetRuleset(tag);
                if (directMatch != null) return directMatch;
            }

            // 2. Check by item name (e.g. "Wood_Flooring" or "Farm")
            var byName = GetRuleset(item.Name) ?? GetRuleset(item.Name.Replace(" ", "_"));
            if (byName != null) return byName;

            // 3. Fallback: match by Farm or first available ruleset
            if (Rulesets.TryGetValue("Farm", out var farmRuleset)) return farmRuleset;
            return Rulesets.Values.FirstOrDefault();
        }
    }

    // =========================================================================
    // 3. RUNTIME PIN SOLVER (Zero-Allocation Neighborhood Evaluation)
    // =========================================================================

    public static class AutoTilePinSolver
    {
        public static void RefreshNeighbors(TileLayer layer, Point centerCell, AutoTileRuleset ruleset)
        {
            if (layer == null || ruleset == null) return;

            for (int dx = -1; dx <= 1; dx++)
            {
                for (int dy = -1; dy <= 1; dy++)
                {
                    Point cell = new Point(centerCell.X + dx, centerCell.Y + dy);
                    var existing = layer.GetTileAt(cell);

                    if (existing == null || !string.Equals(existing.TilesetName, ruleset.TargetAtlas, StringComparison.OrdinalIgnoreCase))
                        continue;

                    string signature = Build3x3Signature(layer, cell, ruleset.TargetAtlas);
                    var piece = ruleset.MatchPiece(signature) ?? ruleset.GetFallbackPiece();

                    if (piece != null)
                    {
                        layer.PlaceTile(cell, new TileInfo(ruleset.TargetAtlas, piece.TileID, (byte)piece.Rotation));
                    }
                }
            }
        }

        public static string Build3x3Signature(TileLayer layer, Point cell, string atlasName)
        {
            bool n = HasMatch(layer, cell.X, cell.Y - 1, atlasName);
            bool s = HasMatch(layer, cell.X, cell.Y + 1, atlasName);
            bool e = HasMatch(layer, cell.X + 1, cell.Y, atlasName);
            bool w = HasMatch(layer, cell.X - 1, cell.Y, atlasName);

            bool nw = n && w && HasMatch(layer, cell.X - 1, cell.Y - 1, atlasName);
            bool ne = n && e && HasMatch(layer, cell.X + 1, cell.Y - 1, atlasName);
            bool sw = s && w && HasMatch(layer, cell.X - 1, cell.Y + 1, atlasName);
            bool se = s && e && HasMatch(layer, cell.X + 1, cell.Y + 1, atlasName);

            return string.Concat(
                nw ? "1" : "0", n ? "1" : "0", ne ? "1" : "0",
                w ? "1" : "0", "1", e ? "1" : "0",
                sw ? "1" : "0", s ? "1" : "0", se ? "1" : "0"
            );
        }

        public static int[,] ParseSignatureToMatrix(string signature)
        {
            int[,] matrix = new int[3, 3];
            if (string.IsNullOrEmpty(signature) || signature.Length < 9)
            {
                matrix[1, 1] = 1;
                return matrix;
            }

            int idx = 0;
            for (int r = 0; r < 3; r++)
            {
                for (int c = 0; c < 3; c++)
                {
                    matrix[r, c] = signature[idx++] == '1' ? 1 : 0;
                }
            }
            return matrix;
        }

        private static bool HasMatch(TileLayer layer, int x, int y, string atlasName)
        {
            var tile = layer.GetTileAt(new Point(x, y));
            return tile != null && string.Equals(tile.TilesetName, atlasName, StringComparison.OrdinalIgnoreCase);
        }
    }
}
