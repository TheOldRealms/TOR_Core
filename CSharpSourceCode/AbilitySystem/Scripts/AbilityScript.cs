using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TOR_Core.Audio;
using TOR_Core.BattleMechanics.AI.CommonAIFunctions;
using TOR_Core.BattleMechanics.TriggeredEffect;
using TOR_Core.Utilities;

namespace TOR_Core.AbilitySystem.Scripts
{
    public abstract class AbilityScript : ScriptComponentBehavior
    {
        private Ability _ability;
        private int _soundIndex = -1;
        private SoundEvent _sound;
        private Agent _casterAgent;
        private float _abilityLife = -1;
        private float _timeSinceLastTick = 0;
        private bool _hasCollided;
        private bool _hasTickedOnce;
        private bool _hasTriggered;
        private float _minArmingTimeForCollision = 0.1f;
        private bool _canCollide;
        private SeekerController _controller;
        private bool _soundStarted;
        private MBList<Agent> _targetAgents;
        private float _additionalDuration = 0;
        private Vec3 _previousFrameOrigin = Vec3.Zero;
        private bool _lifeTimeExpired;
        private float _visualEndTime;
        private GameEntity _entity;
        private Light _abilityLight;
        private int _castId = -1;

        public Agent CasterAgent => _casterAgent;
        public int CastID => _castId;
        public MBReadOnlyList<Agent> ExplicitTargetAgents
        {
            get
            {
                if (_targetAgents == null) return [];
                else return new MBReadOnlyList<Agent>(_targetAgents);
            }
        }
        public Ability Ability => _ability;
        public bool IsFading { get; private set; }
        public bool IsVisualOnly { get; private set; }
        public Vec3 CurrentGlobalPosition => GameEntity.GetGlobalFrame().origin;
        public Vec3 LastFrameGlobalPosition => _previousFrameOrigin;
        public bool HasTickedOnce => _hasTickedOnce;
        protected bool CanCollide => _canCollide;

        public void SetTargetSeeking(Target target, SeekerParameters parameters) => _controller = new SeekerController(target, parameters);

        public void SetCasterAgent(Agent agent) => _casterAgent = agent;

        public void SetExplicitTargetAgents(MBList<Agent> agents) => _targetAgents = agents;

        protected override bool MovesEntity() => true;

        protected virtual bool ShouldMove()
        {
            return _ability.Template.AbilityEffectType == AbilityEffectType.Missile ||
                   _ability.Template.AbilityEffectType == AbilityEffectType.SeekerMissile ||
                   _ability.Template.AbilityEffectType == AbilityEffectType.Vortex ||
                   _ability.Template.AbilityEffectType == AbilityEffectType.Wind;
        }

        private bool IsSingleTarget() => _ability.Template.AbilityTargetType == AbilityTargetType.SingleAlly || _ability.Template.AbilityTargetType == AbilityTargetType.SingleEnemy;

        protected override void OnInit()
        {
            SetScriptComponentToTick(GetTickRequirement());
        }

        public override TickRequirement GetTickRequirement()
        {
            return TickRequirement.Tick;
        }

        public virtual void Initialize(Ability ability, ref GameEntity entity)
        {
            _ability = ability;
            _entity = entity;
            _abilityLight = _entity?.GetLight();
            var soundEffectToPlay = _ability.Template.SoundEffectToPlay?.Trim();
            if (!string.IsNullOrEmpty(soundEffectToPlay) && soundEffectToPlay != "none")
            {
                _soundIndex = TORAudioManager.ResolveEventId(soundEffectToPlay);

                if (_soundIndex < 0)
                {
                    TORCommon.Log($"Sound effect '{soundEffectToPlay}' not found for ability '{_ability.Template.StringID}'.", NLog.LogLevel.Warn);
                    return;
                }

                if (_ability.Template.SoundIs2D)
                {
                    return;
                }

                _sound = SoundEvent.CreateEvent(_soundIndex, Scene);
                if (_sound == null || !_sound.IsValid)
                {
                    _sound = null;
                    _soundIndex = -1;
                }
            }
        }

        protected virtual void OnBeforeTick(float dt) { }
        protected virtual void OnAfterTick(float dt) { }


        protected sealed override void OnTick(float dt)
        {
            if (Mission.Current.CurrentState != Mission.State.Continuing ||
                Mission.Current.MissionEnded ||
                Mission.Current.IsMissionEnding ||
                Mission.Current.MissionIsEnding)
            {
                Stop();
                return;
            }

            if (_ability == null) return;

            if (IsVisualOnly)
            {
                UpdateAbilityLight(isVisualOnly: true);
                if ((Mission.Current?.CurrentTime ?? Game.Current.ApplicationTime) >= _visualEndTime)
                    Stop();
                else if (!IsFading)
                    UpdatePosition(GameEntity.GetGlobalFrame(), dt);
                return;
            }

            OnBeforeTick(dt);

            _timeSinceLastTick += dt;
            UpdateLifeTime(dt);
            UpdateAbilityLight(isVisualOnly: false);

            if (IsFading) return;

            var frame = GameEntity.GetGlobalFrame();
            if (_controller != null) frame = _controller.CalculateRotatedFrame(frame, dt);
            UpdateSound(frame.origin);

            if (_ability.Template.TriggerType == TriggerType.OnCollision && CollidedWithAgent())
            {
                HandleCollision(frame.origin, frame.origin.NormalizedCopy());
                return;
            }
            else if (_ability.Template.TriggerType == TriggerType.EveryTick && !_hasTriggered)
            {
                TriggerEffects(frame.origin, frame.origin.NormalizedCopy());
            }
            else if (_ability.Template.TriggerType == TriggerType.EveryTick && _timeSinceLastTick > _ability.Template.TickInterval)
            {
                _timeSinceLastTick = 0;
                TriggerEffects(frame.origin, frame.origin.NormalizedCopy());
            }
            else if (_ability.Template.TriggerType == TriggerType.TickOnce && _abilityLife > _ability.Template.TickInterval && !_hasTriggered)
            {
                var position = frame.origin;
                var normal = frame.origin.NormalizedCopy();
                if (_ability.Template.AbilityEffectType == AbilityEffectType.Blast)
                {
                    position = frame.Advance(_ability.Template.Offset).origin;
                    normal = frame.rotation.f.NormalizedCopy();
                }
                TriggerEffects(position, normal);
            }
            _hasTickedOnce = true;

            if (ShouldMove())
            {
                UpdatePosition(frame, dt);
            }

            OnAfterTick(dt);

            if (_lifeTimeExpired)
            {
                if (_visualEndTime > 0f && (Mission.Current?.CurrentTime ?? Game.Current.ApplicationTime) < _visualEndTime)
                    IsVisualOnly = true;
                else
                    Stop();
            }
        }

        private void UpdatePosition(MatrixFrame frame, float dt)
        {
            _previousFrameOrigin = frame.origin;
            var newframe = GetNextGlobalFrame(frame, dt);
            GameEntity.SetGlobalFrame(newframe);
            using (new TWSharedMutexWriteLock(Scene.PhysicsAndRayCastLock))
            {
                GameEntity.GetBodyShape()?.ManualInvalidate();
            }
        }

        protected virtual MatrixFrame GetNextGlobalFrame(MatrixFrame oldFrame, float dt)
        {
            return oldFrame.Advance(_ability.Template.BaseMovementSpeed * dt);
        }

        private void UpdateLifeTime(float dt)
        {
            if (_abilityLife < 0) _abilityLife = 0;
            else _abilityLife += dt;
            if (_ability != null)
            {
                if (_abilityLife > (_ability.Template.Duration + _additionalDuration) && !IsFading)
                {
                    _lifeTimeExpired = true;
                }
            }
            if (_abilityLife > _minArmingTimeForCollision)
            {
                _canCollide = true;
            }
        }

        public void ExtendLifeTime(float time)
        {
            _additionalDuration += time;
        }

        private void UpdateSound(Vec3 position)
        {
            var template = _ability.Template;
            if (template.SoundIs2D)
            {
                if (!_soundStarted && _soundIndex >= 0)
                {
                    SoundEvent.PlaySound2D(_soundIndex);
                    _soundStarted = true;
                }
                StopOrReleaseSpellSound();
                return;
            }

            if (_sound == null)
            {
                return;
            }

            // recreate stale spell sound handles before replaying
            if (!_sound.IsValid)
            {
                if (_soundIndex < 0)
                {
                    _sound = null;
                    return;
                }

                _sound = SoundEvent.CreateEvent(_soundIndex, Scene);
                if (_sound == null || !_sound.IsValid)
                {
                    _sound = null;
                    _soundIndex = -1;
                    return;
                }

                _soundStarted = false;
            }

            AbilityManagerMissionLogic.ApplySoundDistance(_sound, template.SoundMinDistance, template.SoundMaxDistance);
            _sound.SetPosition(position);

            if (IsSoundPlaying())
            {
                return;
            }

            if (!_soundStarted)
            {
                bool started = _sound.Play();
                _soundStarted = true;
                if (started && !template.ShouldSoundLoopOverDuration && template.SoundPlaybackDuration > 0f)
                {
                    var audioOwner = Mission.Current.GetMissionBehavior<AbilityManagerMissionLogic>();
                    if (audioOwner != null)
                    {
                        var endTime = audioOwner.TrackSpellSound(_sound, this, template.SoundPlaybackDuration);
                        if (template.KeepMovingVisualUntilSoundEnds && template.AbilityEffectType == AbilityEffectType.Wind)
                            _visualEndTime = endTime;
                        _sound = null;
                    }
                }
            }
            else if (template.ShouldSoundLoopOverDuration)
            {
                _sound.Play();
            }
            else
            {
                _sound.Release();
                _sound = null;
            }
        }

        private void UpdateAbilityLight(bool isVisualOnly)
        {
            if (_ability == null) return;
            var template = _ability.Template;
            if (template.LightFadeInDuration <= 0f && template.LightFadeOutDuration <= 0f) return;

            _abilityLight ??= _entity?.GetLight() ?? GameEntity.GetLight();
            if (_abilityLight == null || !template.HasLight) return;

            float totalDuration = Math.Max(0.05f, template.Duration + _additionalDuration);
            float age = Math.Max(0f, _abilityLife);
            float level;
            if (isVisualOnly && template.LightFadeOutDuration <= 0.001f)
            {
                level = 0f;
            }
            else
            {
                if (isVisualOnly) age = totalDuration; // hold faded out if past spell duration

                float fadeIn = template.LightFadeInDuration > 0.001f ? TOR_Core.BattleMechanics.SFX.TORAbilityFade.SmoothStep(age / template.LightFadeInDuration) : 1f;
                float fadeOut = template.LightFadeOutDuration > 0.001f ? TOR_Core.BattleMechanics.SFX.TORAbilityFade.SmoothStep((totalDuration - age) / template.LightFadeOutDuration) : 1f;
                level = Math.Min(fadeIn, fadeOut);
            }
            _abilityLight.Intensity = template.LightIntensity * level;
            _abilityLight.SetVisibility(level > 0.002f);
        }

        private bool IsSoundPlaying()
        {
            return _sound != null && _sound.IsValid && _sound.IsPlaying();
        }
        private void StopOrReleaseSpellSound()
        {
            if (_sound == null)
            {
                return;
            }

            if (_sound.IsValid)
            {
                if (_sound.IsPlaying())
                {
                    _sound.Stop();
                }
                else
                {
                    _sound.Release();
                }
            }

            _sound = null;
        }

        protected virtual bool CollidedWithAgent()
        {
            if (!_canCollide) return false;
            var collisionRadius = _ability.Template.Radius + 1;
            MBList<Agent> agents = [];
            agents = Mission.Current.GetNearbyAgents(GameEntity.GetGlobalFrame().origin.AsVec2, collisionRadius, agents);
            return agents.Any(agent => agent != _casterAgent && Math.Abs(GameEntity.GetGlobalFrame().origin.Z - agent.Position.Z) < collisionRadius);
        }

        protected sealed override void OnPhysicsCollision(ref PhysicsContact contact, WeakGameEntity entity0, WeakGameEntity entity1)
        {
            if (_ability.Template.TriggerType == TriggerType.OnCollision && _canCollide)
            {
                HandleCollision(contact.ContactPair0.Contact0.Position, contact.ContactPair0.Contact0.Normal);
            }
        }

        //Sly : reports of spell projectiles passing through terrain or objects. Why would collision not trigger the relevant effects?
        //In the case of trolls, is this because their collision cylinder is too short and the missile passes above them?
        //Is the physics_tick_rate allowing them to phase through for sufficiently high velocity projectiles?
        protected virtual void HandleCollision(Vec3 position, Vec3 normal)
        {
            if (!_hasTickedOnce) return;
            if (!_hasCollided && position.IsValid && position.IsNonZero)
            {
                TriggerEffects(position, normal);
                _hasCollided = true;
                Stop();
            }
        }

        private void TriggerEffects(Vec3 position, Vec3 normal)
        {
            // Create spell session lazily on first trigger
            EnsureSpellSession();

            var effects = GetEffectsToTrigger();
            foreach (var effect in effects)
            {
                if (effect != null)
                {
                    if (_ability.Template.AbilityTargetType == AbilityTargetType.Self)
                    {
                        effect.Trigger(position, normal, _casterAgent, _ability.Template, [_casterAgent], _castId);
                    }
                    else if (_targetAgents != null && _targetAgents.Count() > 0)
                    {
                        effect.Trigger(position, normal, _casterAgent, _ability.Template, _targetAgents.ToMBList(), _castId);
                    }
                    else effect.Trigger(position, normal, _casterAgent, _ability.Template, null, _castId);
                }
            }
            _hasTriggered = true;
        }

        private void EnsureSpellSession()
        {
            if (_castId >= 0 || _casterAgent == null || _ability == null)
                return;

            var logic = Mission.Current?.GetMissionBehavior<AbilityManagerMissionLogic>();
            if (logic != null)
            {
                _castId = logic.CreateSpellSession(_casterAgent, _ability.Template);
            }
        }

        protected virtual List<TriggeredEffect> GetEffectsToTrigger()
        {
            List<TriggeredEffect> effects = [];
            if (_ability == null) return effects;
            foreach (var effect in _ability.Template.AssociatedTriggeredEffectTemplates)
            {
                effects.Add(new TriggeredEffect(effect));
            }
            return effects;
        }

        protected sealed override void OnRemoved(int removeReason)
        {
            // Collect spell session before cleanup
            if (_castId >= 0)
            {
                var logic = Mission.Current?.GetMissionBehavior<AbilityManagerMissionLogic>();
                logic?.CollectSpellSession(_castId);
                _castId = -1;
            }

            OnBeforeRemoved(removeReason);
            StopOrReleaseSpellSound();
            _abilityLight = null;
            _ability = null;
            _entity = null;
            _casterAgent = null;
        }

        protected virtual void OnBeforeRemoved(int removeReason) { }

        public void Stop()
        {
            if (IsFading) return;
            if (GameEntity != null && Ability.Template.TriggerType == TriggerType.OnStop)
            {
                var frame = GameEntity.GetGlobalFrame();
                TriggerEffects(frame.origin, frame.origin.NormalizedCopy());
            }
            if (_abilityLight != null && _ability != null && (_ability.Template.LightFadeInDuration > 0f || _ability.Template.LightFadeOutDuration > 0f))
            {
                _abilityLight.Intensity = 0f;
                _abilityLight.SetVisibility(false);
            }
            IsFading = true;
            _entity?.FadeOut(0.05f, true);
        }
    }
}
