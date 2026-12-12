using System;
using System.Collections.Generic;
using Stopwatch = System.Diagnostics.Stopwatch;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View;
using TaleWorlds.ScreenSystem;
using TOR_Core.AbilitySystem.Crosshairs;
using TOR_Core.AbilitySystem.Scripts;
using TOR_Core.AbilitySystem.SpellCasting;
using TOR_Core.Audio;
using TOR_Core.Battle.CrosshairMissionBehavior;
using TOR_Core.BattleMechanics.AI.CastingAI.Components;
using TOR_Core.BattleMechanics.Crosshairs;
using TOR_Core.BattleMechanics.DamageSystem;
using TOR_Core.BattleMechanics.StatusEffect;
using TOR_Core.BattleMechanics.TriggeredEffect;
using TOR_Core.CharacterDevelopment;
using TOR_Core.CharacterDevelopment.CareerSystem;
using TOR_Core.Extensions;
using TOR_Core.Extensions.ExtendedInfoSystem;
using TOR_Core.GameManagers;
using TOR_Core.Items;
using TOR_Core.Missions;
using TOR_Core.Quests;
using TOR_Core.Utilities;

namespace TOR_Core.AbilitySystem
{
    public class AbilityManagerMissionLogic : MissionLogic
    {
        private bool _shouldSheathWeapon;
        private readonly List<(SoundEvent Sound, AbilityScript Source, float EndTime, long Deadline)> _timedSpellSounds = [];
        private bool _shouldWieldWeapon;
        private bool _shouldPlayIdleCastStanceAnim;
        private bool _hasInitializedForMainAgent;
        private bool _hasAppliedStartingPerkEffects;
        private static MapEvent _lastCatalystGrantedMapEvent;
        private AbilityModeState _currentState = AbilityModeState.Off;
        private EquipmentIndex _mainHand = EquipmentIndex.None;
        private EquipmentIndex _offHand = EquipmentIndex.None;
        private AbilityComponent _abilityComponent;
        private GameKeyContext _keyContext = HotKeyManager.GetCategory("CombatHotKeyCategory");
        private Dictionary<int, InputKey> _storedKeyboardKeys = [];
        private Dictionary<int, InputKey> _storedControllerKeys = [];
        private static ActionIndexCache? _idleAnimation;
        private ParticleSystem[] _psys = null;
        private GameEntity[] _castStanceParticleEntities = null;
        private Agent _castStanceParticleAgent;
        private readonly string _castingStanceParticleName = "psys_spellcasting_stance";
        private SummonedCombatant _defenderSummoningCombatant;
        private SummonedCombatant _attackerSummoningCombatant;

        private Dictionary<Team, int> _artillerySlots = [];
        private IInputContext MissionInputContext => Mission.InputManager;
        private bool _inputCategoryAdded;
        private int _abilitySelectionMenuId = (int)TorKeyMap.AbilitySelectionMenu;
        private int _quickCastId = (int)TorKeyMap.QuickCast;
        private int _careerAbilityId = (int)TorKeyMap.CareerAbilityCast;
        private int _confirmCastId = (int)GameKeyDefinition.Attack;
        private int _cancelCastId = (int)GameKeyDefinition.Defend;
        private string _showScoreboardId = "HoldShow";
        private AbilityHUDMissionView _abilityView;
        private int _timeRequestID = 1338;
        private float _lastActivationDeltaTime;
        private float _disableCombatActionsDuration = 0.3f;
        private bool _disableCombatActionsAfterCast;
        private float _elapsedTimeSinceLastActivation;
        private bool _wieldOffHandStaff;

        // Spell cast session tracking
        private readonly Dictionary<int, SpellCastSession> _activeSpellSessions = new();
        private readonly List<SpellCastSession> _pendingCollectSessions = new();
        private readonly Queue<QueuedSpellDamage> _queuedSpellDamage = new();
        // RegisterBlow reaches OnAgentHit without the ability-template provenance needed to identify queued spell damage.
        private QueuedSpellDamage? _resolvingSpellDamage;
        private readonly Dictionary<int, int> _queuedSpellDamageCountByCastId = new();
        private readonly Queue<QueuedSpellHealing> _queuedSpellHealing = new();
        private readonly Dictionary<int, int> _queuedSpellHealingCountByCastId = new();
        private readonly Queue<QueuedStatusDotDamage> _queuedStatusDotDamage = new();
        private readonly Dictionary<int, int> _queuedStatusDotDamageCountByCastId = new();
        private readonly Queue<QueuedStatusHealing> _queuedStatusHealing = new();
        private readonly Queue<TriggeredEffectQueueItem> _queuedTriggeredStatusEffects = new();
        private readonly Dictionary<int, List<TriggeredEffectQueueItem>> _triggeredStatusEffectsWaitingForPrimaryHit = new();
        private readonly Dictionary<int, int> _queuedTriggeredStatusEffectCountByCastId = new();
        private readonly Queue<TriggeredEffectQueueItem> _queuedTriggeredCosmetics = new();
        private readonly Dictionary<int, int> _pendingTriggeredEffectPrimaryWork = new();
        private int _nextCastId = 1;
        private int _nextTriggeredEffectResolutionId = 1;
        private int _spellBlowsAppliedThisTick;
        private int _largestQueuedSpellDamageCount;
        private const int ABILITY_WORK_BUDGET_PER_TICK = 12; // for spells, statuses, triggered effects
        private const int SPELL_DAMAGE_QUEUE_LOG_THRESHOLD = 24;
        private const bool ENABLE_LOG_SPELLS = true; //fn

        public delegate void OnHideOutBossFightInit();
        public event OnHideOutBossFightInit OnInitHideOutBossFight;

        /// <summary>
        /// Fires once a cast completes successfully (same site as the Specialize-
        /// Lore quest counter / cast skill XP). Subscribers see the raw
        /// <see cref="Ability"/> and the caster <see cref="Agent"/> and can filter
        /// by whatever criteria they want (ability type, lore, agent team, etc.).
        /// Used by <c>AmbushLoudnessTracker</c> to count non-silent casts as
        /// loudness events during an ambush mission.
        /// </summary>
        public event System.Action<Ability, Agent> OnAbilityCastComplete;
        private static ActionIndexCache IdleAnimation
        {
            get
            {
                if (_idleAnimation == null)
                    _idleAnimation = ActionIndexCache.Create("act_spellcasting_idle");
                return _idleAnimation.Value;
            }
        }

        public AbilityModeState CurrentState => _currentState;

        public bool ShouldSuppressCombatActions => CurrentState == AbilityModeState.Targeting || CurrentState == AbilityModeState.Casting || _disableCombatActionsAfterCast;

        public override void OnBehaviorInitialize()
        {
            base.OnBehaviorInitialize();
            Mission.OnItemPickUp += OnItemPickup;
        }

        public override void OnMissionTick(float dt)
        {
            base.OnMissionTick(dt);
            UpdateTimedSpellSounds();

            //Sly : couldn't find a better event to put this in that would have it be checked just once.
            if (!_inputCategoryAdded && MissionInputContext !=  null)
            {
                (MissionInputContext as InputContext).RegisterHotKeyCategory(HotKeyManager.GetCategory(nameof(TORGameKeyContext)));
                _inputCategoryAdded = true;
            }
        }

        internal static void ApplySoundDistance(SoundEvent sound, float minDistance, float maxDistance)
        {
            if (sound == null || !sound.IsValid || (minDistance <= 0f && maxDistance <= 0f)) return;
            var dist = sound.GetEventMinMaxDistance();
            if (minDistance > 0f) dist.x = minDistance;
            if (maxDistance > 0f) dist.y = maxDistance;
            if (dist.y > 0f && dist.x > dist.y) dist.x = dist.y;
            sound.SetEventMinMaxDistance(dist);
        }

        private float CurrentAudioClock => Mission?.CurrentTime ?? Game.Current.ApplicationTime;

        internal float TrackSpellSound(SoundEvent sound, AbilityScript source, float duration)
        {
            float endTime = CurrentAudioClock + duration;
            _timedSpellSounds.Add((sound, source, endTime, 0));
            return endTime;
        }

        // Ambient rune events loop. Their recorded cutoffs follow real time, even in slow motion.
        internal const string SpellbreakingSoundId = "runelord_rune_of_spellbreaking";

        private static float RuneSoundSeconds(string eventName) => eventName switch
        {
            "runelord_oath_and_steel" => 4.80f,
            HearthAndHomeSoundId => 8.60f,
            SpellbreakingSoundId => 6.80f,
            "runelord_wisdom_of_thungni" => 5.65f,
            "wrath_and_ruin_explosion" => 3.94f,
            "runelord_strike_impact" => 7.90f,
            "lightning_strike" => 8.05f,
            _ => 0f
        };

        internal static void PlayRuneSound(string eventName, Vec3 position)
        {
            var mission = Mission.Current;
            var owner = mission?.GetMissionBehavior<AbilityManagerMissionLogic>();
            if (owner == null || mission.Scene == null || mission.IsMissionEnding || mission.MissionEnded) return;
            if (owner.StartTimedSound(mission.Scene, position, eventName, RuneSoundSeconds(eventName), 0f, 0f, true) < 0f)
                TORCommon.Log("Cannot play rune sound " + eventName, NLog.LogLevel.Warn);
        }

        internal float PlayTimedSpellSound(Scene scene, Vec3 position, string eventName, float duration, float minDistance = 0f, float maxDistance = 0f)
            => StartTimedSound(scene, position, eventName, duration, minDistance, maxDistance, false);

        private float StartTimedSound(Scene scene, Vec3 position, string eventName, float duration, float minDistance, float maxDistance, bool realTime)
        {
            if (scene == null || string.IsNullOrWhiteSpace(eventName) || !(duration > 0f)) return -1f;
            int id = TORAudioManager.ResolveEventId(eventName.Trim());
            if (id < 0) return -1f;
            var sound = SoundEvent.CreateEvent(id, scene);
            if (sound == null || !sound.IsValid) return -1f;
            ApplySoundDistance(sound, minDistance, maxDistance);
            if (sound.PlayInPosition(position))
            {
                if (!realTime) return TrackSpellSound(sound, null, duration);
                long deadline = Stopwatch.GetTimestamp() + (long)Math.Ceiling(duration * (double)Stopwatch.Frequency);
                _timedSpellSounds.Add((sound, null, 0f, deadline));
                return 0f;
            }
            sound.Release();
            return -1f;
        }

        public override void OnClearScene()
        {
            UpdateTimedSpellSounds(stopAll: true);
            base.OnClearScene();
        }

        public override void OnRemoveBehavior()
        {
            UpdateTimedSpellSounds(stopAll: true);
            base.OnRemoveBehavior();
        }

        private void UpdateTimedSpellSounds(bool stopAll = false)
        {
            float now = CurrentAudioClock;
            for (int i = _timedSpellSounds.Count - 1; i >= 0; i--)
            {
                var (sound, source, endTime, deadline) = _timedSpellSounds[i];
                if (sound.IsValid)
                {
                    if (!stopAll && (deadline == 0 ? now < endTime : Stopwatch.GetTimestamp() < deadline))
                    {
                        // After removal the same sound keeps its last world position.
                        if (source != null && source.Ability != null && !source.IsFading && source.GameEntity.IsValid)
                            sound.SetPosition(source.CurrentGlobalPosition);
                        continue;
                    }
                    if (sound.IsPlaying()) sound.Stop();
                    if (sound.IsValid) sound.Release();
                }
                _timedSpellSounds.RemoveAt(i);
            }
        }

        public void InitHideOutBossFight()
        {
            OnInitHideOutBossFight?.Invoke();
        }

        public override void EarlyStart()
        {
            base.EarlyStart();
            _hasAppliedStartingPerkEffects = false;
            OnInitHideOutBossFight = null;
            _abilityView = Mission.Current.GetMissionBehavior<AbilityHUDMissionView>();
            Game.Current.EventManager.RegisterEvent(new Action<MissionPlayerToggledOrderViewEvent>(OnPlayerToggleOrder));
            
            _keyContext.GetGameKey((int)GameKeyDefinition.ViewCharacter).ControllerKey.ChangeKey(InputKey.Invalid); // Unbind ViewCharacter Controller key
        }

        public override void OnPreMissionTick(float dt)
        {
            // Process any pending spell sessions that are ready to collect
            _spellBlowsAppliedThisTick = 0;
            ProcessQueuedAbilityWork();
            ProcessPendingSpellSessions();
            TriggeredEffect.ProcessPendingDisposals(Mission.Current.CurrentTime);

            _elapsedTimeSinceLastActivation += dt;
            if (_disableCombatActionsAfterCast && _elapsedTimeSinceLastActivation > (_lastActivationDeltaTime + _disableCombatActionsDuration))
            {
                _disableCombatActionsAfterCast = false;
            }

            if (!_hasInitializedForMainAgent)
            {
                if (Agent.Main != null)
                {
                    _abilityComponent = Agent.Main.GetComponent<AbilityComponent>();
                    SetUpCastStanceParticles();

                    if (!_hasAppliedStartingPerkEffects)
                    {
                        AddPerkEffectsToStartingWindsOfMagic();//Sly : this tick occurs when deployment begins which ends up allowing things like prayer cooldowns to count down while formations are being rearranged.
                        //OnDeploymentFinished may be useful for applying one-time effects.
                        _hasAppliedStartingPerkEffects = true;
                    }

                    _hasInitializedForMainAgent = true;
                }
            }
            else
            {
                if (_shouldSheathWeapon || _shouldWieldWeapon)
                {
                    UpdateWieldedItems();
                }

                if (IsAbilityModeAvailableForMainAgent())
                {
                    CheckIfMainAgentHasPendingActivation();
                    HandleInput(dt);
                    HandleAnimations();
                }
            }
        }

        private void CacheWieldedItemsForRestore()
        {
            if (_shouldWieldWeapon)
                return;

            _wieldOffHandStaff = false;
            _mainHand = Agent.Main.GetPrimaryWieldedItemIndex();
            _offHand = Agent.Main.GetOffhandWieldedItemIndex();
        }

        internal static bool ShouldKeepOffhandStaffWielded(MissionWeapon offhandWeapon)
        {
            if (offhandWeapon.IsEmpty)
            {
                return false;
            }

            return offhandWeapon.Item.StringId.IndexOf("staff", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        internal static bool IsLevitateWeapon(MissionWeapon weapon)
        {
            if (weapon.IsEmpty)
            {
                return false;
            }

            var itemUsage = weapon.CurrentUsageItem?.ItemUsage;
            return !string.IsNullOrEmpty(itemUsage)
                && itemUsage.StartsWith("tor_levitate_", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsWieldingLevitateWeapon(Agent agent)
        {
            if (agent == null || !agent.IsHuman || agent.HasMount)
            {
                return false;
            }

            return IsLevitateWeapon(agent.WieldedWeapon) || IsLevitateWeapon(agent.WieldedOffhandWeapon);
        }

        public static bool ShouldKeepMainHandForTemplate(AbilityTemplate template)
        {
            if (template == null || template.AbilityType != AbilityType.Spell)
                return false;

            var anim = template.AnimationActionName ?? string.Empty;
            // The rune cast charges the wielded hammer and discharges at its tip.
            if (anim == "act_tor_cast_master_runelord") return true;

            return template.SpellTier <= 1
                && !anim.Contains("missile")
                && !anim.Contains("kamehameha")
                && !anim.Contains("adept")
                && !anim.Contains("master");
        }

        private bool ShouldKeepMainHandForCurrentSpell()
        {
            return ShouldKeepMainHandForTemplate(_abilityComponent?.CurrentAbility?.Template);
        }

        private void EnableTargetingMode()
        {
            CacheWieldedItemsForRestore();
            _currentState = AbilityModeState.Targeting;
            _abilityView.MissionScreen?.UnregisterRadialMenuObject(_abilityView);

            ChangeKeyBindings();
            SlowDownTime(true);
            SwitchOffhandStanceForStaffs();

            if (_abilityComponent.CurrentAbility.Template.AbilityType == AbilityType.Spell ||
                _abilityComponent.CurrentAbility.Template.AbilityType == AbilityType.Prayer)
            {
                _shouldSheathWeapon = true;
                _shouldPlayIdleCastStanceAnim = true;
                var traitcomp = Agent.Main.GetComponent<ItemTraitAgentComponent>();
                traitcomp?.EnableAllParticles(false);

                EnableCastStanceParticles(true);
            }
            else
            {
                _shouldSheathWeapon = false;
                _shouldPlayIdleCastStanceAnim = false;
            }
        }

        private void SwitchOffhandStanceForStaffs()
        {
            _wieldOffHandStaff = ShouldKeepOffhandStaffWielded(Agent.Main.WieldedOffhandWeapon);
            if (IsWieldingLevitateWeapon(Agent.Main))
            {
                _idleAnimation = ActionIndexCache.Create("act_tor_levitate_fireball_charge_01");
            }
            else
            {
                _idleAnimation = _wieldOffHandStaff
                    ? ActionIndexCache.Create("act_ready_continue_throwing_axe_with_handshield")
                    : ActionIndexCache.Create("act_spellcasting_idle");
            }
        }

        private void EnableQuickSelectionMenuMode()
        {
            _currentState = AbilityModeState.AbilitySelectionMenu;
            _abilityView.MissionScreen?.RegisterRadialMenuObject(_abilityView);
            CacheWieldedItemsForRestore();
            ChangeKeyBindings();
            SlowDownTime(true);
        }

        private void SlowDownTime(bool enable)
        {
            bool isSlowTimeActive = Mission.Current.GetRequestedTimeSpeed(_timeRequestID, out _);
            if (isSlowTimeActive && !enable)
            {
                Mission.Current.RemoveTimeSpeedRequest(_timeRequestID);
                return;
            }
            else if (!isSlowTimeActive && enable)
            {
                Mission.TimeSpeedRequest timeRequest = new(0.3f, _timeRequestID);
                _timeRequestID = timeRequest.RequestID;
                Mission.Current.AddTimeSpeedRequest(timeRequest);
            }
        }

        private void DisableAbilityMode(bool isTakingNewWeapon, TextObject errorMessage)
        {
            if (isTakingNewWeapon)
            {
                _mainHand = EquipmentIndex.None;
                _offHand = EquipmentIndex.None;
            }
            // only restore if cast actually changed wield state
            else
            {
                var currentMainHand = Agent.Main?.GetPrimaryWieldedItemIndex() ?? EquipmentIndex.None;
                var currentOffHand = Agent.Main?.GetOffhandWieldedItemIndex() ?? EquipmentIndex.None;

                bool needsMainHandRestore = _mainHand != EquipmentIndex.None && currentMainHand != _mainHand;
                bool needsOffHandRestore = !_wieldOffHandStaff && _offHand != EquipmentIndex.None && currentOffHand != _offHand;

                _shouldWieldWeapon = needsMainHandRestore || needsOffHandRestore;
            }

            if (_currentState == AbilityModeState.Targeting && Agent.Main != null && Agent.Main.IsActive()
                && IsWieldingLevitateWeapon(Agent.Main)
                && _idleAnimation.HasValue && Agent.Main.GetCurrentAction(1) == _idleAnimation.Value)
            {
                Agent.Main.SetActionChannel(1, ActionIndexCache.act_none, ignorePriority: true);
            }

            _shouldPlayIdleCastStanceAnim = false;
            _currentState = AbilityModeState.Off;
            if (_abilityComponent != null) _abilityComponent.LastCastWasQuickCast = false;

            ChangeKeyBindings();
            SlowDownTime(false);
            _abilityView.MissionScreen?.UnregisterRadialMenuObject(_abilityView);
            var traitcomp = Agent.Main.GetComponent<ItemTraitAgentComponent>();
            traitcomp?.EnableAllParticles(true);

            EnableCastStanceParticles(false);
            if (errorMessage != null)
            {
                _abilityView.DisplayErrorMessage(errorMessage.ToString());
            }
        }

        private void ClearMainAgentAbilityStateAfterRemoval()
        {
            _shouldSheathWeapon = false;
            _shouldWieldWeapon = false;
            _shouldPlayIdleCastStanceAnim = false;
            _disableCombatActionsAfterCast = false;
            _elapsedTimeSinceLastActivation = 0f;
            _wieldOffHandStaff = false;
            _mainHand = EquipmentIndex.None;
            _offHand = EquipmentIndex.None;
            _currentState = AbilityModeState.Off;

            if (_abilityComponent != null)
            {
                _abilityComponent.LastCastWasQuickCast = false;
            }

            SlowDownTime(false);
            _abilityView?.MissionScreen?.UnregisterRadialMenuObject(_abilityView);
            RemoveCastStanceParticles();
            BindWeaponKeys();
        }

        internal void OnCastStart(Ability ability, Agent agent)
        {
            if (agent == Agent.Main)
            {
                _currentState = AbilityModeState.Casting;
                SlowDownTime(false);
                _wieldOffHandStaff = ShouldKeepOffhandStaffWielded(agent.WieldedOffhandWeapon);

                if (ability.Template.AbilityType == AbilityType.Spell
                    && !IsLevitateWeapon(agent.WieldedWeapon)
                    && !ShouldKeepMainHandForTemplate(ability.Template)
                    && agent.GetPrimaryWieldedItemIndex() != EquipmentIndex.None)
                {
                    agent.TryToSheathWeaponInHand(Agent.HandIndex.MainHand, Agent.WeaponWieldActionType.Instant);
                }
            }

            if (agent.GetHero().HasAnyCareer())
            {
                var playerHero = agent.GetHero();
                var choices = playerHero.GetAllCareerChoices();

                if (choices.Contains("SecretsOfTheGrailPassive3"))
                {
                    if (ability.Template.AbilityType == AbilityType.Prayer)
                    {
                        var choice = TORCareerChoices.GetChoice("SecretsOfTheGrailPassive3");
                        if (choice != null)
                        {
                            float random = MBRandom.RandomFloatRanged(0, 1);
                            if (random < choice.GetPassiveValue())
                            {
                                playerHero.AddWindsOfMagic(10);
                            }
                        }
                    }
                }
            }
        }

        internal void OnCastComplete(Ability ability, Agent agent)
        {
            // Decrement artillery slots
            if (ability.Template.AbilityEffectType == AbilityEffectType.ArtilleryPlacement)
            {
                if (_artillerySlots.ContainsKey(agent.Team))
                {
                    _artillerySlots[agent.Team]--;
                }
            }

            if (agent == Agent.Main)
            {
                if (CurrentState == AbilityModeState.Casting) DisableAbilityMode(false, null);
                if (Game.Current.GameType is Campaign)
                {
                    var quest = TORQuestHelper.GetCurrentActiveIfExists<SpecializeLoreQuest>();
                    quest?.IncrementCast();
                }
            }

            if (agent.IsHero && Game.Current.GameType is Campaign)
            {
                var hero = agent.GetHero();
                var model = Campaign.Current.Models.GetAbilityModel();
                if (model != null && hero != null)
                {
                    var skill = model.GetRelevantSkillForAbility(ability.Template);
                    if (skill != null) // Career abilities return null - no skill XP for them
                    {
                        var amount = model.GetSkillXpForCastingAbility(ability.Template);
                        hero.AddSkillXp(skill, amount);
                    }
                }
            }

            OnAbilityCastComplete?.Invoke(ability, agent);
        }

        internal void OnCastCancelled(Ability ability, Agent agent)
        {
            if (agent == Agent.Main && CurrentState == AbilityModeState.Casting)
            {
                DisableAbilityMode(false, TORTextHelper.GetTextObject("tor_spell_cast_interrupted", "Spell cast interrupted"));
            }
        }

        private void HandleInput(float dt)
        {
            if (MissionInputContext.IsHotKeyPressed(_showScoreboardId))
                return;
            
            if (_currentState == AbilityModeState.AbilitySelectionMenu || _currentState == AbilityModeState.Targeting)
            {
                if (MissionInputContext.IsGameKeyPressed(_cancelCastId))
                {
                    DisableAbilityMode(false, null);
                    return;
                }
            }

            switch (_currentState)
            {
                case AbilityModeState.Off:
                    {
                        if (MissionInputContext.IsGameKeyPressed(_confirmCastId) || MissionInputContext.IsGameKeyPressed(_cancelCastId))
                        {
                            if (_abilityComponent.CareerAbility != null && _abilityComponent.CareerAbility.IsActive) _abilityComponent.OnInterrupt();
                        }
                        else if (MissionInputContext.IsGameKeyPressed(_abilitySelectionMenuId))
                        {
                            EnableQuickSelectionMenuMode();
                        }
                        else if (MissionInputContext.IsGameKeyPressed(_careerAbilityId))
                        {
                            TextObject disabledReason = new("Error Casting Career Ability");
                            if (_abilityComponent.CareerAbility != null && !_abilityComponent.CareerAbility.IsDisabled(Agent.Main, out disabledReason) && IsSniperScopeDisabled())
                            {
                                _abilityComponent.SelectAbility(_abilityComponent.CareerAbility);
                                if (_abilityComponent.CurrentAbility.RequiresTargeting)
                                {
                                    EnableTargetingMode();
                                }
                                else
                                {
                                    CacheWieldedItemsForRestore();
                                    if (!Agent.Main.TryCastCurrentAbility(out TextObject failureReason))
                                    {
                                        DisableAbilityMode(false, failureReason);
                                    }
                                    else
                                    {
                                        _lastActivationDeltaTime = dt;
                                        _elapsedTimeSinceLastActivation = 0;
                                        _disableCombatActionsAfterCast = true;
                                    }
                                }
                            }
                            else
                            {
                                _abilityView.DisplayErrorMessage(disabledReason.ToString());
                            }
                        }
                        else if (MissionInputContext.IsGameKeyPressed(_quickCastId))
                        {
                            if (_abilityComponent.CurrentAbility != null && !_abilityComponent.CurrentAbility.IsDisabled(Agent.Main, out _) && IsSniperScopeDisabled())
                            {
                                CacheWieldedItemsForRestore();
                                _abilityComponent.LastCastWasQuickCast = true;
                                if (!Agent.Main.TryCastCurrentAbility(out TextObject failureReason))
                                {
                                    DisableAbilityMode(false, failureReason);
                                }
                            }
                        }
                    }
                    break;
                case AbilityModeState.AbilitySelectionMenu:
                    {
                        if (!MissionInputContext.IsGameKeyDown(_abilitySelectionMenuId))
                        {
                            if (_abilityComponent.CurrentAbility.IsDisabled(Agent.Main, out TextObject failureReason))
                            {
                                DisableAbilityMode(false, failureReason);
                                return;
                            }

                            if (_abilityComponent.CurrentAbility.RequiresTargeting)
                            {
                                EnableTargetingMode();
                            }
                            else
                            {
                                CacheWieldedItemsForRestore();
                                if (!Agent.Main.TryCastCurrentAbility(out failureReason))
                                {
                                    DisableAbilityMode(false, failureReason);
                                }
                                else
                                {
                                    _lastActivationDeltaTime = dt;
                                    _elapsedTimeSinceLastActivation = 0;
                                    _disableCombatActionsAfterCast = true;
                                }
                            }
                        }
                    }
                    break;
                case AbilityModeState.Targeting:
                    {
                        if (MissionInputContext.IsGameKeyPressed(_confirmCastId))
                        {
                            bool flag = _abilityComponent.CurrentAbility.Crosshair == null ||
                                        !_abilityComponent.CurrentAbility.Crosshair.IsVisible ||
                                        (_abilityComponent.CurrentAbility.Crosshair.CrosshairType == CrosshairType.SingleTarget &&
                                         !((SingleTargetCrosshair)_abilityComponent.CurrentAbility.Crosshair).IsTargetLocked);
                            if (!flag)
                            {
                                if (!Agent.Main.TryCastCurrentAbility(out TextObject failureReason))
                                {
                                    DisableAbilityMode(false, failureReason);
                                }
                                else
                                {
                                    _lastActivationDeltaTime = dt;
                                    _elapsedTimeSinceLastActivation = 0;
                                    _disableCombatActionsAfterCast = true;
                                }
                            }
                        }
                        else if (MissionInputContext.IsGameKeyPressed(_abilitySelectionMenuId))
                        {
                            EnableQuickSelectionMenuMode();
                        }
                    }
                    break;
                default:
                    break;
            }
        }

        private void CheckIfMainAgentHasPendingActivation()
        {
            if (_abilityComponent?.CurrentAbility != null && _abilityComponent.CurrentAbility.IsActivationPending)
                _abilityComponent.CurrentAbility.ActivateAbility(Agent.Main);
        }

        private void HandleAnimations()
        {
            if (CurrentState != AbilityModeState.Off)
            {
                var action = Agent.Main.GetCurrentAction(1);
                if (CurrentState == AbilityModeState.Targeting && _shouldPlayIdleCastStanceAnim && action != _idleAnimation)
                {
                    Agent.Main.SetActionChannel(1, IdleAnimation);
                }
            }
        }

        private void UpdateWieldedItems()
        {
            if (Agent.Main == null || !Agent.Main.IsActive())
            {
                ClearMainAgentAbilityStateAfterRemoval();
                return;
            }

            if (_currentState == AbilityModeState.Targeting && _shouldSheathWeapon)
            {
                if (!IsLevitateWeapon(Agent.Main.WieldedWeapon) && !ShouldKeepMainHandForCurrentSpell() && Agent.Main.GetPrimaryWieldedItemIndex() != EquipmentIndex.None)
                {
                    Agent.Main.TryToSheathWeaponInHand(Agent.HandIndex.MainHand, Agent.WeaponWieldActionType.WithAnimation);
                    return;
                }

                if (Agent.Main.GetOffhandWieldedItemIndex() != EquipmentIndex.None)
                {
                    if (!IsLevitateWeapon(Agent.Main.WieldedOffhandWeapon) && !ShouldKeepOffhandStaffWielded(Agent.Main.WieldedOffhandWeapon))
                    {
                        Agent.Main.TryToSheathWeaponInHand(Agent.HandIndex.OffHand, Agent.WeaponWieldActionType.WithAnimation);
                        return;
                    }
                }

                _shouldSheathWeapon = false;
            }

            if (_currentState == AbilityModeState.Off && _shouldWieldWeapon)
            {
                if (_disableCombatActionsAfterCast)
                    return;

                var currentMainHand = Agent.Main.GetPrimaryWieldedItemIndex();
                var currentOffhand = Agent.Main.GetOffhandWieldedItemIndex();

                bool isMainHandRestored = _mainHand == EquipmentIndex.None || currentMainHand == _mainHand;
                bool isOffhandRestored = _wieldOffHandStaff || _offHand == EquipmentIndex.None || currentOffhand == _offHand;

                if (isMainHandRestored && isOffhandRestored)
                {
                    _shouldWieldWeapon = false;
                    return;
                }

                if (_mainHand != EquipmentIndex.None && !isMainHandRestored)
                {
                    Agent.Main.TryToWieldWeaponInSlot(_mainHand, Agent.WeaponWieldActionType.WithAnimation, false);
                    return;
                }

                if (!_wieldOffHandStaff && _offHand != EquipmentIndex.None && !isOffhandRestored)
                {
                    Agent.Main.TryToWieldWeaponInSlot(_offHand, Agent.WeaponWieldActionType.WithAnimation, false);
                    return;
                }
            }
        }

        public int GetArtillerySlotsLeftForTeam(Team team)
        {
            if (_artillerySlots.TryGetValue(team, out int slotsLeft))
            {
                return slotsLeft;
            }
            
            return 0;
        }

        //Sly : OnBattleSideSpawned or AfterAddTeam may be relevant replacements if issues are found.
        public override void OnDeploymentFinished()
        {
            InitArtilleryCounts();
            InitSummoningCombatants();
        }

        private void InitArtilleryCounts()
        {
            foreach (var team in Mission.Teams)
            {
                RefreshMaxArtilleryCountForTeam(team);
            }
        }

        private void InitSummoningCombatants()
        {
            foreach (var team in Mission.Teams)
            {
                try
                {
                    if (team.TeamAgents.IsEmpty()) continue;

                    var leader = team.Leader ?? team.TeamAgents.FirstOrDefault();
                    if (leader?.Character == null) continue;

                    if (team.Side == BattleSideEnum.Attacker && _attackerSummoningCombatant == null)
                    {
                        var culture = leader.Character.Culture;
                        // BasicBattleAgentOrigin has no BattleCombatant. agent resolves the mission environment and fallback
                        var battleEnvironment = leader.CurrentBattleEnvironment;
                        _attackerSummoningCombatant = new SummonedCombatant(team, culture, battleEnvironment);
                    }
                    else if (team.Side == BattleSideEnum.Defender && _defenderSummoningCombatant == null)
                    {
                        var culture = leader.Character.Culture;
                        var battleEnvironment = leader.CurrentBattleEnvironment;
                        _defenderSummoningCombatant = new SummonedCombatant(team, culture, battleEnvironment);
                    }
                }
                catch (Exception e)
                {
                    TOR_Core.Utilities.TORCommon.Log(NLog.LogLevel.Error,
                        "[AbilityManager] InitSummoningCombatants team side=" + team.Side
                        + " EXCEPTION: " + e);
                }
            }
        }

        private void RefreshMaxArtilleryCountForTeam(Team team)
        {
            if (team.GeneralAgent == null) return;
            var artillerySlots = team.GeneralAgent.GetOriginMobileParty()?.GetMaxNumberOfArtillery() ?? team.GeneralAgent.GetPlaceableArtilleryCount();
            //The backup agent lookup is to handle the custom battle case where a team is not derived from a party origin.


            if (artillerySlots <= 0) return;

            if (_artillerySlots.ContainsKey(team))
            {
                _artillerySlots[team] = artillerySlots;
            }
            else
            {
                _artillerySlots.Add(team, artillerySlots);
            }
        }

        public override void OnMissionResultReady(MissionResult missionResult)
        {
            if (missionResult.PlayerDefeated || missionResult.PlayerVictory)
            {
                // Finalize all pending spell sessions before battle ends
                FinalizeAllPendingSessions();

                var agents = Mission.Current.Agents;
                foreach (var agent in agents)
                {
                    if (agent.IsMainAgent && agent.IsActive())
                    {
                        DisableAbilityMode(true, null);
                    }

                    var abilityComponent = agent.GetComponent<AbilityComponent>();
                    if (abilityComponent != null)
                    {
                        var abilities = abilityComponent.KnownAbilitySystem;
                        foreach (var ability in abilities)
                        {
                            ability.DeactivateAbility();
                        }
                    }

                    var comp = agent.GetComponent<StatusEffectComponent>();
                    comp?.Dispose();
                }
            }
        }

        protected override void OnEndMission()
        {
            base.OnEndMission();
            UpdateTimedSpellSounds(stopAll: true);
            ClampExceedingWinds();

            BindWeaponKeys();
            Mission.OnItemPickUp -= OnItemPickup;

            RemoveCastStanceParticles();
            _queuedSpellDamage.Clear();
            _queuedSpellDamageCountByCastId.Clear();
            _queuedSpellHealing.Clear();
            _queuedSpellHealingCountByCastId.Clear();
            _queuedStatusDotDamage.Clear();
            _queuedStatusDotDamageCountByCastId.Clear();
            _queuedStatusHealing.Clear();
            _queuedTriggeredStatusEffects.Clear();
            _triggeredStatusEffectsWaitingForPrimaryHit.Clear();
            _queuedTriggeredStatusEffectCountByCastId.Clear();
            _queuedTriggeredCosmetics.Clear();
            _pendingTriggeredEffectPrimaryWork.Clear();

            // Reset Anvil of Doom position for Runelord rune magic
            TriggeredEffect.ClearPendingDisposals(Mission.Current.CurrentTime);
        }

        public override void OnAgentCreated(Agent agent)
        {
            if (!Mission.IsAbilityOrHitScriptMission()) return;
            
            if (agent.IsAbilityUser())
            {
                var abilityComponent = new AbilityComponent(agent);
                agent.AddComponent(abilityComponent);
                if (agent.IsAIControlled && abilityComponent.KnownAbilitySystem.Count > 0)
                {
                    agent.AddComponent(new WizardAIComponent(agent));
                }
            }
        }

        public override void OnAgentRemoved(Agent affectedAgent, Agent affectorAgent, AgentState agentState, KillingBlow blow)
        {
            if (affectedAgent == Agent.Main)
            {
                ClearMainAgentAbilityStateAfterRemoval();
            }

            if (CareerHelper.IsValidCareerMissionInteractionBetweenAgents(affectorAgent, affectedAgent))
            {
                var attackMask = TORDamageHelper.DetermineMask(blow);
                CareerHelper.ApplyCareerAbilityCharge(1, ChargeType.NumberOfKills, attackMask, affectorAgent, affectedAgent);
            }
        }

        public override void OnAgentHit(Agent affectedAgent, Agent affectorAgent, in MissionWeapon affectorWeapon, in Blow blow, in AttackCollisionData attackCollisionData)
        {
            if (CareerHelper.IsValidCareerMissionInteractionBetweenAgents(affectorAgent, affectedAgent))
            {
                var attackMask = TORDamageHelper.DetermineMask(blow);
                if (attackMask != AttackTypeMask.Spell || !IsNecrarchSelfChargeHit(affectorAgent, affectedAgent, attackCollisionData))
                {
                    CareerHelper.ApplyCareerAbilityCharge(blow.InflictedDamage, ChargeType.DamageDone, attackMask, affectorAgent, affectedAgent, attackCollisionData);
                }

                CareerHelper.ApplyCareerAbilityCharge(blow.InflictedDamage, ChargeType.DamageTaken, attackMask, affectorAgent, affectedAgent, attackCollisionData);
            }
        }

        private bool IsNecrarchSelfChargeHit(Agent caster, Agent target, in AttackCollisionData collision)
        {
            if (_resolvingSpellDamage is not { } hit || hit.Caster != caster || hit.Target != target ||
                hit.AbilityTemplate?.AbilityType != AbilityType.CareerAbility || !caster.IsMainAgent ||
                !TORSpellBlowHelper.IsSpellAttack(collision))
                return false;

            return Hero.MainHero.HasCareer(TORCareers.Necrarch) &&
                hit.AbilityTemplate == caster.GetComponent<AbilityComponent>()?.CareerAbility?.Template;
        }

        protected override void OnAgentControllerChanged(Agent agent, AgentControllerType oldController)
        {
            if (agent.Controller == AgentControllerType.Player)
            {
                _hasInitializedForMainAgent = false;
            }
        }

        private bool IsSniperScopeDisabled()
        {
            var behaviour = Mission.Current.GetMissionBehavior<CustomCrosshairMissionBehavior>();
            if (behaviour == null) return true;
            else
            {
                if (behaviour.CurrentCrosshair is SniperScope) return !behaviour.CurrentCrosshair.IsVisible;
                else return true;
            }
        }

        private bool IsAbilityModeAvailableForMainAgent()
        {
            return Agent.Main != null &&
                   Agent.Main.IsActive() &&
                   !ScreenManager.GetMouseVisibility() &&
                   Mission.IsAbilityOrHitScriptMission() &&
                   !Mission.IsInPhotoMode &&
                   !Mission.IsOrderMenuOpen &&
                   _abilityComponent != null &&
                   _abilityComponent.CurrentAbility != null;
        }

        private void EnableCastStanceParticles(bool enable)
        {
            if (_psys != null)
            {
                if (_wieldOffHandStaff)
                {
                    _psys[0].SetEnable(enable);
                    return;
                }
                foreach (var psys in _psys)
                {
                    psys?.SetEnable(enable);
                }
            }
        }

        private void RemoveCastStanceParticles() // cast stance visuals needing entity and bone cleanup

        {
            if (_psys == null)
            {
                return;
            }

            for (int i = 0; i < _psys.Length; i++)
            {
                var particle = _psys[i];
                TORParticleSystem.RemoveParticleFromAgentBone(_castStanceParticleAgent, particle);

                var entity = _castStanceParticleEntities != null && i < _castStanceParticleEntities.Length
                    ? _castStanceParticleEntities[i]
                    : null;

                if (entity == null)
                {
                    continue;
                }

                entity.RemoveAllParticleSystems();
                if (_castStanceParticleAgent == null ||
                    !_castStanceParticleAgent.HasUsableVisuals() ||
                    !_castStanceParticleAgent.TryRemoveChildEntity(entity))
                {
                    entity.Remove(0);
                }
            }

            _psys = null;
            _castStanceParticleEntities = null;
            _castStanceParticleAgent = null;
        }

        /// <remarks>
        /// Sly : There's probably a more elegant way to do this by imposing a filter to the ability mission screen which determines how inputs are interpreted while it's active.
        /// </remarks>
        private void ChangeKeyBindings()
        {
            if (_abilityComponent != null && _currentState != AbilityModeState.Off)
            {
                UnbindWeaponKeys();
            }
            else
            {
                BindWeaponKeys();
            }
        }

        private void BindWeaponKeys()
        {
            RebindBothKeys((int)GameKeyDefinition.EquipPrimaryWeapon);
            RebindBothKeys((int)GameKeyDefinition.EquipSecondaryWeapon);
            RebindBothKeys((int)GameKeyDefinition.EquipWeapon1);
            RebindBothKeys((int)GameKeyDefinition.EquipWeapon2);
            RebindBothKeys((int)GameKeyDefinition.EquipWeapon3);
            RebindBothKeys((int)GameKeyDefinition.EquipWeapon4);
            _storedKeyboardKeys.Clear();
            _storedControllerKeys.Clear();
        }

        private void RebindBothKeys(int gameKey)
        {
            if (_keyContext.GetGameKey(gameKey).KeyboardKey?.InputKey == InputKey.Invalid)
            {
                if (_storedKeyboardKeys.TryGetValue(gameKey, out InputKey keyboardInputKey))
                _keyContext.GetGameKey(gameKey).KeyboardKey.ChangeKey(keyboardInputKey);
            }

            if (_keyContext.GetGameKey(gameKey).ControllerKey?.InputKey == InputKey.Invalid)
            {
                if (_storedControllerKeys.TryGetValue(gameKey, out InputKey controllerInputKey))
                _keyContext.GetGameKey(gameKey).ControllerKey.ChangeKey(controllerInputKey);
            }
        }

        private void UnbindWeaponKeys()
        {
            StoreAndUnbindBothKeys((int)GameKeyDefinition.EquipPrimaryWeapon);
            StoreAndUnbindBothKeys((int)GameKeyDefinition.EquipSecondaryWeapon);
            StoreAndUnbindBothKeys((int)GameKeyDefinition.EquipWeapon1);
            StoreAndUnbindBothKeys((int)GameKeyDefinition.EquipWeapon2);
            StoreAndUnbindBothKeys((int)GameKeyDefinition.EquipWeapon3);
            StoreAndUnbindBothKeys((int)GameKeyDefinition.EquipWeapon4);
        }

        private void StoreAndUnbindBothKeys(int gameKey)
        {
            var key = _keyContext.GetGameKey(gameKey);
            // An action can have no binding object for one input device.
            if (key.KeyboardKey != null)
            {
                // Selection and targeting can both unbind before a single restore.
                if (!_storedKeyboardKeys.ContainsKey(gameKey))
                    _storedKeyboardKeys.Add(gameKey, key.KeyboardKey.InputKey);
                key.KeyboardKey.ChangeKey(InputKey.Invalid);
            }

            if (key.ControllerKey != null)
            {
                if (!_storedControllerKeys.ContainsKey(gameKey))
                    _storedControllerKeys.Add(gameKey, key.ControllerKey.InputKey);
                key.ControllerKey.ChangeKey(InputKey.Invalid);
            }
        }

        private void OnItemPickup(Agent agent, SpawnedItemEntity item)
        {
            if (agent == Agent.Main) DisableAbilityMode(true, null);
        }

        public SummonedCombatant GetSummoningCombatant(Team team)
        {
            // OnFormationTroopsSpawned() isn't always called by missions
            // ex. hideout missions
            // and thus we need to add an extra check to make sure that 
            // summoning combatants are initialized properly.
            if (_attackerSummoningCombatant == null
                || _defenderSummoningCombatant == null)
            {
                InitSummoningCombatants();
            }

            var combatantToReturn =
                (team.Side == BattleSideEnum.Attacker ? _attackerSummoningCombatant
                : team.Side == BattleSideEnum.Defender ? _defenderSummoningCombatant
                : null) ?? throw new NullReferenceException(
                    String.Format("Summoning combatant for team: {0} is null!", team.Side)
                );
            return combatantToReturn;
        }

        private void SetUpCastStanceParticles()
        {
            if (_abilityComponent != null)
            {
                RemoveCastStanceParticles();

                _castStanceParticleAgent = Agent.Main;
                _psys = new ParticleSystem[2];
                _castStanceParticleEntities = new GameEntity[2];
                _psys[0] = TORParticleSystem.ApplyParticleToAgentBone(_castStanceParticleAgent, _castingStanceParticleName, Game.Current.DefaultMonster.MainHandItemBoneIndex, out _castStanceParticleEntities[0]);
                _psys[1] = TORParticleSystem.ApplyParticleToAgentBone(_castStanceParticleAgent, _castingStanceParticleName, Game.Current.DefaultMonster.OffHandItemBoneIndex, out _castStanceParticleEntities[1]);
                EnableCastStanceParticles(false);
            }
        }
        private void ClampExceedingWinds()
        {
            if (Game.Current?.GameType is not Campaign)
            {
                return;
            }

            var roster = Campaign.Current.MainParty.MemberRoster.GetTroopRoster();
            for (int i = 0; i < roster.Count; i++)
            {
                var character = roster[i].Character;
                if (!character.IsHero)
                {
                    continue;
                }

                var info = character.HeroObject.GetExtendedInfo();
                if (info == null)
                {
                    continue;
                }

                var maximumWindsOfMagic = info.MaxWindsOfMagic;
                if (info.GetCustomResourceValue("WindsOfMagic") > maximumWindsOfMagic)
                {
                    info.SetCustomResourceValue("WindsOfMagic", maximumWindsOfMagic);
                }
            }
        }

        private void AddPerkEffectsToStartingWindsOfMagic()
        {
            if (!Mission.IsAbilityOrHitScriptMission()) return;

            if (Game.Current?.GameType is not Campaign) return;

            var mainParty = Campaign.Current.MainParty;

            var currentPlayerMapEvent = MapEvent.PlayerMapEvent;
            bool shouldGrantCatalystForThisMission =
                currentPlayerMapEvent == null ||
                !ReferenceEquals(_lastCatalystGrantedMapEvent, currentPlayerMapEvent);

            // apply to all heroes
            var roster = mainParty.MemberRoster.GetTroopRoster();
            for (int i = 0; i < roster.Count; i++)
            {
                var element = roster[i];
                if (!element.Character.IsHero)
                    continue;

                var hero = element.Character.HeroObject;
                var info = hero.GetExtendedInfo();
                if (info == null)
                    continue;

                if (hero.GetPerkValue(TORPerks.Spellcraft.Improvision) &&
                    info.GetCustomResourceValue("WindsOfMagic") < TORPerks.Spellcraft.Improvision.PrimaryBonus)
                {
                    info.SetCustomResourceValue("WindsOfMagic", TORPerks.Spellcraft.Improvision.PrimaryBonus);
                }

                if (shouldGrantCatalystForThisMission && hero.GetPerkValue(TORPerks.Spellcraft.Catalyst))
                {
                    int magicItemCount = 0;
                    for (int slotIndex = 0; slotIndex < (int)EquipmentIndex.NumEquipmentSetSlots; slotIndex++)
                    {
                        var equipmentElement = hero.BattleEquipment.GetEquipmentFromSlot((EquipmentIndex)slotIndex);
                        var equippedItem = equipmentElement.Item;
                        if (equippedItem != null && equippedItem.IsMagicalItem())
                        {
                            magicItemCount++;
                        }
                    }

                    if (magicItemCount > 0)
                    {
                        info.AddCustomResource(
                            "WindsOfMagic",
                            magicItemCount * TORPerks.Spellcraft.Catalyst.PrimaryBonus,
                            allowWindsOfMagicOverMaximum: true
                        );
                    }
                }
            }

            if (shouldGrantCatalystForThisMission && currentPlayerMapEvent != null)
            {
                _lastCatalystGrantedMapEvent = currentPlayerMapEvent;
            }

            var mainHero = Agent.Main?.GetHero();
            if (mainHero != null && mainHero.HasAnyCareer())
            {
                Agent.Main
                    .GetComponent<AbilityComponent>()?
                    .SetIntialPrayerCoolDown();
            }
        }

        private void OnPlayerToggleOrder(MissionPlayerToggledOrderViewEvent @event)
        {
            if (@event.IsOrderEnabled)
            {
                if (_currentState == AbilityModeState.Targeting || _currentState == AbilityModeState.AbilitySelectionMenu)
                {
                    DisableAbilityMode(false, null);
                }
            }
        }

        public override void OnEarlyAgentRemoved(Agent affectedAgent, Agent affectorAgent, AgentState agentState, KillingBlow blow)
        {
            if (affectedAgent == Agent.Main) SlowDownTime(false);
        }

        /// <summary>
        /// Creates a new spell cast session and returns its CastID.
        /// Called when an ability starts (in AbilityScript.Initialize).
        /// </summary>
        internal bool HasQueuedTriggeredStatusEffects(int castId)
        {
            return castId >= 0 &&
                   _queuedTriggeredStatusEffectCountByCastId.TryGetValue(castId, out var count) &&
                   count > 0;
        }
        public int CreateSpellSession(Agent caster, AbilityTemplate abilityTemplate)
        {
            var castId = _nextCastId++;
            var session = new SpellCastSession(castId, caster, abilityTemplate);
            _activeSpellSessions[castId] = session;
            return castId;
        }
        
        public void BookSpellDamage(int castId, Agent victim, int damageDealt, int damageAbsorbed, DamageType damageType)
        {
            if (_activeSpellSessions.TryGetValue(castId, out var session))
            {
                session.BookDamage(victim, damageDealt, damageAbsorbed, damageType);
                return;
            }

            var pendingSession = _pendingCollectSessions.Find(s => s.CastID == castId);
            pendingSession?.BookDamage(victim, damageDealt, damageAbsorbed, damageType);
        }
        private static bool IsMissionAgentReferenceCurrent(Agent agent)
        {
            var mission = Mission.Current;
            if (mission == null ||
                mission.MissionEnded ||
                mission.IsMissionEnding ||
                mission.MissionIsEnding ||
                agent == null)
            {
                return false;
            }

            return mission.FindAgentWithIndex(agent.Index) == agent;
        }

        private static bool IsLiveMissionAgent(Agent agent, bool requireHuman = false)
        {
            if (!IsMissionAgentReferenceCurrent(agent))
            {
                return false;
            }

            if (requireHuman && !agent.IsHuman)
            {
                return false;
            }

            return agent.IsActive() && agent.Health >= 1f && !agent.IsFadingOut();
        }

        private static bool CanQueueTriggeredStatusTarget(Agent target, Agent applierAgent)
        {
            if (!IsLiveMissionAgent(target, requireHuman: true))
            {
                return false;
            }

            return applierAgent == null || IsMissionAgentReferenceCurrent(applierAgent);
        }

        public int BeginTriggeredEffectResolution()
        {
            return _nextTriggeredEffectResolutionId++;
        }

        public void QueueTriggeredEffectSound(string effectId, string soundEffectId, Vec3 position, int castId)
        {
            QueueTriggeredEffectSound(effectId, soundEffectId, position, castId, null, 0f, 0f, 0f, false);
        }

        internal void QueueTriggeredEffectSound(string effectId, string soundEffectId, Vec3 position, int castId, Agent[] hearthVisualTargets)
        {
            QueueTriggeredEffectSound(effectId, soundEffectId, position, castId, hearthVisualTargets, 0f, 0f, 0f, false);
        }

        internal void QueueTriggeredEffectSound(string effectId, string soundEffectId, Vec3 position, int castId,
            Agent[] hearthVisualTargets, float soundPlaybackDuration, float soundMinDistance, float soundMaxDistance, bool soundIs2D)
        {
            soundEffectId = soundEffectId?.Trim();
            if (string.IsNullOrWhiteSpace(soundEffectId) ||
                soundEffectId.Equals("none", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            _queuedTriggeredCosmetics.Enqueue(TriggeredEffectQueueItem.ForSound(
                effectId, soundEffectId, position, castId, hearthVisualTargets,
                soundPlaybackDuration, soundMinDistance, soundMaxDistance, soundIs2D));
        }

        public void QueueTriggeredEffectVisual(string effectId, string burstPrefab, float fadeOutTime, Vec3 position, Vec3 normal, int castId)
        {
            burstPrefab = burstPrefab?.Trim();
            if (string.IsNullOrWhiteSpace(burstPrefab) ||
                burstPrefab.Equals("none", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            _queuedTriggeredCosmetics.Enqueue(TriggeredEffectQueueItem.ForVisual(effectId, burstPrefab, fadeOutTime, position, normal, castId));
        }

        public void QueueTriggeredStatusEffect(Agent target, StatusEffectTemplate statusEffectTemplate, Agent applierAgent, float duration, bool append, bool isMutated, int castId, int resolutionId = -1)
        {
            if (statusEffectTemplate == null || !CanQueueTriggeredStatusTarget(target, applierAgent))
            {
                return;
            }

            QueueTriggeredStatusEffect(
                TriggeredEffectQueueItem.ForStatus(target, statusEffectTemplate, applierAgent, duration, append, isMutated, stackStatusEffect: false, castId, resolutionId));
        }

        public void QueueTriggeredStatusEffect(Agent target, string effectId, Agent applierAgent, float duration, bool append, bool isMutated, bool stackStatusEffect = false, int castId = -1, int resolutionId = -1)
        {
            effectId = effectId?.Trim();
            if (string.IsNullOrWhiteSpace(effectId) || !CanQueueTriggeredStatusTarget(target, applierAgent))
            {
                return;
            }

            QueueTriggeredStatusEffect(
                TriggeredEffectQueueItem.ForStatus(target, effectId, applierAgent, duration, append, isMutated, stackStatusEffect, castId, resolutionId));
        }

        private void QueueTriggeredStatusEffect(TriggeredEffectQueueItem work)
        {
            TrackTriggeredStatusEffect(work.CastId);

            // status work is processed before damage and heal queues; keep associated status pending until all priority work for this effect is completed
            if (IsTriggeredEffectPrimaryWorkPending(work.ResolutionId))
            {
                if (!_triggeredStatusEffectsWaitingForPrimaryHit.TryGetValue(work.ResolutionId, out var waitingStatusEffects))
                {
                    waitingStatusEffects = new List<TriggeredEffectQueueItem>();
                    _triggeredStatusEffectsWaitingForPrimaryHit.Add(work.ResolutionId, waitingStatusEffects);
                }

                waitingStatusEffects.Add(work);
                return;
            }

            _queuedTriggeredStatusEffects.Enqueue(work);
        }

        public void QueueStatusDotDamage(Agent target, int damage, Vec3 impactPosition, Agent applier, int castId)
        {
            if (damage <= 0 || !IsLiveMissionAgent(target, requireHuman: true))
            {
                return;
            }

            if (applier != null && !IsMissionAgentReferenceCurrent(applier))
            {
                return;
            }

            var statusDotDamage = new QueuedStatusDotDamage(target, damage, impactPosition, applier, castId);

            _queuedStatusDotDamage.Enqueue(statusDotDamage);
            TrackQueuedStatusDotDamage(statusDotDamage.CastId);
        }

        public void QueueStatusHealing(Agent target, int healing)
        {
            if (healing <= 0 || !IsLiveMissionAgent(target))
            {
                return;
            }

            _queuedStatusHealing.Enqueue(new QueuedStatusHealing(target, healing));
        }

        public void ApplySpellHealinginBudget(Agent target, int healing, Agent healer, AbilityTemplate abilityTemplate, int castId, int resolutionId = -1)
        {
            if (healing <= 0)
            {
                return;
            }

            var spellHealing = new QueuedSpellHealing(target, healing, healer, abilityTemplate, castId, resolutionId);
            if (!CanApplyResolvedSpellHealing(spellHealing))
            {
                return;
            }

            EnqueueSpellHealing(spellHealing);
        }

        public void ApplySpellDamageinBudget(Agent target, int damage, Vec3 impactPosition, Agent caster, DamageType damageType, AbilityTemplate abilityTemplate, TriggeredEffectTemplate triggeredEffectTemplate, bool hasShockWave, int castId, int resolutionId = -1, bool bookSpellResult = true)
        {
            if (damage <= 0 ||
                !IsLiveMissionAgent(target, requireHuman: true) ||
                caster == null ||
                !IsMissionAgentReferenceCurrent(caster))
            {
                return;
            }

            EnqueueSpellDamage(new QueuedSpellDamage(target, damage, impactPosition, caster, damageType, abilityTemplate, triggeredEffectTemplate?.StringID, hasShockWave, abilityTemplate != null, castId, resolutionId, bookSpellResult));
        }

        public void QueueOnHitSecondaryDamage(Agent target, int damage, Vec3 impactPosition, Agent source = null, bool originatesFromAbility = false)
        {
            if (damage <= 0 || !IsLiveMissionAgent(target, requireHuman: true))
            {
                return;
            }

            if (source != null && !IsMissionAgentReferenceCurrent(source))
            {
                return;
            }

            EnqueueSpellDamage(new QueuedSpellDamage(target, damage, impactPosition, source, DamageType.Physical, null, null, hasShockWave: false, originatesFromAbility: originatesFromAbility, castId: -1, resolutionId: -1, bookSpellResult: false));
        }

        private void ProcessQueuedAbilityWork()
        {
            // each queued call fully returns through the engine before the next hit or health change begins (inherited from the native kill all implementation; whether this is a good approach remains to be seen)
            if (!HasQueuedGameplayWork())
            {
                while (_spellBlowsAppliedThisTick < ABILITY_WORK_BUDGET_PER_TICK && TryProcessTriggeredEffectCosmetic())
                {
                }

                return;
            }

            if (_queuedTriggeredCosmetics.Count > 0)
            {
                TryProcessTriggeredEffectCosmetic();
            }

            bool processedWork;
            do
            {
                processedWork = false;
                processedWork |= TryProcessTriggeredStatusEffect();
                processedWork |= TryProcessQueuedSpellDamage();
                processedWork |= TryProcessQueuedSpellHealing();
                processedWork |= TryProcessQueuedStatusDotDamage();
                processedWork |= TryProcessQueuedStatusHealing();
            }
            while (processedWork && _spellBlowsAppliedThisTick < ABILITY_WORK_BUDGET_PER_TICK);

            if (!HasQueuedGameplayWork())
            {
                while (_spellBlowsAppliedThisTick < ABILITY_WORK_BUDGET_PER_TICK && TryProcessTriggeredEffectCosmetic())
                {
                }
            }
        }

        private bool TryProcessTriggeredStatusEffect()
        {
            if (_queuedTriggeredStatusEffects.Count == 0 ||
                _spellBlowsAppliedThisTick >= ABILITY_WORK_BUDGET_PER_TICK)
            {
                return false;
            }

            while (_queuedTriggeredStatusEffects.Count > 0)
            {
                var work = _queuedTriggeredStatusEffects.Dequeue();
                if (!CanQueueTriggeredStatusTarget(work.Target, work.ApplierAgent))
                {
                    CompleteTriggeredStatusEffect(work.CastId);
                    continue;
                }

                var budgetBeforeWork = _spellBlowsAppliedThisTick;
                ApplyResolvedTriggeredStatusEffect(work);
                CompleteTriggeredStatusEffect(work.CastId);
                ConsumeQueuedWorkBudgetIfNothingResolved(budgetBeforeWork);
                return true;
            }

            return false;
        }

        private bool TryProcessTriggeredEffectCosmetic()
        {
            if (_queuedTriggeredCosmetics.Count == 0 ||
                _spellBlowsAppliedThisTick >= ABILITY_WORK_BUDGET_PER_TICK)
            {
                return false;
            }

            var budgetBeforeWork = _spellBlowsAppliedThisTick;
            ApplyResolvedTriggeredEffectWork(_queuedTriggeredCosmetics.Dequeue());
            ConsumeQueuedWorkBudgetIfNothingResolved(budgetBeforeWork);
            return true;
        }

        private bool TryProcessQueuedSpellDamage()
        {
            if (_queuedSpellDamage.Count == 0 ||
                _spellBlowsAppliedThisTick >= ABILITY_WORK_BUDGET_PER_TICK)
            {
                return false;
            }

            while (_queuedSpellDamage.Count > 0)
            {
                var spellDamage = _queuedSpellDamage.Dequeue();

                if (!CanApplyResolvedSpellDamage(spellDamage))
                {
                    CompleteQueuedSpellDamage(spellDamage.CastId);
                    CompleteTriggeredEffectPrimaryWork(spellDamage.ResolutionId);
                    continue;
                }

                var budgetBeforeWork = _spellBlowsAppliedThisTick;
                ApplyResolvedSpellDamage(spellDamage);
                CompleteQueuedSpellDamage(spellDamage.CastId);
                CompleteTriggeredEffectPrimaryWork(spellDamage.ResolutionId);
                ConsumeQueuedWorkBudgetIfNothingResolved(budgetBeforeWork);
                return true;
            }

            return false;
        }


        private bool TryProcessQueuedSpellHealing()
        {
            if (_queuedSpellHealing.Count == 0 ||
                _spellBlowsAppliedThisTick >= ABILITY_WORK_BUDGET_PER_TICK)
            {
                return false;
            }

            while (_queuedSpellHealing.Count > 0)
            {
                var spellHealing = _queuedSpellHealing.Dequeue();
                if (!CanApplyResolvedSpellHealing(spellHealing))
                {
                    CompleteQueuedSpellHealing(spellHealing.CastId);
                    CompleteTriggeredEffectPrimaryWork(spellHealing.ResolutionId);
                    continue;
                }

                var budgetBeforeWork = _spellBlowsAppliedThisTick;
                ApplyResolvedSpellHealing(spellHealing);
                CompleteQueuedSpellHealing(spellHealing.CastId);
                CompleteTriggeredEffectPrimaryWork(spellHealing.ResolutionId);
                ConsumeQueuedWorkBudgetIfNothingResolved(budgetBeforeWork);
                return true;
            }

            return false;
        }

        private bool TryProcessQueuedStatusDotDamage()
        {
            if (_queuedStatusDotDamage.Count == 0 ||
                _spellBlowsAppliedThisTick >= ABILITY_WORK_BUDGET_PER_TICK)
            {
                return false;
            }

            while (_queuedStatusDotDamage.Count > 0)
            {
                var statusDotDamage = _queuedStatusDotDamage.Dequeue();

                if (!CanApplyResolvedStatusDotDamage(statusDotDamage))
                {
                    CompleteQueuedStatusDotDamage(statusDotDamage.CastId);
                    continue;
                }

                var budgetBeforeWork = _spellBlowsAppliedThisTick;
                ApplyResolvedStatusDotDamage(statusDotDamage);
                CompleteQueuedStatusDotDamage(statusDotDamage.CastId);
                ConsumeQueuedWorkBudgetIfNothingResolved(budgetBeforeWork);
                return true;
            }

            return false;
        }

        private bool TryProcessQueuedStatusHealing()
        {
            if (_queuedStatusHealing.Count == 0 ||
                _spellBlowsAppliedThisTick >= ABILITY_WORK_BUDGET_PER_TICK)
            {
                return false;
            }

            while (_queuedStatusHealing.Count > 0)
            {
                var statusHealing = _queuedStatusHealing.Dequeue();
                if (!CanApplyResolvedStatusHealing(statusHealing))
                {
                    continue;
                }

                var budgetBeforeWork = _spellBlowsAppliedThisTick;
                ApplyResolvedStatusHealing(statusHealing);
                ConsumeQueuedWorkBudgetIfNothingResolved(budgetBeforeWork);
                return true;
            }

            return false;
        }

        private void ConsumeQueuedWorkBudgetIfNothingResolved(int budgetBeforeWork)
        {
            if (_spellBlowsAppliedThisTick == budgetBeforeWork)
            {
                _spellBlowsAppliedThisTick++;
            }
        }

        private void ApplyResolvedSpellDamage(QueuedSpellDamage spellDamage)
        {
            if (!CanApplyResolvedSpellDamage(spellDamage))
            {
                return;
            }

            var previousSpellDamage = _resolvingSpellDamage;
            _resolvingSpellDamage = spellDamage;
            try
            {
                spellDamage.Target.ApplyDamage(
                    spellDamage.Damage,
                    spellDamage.ImpactPosition,
                    spellDamage.Caster,
                    doBlow: true,
                    hasShockWave: spellDamage.HasShockWave,
                    originatesFromAbility: spellDamage.OriginatesFromAbility);
            }
            finally
            {
                _resolvingSpellDamage = previousSpellDamage;
            }

            _spellBlowsAppliedThisTick++;

            if (!spellDamage.BookSpellResult || spellDamage.CastId < 0)
            {
                return;
            }

            BookSpellDamage(spellDamage.CastId, spellDamage.Target, spellDamage.Damage, 0, spellDamage.DamageType);

            if (spellDamage.Target.Health <= 0 ||
                spellDamage.Target.State == AgentState.Killed ||
                spellDamage.Target.State == AgentState.Unconscious)
            {
                BookSpellKill(spellDamage.CastId, spellDamage.Target);
            }
        }

        private void ApplyResolvedSpellHealing(QueuedSpellHealing spellHealing)
        {
            if (!CanApplyResolvedSpellHealing(spellHealing))
            {
                return;
            }

            spellHealing.Target.Heal(spellHealing.Healing);
            _spellBlowsAppliedThisTick++;

            if (spellHealing.CastId >= 0)
            {
                BookSpellHealing(spellHealing.CastId, spellHealing.Target, spellHealing.Healing);
            }
        }

        private void ApplyResolvedStatusDotDamage(QueuedStatusDotDamage statusDotDamage)
        {
            if (!CanApplyResolvedStatusDotDamage(statusDotDamage))
            {
                return;
            }

            statusDotDamage.Target.ApplyDamage(statusDotDamage.Damage, statusDotDamage.ImpactPosition, statusDotDamage.Applier, doBlow: false, hasShockWave: false);
            _spellBlowsAppliedThisTick++;

            if (statusDotDamage.CastId < 0)
            {
                return;
            }

            if (statusDotDamage.Target.Health <= 0 ||
                statusDotDamage.Target.State == AgentState.Killed ||
                statusDotDamage.Target.State == AgentState.Unconscious)
            {
                BookSpellKill(statusDotDamage.CastId, statusDotDamage.Target);
            }
        }

        private void ApplyResolvedStatusHealing(QueuedStatusHealing statusHealing)
        {
            if (!CanApplyResolvedStatusHealing(statusHealing))
            {
                return;
            }

            statusHealing.Target.Heal(statusHealing.Healing);
            _spellBlowsAppliedThisTick++;
        }

        private void ApplyResolvedTriggeredEffectWork(TriggeredEffectQueueItem work)
        {
            if (Mission.Current == null || Mission.Current.MissionEnded || Mission.Current.IsMissionEnding || Mission.Current.MissionIsEnding)
            {
                return;
            }

            switch (work.Kind)
            {
                case TriggeredEffectQueueItemKind.Sound:
                    ApplyResolvedTriggeredSound(work);
                    break;
                case TriggeredEffectQueueItemKind.Visual:
                    ApplyResolvedTriggeredVisual(work);
                    break;
            }
        }

        private void ApplyResolvedTriggeredSound(TriggeredEffectQueueItem work)
        {
            if (work.SoundEffectId == HearthAndHomeSoundId)
            {
                PlayHearthAndHomeSound(work.Position, work.HearthVisualTargets);
                _spellBlowsAppliedThisTick++;
                return;
            }

            if (work.SoundEffectId == SpellbreakingSoundId)
            {
                PlayRuneSound(work.SoundEffectId, work.Position);
                _spellBlowsAppliedThisTick++;
                return;
            }

            var soundIndex = TORAudioManager.ResolveEventId(work.SoundEffectId);
            if (soundIndex < 0)
            {
                TORCommon.Log(
                    "missing triggered effect sound" + " | effect=" + work.EffectId + " | sound=" + work.SoundEffectId,
                    NLog.LogLevel.Warn);

                return;
            }

            if (work.SoundIs2D)
            {
                SoundEvent.PlaySound2D(soundIndex);
            }
            else if (work.SoundPlaybackDuration > 0f || work.SoundMinDistance > 0f || work.SoundMaxDistance > 0f)
            {
                var sound = SoundEvent.CreateEvent(soundIndex, Mission.Current.Scene);
                if (sound != null && sound.IsValid)
                {
                    ApplySoundDistance(sound, work.SoundMinDistance, work.SoundMaxDistance);
                    if (sound.PlayInPosition(work.Position))
                    {
                        float trackSeconds = work.SoundPlaybackDuration > 0f ? work.SoundPlaybackDuration : 10f;
                        TrackSpellSound(sound, null, trackSeconds);
                    }
                    else
                    {
                        sound.Release();
                    }
                }
            }
            else
            {
                Mission.Current.MakeSound(soundIndex, work.Position, soundCanBePredicted: false, isReliable: false, relatedAgent1: -1, relatedAgent2: -1);
            }
            _spellBlowsAppliedThisTick++;
        }

        internal const string HearthAndHomeSoundId = "runelord_hearth_and_home";

        internal static void PlayHearthAndHomeSound(Vec3 position, IEnumerable<Agent> visualTargets)
        {
            var mission = Mission.Current;
            if (mission?.Scene == null) return;

            PlayRuneSound(HearthAndHomeSoundId, position);
            var startTime = mission.CurrentTime;

            // Start the envelope when the queued audio is consumed, not earlier when the cast is resolved.
            if (visualTargets == null) return;
            foreach (var target in visualTargets)
            {
                if (IsLiveMissionAgent(target, requireHuman: true))
                    target.GetComponent<StatusEffectComponent>()?.StartHearthAndHomeVisual(startTime);
            }
        }

        private static readonly HashSet<string> _missingTriggeredBurstPrefabs = new(StringComparer.OrdinalIgnoreCase);

        internal static GameEntity CreateTriggeredBurstCarrier(Scene scene, string burst)
        {
            if (scene == null || string.IsNullOrWhiteSpace(burst)) return null;
            burst = burst.Trim();
            const string prefabPrefix = "prefab:";
            if (!burst.StartsWith(prefabPrefix, StringComparison.OrdinalIgnoreCase))
            {
                var particleCarrier = GameEntity.CreateEmpty(scene);
                MatrixFrame frame = MatrixFrame.Identity;
                ParticleSystem.CreateParticleSystemAttachedToEntity(burst, particleCarrier, ref frame);
                return particleCarrier;
            }

            var prefabName = burst.Substring(prefabPrefix.Length).Trim();
            if (prefabName.Length == 0 || !GameEntity.PrefabExists(prefabName))
            {
                if (_missingTriggeredBurstPrefabs.Add(prefabName))
                    TORCommon.Log("Triggered effect burst prefab not found: " + burst, NLog.LogLevel.Warn);
                return null;
            }

            return GameEntity.Instantiate(scene, prefabName, false, false);
        }

        internal static void SpawnTriggeredBurst(Scene scene, string burst, Vec3 position, Vec3 normal, float fadeTime)
        {
            var effect = CreateTriggeredBurstCarrier(scene, burst);
            if (effect == null) return;
            var effectForward = normal;
            if (Math.Abs(effectForward.x) + Math.Abs(effectForward.y) + Math.Abs(effectForward.z) < 0.0001f)
            {
                effectForward = Vec3.Forward;
            }

            var globalFrame = new MatrixFrame(Mat3.CreateMat3WithForward(in effectForward), position);
            effect.SetGlobalFrame(globalFrame);
            effect.FadeOut(fadeTime, true);
        }

        private void ApplyResolvedTriggeredVisual(TriggeredEffectQueueItem work)
        {
            SpawnTriggeredBurst(Mission.Current.Scene, work.BurstParticleEffectPrefab, work.Position, work.Normal, work.FadeOutTime);
            _spellBlowsAppliedThisTick++;
        }

        private void ApplyResolvedTriggeredStatusEffect(TriggeredEffectQueueItem work)
        {
            if (!CanQueueTriggeredStatusTarget(work.Target, work.ApplierAgent))
            {
                return;
            }

            bool applied = TORMissionHelper.ApplyStatusEffectToAgent(work.Target, work.StatusEffectId, work.ApplierAgent, work.StatusEffectDuration, work.AppendStatusEffect, work.IsMutatedStatusEffect, work.StackStatusEffect, work.CastId);
            if (!applied)
            {
                return;
            }

            _spellBlowsAppliedThisTick++;
            BookResolvedTriggeredStatusEffect(work);
        }

        private void BookResolvedTriggeredStatusEffect(TriggeredEffectQueueItem work)
        {
            if (work.CastId < 0 || work.StatusEffectTemplate == null)
            {
                return;
            }

            BookSpellStatusEffect(work.CastId, work.Target);

            int expectedTicks = (int)work.StatusEffectDuration;
            int expectedValuePerTarget = (int)(expectedTicks * work.StatusEffectTemplate.BaseEffectValue);

            if (work.StatusEffectTemplate.Type == StatusEffectTemplate.EffectType.DamageOverTime)
            {
                BookSpellDamage(work.CastId, work.Target, expectedValuePerTarget, 0, work.StatusEffectTemplate.DamageType);
            }
            else if (work.StatusEffectTemplate.Type == StatusEffectTemplate.EffectType.HealthOverTime)
            {
                BookSpellHealing(work.CastId, work.Target, expectedValuePerTarget);
            }

            ExtendSessionCollectTime(work.CastId, work.StatusEffectDuration);
        }

        private static bool CanApplyResolvedSpellDamage(QueuedSpellDamage spellDamage)
        {
            if (!IsLiveMissionAgent(spellDamage.Target, requireHuman: true))
            {
                return false;
            }

            return spellDamage.Caster == null || IsMissionAgentReferenceCurrent(spellDamage.Caster);
        }

        private static bool CanApplyResolvedSpellHealing(QueuedSpellHealing spellHealing)
        {
            if (!IsLiveMissionAgent(spellHealing.Target))
            {
                return false;
            }

            return spellHealing.Healer == null || IsMissionAgentReferenceCurrent(spellHealing.Healer);
        }

        private static bool CanApplyResolvedStatusDotDamage(QueuedStatusDotDamage statusDotDamage)
        {
            if (!IsLiveMissionAgent(statusDotDamage.Target, requireHuman: true))
            {
                return false;
            }

            return statusDotDamage.Applier == null || IsMissionAgentReferenceCurrent(statusDotDamage.Applier);
        }

        private static bool CanApplyResolvedStatusHealing(QueuedStatusHealing statusHealing)
        {
            return IsLiveMissionAgent(statusHealing.Target);
        }

        private void EnqueueSpellDamage(QueuedSpellDamage spellDamage)
        {
            _queuedSpellDamage.Enqueue(spellDamage);
            TrackQueuedSpellDamage(spellDamage.CastId);
            TrackTriggeredEffectPrimaryWork(spellDamage.ResolutionId);

            if (spellDamage.AbilityTemplate != null || !string.IsNullOrWhiteSpace(spellDamage.TriggeredEffectId))
            {
                LogSpellDamageQueueSpike(spellDamage);
            }
        }

        private void EnqueueSpellHealing(QueuedSpellHealing spellHealing)
        {
            _queuedSpellHealing.Enqueue(spellHealing);
            TrackQueuedSpellHealing(spellHealing.CastId);
            TrackTriggeredEffectPrimaryWork(spellHealing.ResolutionId);
        }

        private bool HasQueuedGameplayWork()
        {
            return _queuedTriggeredStatusEffects.Count > 0 ||
                   _queuedSpellDamage.Count > 0 ||
                   _queuedSpellHealing.Count > 0 ||
                   _queuedStatusDotDamage.Count > 0 ||
                   _queuedStatusHealing.Count > 0;
        }

        private void TrackQueuedSpellDamage(int castId)
        {
            if (castId < 0)
            {
                return;
            }

            _queuedSpellDamageCountByCastId.TryGetValue(castId, out var count);
            _queuedSpellDamageCountByCastId[castId] = count + 1;
        }

        private void TrackQueuedSpellHealing(int castId)
        {
            if (castId < 0)
            {
                return;
            }

            _queuedSpellHealingCountByCastId.TryGetValue(castId, out var count);
            _queuedSpellHealingCountByCastId[castId] = count + 1;
        }

        private void CompleteQueuedSpellHealing(int castId)
        {
            if (castId < 0 || !_queuedSpellHealingCountByCastId.TryGetValue(castId, out var count))
            {
                return;
            }

            if (count <= 1)
            {
                _queuedSpellHealingCountByCastId.Remove(castId);
                return;
            }

            _queuedSpellHealingCountByCastId[castId] = count - 1;
        }

        private void TrackQueuedStatusDotDamage(int castId)
        {
            if (castId < 0)
            {
                return;
            }

            _queuedStatusDotDamageCountByCastId.TryGetValue(castId, out var count);
            _queuedStatusDotDamageCountByCastId[castId] = count + 1;
        }

        private void CompleteQueuedStatusDotDamage(int castId)
        {
            if (castId < 0 || !_queuedStatusDotDamageCountByCastId.TryGetValue(castId, out var count))
            {
                return;
            }

            if (count <= 1)
            {
                _queuedStatusDotDamageCountByCastId.Remove(castId);
                return;
            }

            _queuedStatusDotDamageCountByCastId[castId] = count - 1;
        }

        private void TrackTriggeredStatusEffect(int castId)
        {
            if (castId < 0)
            {
                return;
            }

            _queuedTriggeredStatusEffectCountByCastId.TryGetValue(castId, out var count);
            _queuedTriggeredStatusEffectCountByCastId[castId] = count + 1;
        }

        private void CompleteTriggeredStatusEffect(int castId)
        {
            if (castId < 0 || !_queuedTriggeredStatusEffectCountByCastId.TryGetValue(castId, out var count))
            {
                return;
            }

            if (count <= 1)
            {
                _queuedTriggeredStatusEffectCountByCastId.Remove(castId);
                return;
            }

            _queuedTriggeredStatusEffectCountByCastId[castId] = count - 1;
        }

        private void CompleteQueuedSpellDamage(int castId)
        {
            if (castId < 0 || !_queuedSpellDamageCountByCastId.TryGetValue(castId, out var count))
            {
                return;
            }

            if (count <= 1)
            {
                _queuedSpellDamageCountByCastId.Remove(castId);
                return;
            }

            _queuedSpellDamageCountByCastId[castId] = count - 1;
        }

        private void TrackTriggeredEffectPrimaryWork(int resolutionId)
        {
            if (resolutionId < 0)
            {
                return;
            }

            _pendingTriggeredEffectPrimaryWork.TryGetValue(resolutionId, out var count);
            _pendingTriggeredEffectPrimaryWork[resolutionId] = count + 1;
        }

        private void CompleteTriggeredEffectPrimaryWork(int resolutionId)
        {
            if (resolutionId < 0 || !_pendingTriggeredEffectPrimaryWork.TryGetValue(resolutionId, out var count))
            {
                return;
            }

            if (count <= 1)
            {
                _pendingTriggeredEffectPrimaryWork.Remove(resolutionId);

                if (_triggeredStatusEffectsWaitingForPrimaryHit.TryGetValue(resolutionId, out var waitingStatusEffects))
                {
                    foreach (var statusEffect in waitingStatusEffects)
                    {
                        _queuedTriggeredStatusEffects.Enqueue(statusEffect);
                    }

                    _triggeredStatusEffectsWaitingForPrimaryHit.Remove(resolutionId);
                }

                return;
            }

            _pendingTriggeredEffectPrimaryWork[resolutionId] = count - 1;
        }

        private bool IsTriggeredEffectPrimaryWorkPending(int resolutionId)
        {
            return resolutionId >= 0 &&
                   _pendingTriggeredEffectPrimaryWork.TryGetValue(resolutionId, out var count) &&
                   count > 0;
        }

        private bool HasQueuedAbilityCast(int castId)
        {
            if (castId < 0)
            {
                return false;
            }

            return _queuedSpellDamageCountByCastId.TryGetValue(castId, out var spellDamageCount) && spellDamageCount > 0 ||
                   _queuedSpellHealingCountByCastId.TryGetValue(castId, out var spellHealingCount) && spellHealingCount > 0 ||
                   _queuedStatusDotDamageCountByCastId.TryGetValue(castId, out var statusDotDamageCount) && statusDotDamageCount > 0 ||
                   _queuedTriggeredStatusEffectCountByCastId.TryGetValue(castId, out var triggeredStatusCount) && triggeredStatusCount > 0;
        }

        private enum TriggeredEffectQueueItemKind { Sound, Visual, Status }

        private readonly struct QueuedSpellHealing
        {
            public QueuedSpellHealing(Agent target, int healing, Agent healer, AbilityTemplate abilityTemplate, int castId, int resolutionId)
            {
                Target = target;
                Healing = healing;
                Healer = healer;
                AbilityTemplate = abilityTemplate;
                CastId = castId;
                ResolutionId = resolutionId;
            }

            public Agent Target { get; }
            public int Healing { get; }
            public Agent Healer { get; }
            public AbilityTemplate AbilityTemplate { get; }
            public int CastId { get; }
            public int ResolutionId { get; }
        }

        private readonly struct QueuedStatusDotDamage
        {
            public QueuedStatusDotDamage(Agent target, int damage, Vec3 impactPosition, Agent applier, int castId)
            {
                Target = target;
                Damage = damage;
                ImpactPosition = impactPosition;
                Applier = applier;
                CastId = castId;
            }

            public Agent Target { get; }
            public int Damage { get; }
            public Vec3 ImpactPosition { get; }
            public Agent Applier { get; }
            public int CastId { get; }
        }

        private readonly struct QueuedStatusHealing
        {
            public QueuedStatusHealing(Agent target, int healing)
            {
                Target = target;
                Healing = healing;
            }

            public Agent Target { get; }
            public int Healing { get; }
        }

        private readonly struct TriggeredEffectQueueItem
        {
            private TriggeredEffectQueueItem(TriggeredEffectQueueItemKind kind, string effectId, string soundEffectId, string burstParticleEffectPrefab,
                Vec3 position, Vec3 normal, float fadeOutTime, Agent target, string statusEffectId, StatusEffectTemplate statusEffectTemplate, Agent applierAgent, float statusEffectDuration,
                bool appendStatusEffect, bool isMutatedStatusEffect, bool stackStatusEffect, int castId, int resolutionId, Agent[] hearthVisualTargets = null,
                float soundPlaybackDuration = 0f, float soundMinDistance = 0f, float soundMaxDistance = 0f, bool soundIs2D = false)
            {
                Kind = kind;
                EffectId = effectId;
                SoundEffectId = soundEffectId;
                BurstParticleEffectPrefab = burstParticleEffectPrefab;
                Position = position;
                Normal = normal;
                FadeOutTime = fadeOutTime;
                Target = target;
                StatusEffectId = statusEffectId;
                StatusEffectTemplate = statusEffectTemplate;
                ApplierAgent = applierAgent;
                StatusEffectDuration = statusEffectDuration;
                AppendStatusEffect = appendStatusEffect;
                IsMutatedStatusEffect = isMutatedStatusEffect;
                StackStatusEffect = stackStatusEffect;
                CastId = castId;
                ResolutionId = resolutionId;
                HearthVisualTargets = hearthVisualTargets;
                SoundPlaybackDuration = soundPlaybackDuration;
                SoundMinDistance = soundMinDistance;
                SoundMaxDistance = soundMaxDistance;
                SoundIs2D = soundIs2D;
            }

            public TriggeredEffectQueueItemKind Kind { get; }
            public string EffectId { get; }
            public string SoundEffectId { get; }
            public string BurstParticleEffectPrefab { get; }
            public Vec3 Position { get; }
            public Vec3 Normal { get; }
            public float FadeOutTime { get; }
            public Agent Target { get; }
            public string StatusEffectId { get; }
            public StatusEffectTemplate StatusEffectTemplate { get; }
            public Agent ApplierAgent { get; }
            public float StatusEffectDuration { get; }
            public bool AppendStatusEffect { get; }
            public bool IsMutatedStatusEffect { get; }
            public bool StackStatusEffect { get; }
            public int CastId { get; }
            public int ResolutionId { get; }

            public Agent[] HearthVisualTargets { get; }
            public float SoundPlaybackDuration { get; }
            public float SoundMinDistance { get; }
            public float SoundMaxDistance { get; }
            public bool SoundIs2D { get; }

            public static TriggeredEffectQueueItem ForSound(string effectId, string soundEffectId, Vec3 position, int castId,
                Agent[] hearthVisualTargets, float soundPlaybackDuration = 0f, float soundMinDistance = 0f, float soundMaxDistance = 0f, bool soundIs2D = false)
            {
                return new TriggeredEffectQueueItem(TriggeredEffectQueueItemKind.Sound, effectId, soundEffectId, null,
                    position, Vec3.Zero, 0f, null, null, null, null, 0f, false, false, false, castId, -1, hearthVisualTargets,
                    soundPlaybackDuration, soundMinDistance, soundMaxDistance, soundIs2D);
            }

            public static TriggeredEffectQueueItem ForVisual(string effectId, string burstParticleEffectPrefab, float fadeOutTime, Vec3 position, Vec3 normal, int castId)
            {
                return new TriggeredEffectQueueItem(
                    TriggeredEffectQueueItemKind.Visual, effectId, null, burstParticleEffectPrefab, position, normal, fadeOutTime,
                    null, null, null, null, 0f, false, false, false, castId, -1);
            }

            public static TriggeredEffectQueueItem ForStatus(Agent target, StatusEffectTemplate statusEffectTemplate, Agent applierAgent,
                float duration, bool append, bool isMutated, bool stackStatusEffect, int castId, int resolutionId)
            {
                return new TriggeredEffectQueueItem(TriggeredEffectQueueItemKind.Status,
                    null, null, null, Vec3.Zero, Vec3.Zero, 0f,
                    target, statusEffectTemplate.StringID, statusEffectTemplate, applierAgent, duration, append, isMutated, stackStatusEffect, castId, resolutionId);
            }

            public static TriggeredEffectQueueItem ForStatus(Agent target, string statusEffectId, Agent applierAgent,
                float duration, bool append, bool isMutated, bool stackStatusEffect, int castId, int resolutionId)
            {
                return new TriggeredEffectQueueItem(TriggeredEffectQueueItemKind.Status, null, null, null, Vec3.Zero, Vec3.Zero, 0f,
                    target, statusEffectId, null, applierAgent, duration, append, isMutated, stackStatusEffect, castId, resolutionId);
            }
        }
        private void LogSpellDamageQueueSpike(QueuedSpellDamage spellDamage)
        {
            if (!ENABLE_LOG_SPELLS ||
                _queuedSpellDamage.Count < SPELL_DAMAGE_QUEUE_LOG_THRESHOLD)
            {
                return;
            }

            var nextLoggedQueueSize = Math.Max(
                SPELL_DAMAGE_QUEUE_LOG_THRESHOLD,
                _largestQueuedSpellDamageCount + SPELL_DAMAGE_QUEUE_LOG_THRESHOLD);

            if (_queuedSpellDamage.Count < nextLoggedQueueSize)
            {
                return;
            }

            _largestQueuedSpellDamageCount = _queuedSpellDamage.Count;

            TORCommon.Log(
                $"spell damage queue spike | queued={_queuedSpellDamage.Count} | castId={spellDamage.CastId} | effect={spellDamage.TriggeredEffectId ?? "unknown_effect"}",
                NLog.LogLevel.Warn);
        }

        private readonly struct QueuedSpellDamage
        {
            public QueuedSpellDamage(Agent target, int damage, Vec3 impactPosition, Agent caster, DamageType damageType, AbilityTemplate abilityTemplate,
                string triggeredEffectId, bool hasShockWave, bool originatesFromAbility, int castId, int resolutionId, bool bookSpellResult)
            {
                Target = target;
                Damage = damage;
                ImpactPosition = impactPosition;
                Caster = caster;
                DamageType = damageType;
                AbilityTemplate = abilityTemplate;
                TriggeredEffectId = triggeredEffectId;
                HasShockWave = hasShockWave;
                OriginatesFromAbility = originatesFromAbility;
                CastId = castId;
                ResolutionId = resolutionId;
                BookSpellResult = bookSpellResult;
            }

            public Agent Target { get; }
            public int Damage { get; }
            public Vec3 ImpactPosition { get; }
            public Agent Caster { get; }
            public DamageType DamageType { get; }
            public AbilityTemplate AbilityTemplate { get; }
            public string TriggeredEffectId { get; }
            public bool HasShockWave { get; }
            public bool OriginatesFromAbility { get; }
            public int CastId { get; }
            public int ResolutionId { get; }
            public bool BookSpellResult { get; }
        }

        public void BookSpellHealing(int castId, Agent target, int healingDone)
        {
            if (_activeSpellSessions.TryGetValue(castId, out var session))
            {
                session.BookHealing(target, healingDone);
                return;
            }

            var pendingSession = _pendingCollectSessions.Find(s => s.CastID == castId);
            pendingSession?.BookHealing(target, healingDone);
        }
        
        public void BookSpellKill(int castId, Agent victim)
        {
            if (_activeSpellSessions.TryGetValue(castId, out var session))
            {
                session.BookKill(victim);
                return;
            }

            // Also check pending sessions for DOT kills that happen after ability ends
            var pendingSession = _pendingCollectSessions.Find(s => s.CastID == castId);
            pendingSession?.BookKill(victim);
        }

        /// <summary>
        /// Records a tick for lasting effects.
        /// </summary>
        public void RecordSpellTick(int castId)
        {
            if (_activeSpellSessions.TryGetValue(castId, out var session))
            {
                session.RecordTick();
            }
        }

        /// <summary>
        /// Books a status effect application to an active spell session.
        /// </summary>
        public void BookSpellStatusEffect(int castId, Agent target)
        {
            if (_activeSpellSessions.TryGetValue(castId, out var session))
            {
                session.BookStatusEffect(target);
                return;
            }

            var pendingSession = _pendingCollectSessions.Find(s => s.CastID == castId);
            pendingSession?.BookStatusEffect(target);
        }

        /// <summary>
        /// Extends the session collect time to wait for status effects to expire.
        /// Called from TriggeredEffect when status effects are applied.
        /// </summary>
        public void ExtendSessionCollectTime(int castId, float duration)
        {
            if (_activeSpellSessions.TryGetValue(castId, out var session))
            {
                session.TrackAppliedStatusEffectDuration(duration);
                session.ExtendCollectTime(duration);
                return;
            }

            var pendingSession = _pendingCollectSessions.Find(s => s.CastID == castId);
            if (pendingSession != null)
            {
                pendingSession.TrackAppliedStatusEffectDuration(duration);
                pendingSession.ExtendCollectTime(duration);
            }
        }

        /// <summary>
        /// Called when an ability ends. If status effects are still pending, queues for later collection.
        /// </summary>
        public void CollectSpellSession(int castId)
        {
            if (!_activeSpellSessions.TryGetValue(castId, out var session))
                return;

            session.MarkAbilityEnded();
            _activeSpellSessions.Remove(castId);

            // If not ready to collect (status effects still pending), queue for later
            if (!session.IsReadyToCollect || HasQueuedAbilityCast(castId))
            {
                _pendingCollectSessions.Add(session);
                return;
            }

            FinalizeSession(session);
        }

        /// <summary>
        /// Processes pending sessions that are ready to be collected.
        /// Called from OnPreMissionTick.
        /// </summary>
        private void ProcessPendingSpellSessions()
        {
            for (int i = _pendingCollectSessions.Count - 1; i >= 0; i--)
            {
                var session = _pendingCollectSessions[i];
                if (session.IsReadyToCollect && !HasQueuedAbilityCast(session.CastID))
                {
                    _pendingCollectSessions.RemoveAt(i);
                    FinalizeSession(session);
                }
            }
        }

        /// <summary>
        /// Finalizes all active and pending sessions immediately.
        /// Called when battle ends to ensure all spell results are displayed.
        /// </summary>
        private void FinalizeAllPendingSessions()
        {
            _queuedSpellDamage.Clear();
            _queuedSpellDamageCountByCastId.Clear();
            _queuedSpellHealing.Clear();
            _queuedSpellHealingCountByCastId.Clear();
            _queuedStatusDotDamage.Clear();
            _queuedStatusDotDamageCountByCastId.Clear();
            _queuedStatusHealing.Clear();
            _queuedTriggeredStatusEffects.Clear();
            _triggeredStatusEffectsWaitingForPrimaryHit.Clear();
            _queuedTriggeredStatusEffectCountByCastId.Clear();
            _queuedTriggeredCosmetics.Clear();
            _pendingTriggeredEffectPrimaryWork.Clear();

            // Finalize all active sessions
            foreach (var session in _activeSpellSessions.Values)
            {
                FinalizeSession(session);
            }
            _activeSpellSessions.Clear();

            // Finalize all pending sessions
            foreach (var session in _pendingCollectSessions)
            {
                FinalizeSession(session);
            }
            _pendingCollectSessions.Clear();
        }
        private static void LogSpellSession(SpellCastSession session)
        {
            if (!ENABLE_LOG_SPELLS || session == null)
            {
                return;
            }

            string spellName = session.AbilityTemplate?.Name?.ToString();
            if (string.IsNullOrWhiteSpace(spellName))
            {
                spellName = session.AbilityTemplate?.StringID ?? "unknown_spell";
            }

            string casterName = session.Caster?.Name?.ToString();
            if (string.IsNullOrWhiteSpace(casterName) && session.CasterHero != null)
            {
                casterName = session.CasterHero.Name?.ToString();
            }

            if (string.IsNullOrWhiteSpace(casterName))
            {
                casterName = "unknown_caster";
            }

            TORCommon.Log(
                $"spell session end | castId={session.CastID} | spell={spellName} | caster={casterName} | duration={session.EffectiveDurationSeconds:0.0}s | hasData={session.HasData} | kills={session.AgentsKilledCount} | friendlyKills={session.AgentsFriendlyKilledCount} | damaged={session.AgentsDamagedCount} | healed={session.AgentsHealedCount} | statusTargets={session.AgentsAffectedByStatusEffectsCount} | statusApplications={session.StatusEffectsApplied}",
                NLog.LogLevel.Info);
        }

        /// <summary>
        /// Finalizes a spell session - displays results and grants XP.
        /// </summary>
        private void FinalizeSession(SpellCastSession session)
        {
            session.MarkAbilityEnded();
            LogSpellSession(session);

            if (!session.HasData)
                return;
            
            var sessionAgent = session.Caster;

            // Display results only for player or controlled agent
            bool shouldDisplay = sessionAgent == Agent.Main || sessionAgent.BelongsToMainParty();

            if (shouldDisplay)
            {
                string spellName = session.AbilityTemplate?.Name?.ToString();

                if (session.TotalDamageDealt > 0)
                {
                    TORDamageDisplay.DisplayAggregateSpellDamage(
                        session.PrimaryDamageType,
                        session.TotalDamageDealt,
                        session.AgentsDamagedCount,
                        session.AgentsKilledCount,
                        spellName);
                }

                if (session.TotalHealingDone > 0)
                {
                    TORDamageDisplay.DisplayAggregateSpellHealing(
                        session.TotalHealingDone,
                        session.AgentsHealedCount,
                        spellName);
                }

                if (session.TotalFriendlyFireDamage > 0)
                {
                    TORDamageDisplay.DisplayAggregateSpellFriendlyFire(
                        session.TotalFriendlyFireDamage,
                        session.AgentsFriendlyFiredCount,
                        session.AgentsFriendlyKilledCount,
                        spellName);
                }
            }

            // Grant XP for all hero casters (player and companions)
            if (Game.Current.GameType is Campaign && session.CasterHero != null)
            {
                var model = Campaign.Current.Models.GetAbilityModel();
                if (model != null)
                {
                    var skill = model.GetRelevantSkillForAbility(session.AbilityTemplate);
                    if (skill != null) // Career abilities return null - no skill XP for them
                    {
                        var xpAmount = model.CalculateSpellSessionXp(session);
                        if (xpAmount > 0)
                        {
                            session.CasterHero.AddSkillXp(skill, xpAmount);

                            // DarkVisionPassive3 - also grants Roguery XP
                            if (session.CasterHero.HasAnyCareer() && session.CasterHero.HasCareerChoice("DarkVisionPassive3"))
                            {
                                session.CasterHero.AddSkillXp(DefaultSkills.Roguery, xpAmount);
                            }
                        }
                    }
                }
                
                // Grant career ability charge once per session (instead of every tick)
                
                if (session.Caster != null && (session.AbilityTemplate.AbilityType == AbilityType.Spell || session.AbilityTemplate.AbilityType == AbilityType.Prayer))
                {
                    // Apply charge for damage dealt
                    if (session.TotalDamageDealt > 0)
                    {
                        CareerHelper.ApplyCareerAbilityCharge(session.TotalDamageDealt, ChargeType.DamageDone, AttackTypeMask.Spell, session.Caster);
                    }

                    // Apply charge for healing done
                    if (session.TotalHealingDone > 0)
                    {
                        CareerHelper.ApplyCareerAbilityCharge(session.TotalHealingDone, ChargeType.Healed, AttackTypeMask.Spell, session.Caster);
                    }
                }
            }
        }
    }

    public enum AbilityModeState
    {
        Off,
        AbilitySelectionMenu,
        Targeting,
        Casting
    }
}