using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using System;
using System.Collections.Generic;
using System.IO;

namespace Pixel_Simulations
{
    // Defines the core properties of an item type

    [JsonObject(MemberSerialization.OptIn)]
    public class ItemDefinition
    {
        [JsonProperty] public int ID { get; set; }
        [JsonProperty] public string Name { get; set; }
        [JsonProperty] public string Description { get; set; }
        [JsonProperty] public string Category { get; set; }
        [JsonProperty] public List<string> ItemTags { get; set; } = new List<string>();

        [JsonProperty] public float MinWeight { get; set; }
        [JsonProperty] public float MaxWeight { get; set; }
        [JsonProperty("SellValue")] public int SellValue { get; set; } = -1;
        [JsonProperty] public string IconSource { get; set; } // Atlas Name
        [JsonProperty] public Point Coord { get; set; } // Multiplied by 32 in renderer
    }
    public enum PlacementType { Prop, Crop, Pile, Machine }

    [JsonObject(MemberSerialization.OptIn)]
    public class PhysicalStage
    {
        [JsonProperty("Name")] public string Name { get; set; }
        [JsonProperty("SpriteX")] public int SpriteX { get; set; }
        [JsonProperty("SpriteY")] public int SpriteY { get; set; }
        [JsonProperty("ThresholdInt1")] public int ThresholdInt1 { get; set; }
        [JsonProperty("ThresholdInt2")] public int ThresholdInt2 { get; set; }
        [JsonProperty("ThresholdBool")] public bool ThresholdBool { get; set; }

        // NEW: Jumps to this stage index when complete. (-1 means normal sequential progress)
        [JsonProperty("NextStageIndex")] public int NextStageIndex { get; set; } = -1;
    }
    public class PhysicalItem
    {
        public int ItemID { get; set; }
        public string Type { get; set; } // "Pile", "Crop", "Prop", "Machines"
        public List<PhysicalStage> Stages { get; set; }

        public void ProcessInteraction(int currentStageIndex)
        {
            var stage = Stages[currentStageIndex];

            switch (Type)
            {
                case "Crop":
                    if (stage.ThresholdBool)
                        Console.WriteLine($"Harvesting item {stage.ThresholdInt2}");
                    else
                        Console.WriteLine($"Needs {stage.ThresholdInt1} more days.");
                    break;

                case "Pile":
                    Console.WriteLine($"Minimum quantity required: {stage.ThresholdInt1}");
                    break;

                case "Prop":
                    if (stage.ThresholdBool)
                        Console.WriteLine("Object is currently occupied/in use.");
                    break;
            }
        }
    }

    [JsonObject(MemberSerialization.OptIn)]
    public class PhysicalItemDefinition
    {
        [JsonProperty("ItemID")] public int ItemID { get; set; }
        [JsonProperty("AtlasName")] public string AtlasName { get; set; }
        [JsonProperty("CanBeDropped")] public bool CanBeDropped { get; set; }
        [JsonProperty("IsPlaceable")] public bool IsPlaceable { get; set; }
        [JsonProperty("HasCollision")] public bool HasCollision { get; set; }

        // --- Grid & Placement ---
        [JsonProperty("PrecisionPlacement")] public bool PrecisionPlacement { get; set; }

        // --- Crop Specifics ---
        [JsonProperty("SeasonOverlap")] public bool SeasonOverlap { get; set; }
        [JsonProperty("IsMultiHarvest")] public bool IsMultiHarvest { get; set; }
        [JsonProperty("MaxHarvests")] public int MaxHarvests { get; set; } = -1;
        [JsonProperty("FinalHarvestStage")] public int FinalHarvestStage { get; set; } = 0;

        [JsonProperty("Type")]
        [JsonConverter(typeof(StringEnumConverter))]
        public PlacementType Type { get; set; }

        [JsonProperty("CellWidth")] public int CellWidth { get; set; }
        [JsonProperty("CellHeight")] public int CellHeight { get; set; }
        [JsonProperty("Bounds")] public Rectangle Bounds { get; set; }

        [JsonProperty("Stages")] public List<PhysicalStage> Stages { get; set; } = new List<PhysicalStage>();
    }
    // Represents a stack of items in an inventory slot
    public class ItemStack
    {
        public int ItemID { get; set; }
        public int Count { get; set; }
        public float TotalWeight { get; set; }
    }
    [JsonObject(MemberSerialization.OptIn)]
    public class DroppedItemInstance
    {
        [JsonProperty] public string ID { get; set; } = Guid.NewGuid().ToString().Substring(0, 8);
        [JsonProperty] public int ItemID { get; set; }
        [JsonProperty] public int Count { get; set; } = 1;
        [JsonProperty] public Vector2 Position { get; set; }
        [JsonProperty] public bool IsIndoors { get; set; } = false;
        [JsonProperty] public string BuildingID { get; set; } = null;

        public Vector2 Velocity { get; set; }
        public float BobTimer { get; set; }
        public float PickupDelay { get; set; } = 4.0f; // Delay before player can re-attract
        public bool IsCollected { get; set; } = false;

        public DroppedItemInstance()
        {
            BobTimer = (float)new Random().NextDouble() * MathHelper.TwoPi;
        }

        public void Update(float dt, Vector2 playerFoot, float magnetRadius, Action<DroppedItemInstance> onCollect)
        {
            BobTimer += dt;
            if (PickupDelay > 0f) PickupDelay -= dt;

            // Apply friction to initial toss velocity
            if (Velocity != Vector2.Zero)
            {
                Position += Velocity * dt;
                Velocity = Vector2.Lerp(Velocity, Vector2.Zero, dt * 6.0f);
                if (Velocity.LengthSquared() < 1f) Velocity = Vector2.Zero;
            }

            // Player Attraction & Collection
            if (PickupDelay <= 0f)
            {
                float dist = Vector2.Distance(Position, playerFoot);
                if (dist < magnetRadius)
                {
                    // Accelerate towards player
                    float magnetSpeed = MathHelper.Lerp(380f, 120f, dist / magnetRadius);
                    Vector2 dir = Vector2.Normalize(playerFoot - Position);
                    Position += dir * magnetSpeed * dt;

                    // Collect on touch
                    if (dist < 14f)
                    {
                        onCollect?.Invoke(this);
                    }
                }
            }
        }

        public void Draw(SpriteBatch sb, GameState state, Texture2D pixelTexture)
        {
            var def = state.ItemManager.GetItem(ItemID);
            if (def == null) return;

            var atlas = state.Assets.GetAtlas(def.IconSource);
            if (atlas == null) return;

            Rectangle srcRect = new Rectangle(def.Coord.X * 32, def.Coord.Y * 32, 32, 32);

            // Ground Contact Shadow
            int shadowW = 14;
            int shadowH = 6;
            Rectangle shadowRect = new Rectangle((int)Position.X - shadowW / 2, (int)Position.Y - shadowH / 2, shadowW, shadowH);
            sb.Draw(pixelTexture, shadowRect, Color.Black * 0.35f);

            // Sine-Wave Floating Bobbing
            float bobOffset = MathF.Sin(BobTimer * 4.5f) * 3.5f - 6f;
            Vector2 drawPos = new Vector2(Position.X, Position.Y + bobOffset);
            Vector2 origin = new Vector2(16, 16);

            // Render scaled item icon
            sb.Draw(atlas, drawPos, srcRect, Color.White, 0f, origin, 1.0f, SpriteEffects.None, 0f);

            // Stack count label if > 1
            if (Count > 1 && UI.UITheme.DefaultFont != null)
            {
                string countStr = Count.ToString();
                Vector2 cSize = UI.UITheme.DefaultFont.MeasureString(countStr) * 0.5f;
                Vector2 textPos = drawPos + new Vector2(4, -8);
                sb.DrawString(UI.UITheme.DefaultFont, countStr, textPos + Vector2.One, Color.Black, 0f, Vector2.Zero, 0.5f, SpriteEffects.None, 0f);
                sb.DrawString(UI.UITheme.DefaultFont, countStr, textPos, Color.Yellow, 0f, Vector2.Zero, 0.5f, SpriteEffects.None, 0f);
            }
        }
    }

}
