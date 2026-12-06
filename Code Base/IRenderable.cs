using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoGame.Extended;
using Pixel_Simulations.Data;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;


namespace Pixel_Simulations
{ // <-- Make sure this matches your project's namespace

    public interface IRenderable
    {
        // The "depth" of the object, used for sorting. Higher Y-values are drawn on top.
        // This should typically be the Y-coordinate of the object's "feet".
        float Depth { get; }

        // The method to draw the object to the screen.
        void Draw(SpriteBatch spriteBatch);
    }


    public struct RenderableSprite
    {
        public GameEntity Entity;
        public string AtlasName;
        public Texture2D Texture;
        public Vector2 Position;
        public Rectangle SourceRect;
        public Vector2 Origin;
        public Vector2 Scale;
        public float Rotation;

        // --- DEPTH DATA ---
        // Used for standard SpriteBatch Y-Sorting (0.0 to 1.0)
        public float DrawDepth;

        // Used for Volumetric Fog/Shadows. The exact physical Y coordinate where it touches the ground.
        public float BaseWorldY;
        // 1.0f = Affected by Parallax (Trees/Props)
        // 0.0f = Ignores Parallax (Player/NPCs)
        public float ParallaxMask;
        // --- MULTI-STRIP WIND DATA ---
        public bool HasWindSway;
        public int StripHeight;
        public float Stiffness;
        public float WaveLength;
        public float FlutterStr;

    }


    public class GameEntity
    {
        public MapObject BaseData { get; set; }
        public ObjectPrefab Prefab { get; set; }
        public Vector2 Position { get; set; }
        public bool IsActive { get; set; } = true;
        public HashSet<int> ActiveTags { get; set; } = new HashSet<int>();

        // Hit Durability & Shake Physics
        public int CurrentHealth { get; set; } = -1;
        public float ShakeTimer { get; set; } = 0f;
        public float ShakeDirection { get; set; } = 1f;

        public string GetProperty(string key, string fallback = "")
        {
            if (BaseData != null && BaseData.Properties.TryGetValue(key, out var prop)) return prop.Value;
            if (Prefab != null && Prefab.Properties.TryGetValue(key, out var pProp)) return pProp.Value;
            return fallback;
        }

        public int GetInt(string key, int fallback = 0)
        {
            string val = GetProperty(key, null);
            return (val != null && int.TryParse(val, out int res)) ? res : fallback;
        }

        public float GetFloat(string key, float fallback = 0f)
        {
            string val = GetProperty(key, null);
            return (val != null && float.TryParse(val, out float res)) ? res : fallback;
        }

        public bool GetBool(string key, bool fallback = false)
        {
            string val = GetProperty(key, null);
            return (val != null) ? (val.Equals("True", StringComparison.OrdinalIgnoreCase) || val == "1") : fallback;
        }
        public RectangleF GetTrunkHitbox()
        {
            if (Prefab == null) return RectangleF.Empty;

            // 1. Configured dimensions from template or properties
            int tw = GetInt("TrunkWidth", 0);
            int th = GetInt("TrunkHeight", 0);

            // 2. Auto-detect from 'Trunk' or 'Base' layer if unconfigured
            if (tw <= 0 || th <= 0)
            {
                if (Prefab.AlternateStates.TryGetValue("Trunk", out var trunkLayer))
                {
                    tw = Math.Max(16, trunkLayer.SourceRect.Width);
                    th = Math.Max(24, trunkLayer.SourceRect.Height);
                }
                else if (Prefab.AlternateStates.TryGetValue("Base", out var baseLayer))
                {
                    tw = Math.Max(16, baseLayer.SourceRect.Width);
                    th = Math.Max(20, baseLayer.SourceRect.Height);
                }
                else
                {
                    tw = Math.Max(16, (int)(Prefab.CanvasSize.X * 0.35f));
                    th = Math.Max(24, (int)(Prefab.CanvasSize.Y * 0.30f));
                }
            }

            // Anchored to ground pivot (feet)
            float x = Position.X - (tw / 2f);
            float y = Position.Y - th;

            return new RectangleF(x, y, tw, th);
        }
    }

    public class CachedRenderRegion
    {
        public string ID { get; set; }
        public RectangleF Bounds { get; set; }
        public VertexPositionColor[] Vertices { get; set; }
        public int PrimitiveCount { get; set; }
        public PrimitiveType PrimitiveType { get; set; }
        public Color Tint { get; set; }
        public bool IsNegative { get; set; }
        public float Blur { get; set; }
        public float RippleSpeed { get; set; }
        public float Offset { get; set; }
    }



    public class FallingTreeInstance
    {
        public Texture2D Texture;
        public Vector2 Position;
        public Vector2 Origin;
        public float Rotation;
        public float Direction; // +1.0 (Falls Right), -1.0 (Falls Left)
        public float Timer = 0f;
        public const float DURATION = 1.15f;
        public bool IsFinished = false;

        public GameEntity SourceEntity;
        public ItemDefinition Tool;
        public NewPlayer Player;
    }














}


