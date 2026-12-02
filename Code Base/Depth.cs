using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using MonoGame.Extended;
using Pixel_Simulations.Data;
using System.Collections.Generic;

namespace Pixel_Simulations
{
    public class VolumetricDepthRenderer
    {
        private GraphicsDevice _graphicsDevice;

        public void LoadContent(GraphicsDevice graphicsDevice, ContentManager content)
        {
            _graphicsDevice = graphicsDevice;
        }

        /// <summary>
        /// Draws terrain mask chunks directly into the Native 480p Mask RenderTarget.
        /// Preserves exact chunk offsets as stored in map file.
        /// </summary>
        public void DrawNativeMaskChunks(SpriteBatch sb, Dictionary<Point, Texture2D> maskChunks, RectangleF streamBounds, Camera camera)
        {
            if (maskChunks == null || maskChunks.Count == 0) return;

            // Render at 1x scale using NativeTransform
            sb.Begin(SpriteSortMode.Deferred, BlendState.Opaque, SamplerState.PointClamp, null, null, null, camera.NativeTransform);

            int chunkSize = MaskLayer.CHUNK_PIXEL_SIZE; // 256
            foreach (var kvp in maskChunks)
            {
                float worldX = kvp.Key.X * chunkSize;
                float worldY = kvp.Key.Y * chunkSize;

                RectangleF chunkBounds = new RectangleF(worldX, worldY, chunkSize, chunkSize);

                if (streamBounds.Intersects(chunkBounds))
                {
                    sb.Draw(kvp.Value, new Vector2(worldX, worldY), Color.White);
                }
            }
            sb.End();
        }

        /// <summary>
        /// Flexible chunk drawer for simulation-resolution passes (e.g. WaterData, Normals).
        /// Accepts either 6 or 7 arguments without breaking existing calls.
        /// </summary>
        public void DrawChunks(SpriteBatch sb, Dictionary<Point, Texture2D> chunks, RectangleF streamBounds, Camera camera, BlendState blendState, Color tint, Vector2 offset = default)
        {
            if (chunks == null || chunks.Count == 0) return;

            sb.Begin(SpriteSortMode.Deferred, blendState, SamplerState.PointClamp, null, null, null, camera.SimTransform);

            int chunkSize = MaskLayer.CHUNK_PIXEL_SIZE;
            foreach (var kvp in chunks)
            {
                float worldX = kvp.Key.X * chunkSize;
                float worldY = kvp.Key.Y * chunkSize;

                RectangleF chunkBounds = new RectangleF(worldX, worldY, chunkSize, chunkSize);
                if (streamBounds.Intersects(chunkBounds))
                {
                    sb.Draw(kvp.Value, new Vector2(worldX, worldY), tint);
                }
            }
            sb.End();
        }
    }
}