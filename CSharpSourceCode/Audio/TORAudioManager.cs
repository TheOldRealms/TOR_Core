using System.Collections.Generic;
using System;
using System.IO;
using IOPath = System.IO.Path;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TOR_Core.Utilities;

namespace TOR_Core.Audio
{
    public static class TORAudioManager
    {
        private const string EXTERNAL_SOUND_EVENT = "event:/Extra/voiceover";
        private static readonly List<TORModuleSound> _activeSounds = [];

        // Cache successful lookups only. Native playback handles still belong to individual sounds.
        private static readonly Dictionary<string, string> _resolvedPathCache = new(StringComparer.Ordinal);
        private static readonly Dictionary<string, int> _eventIds = new(StringComparer.Ordinal);

        internal static int ResolveEventId(string eventName)
        {
            if (string.IsNullOrEmpty(eventName)) return -1;
            if (_eventIds.TryGetValue(eventName, out int id)) return id;
            id = SoundEvent.GetEventIdFromString(eventName);
            if (id >= 0) _eventIds[eventName] = id;
            return id;
        }

        public static TORModuleSound CreateSoundInstance(string audioName, bool restartWhenFinished, float volume = 1f, Scene scene = null, bool is3D = false)
        {
            if (!_resolvedPathCache.TryGetValue(audioName, out var soundFilePath))
            {
                soundFilePath = IOPath.Combine(TORPaths.TORArmoryModuleRootPath + "ModuleSounds/", audioName);
                if (!IOPath.HasExtension(soundFilePath)) soundFilePath += ".ogg";

                if (!File.Exists(soundFilePath))
                {
                    bool tryWave = IOPath.GetExtension(soundFilePath).Equals(".ogg", StringComparison.OrdinalIgnoreCase);
                    if (tryWave) soundFilePath = IOPath.ChangeExtension(soundFilePath, ".wav");
                    if (!tryWave || !File.Exists(soundFilePath))
                    {
                        TORCommon.Log($"Sound file not found: {soundFilePath}", NLog.LogLevel.Warn);
                        return null;
                    }
                }
                _resolvedPathCache[audioName] = soundFilePath;
            }

            return new TORModuleSound(audioName, soundFilePath, restartWhenFinished, volume, scene, is3D);
        }

        internal static TORModuleSound CreateRegisteredSoundInstance(string eventName, Scene scene, float maxDuration = 0f)
        {
            return new TORModuleSound(eventName, null, false, 1f, scene, true)
            {
                RegisteredEventName = eventName,
                MaxDuration = maxDuration
            };
        }

        public static void Tick(float dt)
        {
            // managed audio wrappers missing completion callback
            for (var index = _activeSounds.Count - 1; index >= 0; index--)
            {
                if (!_activeSounds[index].UpdatePlayback(dt))
                {
                    _activeSounds.RemoveAt(index);
                }
            }
        }

        public static void StopAll()
        {
            var activeSounds = _activeSounds.ToArray();
            foreach (var sound in activeSounds)
            {
                sound.Remove();
            }
            _activeSounds.Clear();
            _resolvedPathCache.Clear();
            _eventIds.Clear();
        }

        internal static bool StartSound(TORModuleSound sound)
        {
            sound.ReleasePlayback();

            var eventName = sound.RegisteredEventName ?? EXTERNAL_SOUND_EVENT;
            SoundEvent soundEvent;
            if (sound.RegisteredEventName != null)
            {
                // Module sound names must resolve to a sound ID, not a raw FMOD event path.
                var soundId = ResolveEventId(eventName);
                if (soundId < 0)
                {
                    TORCommon.Log($"Registered audio event not found: {eventName}", NLog.LogLevel.Warn);
                    sound.MarkStopped();
                    return false;
                }

                soundEvent = SoundEvent.CreateEvent(soundId, sound.Scene);
            }
            else
            {
                soundEvent = SoundEvent.CreateEventFromExternalFile(eventName, sound.FilePath, sound.Scene, sound.Is3D, isBlocking: false);
            }
            if (soundEvent == null || !soundEvent.IsValid)
            {
                TORCommon.Log($"Native audio event creation failed: {sound.AudioName} | path={sound.FilePath} | event={eventName} | 3d={sound.Is3D} | scene={(sound.Scene == null ? "none" : "set")}", NLog.LogLevel.Warn);
                sound.MarkStopped();
                return false;
            }

            sound.AttachEvent(soundEvent);
            if (sound.Is3D)
            {
                sound.ApplySpatialState();
            }

            if (!soundEvent.Play())
            {
                TORCommon.Log($"Native audio playback failed: {sound.AudioName} | path={sound.FilePath} | event={eventName} | 3d={sound.Is3D} | scene={(sound.Scene == null ? "none" : "set")}", NLog.LogLevel.Warn);
                sound.ReleasePlayback();
                sound.MarkStopped();
                return false;
            }

            sound.MarkStarted();
            if (!_activeSounds.Contains(sound))
            {
                _activeSounds.Add(sound);
            }

            return true;
        }

        internal static void StopSound(TORModuleSound sound)
        {
            sound.ReleasePlayback();
            sound.MarkStopped();
            _activeSounds.Remove(sound);
        }
    }

    public sealed class TORModuleSound
    {
        private SoundEvent _soundEvent;
        private bool _playbackRequested;
        private Vec3 _position;
        private float _range = 25f;
        private float _minDistance = 1f;
        private float _elapsedPlaybackSeconds;

        internal string FilePath { get; }
        internal string RegisteredEventName { get; set; }
        internal float MaxDuration { get; set; }
        internal Scene Scene { get; }
        internal bool Is3D { get; }
        internal float Volume { get; }
        public string AudioName { get; }
        public bool RestartsWhenFinished { get; }
        public bool IsPlaybackRequested => _playbackRequested;
        public bool IsPlaying => _soundEvent != null && _soundEvent.IsValid && _soundEvent.IsPlaying();

        internal TORModuleSound(string audioName, string filePath, bool restartWhenFinished, float volume, Scene scene, bool is3D)
        {
            AudioName = audioName;
            FilePath = filePath;
            RestartsWhenFinished = restartWhenFinished;
            Volume = volume;
            Scene = scene;
            Is3D = is3D;
        }

        public bool Play()
        {
            return TORAudioManager.StartSound(this);
        }

        public void Remove()
        {
            TORAudioManager.StopSound(this);
        }

        // Kept as its own overload so mods compiled against the two-argument version still bind.
        public void SetPosition(Vec3 position, float range) => SetPosition(position, range, 1f);

        /// <param name="range">FMOD maximum distance: silent beyond it.</param>
        /// <param name="minDistance">FMOD minimum distance: full volume inside it, fading starts here.</param>
        public void SetPosition(Vec3 position, float range, float minDistance)
        {
            _position = position;
            _range = range;
            _minDistance = MathF.Clamp(minDistance, 0f, range);
            ApplySpatialState();
        }

        internal void AttachEvent(SoundEvent soundEvent)
        {
            _soundEvent = soundEvent;
        }

        internal void ApplySpatialState()
        {
            if (_soundEvent == null || !_soundEvent.IsValid)
            {
                return;
            }

            _soundEvent.SetPosition(_position);
            _soundEvent.SetEventMinMaxDistance(new Vec3(_minDistance, _range, 0f));
        }

        internal bool UpdatePlayback(float dt)
        {
            if (!_playbackRequested)
            {
                return false;
            }

            if (dt > 0f && !float.IsInfinity(dt))
            {
                _elapsedPlaybackSeconds += dt;
            }

            if (MaxDuration > 0f && _elapsedPlaybackSeconds >= MaxDuration)
            {
                ReleasePlayback();
                MarkStopped();
                return false;
            }

            if (_soundEvent != null && _soundEvent.IsValid && !_soundEvent.IsStopped())
            {
                return true;
            }

            if (RestartsWhenFinished)
            {
                return TORAudioManager.StartSound(this);
            }

            ReleasePlayback();
            MarkStopped();
            return false;
        }

        internal void ReleasePlayback()
        {
            if (_soundEvent != null)
            {
                if (_soundEvent.IsValid)
                {
                    if (_soundEvent.IsPlaying())
                        _soundEvent.Stop();
                    else
                        _soundEvent.Release();
                }
                _soundEvent = null;
            }
        }

        internal void MarkStarted()
        {
            _playbackRequested = true;
            _elapsedPlaybackSeconds = 0f;
        }

        internal void MarkStopped()
        {
            _playbackRequested = false;
        }
    }
}
