using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;
using Microsoft.Xna.Framework.Content;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Pixel_Simulations
{
    public struct SoundTelemetry
    {
        public string Key;
        public Vector2 Position;
        public float Volume;
        public float Pan;
        public float Distance;
        public string Time;
    }

    // =========================================================================
    // 1. SOUND EFFECTS (Robust Dual Loader & 2D Spatial Positioning)
    // =========================================================================
    public class SoundFXManager
    {
        private readonly AudioManager _audio;
        private readonly Random _random = new Random();
        public readonly Dictionary<string, List<SoundEffect>> SoundBanks = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, float> _cooldowns = new(StringComparer.OrdinalIgnoreCase);

        public SoundFXManager(AudioManager audio)
        {
            _audio = audio;
        }

        public bool LoadEffect(ContentManager content, string soundKey, string relativePath)
        {
            var sfx = AudioManager.LoadSoundSafely(content, relativePath);
            if (sfx != null)
            {
                if (!SoundBanks.ContainsKey(soundKey))
                    SoundBanks[soundKey] = new List<SoundEffect>();

                SoundBanks[soundKey].Add(sfx);
                _audio.AddLog($"[SFX Loaded] Key: '{soundKey}' from '{relativePath}'");
                return true;
            }
            return false;
        }

        public void PlaySpatial(string soundKey, Vector2 emitterPos, float maxDistance = 1000f, float volume = 1f, float pitchVariation = 0.08f)
        {
            if (!SoundBanks.TryGetValue(soundKey, out var bank) || bank.Count == 0) return;
            if (IsOnCooldown(soundKey)) return;

            Vector2 listenerPos = _audio.ListenerPosition;
            float distance = Vector2.Distance(listenerPos, emitterPos);
            if (distance > maxDistance) return;

            // Quadratic distance decay
            float norm = Math.Clamp(distance / maxDistance, 0f, 1f);
            float attenuation = (1.0f - norm) * (1.0f - norm);

            // Stereo Pan (-1.0 Left to +1.0 Right)
            float pan = MathHelper.Clamp((emitterPos.X - listenerPos.X) / (maxDistance * 0.5f), -1f, 1f);
            float pitch = (float)(_random.NextDouble() * 2.0 - 1.0) * pitchVariation;
            float finalVolume = MathHelper.Clamp(volume * attenuation * _audio.SFXVolume * _audio.MasterVolume, 0f, 1f);

            var sfx = bank[_random.Next(bank.Count)];
            sfx.Play(finalVolume, pitch, pan);

            _audio.RecordTelemetry(soundKey, emitterPos, finalVolume, pan, distance);
        }

        private bool IsOnCooldown(string soundKey)
        {
            if (_cooldowns.TryGetValue(soundKey, out float timer) && timer > 0f)
                return true;

            _cooldowns[soundKey] = 0.04f; // 40ms gate
            return false;
        }

        public void Update(float dt)
        {
            var keys = new List<string>(_cooldowns.Keys);
            foreach (var k in keys)
            {
                _cooldowns[k] -= dt;
                if (_cooldowns[k] <= 0f) _cooldowns.Remove(k);
            }
        }
    }

    // =========================================================================
    // 2. STEM-BASED DYNAMIC MUSIC (Idle / Bypassed for now)
    // =========================================================================
    public class StemMusicManager
    {
        private readonly AudioManager _audio;
        public bool IsActive => false;

        public StemMusicManager(AudioManager audio)
        {
            _audio = audio;
        }

        public void Update(float dt) { }
    }

    // =========================================================================
    // 3. STATIC MUSIC (Auto-discovers and loops your single music track)
    // =========================================================================
    public class StaticMusicManager
    {
        private readonly AudioManager _audio;
        public SoundEffectInstance CurrentTrackInstance { get; private set; }
        public string ActiveTrackName { get; private set; } = "None";

        public StaticMusicManager(AudioManager audio)
        {
            _audio = audio;
        }

        public bool PlayBackgroundLoop(ContentManager content, string relativePath)
        {
            var sfx = AudioManager.LoadSoundSafely(content, relativePath);
            if (sfx != null)
            {
                CurrentTrackInstance?.Stop();
                CurrentTrackInstance = sfx.CreateInstance();
                CurrentTrackInstance.IsLooped = true;
                CurrentTrackInstance.Volume = _audio.MusicVolume * _audio.MasterVolume;
                CurrentTrackInstance.Play();

                ActiveTrackName = Path.GetFileName(relativePath);
                _audio.AddLog($"[Music Started] Looping: '{relativePath}'");
                return true;
            }
            return false;
        }

        public void Update(float dt)
        {
            if (CurrentTrackInstance != null && CurrentTrackInstance.State == SoundState.Playing)
            {
                CurrentTrackInstance.Volume = _audio.MusicVolume * _audio.MasterVolume;
            }
        }
    }

    // =========================================================================
    // 4. MASTER AUDIO MANAGER
    // =========================================================================
    public class AudioManager
    {
        public SoundFXManager SFX { get; private set; }
        public StemMusicManager Stems { get; private set; }
        public StaticMusicManager StaticMusic { get; private set; }

        public float MasterVolume { get; set; } = 1.0f;
        public float SFXVolume { get; set; } = 0.90f;
        public float MusicVolume { get; set; } = 0.70f;

        public Vector2 ListenerPosition { get; set; }

        public List<string> LoadLogs { get; } = new List<string>();
        public List<SoundTelemetry> RecentSounds { get; } = new List<SoundTelemetry>();

        public AudioManager(EventBus bus)
        {
            SFX = new SoundFXManager(this);
            Stems = new StemMusicManager(this);
            StaticMusic = new StaticMusicManager(this);

            RegisterSubscribers(bus);
        }

        public void LoadContent(ContentManager content)
        {
            LoadLogs.Clear();
            AddLog("Initializing Audio System...");

            // 1. LOAD AVAILABLE SFX (Tries Content.Load then checks loose .wav files)
            SFX.LoadEffect(content, "tree_hit", "Audio/SFX/chop_hit_1");
            SFX.LoadEffect(content, "tree_hit", "Audio/SFX/chop_hit_2");
            SFX.LoadEffect(content, "tree_fell", "Audio/SFX/tree_groan");
            SFX.LoadEffect(content, "tree_impact", "Audio/SFX/tree_crash");
            SFX.LoadEffect(content, "rock_hit", "Audio/SFX/pick_hit");
            SFX.LoadEffect(content, "rock_break", "Audio/SFX/rock_break");
            SFX.LoadEffect(content, "harvest", "Audio/SFX/plant_pick");
            SFX.LoadEffect(content, "item_place", "Audio/SFX/item_drop");
            SFX.LoadEffect(content, "door", "Audio/SFX/door_open");

            // (Skipped hoe and water per your notes)

            // 2. AUTO-DISCOVER & PLAY STATIC BACKGROUND MUSIC
            string[] musicCandidates = {
                "Audio/Music/Static/TestMusicA"
            };

            bool musicFound = false;
            foreach (var path in musicCandidates)
            {
                if (StaticMusic.PlayBackgroundLoop(content, path))
                {
                    musicFound = true;
                    break;
                }
            }

            // Fallback scan: check if any .wav or .mp3 exists in Audio/Music/Static/
            if (!musicFound)
            {
                string staticDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Content", "Audio", "Music", "Static");
                if (Directory.Exists(staticDir))
                {
                    var file = Directory.GetFiles(staticDir, "*.wav").Concat(Directory.GetFiles(staticDir, "*.mp3")).FirstOrDefault();
                    if (file != null)
                    {
                        string rel = "Audio/Music/Static/" + Path.GetFileNameWithoutExtension(file);
                        StaticMusic.PlayBackgroundLoop(content, rel);
                    }
                }
            }
        }

        private void RegisterSubscribers(EventBus bus)
        {
            bus.Subscribe<TreeHitGameCommand>(cmd => SFX.PlaySpatial("tree_hit", cmd.Position, pitchVariation: 0.12f));
            bus.Subscribe<TreeFellGameCommand>(cmd => SFX.PlaySpatial("tree_fell", cmd.Position, volume: 1.15f));
            bus.Subscribe<TreeImpactGameCommand>(cmd => SFX.PlaySpatial("tree_impact", cmd.Position, volume: 1.30f));
            bus.Subscribe<RockHitGameCommand>(cmd => SFX.PlaySpatial("rock_hit", cmd.Position));
            bus.Subscribe<RockBrokenGameCommand>(cmd => SFX.PlaySpatial("rock_break", cmd.Position));
            bus.Subscribe<PlantHarvestedGameCommand>(cmd => SFX.PlaySpatial("harvest", cmd.WorldPosition));
            //bus.Subscribe<ItemPlacedGameCommand>(cmd => SFX.PlaySpatial("item_place", cmd.WorldPosition));
            bus.Subscribe<DoorwayUsedGameCommand>(cmd => SFX.PlaySpatial("door", cmd.Position));
        }

        public void Update(GameTime gameTime, Vector2 listenerWorldPos)
        {
            float dt = (float)gameTime.ElapsedGameTime.TotalSeconds;
            ListenerPosition = listenerWorldPos;

            SFX.Update(dt);
            StaticMusic.Update(dt);
        }

        public void AddLog(string msg)
        {
            LoadLogs.Add(msg);
            if (LoadLogs.Count > 12) LoadLogs.RemoveAt(0);
            System.Diagnostics.Debug.WriteLine(msg);
        }

        public void RecordTelemetry(string key, Vector2 pos, float vol, float pan, float dist)
        {
            RecentSounds.Insert(0, new SoundTelemetry
            {
                Key = key,
                Position = pos,
                Volume = vol,
                Pan = pan,
                Distance = dist,
                Time = DateTime.Now.ToString("HH:mm:ss.ff")
            });
            if (RecentSounds.Count > 6) RecentSounds.RemoveAt(RecentSounds.Count - 1);
        }

        // =========================================================================
        // DUAL LOADER: Tries MGCB Content.Load -> Falls back to loose .wav files
        // =========================================================================
        public static SoundEffect LoadSoundSafely(ContentManager content, string relativePath)
        {
            // 1. Try MGCB compiled .xnb
            try
            {
                System.Diagnostics.Debug.WriteLine($"[AudioManager] Loading filing at {relativePath}");
                return content.Load<SoundEffect>(relativePath);
            }
            catch { }

            // 2. Try loose .wav or .mp3 files on disk
            string[] extensions = { ".wav", ".mp3", ".ogg" };
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;

            string[] rootCandidates = {
                Path.Combine(baseDir, content.RootDirectory),
                Path.Combine(baseDir, "Content"),
                baseDir,
                PathHelper.GetRuntimeAssetsPath()
            };

            foreach (var root in rootCandidates)
            {
                foreach (var ext in extensions)
                {
                    string fullPath = Path.Combine(root, relativePath + ext);
                    if (File.Exists(fullPath))
                    {
                        try
                        {
                            using var stream = File.OpenRead(fullPath);
                            return SoundEffect.FromStream(stream);
                        }
                        catch { }
                    }
                }
            }

            return null;
        }
    }
}