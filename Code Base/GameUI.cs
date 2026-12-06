using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using MonoGame.Extended;
using Pixel_Simulations.Data;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Pixel_Simulations.UI
{
    public enum ActiveMenuType { None, Pause, Developer, InfoJournal }

    public class GameUI : IUIContext
    {
        private readonly GameState _state;
        private readonly UITheme _theme;
        private readonly RenderPipeline _pipeline;

        private UIPanel _pauseModal;
        private UIPanel _devModal;
        private UIPanel _infoModal;

        private UIPanel _devBody;
        private string _devActiveTab = "Spawner";

        private UIStackPanel _infoContent;
        private string _infoActiveTab = "Character";

        // Spawner state
        private string _spawnerCategory = "All";
        private string _spawnerSearchQuery = "";
        private int _spawnerQuantity = 5;
        private ItemDefinition _spawnerSelectedItem = null;

        // Spawner UI Elements (retained to prevent focus loss)
        private UIStackPanel _spawnerItemsScroll;
        private UILabel _lblSelectedItemTitle;
        private UILabel _lblSelectedItemMeta;
        private UITextBox _txtQuantityInput;
        private readonly List<UIButton> _itemButtons = new();

        public EditorInputState UIInput { get; private set; }
        public UIElement FocusedElement { get; private set; }

        public GameUI(GameState state, UITheme theme, RenderPipeline pipeline)
        {
            _state = state;
            _theme = theme;
            _pipeline = pipeline;
            UIInput = new EditorInputState();

            BuildPauseModal();
            BuildDevModal();
            BuildInfoJournalModal();
        }

        // ==============================================================
        // 1. ESC: PLAYER PAUSE MENU
        // ==============================================================
        private void BuildPauseModal()
        {
            int w = 520, h = 420;
            Vector2 pos = new Vector2((_pipeline.FinalRect.Width - w) / 2f, (_pipeline.FinalRect.Height - h) / 2f);

            _pauseModal = new UIPanel
            {
                LocalPosition = pos,
                Size = new Vector2(w, h),
                BackgroundColor = new Color(16, 18, 24, 250),
                BorderColor = new Color(50, 60, 80)
            };

            var stack = new UIStackPanel
            {
                Direction = StackDirection.Vertical,
                LocalPosition = new Vector2(24, 20),
                Size = new Vector2(w - 48, h - 40),
                Spacing = 12f,
                PanelBackground = Color.Transparent
            };

            stack.AddChild(new UILabel { Text = "GAME PAUSED", TextColor = Color.Cyan });
            stack.AddChild(new UIPanel { Size = new Vector2(w - 48, 1), BackgroundColor = Color.DarkGray, BorderColor = Color.Transparent });

            // Master Volume
            var sldMasterRow = new UIStackPanel { Direction = StackDirection.Horizontal, Spacing = 10f, PanelBackground = Color.Transparent };
            var lblMaster = new UILabel { Text = $"Master: {(int)(_state.audioManager.MasterVolume * 100)}%", Size = new Vector2(100, 20) };
            var sldMaster = new UISlider { Size = new Vector2(240, 16), Min = 0f, Max = 1f, Value = _state.audioManager.MasterVolume };
            sldMaster.OnValueChanged = v => { _state.audioManager.MasterVolume = v; lblMaster.Text = $"Master: {(int)(v * 100)}%"; };
            sldMasterRow.AddChild(lblMaster); sldMasterRow.AddChild(sldMaster); stack.AddChild(sldMasterRow);

            // SFX Volume
            var sldSfxRow = new UIStackPanel { Direction = StackDirection.Horizontal, Spacing = 10f, PanelBackground = Color.Transparent };
            var lblSfx = new UILabel { Text = $"SFX: {(int)(_state.audioManager.SFXVolume * 100)}%", Size = new Vector2(100, 20) };
            var sldSfx = new UISlider { Size = new Vector2(240, 16), Min = 0f, Max = 1f, Value = _state.audioManager.SFXVolume };
            sldSfx.OnValueChanged = v => { _state.audioManager.SFXVolume = v; lblSfx.Text = $"SFX: {(int)(v * 100)}%"; };
            sldSfxRow.AddChild(lblSfx); sldSfxRow.AddChild(sldSfx); stack.AddChild(sldSfxRow);

            // Music Volume
            var sldMusicRow = new UIStackPanel { Direction = StackDirection.Horizontal, Spacing = 10f, PanelBackground = Color.Transparent };
            var lblMusic = new UILabel { Text = $"Music: {(int)(_state.audioManager.MusicVolume * 100)}%", Size = new Vector2(100, 20) };
            var sldMusic = new UISlider { Size = new Vector2(240, 16), Min = 0f, Max = 1f, Value = _state.audioManager.MusicVolume };
            sldMusic.OnValueChanged = v => { _state.audioManager.MusicVolume = v; lblMusic.Text = $"Music: {(int)(v * 100)}%"; };
            sldMusicRow.AddChild(lblMusic); sldMusicRow.AddChild(sldMusic); stack.AddChild(sldMusicRow);

            // Parallax Toggle
            var btnParallax = new UIButton { Size = new Vector2(w - 48, 28), Text = $"Parallax Depth: {(_state.IsDebug(GameBool.EnableParallax) ? "ENABLED" : "DISABLED")}" };
            btnParallax.OnClick = () => { _state.ToggleDebug(GameBool.EnableParallax); btnParallax.Text = $"Parallax Depth: {(_state.IsDebug(GameBool.EnableParallax) ? "ENABLED" : "DISABLED")}"; };
            stack.AddChild(btnParallax);

            // Save Game
            var btnSave = new UIButton { Size = new Vector2(w - 48, 30), Text = "Save Progress (F5)", BackgroundColor = new Color(35, 75, 115) };
            btnSave.OnClick = () => { _state.SaveGame(); btnSave.Text = "Game Saved!"; };
            stack.AddChild(btnSave);

            // Resume
            var btnResume = new UIButton { Size = new Vector2(w - 48, 32), Text = "Resume (ESC)", BackgroundColor = new Color(30, 100, 60) };
            btnResume.OnClick = () => { _state.UIState_ActiveMenu = ActiveMenuType.None; _state.DebugPool[GameBool.IsPaused] = false; };
            stack.AddChild(btnResume);

            _pauseModal.AddChild(stack);
        }

        // ==============================================================
        // 2. CTRL + ESC: REDESIGNED WIDESCREEN DEVELOPER MENU (1200 x 700)
        // ==============================================================
        private void BuildDevModal()
        {
            int w = 1200, h = 700;
            Vector2 pos = new Vector2((_pipeline.FinalRect.Width - w) / 2f, (_pipeline.FinalRect.Height - h) / 2f);

            _devModal = new UIPanel
            {
                LocalPosition = pos,
                Size = new Vector2(w, h),
                BackgroundColor = new Color(12, 14, 18, 252),
                BorderColor = Color.DarkGoldenrod
            };

            // Top Header Bar
            var topBar = new UIPanel
            {
                LocalPosition = new Vector2(14, 12),
                Size = new Vector2(w - 28, 38),
                BackgroundColor = new Color(18, 22, 30),
                BorderColor = new Color(40, 50, 65)
            };

            var titleLbl = new UILabel
            {
                LocalPosition = new Vector2(14, 10),
                Text = "DEVELOPER WORKSTATION & CHEATS",
                TextColor = Color.Gold
            };
            topBar.AddChild(titleLbl);

            var tabStack = new UIStackPanel
            {
                Direction = StackDirection.Horizontal,
                LocalPosition = new Vector2(w - 530, 6),
                Spacing = 6f,
                PanelBackground = Color.Transparent
            };

            string[] tabs = { "Spawner", "Environment", "Warp", "Telemetry" };
            foreach (var t in tabs)
            {
                string tab = t;
                var btn = new UIButton
                {
                    Size = new Vector2(115, 26),
                    Text = tab,
                    BackgroundColor = _devActiveTab == tab ? Color.DarkCyan : new Color(28, 34, 46)
                };
                btn.OnClick = () => {
                    _devActiveTab = tab;
                    BuildDevModal(); // Clean rebuild
                };
                tabStack.AddChild(btn);
            }
            topBar.AddChild(tabStack);
            _devModal.AddChild(topBar);

            // Main Fixed-Size Body Container
            _devBody = new UIPanel
            {
                LocalPosition = new Vector2(14, 56),
                Size = new Vector2(w - 28, h - 70),
                BackgroundColor = new Color(10, 11, 15),
                BorderColor = new Color(30, 36, 48)
            };
            _devModal.AddChild(_devBody);

            RebuildActiveDevTab();
        }

        private void RebuildActiveDevTab()
        {
            _devBody.ClearChildren();
            float bw = _devBody.Size.X;
            float bh = _devBody.Size.Y;

            // ==========================================================
            // TAB A: TWO-COLUMN ITEM SPAWNER
            // ==========================================================
            if (_devActiveTab == "Spawner")
            {
                float col1W = 440f;
                float col2W = bw - col1W - 24f;

                // --- LEFT COLUMN: ITEM BROWSER (Width 440) ---
                var leftCol = new UIPanel
                {
                    LocalPosition = new Vector2(8, 8),
                    Size = new Vector2(col1W, bh - 16),
                    BackgroundColor = new Color(14, 17, 23),
                    BorderColor = new Color(35, 42, 55)
                };

                // Category Buttons Flow
                var catFlow = new UIFlowPanel
                {
                    LocalPosition = new Vector2(8, 8),
                    Size = new Vector2(col1W - 16, 56),
                    SpacingX = 4f,
                    SpacingY = 4f,
                    Padding = 0f,
                    BackgroundColor = Color.Transparent,
                    BorderColor = Color.Transparent
                };

                string[] cats = { "All", "Material", "Tools", "Seed", "Crop", "Forage", "Fish", "Floor", "DEBUG" };
                foreach (var c in cats)
                {
                    string cat = c;
                    var b = new UIButton
                    {
                        Size = new Vector2(66, 22),
                        Text = cat,
                        BackgroundColor = _spawnerCategory == cat ? Color.DarkCyan : new Color(25, 30, 40)
                    };
                    b.OnClick = () => {
                        _spawnerCategory = cat;
                        BuildDevModal();
                    };
                    catFlow.AddChild(b);
                }
                leftCol.AddChild(catFlow);

                // Live Search Box
                var searchBox = new UITextBox
                {
                    LocalPosition = new Vector2(8, 68),
                    Size = new Vector2(col1W - 16, 26),
                    Placeholder = "Search items by name or ID...",
                    Text = _spawnerSearchQuery
                };
                searchBox.OnTextChanged = q => {
                    _spawnerSearchQuery = q.ToLower();
                    PopulateSpawnerItems();
                };
                leftCol.AddChild(searchBox);

                // Scrollable Item List
                _spawnerItemsScroll = new UIStackPanel
                {
                    Direction = StackDirection.Vertical,
                    LocalPosition = new Vector2(8, 100),
                    Size = new Vector2(col1W - 16, bh - 116),
                    AutoSize = false,
                    ClipToBounds = true,
                    Spacing = 3f,
                    Padding = 4f,
                    PanelBackground = new Color(8, 9, 13),
                    BorderColor = new Color(25, 30, 40)
                };
                leftCol.AddChild(_spawnerItemsScroll);
                _devBody.AddChild(leftCol);

                // --- RIGHT COLUMN: INSPECT & SPAWN ACTION CARD (Width 700) ---
                var rightCol = new UIPanel
                {
                    LocalPosition = new Vector2(col1W + 16, 8),
                    Size = new Vector2(col2W, bh - 16),
                    BackgroundColor = new Color(14, 17, 23),
                    BorderColor = new Color(35, 42, 55)
                };

                var cardStack = new UIStackPanel
                {
                    Direction = StackDirection.Vertical,
                    LocalPosition = new Vector2(20, 20),
                    Size = new Vector2(col2W - 40, bh - 40),
                    Spacing = 14f,
                    PanelBackground = Color.Transparent
                };

                _lblSelectedItemTitle = new UILabel
                {
                    Text = _spawnerSelectedItem != null ? $"#{_spawnerSelectedItem.ID} {_spawnerSelectedItem.Name}" : "Select an item from the left library",
                    TextColor = Color.Yellow
                };
                cardStack.AddChild(_lblSelectedItemTitle);

                _lblSelectedItemMeta = new UILabel
                {
                    Text = _spawnerSelectedItem != null
                        ? $"Category: {_spawnerSelectedItem.Category} | Weight: {_spawnerSelectedItem.MinWeight:F1}-{_spawnerSelectedItem.MaxWeight:F1}kg | Sell: ${_spawnerSelectedItem.SellValue}\nTags: {string.Join(", ", _spawnerSelectedItem.ItemTags)}"
                        : "Click any item in the scrollable browser to inspect its tags and spawn.",
                    TextColor = Color.LightGray
                };
                cardStack.AddChild(_lblSelectedItemMeta);

                cardStack.AddChild(new UIPanel { Size = new Vector2(col2W - 40, 1), BackgroundColor = Color.DarkGray * 0.4f, BorderColor = Color.Transparent });

                // Quantity Controls
                cardStack.AddChild(new UILabel { Text = "Quantity to Spawn:", TextColor = Color.Cyan });

                var qtyRow = new UIStackPanel { Direction = StackDirection.Horizontal, Spacing = 6f, PanelBackground = Color.Transparent };
                _txtQuantityInput = new UITextBox { Size = new Vector2(70, 28), Text = _spawnerQuantity.ToString() };
                _txtQuantityInput.OnTextChanged = t => {
                    if (int.TryParse(t, out int q)) _spawnerQuantity = Math.Max(1, q);
                };
                qtyRow.AddChild(_txtQuantityInput);

                qtyRow.AddChild(CreateStepperBtn("-10", () => StepQuantity(-10)));
                qtyRow.AddChild(CreateStepperBtn("-1", () => StepQuantity(-1)));
                qtyRow.AddChild(CreateStepperBtn("+1", () => StepQuantity(1)));
                qtyRow.AddChild(CreateStepperBtn("+5", () => StepQuantity(5)));
                qtyRow.AddChild(CreateStepperBtn("+25", () => StepQuantity(25)));
                qtyRow.AddChild(CreateStepperBtn("+100", () => StepQuantity(100)));
                qtyRow.AddChild(CreateStepperBtn("MAX", () => { _spawnerQuantity = 999; _txtQuantityInput.Text = "999"; }));
                cardStack.AddChild(qtyRow);

                cardStack.AddChild(new UIPanel { Size = new Vector2(col2W - 40, 1), BackgroundColor = Color.DarkGray * 0.4f, BorderColor = Color.Transparent });

                // Action Buttons
                var btnGive = new UIButton
                {
                    Size = new Vector2(260, 36),
                    Text = "Give to Inventory",
                    BackgroundColor = new Color(30, 100, 60)
                };
                btnGive.OnClick = () => {
                    if (_spawnerSelectedItem != null)
                    {
                        _state.Player.Inventory.AddItem(_spawnerSelectedItem.ID, _spawnerQuantity, _state.ItemManager);
                        _state.Debug_LastCommand = $"Spawned {_spawnerQuantity}x {_spawnerSelectedItem.Name} to Inventory";
                    }
                };
                cardStack.AddChild(btnGive);

                var btnDrop = new UIButton
                {
                    Size = new Vector2(260, 36),
                    Text = "Drop at Player Feet",
                    BackgroundColor = new Color(140, 90, 20)
                };
                btnDrop.OnClick = () => {
                    if (_spawnerSelectedItem != null)
                    {
                        _state.DropItemInWorld(_spawnerSelectedItem.ID, _spawnerQuantity, _state.Player.Foot + new Vector2(0, 16), new Vector2(0, 45));
                        _state.Debug_LastCommand = $"Dropped {_spawnerQuantity}x {_spawnerSelectedItem.Name} at feet";
                    }
                };
                cardStack.AddChild(btnDrop);

                rightCol.AddChild(cardStack);
                _devBody.AddChild(rightCol);

                PopulateSpawnerItems();
            }
            // ==========================================================
            // TAB B: ENVIRONMENT & TIME MACHINE
            // ==========================================================
            else if (_devActiveTab == "Environment")
            {
                var content = new UIStackPanel
                {
                    Direction = StackDirection.Vertical,
                    LocalPosition = new Vector2(24, 20),
                    Size = new Vector2(bw - 48, bh - 40),
                    Spacing = 12f,
                    PanelBackground = Color.Transparent
                };

                content.AddChild(new UILabel { Text = "CALENDAR, SEASONS & TIME MACHINE", TextColor = Color.Gold });

                // 1. Seasons Row
                content.AddChild(new UILabel { Text = "Season Selection (One-Click Override):", TextColor = Color.LightGray });
                var seasonRow = new UIStackPanel { Direction = StackDirection.Horizontal, Spacing = 8f };
                string[] seasons = { "Spring", "Summer", "Monsoon", "Autumn", "Fall", "Winter" };
                for (int i = 0; i < seasons.Length; i++)
                {
                    Season s = (Season)i;
                    var b = new UIButton
                    {
                        Size = new Vector2(120, 28),
                        Text = seasons[i],
                        BackgroundColor = _state.Calendar.CurrentSeason == s ? Color.DarkCyan : new Color(30, 36, 48)
                    };
                    b.OnClick = () => {
                        _state.Calendar.DebugSetDate(s, _state.Calendar.Day);
                        RebuildActiveDevTab();
                    };
                    seasonRow.AddChild(b);
                }
                content.AddChild(seasonRow);

                // 2. Day & Year Steppers
                var dateRow = new UIStackPanel { Direction = StackDirection.Horizontal, Spacing = 10f };
                dateRow.AddChild(new UILabel { Text = $"Date: Year {_state.Calendar.Year}, Day {_state.Calendar.Day} ({_state.Calendar.GetCurrentPhase()} Phase)", Size = new Vector2(280, 24) });

                dateRow.AddChild(CreateStepperBtn("-1d", () => { _state.Calendar.DebugSetDate(_state.Calendar.CurrentSeason, Math.Max(1, _state.Calendar.Day - 1)); RebuildActiveDevTab(); }));
                dateRow.AddChild(CreateStepperBtn("+1d", () => { _state.Calendar.AdvanceDay(); RebuildActiveDevTab(); }));

                var btnSleep = new UIButton { Size = new Vector2(200, 26), Text = "Sleep (Advance 1 Day)", BackgroundColor = Color.DarkGoldenrod };
                btnSleep.OnClick = () => { _state.Calendar.AdvanceDay(); RebuildActiveDevTab(); };
                dateRow.AddChild(btnSleep);
                content.AddChild(dateRow);

                content.AddChild(new UIPanel { Size = new Vector2(bw - 48, 1), BackgroundColor = Color.DarkGray * 0.4f, BorderColor = Color.Transparent });

                // 3. Weather Grid
                content.AddChild(new UILabel { Text = $"Weather Override (Active: {_state.Weather.CurrentWeather})", TextColor = Color.Cyan });
                var wRow1 = new UIStackPanel { Direction = StackDirection.Horizontal, Spacing = 6f };
                string[] weathers1 = { "Clear", "PartlyCloudy", "Overcast", "Fog", "Rain", "Thunderstorm" };
                foreach (var wStr in weathers1)
                {
                    WeatherType wt = Enum.Parse<WeatherType>(wStr);
                    var b = new UIButton { Size = new Vector2(120, 24), Text = wStr, BackgroundColor = _state.Weather.CurrentWeather == wt ? Color.DarkCyan : new Color(30, 36, 48) };
                    b.OnClick = () => { _state.Weather.ForcedWeather = wt; RebuildActiveDevTab(); };
                    wRow1.AddChild(b);
                }
                content.AddChild(wRow1);

                var wRow2 = new UIStackPanel { Direction = StackDirection.Horizontal, Spacing = 6f };
                string[] weathers2 = { "Snow", "Blizzard", "Windy", "DustStorm", "Auto (Forecast)" };
                foreach (var wStr in weathers2)
                {
                    var b = new UIButton { Size = new Vector2(120, 24), Text = wStr, BackgroundColor = new Color(30, 36, 48) };
                    b.OnClick = () => {
                        if (wStr == "Auto (Forecast)") _state.Weather.ForcedWeather = null;
                        else _state.Weather.ForcedWeather = Enum.Parse<WeatherType>(wStr);
                        RebuildActiveDevTab();
                    };
                    wRow2.AddChild(b);
                }
                content.AddChild(wRow2);

                content.AddChild(new UIPanel { Size = new Vector2(bw - 48, 1), BackgroundColor = Color.DarkGray * 0.4f, BorderColor = Color.Transparent });

                // 4. 24-Hour Time Slider & Speed Controls
                int ch = (int)_state.TimeSystem.TimeOfDay; int cm = (int)((_state.TimeSystem.TimeOfDay - ch) * 60);
                var lblTime = new UILabel { Text = $"Time of Day: {ch:D2}:{cm:D2} (Speed Scale: {_state.TimeSystem.TimeScale:F3})" };
                content.AddChild(lblTime);

                var sldTime = new UISlider { Size = new Vector2(bw - 48, 16), Min = 0f, Max = 23.99f, Value = _state.TimeSystem.TimeOfDay };
                sldTime.OnValueChanged = v => { _state.TimeSystem.SetTime(v); int hVal = (int)v; lblTime.Text = $"Time of Day: {hVal:D2}:{(int)((v - hVal) * 60):D2} (Speed Scale: {_state.TimeSystem.TimeScale:F3})"; };
                content.AddChild(sldTime);

                var tRow = new UIStackPanel { Direction = StackDirection.Horizontal, Spacing = 8f };
                tRow.AddChild(CreateTimeBtn("Dawn (06:00)", 6f, sldTime, lblTime));
                tRow.AddChild(CreateTimeBtn("Noon (12:00)", 12f, sldTime, lblTime));
                tRow.AddChild(CreateTimeBtn("Dusk (18:00)", 18f, sldTime, lblTime));
                tRow.AddChild(CreateTimeBtn("Midnight (00:00)", 0f, sldTime, lblTime));

                // Time Multipliers
                var spdPause = new UIButton { Size = new Vector2(55, 24), Text = "Pause" }; spdPause.OnClick = () => _state.TimeSystem.TimeScale = 0f;
                var spd1 = new UIButton { Size = new Vector2(40, 24), Text = "1x" }; spd1.OnClick = () => _state.TimeSystem.TimeScale = 0.016f;
                var spd5 = new UIButton { Size = new Vector2(40, 24), Text = "5x" }; spd5.OnClick = () => _state.TimeSystem.TimeScale = 0.080f;
                var spd20 = new UIButton { Size = new Vector2(45, 24), Text = "20x" }; spd20.OnClick = () => _state.TimeSystem.TimeScale = 0.320f;
                tRow.AddChild(spdPause); tRow.AddChild(spd1); tRow.AddChild(spd5); tRow.AddChild(spd20);

                content.AddChild(tRow);
                _devBody.AddChild(content);
            }
            // ==========================================================
            // TAB C: WARP
            // ==========================================================
            else if (_devActiveTab == "Warp")
            {
                var content = new UIStackPanel { Direction = StackDirection.Vertical, LocalPosition = new Vector2(24, 20), Size = new Vector2(bw - 48, bh - 40), Spacing = 10f };
                content.AddChild(new UILabel { Text = "FAST TRAVEL & TELEPORTATION", TextColor = Color.Cyan });

                var spawns = _state._entityManager.AllEntities.Where(e => e.HasTag(SystemTags.SPAWN) || e.BaseData is PointObject pt && pt.Label.Contains("Spawn"));
                foreach (var s in spawns)
                {
                    var ent = s;
                    var b = new UIButton { Size = new Vector2(360, 28), Text = $"Teleport: {ent.BaseData.Name} ({ent.Position.X:F0},{ent.Position.Y:F0})" };
                    b.OnClick = () => { _state.Player.Position = ent.Position; _state.GameCamera.SnapTo(ent.Position, _state.GameCamera.Zoom); };
                    content.AddChild(b);
                }
                _devBody.AddChild(content);
            }
            // ==========================================================
            // TAB D: TELEMETRY & WORLD TOOLS
            // ==========================================================
            else if (_devActiveTab == "Telemetry")
            {
                var content = new UIStackPanel { Direction = StackDirection.Vertical, LocalPosition = new Vector2(24, 20), Size = new Vector2(bw - 48, bh - 40), Spacing = 12f };
                content.AddChild(new UILabel { Text = "WORLD CLEANUP & TOOLS", TextColor = Color.LimeGreen });

                var btnClear = new UIButton { Size = new Vector2(280, 28), Text = "Clear All Dropped Items in World", BackgroundColor = Color.DarkRed };
                btnClear.OnClick = () => { _state.ActiveSave.DroppedItems.Clear(); btnClear.Text = "World Cleared!"; };
                content.AddChild(btnClear);

                var btnSpawnForages = new UIButton { Size = new Vector2(280, 28), Text = "Force-Spawn Wild Forages (Key: K)", BackgroundColor = Color.DarkGoldenrod };
                btnSpawnForages.OnClick = () => { int c = _state.plantManager.ForceSpawnForages(_state); btnSpawnForages.Text = $"Spawned {c} plants!"; };
                content.AddChild(btnSpawnForages);

                _devBody.AddChild(content);
            }
        }

        private void PopulateSpawnerItems()
        {
            if (_spawnerItemsScroll == null) return;
            _spawnerItemsScroll.ClearChildren();
            _itemButtons.Clear();

            float w = _spawnerItemsScroll.Size.X - 16;
            var filtered = _state.ItemManager.Items.Values
                .Where(i => _spawnerCategory == "All" || string.Equals(i.Category, _spawnerCategory, StringComparison.OrdinalIgnoreCase))
                .Where(i => string.IsNullOrEmpty(_spawnerSearchQuery) || i.Name.ToLower().Contains(_spawnerSearchQuery) || i.ID.ToString().Contains(_spawnerSearchQuery))
                .OrderBy(i => i.ID)
                .ToList();

            foreach (var item in filtered)
            {
                var itm = item;
                bool isSelected = _spawnerSelectedItem?.ID == itm.ID;

                var btn = new UIButton
                {
                    Size = new Vector2(w, 24),
                    Text = $"#{itm.ID} {itm.Name} ({itm.Category})",
                    BackgroundColor = isSelected ? Color.DarkCyan : new Color(24, 28, 38)
                };

                btn.OnClick = () => {
                    _spawnerSelectedItem = itm;
                    if (_lblSelectedItemTitle != null)
                        _lblSelectedItemTitle.Text = $"#{itm.ID} {itm.Name}";
                    if (_lblSelectedItemMeta != null)
                        _lblSelectedItemMeta.Text = $"Category: {itm.Category} | Weight: {itm.MinWeight:F1}-{itm.MaxWeight:F1}kg | Sell: ${itm.SellValue}\nTags: {string.Join(", ", itm.ItemTags)}";

                    // Update button backgrounds directly
                    foreach (var b in _itemButtons)
                        b.BackgroundColor = new Color(24, 28, 38);
                    btn.BackgroundColor = Color.DarkCyan;
                };

                _itemButtons.Add(btn);
                _spawnerItemsScroll.AddChild(btn);
            }
        }

        private void StepQuantity(int delta)
        {
            _spawnerQuantity = Math.Max(1, _spawnerQuantity + delta);
            if (_txtQuantityInput != null) _txtQuantityInput.Text = _spawnerQuantity.ToString();
        }

        private UIButton CreateStepperBtn(string label, Action onClick)
        {
            var btn = new UIButton { Size = new Vector2(38, 28), Text = label, BackgroundColor = new Color(35, 42, 55) };
            btn.OnClick = onClick;
            return btn;
        }

        private UIButton CreateTimeBtn(string label, float hour, UISlider slider, UILabel lbl)
        {
            var btn = new UIButton { Size = new Vector2(110, 24), Text = label, BackgroundColor = new Color(30, 36, 48) };
            btn.OnClick = () => {
                _state.TimeSystem.SetTime(hour);
                slider.Value = hour;
                int ch = (int)hour;
                lbl.Text = $"Time of Day: {ch:D2}:{(int)((hour - ch) * 60):D2}";
            };
            return btn;
        }

        // ==============================================================
        // 3. TAB: IN-GAME JOURNAL
        // ==============================================================
        private void BuildInfoJournalModal()
        {
            int w = 820, h = 500;
            Vector2 pos = new Vector2((_pipeline.FinalRect.Width - w) / 2f, (_pipeline.FinalRect.Height - h) / 2f);

            _infoModal = new UIPanel
            {
                LocalPosition = pos,
                Size = new Vector2(w, h),
                BackgroundColor = new Color(18, 20, 26, 245),
                BorderColor = new Color(60, 75, 95)
            };

            var header = new UIStackPanel { Direction = StackDirection.Horizontal, LocalPosition = new Vector2(16, 12), Spacing = 8f };
            string[] tabs = { "Character", "Map", "NPCs", "Collections", "Achievements" };
            foreach (var t in tabs)
            {
                string tab = t;
                var btn = new UIButton { Size = new Vector2(110, 26), Text = tab, BackgroundColor = Color.Black * 0.4f };
                btn.OnClick = () => { _infoActiveTab = tab; RebuildInfoContent(); };
                header.AddChild(btn);
            }
            _infoModal.AddChild(header);

            _infoContent = new UIStackPanel
            {
                Direction = StackDirection.Vertical,
                LocalPosition = new Vector2(16, 48),
                Size = new Vector2(w - 32, h - 64),
                Spacing = 10f,
                Padding = 12f,
                PanelBackground = new Color(12, 14, 18)
            };
            _infoModal.AddChild(_infoContent);

            RebuildInfoContent();
        }

        private void RebuildInfoContent()
        {
            _infoContent.ClearChildren();

            if (_infoActiveTab == "Character")
            {
                _infoContent.AddChild(new UILabel { Text = "CHARACTER STATUS", TextColor = Color.Yellow });
                _infoContent.AddChild(new UILabel { Text = $"Hero: {_state.Player?.Name ?? "Player"}", TextColor = Color.White });
                _infoContent.AddChild(new UILabel { Text = $"Date: Year {_state.Calendar.Year}, {_state.Calendar.CurrentSeason} (Day {_state.Calendar.Day}) - Phase: {_state.Calendar.GetCurrentPhase()}", TextColor = Color.LightGray });
                _infoContent.AddChild(new UILabel { Text = $"Weather: {_state.Weather.CurrentWeather} | Temp: {_state.Weather.CurrentClimate.TempC:F1} C", TextColor = Color.LimeGreen });
                _infoContent.AddChild(new UILabel { Text = $"Inventory Weight: {_state.Player.Inventory.CurrentWeight:F1} / {_state.Player.Inventory.MaxWeight:F1} kg", TextColor = Color.Cyan });
            }
            else
            {
                _infoContent.AddChild(new UILabel { Text = $"[{_infoActiveTab.ToUpper()}]", TextColor = Color.Gold });
                _infoContent.AddChild(new UILabel { Text = "Page under active development.", TextColor = Color.Gray });
            }
        }

        // ==============================================================
        // 4. UPDATE & INPUT PROCESSING
        // ==============================================================
        public void Update(GameTime gameTime)
        {
            UIInput.CurrentMouse = Mouse.GetState();
            UIInput.CurrentKeyboard = Keyboard.GetState();
            UIInput.MouseWindowPosition = UIInput.CurrentMouse.Position.ToVector2();
            UIInput.Update(gameTime);

            if (_state.UIState_ActiveMenu == ActiveMenuType.Pause)
            {
                CheckFocusClick(_pauseModal, UIInput);
                ApplyGlobalScrolling(_pauseModal, UIInput);
                _pauseModal.Update(UIInput, null);
            }
            else if (_state.UIState_ActiveMenu == ActiveMenuType.Developer)
            {
                CheckFocusClick(_devModal, UIInput);
                ApplyGlobalScrolling(_devModal, UIInput);
                _devModal.Update(UIInput, null);
            }
            else if (_state.UIState_ActiveMenu == ActiveMenuType.InfoJournal)
            {
                CheckFocusClick(_infoModal, UIInput);
                ApplyGlobalScrolling(_infoModal, UIInput);
                _infoModal.Update(UIInput, null);
            }

            UIInput.PreviousMouse = UIInput.CurrentMouse;
            UIInput.PreviousKeyboard = UIInput.CurrentKeyboard;
        }

        private void ApplyGlobalScrolling(UIElement root, EditorInputState input)
        {
            int scrollDelta = input.CurrentMouse.ScrollWheelValue - input.PreviousMouse.ScrollWheelValue;
            if (scrollDelta == 0) return;

            void Traverse(UIElement el)
            {
                if (!el.IsVisible) return;

                foreach (var c in el.Children) Traverse(c);

                if (el is UIStackPanel stack && stack.ClipToBounds && stack.AbsoluteBounds.Contains(input.MouseWindowPosition))
                {
                    float totalH = stack.Children.Count * 27f;
                    float maxScroll = Math.Max(0f, totalH - stack.Size.Y + 20f);
                    float newY = MathHelper.Clamp(stack.ScrollOffset.Y - (scrollDelta * 0.45f), 0f, maxScroll);
                    stack.ScrollOffset = new Vector2(0, newY);
                }
            }
            Traverse(root);
        }

        public void CheckFocusClick(UIElement root, EditorInputState input)
        {
            if (!input.IsNewLeftClick) return;
            var hit = FindElementAt(root, input.MouseWindowPosition);

            if (hit is UITextBox txt)
            {
                SetFocus(txt);
            }
            else if (hit == null || (!(hit is UIButton) && !(hit is UISlider)))
            {
                SetFocus(null);
            }
        }

        private UIElement FindElementAt(UIElement element, Vector2 mousePos)
        {
            if (!element.IsVisible || !element.AbsoluteBounds.Contains(mousePos)) return null;

            for (int i = element.Children.Count - 1; i >= 0; i--)
            {
                var hit = FindElementAt(element.Children[i], mousePos);
                if (hit != null) return hit;
            }
            return element;
        }

        public void SetFocus(UIElement element)
        {
            if (FocusedElement != null) FocusedElement.IsFocused = false;
            FocusedElement = element;
            if (FocusedElement != null) FocusedElement.IsFocused = true;
        }

        public void Draw(SpriteBatch sb)
        {
            if (UITheme.DefaultFont == null && _theme.Font != null)
                UITheme.DefaultFont = _theme.Font;

            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp);

            if (_state.IsDebug(GameBool.ShowDebugText))
                DrawDebugInfo(sb);

            if (_state.UIState_ActiveMenu != ActiveMenuType.None)
            {
                sb.FillRectangle(_pipeline.FinalRect, Color.Black * 0.65f);

                if (_state.UIState_ActiveMenu == ActiveMenuType.Pause) _pauseModal.Draw(sb, this, _theme);
                else if (_state.UIState_ActiveMenu == ActiveMenuType.Developer) _devModal.Draw(sb, this, _theme);
                else if (_state.UIState_ActiveMenu == ActiveMenuType.InfoJournal) _infoModal.Draw(sb, this, _theme);
            }

            sb.End();
        }

        public void DrawIcon(SpriteBatch sb, Rectangle destination, string iconName, Color color) { }
 
        private void DrawDebugInfo(SpriteBatch sb)
            {
                var font = _theme.Font ?? UITheme.DefaultFont;
                if (font == null) return;

                var cam = _state.GameCamera;
                var player = _state.Player;
                var mouseWorld = _state.input.MouseWorldPosition;
                Point mouseCell = GridHelper.GetTileCell(mouseWorld);

                // 1. SAMPLE MASKS BENEATH PLAYER & MOUSE
                Color playerMask = _state.GetMaskColorAt(player.Foot);
                Color mouseMask = _state.GetMaskColorAt(mouseWorld);

                // Lookups
                string pBiome = _state.MaskData.GetBiome(playerMask.R)?.Name ?? "Unassigned";
                string pSpawn = _state.MaskData.GetSpawn(playerMask.G)?.Name ?? "None";
                bool pFarmZone = _state.IsFarmZone(player.Foot);

                string mBiome = _state.MaskData.GetBiome(mouseMask.R)?.Name ?? "Unassigned";
                string mSpawn = _state.MaskData.GetSpawn(mouseMask.G)?.Name ?? "None";
                bool mFarmZone = _state.IsFarmZone(mouseWorld);

                // Inspect hovered soil / crop
                var tilledLayer = _state.CurrentMap?.Layers.OfType<TileLayer>().FirstOrDefault(l => l.Name == "Tilled_Dirt");
                var soilTile = tilledLayer?.GetTileAt(mouseCell);
                string soilStatus = soilTile == null ? "Untilled" : (soilTile.TileID == 3 ? "Watered Dirt (ID 3)" : "Dry Tilled Dirt (ID 2)");

                var hoveredPlant = _state.ActiveSave.ActivePlants.FirstOrDefault(p => p.SoilCell == mouseCell);
                string plantStatus = "None";
                if (hoveredPlant != null)
                {
                    var def = _state.plantManager.GetPlant(hoveredPlant.PlantID);
                    var st = (def != null && hoveredPlant.CurrentStageIndex < def.Stages.Count) ? def.Stages[hoveredPlant.CurrentStageIndex] : null;
                    plantStatus = $"{def?.Name ?? hoveredPlant.PlantID} [Stage {hoveredPlant.CurrentStageIndex}: {st?.Name}] (Watered: {hoveredPlant.IsWateredToday})";
                }

                var heldStack = player?.Inventory?.GetSelectedItem();
                string heldStr = heldStack != null ? $"#{heldStack.ItemID} (Qty: {heldStack.Count})" : "Empty Hands";

                int hrs = (int)_state.TimeSystem.TimeOfDay;
                int mins = (int)((_state.TimeSystem.TimeOfDay - hrs) * 60);

                var sbText = new System.Text.StringBuilder();

                // ==============================================================
                // HEADER & HOTKEY TOGGLE STATUS BAR
                // ==============================================================
                sbText.AppendLine("=== SYSTEM TELEMETRY MONITOR ===");
                sbText.Append($"[Alt+M] Mem: {(_state.IsDebug(GameBool.ShowMemoryDebug) ? "ON" : "OFF")} | ");
                sbText.Append($"[Alt+G] Grass: {(_state.IsDebug(GameBool.ShowGrassDebug) ? "ON" : "OFF")} | ");
                sbText.Append($"[Alt+W] Weather: {(_state.IsDebug(GameBool.ShowWeatherDebug) ? "ON" : "OFF")} | ");
                sbText.Append($"[Alt+P] Phys: {(_state.IsDebug(GameBool.ShowPhysicsDebug) ? "ON" : "OFF")} | ");
                sbText.AppendLine($"[Alt+E] Entities: {(_state.IsDebug(GameBool.ShowEntityDebug) ? "ON" : "OFF")}");
                sbText.AppendLine($"[Alt+N] Mask Probe: {(_state.IsDebug(GameBool.ShowMaskDebug) ? "ON" : "OFF")} | [P] Cycle RT: {_pipeline._currentDebugView}");
                sbText.Append($"[Alt+H] Audio: {(_state.IsDebug(GameBool.ShowAudioDebug) ? "ON" : "OFF")} | ");
                sbText.AppendLine("--------------------------------------------------");

                // ==============================================================
                // CORE ENGINE, CAMERA & TARGET TELEMETRY
                // ==============================================================
                //sbText.AppendLine($"FPS: {_fps:F0} ({_frameTimeMs:F1} ms) | Active RT: {_pipeline._currentDebugView}");
                sbText.AppendLine($"Pipelines: Native={_pipeline.NativeRect.Width}x{_pipeline.NativeRect.Height} | Sim={_pipeline.SimRect.Width}x{_pipeline.SimRect.Height} | Screen={_pipeline.FinalRect.Width}x{_pipeline.FinalRect.Height}");
                sbText.AppendLine($"Camera: Zoom={cam.Zoom:F2}x | Pos=({cam.Position.X:F0}, {cam.Position.Y:F0}) | Frustum=[{cam.SimViewBounds.X},{cam.SimViewBounds.Y} {cam.SimViewBounds.Width}x{cam.SimViewBounds.Height}]");
                sbText.AppendLine($"Player: World=({player.Foot.X:F0}, {player.Foot.Y:F0}) | Facing={player.FacingDirection} | Moving={player.IsMoving} | Indoors={_state.IsInsideBuilding}");
                sbText.AppendLine($"Held Item: {heldStr} | Inventory Weight: {_state.Player.Inventory.CurrentWeight:F1}/{_state.Player.Inventory.MaxWeight:F1} kg");

                // ==============================================================
                // [ALT+N] MASK, TERRAIN & BOTANICAL PROBE (FIXED!)
                // ==============================================================
                if (_state.IsDebug(GameBool.ShowMaskDebug))
                {
                    sbText.AppendLine("\n--- [ALT+N: MASK PROBE & BOTANICALS] ---");
                    sbText.AppendLine($"[PLAYER PROBE] World: ({player.Foot.X:F0}, {player.Foot.Y:F0})");
                    sbText.AppendLine($"   Biome  (R) : [{playerMask.R}] {pBiome}");
                    sbText.AppendLine($"   Spawns (G) : [{playerMask.G}] {pSpawn}");
                    sbText.AppendLine($"   Elev   (B) : [{playerMask.B}] (Alt Offset: -{Math.Round(playerMask.B * (45f / 255f))}px)");
                    sbText.AppendLine($"   Farm Zone  : {(pFarmZone ? "YES (Permitted Soil)" : "NO (Protected)")}");

                    sbText.AppendLine($"[MOUSE PROBE] World: ({mouseWorld.X:F0}, {mouseWorld.Y:F0}) | Cell: ({mouseCell.X}, {mouseCell.Y})");
                    sbText.AppendLine($"   Biome  (R) : [{mouseMask.R}] {mBiome}");
                    sbText.AppendLine($"   Spawns (G) : [{mouseMask.G}] {mSpawn}");
                    sbText.AppendLine($"   Elev   (B) : [{mouseMask.B}]");
                    sbText.AppendLine($"   Farm Zone  : {(mFarmZone ? "YES" : "NO")}");
                    sbText.AppendLine($"   Soil State : {soilStatus}");
                    sbText.AppendLine($"   Plant/Crop : {plantStatus}");

                    sbText.AppendLine($"[BOTANICAL POOL]");
                    sbText.AppendLine($"   Active World Plants : {_state.ActiveSave.ActivePlants.Count} instances");
                    sbText.AppendLine($"   Registered Plant Def: {_state.plantManager.Plants.Count} species");
                    sbText.AppendLine($"   Last Action Status  : {_state.Debug_LastCommand}");
                    sbText.AppendLine($"   [HOTKEY] Press 'K' to Force-Spawn forages across map");
                }

                // ==============================================================
                // [ALT+M] MEMORY, GPU & PERFORMANCE
                // ==============================================================
                if (_state.IsDebug(GameBool.ShowMemoryDebug))
                {
                    sbText.AppendLine("\n--- [ALT+M: MEMORY & GPU PERFORMANCE] ---");
                    //sbText.AppendLine($"Process Working Set: {_processRamMb} MB");
                    //sbText.AppendLine($"GC Managed Heap:     {_gcAllocMb} MB (Gen 0/1/2: {GC.CollectionCount(0)}/{GC.CollectionCount(1)}/{GC.CollectionCount(2)})");
                    sbText.AppendLine($"GPU Adapter:         {_state._gd.Adapter.Description}");
                    sbText.AppendLine($"Composite Textures:  {_state._entityManager._compositeCache.Count} active");
                }

                // ==============================================================
                // [ALT+G] GRASS SYSTEM
                // ==============================================================
                if (_state.IsDebug(GameBool.ShowGrassDebug))
                {
                    sbText.AppendLine("\n--- [ALT+G: PROCEDURAL GRASS] ---");
                    sbText.AppendLine($"Blade Vertices:  {_state.Grass._bladeVertCount:N0} (~{_state.Grass._bladeVertCount / 18:N0} blades)");
                    sbText.AppendLine($"Base Height:     {_state.Grass.Settings.BaseHeight:F1} | Width: {_state.Grass.Settings.BladeWidth:F1}");
                    sbText.AppendLine($"Wind Physics:    Gust={_state.Grass.Settings.GustStrength:F2} | WaveLen={_state.Grass.Settings.WaveLength:F0} | Spd={_state.Grass.Settings.WindSpeed:F1}");
                    sbText.AppendLine($"Cel Stepping:    FPS={_state.Grass.Settings.AnimFPS:F0} | PixelSnap={_state.Grass.Settings.PixelSnap}");
                    sbText.AppendLine($"Loaded Presets:  {_state.Grass.Presets.Count} biomes");
                }

                // ==============================================================
                // [ALT+W] WEATHER & CLIMATE
                // ==============================================================
                if (_state.IsDebug(GameBool.ShowWeatherDebug))
                {
                    sbText.AppendLine("\n--- [ALT+W: WEATHER & CLIMATE] ---");
                    sbText.AppendLine($"Time of Day:   {hrs:D2}:{mins:D2} (Scale: {_state.TimeSystem.TimeScale:F3})");
                    sbText.AppendLine($"Date/Season:   Year {_state.Calendar.Year}, {_state.Calendar.CurrentSeason} (Day {_state.Calendar.Day}, Phase: {_state.Calendar.GetCurrentPhase()})");
                    sbText.AppendLine($"Condition:     {_state.Weather.CurrentWeather} (Forced: {_state.Weather.ForcedWeather?.ToString() ?? "None"})");
                    sbText.AppendLine($"Climate:       {_state.Weather.CurrentClimate.TempC:F1} C | Humid: {_state.Weather.CurrentClimate.Humidity:F0}% | Pressure: {_state.Weather.CurrentClimate.PressureHpa:F0} hPa");
                    sbText.AppendLine($"Wind/Precip:   {_state.Weather.CurrentClimate.WindKph:F0} km/h | Rain: {_state.Weather.Visuals.RainIntensity:F2} | Cloud: {_state.Weather.Visuals.CloudCover:F2}");
                }

                // ==============================================================
                // [ALT+P] PHYSICS & BARRIERS
                // ==============================================================
                if (_state.IsDebug(GameBool.ShowPhysicsDebug))
                {
                    sbText.AppendLine("\n--- [ALT+P: PHYSICS & BARRIERS] ---");
                    sbText.AppendLine($"Total Barriers:   {_state.Physics._barriers.Count}");
                    sbText.AppendLine($"Vaulting Fences:  {_state.Physics._barriers.Count(b => b.IsOneWay)}");
                    sbText.AppendLine($"Static Blockers:  {_state.Physics._barriers.Count(b => !b.IsOneWay)}");
                    sbText.AppendLine($"Player Footbox:   [{player.FootBounds.X:F0}, {player.FootBounds.Y:F0}, {player.FootBounds.Width:F0}x{player.FootBounds.Height:F0}]");
                }

                // ==============================================================
                // [ALT+E] ENTITIES & SCENE
                // ==============================================================
                if (_state.IsDebug(GameBool.ShowEntityDebug))
                {
                    sbText.AppendLine("\n--- [ALT+E: ENTITIES & SCENE] ---");
                    sbText.AppendLine($"Total Registered: {_state._entityManager.AllEntities.Count}");
                    sbText.AppendLine($"Draw List Size:   {_state._entityManager._drawList.Count} ({_state._entityManager._staticSprites.Count} static, {_state._entityManager._simulationSprites.Count} sim)");
                    sbText.AppendLine($"Placed Items:     {_state.ActiveSave.PlacedItems.Count}");
                    sbText.AppendLine($"Destroyed Base:   {_state.ActiveSave.DestroyedBaseIDs.Count}");
                }

                // ==============================================================
                // [ALT+B] MODULAR BUILDINGS
                // ==============================================================
                if (_state.IsDebug(GameBool.ShowBuildingDebug))
                {
                    sbText.AppendLine("\n--- [ALT+B: MODULAR BUILDINGS] ---");
                    var buildings = _state.CurrentMap?.Layers.OfType<ObjectLayer>()
                        .SelectMany(l => l.Objects.OfType<ModularBuildingInstance>())
                        .ToList();

                    sbText.AppendLine($"Building Instances: {buildings?.Count ?? 0}");
                    if (buildings != null)
                    {
                        foreach (var b in buildings)
                        {
                            sbText.AppendLine($" - {b.Name} ({b.BuildingId}): Inside={b.IsPlayerInside}, RoofAlpha={b.RoofAlpha:F2}");
                        }
                    }
                }

                // ==============================================================
                // [ALT+H] AUDIO SYSTEM TELEMETRY MONITOR
                // ==============================================================
                if (_state.IsDebug(GameBool.ShowAudioDebug))
                {
                    var audio = _state.audioManager;
                    sbText.AppendLine("\n--- [ALT+H: AUDIO SYSTEM MONITOR] ---");
                    sbText.AppendLine($"Volumes: Master={(int)(audio.MasterVolume * 100)}% | SFX={(int)(audio.SFXVolume * 100)}% | Music={(int)(audio.MusicVolume * 100)}%");
                    sbText.AppendLine($"Listener: ({audio.ListenerPosition.X:F0}, {audio.ListenerPosition.Y:F0})");

                    // Static Music Readout
                    string musicState = audio.StaticMusic.CurrentTrackInstance != null
                        ? $"{audio.StaticMusic.CurrentTrackInstance.State} (Vol: {(int)(audio.StaticMusic.CurrentTrackInstance.Volume * 100)}%)"
                        : "Not Playing / Missing File";
                    sbText.AppendLine($"BGM Track: '{audio.StaticMusic.ActiveTrackName}' | State: {musicState}");

                    // Registered Sound Banks
                    sbText.AppendLine($"Loaded SFX Banks ({audio.SFX.SoundBanks.Count}):");
                    foreach (var kvp in audio.SFX.SoundBanks)
                    {
                        sbText.AppendLine($"  - [{kvp.Key}] ({kvp.Value.Count} variation(s))");
                    }

                    // Recent Sounds Triggered
                    sbText.AppendLine($"Recent SFX Plays ({audio.RecentSounds.Count}):");
                    if (audio.RecentSounds.Count == 0)
                    {
                        sbText.AppendLine("  (No sound effects played yet. Chop a tree or mine a rock!)");
                    }
                    else
                    {
                        foreach (var s in audio.RecentSounds)
                        {
                            sbText.AppendLine($"  [{s.Time}] '{s.Key}' @ ({s.Position.X:F0},{s.Position.Y:F0}) - Dist: {s.Distance:F0}px | Vol: {s.Volume:F2} | Pan: {s.Pan:F2}");
                        }
                    }

                    // Recent Load Logs
                    sbText.AppendLine("Recent Audio Logs:");
                    foreach (var log in audio.LoadLogs.TakeLast(4))
                    {
                        sbText.AppendLine($"  {log}");
                    }
                }


                string fullText = sbText.ToString();
                Vector2 textSize = font.MeasureString(fullText);

                // Draw frosted dark plate
                Rectangle bgBox = new Rectangle(12, 12, (int)textSize.X + 16, (int)textSize.Y + 16);
                sb.FillRectangle(bgBox, Color.Black * 0.82f);
                sb.DrawRectangle(bgBox, Color.DarkSlateGray * 0.8f, 1f);

                // Render legible shadow and foreground text
                sb.DrawString(font, fullText, new Vector2(21, 21), Color.Black * 0.95f);
                sb.DrawString(font, fullText, new Vector2(20, 20), Color.LimeGreen);
            }
    }
}
    
