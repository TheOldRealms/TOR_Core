using System;
using System.Collections.Generic;
using System.Xml.Serialization;
using TOR_Core.AbilitySystem;
using TOR_Core.BattleMechanics.DamageSystem;
using TOR_Core.Extensions.ExtendedInfoSystem;
using static TOR_Core.Utilities.TORParticleSystem;

namespace TOR_Core.BattleMechanics.StatusEffect
{
    public class StatusEffectTemplate : IEquatable<StatusEffectTemplate>, ITemplate
    {
        [XmlAttribute("id")]
        public string StringID { get; set; }
        [XmlAttribute("particle_id")]
        public string ParticleId { get; set; }
        [XmlAttribute("particle_intensity")]
        public ParticleIntensity ParticleIntensity { get; set; }
        [XmlAttribute("apply_particle_to_root_bone_only")]
        public bool ApplyToRootBoneOnly { get; set; } = false;
        [XmlAttribute("do_not_attach_to_agent_skeleton")]
        public bool DoNotAttachToAgentSkeleton { get; set; } = false;
        [XmlAttribute("base_effect_value")]
        public float BaseEffectValue { get; set; } = 0;
        [XmlAttribute("duration")]
        public float Duration { get; set; }
        [XmlAttribute("max_stacks")]
        public int MaxStacks { get; set; }
        [XmlAttribute("type")]
        public EffectType Type { get; set; } = EffectType.Invalid;
        [XmlAttribute("damage_type")]
        public DamageType DamageType { get; set; } = DamageType.Physical;
        [XmlAttribute("applies_for_attack_type")]
        public AttackTypeMask AttackTypeMask { get; set; } = AttackTypeMask.Melee | AttackTypeMask.Ranged | AttackTypeMask.Spell;
        [XmlElement("temporary_attribute")]
        public List<string> TemporaryAttributes { get; set; } = new List<string>();

        [XmlAttribute("rotation")] public bool Rotation { get; set; } = false;
        [XmlAttribute("rotation_speed")] public int RotationSpeed { get; set; } = 100;
        [XmlAttribute("alpha_multiplier")] public float AlphaMultiplier { get; set; } = 1f;
        [XmlAttribute("removed_on")] public RemovalTrigger RemovedOn { get; set; } = RemovalTrigger.None;


        public enum EffectType
        {
            HealthOverTime,
            WindsOverTime,
            LanceSteadiness,
            DamageOverTime,
            DamageAmplification,
            Resistance,
            MovementManipulation,
            AttackSpeedManipulation,
            ReloadSpeedManipulation,
            TemporaryAttributeOnly,
            Invalid
        };

        /// <summary>
        /// Actions by the status effect's owning agent that remove the effect
        /// from them. Shroud of Invisibility uses <see cref="Any"/>; a targeted
        /// effect that only breaks on ranged fire can set MissileFire alone.
        /// Flags enum: XML takes the single union name (e.g. removed_on="Any")
        /// rather than comma-joined values.
        /// </summary>
        [Flags]
        public enum RemovalTrigger
        {
            None = 0,
            MeleeHit = 1,
            MissileFire = 2,
            SpellCast = 4,
            Any = MeleeHit | MissileFire | SpellCast
        }

        public bool IsBuffEffect => Type != EffectType.Invalid && Type != EffectType.DamageOverTime;//Sly : insufficiently precise name and therefore use - this includes Hex spells and must therefore be checked subsequently for the triggeredEffects targetType

        public override int GetHashCode()
        {
            return StringID.GetHashCode();
        }

        public override bool Equals(object obj)
        {
            if (obj.GetType() != typeof(StatusEffect))
            {
                return false;
            }
            return GetHashCode() == ((StatusEffect)obj).GetHashCode();
        }

        public bool Equals(StatusEffectTemplate other)
        {
            return GetHashCode() == other.GetHashCode();
        }

        public ITemplate Clone(string newId)
        {
            return new StatusEffectTemplate()
            {
                StringID = newId,
                ParticleId = ParticleId,
                ParticleIntensity = ParticleIntensity,
                ApplyToRootBoneOnly = ApplyToRootBoneOnly,
                DoNotAttachToAgentSkeleton = DoNotAttachToAgentSkeleton,
                BaseEffectValue = BaseEffectValue,
                Duration = Duration,
                MaxStacks = MaxStacks,
                Type = Type,
                AttackTypeMask = AttackTypeMask,
                DamageType = DamageType,
                TemporaryAttributes = TemporaryAttributes,
                AlphaMultiplier = AlphaMultiplier,
                RemovedOn = RemovedOn
            };
        }
    }
}