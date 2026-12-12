using System;
using System.Collections.Generic;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TOR_Core.AbilitySystem;
using TOR_Core.Audio;
using TOR_Core.BattleMechanics.VFX.Ulric;
using TOR_Core.Extensions;
using TOR_Core.Utilities;
using static TOR_Core.Utilities.TORConstants;
using TOR_Core.BattleMechanics.SFX;

namespace TOR_Core.BattleMechanics.VFX.Runelord
{
    /// <summary>Times Runelord hammer charge and strike visuals; rune gameplay effects stay in their existing consumers.</summary>
    public sealed class RunelordStrikeMissionLogic : MissionLogic
    {
        private const float StrikeProgress = 0.585f;
        private static float Clamp01(float value) => Math.Max(0f, Math.Min(1f, value));
        private const string NormalHammerPrefab = "tor_dw_rune_strike_hammer";
        private const string NormalAnvilPrefab = "tor_dw_rune_strike_anvil";
        private const string OptionalStrikeSound = "runelord_strike_impact";
        private const string StrikeSoundFallback = "lightning_strike";
        private const string OptionalThungniSound = "runelord_wisdom_of_thungni";
        private const string WisdomImpact = "tor_uhit_arc_snap_heavens_storm";
        private const string NormalWindupSound = "event:/mission/combat/swing/med";
        private const string EmpoweredWindupSound = "lightningImpact3";
        private static readonly Vec3 AnvilCrownOffset = new Vec3(-0.013f, 0f, 1.155f);

        private sealed class CastState
        {
            public string RuneId;
            public bool Empowered, WindupPlayed, StrikeTriggered, Coated;

            public bool TryBeginStrike()
            {
                if (StrikeTriggered) return false;
                StrikeTriggered = true;
                return true;
            }
        }

        private sealed class WisdomCoat
        {
            public float ExpiresAt, ImpactUntil, NextImpact;
            public MatrixFrame? PendingImpact;

            public bool CanImpact(float now) => now < ImpactUntil && now >= NextImpact;
        }

        private sealed class TimedStrike
        {
            public GameEntity Entity;
            public Light Light;
            public float ExpiresAt, StartTime, PeakIntensity;
        }

        private readonly UniversalWeaponCoater _coater = new UniversalWeaponCoater();
        private readonly Dictionary<Agent, CastState> _states = new Dictionary<Agent, CastState>();
        private readonly List<Agent> _pendingAgents = new List<Agent>();
        private readonly Dictionary<Agent, WisdomCoat> _wisdomCoats = new Dictionary<Agent, WisdomCoat>();
        private readonly List<Agent> _wisdomCoatScratch = new List<Agent>();
        private readonly List<TimedStrike> _strikes = new List<TimedStrike>();
        private AbilityManagerMissionLogic _abilityManager;
        private ActionIndexCache _castAction = ActionIndexCache.act_none;

        public static RunelordStrikeMissionLogic Current => Mission.Current?.GetMissionBehavior<RunelordStrikeMissionLogic>();

        internal static bool IsRunelordRune(string id) =>
            id == "WrathAndRuin" || id == "OathAndSteel" || id == "HearthAndHome" || id == "RuneOfSpellbreaking";

        public override void AfterStart()
        {
            base.AfterStart();
            WrathFissureLoader.Preload();
            _castAction = ActionIndexCache.Create("act_tor_cast_master_runelord");
            _abilityManager = Mission.GetMissionBehavior<AbilityManagerMissionLogic>();
            if (_abilityManager != null) _abilityManager.OnAbilityCastComplete += OnAbilityCastComplete;
        }

        internal void OnRuneCastStarted(Ability ability, Agent caster)
        {
            if (ability == null || caster == null || !IsRunelordRune(ability.StringID)) return;
            if (_states.TryGetValue(caster, out var previous) && previous.Coated) _coater.DetachAgent(caster);
            var state = new CastState
            {
                RuneId = ability.StringID,
                Empowered = caster.HasAttribute(CharacterAttributes.WISDOM_THUNGNI),
            };
            _states[caster] = state;
            if (!_pendingAgents.Contains(caster)) _pendingAgents.Add(caster);
            // Keep the captured empowerment active until the rune consumer evaluates its actual impact.
            if (state.Empowered && caster.IsMainAgent)
            {
                try { caster.ApplyStatusEffect("thungni_attribute", caster, 2.35f); }
                catch (Exception) { }
            }
        }

        internal void OnRuneCastCancelled(Ability ability, Agent caster)
        {
            if (ability == null || caster == null || !_states.TryGetValue(caster, out var state) || state.RuneId != ability.StringID) return;
            if (state.Coated) _coater.DetachAgent(caster);
            _states.Remove(caster);
            _pendingAgents.Remove(caster);
        }

        private void OnAbilityCastComplete(Ability ability, Agent caster)
        {
            if (ability == null || caster == null || Mission?.Scene == null) return;
            if (ability.StringID == "WisdomOfThungni")
            {
                AbilityManagerMissionLogic.PlayRuneSound(OptionalThungniSound, caster.Position + Vec3.Up);
                float duration = ability.Template != null && ability.Template.Duration > 0f ? ability.Template.Duration : 15f;
                float end = Mission.CurrentTime + duration;
                _wisdomCoats[caster] = new WisdomCoat { ExpiresAt = end, ImpactUntil = end };
                return;
            }
            if (!IsRunelordRune(ability.StringID)) return;
            if (!_states.TryGetValue(caster, out var state))
            {
                state = new CastState { RuneId = ability.StringID, Empowered = caster.HasAttribute(CharacterAttributes.WISDOM_THUNGNI) };
                _states[caster] = state;
            }
            if (!_pendingAgents.Contains(caster) && IsCastActionPlaying(caster)) _pendingAgents.Add(caster);
            // This fallback shares the per-cast latch with the animation path, including early callbacks.
            if (state.TryBeginStrike()) Strike(caster, state.RuneId, state.Empowered, Mission.CurrentTime);
        }

        private static string Theme(string id)
        {
            switch (id)
            {
                case "HearthAndHome": return "hearth";
                case "RuneOfSpellbreaking": return "spellbreak";
                case "WrathAndRuin": return "wrath";
                default: return "gold";
            }
        }

        private static Vec3 EmpoweredColor(string theme)
        {
            switch (theme)
            {
                case "hearth": return new Vec3(0.38f, 0.90f, 1f);
                case "spellbreak": return new Vec3(0.68f, 0.36f, 1f);
                case "wrath": return new Vec3(1f, 0.42f, 0.14f);
                default: return new Vec3(1f, 0.76f, 0.28f);
            }
        }

        private void Strike(Agent caster, string runeId, bool empowered, float now)
        {
            if (caster == null || Mission?.Scene == null) return;
            string theme = Theme(runeId);
            string hammer = empowered ? "tor_dw_emp_" + theme + "_hammer" : NormalHammerPrefab;
            string anvil = empowered ? "tor_dw_emp_" + theme + "_anvil" : NormalAnvilPrefab;
            Vec3 color = empowered ? EmpoweredColor(theme) : new Vec3(0.20f, 0.64f, 1f);

            bool hasTip = TryResolveWeaponTip(caster, out Vec3 tip);
            if (hasTip)
                SpawnStrike(hammer, new MatrixFrame(Mat3.Identity, tip), now, empowered ? 0.85f : 0.65f,
                    empowered ? 1.30f : 1.00f, empowered ? 20f : 14f, color, 0.05f);
            PlaySound(StrikeSoundFallback, hasTip ? tip : caster.Position + Vec3.Up);

            if (TryResolveAnvilCrown(caster, out MatrixFrame crown))
                SpawnStrike(anvil, crown, now, empowered ? 1.20f : 0.95f,
                    empowered ? 5.60f : 4.40f, empowered ? 34f : 24f, color, 0.25f);
        }

        private static bool TryResolveWeaponTip(Agent caster, out Vec3 position)
        {
            position = Vec3.Invalid;
            if (caster == null || !caster.IsActive() || !caster.HasUsableVisuals()) return false;
            float length = 0.48f;
            EquipmentIndex slot = caster.GetPrimaryWieldedItemIndex();
            if (slot < EquipmentIndex.WeaponItemBeginSlot) slot = caster.GetOffhandWieldedItemIndex();
            if (slot >= EquipmentIndex.WeaponItemBeginSlot)
            {
                try
                {
                    var usage = caster.Equipment[slot].CurrentUsageItem;
                    if (usage != null) length = Math.Max(0.34f, usage.WeaponLength * 0.01f - 0.035f);
                    WeakGameEntity weapon = caster.GetWeaponEntityFromEquipmentSlot(slot);
                    if (weapon.IsValid)
                    {
                        float maxZ = float.MinValue;
                        for (int k = 0; k < weapon.MultiMeshComponentCount; k++)
                        {
                            MetaMesh mm = weapon.GetMetaMesh(k);
                            if (mm == null) continue;
                            for (int i = 0; i < mm.MeshCount; i++)
                            {
                                if ((mm.GetLodMaskForMeshAtIndex(i) & 1) == 0) continue;
                                Mesh mesh = mm.GetMeshAtIndex(i);
                                if (mesh == null) continue;
                                Vec3 min = mesh.GetBoundingBoxMin(), max = mesh.GetBoundingBoxMax();
                                MatrixFrame frame = mm.Frame.TransformToParent(mesh.GetLocalFrame());
                                for (int x = 0; x < 2; x++) for (int y = 0; y < 2; y++) for (int z = 0; z < 2; z++)
                                {
                                    Vec3 corner = new Vec3(x == 0 ? min.x : max.x, y == 0 ? min.y : max.y, z == 0 ? min.z : max.z);
                                    maxZ = Math.Max(maxZ, frame.TransformToParent(corner).z);
                                }
                            }
                        }
                        float tipZ = maxZ > 0.12f ? Math.Max(0.26f, maxZ - 0.035f) : length;
                        Vec3 candidate = weapon.GetGlobalFrame().TransformToParent(new Vec3(0f, 0f, tipZ));
                        if (candidate.IsValid && candidate.DistanceSquared(caster.Position) <= 16f) { position = candidate; return true; }
                    }
                }
                catch (Exception) { }
            }
            try
            {
                var visuals = caster.AgentVisuals;
                var monster = caster.Monster;
                if (visuals != null && monster != null && monster.MainHandItemBoneIndex >= 0)
                {
                    MatrixFrame agentFrame = visuals.GetGlobalFrame();
                    MatrixFrame boneFrame = agentFrame.TransformToParent(visuals.GetBoneEntitialFrame(monster.MainHandItemBoneIndex, false));
                    Vec3 candidate = boneFrame.TransformToParent(new Vec3(0f, 0f, length));
                    if (candidate.IsValid && candidate.DistanceSquared(caster.Position) <= 16f) { position = candidate; return true; }
                }
            }
            catch (Exception) { }
            position = caster.Position + caster.Frame.rotation.f.NormalizedCopy() * 0.62f + Vec3.Up * 0.78f;
            return position.IsValid;
        }

        private static bool TryResolveAnvilCrown(Agent caster, out MatrixFrame crown)
        {
            crown = MatrixFrame.Identity;
            var owner = caster?.GetComponent<AbilityComponent>();
            if (owner == null || !owner.IsAnvilPlaced || !owner.PlacedAnvil.IsValid ||
                !owner.PlacedAnvil.IsVisibleIncludeParents()) return false;

            var frame = owner.PlacedAnvil.GetGlobalFrame();
            crown = new MatrixFrame(Upright(frame.rotation.u), frame.TransformToParent(AnvilCrownOffset));
            return true;
        }

        private static Mat3 Upright(Vec3 up)
        {
            if (!up.IsValid || up.LengthSquared < 0.01f || up.z < 0.25f) up = Vec3.Up;
            up.Normalize();
            Mat3 result = Mat3.Identity;
            result.u = up;
            result.s = Vec3.CrossProduct(Vec3.Forward, up).NormalizedCopy();
            result.f = Vec3.CrossProduct(up, result.s);
            return result;
        }

        private void SpawnStrike(string prefab, MatrixFrame frame, float now, float lifetime, float radius, float intensity, Vec3 color, float lightZ)
        {
            if (Mission?.Scene == null || !GameEntity.PrefabExists(prefab)) return;
            GameEntity entity = GameEntity.Instantiate(Mission.Scene, prefab, frame, true);
            if (entity == null) return;
            Light light = Light.CreatePointLight(radius);
            if (light != null)
            {
                light.LightColor = color;
                light.Intensity = intensity;
                light.SetShadowType(Light.ShadowType.NoShadow);
                light.ShadowEnabled = false;
                light.SetLightFlicker(0.24f, 0.11f);
                light.Frame = new MatrixFrame(Mat3.Identity, Vec3.Up * lightZ);
                light.SetVisibility(true);
                entity.AddLight(light);
            }
            _strikes.Add(new TimedStrike { Entity = entity, Light = light, StartTime = now, ExpiresAt = now + lifetime, PeakIntensity = intensity });
        }

        private void PlaySound(string name, Vec3 position)
        {
            if (string.IsNullOrWhiteSpace(name) || Mission?.Scene == null) return;
            if (name == StrikeSoundFallback)
            {
                bool hasCustom = TORAudioManager.ResolveEventId(OptionalStrikeSound) >= 0;
                AbilityManagerMissionLogic.PlayRuneSound(hasCustom ? OptionalStrikeSound : StrikeSoundFallback, position);
                return;
            }
            int id = TORAudioManager.ResolveEventId(name);
            if (id >= 0) Mission.MakeSound(id, position, false, false, -1, -1);
        }

        private bool IsCastActionPlaying(Agent agent) =>
            agent != null && (agent.GetCurrentAction(0) == _castAction || agent.GetCurrentAction(1) == _castAction);

        private void TickCastAnimations(float now)
        {
            if (_castAction == ActionIndexCache.act_none || _pendingAgents.Count == 0) return;
            for (int pendingIndex = _pendingAgents.Count - 1; pendingIndex >= 0; pendingIndex--)
            {
                Agent agent = _pendingAgents[pendingIndex];
                if (agent == null || !agent.IsActive() || agent.Health <= 0f || agent.IsFadingOut() || !agent.HasUsableVisuals())
                {
                    _coater.DetachAgent(agent);
                    _states.Remove(agent);
                    _pendingAgents.RemoveAt(pendingIndex);
                    continue;
                }
                if (!_states.TryGetValue(agent, out var state)) { _pendingAgents.RemoveAt(pendingIndex); continue; }

                int channel = agent.GetCurrentAction(0) == _castAction ? 0 : agent.GetCurrentAction(1) == _castAction ? 1 : -1;
                if (channel < 0)
                {
                    if (state.Coated) _coater.DetachAgent(agent);
                    state.Coated = false;
                    // Retain the per-cast latch until the next cast. Completion can arrive after animation end.
                    _pendingAgents.RemoveAt(pendingIndex);
                    continue;
                }

                float progress = agent.GetCurrentActionProgress(channel);
                if (!state.WindupPlayed && progress >= 0.12f && progress < StrikeProgress)
                {
                    state.WindupPlayed = true;
                    PlaySound(state.Empowered ? EmpoweredWindupSound : NormalWindupSound, agent.Position + Vec3.Up * 1.15f);
                }
                bool wantCoat = progress >= 0.10f && progress < StrikeProgress;
                if (wantCoat)
                {
                    var preset = state.Empowered ? Theme(state.RuneId) switch
                    {
                        "hearth" => WeaponCoatPreset.Hearth,
                        "spellbreak" => WeaponCoatPreset.Spellbreak,
                        "wrath" => WeaponCoatPreset.Wrath,
                        _ => WeaponCoatPreset.Gold
                    } : WeaponCoatPreset.Charge;
                    _coater.SyncAgent(agent, preset, allowLight: agent.IsMainAgent || agent.IsHero);
                    state.Coated = true;
                }
                else if (state.Coated)
                {
                    _coater.DetachAgent(agent);
                    state.Coated = false;
                }

                if (progress >= StrikeProgress && state.TryBeginStrike()) Strike(agent, state.RuneId, state.Empowered, now);
            }
        }

        public override void OnScoreHit(Agent affectedAgent, Agent affectorAgent, WeaponComponentData attackerWeapon,
            bool isBlocked, bool isSiegeEngineHit, in Blow blow, in AttackCollisionData collisionData,
            float damagedHp, float hitDistance, float shotDifficulty)
        {
            if (affectorAgent == null || !_wisdomCoats.TryGetValue(affectorAgent, out var wisdom) ||
                Mission == null || Mission.MissionEnded || Mission.IsMissionEnding || Mission.MissionIsEnding ||
                affectedAgent == null || affectedAgent == affectorAgent || attackerWeapon == null ||
                isSiegeEngineHit || collisionData.IsMissile || !collisionData.IsColliderAgent ||
                (!isBlocked && damagedHp <= 0f) || TORSpellBlowHelper.IsSpellBlow(blow)) return;

            float now = Mission.CurrentTime;
            if (!wisdom.CanImpact(now) || !affectedAgent.IsEnemyOf(affectorAgent) ||
                !_coater.HasCharge(affectorAgent, (EquipmentIndex)blow.WeaponRecord.AffectorWeaponSlotOrMissileIndex)) return;

            Vec3 position = collisionData.CollisionGlobalPosition;
            if (!position.IsValid || position.LengthSquared < 1e-4f) position = affectedAgent.GetChestGlobalPosition();
            Vec3 normal = collisionData.CollisionGlobalNormal;
            if (!normal.IsValid || normal.LengthSquared < 1e-4f) normal = position - affectedAgent.GetChestGlobalPosition();
            var frame = BuildSurfaceBounceFrame(position, normal, collisionData.WeaponBlowDir);
            frame.origin += frame.rotation.u * 0.06f;
            wisdom.PendingImpact = frame;
            wisdom.NextImpact = now + 0.28f;
        }

        private static MatrixFrame BuildSurfaceBounceFrame(Vec3 position, Vec3 normal, Vec3 blowDir)
        {
            Vec3 n = normal;
            if (!n.IsValid || n.LengthSquared < 1e-4f) n = blowDir.IsValid && blowDir.LengthSquared > 1e-4f ? -blowDir : Vec3.Up;
            n.Normalize();
            if (blowDir.IsValid && blowDir.LengthSquared > 1e-4f && Vec3.DotProduct(n, blowDir) > 0.20f) n = -n;
            n = (n + Vec3.Up * 0.22f).NormalizedCopy();
            if (!n.IsValid || n.LengthSquared < 1e-4f) n = Vec3.Up;
            Vec3 axis = Math.Abs(n.z) < 0.92f ? Vec3.Up : Vec3.Forward;
            Vec3 s = Vec3.CrossProduct(axis, n).NormalizedCopy();
            Vec3 f = Vec3.CrossProduct(n, s).NormalizedCopy();
            return new MatrixFrame(new Mat3(s, f, n), position);
        }

        private void TickWisdomCoats(float now)
        {
            var main = Agent.Main;
            if (main != null && main.IsActive() && main.Health > 0f && !main.IsFadingOut() && main.HasUsableVisuals())
            {
                var ability = main.GetComponent<AbilityComponent>()?.CareerAbility;
                bool casting = ability?.StringID == "WisdomOfThungni" && (ability.IsCasting || ability.IsActivationPending);
                if (casting || main.HasAttribute(CharacterAttributes.WISDOM_THUNGNI))
                {
                    float minimum = now + (casting ? 1.5f : 1.15f);
                    if (!_wisdomCoats.TryGetValue(main, out var preview))
                        _wisdomCoats[main] = preview = new WisdomCoat();
                    preview.ExpiresAt = Math.Max(preview.ExpiresAt, minimum);
                }
            }

            if (_wisdomCoats.Count == 0) return;
            _wisdomCoatScratch.Clear();
            foreach (var kv in _wisdomCoats) _wisdomCoatScratch.Add(kv.Key);

            for (int i = 0; i < _wisdomCoatScratch.Count; i++)
            {
                Agent agent = _wisdomCoatScratch[i];
                var wisdom = _wisdomCoats[agent];
                float expiresAt = wisdom.ExpiresAt;
                bool hasRuneCoat = _states.TryGetValue(agent, out var castState) && castState.Coated;

                if (agent == null || !agent.IsActive() || agent.Health <= 0f || agent.IsFadingOut() || !agent.HasUsableVisuals() ||
                    (now >= expiresAt && !agent.HasAttribute(CharacterAttributes.WISDOM_THUNGNI)))
                {
                    _wisdomCoats.Remove(agent);
                    if (!hasRuneCoat && agent != null) _coater.DetachAgent(agent);
                    continue;
                }

                if (wisdom.PendingImpact.HasValue)
                {
                    UlricFx.Burst(WisdomImpact, wisdom.PendingImpact.Value);
                    wisdom.PendingImpact = null;
                }
                if (!hasRuneCoat)
                    _coater.SyncAgent(agent, WeaponCoatPreset.Charge, allowLight: agent.IsMainAgent || agent.IsHero, expectedExpireAt: expiresAt);
            }
            _wisdomCoatScratch.Clear();
        }

        public override void OnPreDisplayMissionTick(float dt)
        {
            if (Mission == null || Mission.MissionEnded || Mission.IsMissionEnding || Mission.MissionIsEnding) return;
            _coater.PreDisplaySync(Mission.CurrentTime);
        }

        public override void OnMissionTick(float dt)
        {
            if (Mission == null || Mission.MissionEnded || Mission.IsMissionEnding || Mission.MissionIsEnding) return;
            float now = Mission.CurrentTime;
            TickCastAnimations(now);
            TickWisdomCoats(now);
            for (int i = _strikes.Count - 1; i >= 0; i--)
            {
                TimedStrike strike = _strikes[i];
                if (now >= strike.ExpiresAt || strike.Entity == null || !strike.Entity.WeakEntity.IsValid)
                {
                    if (strike.Light != null && strike.Entity != null && strike.Entity.WeakEntity.IsValid)
                    {
                        strike.Light.Intensity = 0f;
                        strike.Light.SetVisibility(false);
                        if (strike.Entity.RemoveComponent(strike.Light)) strike.Light.ManualInvalidate();
                    }
                    if (strike.Entity != null && strike.Entity.WeakEntity.IsValid) strike.Entity.FadeOut(0.05f, true);
                    _strikes.RemoveAt(i);
                }
                else if (strike.Light != null)
                {
                    float elapsed = Math.Max(0f, now - strike.StartTime);
                    float attack = Clamp01(elapsed / 0.045f);
                    float decay = Clamp01(1f - elapsed / Math.Max(0.1f, strike.ExpiresAt - strike.StartTime));
                    strike.Light.Intensity = strike.PeakIntensity * attack * decay * decay;
                }
            }
        }

        public override void OnAgentRemoved(Agent affectedAgent, Agent affectorAgent, AgentState agentState, KillingBlow blow)
        {
            if (affectedAgent != null)
            {
                bool hadRuneCoat = _states.TryGetValue(affectedAgent, out var state) && state.Coated;
                bool hadWisdomCoat = _wisdomCoats.Remove(affectedAgent);
                if (hadRuneCoat || hadWisdomCoat) _coater.DetachAgent(affectedAgent);
                _states.Remove(affectedAgent);
                _pendingAgents.Remove(affectedAgent);
            }
            base.OnAgentRemoved(affectedAgent, affectorAgent, agentState, blow);
        }

        protected override void OnEndMission()
        {
            // Release weapon and scene visuals before the engine clears the agents.
            ClearMissionVisuals();
            base.OnEndMission();
        }

        public override void OnRemoveBehavior()
        {
            ClearMissionVisuals();
            base.OnRemoveBehavior();
        }

        private void ClearMissionVisuals()
        {
            if (_abilityManager != null)
            {
                _abilityManager.OnAbilityCastComplete -= OnAbilityCastComplete;
                _abilityManager = null;
            }
            _coater.ClearAll();
            _states.Clear();
            _pendingAgents.Clear();
            _wisdomCoats.Clear();
            _wisdomCoatScratch.Clear();
            foreach (TimedStrike strike in _strikes)
            {
                if (strike.Light != null && strike.Entity != null && strike.Entity.WeakEntity.IsValid)
                {
                    strike.Light.Intensity = 0f;
                    strike.Light.SetVisibility(false);
                    if (strike.Entity.RemoveComponent(strike.Light)) strike.Light.ManualInvalidate();
                }
                if (strike.Entity != null && strike.Entity.WeakEntity.IsValid) strike.Entity.FadeOut(0.05f, true);
            }
            _strikes.Clear();
        }
    }
}
