using NLog;
using System;
using System.Collections.Generic;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TOR_Core.Extensions;

namespace TOR_Core.Utilities
{
    public class TORParticleSystem
    {
        /// <summary>
        /// Attach a particle to an agent. Returns the list of ParticleSystems added so the caller
        /// can modify and manage the added particles.
        /// </summary>
        /// <param name="agent">The agent receiving the particle system.</param>
        /// <param name="particleId">The ID of the particle system.</param>
        /// <param name="intensity">Affects the number of bones the particle attaches to</param>
        /// <param name="childEntities">A list of child entities. These game entities hold the particle systems, and the agent holds the entities.</param>
        /// <returns>A List of ParticleSystems attached to the agent</returns>
        public static List<ParticleSystem> ApplyParticleToAgent(Agent agent, string particleId, out List<GameEntity> childEntities, ParticleIntensity intensity = ParticleIntensity.High, bool rootOnly = false)
        {
            return ApplyParticleToAgent(agent, particleId, out childEntities, out _, intensity, rootOnly);
        }

        public static List<ParticleSystem> ApplyParticleToAgent(Agent agent, string particleId, out List<GameEntity> childEntities, out List<sbyte> particleBoneIndexes, ParticleIntensity intensity = ParticleIntensity.High, bool rootOnly = false)
        {
            return ApplyParticleToAgent(agent, particleId, out childEntities, out particleBoneIndexes, intensity, rootOnly, null);
        }

        internal static List<ParticleSystem> ApplyParticleToAgent(Agent agent, string particleId, out List<GameEntity> childEntities, out List<sbyte> particleBoneIndexes, ParticleIntensity intensity, bool rootOnly, string particlePrefab)
        {
            List<ParticleSystem> particleList = new List<ParticleSystem>();
            childEntities = new List<GameEntity>();
            particleBoneIndexes = new List<sbyte>();

            if (string.IsNullOrWhiteSpace(particleId) ||
                particleId.Trim().Equals("none", StringComparison.OrdinalIgnoreCase))
            {
                return particleList;
            }
            if (intensity == ParticleIntensity.Undefined)
            {
                TORCommon.Log("Attempted to give an agent a particle with undefined intensity.", LogLevel.Warn);
                return particleList;
            }

            int[] boneIndexes;
            if (rootOnly)
            {
                boneIndexes = [1];
            }
            else
            {
                boneIndexes = [0, 9, 12, 15, 22, 1, 5, 2, 6, 3, 7, 13, 17, 24];
            }

            for (byte i = 0; i < boneIndexes.Length / (int)intensity; i++)
            {
                var boneIndex = (sbyte)boneIndexes[i];
                var particle = ApplyParticleToAgentBoneCore(agent, particleId, boneIndex, out var childEntity, 0, default, particlePrefab);

                if (particle != null && childEntity != null)
                {
                    particleList.Add(particle);
                    childEntities.Add(childEntity);
                    particleBoneIndexes.Add(boneIndex);
                }
            }

            return particleList;
        }

        /// <summary>
        /// Attach a particle to an agent's bone at the given index.
        /// </summary>
        /// <param name="agent">The agent receiving the particle system.</param>
        /// <param name="particleId">The ID of the particle system.</param>
        /// <param name="boneIndex">The index of the bone on the agent's skeleton that the particle should be attached to.</param>
        /// <param name="childEntity">The child entity that the particle is attached to.</param>
        /// <returns>The ParticleSystem that was attached to the agent's bone.</returns>
        public static ParticleSystem ApplyParticleToAgentBone(Agent agent, string particleId, sbyte boneIndex, out GameEntity childEntity, float elevationOffset = 0, Vec3 rotationOffset = default)
        {
            return ApplyParticleToAgentBoneCore(agent, particleId, boneIndex, out childEntity, elevationOffset, rotationOffset, null);
        }

        private static ParticleSystem ApplyParticleToAgentBoneCore(Agent agent, string particleId, sbyte boneIndex, out GameEntity childEntity, float elevationOffset, Vec3 rotationOffset, string particlePrefab)
        {
            childEntity = null;
            if (string.IsNullOrWhiteSpace(particleId) || particleId.Trim().Equals("none", System.StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            // for battle transitions an agent existing while its visuals are already invalid
            if (!agent.HasUsableVisuals())
            {
                return null;
            }

            var scene = Mission.Current?.Scene;
            if (scene == null)
            {
                return null;
            }

            var skeleton = agent.AgentVisuals.GetSkeleton();
            if (skeleton == null || !skeleton.IsValid)
            {
                return null;
            }

            if (boneIndex < 0 || boneIndex >= skeleton.GetBoneCount())
            {
                TORCommon.Log("Attempted to apply a particle to an invalid agent bone. Particle ID: " + particleId + ". Agent name: " + agent.Name + ". Bone index: " + boneIndex, LogLevel.Warn);
                return null;
            }

            MatrixFrame localFrame = new MatrixFrame(Mat3.Identity, new Vec3(0, 0, 0));
            localFrame.rotation.RotateAboutSide(rotationOffset.x.ToRadians());
            localFrame.rotation.RotateAboutForward(rotationOffset.y.ToRadians());
            localFrame.rotation.RotateAboutUp(rotationOffset.z.ToRadians());
            localFrame.Elevate(elevationOffset);

            ParticleSystem particle;
            if (string.IsNullOrWhiteSpace(particlePrefab))
            {
                childEntity = GameEntity.CreateEmpty(scene);
                particle = ParticleSystem.CreateParticleSystemAttachedToEntity(particleId, childEntity, ref localFrame);
            }
            else
            {
                particlePrefab = particlePrefab.Trim();
                if (!GameEntity.PrefabExists(particlePrefab))
                {
                    TORCommon.Log("Attached particle prefab not found: " + particlePrefab, LogLevel.Warn);
                    return null;
                }

                // The prefab owns the emitter overrides. Keep the ordinary carrier/bone lifetime and avoid script callbacks.
                childEntity = GameEntity.Instantiate(scene, particlePrefab, MatrixFrame.Identity, false);
                if (childEntity == null || childEntity.GetComponentCount(GameEntity.ComponentType.ParticleSystemInstanced) != 1)
                {
                    TORCommon.Log("Attached particle prefab must contain one root particle component: " + particlePrefab, LogLevel.Warn);
                    childEntity?.Remove(0);
                    childEntity = null;
                    return null;
                }

                particle = childEntity.GetComponentAtIndex(0, GameEntity.ComponentType.ParticleSystemInstanced) as ParticleSystem;
                particle?.SetLocalFrame(in localFrame);
            }
            if (particle == null)
            {
                TORCommon.Log("Attempted to apply a null particle to agent bone. Particle ID: " + particleId + ". Agent name: " + agent.Name, LogLevel.Warn);
                childEntity.Remove(0);
                childEntity = null;
                return null;
            }

            agent.AgentVisuals.AddChildEntity(childEntity);
            skeleton.AddComponentToBone(boneIndex, particle);
            return particle;
        }

        // fallback for lost bone ownership
        public static void RemoveParticleFromAgentBone(Agent agent, ParticleSystem particle)
        {
            if (particle == null)
            {
                return;
            }

            particle.SetRuntimeEmissionRateMultiplier(0f);
            particle.SetEnable(false);

            if (agent == null || !agent.HasUsableVisuals())
            {
                return;
            }

            var skeleton = agent.AgentVisuals.GetSkeleton();
            if (skeleton == null || !skeleton.IsValid)
            {
                return;
            }

            int boneCount = skeleton.GetBoneCount();
            for (int i = 0; i < boneCount; i++)
            {
                var boneIndex = (sbyte)i;
                if (skeleton.HasBoneComponent(boneIndex, particle))
                {
                    skeleton.RemoveBoneComponent(boneIndex, particle);
                }
            }
        }

        public enum ParticleIntensity
        {
            Undefined,
            High,
            Medium,
            Low = 14
        }
    }
}
