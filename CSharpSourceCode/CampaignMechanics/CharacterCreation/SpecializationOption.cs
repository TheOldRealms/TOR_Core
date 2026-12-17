using System;
using System.Xml.Serialization;

namespace TOR_Core.CampaignMechanics.CharacterCreation
{
    /// <summary>
    /// XML-driven specialization option for Stage 4 of character creation.
    /// Uses the same simple structure as CharacterCreationOption for consistency.
    /// </summary>
    [Serializable]
    public class SpecializationOption
    {
        /// <summary>
        /// Unique identifier for this specialization option (e.g., "knight_blazing_sun")
        /// </summary>
        [XmlAttribute]
        public string Id;

        /// <summary>
        /// Required profession ID to show this option (e.g., "option_3_empire_knight")
        /// </summary>
        [XmlAttribute]
        public string ProfessionRequirement;

        /// <summary>
        /// Equipment roster ID for visual preview and final equipment
        /// References MBEquipmentRoster from tor_equipment_sets.xml
        /// </summary>
        [XmlAttribute]
        public string EquipmentSetId;

        /// <summary>
        /// Icon sprite name for UI display (from TOR_Armory/GUI/SpriteParts/ui_hud)
        /// Example: "traits_fire_icon", "traits_holy_icon", "gork_icon"
        /// If not specified, defaults to "traits_magic_icon"
        /// </summary>
        [XmlAttribute]
        public string IconSprite;

        /// <summary>
        /// Race ID string to apply when this specialization is selected (optional)
        /// Example: "necrarch" for Necrarch vampires
        /// Will be resolved to race int via FaceGen.GetRaceOrDefault()
        /// If not specified, the player's race remains unchanged
        /// </summary>
        [XmlAttribute]
        public string RaceId;

        /// <summary>
        /// Display name with translation key support
        /// Format: {=translation_key}Default Text
        /// Example: {=knight_blazing_sun_name}Order of the Blazing Sun
        /// </summary>
        public string Name;

        /// <summary>
        /// Description text with translation key support
        /// Format: {=translation_key}Default Text
        /// </summary>
        public string Description;

        /// <summary>
        /// Positive effect text shown in green on UI (optional)
        /// Format: {=translation_key}Default Text
        /// Example: {=knight_blazing_sun_positive}Masters of strategy and warfare
        /// </summary>
        public string PositiveEffect = "";

        /// <summary>
        /// Negative effect text shown in red on UI (optional)
        /// Format: {=translation_key}Default Text
        /// Example: {=priest_ulric_negative}Disdains ranged combat
        /// </summary>
        public string NegativeEffect = "";

        /// <summary>
        /// Skills to increase or decrease (array of skill StringIds)
        /// Same format as CharacterCreationOption.SkillsToIncrease
        /// Prefix with "-" to decrease instead of increase
        /// Example: ["OneHanded", "Leadership", "-Athletics", "-Athletics", "-Athletics"]
        /// Each entry adds/removes FocusToAdd (1) and SkillLevelToAdd (10)
        /// </summary>
        public string[] SkillsToIncrease;

        /// <summary>
        /// Attributes to increase or decrease by 1 point each
        /// Can have multiple attribute changes (e.g., +Vigor, +Endurance, -Intelligence)
        /// Prefix with "-" to decrease instead of increase
        /// Valid values: Vigor, Control, Endurance, Cunning, Social, Intelligence, -Vigor, -Control, etc.
        /// XML format: Multiple <AttributeToIncrease> elements
        /// </summary>
        [XmlElement("AttributeToIncrease")]
        public string[] AttributesToIncrease;
    }
}

