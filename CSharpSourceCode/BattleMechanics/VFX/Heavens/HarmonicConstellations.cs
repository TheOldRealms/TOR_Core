using System;
using System.Collections.Generic;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TOR_Core.AbilitySystem;
using TOR_Core.BattleMechanics.StatusEffect;
using AppliedStatus = TOR_Core.BattleMechanics.StatusEffect.StatusEffect;
using TOR_Core.BattleMechanics.TriggeredEffect.Scripts;
using TOR_Core.Extensions;
using TOR_Core.Utilities;

namespace TOR_Core.BattleMechanics.VFX.Heavens
{
    internal sealed class HarmonicConstellations : MissionLogic
    {
        internal const string TriggerId = "tor_harmonic_convergence";
        internal const string StatusId = "physical_resistance_50";
        private const float FadeSeconds = .55f;

        private Material _material;
        private AbilityManagerMissionLogic _abilities;
        private readonly Dictionary<Agent, Wearer> _active = new Dictionary<Agent, Wearer>();
        private readonly List<Application> _pending = new List<Application>();
        private readonly List<Agent> _ended = new List<Agent>();

        private sealed class Application
        {
            internal int Cast;
            internal float Start;
            internal int Candidates, Worn;
            internal List<Agent> Agents = new List<Agent>();
        }

        private sealed class Wearer
        {
            internal HarmonicWearer Stars;
            internal StatusEffectComponent StatusComponent;
            internal AppliedStatus Effect;
            internal int Cast;
            internal float FirstSeen, BeatStart, LastDuration, ChangedAt;
        }

        public override void AfterStart()
        {
            base.AfterStart();
            _abilities = Mission.GetMissionBehavior<AbilityManagerMissionLogic>();
            if (_abilities == null) return;
            if (GameEntity.PrefabExists(HarmonicWearer.Prefab))
                _material = Material.GetFromResource(TORConstellation.MaterialName);
            else
                TORCommon.Log("Harmonic constellation prefab is missing: " + HarmonicWearer.Prefab, NLog.LogLevel.Error);
        }

        internal void Arm(Agent caster, IEnumerable<Agent> targets, int castId)
        {
            if (castId < 0 || _abilities == null || _material == null || !_material.IsValid || targets == null)
            {
                TORCommon.Log("Harmonic constellation skipped: cast ID, material, or targets unavailable.", NLog.LogLevel.Warn);
                return;
            }

            var application = new Application { Cast = castId, Start = Mission.CurrentTime };
            var seen = new HashSet<int>();
            foreach (var target in targets)
                if (target != null && target.IsHuman && seen.Add(target.Index)) application.Agents.Add(target);
            application.Candidates = application.Agents.Count;
            if (application.Candidates > 0) _pending.Add(application);
        }

        private static bool Alive(Agent agent) =>
            agent.IsActive() && !agent.IsFadingOut() && agent.Health > 0f && agent.HasUsableVisuals();

        private bool Attach(Agent agent, Application application, float now)
        {
            if (!Alive(agent)) return true;
            var component = agent.GetComponent<StatusEffectComponent>();
            if (component == null || !component.TryGetStatusEffect(StatusId, application.Cast, out var effect))
                return !_abilities.HasQueuedTriggeredStatusEffects(application.Cast);

            if (_active.TryGetValue(agent, out var wearer) && !ReferenceEquals(effect, wearer.Effect))
            {
                if (wearer.StatusComponent.ContainsStatusEffect(wearer.Effect))
                    wearer.StatusComponent.SetStatusEffectParticleEmission(wearer.Effect, true);
                wearer.Stars.Release();
                _active.Remove(agent);
                wearer = null;
            }

            if (wearer == null)
            {
                var stars = HarmonicWearer.Create(agent, _material);
                if (stars == null) return true;
                wearer = new Wearer
                {
                    Stars = stars,
                    StatusComponent = component,
                    Effect = effect,
                    FirstSeen = now
                };
                _active.Add(agent, wearer);
            }

            component.SetStatusEffectParticleEmission(effect, false);
            wearer.Cast = application.Cast;
            wearer.BeatStart = application.Start;
            wearer.LastDuration = effect.CurrentDuration;
            wearer.ChangedAt = now;
            application.Worn++;
            return true;
        }

        public override void OnMissionTick(float dt)
        {
            if (Mission.MissionEnded || Mission.IsMissionEnding || Mission.MissionIsEnding) return;
            float now = Mission.CurrentTime;
            for (int i = _pending.Count - 1; i >= 0; i--)
            {
                var pending = _pending[i];
                for (int j = pending.Agents.Count - 1; j >= 0; j--)
                    if (Attach(pending.Agents[j], pending, now)) pending.Agents.RemoveAt(j);
                if (pending.Agents.Count == 0)
                {
                    TORCommon.Log($"Harmonic constellation cast {pending.Cast}: attached to {pending.Worn}/{pending.Candidates} candidates.", NLog.LogLevel.Info);
                    _pending.RemoveAt(i);
                }
            }

            foreach (var pair in _active)
            {
                var agent = pair.Key;
                var wearer = pair.Value;
                bool alive = Alive(agent);
                bool stillApplied = wearer.StatusComponent.ContainsStatusEffect(wearer.Effect);
                if (!alive || !stillApplied || wearer.Effect.CastId != wearer.Cast)
                {
                    if (alive && stillApplied)
                        wearer.StatusComponent.SetStatusEffectParticleEmission(wearer.Effect, true);
                    wearer.Stars.Release();
                    _ended.Add(agent);
                    continue;
                }

                if (wearer.LastDuration != wearer.Effect.CurrentDuration)
                {
                    wearer.LastDuration = wearer.Effect.CurrentDuration;
                    wearer.ChangedAt = now;
                }
                float left = Math.Max(0f, wearer.LastDuration - (now - wearer.ChangedAt));
                float phase = ConstellationPulse.Phase(now - wearer.BeatStart, wearer.Stars.Period);
                float brightness = ConstellationPulse.Brightness(phase, left);
                wearer.Stars.Draw(now - wearer.FirstSeen, brightness, Math.Min(1f, left / FadeSeconds), phase);
            }
            foreach (var agent in _ended) _active.Remove(agent);
            _ended.Clear();
        }

        public override void OnAgentRemoved(Agent agent, Agent by, AgentState state, KillingBlow blow)
        {
            if (_active.TryGetValue(agent, out var wearer))
            {
                wearer.Stars.Release();
                _active.Remove(agent);
            }
            foreach (var pending in _pending) pending.Agents.Remove(agent);
            base.OnAgentRemoved(agent, by, state, blow);
        }

        private void Clear()
        {
            foreach (var wearer in _active.Values)
            {
                if (wearer.StatusComponent.ContainsStatusEffect(wearer.Effect))
                    wearer.StatusComponent.SetStatusEffectParticleEmission(wearer.Effect, true);
                wearer.Stars.Release();
            }
            _active.Clear();
            _pending.Clear();
            _ended.Clear();
            _material = null;
        }

        protected override void OnEndMission() { Clear(); base.OnEndMission(); }
        public override void OnRemoveBehavior() { Clear(); base.OnRemoveBehavior(); }
    }

    internal sealed class HarmonicWearer
    {
        internal const string Prefab = "tor_harmonic_constellation";
        private readonly Agent _agent;
        private readonly GameEntity _root;
        private readonly TORConstellation _component;
        private readonly sbyte _thorax;
        private readonly MatrixFrame _offset;
        internal float Period => _component.Period;

        private HarmonicWearer(Agent agent, GameEntity root, TORConstellation component, sbyte thorax, MatrixFrame offset)
        {
            _agent = agent;
            _root = root;
            _component = component;
            _thorax = thorax;
            _offset = offset;
        }

        internal static HarmonicWearer Create(Agent agent, Material material)
        {
            var mission = Mission.Current;
            var visuals = agent.AgentVisuals;
            var skeleton = visuals?.GetSkeleton();
            if (mission?.Scene == null || skeleton == null || !skeleton.IsValid || agent.Monster == null) return null;
            var thorax = agent.Monster.ThoraxLookDirectionBoneIndex;
            var neck = agent.Monster.NeckRootBoneIndex;
            int count = skeleton.GetBoneCount();
            if (thorax < 0 || neck < 0 || thorax >= count || neck >= count) return null;
            var chestRest = skeleton.GetBoneEntitialRestFrame(thorax, false);
            var worn = MatrixFrame.Identity;
            worn.origin = skeleton.GetBoneEntitialRestFrame(neck, false).origin;
            sbyte ankle = agent.Monster.RightFootIkEndEffectorBoneIndex, toe = agent.Monster.RightFootIkTipBoneIndex;
            if (ankle >= 0 && toe >= 0 && ankle < count && toe < count &&
                skeleton.GetBoneEntitialRestFrame(toe, false).origin.y < skeleton.GetBoneEntitialRestFrame(ankle, false).origin.y)
                worn.rotation.RotateAboutUp((float)Math.PI);
            var offset = chestRest.TransformToLocal(worn);
            var root = GameEntity.Instantiate(mission.Scene, Prefab, visuals.GetGlobalFrame(), true);
            if (root == null) return null;
            try
            {
                var component = root.GetFirstScriptOfType<TORConstellation>();
                if (component != null && component.BindToSpell(material))
                    return new HarmonicWearer(agent, root, component, thorax, offset);
                root.Remove(0);
                return null;
            }
            catch
            {
                root.Remove(0);
                throw;
            }
        }

        internal void Draw(float age, float brightness, float opacity, float phase)
        {
            var visuals = _agent.AgentVisuals;
            var local = visuals.GetBoneEntitialFrame(_thorax, false).TransformToParent(_offset);
            local.origin += local.rotation.u * (.0035f * (float)Math.Sin(age * 2.4f + _agent.Index));
            _root.SetGlobalFrame(visuals.GetGlobalFrame().TransformToParent(local));
            _component.Draw(age, brightness, opacity, phase);
        }

        internal void Release()
        {
            if (_root.WeakEntity.IsValid) _root.Remove(0);
        }
    }
}

namespace TOR_Core.BattleMechanics.TriggeredEffect.Scripts
{
    using TOR_Core.BattleMechanics.VFX.Heavens;

    public sealed class HarmonicApplication : ICastIdTriggeredScript
    {
        public void OnTrigger(Vec3 position, Agent caster, IEnumerable<Agent> targets, float duration) =>
            OnTrigger(position, caster, targets, duration, -1);

        public void OnTrigger(Vec3 position, Agent caster, IEnumerable<Agent> targets, float duration, int castId)
        {
            Mission.Current?.GetMissionBehavior<HarmonicConstellations>()?.Arm(caster, targets, castId);
        }
    }
}
