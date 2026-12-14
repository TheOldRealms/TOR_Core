using System.Linq;
using TaleWorlds.CampaignSystem;
using TOR_Core.Models;
using TOR_Core.Models.Ambush;

namespace TOR_Core.Extensions
{
    public static class GameModelsExtensions
    {
        public static TORAbilityModel GetAbilityModel(this GameModels models)
        {
            return models.GetGameModels().OfType<TORAbilityModel>().LastOrDefault();
        }

        public static TORAmbushModel GetAmbushModel(this GameModels models)
        {
            return models.GetGameModels().OfType<TORAmbushModel>().LastOrDefault();
        }

        public static TORMissionAmbushModel GetMissionAmbushModel(this GameModels models)
        {
            return models.GetGameModels().OfType<TORMissionAmbushModel>().LastOrDefault();
        }

        public static TORFaithModel GetFaithModel(this GameModels models)
        {
            return models.GetGameModels().OfType<TORFaithModel>().LastOrDefault();
        }

        public static TORCustomResourceModel GetCustomResourceModel(this GameModels models)
        {
            return models.GetGameModels().OfType<TORCustomResourceModel>().LastOrDefault();
        }

        public static TORCompanionTrainingModel GetCompanionTrainingModel(this GameModels models)
        {
            return models.GetGameModels().OfType<TORCompanionTrainingModel>().LastOrDefault();
        }

        public static TORHiringCompatibilityModel GetHiringCompatibilityModel(this GameModels models)
        {
            return models.GetGameModels().OfType<TORHiringCompatibilityModel>().LastOrDefault();
        }

        public static TORReinforcementRestrictionModel GetReinforcementRestrictionModel(this GameModels models)
        {
            return models.GetGameModels().OfType<TORReinforcementRestrictionModel>().LastOrDefault();
        }

        public static TORSiegeEngineCalculationModel GetSiegeEngineCalculationModel(this GameModels models)
        {
            return models.GetGameModels().OfType<TORSiegeEngineCalculationModel>().LastOrDefault();
        }

        public static TORWitchHunterInquisitionModel GetWitchHunterInquisitionModel(this GameModels models)
        {
            return models.GetGameModels().OfType<TORWitchHunterInquisitionModel>().LastOrDefault();
        }
    }
}