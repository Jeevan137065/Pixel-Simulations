using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using MonoGame.Extended;
using Pixel_Simulations.Data;
using System;
using System.Collections.Generic;
using System.Linq;


namespace Pixel_Simulations
{
    public enum Direction { South, North, East, West }
    public enum PlayerState { Idle, Walking, Turning }
    public enum Tool { None, Shovel, Hoe, LeekSeeds, CarrotSeeds, TurnipSeeds, DiakonSeeds }
    public abstract class Human
    {
        // Core Properties
        public string Name { get; protected set; }
        public Vector2 Position { get; set; }
        public Vector2 Velocity { get; protected set; }
        public Direction FacingDirection { get; protected set; }

    }
    public class NewPlayer : Human
    {
        // --- State Properties ---
        public PlayerState CurrentState { get; private set; }
        public Inventory Inventory { get; private set; }
        public bool IsMoving => Velocity != Vector2.Zero;

        // --- Visual & Shader Properties for GameRenderer ---
        public Point Size = new Point(32, 64);
        public Vector2 Origin => new Vector2(Size.X / 2, Size.Y / 2);
        public Rectangle SourceRect => new Rectangle(0, 0, Size.X, Size.Y);
        public Vector2 ProxyPosition => new Vector2(Position.X - Size.X / 2, Position.Y - Size.Y / 2); //Use to offset bounds to the centered player sprite
        public Rectangle CollisionBounds => new Rectangle((int)ProxyPosition.X, (int)ProxyPosition.Y, SourceRect.Width, SourceRect.Height);
        public Vector2 CameraCenter => ProxyPosition + new Vector2(Size.X / 2f, Size.Y / 2f);
        public Vector2 PlayerCenter => new Vector2(ProxyPosition.X + Origin.X, ProxyPosition.Y + Origin.Y);

        public Vector2 Foot => new Vector2(ProxyPosition.X + Size.X / 2, ProxyPosition.Y + Size.Y); // Exactly the bottom-center-Edge
        public RectangleF FootBounds => new RectangleF(ProxyPosition.X, Foot.Y - 8, SourceRect.Width, 8);
        public Texture2D Texture => _compositeTarget;
        // The exact pixel in the 32x64 texture that touches the ground at the center
        //Center of the sprite
        public Action PendingInteraction;
        public Vector2? TargetWalkPos;
        public Vector2 CachedLookPos;
        // --- Internal Components ---
        private AnimationManager _animationManager;
        private List<BodyPart> _bodyParts;
        private PhysicsManager _physics;

        private float _speed = 100f;
        private bool _isTurning = false;
        private float _turnTimer = 0f;
        private const float TURN_FRAME_DURATION = 0.6f;
        private int _turnFrameCount = 3;

        private Direction _targetDirection;
        private KeyboardState _previousKeyboardState;

        private GraphicsDevice _graphicsDevice;
        private RenderTarget2D _compositeTarget;
        private SpriteBatch _localSpriteBatch;
        public Texture2D CompositeTexture => _compositeTarget;
        public NewPlayer(string name, Vector2 startPosition, GraphicsDevice graphicsDevice)
        {
            Name = name;
            Position = startPosition;
            Inventory = new Inventory();

            _graphicsDevice = graphicsDevice;
            _localSpriteBatch = new SpriteBatch(_graphicsDevice);
            _compositeTarget = new RenderTarget2D(_graphicsDevice, 48, 64, false, SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents);

            FacingDirection = Direction.South;
            CurrentState = PlayerState.Idle;
            _previousKeyboardState = Keyboard.GetState();
            _animationManager = new AnimationManager();
            _bodyParts = new List<BodyPart>();
        }

        public void LoadContent(ContentManager content, PhysicsManager physics)
        {
            // The AnimationManager will handle loading the texture and JSON
            _animationManager.LoadContent(content, "BodySheet", "player_animation_data.json");

            // Create the body part instances
            _bodyParts.Add(new BodyPart("Torso"));
            _bodyParts.Add(new BodyPart("LeftArm"));
            _bodyParts.Add(new BodyPart("RightArm"));
            _bodyParts.Add(new BodyPart("LeftLeg"));
            _bodyParts.Add(new BodyPart("RightLeg"));

            _physics = physics;
        }

        public void Update(GameTime gameTime)
        {
            if (_isTurning) UpdateTurning(gameTime);
            else HandleInput(gameTime);

            _animationManager.Update(gameTime, CurrentState, FacingDirection, FacingDirection, _isTurning);
            foreach (var part in _bodyParts)
            {
                part.SourceRectangle = _animationManager.GetFrame(part.Name);
            }
            UpdateDrawOrder();
            ComposeTexture();
        }

        private void HandleInput(GameTime gameTime)
        {
            var kbs = Keyboard.GetState();
            Vector2 moveDirection = Vector2.Zero;

            if (kbs.IsKeyDown(Keys.W) || kbs.IsKeyDown(Keys.S) || kbs.IsKeyDown(Keys.A) || kbs.IsKeyDown(Keys.D))
            {
                TargetWalkPos = null;
                PendingInteraction = null;
            }
            if (TargetWalkPos.HasValue)
            {
                Vector2 diff = TargetWalkPos.Value - Foot;
                if (diff.Length() > 32f) // Keep walking until we are 2 tiles away
                {
                    moveDirection = Vector2.Normalize(diff);
                }
                else
                {
                    // Reached target! Stop moving and fire the interaction.
                    TargetWalkPos = null;
                    Velocity = Vector2.Zero;
                    PendingInteraction?.Invoke();
                    PendingInteraction = null;
                }
            }
            // --- STANDARD WASD LOGIC ---
            else
            {
                if (kbs.IsKeyDown(Keys.W)) moveDirection.Y -= 1;
                if (kbs.IsKeyDown(Keys.S)) moveDirection.Y += 1;
                if (kbs.IsKeyDown(Keys.A)) moveDirection.X -= 1;
                if (kbs.IsKeyDown(Keys.D)) moveDirection.X += 1;
            }

            // Handle Hotbar
            if (kbs.IsKeyDown(Keys.D1)) Inventory.SelectSlot(0);
            if (kbs.IsKeyDown(Keys.D2)) Inventory.SelectSlot(1);
            if (kbs.IsKeyDown(Keys.D3)) Inventory.SelectSlot(2);
            if (kbs.IsKeyDown(Keys.D4)) Inventory.SelectSlot(3);
            if (kbs.IsKeyDown(Keys.D5)) Inventory.SelectSlot(4);
            if (kbs.IsKeyDown(Keys.D6)) Inventory.SelectSlot(5);
            if (kbs.IsKeyDown(Keys.D7)) Inventory.SelectSlot(6);
            if (kbs.IsKeyDown(Keys.D8)) Inventory.SelectSlot(7);
            if (kbs.IsKeyDown(Keys.D9)) Inventory.SelectSlot(8);
            if (kbs.IsKeyDown(Keys.D0)) Inventory.SelectSlot(9);
            if (moveDirection != Vector2.Zero)
            {
                CurrentState = PlayerState.Walking;
                Vector2 desiredVelocity = Vector2.Normalize(moveDirection) * _speed * (float)gameTime.ElapsedGameTime.TotalSeconds;

                // Player collision box (feet)
                RectangleF playerCollisionBox = new RectangleF(Position.X - 8, Position.Y + 16, 16, 16);

                // Resolve movement through PhysicsManager
                Vector2 allowedVelocity = _physics.ResolveMovement(playerCollisionBox, desiredVelocity);
                Position += allowedVelocity;
            }
            else
            {
                CurrentState = PlayerState.Idle;
                Velocity = Vector2.Zero;
            }

            // --- 3. DETERMINE FACING DIRECTION (THE FIX FOR BUGS A, B, and C) ---
            // Prioritize horizontal facing direction if there is any horizontal movement.
            if (moveDirection.X > 0)
            {
                FacingDirection = Direction.East;
            }
            else if (moveDirection.X < 0)
            {
                FacingDirection = Direction.West;
            }
            // Only face North or South if there is NO horizontal movement.
            else if (moveDirection.Y > 0)
            {
                FacingDirection = Direction.South;
            }
            else if (moveDirection.Y < 0)
            {
                FacingDirection = Direction.North;
            }
            // If there is no movement at all, the FacingDirection remains what it was.

            // --- 4. HANDLE SINGLE-PRESS TURNING ---
            // This allows turning without moving. Overrides the movement-based facing direction.
            if (moveDirection == Vector2.Zero)
            {
                if (kbs.IsKeyDown(Keys.D) && _previousKeyboardState.IsKeyUp(Keys.D)) StartTurn(Direction.East);
                else if (kbs.IsKeyDown(Keys.A) && _previousKeyboardState.IsKeyUp(Keys.A)) StartTurn(Direction.West);
                else if (kbs.IsKeyDown(Keys.W) && _previousKeyboardState.IsKeyUp(Keys.W)) StartTurn(Direction.North);
                else if (kbs.IsKeyDown(Keys.S) && _previousKeyboardState.IsKeyUp(Keys.S)) StartTurn(Direction.South);
            }

            _previousKeyboardState = kbs; // Update for the next frame
        }

        private void StartTurn(Direction targetDirection)
        {
            // Don't start a new turn if we're already turning or already facing the target direction
            if (_isTurning || FacingDirection == targetDirection) return;

            _isTurning = true;
            _turnTimer = 0f;
            CurrentState = PlayerState.Turning;
            _targetDirection = targetDirection;

            // Determine the animation key for the turn
            string turnKey = $"Turn_{FacingDirection}_{_targetDirection}";
            _animationManager.SetCurrentAnimation(turnKey); // We need this new method in AnimationManager

            // Get the frame count for this specific turn animation
            _turnFrameCount = _animationManager.GetCurrentAnimationFramerate();
        }

        private void UpdateTurning(GameTime gameTime)
        {
            _turnTimer += (float)gameTime.ElapsedGameTime.TotalSeconds;

            // Check if the entire turn animation sequence is complete
            if (_turnTimer >= (_turnFrameCount * TURN_FRAME_DURATION))
            {
                _isTurning = false;
                FacingDirection = _targetDirection; // Finalize the direction
                CurrentState = PlayerState.Idle; // Return to Idle state
            }
        }
        public void StopMoving()
        {
            TargetWalkPos = null;
            PendingInteraction = null;
            Velocity = Vector2.Zero;
            CurrentState = PlayerState.Idle;
        }
        private void UpdateDrawOrder()
        {
            _bodyParts.Sort((a, b) =>
                _animationManager.GetDrawOrder(a.Name, FacingDirection, _isTurning)
                .CompareTo(_animationManager.GetDrawOrder(b.Name, FacingDirection, _isTurning))
            );
        }
        // Inside NewPlayer.cs
        public void DrawPlacementPreview(SpriteBatch spriteBatch, GameState state, Texture2D pixelTexture)
        {
            var heldStack = Inventory.GetSelectedItem();
            if (heldStack == null || heldStack.Count <= 0 || state.IsInventoryOpen) return;

            var physDef = state.ItemManager.GetPhysicalDef(heldStack.ItemID);
            if (physDef == null || !physDef.IsPlaceable || physDef.Stages.Count == 0) return;

            Vector2 pivot = new Vector2((physDef.CellWidth * 16) / 2f, physDef.CellHeight * 16);
            Vector2 lookPos = GetInteractionBox().Center;

            // 1. CHECK IF WE ARE HOVERING AN EXISTING ITEM
            GameEntity hoveredEntity = state._entityManager.AllEntities.FirstOrDefault(e =>
            {
                if (e.BaseData is PlacedItemObject placed)
                {
                    var otherDef = state.ItemManager.GetPhysicalDef(placed.ItemID);
                    if (otherDef != null)
                    {
                        Vector2 otherPivot = new Vector2((otherDef.CellWidth * 16) / 2f, otherDef.CellHeight * 16);
                        RectangleF otherBounds = new RectangleF(e.Position.X - otherPivot.X, e.Position.Y - otherPivot.Y, otherDef.CellWidth * 16, otherDef.CellHeight * 16);
                        return otherBounds.Contains(lookPos); // Precise mouse intersection
                    }
                }
                return false;
            });

            float gridLinesThick = 1f;

            // If hovering an item, highlight it and STOP drawing the hologram!
            if (hoveredEntity != null && hoveredEntity.BaseData is PlacedItemObject hoveredObj)
            {
                var otherDef = state.ItemManager.GetPhysicalDef(hoveredObj.ItemID);
                Vector2 otherPivot = new Vector2((otherDef.CellWidth * 16) / 2f, otherDef.CellHeight * 16);
                RectangleF highlightBounds = new RectangleF(hoveredEntity.Position.X - otherPivot.X, hoveredEntity.Position.Y - otherPivot.Y, otherDef.CellWidth * 16, otherDef.CellHeight * 16);

                spriteBatch.DrawRectangle(highlightBounds, Color.Yellow * 0.8f, gridLinesThick * 2f);
                spriteBatch.FillRectangle(highlightBounds, Color.Yellow * 0.2f);
                return;
            }

            // 2. NORMAL HOLOGRAM DRAWING (If no item is hovered)
            Vector2 snapPos = GridHelper.GetPlacementPosition(lookPos, physDef.PrecisionPlacement);
            Color gridCol = Color.White * 0.15f;
            float sZ = physDef.PrecisionPlacement ? GridHelper.SUB_CELL_SIZE : GridHelper.TILE_SIZE;

            float startX = snapPos.X - (sZ * 1.5f);
            float startY = snapPos.Y - sZ;
            float endX = startX + (sZ * 3);
            float endY = startY + (sZ * 3);

            for (float x = startX; x <= endX; x += sZ) spriteBatch.DrawLine(x, startY, x, endY, gridCol, gridLinesThick);
            for (float y = startY; y <= endY; y += sZ) spriteBatch.DrawLine(startX, y, endX, y, gridCol, gridLinesThick);

            var atlas = state.Assets.GetAtlas(physDef.AtlasName);
            if (atlas != null)
            {
                var previewStage = physDef.Stages[0];
                Rectangle srcRect = new Rectangle(previewStage.SpriteX * 16, previewStage.SpriteY * 16, physDef.CellWidth * 16, physDef.CellHeight * 16);

                RectangleF footprint = new RectangleF(snapPos.X - pivot.X, snapPos.Y - pivot.Y, srcRect.Width, srcRect.Height);
                bool isBlocked = state.Physics.ResolveMovement(footprint, new Vector2(0.01f, 0.01f)) != new Vector2(0.01f, 0.01f);
                // Check overlaps with other placed items
                isBlocked |= state._entityManager.AllEntities.Any(e => {
                    if (e.BaseData is PlacedItemObject placed)
                    {
                        var oDef = state.ItemManager.GetPhysicalDef(placed.ItemID);
                        if (oDef != null)
                        {
                            Vector2 oPivot = new Vector2((oDef.CellWidth * 16) / 2f, oDef.CellHeight * 16);
                            return footprint.Intersects(new RectangleF(e.Position.X - oPivot.X, e.Position.Y - oPivot.Y, oDef.CellWidth * 16, oDef.CellHeight * 16));
                        }
                    }
                    return false;
                });

                Color ghostColor = isBlocked ? (Color.Red * 0.5f) : (Color.LimeGreen * 0.6f);

                spriteBatch.Draw(atlas, snapPos, srcRect, ghostColor, 0f, pivot, 1f, SpriteEffects.None, 0f);
                spriteBatch.DrawRectangle(footprint, ghostColor, gridLinesThick * 2f);
            }
        }
        private void ComposeTexture()
        {
            // 1. Store the current render target so we can restore it later
            RenderTargetBinding[] currentTargets = _graphicsDevice.GetRenderTargets();

            // 2. Set our internal target as the active canvas
            _graphicsDevice.SetRenderTarget(_compositeTarget);

            // 3. Clear it to fully transparent
            _graphicsDevice.Clear(Color.Transparent);

            // 4. Begin the local SpriteBatch. PointClamp ensures crisp pixels.
            _localSpriteBatch.Begin(samplerState: SamplerState.PointClamp);

            // Determine mirroring based on direction
            SpriteEffects effect = (FacingDirection == Direction.West) ? SpriteEffects.FlipHorizontally : SpriteEffects.None;

            foreach (var part in _bodyParts)
            {
                if (part.SourceRectangle != Rectangle.Empty)
                {
                    _localSpriteBatch.Draw(
                        _animationManager.SpriteSheet,
                        CameraCenter,        // Draw at the center of the RenderTarget
                        part.SourceRectangle,
                        Color.White,
                        0f,
                        PlayerCenter,          // The origin point within the source frame
                        1f,
                        effect,
                        0f
                    );
                }
            }

            _localSpriteBatch.End();

            // 5. Restore the original render targets
            _graphicsDevice.SetRenderTargets(currentTargets);
        }
        public RectangleF GetInteractionBox()
        {
            float centerX = Foot.X;
            float feetY = Foot.Y;

            float w = 16;
            float h = 16;

            return FacingDirection switch
            {
                Direction.North => new RectangleF(centerX - w / 2, feetY - h - h, w, h),
                Direction.South => new RectangleF(centerX - w / 2, feetY, w, h),
                Direction.West => new RectangleF(centerX - w / 2 - w, feetY - h, w, h),
                Direction.East => new RectangleF(centerX + w / 2, feetY - h, w, h),
                _ => new RectangleF(centerX - w / 2, feetY - h, w, h)
            };
        }
        public void DrawTargetCellDebug(SpriteBatch spriteBatch, Camera camera, Vector2 mouseWorld)
        {
            // Get the exact cell we are looking at
            Vector2 lookPos = GetTargetInteractionPoint(mouseWorld);
            Point targetGridCell = GridHelper.GetTileCell(lookPos);

            // Convert cell coordinates back to World Space
            float worldX = targetGridCell.X * GridHelper.TILE_SIZE;
            float worldY = targetGridCell.Y * GridHelper.TILE_SIZE;

            RectangleF targetBounds = new RectangleF(worldX, worldY, GridHelper.TILE_SIZE, GridHelper.TILE_SIZE);

            float lineThickness = 1f / camera.Zoom;

            // Draw a semi-transparent Red Box to highlight the target cell
            //spriteBatch.FillRectangle(targetBounds, Color.Red * 0.3f);
            spriteBatch.DrawRectangle(targetBounds, Color.Red, lineThickness);
        }
        public Vector2 GetTargetInteractionPoint(Vector2 mouseWorld)
        {
            if (TargetWalkPos.HasValue) return CachedLookPos;
            // 1. Calculate the Default Point (Directly in front of the player)
            Vector2 defaultPoint = Foot;
            float reach = 24f; // Look ~1.5 tiles ahead
            if (FacingDirection == Direction.North) defaultPoint.Y -= reach;
            if (FacingDirection == Direction.South) defaultPoint.Y += reach;
            if (FacingDirection == Direction.West) defaultPoint.X -= reach;
            if (FacingDirection == Direction.East) defaultPoint.X += reach;

            // 2. Check Mouse Distance
            float dist = Vector2.Distance(Foot, mouseWorld);

            // If mouse is outside 320px OR inside 50px, snap to the default point
            CachedLookPos = (dist > 120 || dist < 12f) ? defaultPoint : mouseWorld;

            // Otherwise, follow the mouse
            return CachedLookPos;
        }
        // The source rect is the entire composite target
        public Rectangle CurrentFrameRect => new Rectangle(0, 0, _compositeTarget.Width, _compositeTarget.Height);
    }

    // A simple class to hold the state of a single body part
    public class BodyPart
    {
        public string Name { get; }
        public Rectangle SourceRectangle { get; set; }

        public BodyPart(string name)
        {
            Name = name;
        }
    }
}
