using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.LinQuick;
using TaleWorlds.MountAndBlade;
using TOR_Core.AbilitySystem;
using TOR_Core.Audio;
using TOR_Core.BattleMechanics.StatusEffect;
using TOR_Core.CharacterDevelopment;
using TOR_Core.Extensions;
using TOR_Core.Items;
using TOR_Core.Utilities;
using SceneEntity = TaleWorlds.Engine.GameEntity;
using static TOR_Core.Utilities.TORConstants;

namespace TOR_Core.BattleMechanics.TriggeredEffect.Scripts;

/// <summary>
/// The physical resistance buff comes from the triggered effect. The script adds the player's extras: extra physical damage
/// while empowered by Wisdom of Thungni, and a flaming weapon with the Legacy of Grungni keystone.
/// </summary>
public class OathAndSteelScript : ITriggeredScript
{
    public void OnTrigger(Vec3 position, Agent triggeredByAgent, IEnumerable<Agent> triggeredAgents, float duration)
    {
        var mission = Mission.Current;
        var scene = mission?.Scene;
        const string soundName = "runelord_oath_and_steel";
        if (scene != null)
        {
            AbilityManagerMissionLogic.PlayRuneSound(soundName, position);

            var pulseStartTime = mission.CurrentTime;
            foreach (var agent in triggeredAgents)
            {
                agent?.GetComponent<StatusEffectComponent>()?.StartOathAndSteelVisualPulses(pulseStartTime);
            }
        }

        if (Agent.Main != triggeredByAgent) return;

        var empowered = triggeredByAgent.HasAttribute(CharacterAttributes.WISDOM_THUNGNI);
        var flamingWeapon = Hero.MainHero.HasCareerChoice("LegacyOfGrungniKeystone") ? ItemTrait.All.FirstOrDefaultQ(x => x.ItemTraitStringId == "flaming_weapon") : null;

        if (!empowered && flamingWeapon == null) return;

        foreach (var agent in triggeredAgents)
        {
            if (empowered) agent.ApplyStatusEffect("oath_and_steel_buff_dmg", triggeredByAgent, duration);

            if (flamingWeapon != null) agent.GetComponent<ItemTraitAgentComponent>()?.AddTraitToWieldedWeapon(flamingWeapon, duration);
        }
    }
}

/// <summary>
/// The movement and reload speed buffs come from the triggered effect. The script adds the player's extras: ranged damage
/// with the For Hearth and Home keystone, and attack speed while empowered by Wisdom of Thungni.
/// </summary>
public class HearthAndHome : ITriggeredScript
{
    public void OnTrigger(Vec3 position, Agent triggeredByAgent, IEnumerable<Agent> triggeredAgents, float duration)
    {
        if (Agent.Main != triggeredByAgent) return;

        var rangedDamage = Hero.MainHero.HasCareerChoice("ForHearthAndHomeKeystone");
        var empowered = triggeredByAgent.HasAttribute(CharacterAttributes.WISDOM_THUNGNI);

        if (!empowered && !rangedDamage) return;

        foreach (var agent in triggeredAgents)
        {
            if (rangedDamage) agent.ApplyStatusEffect("hearth_and_home_buff_ranged_dmg", triggeredByAgent, duration);

            if (empowered) agent.ApplyStatusEffect("hearth_and_home_buff_ats", triggeredByAgent, duration);
        }
    }
}

/// <summary>
/// The triggered effect collects every agent in range. Friendly agents of the caster are cleansed, enemy spellcasters are drained.
/// </summary>
public class SpellbreakerRuneScript : ITriggeredScript
{
    private const float WindsDrain = 25;
    private IEnumerable<Agent> _visualTargets = System.Array.Empty<Agent>();

    internal void OnInit(IEnumerable<Agent> visualTargets) => _visualTargets = visualTargets;

    public void OnTrigger(Vec3 position, Agent triggeredByAgent, IEnumerable<Agent> triggeredAgents, float duration)
    {
        var mission = Mission.Current;
        var casterTeam = triggeredByAgent?.Team;
        if (casterTeam == null) return;

        var isPlayerCast = Agent.Main == triggeredByAgent;

        var drain = WindsDrain;
        if (isPlayerCast && Hero.MainHero.HasCareerChoice("StoneAndSteelKeystone"))
        {
            drain *= 1 + TORCareerChoices.GetChoice("StoneAndSteelKeystone").GetPassiveValue();
        }

        var gameplayRoles = new Dictionary<int, SpellbreakingRole>();
        foreach (var agent in triggeredAgents)
        {
            if (agent.Team == null) continue;

            var role = SpellbreakingRole.Swept;
            if (agent.Team.IsFriendOf(casterTeam))
            {
                // An empty id matches every effect, the Enemy flag limits the removal to harmful ones.
                var statuses = agent.GetComponent<StatusEffectComponent>();
                var cleansed = statuses?.HasHarmfulStatusEffects == true;
                statuses?.RemoveStatusEffect("", StatusEffectComponent.EffectFlag.Enemy);
                if (cleansed) role = SpellbreakingRole.Cleansed;
            }
            else if (agent.Team.IsEnemyOf(casterTeam) && agent.IsSpellCaster())
            {
                var hero = agent.GetHero();
                if (hero != null)
                {
                    hero.AddWindsOfMagic(-drain);
                    role = SpellbreakingRole.Drained;
                }
            }

            gameplayRoles[agent.Index] = role;
        }

        var startTime = mission?.CurrentTime ?? 0f;
        if (mission != null)
        {
            var visualUnits = new List<(StatusEffectComponent Statuses, SpellbreakingRole Role, float DistanceSquared)>();
            foreach (var agent in _visualTargets)
            {
                if (agent == null || !agent.IsActive() || agent.IsFadingOut() || agent.Health < 1f ||
                    mission.FindAgentWithIndex(agent.Index) != agent)
                    continue;

                var statuses = agent.GetComponent<StatusEffectComponent>();
                if (statuses == null) continue;
                var role = gameplayRoles.TryGetValue(agent.Index, out var gameplayRole) ? gameplayRole : SpellbreakingRole.Swept;
                visualUnits.Add((statuses, role, agent.Position.DistanceSquared(position)));
            }

            // Preserve the existing role priority, nearest-first tie-break and per-cast visual budget.
            visualUnits.Sort((a, b) =>
            {
                var byRole = (b.Role != SpellbreakingRole.Swept).CompareTo(a.Role != SpellbreakingRole.Swept);
                return byRole != 0 ? byRole : a.DistanceSquared.CompareTo(b.DistanceSquared);
            });
            for (int i = 0; i < visualUnits.Count && i < SpellbreakingSweepVisuals.MaxUnitVisuals; i++)
                visualUnits[i].Statuses.StartSpellbreakingVisual(startTime, showParticles: true, visualUnits[i].Role);
        }

        List<Agent> lanceTargets = null;
        // Empowered: every enemy spellcaster on the field, Runesmiths excepted, has all abilities put on full cooldown.
        if (isPlayerCast && triggeredByAgent.HasAttribute(CharacterAttributes.WISDOM_THUNGNI))
        {
            var enemyCasters = Mission.Current.Agents.WhereQ(x => x.Team != null && x.Team.IsEnemyOf(casterTeam) && x.IsSpellCaster() && x.GetHero()?.CharacterObject.IsRunesmith() != true);
            foreach (var agent in enemyCasters)
            {
                var component = agent.GetComponent<AbilityComponent>();
                if (component == null) continue;

                var applied = false;
                foreach (var ability in component.KnownAbilitySystem)
                {
                    ability.SetCoolDown(ability.Template.CoolDown);
                    applied = true;
                }
                if (!applied) continue;

                if (mission != null)
                    agent.GetComponent<StatusEffectComponent>()?.StartSpellbreakingVisual(startTime, showParticles: false, SpellbreakingRole.Sealed);
                (lanceTargets ??= new()).Add(agent);
            }

            var casterPosition = triggeredByAgent.Position;
            lanceTargets?.Sort((a, b) => a.Position.DistanceSquared(casterPosition).CompareTo(b.Position.DistanceSquared(casterPosition)));
        }

        if (mission != null)
            mission.GetMissionBehavior<StatusEffectMissionLogic>()?.ScheduleSpellbreakingSweep(position, startTime, lanceTargets);
    }
}

/// <summary>
/// The damage and the Sundered debuff come from the triggered effect. When empowered by Wisdom of Thungni, the script also
/// knocks the enemies down and sets them on fire. At most, runeofwrathandruin (At 300 spellcraft, empowered and with all perks and career perks) 
/// will hit for 101 dmg to include its DOT. This puts it just below a mid tier master spell, appropriate for the class </summary>
public class WrathAndRuinScript : ITriggeredScript
{
    public void OnTrigger(Vec3 position, Agent triggeredByAgent, IEnumerable<Agent> triggeredAgents, float duration)
    {
        var empowered = false;
        if (Agent.Main == triggeredByAgent && triggeredByAgent.HasAttribute(CharacterAttributes.WISDOM_THUNGNI))
        {
            empowered = true;
            foreach (var agent in triggeredAgents)
            {
                agent.ApplyStatusEffect("wrath_and_ruin_dot", triggeredByAgent, duration);
                agent.FallDown();
            }
        }

        WrathAndRuinEruptionVisual.Spawn(position, empowered, duration);
    }
}

/// <summary>
/// Owns the rune eruption's scene visuals; gameplay damage and status effects are resolved before it is spawned.
/// </summary>
public class WrathAndRuinEruptionVisual : ScriptComponentBehavior
{
    private const string PrefabName = "wrath_and_ruin_eruption";
    private const string SlagBoulderPrefabName = "tor_wrath_slag_boulder";
    private const string ScorchDecalMaterial = "fire_damage";

    private const string CrackSound = "event:/mission/combat/impact/boulder_stone/default";
    private const string RoarSound = "wrath_and_ruin_explosion";

    // 3-Act staggered eruption rhythm (Act I seismic break -> Act II staggered 3 vents + sulfur wave -> Act III cooling fumaroles)
    private static readonly float[] VentStartTimes = { 0.10f, 0.18f, 0.26f };
    private static readonly Vec2[] VentPlanarOffsets =
    {
        new Vec2(0.00f, 0.35f),
        new Vec2(-2.45f, -0.95f),
        new Vec2(2.45f, -0.95f),
    };
    private static readonly float[] VentStrengths = { 1.00f, 0.84f, 0.84f };

    private const float RegularJetHold = 1.18f;
    private const float EmpoweredJetHold = 1.72f;
    private const float JetTaper = 0.55f;
    private const float RegularGlowHold = 4.6f;
    private const float EmpoweredGlowHold = 6.8f;
    private const float BaseLifetime = 7.2f;
    private const float MaxLifetime = 12.0f;

    /// <summary>
    /// Compact 7x16 (112-ray) contiguous radial ground heightfield with precomputed grid normals.
    /// Sample on the next tick so slope and cliff checks do not compete with the hammer strike.
    /// </summary>
    private sealed class ContiguousGroundField
    {
        private const int Rings = 7;
        private const float RingStep = 0.95f; // covers 0.00m .. 6.65m
        private const int AzBins = 16;        // 22.5-degree angular resolution (112 local rays total)

        private static readonly float[] CosAz = BuildTrigTable(cos: true);
        private static readonly float[] SinAz = BuildTrigTable(cos: false);

        private static float[] BuildTrigTable(bool cos)
        {
            float[] t = new float[AzBins];
            for (int a = 0; a < AzBins; a++)
            {
                double ang = a * (2.0 * System.Math.PI / AzBins);
                t[a] = (float)(cos ? System.Math.Cos(ang) : System.Math.Sin(ang));
            }
            return t;
        }

        internal readonly Vec3 Center;
        internal readonly Vec3 CenterNormal;
        private readonly float[,] _z = new float[Rings + 1, AzBins];
        private readonly float[,] _valid = new float[Rings + 1, AzBins];
        private readonly Vec3[,] _norm = new Vec3[Rings + 1, AzBins];

        internal ContiguousGroundField(Scene scene, Vec3 center, Vec3 centerNormal)
        {
            Center = center;
            CenterNormal = centerNormal;

            for (int a = 0; a < AzBins; a++)
            {
                _z[0, a] = center.z;
                _valid[0, a] = 1f;
                _norm[0, a] = centerNormal;
            }

            float[] scratchZ = new float[AzBins];
            for (int r = 1; r <= Rings; r++)
            {
                float rad = r * RingStep;
                for (int a = 0; a < AzBins; a++)
                {
                    int aPrev = (a + AzBins - 1) & (AzBins - 1);
                    int aNext = (a + 1) & (AzBins - 1);

                    float vMid = _valid[r - 1, a];
                    float vL = _valid[r - 1, aPrev] * 0.65f;
                    float vR = _valid[r - 1, aNext] * 0.65f;
                    float wSum = vMid + vL + vR;

                    if (vMid < 0.20f && wSum < 0.45f)
                    {
                        _z[r, a] = _z[r - 1, a];
                        _valid[r, a] = 0f;
                        continue;
                    }

                    float refZ = wSum > 0.01f
                        ? (_z[r - 1, a] * vMid + _z[r - 1, aPrev] * vL + _z[r - 1, aNext] * vR) / wSum
                        : _z[r - 1, a];
                    float parentValid = System.Math.Max(vMid, 0.5f * (vL + vR));

                    float wx = center.x + rad * CosAz[a];
                    float wy = center.y + rad * SinAz[a];

                    Vec3 src = new Vec3(wx, wy, refZ + 0.95f);
                    Vec3 dst = new Vec3(wx, wy, refZ - 1.55f);
                    bool hit = scene.RayCastForClosestEntityOrTerrain(
                        src, dst, out float hitDist, out Vec3 hitPt, 0.01f, BodyFlags.CommonCollisionExcludeFlagsForAgent);

                    if (hit && hitDist > 0.08f)
                    {
                        float dz = hitPt.z - refZ;
                        // Proportional to 0.95m radial step: follows slopes up to ~50-deg while rejecting vertical walls & sheer ledges
                        if (dz >= -1.25f && dz <= 1.05f)
                        {
                            float steepPenalty = System.Math.Abs(dz) > 0.85f ? (1f - (System.Math.Abs(dz) - 0.85f) / 0.45f) : 1f;
                            _z[r, a] = hitPt.z;
                            _valid[r, a] = Clamp01(parentValid * Clamp01(steepPenalty));
                            continue;
                        }
                    }

                    _z[r, a] = refZ;
                    _valid[r, a] = 0f;
                }

                for (int a = 0; a < AzBins; a++)
                {
                    if (_valid[r, a] <= 0.05f)
                    {
                        scratchZ[a] = _z[r, a];
                        continue;
                    }
                    int aPrev = (a + AzBins - 1) & (AzBins - 1);
                    int aNext = (a + 1) & (AzBins - 1);
                    float w0 = 0.64f;
                    float wL = _valid[r, aPrev] > 0.25f ? 0.18f : 0f;
                    float wR = _valid[r, aNext] > 0.25f ? 0.18f : 0f;
                    scratchZ[a] = (_z[r, a] * w0 + _z[r, aPrev] * wL + _z[r, aNext] * wR) / (w0 + wL + wR);
                }
                for (int a = 0; a < AzBins; a++)
                    _z[r, a] = scratchZ[a];
            }

            // Precompute surface normals once on the 112 grid nodes (eliminates 5x per-vertex trig lookups!)
            for (int r = 1; r <= Rings; r++)
            {
                int rIn = r - 1;
                int rOut = r < Rings ? r + 1 : r;
                float dr = (rOut - rIn) * RingStep;
                float arcSpan = 2f * r * RingStep * (2f * (float)System.Math.PI / AzBins);
                for (int a = 0; a < AzBins; a++)
                {
                    if (_valid[r, a] < 0.20f)
                    {
                        _norm[r, a] = centerNormal;
                        continue;
                    }
                    int aPrev = (a + AzBins - 1) & (AzBins - 1);
                    int aNext = (a + 1) & (AzBins - 1);

                    float dzdr = (_valid[rOut, a] > 0.20f && _valid[rIn, a] > 0.20f)
                        ? (_z[rOut, a] - _z[rIn, a]) / System.Math.Max(0.2f, dr)
                        : 0f;
                    float dzdt = (_valid[r, aNext] > 0.20f && _valid[r, aPrev] > 0.20f)
                        ? (_z[r, aNext] - _z[r, aPrev]) / System.Math.Max(0.2f, arcSpan)
                        : 0f;

                    float ca = CosAz[a], sa = SinAz[a];
                    float dzdx = dzdr * ca - dzdt * sa;
                    float dzdy = dzdr * sa + dzdt * ca;
                    Vec3 n = new Vec3(-dzdx, -dzdy, 1f);
                    if (!n.IsValid || n.LengthSquared < 1e-4f)
                        _norm[r, a] = centerNormal;
                    else
                    {
                        n.Normalize();
                        _norm[r, a] = n;
                    }
                }
            }
        }

        internal void Sample(float dx, float dy, out float groundZ, out float validity, out Vec3 normal)
        {
            float rad = (float)System.Math.Sqrt(dx * dx + dy * dy);
            if (rad <= 1e-4f)
            {
                groundZ = Center.z;
                validity = 1f;
                normal = CenterNormal;
                return;
            }

            float rf = rad / RingStep;
            if (rf >= Rings) rf = Rings;
            int r0 = System.Math.Min(Rings - 1, System.Math.Max(0, (int)rf));
            int r1 = r0 + 1;
            float tr = Clamp01(rf - r0);

            float ang = (float)System.Math.Atan2(dy, dx);
            if (ang < 0f) ang += 2f * (float)System.Math.PI;
            float af = ang * (AzBins / (2f * (float)System.Math.PI));
            int a0 = ((int)af) & (AzBins - 1);
            int a1 = (a0 + 1) & (AzBins - 1);
            float ta = Clamp01(af - (int)af);

            float v00 = _valid[r0, a0], v10 = _valid[r1, a0], v01 = _valid[r0, a1], v11 = _valid[r1, a1];
            float v0 = v00 + (v01 - v00) * ta;
            float v1 = v10 + (v11 - v10) * ta;
            validity = v0 + (v1 - v0) * tr;

            float w00 = (1f - tr) * (1f - ta) * (0.05f + 0.95f * v00);
            float w01 = (1f - tr) * ta * (0.05f + 0.95f * v01);
            float w10 = tr * (1f - ta) * (0.05f + 0.95f * v10);
            float w11 = tr * ta * (0.05f + 0.95f * v11);
            float wTot = w00 + w01 + w10 + w11;
            if (wTot > 1e-5f)
            {
                float invW = 1f / wTot;
                groundZ = (_z[r0, a0] * w00 + _z[r0, a1] * w01 + _z[r1, a0] * w10 + _z[r1, a1] * w11) * invW;
                Vec3 n = (_norm[r0, a0] * w00 + _norm[r0, a1] * w01 + _norm[r1, a0] * w10 + _norm[r1, a1] * w11) * invW;
                if (n.IsValid && n.LengthSquared > 1e-4f)
                {
                    n.Normalize();
                    normal = n;
                }
                else
                {
                    normal = CenterNormal;
                }
            }
            else
            {
                groundZ = Center.z;
                normal = CenterNormal;
            }
        }

        internal void ResolveVentWorldPos(float dx, float dy, out Vec3 worldPos, out Vec3 surfNormal)
        {
            float bestT = 0f;
            for (int s = 1; s <= 6; s++)
            {
                float t = s / 6f;
                Sample(dx * t, dy * t, out _, out float val, out _);
                if (val < 0.60f) break;
                bestT = t;
            }
            float fx = dx * bestT;
            float fy = dy * bestT;
            Sample(fx, fy, out float gz, out _, out surfNormal);
            worldPos = new Vec3(Center.x + fx, Center.y + fy, gz);
        }
    }

    private sealed class ScorchDecalEntry
    {
        internal SceneEntity Entity;
        internal Decal Decal;
        internal float BaseAlpha;
    }

    private sealed class SlagBoulder
    {
        internal SceneEntity Entity;
        internal readonly List<ParticleSystem> Trail = new List<ParticleSystem>();
        internal Vec3 Pos;
        internal Vec3 Vel;
        internal Vec3 RotAngles;
        internal Vec3 RotVel;
        internal Vec3 Scale;
        internal float LaunchAt;
        internal float GroundZ;
        internal float LandedAt = -1f;
        internal bool Launched;
        internal bool Landed;
    }

    private readonly List<ParticleSystem> _allParticles = new List<ParticleSystem>();
    private readonly List<ParticleSystem>[] _ventParticles =
    {
        new List<ParticleSystem>(),
        new List<ParticleSystem>(),
        new List<ParticleSystem>(),
    };
    private readonly List<ParticleSystem> _fumaroleParticles = new List<ParticleSystem>();
    private readonly List<(WeakGameEntity Entity, int Bucket, float ZLift)> _deferredVentEntities =
        new List<(WeakGameEntity, int, float)>();
    private readonly List<ScorchDecalEntry> _scorchDecals = new List<ScorchDecalEntry>();
    private readonly List<SlagBoulder> _boulders = new List<SlagBoulder>();
    private readonly Vec3[] _ventWorldPositions = new Vec3[3];
    private readonly Vec3[] _ventSurfaceNormals = new Vec3[3];
    private readonly bool[] _ventPopped = new bool[3];

    private SceneEntity _entity;
    private SceneEntity _seamsEntity;
    private Mesh _seamsMesh;
    private Light _light;
    private ContiguousGroundField _groundField;
    private Mat3 _surfaceRotation = Mat3.Identity;
    private Vec3 _centerNormal = Vec3.Up;
    private Vec3 _position;
    private float _cosYaw = 1f;
    private float _sinYaw;
    private bool _groundBuilt;
    private bool _empowered;
    private bool _erupted;
    private bool _secondSulfurPulse;
    private float _jetHold = RegularJetHold;
    private float _glowHold = RegularGlowHold;
    private float _lifetime = BaseLifetime;
    private float _elapsed;

    public static void Spawn(Vec3 position, bool empowered, float burnDuration)
    {
        var scene = Mission.Current?.Scene;
        if (scene == null) return;
        if (!SceneEntity.PrefabExists(PrefabName)) return;

        Vec3 normal = Vec3.Up;
        using (new TWSharedMutexReadLock(Scene.PhysicsAndRayCastLock))
        {
            // Only the center is needed to place the initial effect.
            position.z = scene.GetGroundHeightAtPosition(
                position + Vec3.Up * 0.85f, out normal, BodyFlags.CommonCollisionExcludeFlagsForAgent);
            if (!normal.IsValid || normal.LengthSquared < 0.01f || normal.z < 0.25f)
                normal = Vec3.Up;
            else
                normal.Normalize();
        }

        var surfaceRotation = CreateGroundRotation(normal);
        var rootFrame = new MatrixFrame(Mat3.Identity, position);

        // Preserve native v1.5.7 creation order: suppress prefab callbacks until the light is attached so OnInit never double-registers a light.
        var entity = SceneEntity.InstantiateWithRestOffset(scene, PrefabName, false,
            rootFrame, 0f, callScriptCallbacks: false);
        if (entity == null) return;

        var visual = entity.GetFirstScriptOfType<WrathAndRuinEruptionVisual>();
        if (visual == null)
        {
            entity.FadeOut(0.05f, true);
            return;
        }

        visual._entity = entity;
        visual._centerNormal = normal;
        visual._surfaceRotation = surfaceRotation;
        visual.Configure(position, empowered, burnDuration);

        var light = Light.CreatePointLight(empowered ? 8.8f : 7.2f);
        light.LightColor = new Vec3(1.0f, 0.30f, 0.050f);
        light.Intensity = 0f;
        light.SetShadowType(Light.ShadowType.NoShadow);
        light.ShadowEnabled = false;
        light.Frame = new MatrixFrame(Mat3.Identity, new Vec3(0f, 0f, 0.90f));
        light.SetVisibility(true);
        entity.AddLight(light);
        visual._light = light;
        entity.CallScriptCallbacks(true);

        PlaySound(CrackSound, position, 1f);
    }

    private void Configure(Vec3 position, bool empowered, float burnDuration)
    {
        _position = position;
        _empowered = empowered;
        float yaw = ((System.Math.Abs(position.x * 13.7f + position.y * 29.3f)) % 6.283185f);
        _cosYaw = (float)System.Math.Cos(yaw);
        _sinYaw = (float)System.Math.Sin(yaw);

        for (int v = 0; v < 3; v++)
        {
            Vec2 p = VentPlanarOffsets[v];
            float dx = p.x * _cosYaw - p.y * _sinYaw;
            float dy = p.x * _sinYaw + p.y * _cosYaw;
            _ventWorldPositions[v] = new Vec3(position.x + dx, position.y + dy, position.z);
            _ventSurfaceNormals[v] = _centerNormal;
        }

        _jetHold = empowered ? EmpoweredJetHold : RegularJetHold;
        _glowHold = empowered ? EmpoweredGlowHold : RegularGlowHold;
        if (empowered && !float.IsNaN(burnDuration) && !float.IsInfinity(burnDuration) && burnDuration > _glowHold)
            _glowHold = System.Math.Min(burnDuration, MaxLifetime - 1.8f);
        _lifetime = System.Math.Max(BaseLifetime, System.Math.Min(MaxLifetime, _glowHold + 1.8f));
    }

    private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
    private static float Smooth01(float v) { v = Clamp01(v); return v * v * (3f - 2f * v); }

    private static void PlaySound(string eventName, Vec3 position, float force = -1f)
    {
        var mission = Mission.Current;
        if (mission == null) return;
        var soundIndex = TORAudioManager.ResolveEventId(eventName);
        if (soundIndex < 0) return;
        if (force >= 0f)
        {
            var parameter = new SoundEventParameter("Force", force);
            mission.MakeSound(soundIndex, position, false, false, -1, -1, ref parameter);
        }
        else
        {
            mission.MakeSound(soundIndex, position, false, false, -1, -1);
        }
    }

    private void PlayRoarSound(Vec3 position)
    {
        var scene = Mission.Current?.Scene;
        if (scene == null) return;
        AbilityManagerMissionLogic.PlayRuneSound(RoarSound, position);
        CygorCameraShake.Apply(position,
            _empowered ? 50f : 40f,
            _empowered ? 0.8f : 0.5f);
    }
    private static Mat3 CreateGroundRotation(Vec3 normal)
    {
        if (!normal.IsValid || normal.LengthSquared < 0.01f || normal.z < 0.25f) normal = Vec3.Up;
        normal.Normalize();
        var rotation = Mat3.Identity;
        rotation.u = normal;
        rotation.s = Vec3.CrossProduct(Vec3.Forward, normal).NormalizedCopy();
        rotation.f = Vec3.CrossProduct(normal, rotation.s);
        return rotation;
    }

    protected override void OnInit()
    {
        base.OnInit();
        if (_entity == null || _light == null) return;

        var children = new List<WeakGameEntity> { GameEntity };
        GameEntity.GetChildrenRecursive(ref children);
        foreach (var child in children)
        {
            string nm = child.Name ?? string.Empty;

            int ventBucket = nm.StartsWith("wrath_vent_0_", System.StringComparison.Ordinal) ? 0
                           : nm.StartsWith("wrath_vent_1_", System.StringComparison.Ordinal) ? 1
                           : nm.StartsWith("wrath_vent_2_", System.StringComparison.Ordinal) ? 2
                           : -1;
            int fumBucket = nm.StartsWith("wrath_fumarole_0", System.StringComparison.Ordinal) ? 0
                          : nm.StartsWith("wrath_fumarole_1", System.StringComparison.Ordinal) ? 1
                          : nm.StartsWith("wrath_fumarole_2", System.StringComparison.Ordinal) ? 2
                          : -1;
            bool isFumarole = fumBucket >= 0 || nm.StartsWith("wrath_fumarole_", System.StringComparison.Ordinal);

            if (ventBucket >= 0 && child.IsValid)
            {
                float zLift = nm.EndsWith("_embers", System.StringComparison.Ordinal) ? 0.14f : 0.08f;
                _deferredVentEntities.Add((child, ventBucket, zLift));
            }
            else if (fumBucket >= 0 && child.IsValid)
            {
                _deferredVentEntities.Add((child, fumBucket, 0.10f));
            }
            else if (nm == "wrath_sulfur_wave" && child.IsValid)
            {
                var swf = new MatrixFrame(_surfaceRotation, _position + _surfaceRotation.u * 0.28f);
                child.SetGlobalFrame(in swf, true);
            }

            for (var i = 0; i < child.GetComponentCount(SceneEntity.ComponentType.ParticleSystemInstanced); i++)
            {
                var particle = child.GetComponentAtIndex(i, SceneEntity.ComponentType.ParticleSystemInstanced) as ParticleSystem;
                if (particle == null) continue;
                particle.SetDontRemoveFromEntity(true);
                _allParticles.Add(particle);
                if (ventBucket >= 0)
                {
                    particle.SetRuntimeEmissionRateMultiplier(0f);
                    _ventParticles[ventBucket].Add(particle);
                }
                else if (isFumarole)
                {
                    particle.SetRuntimeEmissionRateMultiplier(0f);
                    _fumaroleParticles.Add(particle);
                }
            }
        }

        // Defer heightfield raycasts, draped mesh build, decals, and per-vent boulders off Tick 0 so the cast/strike frame stays <1.5ms!
        SetScriptComponentToTick(GetTickRequirement());
    }

    private void BuildDeferredGroundOnTick1()
    {
        if (_groundBuilt) return;
        _groundBuilt = true;
        var scene = _entity?.Scene;
        if (scene == null) return;

        using (new TWSharedMutexReadLock(Scene.PhysicsAndRayCastLock))
        {
            _groundField = new ContiguousGroundField(scene, _position, _centerNormal);
        }

        for (int v = 0; v < 3; v++)
        {
            Vec2 p = VentPlanarOffsets[v];
            float dx = p.x * _cosYaw - p.y * _sinYaw;
            float dy = p.x * _sinYaw + p.y * _cosYaw;
            _groundField.ResolveVentWorldPos(dx, dy, out _ventWorldPositions[v], out _ventSurfaceNormals[v]);
        }

        for (int i = 0; i < _deferredVentEntities.Count; i++)
        {
            var item = _deferredVentEntities[i];
            if (!item.Entity.IsValid) continue;
            var vf = new MatrixFrame(Mat3.Identity, _ventWorldPositions[item.Bucket] + Vec3.Up * item.ZLift);
            item.Entity.SetGlobalFrame(in vf, true);
        }
        _deferredVentEntities.Clear();

        BuildTerrainConformingFissuresAndDecals();
    }

    private void DrapeFissureVertex(Vec3 localPos, Vec3 localNorm, out Vec3 drapedPos, out Vec3 drapedNorm, out float alphaMult)
    {
        float dx = localPos.x * _cosYaw - localPos.y * _sinYaw;
        float dy = localPos.x * _sinYaw + localPos.y * _cosYaw;
        if (_groundField != null)
        {
            _groundField.Sample(dx, dy, out float gZ, out float gValid, out Vec3 gNorm);
            drapedPos = new Vec3(dx, dy, gZ - _position.z) + gNorm * (localPos.z + 0.008f);
            drapedNorm = gNorm;
            alphaMult = Smooth01((gValid - 0.28f) / 0.52f);
        }
        else
        {
            drapedPos = new Vec3(dx, dy, localPos.z + 0.008f);
            drapedNorm = Vec3.Up;
            alphaMult = 1f;
        }
    }

    private void AddScorchBoxDecal(Scene scene, Vec3 worldPos, Vec3 surfNormal, float widthXy, float depthZ, float yawRad, float baseAlpha)
    {
        Material mat = Material.GetFromResource(ScorchDecalMaterial);
        if (mat == null || !mat.IsValid) return;

        Decal decal = Decal.CreateDecal(null);
        if (decal == null || !decal.IsValid) return;

        var ent = SceneEntity.CreateEmpty(scene, isModifiableFromEditor: false, createPhysics: false, callScriptCallbacks: false);
        if (ent == null) return;

        decal.SetMaterial(mat);
        decal.SetVectorArgument(1f, 1f, 0f, 0f);
        decal.SetAlpha(baseAlpha);
        scene.AddDecalInstance(decal, "editor_set", true);
        ent.AddComponent(decal);

        Mat3 rot = CreateGroundRotation(surfNormal);
        rot.RotateAboutUp(yawRad);
        var frame = new MatrixFrame(rot, worldPos);
        var scaleVec = new Vec3(widthXy, widthXy, depthZ);
        frame.Scale(in scaleVec);
        ent.SetGlobalFrame(in frame, true);

        _scorchDecals.Add(new ScorchDecalEntry
        {
            Entity = ent,
            Decal = decal,
            BaseAlpha = baseAlpha,
        });
    }

    private void BuildTerrainConformingFissuresAndDecals()
    {
        var scene = _entity?.Scene;
        if (scene == null) return;

        // Project a central scorch decal and one per vent onto the sampled surface.
        Vec3 centerNorm = _groundField != null ? _groundField.CenterNormal : Vec3.Up;
        float baseYaw = (float)System.Math.Atan2(_sinYaw, _cosYaw);
        AddScorchBoxDecal(scene, _position, centerNorm, _empowered ? 12.6f : 11.2f, 6.0f, baseYaw, _empowered ? 0.92f : 0.82f);
        for (int v = 0; v < 3; v++)
        {
            float vSize = (v == 0 ? 4.6f : 3.8f) * (_empowered ? 1.12f : 1.0f);
            AddScorchBoxDecal(scene, _ventWorldPositions[v], _ventSurfaceNormals[v], vSize, 4.2f, baseYaw + v * 1.15f, 0.90f);
        }

        // The primary material already renders both faces.
        Material lavaBase = Material.GetFromResource("tor_aqshy_shell_mat")
                         ?? Material.GetFromResource("lava_sea_001");
        if (lavaBase != null && lavaBase.IsValid)
        {
            _seamsMesh = TOR_Core.BattleMechanics.VFX.Runelord.WrathFissureLoader.Create(
                    lavaBase,
                    DrapeFissureVertex,
                    maxTriHeightSpan: 0.65f,
                    doubleSided: false);
            if (_seamsMesh != null)
            {
                _seamsEntity = SceneEntity.CreateEmpty(scene, false, false, false);
                _seamsEntity.SetMobility(SceneEntity.Mobility.Dynamic);
                _seamsEntity.AddMesh(_seamsMesh, false);
                var sf = new MatrixFrame(Mat3.Identity, _position);
                _seamsEntity.SetGlobalFrame(in sf, true);
            }
        }
    }

    private void SpawnVentBoulders(int targetVentIdx)
    {
        var scene = _entity?.Scene;
        if (scene == null || !SceneEntity.PrefabExists(SlagBoulderPrefabName)) return;

        int count = _empowered ? 9 : 4;
        int seed = (int)(System.Math.Abs(_position.x * 37f + _position.y * 101f)) + (_empowered ? 911 : 307);
        var rng = new System.Random(seed);

        for (int i = 0; i < count; i++)
        {
            int vIdx = i % 3;
            float launchAt = VentStartTimes[vIdx] + 0.01f + 0.030f * (i / 3);
            float ang = (i * 2.39996f) + ((float)rng.NextDouble() - 0.5f) * 0.55f;
            float radSpeed = (_empowered ? 3.8f : 2.8f) + (float)rng.NextDouble() * (_empowered ? 3.4f : 2.2f);
            float upSpeed = (_empowered ? 10.5f : 8.2f) + (float)rng.NextDouble() * (_empowered ? 4.5f : 2.6f);
            float baseScale = (_empowered ? 0.90f : 0.76f) + (float)rng.NextDouble() * (_empowered ? 0.58f : 0.36f);

            Vec3 scale = new Vec3(
                baseScale * (0.85f + 0.30f * (float)rng.NextDouble()),
                baseScale * (0.85f + 0.30f * (float)rng.NextDouble()),
                baseScale * (0.78f + 0.28f * (float)rng.NextDouble()));

            if (vIdx != targetVentIdx) continue;

            Vec3 ventGround = _ventWorldPositions[vIdx];
            Vec3 startPos = ventGround + Vec3.Up * 0.38f;
            var bEnt = SceneEntity.Instantiate(scene, SlagBoulderPrefabName, new MatrixFrame(Mat3.Identity, startPos), false);
            if (bEnt == null) continue;

            var b = new SlagBoulder
            {
                Entity = bEnt,
                Pos = startPos,
                Vel = new Vec3((float)System.Math.Cos(ang) * radSpeed, (float)System.Math.Sin(ang) * radSpeed, upSpeed),
                RotAngles = new Vec3((float)rng.NextDouble() * 3.14f, (float)rng.NextDouble() * 3.14f, (float)rng.NextDouble() * 3.14f),
                RotVel = new Vec3(
                    ((float)rng.NextDouble() - 0.5f) * 9.5f,
                    ((float)rng.NextDouble() - 0.5f) * 9.5f,
                    ((float)rng.NextDouble() - 0.5f) * 9.5f),
                Scale = scale,
                LaunchAt = launchAt,
                GroundZ = ventGround.z + 0.04f,
            };
            TOR_Core.BattleMechanics.VFX.Ulric.UlricFx.CollectParticles(bEnt.WeakEntity, b.Trail);
            TOR_Core.BattleMechanics.VFX.Ulric.UlricFx.SetEmission(b.Trail, 0f);
            bEnt.SetVisibilityExcludeParents(false);
            _boulders.Add(b);
        }
    }

    public override TickRequirement GetTickRequirement() =>
        _entity != null && _elapsed < _lifetime ? TickRequirement.Tick : TickRequirement.None;

    protected override void OnTick(float dt)
    {
        if (_elapsed >= _lifetime) return;
        _elapsed += dt;
        if (_elapsed >= _lifetime)
        {
            CleanupOwnedVisuals(fadeRoot: true);
            return;
        }

        if (!_groundBuilt)
            BuildDeferredGroundOnTick1();

        // Act II Trigger: Roar SFX at 0.10s + staggered per-vent boulder & spark bursts + Empowered secondary 8m sulfur shockwave at 0.36s
        if (!_erupted && _elapsed >= VentStartTimes[0])
        {
            _erupted = true;
            PlayRoarSound(_position);
        }

        for (int v = 0; v < 3; v++)
        {
            if (!_ventPopped[v] && _elapsed >= VentStartTimes[v])
            {
                _ventPopped[v] = true;
                SpawnVentBoulders(v);
                if (v > 0)
                {
                    Vec3 vWorld = _ventWorldPositions[v] + Vec3.Up * 0.20f;
                    TOR_Core.BattleMechanics.VFX.Ulric.UlricFx.Burst("tor_dw_wrath_forge_sparks", new MatrixFrame(Mat3.Identity, vWorld));
                }
            }

            float vAge = _elapsed - VentStartTimes[v];
            float vMult = 0f;
            if (vAge >= 0f)
            {
                float rampIn = Smooth01(vAge / 0.08f);
                float holdLen = _jetHold * VentStrengths[v];
                float rampOut = vAge <= holdLen ? 1f : (1f - Smooth01((vAge - holdLen) / JetTaper));
                vMult = rampIn * rampOut * (_empowered ? 1.38f : 1.00f) * VentStrengths[v];
            }
            for (int p = 0; p < _ventParticles[v].Count; p++)
                _ventParticles[v][p]?.SetRuntimeEmissionRateMultiplier(vMult);
        }

        if (_empowered && !_secondSulfurPulse && _elapsed >= 0.36f)
        {
            _secondSulfurPulse = true;
            TOR_Core.BattleMechanics.VFX.Ulric.UlricFx.Burst("tor_dw_wrath_sulfur_wave",
                new MatrixFrame(_surfaceRotation, _position + _surfaceRotation.u * 0.30f));
        }

        // Act III Fumarole Linger (0.40s .. _glowHold)
        float fumIn = Smooth01((_elapsed - 0.40f) / 0.45f);
        float fumOut = 1f - Smooth01((_elapsed - (_glowHold - 0.8f)) / 1.6f);
        float fumMult = fumIn * fumOut * (_empowered ? 1.25f : 1.0f);
        for (int i = 0; i < _fumaroleParticles.Count; i++)
            _fumaroleParticles[i]?.SetRuntimeEmissionRateMultiplier(fumMult);

        // Controlled Forge Light (no whiteout: peak ~25 Regular / ~36 Empowered, fading smoothly with magma cooling)
        if (_light != null)
        {
            float peakFlash = (_empowered ? 26f : 18f) * (1f - Smooth01(_elapsed / 0.85f));
            float emberGlow = (_empowered ? 10f : 7.5f) * (1f - Smooth01((_elapsed - 0.5f) / System.Math.Max(1.0f, _glowHold)));
            _light.Intensity = peakFlash + emberGlow;
        }

        UpdateMeshesAndDecals();
        TickSlagBoulders(dt);
    }

    private void UpdateMeshesAndDecals()
    {
        // Magma seams snap open flush on the surface and cool smoothly via RGB + Alpha factor (zero Bayer screen-door dither)
        float heaveUp = Smooth01(_elapsed / 0.08f);
        float glowHeat = 1f - Smooth01((_elapsed - (_glowHold * 0.65f)) / System.Math.Max(0.8f, _lifetime - _glowHold * 0.65f - 0.25f));
        float crackSnap = Smooth01(_elapsed / 0.05f);
        float seamHeat = crackSnap * glowHeat;

        if (_seamsEntity != null && _seamsMesh != null && _seamsEntity.WeakEntity.IsValid)
        {
            bool showSeams = seamHeat > 0.012f;
            _seamsEntity.SetVisibilityExcludeParents(showSeams);
            if (showSeams)
            {
                float zMicro = -0.020f * (1f - heaveUp);
                var sf = new MatrixFrame(Mat3.Identity, _position + Vec3.Up * zMicro);
                _seamsEntity.SetGlobalFrame(in sf, false);
                uint seamCol = new Color(
                    0.22f + 0.78f * seamHeat,
                    0.05f + 0.58f * seamHeat * seamHeat,
                    0.01f + 0.18f * seamHeat * seamHeat * seamHeat,
                    seamHeat).ToUnsignedInteger();
                _seamsMesh.Color = seamCol;
                _seamsEntity.SetFactorColor(seamCol);
            }
        }

        // Projected scorch decals hold through cooling and fade smoothly over final 1.6s
        float scorchIn = Smooth01(_elapsed / 0.10f);
        float scorchOut = 1f - Smooth01((_elapsed - (_lifetime - 1.65f)) / 1.55f);
        float scorchEnv = scorchIn * scorchOut;
        for (int i = 0; i < _scorchDecals.Count; i++)
        {
            var sd = _scorchDecals[i];
            if (sd.Decal != null && sd.Decal.IsValid)
                sd.Decal.SetAlpha(sd.BaseAlpha * scorchEnv);
        }
    }

    private void TickSlagBoulders(float dt)
    {
        var scene = _entity?.Scene;
        for (int i = 0; i < _boulders.Count; i++)
        {
            var b = _boulders[i];
            if (b.Entity == null || !b.Entity.WeakEntity.IsValid) continue;
            if (_elapsed < b.LaunchAt) continue;

            if (!b.Launched)
            {
                b.Launched = true;
                b.Entity.SetVisibilityExcludeParents(true);
                var startFrame = BuildBoulderFrame(b);
                b.Entity.SetGlobalFrame(in startFrame, true);
                TOR_Core.BattleMechanics.VFX.Ulric.UlricFx.SetEmission(b.Trail, 1f);
                continue;
            }

            if (!b.Landed)
            {
                b.Vel.z -= 18.5f * dt;
                b.Pos += b.Vel * dt;
                b.RotAngles += b.RotVel * dt;

                if (b.Vel.z < 0f && scene != null)
                    b.GroundZ = scene.GetGroundHeightAtPosition(b.Pos + Vec3.Up * 0.6f, BodyFlags.CommonCollisionExcludeFlagsForAgent);

                if (b.Pos.z <= b.GroundZ + 0.08f && b.Vel.z < 0f)
                {
                    b.Pos.z = b.GroundZ + 0.05f;
                    b.Landed = true;
                    b.LandedAt = _elapsed;
                    TOR_Core.BattleMechanics.VFX.Ulric.UlricFx.SetEmission(b.Trail, 0f);
                    if (_empowered)
                        TOR_Core.BattleMechanics.VFX.Ulric.UlricFx.Burst("tor_dw_wrath_forge_sparks", new MatrixFrame(Mat3.Identity, b.Pos));
                }

                var nextFrame = BuildBoulderFrame(b);
                // isTeleportation: false so slag_trail inherits real boulder flight velocity!
                b.Entity.SetGlobalFrame(in nextFrame, false);
            }
            else
            {
                float settle = Smooth01((_elapsed - b.LandedAt) / 1.35f);
                if (settle >= 1f)
                {
                    b.Entity.SetVisibilityExcludeParents(false);
                }
                else
                {
                    Vec3 sunkPos = b.Pos - Vec3.Up * (0.28f * settle);
                    Mat3 rot = Mat3.Identity;
                    rot.RotateAboutSide(b.RotAngles.x);
                    rot.RotateAboutForward(b.RotAngles.y);
                    rot.RotateAboutUp(b.RotAngles.z);
                    rot.ApplyScaleLocal(b.Scale * (1f - 0.35f * settle));
                    var lf = new MatrixFrame(rot, sunkPos);
                    b.Entity.SetGlobalFrame(in lf, false);
                }
            }
        }
    }

    private static MatrixFrame BuildBoulderFrame(SlagBoulder b)
    {
        Mat3 rot = Mat3.Identity;
        rot.RotateAboutSide(b.RotAngles.x);
        rot.RotateAboutForward(b.RotAngles.y);
        rot.RotateAboutUp(b.RotAngles.z);
        rot.ApplyScaleLocal(b.Scale);
        return new MatrixFrame(rot, b.Pos);
    }

    private void CleanupOwnedVisuals(bool fadeRoot)
    {
        SetScriptComponentToTick(TickRequirement.None);
        for (int i = 0; i < _allParticles.Count; i++)
        {
            _allParticles[i]?.SetRuntimeEmissionRateMultiplier(0f);
            _allParticles[i]?.SetEnable(false);
        }

        if (_light != null && _entity != null)
        {
            _light.Intensity = 0f;
            _light.SetVisibility(false);
            if (_entity.RemoveComponent(_light)) _light.ManualInvalidate();
            _light = null;
        }

        var mission = Mission.Current;
        bool tearingDown = mission != null && (mission.MissionEnded || mission.IsMissionEnding || mission.MissionIsEnding);

        if (!tearingDown)
        {
            if (_seamsEntity != null && _seamsEntity.WeakEntity.IsValid && _seamsEntity.Scene != null)
            {
                if (_seamsMesh != null) _seamsEntity.RemoveComponentWithMesh(_seamsMesh);
                _seamsEntity.Remove(0);
            }
            for (int i = 0; i < _scorchDecals.Count; i++)
            {
                var sd = _scorchDecals[i];
                if (sd.Entity != null && sd.Entity.WeakEntity.IsValid && sd.Entity.Scene != null)
                    sd.Entity.Remove(0);
            }
            for (int i = 0; i < _boulders.Count; i++)
            {
                var b = _boulders[i];
                for (int t = 0; t < b.Trail.Count; t++) b.Trail[t]?.SetEnable(false);
                if (b.Entity != null && b.Entity.WeakEntity.IsValid && b.Entity.Scene != null)
                    b.Entity.Remove(0);
            }
        }

        _seamsMesh?.ManualInvalidate();
        _seamsMesh = null;
        _seamsEntity = null;
        _deferredVentEntities.Clear();
        _scorchDecals.Clear();
        _boulders.Clear();
        _groundField = null;

        if (fadeRoot && !tearingDown && _entity != null && _entity.WeakEntity.IsValid)
            _entity.FadeOut(0.05f, true);
    }

    protected override void OnRemoved(int removeReason)
    {
        CleanupOwnedVisuals(fadeRoot: false);
        _allParticles.Clear();
        for (int v = 0; v < 3; v++) _ventParticles[v].Clear();
        _fumaroleParticles.Clear();
        _light = null;
        _entity = null;
        base.OnRemoved(removeReason);
    }
}
