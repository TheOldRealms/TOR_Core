using System;
using System.Collections.Generic;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TOR_Core.AbilitySystem;
using TOR_Core.BattleMechanics.StatusEffect;
using TOR_Core.Utilities;
using AppliedStatus = TOR_Core.BattleMechanics.StatusEffect.StatusEffect;

namespace TOR_Core.BattleMechanics.VFX.Ulric
{
    internal enum UlricWornRole
    {
        FrostCrust,     // Hailstorm and Snow King's Decree slow (ice_storm_mvs)
        DecreeFlames,   // Snow King's Decree burn (ice_storm_dot of a Decree cast)
        WolfHeart,      // Heart of the Wolf (heart_of_the_wolf_dmg)
        GiftCloak       // Ulric's Gift (ulrics_gift_ats)
    }

    /// <summary>
    /// Mission owner of the Warrior Priest of Ulric visuals that outlive an ability entity: per-soldier visuals bound to a status
    /// instance, and the Hailstorm vortex. Cosmetic only; the triggered effects keep every gameplay rule.
    /// One visual per (soldier, role): a recast that refreshes the same status rebinds it instead of adding a second one, and
    /// each caster's storm is its own entity, so overlapping casts neither duplicate nor stop each other.
    /// </summary>
    internal sealed class UlricPrayerVisuals : MissionLogic
    {
        internal const string HailstormPrefab = "tor_ulric_hailstorm";
        internal const string CloakPrefab = "tor_ulric_gift_cloak";
        internal const string FrostStatus = "ice_storm_mvs";
        internal const string DecreeBurnStatus = "ice_storm_dot";
        internal const string HeartStatus = "heart_of_the_wolf_dmg";
        internal const string GiftStatus = "ulrics_gift_ats";

        private static readonly sbyte[] FrostGlintBones =
        {
            (sbyte)HumanBone.CalfL, (sbyte)HumanBone.CalfR, (sbyte)HumanBone.FootL, (sbyte)HumanBone.FootR,
            (sbyte)HumanBone.UpperarmL, (sbyte)HumanBone.UpperarmR
        };
        private static readonly sbyte[] FrostMistBones = { (sbyte)HumanBone.FootL, (sbyte)HumanBone.FootR };
        private static readonly sbyte[] DecreeFlameBones = { (sbyte)HumanBone.CalfL };

        private readonly Dictionary<(Agent, UlricWornRole), Wearer> _worn = new Dictionary<(Agent, UlricWornRole), Wearer>();
        private readonly List<Pending> _pending = new List<Pending>();
        private readonly List<Storm> _storms = new List<Storm>();
        private readonly List<(Agent, UlricWornRole)> _done = new List<(Agent, UlricWornRole)>();
        private AbilityManagerMissionLogic _abilities;

        private sealed class Pending
        {
            internal Agent Agent;
            internal UlricWornRole Role;
            internal string StatusId;
            internal int Cast;
            internal float AttachAt, CastTime;
            internal bool IsCaster;
            internal Func<UlricWorn> Create;
        }

        private sealed class Wearer
        {
            internal UlricWorn Visual;
            internal StatusEffectComponent Status;
            internal AppliedStatus Effect;
            internal float LastDuration, ChangedAt, EndedAt = -1f;
            internal float NextFrostHit;
            internal Vec3? HitPosition;
        }

        private sealed class Storm
        {
            internal GameEntity Root;
            internal readonly List<ParticleSystem> Particles = new List<ParticleSystem>();
            internal TORUlricStormMotion Motion;
            internal float Start, End, Build, Fade, Tail, Emission;
        }

        public override void AfterStart()
        {
            base.AfterStart();
            _abilities = Mission.GetMissionBehavior<AbilityManagerMissionLogic>();
            UlricFx.ClearCache();
        }

        // ---------------- arming (called by triggered-effect scripts and the Decree prefab) ----------------

        internal void Arm(Agent agent, UlricWornRole role, string statusId, int castId, float attachAt, bool isCaster, Func<UlricWorn> create)
        {
            if (agent == null || castId < 0 || create == null) return;
            _pending.Add(new Pending
            {
                Agent = agent, Role = role, StatusId = statusId, Cast = castId, AttachAt = attachAt,
                CastTime = Mission.CurrentTime, IsCaster = isCaster, Create = create
            });
        }

        internal static UlricWorn CreateFrost() => new UlricWornGroup(
            new UlricBoneParticles("tor_ulric_frost_glints", 1.0f, FrostGlintBones),
            new UlricBoneParticles("tor_ulric_frost_mist", 1.4f, FrostMistBones));

        internal static UlricWorn CreateDecreeFlames() => new UlricBoneParticles("tor_ulric_decree_linger", 0.5f, DecreeFlameBones);

        internal void OnHailstorm(Vec3 position, IEnumerable<Agent> targets, float duration, int castId)
        {
            SpawnHailstorm(position, duration);
            float now = Mission.CurrentTime;
            if (targets == null) return;
            foreach (var target in targets)
                Arm(target, UlricWornRole.FrostCrust, FrostStatus, castId, now, false, CreateFrost);
        }

        internal static float HeartArrivalDelay(float distance) => Math.Min(1.65f, distance / 6.5f);

        internal void OnHeartOfTheWolf(Vec3 position, Agent caster, IEnumerable<Agent> targets, int castId)
        {
            float now = Mission.CurrentTime;
            UlricFx.Burst("tor_ulric_heart_wave", new MatrixFrame(Mat3.Identity, UlricFx.OnGround(position, 0.08f)));
            bool casterArmed = false;
            var ordered = new List<(Agent agent, float dist)>();
            if (targets != null)
            {
                foreach (var target in targets)
                {
                    if (target == null) continue;
                    casterArmed |= target == caster;
                    ordered.Add((target, (target.Position - position).Length));
                }
            }
            ordered.Sort((a, b) => a.dist.CompareTo(b.dist));
            for (int i = 0; i < ordered.Count; i++)
            {
                var item = ordered[i];
                bool isCaster = item.agent == caster;
                Arm(item.agent, UlricWornRole.WolfHeart, HeartStatus, castId, now + HeartArrivalDelay(item.dist), isCaster, () => new TORUlricWolfFrostfire());
            }
            // Arcane Link can add the priest after the target list was taken; the arm gives up if he never receives the status.
            if (!casterArmed && caster != null)
                Arm(caster, UlricWornRole.WolfHeart, HeartStatus, castId, now, true, () => new TORUlricWolfFrostfire());
        }

        internal void OnUlricsGift(Agent caster, int castId)
        {
            // The frost builds while the axe rises overhead (act_tor_cast_minor_01: hand at its highest at 0.93 s).
            Arm(caster, UlricWornRole.GiftCloak, GiftStatus, castId, Mission.CurrentTime, true, () => new UlricFollowedPrefab(
                CloakPrefab, UlricVfxSettings.Current.GiftFadeOutSeconds, UlricVfxSettings.Current.GiftFadeInSeconds,
                agent => agent.Monster == null
                    ? UlricBoneAnchor.Invalid
                    // Carried by the thorax, measured from just behind the neck root: the pelt rides with the upper back.
                    : UlricBoneAnchor.Create(agent, agent.Monster.ThoraxLookDirectionBoneIndex, agent.Monster.NeckRootBoneIndex, new Vec3(0f, -0.07f, -0.02f))));
        }

        // ---------------- Hailstorm vortex ----------------

        private void SpawnHailstorm(Vec3 position, float duration)
        {
            var scene = Mission.Scene;
            if (scene == null) return;
            if (!GameEntity.PrefabExists(HailstormPrefab))
            {
                TORCommon.Log("Ulric VFX: missing prefab " + HailstormPrefab, NLog.LogLevel.Warn);
                return;
            }
            var frame = new MatrixFrame(Mat3.Identity, UlricFx.OnGround(position));
            var root = GameEntity.Instantiate(scene, HailstormPrefab, frame, true);
            if (root == null) return;
            var settings = root.GetFirstScriptOfType<UlricStormSettings>();
            float now = Mission.CurrentTime;
            var storm = new Storm
            {
                Root = root,
                Start = now,
                End = now + Math.Max(3f, duration),
                Build = settings?.BuildSeconds ?? 0.5f,
                Fade = settings?.FadeSeconds ?? 2.5f,
                Tail = settings?.TailSeconds ?? 1.5f
            };
            storm.Motion = root.GetFirstScriptOfType<TORUlricStormMotion>();
            storm.Motion?.SetEnvelope(0f);
            UlricFx.CollectParticles(root.WeakEntity, storm.Particles);
            UlricFx.SetEmission(storm.Particles, 0f);
            _storms.Add(storm);
        }

        private void TickStorms(float now)
        {
            for (int i = _storms.Count - 1; i >= 0; i--)
            {
                var storm = _storms[i];
                if (storm.Root == null || !storm.Root.WeakEntity.IsValid)
                {
                    _storms.RemoveAt(i);
                    continue;
                }
                if (now >= storm.End + storm.Tail)
                {
                    storm.Root.Remove(0);
                    _storms.RemoveAt(i);
                    continue;
                }
                // Build up, hold, then dissipate smoothly before the slow ends (taste rule R8: wind up and down like nature).
                float rise = UlricFx.Smooth((now - storm.Start) / Math.Max(0.05f, storm.Build));
                float fall = UlricFx.Smooth((storm.End - now) / Math.Max(0.05f, storm.Fade));
                float emission = Math.Min(rise, fall);
                if (emission == storm.Emission) continue;
                storm.Emission = emission;
                storm.Motion?.SetEnvelope(emission);
                UlricFx.SetEmission(storm.Particles, emission);
            }
        }

        // ---------------- per-soldier visuals ----------------

        // True when the pending arm is finished: attached, rebound, or given up.
        private bool TryAttach(Pending pending, float now)
        {
            if (now < pending.AttachAt) return false;
            if (!UlricFx.Alive(pending.Agent)) return true;
            var component = pending.Agent.GetComponent<StatusEffectComponent>();
            if (component == null) return true;
            if (!component.TryGetStatusEffect(pending.StatusId, pending.Cast, out var effect))
                return _abilities == null || !_abilities.HasQueuedTriggeredStatusEffects(pending.Cast);

            var key = (pending.Agent, pending.Role);
            if (_worn.TryGetValue(key, out var wearer))
            {
                // TOR re-applies a status by refreshing the same instance, so this is a refresh: keep the visual, no duplicate.
                wearer.Status = component;
                wearer.Effect = effect;
                wearer.EndedAt = -1f;
                wearer.LastDuration = effect.CurrentDuration;
                wearer.ChangedAt = now;
                wearer.Visual.SetEmission(1f);
                wearer.Visual.Rebind(pending.Cast, pending.Role == UlricWornRole.WolfHeart ? now : pending.CastTime, pending.IsCaster);
                return true;
            }

            var visual = pending.Create();
            if (!visual.Attach(pending.Agent))
            {
                visual.Release(pending.Agent);
                return true;
            }
            visual.Rebind(pending.Cast, pending.Role == UlricWornRole.WolfHeart ? now : pending.CastTime, pending.IsCaster);
            _worn[key] = new Wearer { Visual = visual, Status = component, Effect = effect, LastDuration = effect.CurrentDuration, ChangedAt = now };
            return true;
        }

        public override void OnScoreHit(Agent affectedAgent, Agent affectorAgent, WeaponComponentData attackerWeapon,
            bool isBlocked, bool isSiegeEngineHit, in Blow blow, in AttackCollisionData collisionData,
            float damagedHp, float hitDistance, float shotDifficulty)
        {
            if (affectorAgent == null || affectedAgent == null || attackerWeapon == null ||
                !_worn.TryGetValue((affectorAgent, UlricWornRole.WolfHeart), out var wearer)) return;

            float now = Mission.CurrentTime;
            if (wearer.EndedAt >= 0f || now < wearer.NextFrostHit || isSiegeEngineHit ||
                (!isBlocked && damagedHp <= 0f) || !collisionData.IsColliderAgent || !affectedAgent.IsEnemyOf(affectorAgent) ||
                TORSpellBlowHelper.IsSpellBlow(blow)) return;

            wearer.HitPosition = collisionData.CollisionGlobalPosition;
            wearer.NextFrostHit = now + 0.28f;
        }
        public override void OnMissionTick(float dt)
        {
            if (Mission.MissionEnded || Mission.IsMissionEnding || Mission.MissionIsEnding) return;
            float now = Mission.CurrentTime;

            for (int i = _pending.Count - 1; i >= 0; i--)
                if (TryAttach(_pending[i], now)) _pending.RemoveAt(i);

            int frostBurstsLeft = 8;
            foreach (var pair in _worn)
            {
                var agent = pair.Key.Item1;
                var wearer = pair.Value;
                if (!UlricFx.Alive(agent))
                {
                    wearer.Visual.Release(agent);
                    _done.Add(pair.Key);
                    continue;
                }
                if (wearer.EndedAt < 0f && !wearer.Status.ContainsStatusEffect(wearer.Effect))
                {
                    wearer.EndedAt = now;
                    wearer.Visual.SetEmission(0f);   // fade with the status: live particles finish their life
                }
                if (wearer.EndedAt >= 0f && now - wearer.EndedAt >= wearer.Visual.Tail)
                {
                    wearer.Visual.Release(agent);
                    _done.Add(pair.Key);
                    continue;
                }
                if (wearer.EndedAt < 0f && wearer.LastDuration != wearer.Effect.CurrentDuration)
                {
                    wearer.LastDuration = wearer.Effect.CurrentDuration;
                    wearer.ChangedAt = now;
                }
                float left = wearer.EndedAt >= 0f ? 0f : Math.Max(0f, wearer.LastDuration - (now - wearer.ChangedAt));
                if (wearer.HitPosition.HasValue)
                {
                    if (wearer.EndedAt < 0f && left > 0f && frostBurstsLeft > 0)
                    {
                        UlricFx.Burst("tor_ulric_heart_hit", new MatrixFrame(Mat3.Identity, wearer.HitPosition.Value));
                        frostBurstsLeft--;
                    }
                    wearer.HitPosition = null;
                }
                wearer.Visual.Tick(agent, now, left);
            }
            foreach (var key in _done) _worn.Remove(key);
            _done.Clear();

            TickStorms(now);
        }

        public override void OnAgentRemoved(Agent affectedAgent, Agent affectorAgent, AgentState agentState, KillingBlow blow)
        {
            foreach (var pair in _worn)
            {
                if (pair.Key.Item1 != affectedAgent) continue;
                pair.Value.Visual.Release(affectedAgent);
                _done.Add(pair.Key);
            }
            foreach (var key in _done) _worn.Remove(key);
            _done.Clear();
            _pending.RemoveAll(p => p.Agent == affectedAgent);
            base.OnAgentRemoved(affectedAgent, affectorAgent, agentState, blow);
        }

        private void Clear()
        {
            foreach (var pair in _worn) pair.Value.Visual.Release(pair.Key.Item1);
            _worn.Clear();
            _pending.Clear();
            _done.Clear();
            foreach (var storm in _storms)
                if (storm.Root != null && storm.Root.WeakEntity.IsValid) storm.Root.Remove(0);
            _storms.Clear();
            UlricFx.ClearCache();
        }

        protected override void OnEndMission() { Clear(); base.OnEndMission(); }
        public override void OnRemoveBehavior() { Clear(); base.OnRemoveBehavior(); }
    }

    /// <summary>Several worn visuals sharing one status binding (frost = glints + boot mist).</summary>
    internal sealed class UlricWornGroup : UlricWorn
    {
        private readonly UlricWorn[] _parts;
        internal UlricWornGroup(params UlricWorn[] parts) { _parts = parts; }

        internal override bool Attach(Agent agent)
        {
            bool any = false;
            foreach (var part in _parts) any |= part.Attach(agent);
            return any;
        }

        internal override void Tick(Agent agent, float now, float timeLeft) { foreach (var part in _parts) part.Tick(agent, now, timeLeft); }
        internal override void SetEmission(float multiplier) { foreach (var part in _parts) part.SetEmission(multiplier); }
        internal override void Release(Agent agent) { foreach (var part in _parts) part.Release(agent); }
        internal override void Rebind(int castId, float castTime, bool isCaster) { foreach (var part in _parts) part.Rebind(castId, castTime, isCaster); }

        internal override float Tail
        {
            get
            {
                float tail = 0f;
                foreach (var part in _parts) tail = Math.Max(tail, part.Tail);
                return tail;
            }
        }
    }

    /// <summary>Editor-tunable timing on the Hailstorm prefab root. It does not tick; <see cref="UlricPrayerVisuals"/> reads it.</summary>
    public sealed class UlricStormSettings : ScriptComponentBehavior
    {
        public float BuildSeconds = 0.5f;
        public float FadeSeconds = 2.5f;
        public float TailSeconds = 1.5f;

        public override TickRequirement GetTickRequirement() => TickRequirement.None;
    }
}

namespace TOR_Core.BattleMechanics.TriggeredEffect.Scripts
{
    using TOR_Core.BattleMechanics.VFX.Ulric;

    /// <summary>ice_storm: one vortex at the target for the slow's duration, frost on each slowed soldier.</summary>
    public sealed class UlricHailstormApplication : ICastIdTriggeredScript
    {
        public void OnTrigger(Vec3 position, Agent caster, IEnumerable<Agent> targets, float duration) =>
            OnTrigger(position, caster, targets, duration, -1);

        public void OnTrigger(Vec3 position, Agent caster, IEnumerable<Agent> targets, float duration, int castId) =>
            Mission.Current?.GetMissionBehavior<UlricPrayerVisuals>()?.OnHailstorm(position, targets, duration, castId);
    }

    /// <summary>heart_of_the_wolf: the Ulric emblem over each blessed soldier's heart, the priest's mark beating first.</summary>
    public sealed class UlricHeartOfTheWolfApplication : ICastIdTriggeredScript
    {
        public void OnTrigger(Vec3 position, Agent caster, IEnumerable<Agent> targets, float duration) =>
            OnTrigger(position, caster, targets, duration, -1);

        public void OnTrigger(Vec3 position, Agent caster, IEnumerable<Agent> targets, float duration, int castId) =>
            Mission.Current?.GetMissionBehavior<UlricPrayerVisuals>()?.OnHeartOfTheWolf(position, caster, targets, castId);
    }

    /// <summary>ulrics_gift: a cloak of frost on the priest.</summary>
    public sealed class UlricGiftApplication : ICastIdTriggeredScript
    {
        public void OnTrigger(Vec3 position, Agent caster, IEnumerable<Agent> targets, float duration) =>
            OnTrigger(position, caster, targets, duration, -1);

        public void OnTrigger(Vec3 position, Agent caster, IEnumerable<Agent> targets, float duration, int castId) =>
            Mission.Current?.GetMissionBehavior<UlricPrayerVisuals>()?.OnUlricsGift(caster, castId);
    }
}
