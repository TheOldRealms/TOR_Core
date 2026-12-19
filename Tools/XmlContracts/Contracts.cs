namespace TOR_Core.Tools.XmlContracts
{
    /// <summary>
    /// One XML file that TOR_Core reads with XmlSerializer, and the exact serializer setup it uses.
    /// </summary>
    internal sealed class Contract
    {
        public Contract(string file, string typeName, bool isList, string root, string reader)
        {
            File = file;
            TypeName = typeName;
            IsList = isList;
            Root = root;
            Reader = reader;
        }

        /// <summary>Path below ModuleData/, with forward slashes.</summary>
        public string File { get; }

        /// <summary>Full name of the serialized type, or of the list item type when IsList is true.</summary>
        public string TypeName { get; }

        /// <summary>True when the reader deserializes a List&lt;TypeName&gt;.</summary>
        public bool IsList { get; }

        /// <summary>The XmlRootAttribute name that the reader passes, or null for the XmlSerializer default.</summary>
        public string Root { get; }

        /// <summary>The TOR_Core source file that constructs the XmlSerializer.</summary>
        public string Reader { get; }

        /// <summary>The XSD file name: the XML file name with .xsd.</summary>
        public string SchemaFileName => System.IO.Path.ChangeExtension(System.IO.Path.GetFileName(File), ".xsd");
    }

    /// <summary>
    /// The serializer setup of each file, copied by hand from its reader. Nothing compares the two:
    /// when a reader changes its type or root name, change its row here in the same commit.
    /// </summary>
    internal static class Contracts
    {
        public static readonly Contract[] All =
        {
            new Contract("tor_custom_xmls/tor_abilitytemplates.xml", "TOR_Core.AbilitySystem.AbilityTemplate", true, "AbilityTemplates", "AbilitySystem/AbilityFactory.cs"),
            new Contract("tor_custom_xmls/tor_statuseffects.xml", "TOR_Core.BattleMechanics.StatusEffect.StatusEffectTemplate", true, "StatusEffects", "BattleMechanics/StatusEffect/StatusEffectManager.cs"),
            new Contract("tor_custom_xmls/tor_triggeredeffects.xml", "TOR_Core.BattleMechanics.TriggeredEffect.TriggeredEffectTemplate", true, "TriggeredEffectTemplates", "BattleMechanics/TriggeredEffect/TriggeredEffectManager.cs"),
            new Contract("tor_custom_xmls/tor_animation_triggers.xml", "TOR_Core.BattleMechanics.TriggeredEffect.AnimationTrigger", true, "AnimationTriggers", "BattleMechanics/TriggeredEffect/AnimationTriggerManager.cs"),
            new Contract("tor_custom_xmls/tor_animation_progress_triggers.xml", "TOR_Core.BattleMechanics.TriggeredEffect.AnimationProgressTrigger", true, "AnimationProgressTriggers", "BattleMechanics/TriggeredEffect/AnimationProgressTriggerManager.cs"),
            new Contract("tor_custom_xmls/tor_itemtraits.xml", "TOR_Core.Items.ItemTrait", true, "ItemTraits", "Items/ItemTraitManager.cs"),
            new Contract("tor_custom_xmls/tor_factionbanneroverrides.xml", "TOR_Core.BattleMechanics.Banners.FactionBannerOverride", true, null, "BattleMechanics/Banners/CustomBannerManager.cs"),
            new Contract("tor_custom_xmls/tor_ror_settlement_templates.xml", "TOR_Core.CampaignMechanics.RegimentsOfRenown.RORSettlementTemplate", true, null, "CampaignMechanics/RegimentsOfRenown/RORManager.cs"),
            new Contract("tor_custom_xmls/tor_extendedunitproperties.xml", "TOR_Core.Extensions.ExtendedInfoSystem.CharacterExtendedInfo", true, null, "Extensions/ExtendedInfoSystem/ExtendedInfoManager.cs"),
            new Contract("tor_custom_xmls/tor_extendeditemproperties.xml", "TOR_Core.Items.ExtendedItemObjectProperties", true, null, "Items/ExtendedItemObjectManager.cs"),
            new Contract("tor_custom_xmls/tor_cc_options.xml", "TOR_Core.CampaignMechanics.CharacterCreation.CharacterCreationOption", true, null, "CampaignMechanics/CharacterCreation/TORCharacterCreationContentHandler.cs"),
            new Contract("tor_custom_xmls/tor_specialization_options.xml", "TOR_Core.CampaignMechanics.CharacterCreation.SpecializationOption", true, null, "CampaignMechanics/CharacterCreation/TORCharacterCreationContentHandler.cs"),
            new Contract("tor_custom_xmls/tor_config.xml", "TOR_Core.Utilities.TORConfig+TORConfiguration", false, null, "Utilities/TORConfig.cs"),
        };
    }
}
