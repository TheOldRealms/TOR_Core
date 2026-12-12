using System;
using System.Collections.Generic;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TOR_Core.Extensions;
using TOR_Core.Utilities;

namespace TOR_Core.BattleMechanics.VFX.Ulric
{
    /// <summary>Small helpers shared by the Warrior Priest of Ulric visuals. Visual only: nothing here touches damage or targeting.</summary>
    internal static class UlricFx
    {
        private static readonly Dictionary<string, int> RuntimeIds = new Dictionary<string, int>();

        private static Material _stormVeil;
        private static Material _decreePlume;

        internal static void ClearCache()
        {
            RuntimeIds.Clear();
            _stormVeil = null;
            _decreePlume = null;
        }

        // Only the shader flag is shared. Tint and scroll stay on each owned mesh.
        internal static Material ShellMaterial(bool decree)
        {
            ref Material cached = ref (decree ? ref _decreePlume : ref _stormVeil);
            if (cached != null && cached.IsValid) return cached;

            var source = decree ? Material.GetFromResource("tor_ulric_decree_plume_mat") : null;
            source ??= Material.GetFromResource("tor_ulric_storm_veil_mat") ?? Material.GetFromResource("tor_hysh_column_mat");
            if (source == null || !source.IsValid) return null;
            var copy = source.CreateCopy();
            if (copy == null || !copy.IsValid) return null;
            copy.AddMaterialShaderFlag("use_atlas_shading", false);
            cached = copy;
            return copy;
        }

        internal static Mesh CopyShellMesh(string name, Material material)
        {
            var resource = Mesh.GetFromResource(name);
            if (resource == null || !resource.IsValid)
            {
                TORCommon.Log("Ulric VFX: missing Armory mesh " + name, NLog.LogLevel.Warn);
                return null;
            }

            var mesh = resource.CreateCopy();
            if (mesh == null || !mesh.IsValid)
            {
                TORCommon.Log("Ulric VFX: could not copy Armory mesh " + name, NLog.LogLevel.Warn);
                return null;
            }
            mesh.SetMaterial(material);
            mesh.CullingMode = MBMeshCullingMode.None;
            mesh.SetVectorArgument(1f, 1f, 0f, 0f);
            return mesh;
        }

        /// <summary>Engine-owned one-shot particle (Scene.CreateBurstParticle): nothing to clean up. Use finite (emit_at_once) particles.</summary>
        internal static void Burst(string particle, MatrixFrame frame)
        {
            var scene = Mission.Current?.Scene;
            if (scene == null || string.IsNullOrEmpty(particle)) return;
            if (!RuntimeIds.TryGetValue(particle, out int id))
            {
                id = ParticleSystemManager.GetRuntimeIdByName(particle);
                RuntimeIds[particle] = id;
                if (id < 0) TORCommon.Log("Ulric VFX: missing particle " + particle, NLog.LogLevel.Warn);
            }
            if (id >= 0) scene.CreateBurstParticle(id, frame);
        }

        internal static void CollectParticles(WeakGameEntity entity, List<ParticleSystem> into)
        {
            if (!entity.IsValid) return;
            int count = entity.GetComponentCount(GameEntity.ComponentType.ParticleSystemInstanced);
            for (int i = 0; i < count; i++)
                if (entity.GetComponentAtIndex(i, GameEntity.ComponentType.ParticleSystemInstanced) is ParticleSystem particle)
                    into.Add(particle);
            for (int i = 0; i < entity.ChildCount; i++)
                CollectParticles(entity.GetChild(i), into);
        }

        internal static void SetEmission(List<ParticleSystem> particles, float multiplier)
        {
            foreach (var particle in particles) particle?.SetRuntimeEmissionRateMultiplier(multiplier);
        }

        internal static Vec3 OnGround(Vec3 point, float lift = 0f)
        {
            var scene = Mission.Current?.Scene;
            if (scene != null) point.z = scene.GetGroundHeightAtPosition(point) + lift;
            return point;
        }

        internal static float Clamp01(float t) => t < 0f ? 0f : (t > 1f ? 1f : t);
        internal static float Smooth(float t) { t = Clamp01(t); return t * t * (3f - 2f * t); }
        internal static float EaseOut(float t) { t = Clamp01(t); return 1f - (1f - t) * (1f - t); }
        /// <summary>Inverse of <see cref="EaseOut"/>: when an expanding front reaches a fraction of its radius.</summary>
        internal static float EaseOutInverse(float y) => 1f - (float)Math.Sqrt(1f - Clamp01(y));

        internal static bool Alive(Agent agent) =>
            agent != null && agent.IsActive() && !agent.IsFadingOut() && agent.Health > 0f && agent.HasUsableVisuals();

        internal static Vec3 FlatForward(Agent agent)
        {
            var f = agent.Frame.rotation.f;
            f.z = 0f;
            return f.Length > 1e-4f ? f.NormalizedCopy() : Vec3.Forward;
        }
    }

    /// <summary>
    /// A point measured once on the rest pose, in the character's own axes (+y forward, +z up, +x right), then carried by one bone
    /// every frame. Same construction as the Harmonic constellation wearer. Used by the Decree hand tear, the Heart of the Wolf
    /// emblem and the Ulric's Gift cloak.
    /// </summary>
    internal readonly struct UlricBoneAnchor
    {
        internal readonly sbyte Bone;
        internal readonly MatrixFrame Offset;
        internal bool IsValid => Bone >= 0;

        private UlricBoneAnchor(sbyte bone, MatrixFrame offset)
        {
            Bone = bone;
            Offset = offset;
        }

        internal static UlricBoneAnchor Invalid => new UlricBoneAnchor(-1, MatrixFrame.Identity);

        internal static UlricBoneAnchor Create(Agent agent, sbyte carrierBone, sbyte originBone, Vec3 offsetInCharacterAxes)
        {
            var skeleton = agent?.AgentVisuals?.GetSkeleton();
            if (skeleton == null || !skeleton.IsValid || agent.Monster == null) return Invalid;
            int count = skeleton.GetBoneCount();
            if (carrierBone < 0 || originBone < 0 || carrierBone >= count || originBone >= count) return Invalid;

            var worn = MatrixFrame.Identity;
            sbyte ankle = agent.Monster.RightFootIkEndEffectorBoneIndex, toe = agent.Monster.RightFootIkTipBoneIndex;
            // A skeleton that faces -y has its toe behind the ankle; turn the character axes round to match.
            if (ankle >= 0 && toe >= 0 && ankle < count && toe < count &&
                skeleton.GetBoneEntitialRestFrame(toe, false).origin.y < skeleton.GetBoneEntitialRestFrame(ankle, false).origin.y)
                worn.rotation.RotateAboutUp((float)Math.PI);
            worn.origin = skeleton.GetBoneEntitialRestFrame(originBone, false).origin + worn.rotation.TransformToParent(offsetInCharacterAxes);
            return new UlricBoneAnchor(carrierBone, skeleton.GetBoneEntitialRestFrame(carrierBone, false).TransformToLocal(worn));
        }

        internal MatrixFrame Global(Agent agent)
        {
            var visuals = agent.AgentVisuals;
            return visuals.GetGlobalFrame().TransformToParent(visuals.GetBoneEntitialFrame(Bone, false).TransformToParent(Offset));
        }
    }

    /// <summary>
    /// One visual worn by one soldier for as long as one status instance lasts. <see cref="UlricPrayerVisuals"/> owns the lifetime:
    /// attach when the status lands (or later), rebind on refresh, emission off when the status ends, release after <see cref="Tail"/>,
    /// release at once on death and at mission end.
    /// </summary>
    internal abstract class UlricWorn
    {
        internal abstract bool Attach(Agent agent);
        internal virtual void Tick(Agent agent, float now, float timeLeft) { }
        internal abstract void SetEmission(float multiplier);
        internal abstract void Release(Agent agent);
        /// <summary>Seconds the visual keeps drawing after its status ends, so live particles finish instead of vanishing.</summary>
        internal virtual float Tail => 1f;
        /// <summary>Called on first attach and whenever a later cast refreshes the same status on the same soldier.</summary>
        internal virtual void Rebind(int castId, float castTime, bool isCaster) { }
    }

    /// <summary>Particles on chosen bones (TOR's own bone-attachment path, torn down in the same order as status particles).</summary>
    internal sealed class UlricBoneParticles : UlricWorn
    {
        private readonly string _particle;
        private readonly sbyte[] _bones;
        private readonly float _tail;
        private readonly List<ParticleSystem> _particles = new List<ParticleSystem>();
        private readonly List<GameEntity> _entities = new List<GameEntity>();
        private readonly List<sbyte> _boneOf = new List<sbyte>();
        private Skeleton _skeleton;

        internal UlricBoneParticles(string particle, float tail, params sbyte[] bones)
        {
            _particle = particle;
            _tail = tail;
            _bones = bones;
        }

        internal override float Tail => _tail;

        internal override bool Attach(Agent agent)
        {
            _skeleton = agent.AgentVisuals?.GetSkeleton();
            foreach (var bone in _bones)
            {
                var particle = TORParticleSystem.ApplyParticleToAgentBone(agent, _particle, bone, out var entity);
                if (particle == null || entity == null) continue;
                _particles.Add(particle);
                _entities.Add(entity);
                _boneOf.Add(bone);
            }
            return _particles.Count > 0;
        }

        internal override void SetEmission(float multiplier)
        {
            foreach (var particle in _particles) particle.SetRuntimeEmissionRateMultiplier(multiplier);
        }

        internal override void Release(Agent agent)
        {
            for (int i = 0; i < _particles.Count; i++)
            {
                var particle = _particles[i];
                particle.SetRuntimeEmissionRateMultiplier(0f);
                particle.SetEnable(false);
                if (_skeleton != null && _skeleton.IsValid && _skeleton.HasBoneComponent(_boneOf[i], particle))
                    _skeleton.RemoveBoneComponent(_boneOf[i], particle);
                else if (agent != null)
                    TORParticleSystem.RemoveParticleFromAgentBone(agent, particle);
                var entity = _entities[i];
                if (entity != null && entity.HasComponent(particle)) entity.RemoveComponent(particle);
            }
            bool canDetach = agent != null && agent.HasUsableVisuals();
            foreach (var entity in _entities)
            {
                if (entity == null) continue;
                entity.RemoveAllParticleSystems();
                if (!(canDetach && agent.TryRemoveChildEntity(entity))) entity.Remove(0);
            }
            _particles.Clear();
            _entities.Clear();
            _boneOf.Clear();
            _skeleton = null;
        }
    }

    /// <summary>A scene prefab that follows a bone anchor every frame (its own scripts run, e.g. DistanceParticleTrail).</summary>
    internal sealed class UlricFollowedPrefab : UlricWorn
    {
        private readonly string _prefab;
        private readonly Func<Agent, UlricBoneAnchor> _anchorOf;
        private readonly float _tail, _rise;
        private readonly List<ParticleSystem> _particles = new List<ParticleSystem>();
        private TORUlricIceMantle _mantle;
        private UlricBoneAnchor _anchor;
        private GameEntity _root;
        private float _attachedAt = -1f;
        private float _fadeOutAt = -1f;
        private bool _fading;

        internal UlricFollowedPrefab(string prefab, float tail, float rise, Func<Agent, UlricBoneAnchor> anchorOf)
        {
            _prefab = prefab;
            _tail = tail;
            _rise = rise;
            _anchorOf = anchorOf;
        }

        internal override float Tail => _tail;

        internal override bool Attach(Agent agent)
        {
            var scene = Mission.Current?.Scene;
            _anchor = _anchorOf(agent);
            if (scene == null || !_anchor.IsValid || !GameEntity.PrefabExists(_prefab)) return false;
            _root = GameEntity.Instantiate(scene, _prefab, _anchor.Global(agent), true);
            if (_root == null) return false;
            UlricFx.CollectParticles(_root.WeakEntity, _particles);
            _mantle = _root.GetFirstScriptOfType<TORUlricIceMantle>();
            _mantle?.SetAgentPosition(agent.Position);
            _attachedAt = Mission.Current.CurrentTime;
            _fadeOutAt = -1f;
            float initial = _rise > 0f ? 0f : 1f;
            UlricFx.SetEmission(_particles, initial);
            _mantle?.SetEnvelope(initial);
            return true;
        }

        internal override void Tick(Agent agent, float now, float timeLeft)
        {
            if (_root == null || !_root.WeakEntity.IsValid) return;
            var frame = _anchor.Global(agent);
            _root.SetGlobalFrame(in frame, false);
            _mantle?.SetAgentPosition(agent.Position);
            if (_fading)
            {
                if (_fadeOutAt >= 0f && _mantle != null)
                {
                    float fadeSec = Math.Max(0.25f, Math.Min(_tail, 1.0f));
                    _mantle.SetEnvelope(1f - UlricFx.Smooth((now - _fadeOutAt) / fadeSec));
                }
                return;
            }
            if (_rise > 0f && now - _attachedAt <= _rise + 0.1f)
            {
                float level = UlricFx.Smooth((now - _attachedAt) / _rise);
                UlricFx.SetEmission(_particles, level);
                _mantle?.SetEnvelope(level);
            }
        }

        internal override void SetEmission(float multiplier)
        {
            bool nowFading = multiplier <= 0f;
            if (nowFading && !_fading) _fadeOutAt = Mission.Current?.CurrentTime ?? 0f;
            else if (!nowFading) _fadeOutAt = -1f;
            _fading = nowFading;
            UlricFx.SetEmission(_particles, multiplier);
            if (!nowFading) _mantle?.SetEnvelope(multiplier);
        }

        internal override void Release(Agent agent)
        {
            _particles.Clear();
            _mantle = null;
            if (_root != null && _root.WeakEntity.IsValid) _root.Remove(0);
            _root = null;
        }
    }
}
