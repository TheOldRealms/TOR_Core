using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TOR_Core.Extensions;
using TOR_Core.Utilities;

namespace TOR_Core.BattleMechanics.StatusEffect
{
    /// <summary>
    /// Owns bespoke Dwarf/Rune status visual timelines (Oath and Steel pulses, Hearth and Home flash,
    /// and Rune of Spellbreaking body drain/burst) keyed per affected agent so ordinary agents in large
    /// battles carry zero visual state fields on StatusEffectComponent.
    /// </summary>
    internal sealed class RuneStatusVisualCoordinator
    {
        private sealed class OathAndSteelState
        {
            public float StartTime = -1f;
            public StatusEffectComponent.EffectData Data;
            public int Phase = -1;
        }

        private sealed class HearthAndHomeState
        {
            public float StartTime = -1f;
            public Mission Mission;
            public StatusEffectComponent.EffectData Data;
            public int Phase = -1;
            public float Emission;
        }

        private sealed class SpellbreakingState
        {
            public float StartTime = -1f;
            public Mission Mission;
            public GameEntity VisualEntity;
            public GameEntity Rune;
            public ParticleSystem Particles;
            public bool RestartPending;
            public bool ShowParticles;
            public SpellbreakingRole Role;
            public bool PrefabAttempted;
            public string Prefab;
        }

        private readonly Dictionary<Agent, OathAndSteelState> _oathAndSteel = new();
        private readonly Dictionary<Agent, HearthAndHomeState> _hearthAndHome = new();
        private readonly Dictionary<Agent, SpellbreakingState> _spellbreaking = new();
        private readonly List<Agent> _done = new();
        private const int AttachmentsPerTick = 12;
        private readonly Queue<(StatusEffectComponent Owner, StatusEffectComponent.EffectData Data)> _pending = new();

        internal void QueueAttachment(StatusEffectComponent owner, StatusEffectComponent.EffectData data)
        {
            _pending.Enqueue((owner, data));
        }

        private void DrainAttachments()
        {
            // One shared FIFO for both runes, including overlapping casts. Stale leases cost no spawn.
            int budget = AttachmentsPerTick;
            while (budget > 0 && _pending.Count > 0)
            {
                var (owner, data) = _pending.Dequeue();
                if (owner.AttachPendingRuneVisual(data)) budget--;
            }
        }

        internal bool StartSpellbreakingVisual(Agent agent, float startTime, bool showParticles, SpellbreakingRole role = SpellbreakingRole.Swept)
        {
            var component = agent?.GetComponent<StatusEffectComponent>();
            if (agent == null || component == null || component.IsDisabled || !IsFinite(startTime) || startTime < 0f || Mission.Current == null)
                return false;

            if (!_spellbreaking.TryGetValue(agent, out var state))
            {
                state = new SpellbreakingState();
                _spellbreaking[agent] = state;
            }

            // Trigger scripts may run outside the visual tick. Schedule only; native work stays on the mission tick.
            var sameCast = state.StartTime == startTime;
            state.ShowParticles = showParticles || (sameCast && state.ShowParticles);
            state.Role = sameCast && state.Role > role ? state.Role : role;
            state.Mission = Mission.Current;
            state.StartTime = startTime;
            state.RestartPending = state.ShowParticles;
            return true;
        }

        internal void StartOathAndSteelVisualPulses(Agent agent, float startTime)
        {
            var component = agent?.GetComponent<StatusEffectComponent>();
            if (agent == null || component == null || component.IsDisabled || !IsFinite(startTime) || startTime < 0f)
                return;

            // Status application is queued; only schedule here, then touch native visuals on the mission tick.
            if (!_oathAndSteel.TryGetValue(agent, out var state))
            {
                state = new OathAndSteelState();
                _oathAndSteel[agent] = state;
            }

            state.StartTime = startTime;
            state.Data = null;
            state.Phase = -1;
        }

        internal void StartHearthAndHomeVisual(Agent agent, float startTime)
        {
            var component = agent?.GetComponent<StatusEffectComponent>();
            if (agent == null || component == null || component.IsDisabled || !IsFinite(startTime) || startTime < 0f || Mission.Current == null)
                return;

            // Recasts reuse the existing reload-buff attachment rather than adding another layer.
            if (!_hearthAndHome.TryGetValue(agent, out var state))
            {
                state = new HearthAndHomeState();
                _hearthAndHome[agent] = state;
            }

            state.StartTime = startTime;
            state.Mission = Mission.Current;
            state.Data = null;
            state.Phase = -1;
        }

        internal void Tick(Mission mission)
        {
            if (mission == null) return;
            if (_pending.Count > 0 && mission.Scene != null && !mission.MissionEnded && !mission.IsMissionEnding && !mission.MissionIsEnding)
                DrainAttachments();
            TickOathAndSteel(mission);
            TickHearthAndHome(mission);
            TickSpellbreaking(mission);
        }

        internal void OnEffectVisualsRemoved(Agent agent, StatusEffectComponent.EffectData data)
        {
            if (agent == null || data == null) return;
            if (_oathAndSteel.TryGetValue(agent, out var oath) && ReferenceEquals(oath.Data, data))
                _oathAndSteel.Remove(agent);
            if (_hearthAndHome.TryGetValue(agent, out var hearth) && ReferenceEquals(hearth.Data, data))
                _hearthAndHome.Remove(agent);
        }

        internal void ClearAgent(Agent agent, bool allowNativeCleanup)
        {
            if (agent == null) return;
            _oathAndSteel.Remove(agent);
            _hearthAndHome.Remove(agent);
            if (_spellbreaking.TryGetValue(agent, out var spellState))
            {
                ClearSpellbreakingState(spellState, allowNativeCleanup);
                _spellbreaking.Remove(agent);
            }
        }

        internal void ClearAll(bool allowNativeCleanup)
        {
            _pending.Clear();
            _oathAndSteel.Clear();
            _hearthAndHome.Clear();
            foreach (var state in _spellbreaking.Values)
            {
                ClearSpellbreakingState(state, allowNativeCleanup);
            }
            _spellbreaking.Clear();
            _done.Clear();
        }

        internal static bool GetSpellbreakingVisualEnvelope(float elapsed, out float drain, out float glow, out float flash, out float burst)
        {
            drain = glow = flash = burst = 0f;
            if (!IsFinite(elapsed) || elapsed < 0f || elapsed >= SpellbreakingSweepVisuals.VisualEnd) return false;

            const float strike = SpellbreakingSweepVisuals.StrikeAt;
            const float bodyEnd = SpellbreakingSweepVisuals.BodyEnd;
            const float riseEnd = SpellbreakingSweepVisuals.RiseEnd;
            const float breathEnd = SpellbreakingSweepVisuals.BreathEnd;
            const float breakAt = SpellbreakingSweepVisuals.BreakAt;
            const float tailEnd = SpellbreakingSweepVisuals.TailEnd;

            flash = elapsed < strike ? 0f : MathF.Clamp(1f - (elapsed - strike) / 0.35f, 0f, 1f);
            drain = MathF.Clamp((elapsed - 0.35f) / (breathEnd - 0.35f), 0f, 1f);
            burst = elapsed < breakAt ? 0f : MathF.Clamp(1f - (elapsed - breakAt) / 0.25f, 0f, 1f);

            if (elapsed < strike) glow = 0f;
            else if (elapsed < 0.5f) glow = 0.8f - 0.3f * (elapsed - strike) / (0.5f - strike);
            else if (elapsed < bodyEnd) glow = 0.5f - 0.1f * (elapsed - 0.5f) / (bodyEnd - 0.5f);
            else if (elapsed < riseEnd)
            {
                var rise = (elapsed - bodyEnd) / (riseEnd - bodyEnd);
                glow = 0.4f + 0.6f * rise * rise;
            }
            else if (elapsed < breakAt) glow = MathF.Max(0.15f, 1f - 0.85f * (elapsed - riseEnd) / 0.12f);
            else if (elapsed < tailEnd) glow = 1f - (elapsed - breakAt) / (tailEnd - breakAt);
            return true;
        }

        internal static string SpellbreakingParticlePrefab(SpellbreakingRole role) => role switch
        {
            SpellbreakingRole.Swept => "spellbreaking_violet_fall",
            SpellbreakingRole.Cleansed => "spellbreaking_violet_drain",
            SpellbreakingRole.Drained => "spellbreaking_violet_drain",
            _ => null
        };

        internal static float SpellbreakingFallEmission(float elapsed, float glow)
        {
            if (elapsed < SpellbreakingSweepVisuals.StrikeAt || elapsed >= SpellbreakingSweepVisuals.BreakAt) return 0f;
            return 0.35f + 0.65f * glow;
        }

        internal static int GetHearthAndHomeVisualEnvelope(float elapsed, out float emission)
        {
            const float explosionAt = 5.20f;
            const float flashHold = 0.16f;
            const float fadeDuration = 0.20f;
            emission = 0.35f;
            if (!IsFinite(elapsed) || elapsed < 0f) return -1;
            if (elapsed < explosionAt)
            {
                emission = 0.12f + 0.73f * (elapsed / explosionAt);
                return 0;
            }
            float fadeElapsed = Math.Max(0f, elapsed - (explosionAt + flashHold));
            if (fadeElapsed < fadeDuration)
            {
                emission = 0.35f + 2.65f * (1f - fadeElapsed / fadeDuration);
                return 1;
            }
            return 2;
        }

        internal static bool IsOathAndSteelVisualEffect(StatusEffect effect)
        {
            var id = effect.Template.StringID;
            return id == "oath_and_steel_buff_res" || id?.StartsWith("oath_and_steel_buff_res*cloned*", StringComparison.Ordinal) == true;
        }

        internal static bool IsHearthAndHomeVisualEffect(StatusEffect effect)
        {
            var id = effect.Template.StringID;
            return id == "hearth_and_home_buff_rls" || id?.StartsWith("hearth_and_home_buff_rls*cloned*", StringComparison.Ordinal) == true;
        }

        internal static int GetOathAndSteelVisualPhase(float elapsed)
        {
            if (!IsFinite(elapsed) || elapsed < 0f || elapsed >= 3.915f) return 6;
            if (elapsed < 0.110f) return 0;
            if (elapsed < 0.560f) return 1;
            if (elapsed < 1.790f) return 2;
            if (elapsed < 2.240f) return 3;
            if (elapsed < 3.465f) return 4;
            return 5;
        }

        private void TickOathAndSteel(Mission mission)
        {
            if (_oathAndSteel.Count == 0) return;

            _done.Clear();
            foreach (var pair in _oathAndSteel)
            {
                var agent = pair.Key;
                var state = pair.Value;
                var component = agent?.GetComponent<StatusEffectComponent>();
                if (state.StartTime < 0f || component == null || component.IsDisabled ||
                    !agent.IsActive() || agent.IsFadingOut() || !agent.HasUsableVisuals())
                {
                    component?.RestoreAttachedParticles(state.Data, 1f, forceEnable: true);
                    _done.Add(agent);
                    continue;
                }

                var phase = GetOathAndSteelVisualPhase(mission.CurrentTime - state.StartTime);
                if (state.Data == null)
                {
                    component.TryFindEffectData(IsOathAndSteelVisualEffect, out state.Data);

                    if (state.Data == null)
                    {
                        if (phase == 6) _done.Add(agent);
                        continue;
                    }
                }

                if (phase == state.Phase) continue;

                var data = state.Data;
                if (!component.ValidateAttachedVisuals(data))
                {
                    component.RestoreAttachedParticles(data, 1f, forceEnable: true);
                    _done.Add(agent);
                    continue;
                }

                bool impact = phase == 1 || phase == 3 || phase == 5;
                bool enabled = impact || phase == 6;
                foreach (var particle in data.Particles)
                {
                    particle.SetRuntimeTimeMultiplier(impact ? 3f : 1f);
                    particle.SetRuntimeEmissionRateMultiplier(enabled ? 1f : 0f);
                    particle.SetEnable(enabled);
                    if (impact) particle.Restart();
                }

                state.Phase = phase;
                if (phase == 6) _done.Add(agent);
            }

            foreach (var agent in _done) _oathAndSteel.Remove(agent);
            _done.Clear();
        }

        private void TickHearthAndHome(Mission mission)
        {
            if (_hearthAndHome.Count == 0) return;

            _done.Clear();
            foreach (var pair in _hearthAndHome)
            {
                var agent = pair.Key;
                var state = pair.Value;
                var component = agent?.GetComponent<StatusEffectComponent>();
                if (state.StartTime < 0f || component == null || component.IsDisabled ||
                    mission != state.Mission || mission.Scene == null ||
                    !agent.IsActive() || agent.IsFadingOut() || !agent.HasUsableVisuals())
                {
                    if (mission == state.Mission && mission.Scene != null)
                        component?.RestoreAttachedParticles(state.Data, 0.35f, forceEnable: false);
                    _done.Add(agent);
                    continue;
                }

                var phase = GetHearthAndHomeVisualEnvelope(mission.CurrentTime - state.StartTime, out var emission);
                if (phase >= 0 && phase == state.Phase && Math.Abs(emission - state.Emission) < 0.05f) continue;

                if (state.Data == null)
                {
                    if (phase != 0)
                    {
                        _done.Add(agent);
                        continue;
                    }
                    component.TryFindEffectData(IsHearthAndHomeVisualEffect, out state.Data);
                    if (state.Data == null) continue;
                }

                var data = state.Data;
                if (!component.ValidateAttachedVisuals(data))
                {
                    component.RestoreAttachedParticles(data, 0.35f, forceEnable: false);
                    _done.Add(agent);
                    continue;
                }

                foreach (var particle in data.Particles)
                {
                    particle.SetRuntimeEmissionRateMultiplier(emission);
                    if (phase != state.Phase)
                    {
                        particle.SetRuntimeTimeMultiplier(phase == 1 ? 3f : 1f);
                        if (phase == 1) particle.Restart();
                    }
                }

                state.Phase = phase;
                state.Emission = emission;
                if (phase == 2 || phase == -1) _done.Add(agent);
            }

            foreach (var agent in _done) _hearthAndHome.Remove(agent);
            _done.Clear();
        }

        private void TickSpellbreaking(Mission mission)
        {
            if (_spellbreaking.Count == 0) return;

            _done.Clear();
            foreach (var pair in _spellbreaking)
            {
                var agent = pair.Key;
                var state = pair.Value;
                var component = agent?.GetComponent<StatusEffectComponent>();
                var elapsed = state.StartTime < 0f ? -1f : mission.CurrentTime - state.StartTime;
                if (state.StartTime < 0f || component == null || component.IsDisabled ||
                    mission != state.Mission || mission.Scene == null ||
                    !agent.IsActive() || agent.IsFadingOut() ||
                    !GetSpellbreakingVisualEnvelope(elapsed, out var drain, out var glow, out var flash, out var burst))
                {
                    ClearSpellbreakingState(state, allowNativeCleanup: true);
                    _done.Add(agent);
                    continue;
                }

                var prefab = state.ShowParticles ? SpellbreakingParticlePrefab(state.Role) : null;
                if (prefab == null)
                {
                    if (state.PrefabAttempted) ClearSpellbreakingDrain(state);
                    continue;
                }

                var position = agent.Position;
                var eye = agent.GetEyeGlobalPosition();
                if (!IsFinite(position.x) || !IsFinite(position.y) || !IsFinite(position.z) || !IsFinite(eye.z))
                {
                    ClearSpellbreakingState(state, allowNativeCleanup: true);
                    _done.Add(agent);
                    continue;
                }

                if (state.PrefabAttempted && prefab != state.Prefab) ClearSpellbreakingDrain(state);

                if (!state.PrefabAttempted)
                {
                    state.PrefabAttempted = true;
                    state.Prefab = prefab;
                    if (GameEntity.PrefabExists(prefab))
                    {
                        state.VisualEntity = GameEntity.InstantiateWithRestOffset(mission.Scene, prefab, false,
                            new MatrixFrame(Mat3.Identity, position), 0f, callScriptCallbacks: false);
                    }
                    if (state.VisualEntity != null)
                    {
                        state.Particles = state.VisualEntity.GetComponentAtIndex(0, GameEntity.ComponentType.ParticleSystemInstanced) as ParticleSystem;
                        state.Rune = state.VisualEntity.GetChildren().FirstOrDefault(x => x.Name == "spellbreaking_gold_flash");
                        state.Rune?.SetFactorColor(0xFFB78D50);
                        state.Particles?.SetRuntimeTimeMultiplier(2f);
                    }
                    else TORCommon.Log("Spellbreaking visual prefab missing: " + prefab, NLog.LogLevel.Warn);
                }

                var restart = state.RestartPending;
                state.RestartPending = false;

                if (state.VisualEntity == null) continue;
                state.VisualEntity.SetGlobalFrame(new MatrixFrame(Mat3.Identity, position));
                state.Rune?.SetAlpha(MathF.Max(0.45f * flash, 0.6f * burst));
                if (state.Particles != null)
                {
                    var topHeight = MathF.Clamp(eye.z - position.z + 0.2f, 0.8f, 4f);
                    MatrixFrame band;
                    float emission;
                    if (burst > 0f)
                    {
                        band = new MatrixFrame(Mat3.Identity, new Vec3(0f, 0f, topHeight * 0.5f));
                        band.Scale(new Vec3(1f, 1f, 0.6f));
                        emission = 2.5f * burst;
                    }
                    else
                    {
                        band = new MatrixFrame(Mat3.Identity, new Vec3(0f, 0f, 0.08f + topHeight * (1f - drain)));
                        band.Scale(new Vec3(1f, 1f, 0.12f));
                        emission = SpellbreakingFallEmission(elapsed, glow);
                    }
                    state.Particles.SetLocalFrame(in band);
                    state.Particles.SetRuntimeEmissionRateMultiplier(emission);
                    if (restart) state.Particles.Restart();
                }
            }

            foreach (var agent in _done) _spellbreaking.Remove(agent);
            _done.Clear();
        }

        private static void ClearSpellbreakingState(SpellbreakingState state, bool allowNativeCleanup)
        {
            if (allowNativeCleanup && Mission.Current == state.Mission && Mission.Current?.Scene != null && state.PrefabAttempted)
            {
                ClearSpellbreakingDrain(state);
            }

            state.StartTime = -1f;
            state.Mission = null;
            state.VisualEntity = null;
            state.Rune = null;
            state.Particles = null;
            state.RestartPending = false;
            state.ShowParticles = false;
            state.Role = SpellbreakingRole.Swept;
            state.PrefabAttempted = false;
            state.Prefab = null;
        }

        private static void ClearSpellbreakingDrain(SpellbreakingState state)
        {
            if (state.VisualEntity != null)
            {
                state.Particles?.SetRuntimeEmissionRateMultiplier(0f);
                state.Particles?.SetEnable(false);
                state.VisualEntity.RemoveAllParticleSystems();
                state.VisualEntity.Remove(0);
            }
            state.VisualEntity = null;
            state.Rune = null;
            state.Particles = null;
            state.PrefabAttempted = false;
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
