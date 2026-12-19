using System.IO;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameComponents;
using TaleWorlds.Localization;
using TOR_Core.Extensions;
using TOR_Core.Utilities;

namespace TOR_Core.Models
{
    public class TORVoiceOverModel : DefaultVoiceOverModel
    {
        public override string GetSoundPathForCharacter(CharacterObject character, VoiceObject voiceObject)
        {
            var result = base.GetSoundPathForCharacter(character, voiceObject);
            if (voiceObject != null &&
                voiceObject.VoicePaths.Count > 0 &&
                (ShouldOverrideBaseVoice(character, voiceObject) || UseTorVoiceWhenBaseIsSilent(character, result)))
            {
                var path = voiceObject.VoicePaths[0];
                path = path.Replace("$PLATFORM", "PC");
                var file = path + ".ogg";
                if (File.Exists(file))
                {
                    result = file;
                }
            }
            return result;
        }

        private bool ShouldOverrideBaseVoice(CharacterObject character, VoiceObject voiceObject)
        {
            return (character.IsVampire() && !character.IsFemale) ||
                (character.IsElf() && !character.IsFemale) ||
                character.Culture.StringId == "forest_bandits" ||
                character.Culture.StringId == "steppe_bandits";
        }

        // Chaos lords keep any vanilla voice they have; the TOR file fills in only where vanilla is silent.
        private bool UseTorVoiceWhenBaseIsSilent(CharacterObject character, string baseResult)
        {
            return string.IsNullOrEmpty(baseResult) &&
                character.Culture?.StringId == TORConstants.Cultures.CHAOS;
        }
    }
}