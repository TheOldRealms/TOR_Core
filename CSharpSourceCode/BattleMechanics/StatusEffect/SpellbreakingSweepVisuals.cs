using System.Collections.Generic;
using System.Linq;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TOR_Core.Utilities;

namespace TOR_Core.BattleMechanics.StatusEffect
{
    /// <summary>
    /// What a unit inside a Rune of Spellbreaking sweep shows. A higher value wins when one cast reaches a unit twice.
    /// </summary>
    internal enum SpellbreakingRole : byte
    {
        Swept = 0,
        Cleansed = 1,
        Drained = 2,
        Sealed = 3
    }

    /// <summary>
    /// Cosmetic owner for the Rune of Spellbreaking ground sweep and the empowered lances on enemy casters.
    /// Mission-only: no saved state, and the prefabs carry no scripts, physics or lights. The rune script only schedules;
    /// StatusEffectMissionLogic ticks this owner, which creates, drives and removes every entity.
    /// Cue times follow runelord_rune_of_spellbreaking.wav (measured 2026-11-14): strike 0.20 s, low body to 1.75 s,
    /// riser 1.75-3.10 s, near silence 3.10-3.65 s, bright break 3.70 s, shimmer to about 4.6 s.
    /// Gameplay (cleanse, drain, cooldowns) still resolves at the trigger instant; only the visuals follow the sound.
    /// </summary>
    internal sealed class SpellbreakingSweepVisuals
    {
        internal const float StrikeAt = 0.20f;
        internal const float BodyEnd = 1.75f;
        internal const float RiseEnd = 3.10f;
        internal const float BreathEnd = 3.65f;
        internal const float BreakAt = 3.70f;
        internal const float TailEnd = 4.60f;
        internal const float VisualEnd = 5.00f;
        internal const float LanceDropAt = 3.55f;
        internal const int MaxLances = 24;
        // Units per cast that get the falling motes (one capped emitter each). Drained and cleansed units come first.
        internal const int MaxUnitVisuals = 60;

        private const string SweepPrefab = "spellbreaking_sweep";
        private const string LancePrefab = "spellbreaking_lance";
        // rune_of_spellbreaking's template radius. The script is not given the perk-adjusted value.
        private const float SweepRadius = 12f;
        private const float LanceDropHeight = 14f;

        private static readonly Vec3 Violet = new Vec3(0.62f, 0.26f, 1f);
        private static readonly Vec3 HotWhite = new Vec3(1f, 0.95f, 0.9f);
        private static readonly Vec3 Gold = new Vec3(1f, 0.78f, 0.35f);

        private sealed class Lance
        {
            public Agent Target;
            public bool SpawnAttempted;
            public bool Done;
            public Vec3 Ground;
            public GameEntity Entity;
            public ParticleSystem Particles;
            public GameEntity Seal;
            public bool SealVisible = true;
        }

        private sealed class Sweep
        {
            public Mission Mission;
            public Vec3 Position;
            public float StartTime;
            public bool SpawnAttempted;
            public GameEntity Root;
            public GameEntity Shatter;
            public bool ShatterVisible = true;
            public GameEntity MotesEntity;
            public GameEntity CoreEntity;
            public GameEntity SparkleEntity;
            public ParticleSystem Motes;
            public ParticleSystem Core;
            public ParticleSystem Sparkle;
            public readonly List<Lance> Lances = new();
        }

        private readonly List<Sweep> _sweeps = new();
        private bool _missingPrefabLogged;

        /// <summary>Schedules one sweep. Called from the rune script; no native work happens here.</summary>
        internal void Schedule(Mission mission, Vec3 position, float startTime, List<Agent> lanceTargets)
        {
            if (mission == null || !IsFinite(position) || !IsFinite(startTime) || startTime < 0f) return;

            var sweep = new Sweep { Mission = mission, Position = position, StartTime = startTime };
            if (lanceTargets != null)
            {
                foreach (var agent in lanceTargets)
                {
                    if (agent == null) continue;
                    if (sweep.Lances.Count >= MaxLances) break;
                    sweep.Lances.Add(new Lance { Target = agent });
                }
            }
            _sweeps.Add(sweep);
        }

        internal void Tick(Mission mission)
        {
            for (int i = _sweeps.Count - 1; i >= 0; i--)
            {
                var sweep = _sweeps[i];
                var elapsed = mission == null ? -1f : mission.CurrentTime - sweep.StartTime;
                if (mission == null || mission != sweep.Mission || mission.Scene == null ||
                    !IsFinite(elapsed) || elapsed < 0f || elapsed >= VisualEnd)
                {
                    Release(sweep, mission);
                    _sweeps.RemoveAt(i);
                    continue;
                }

                if (!sweep.SpawnAttempted) SpawnSweep(sweep, mission);
                DriveSweep(sweep, elapsed);
                foreach (var lance in sweep.Lances) TickLance(lance, mission, elapsed);
            }
        }

        /// <summary>Removes everything. Safe to call repeatedly and at mission end.</summary>
        internal void Clear(Mission mission)
        {
            foreach (var sweep in _sweeps) Release(sweep, mission);
            _sweeps.Clear();
        }

        private void SpawnSweep(Sweep sweep, Mission mission)
        {
            sweep.SpawnAttempted = true;
            if (!GameEntity.PrefabExists(SweepPrefab))
            {
                LogMissing(SweepPrefab);
                return;
            }

            sweep.Root = GameEntity.InstantiateWithRestOffset(mission.Scene, SweepPrefab, false,
                new MatrixFrame(Mat3.Identity, sweep.Position), 0f, callScriptCallbacks: false);
            if (sweep.Root == null) return;

            foreach (var child in sweep.Root.GetChildren())
            {

                switch (child.Name)
                {
                    case "spellbreaking_sweep_shatter":
                        sweep.Shatter = child;
                        break;
                    case "spellbreaking_sweep_motes":
                        sweep.MotesEntity = child;
                        sweep.Motes = ParticlesOf(child);
                        sweep.Motes?.SetRuntimeTimeMultiplier(2f);
                        break;
                    case "spellbreaking_sweep_core":
                        sweep.CoreEntity = child;
                        sweep.Core = ParticlesOf(child);
                        sweep.Core?.SetRuntimeTimeMultiplier(2f);
                        break;
                    case "spellbreaking_sweep_sparkle":
                        sweep.SparkleEntity = child;
                        sweep.Sparkle = ParticlesOf(child);
                        sweep.Sparkle?.SetRuntimeTimeMultiplier(1.5f);
                        break;
                }
            }
        }

        private static void DriveSweep(Sweep sweep, float t)
        {
            if (sweep.Root == null) return;

            if (sweep.Shatter != null)
            {
                var progress = ShatterProgress(t);
                if (progress < 0f)
                {
                    SetMesh(sweep.Shatter, ref sweep.ShatterVisible, 0f, HotWhite);
                }
                else
                {
                    var eased = 1f - (1f - progress) * (1f - progress) * (1f - progress);
                    var size = Lerp(0.15f, 1.1f, eased) * SweepRadius * 2f;
                    var frame = new MatrixFrame(Mat3.Identity, new Vec3(0f, 0f, 0.08f));
                    frame.Scale(new Vec3(size, size, 1f));
                    sweep.Shatter.SetFrame(ref frame);
                    var fade = 1f - progress;
                    SetMesh(sweep.Shatter, ref sweep.ShatterVisible, 0.95f * fade * MathF.Sqrt(fade), Lerp(HotWhite, Gold, progress));
                }
            }

            if (sweep.Motes != null)
            {
                var disc = MotesDiscScale(t);
                var frame = MatrixFrame.Identity;
                frame.Scale(new Vec3(disc, disc, 0.04f));
                sweep.Motes.SetLocalFrame(in frame);
                sweep.Motes.SetRuntimeEmissionRateMultiplier(MotesEmission(t));
            }

            sweep.Core?.SetRuntimeEmissionRateMultiplier(CoreEmission(t));

            if (sweep.Sparkle != null)
            {
                var frame = MatrixFrame.Identity;
                frame.Scale(new Vec3(1f, 1f, 0.2f));
                sweep.Sparkle.SetLocalFrame(in frame);
                sweep.Sparkle.SetRuntimeEmissionRateMultiplier(SparkleEmission(t));
            }
        }

        private void TickLance(Lance lance, Mission mission, float t)
        {
            if (lance.Done || t < LanceDropAt) return;

            if (!lance.SpawnAttempted)
            {
                lance.SpawnAttempted = true;
                var target = lance.Target;
                if (target == null || !target.IsActive())
                {
                    lance.Done = true;
                    return;
                }

                var ground = target.Position;
                if (!IsFinite(ground))
                {
                    lance.Done = true;
                    return;
                }

                if (!GameEntity.PrefabExists(LancePrefab))
                {
                    LogMissing(LancePrefab);
                    lance.Done = true;
                    return;
                }

                lance.Ground = ground;
                lance.Entity = GameEntity.InstantiateWithRestOffset(mission.Scene, LancePrefab, false,
                    new MatrixFrame(Mat3.Identity, ground + new Vec3(0f, 0f, LanceDropHeight)), 0f, callScriptCallbacks: false);
                if (lance.Entity == null)
                {
                    lance.Done = true;
                    return;
                }

                lance.Particles = ParticlesOf(lance.Entity);
                lance.Seal = lance.Entity.GetChildren().FirstOrDefault(x => x.Name == "spellbreaking_lance_seal");
            }

            if (lance.Entity == null) return;

            var drop = LanceDropOffset(t);
            lance.Entity.SetGlobalFrame(new MatrixFrame(Mat3.Identity, lance.Ground + new Vec3(0f, 0f, drop)));

            if (lance.Particles != null)
            {
                var width = LanceWidth(t);
                var frame = MatrixFrame.Identity;
                frame.Scale(new Vec3(width, width, 1f));
                lance.Particles.SetLocalFrame(in frame);
                lance.Particles.SetRuntimeEmissionRateMultiplier(LanceEmission(t));
            }

            if (lance.Seal != null)
            {
                // The seal stays on the ground while the lance is still falling.
                var frame = new MatrixFrame(Mat3.Identity, new Vec3(0f, 0f, 0.06f - drop));
                frame.Scale(new Vec3(2.4f, 2.4f, 1f));
                lance.Seal.SetFrame(ref frame);
                SetMesh(lance.Seal, ref lance.SealVisible, SealAlpha(t), Violet);
            }
        }

        /// <summary>
        /// Fades a rune mesh. SetFactorColor is proven on this mesh (the crosshair recolours it); SetAlpha is not,
        /// so the colour is also scaled by alpha and the mesh is hidden outright at zero.
        /// </summary>
        private static void SetMesh(GameEntity mesh, ref bool visible, float alpha, Vec3 rgb)
        {
            var show = alpha > 0.002f;
            if (show != visible)
            {
                mesh.SetVisibilityExcludeParents(show);
                visible = show;
            }
            if (!show) return;
            mesh.SetFactorColor(ToColor(rgb * alpha));
            mesh.SetAlpha(alpha);
        }

        private static void Release(Sweep sweep, Mission mission)
        {
            var sceneAlive = mission != null && mission == sweep.Mission && mission.Scene != null;
            if (sceneAlive)
            {
                StopParticles(sweep.MotesEntity, sweep.Motes);
                StopParticles(sweep.CoreEntity, sweep.Core);
                StopParticles(sweep.SparkleEntity, sweep.Sparkle);
                sweep.Root?.Remove(0);

                foreach (var lance in sweep.Lances)
                {
                    if (lance.Entity == null) continue;
                    StopParticles(lance.Entity, lance.Particles);
                    lance.Entity.Remove(0);
                }
            }

            sweep.Root = sweep.Shatter = sweep.MotesEntity = sweep.CoreEntity = sweep.SparkleEntity = null;
            sweep.Motes = sweep.Core = sweep.Sparkle = null;
            foreach (var lance in sweep.Lances)
            {
                lance.Entity = lance.Seal = null;
                lance.Particles = null;
                lance.Target = null;
                lance.Done = true;
            }
        }

        private static void StopParticles(GameEntity entity, ParticleSystem particles)
        {
            particles?.SetRuntimeEmissionRateMultiplier(0f);
            particles?.SetEnable(false);
            entity?.RemoveAllParticleSystems();
        }

        private static ParticleSystem ParticlesOf(GameEntity entity) =>
            entity.GetComponentAtIndex(0, GameEntity.ComponentType.ParticleSystemInstanced) as ParticleSystem;

        private void LogMissing(string prefab)
        {
            if (_missingPrefabLogged) return;
            _missingPrefabLogged = true;
            TORCommon.Log("Spellbreaking visual prefab missing: " + prefab, NLog.LogLevel.Warn);
        }

        // ---- Timeline curves. Pure functions of seconds since the trigger. ----

        /// <summary>-1 before the break, then 0..1 over the shatter ring's 0.4 s expansion, then -1 again.</summary>
        internal static float ShatterProgress(float t)
        {
            if (t < BreakAt || t >= BreakAt + 0.4f) return -1f;
            return (t - BreakAt) / 0.4f;
        }

        internal static float MotesEmission(float t)
        {
            if (t < StrikeAt) return 0f;
            if (t < 0.45f) return 1.4f;
            if (t < BodyEnd) return 0.45f;
            if (t < RiseEnd) return Lerp(0.45f, 1.3f, Ramp(t, BodyEnd, RiseEnd));
            if (t < BreakAt) return 0.08f;
            return 0f;
        }

        internal static float MotesDiscScale(float t)
        {
            if (t < BodyEnd) return 1f;
            if (t < RiseEnd)
            {
                var r = Ramp(t, BodyEnd, RiseEnd);
                return Lerp(1f, 0.25f, r * r);
            }
            if (t < BreakAt) return Lerp(0.25f, 0.06f, Ramp(t, RiseEnd, 3.4f));
            return 1f;
        }

        internal static float CoreEmission(float t)
        {
            if (t < RiseEnd) return 0f;
            if (t < BreakAt) return Lerp(0.1f, 0.45f, Ramp(t, RiseEnd, BreakAt));
            if (t < 3.84f) return 3f;
            if (t < 4f) return Lerp(3f, 0f, Ramp(t, 3.84f, 4f));
            return 0f;
        }

        internal static float SparkleEmission(float t)
        {
            if (t < 3.75f || t >= TailEnd) return 0f;
            return Lerp(1f, 0f, Ramp(t, 3.75f, TailEnd));
        }

        internal static float LanceDropOffset(float t)
        {
            if (t < LanceDropAt) return LanceDropHeight;
            if (t >= BreakAt) return 0f;
            var remaining = 1f - Ramp(t, LanceDropAt, BreakAt);
            return LanceDropHeight * remaining * remaining;
        }

        internal static float LanceWidth(float t)
        {
            if (t < BreakAt) return 0.35f;
            if (t < 3.85f) return Lerp(0.35f, 0.8f, Ramp(t, BreakAt, 3.85f));
            if (t < 4.7f) return Lerp(0.8f, 0.25f, Ramp(t, 3.85f, 4.7f));
            return 0.25f;
        }

        internal static float LanceEmission(float t)
        {
            if (t < LanceDropAt) return 0f;
            if (t < BreakAt) return 1.2f;
            if (t < 3.95f) return 1.8f;
            if (t < 4.7f) return Lerp(1.8f, 0f, Ramp(t, 3.95f, 4.7f));
            return 0f;
        }

        internal static float SealAlpha(float t)
        {
            if (t < BreakAt) return 0f;
            if (t < 3.8f) return 0.9f;
            return Lerp(0.9f, 0f, Ramp(t, 3.8f, VisualEnd));
        }

        internal static float Ramp(float t, float from, float to) => Clamp01((t - from) / (to - from));

        private static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;

        private static float Lerp(float a, float b, float t) => a + (b - a) * t;

        private static Vec3 Lerp(Vec3 a, Vec3 b, float t) => new Vec3(Lerp(a.x, b.x, t), Lerp(a.y, b.y, t), Lerp(a.z, b.z, t));

        private static uint ToColor(Vec3 rgb) => new Color(Clamp01(rgb.x), Clamp01(rgb.y), Clamp01(rgb.z), 1f).ToUnsignedInteger();

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        private static bool IsFinite(Vec3 v) => IsFinite(v.x) && IsFinite(v.y) && IsFinite(v.z);
    }
}
