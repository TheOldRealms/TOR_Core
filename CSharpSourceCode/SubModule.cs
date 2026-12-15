using HarmonyLib;
using NLog;
using NLog.Config;
using NLog.Targets;
using SandBox.Missions.MissionLogics;
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.ModuleManager;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.CustomBattle;
using TaleWorlds.MountAndBlade.GauntletUI.Mission;
using TaleWorlds.ObjectSystem;
using TOR_Core.AbilitySystem;
using TOR_Core.Audio;
using TOR_Core.Battle.CrosshairMissionBehavior;
using TOR_Core.BattleMechanics;
using TOR_Core.BattleMechanics.AI.TeamAI;
using TOR_Core.BattleMechanics.Banners;
using TOR_Core.BattleMechanics.DualWield;
using TOR_Core.BattleMechanics.Dismemberment;
using TOR_Core.BattleMechanics.Firearms;
using TOR_Core.BattleMechanics.ForearmVisuals;
using TOR_Core.BattleMechanics.Morale;
using TOR_Core.BattleMechanics.Reinforcements;
using TOR_Core.BattleMechanics.StatusEffect;
using TOR_Core.BattleMechanics.TriggeredEffect;
using TOR_Core.BattleMechanics.Voice;
using TOR_Core.CampaignMechanics;
using TOR_Core.CampaignMechanics.Ambush;
using TOR_Core.CampaignMechanics.Assimilation;
using TOR_Core.CampaignMechanics.Careers;
using TOR_Core.CampaignMechanics.Chaos;
using TOR_Core.CampaignMechanics.Companions;
using TOR_Core.CampaignMechanics.Crafting;
using TOR_Core.CampaignMechanics.CustomDialogs;
using TOR_Core.CampaignMechanics.CustomEncounterDialogs;
using TOR_Core.CampaignMechanics.CustomEvents;
using TOR_Core.CampaignMechanics.CustomResourceBehavior;
using TOR_Core.CampaignMechanics.CustomResources;
using TOR_Core.CampaignMechanics.Diplomacy;
using TOR_Core.CampaignMechanics.FactionScenes;
using TOR_Core.CampaignMechanics.Formations;
using TOR_Core.CampaignMechanics.Menagery;
using TOR_Core.CampaignMechanics.RaidingParties;
using TOR_Core.CampaignMechanics.RaiseDead;
using TOR_Core.CampaignMechanics.RegimentsOfRenown;
using TOR_Core.CampaignMechanics.Religion;
using TOR_Core.CampaignMechanics.ServeAsAHireling;
using TOR_Core.CampaignMechanics.SpellTrainers;
using TOR_Core.CampaignMechanics.TORCustomSettlement;
using TOR_Core.CampaignMechanics.TORCustomSettlement.Component;
using TOR_Core.CampaignMechanics.SettlementPOIs;
using TOR_Core.CampaignMechanics.UniqueSpawns;
using TOR_Core.CampaignMechanics.WitchHunter;
using TOR_Core.CharacterDevelopment;
using TOR_Core.CharacterDevelopment.CareerSystem;
using TOR_Core.Extensions;
using TOR_Core.Extensions.ExtendedInfoSystem;
using TOR_Core.Extensions.UI;
using TOR_Core.GameManagers;
using TOR_Core.Ink;
using TOR_Core.Items;
using TOR_Core.Models;
using TOR_Core.Models.CustomBattleModels;
using TOR_Core.Quests;
using TOR_Core.Utilities;
using TOR_Core.Models.Ambush;

namespace TOR_Core
{
    public class SubModule : MBSubModuleBase
    {
        private static float _tick = 0f;
        private static int _num = -1;
        private static bool ENABLECOPYSHADERS = true;
        private static bool _latePatchesApplied;
        public static Harmony HarmonyInstance { get; private set; }

        protected override void OnBeforeInitialModuleScreenSetAsRoot()
        {
            TORCommon.Say("TOR Core loaded.");
            MBDebug.Print("TOR Core version loaded : " + ModuleHelper.GetModuleInfo("TOR_Core").Version.ToString());

            // Runs after action_types.xml is loaded. A healthy cache is count > 0 and inventory idle >= 0.
            int actionCodeCount = MBAnimation.GetNumActionCodes();
            int inventoryIdleIndex = ActionIndexCache.act_inventory_idle_start.Index;
            string actionCacheStatus = "TOR ActionIndexCache sanity: GetNumActionCodes=" + actionCodeCount + ", act_inventory_idle_start=" + inventoryIdleIndex;
            TORCommon.Log(actionCacheStatus, LogLevel.Info);
            MBDebug.Print(actionCacheStatus);
        }

        protected override void OnSubModuleLoad()
        {
            AppDomain currentDomain = AppDomain.CurrentDomain;
            currentDomain.AssemblyResolve += new ResolveEventHandler(ResolveDllPath);

            ConfigureLogging();

            // Copy TOR_Armory shader sources to game folder (must happen before shaders are compiled)
            if (ENABLECOPYSHADERS)
            {
                ShaderSourceManager.CopyShaderSourcesToGame();
            }
  

            ViewModelExtensionManager.Initialize(); //has to happen before harmony PatchAll

            HarmonyInstance = new Harmony("mod.harmony.theoldrealms");
            PatchAllDiagnostic(HarmonyInstance, typeof(SubModule).Assembly);
            UIConfig.DoNotUseGeneratedPrefabs = true;

            TORConfig.ReadConfig();
            TOR_Core.CampaignMechanics.TORPerformancePreferences.EnsureLoaded();
            TORKeyInputManager.Initialize();
            StatusEffectManager.LoadStatusEffects();
            TriggeredEffectManager.LoadTemplates();
            AbilityFactory.LoadTemplates();
            ExtendedItemObjectManager.LoadXML("", true);
            CustomBannerManager.LoadXML();
            RORManager.LoadTemplates();
            InkStoryManager.Initialize();
            ItemTraitManager.LoadItemTraits();
            TORVoiceManager.Initialize();
        }

        private Assembly ResolveDllPath(object sender, ResolveEventArgs args)
        {
            var dllPath = TORPaths.TORCoreModuleRootPath + "bin/Win64_Shipping_Client/" + new AssemblyName(args.Name).Name + ".dll";
            if (File.Exists(dllPath))
            {
                return Assembly.LoadFrom(dllPath);
            }
            else return null;
        }

        /// <summary>
        /// Per-class wrapper around Harmony's PatchAll. Standard PatchAll aborts
        /// on the first class whose target resolution or Patch() throws, leaving
        /// all later [HarmonyPatch] classes unregistered. We log each failure
        /// instead so a single broken patch does not silently disable everything.
        /// </summary>
        private static void PatchAllDiagnostic(Harmony harmony, Assembly assembly)
        {
            int ok = 0, fail = 0;
            foreach (var type in AccessTools.GetTypesFromAssembly(assembly))
            {
                var attrs = HarmonyMethodExtensions.GetFromType(type);
                if (attrs == null || attrs.Count == 0) continue;
                var merged = HarmonyMethod.Merge(attrs);
                if (merged != null && !string.IsNullOrEmpty(merged.category)) continue;
                try
                {
                    new PatchClassProcessor(harmony, type).Patch();
                    ok++;
                }
                catch (Exception ex)
                {
                    fail++;
                    var inner = ex;
                    while (inner.InnerException != null) inner = inner.InnerException;
                    TORCommon.Log($"[Harmony] FAILED to patch {type.FullName}: {inner.GetType().Name}: {inner.Message}\n{inner.StackTrace}", LogLevel.Error);
                    MBDebug.Print($"[Harmony] FAILED: {type.FullName}: {inner.Message}");
                }
            }
            TORCommon.Log($"[Harmony] PatchAllDiagnostic: {ok} succeeded, {fail} failed.", LogLevel.Info);
        }

        private static void ConfigureLogging()
        {
            var config = new LoggingConfiguration();

            // Log debug/exception info to the log file
            var logfile = new FileTarget("logfile") { FileName = TORPaths.TORLogPath };
            config.AddRule(LogLevel.Debug, LogLevel.Fatal, logfile);

            // Log info and higher to the VS debugger
            var logdebugger = new DebuggerTarget("logdebugger");
            config.AddRule(LogLevel.Info, LogLevel.Fatal, logdebugger);

            LogManager.Configuration = config;
        }

        /// <remarks>
        /// Sly : Game.Initialize -> GameType.OnInitialize -> Campaign.OnInitialize override and InitializeGameStarter is within that last one.
        /// Game.Initialize is when the game text manager is initialized, so any harmony patches that cause issues with static strings being initialized too soon needs to be at this point or later - this is the earliest override that occurs post text manager initialization.
        /// Consequently, anything we have that makes use of GameText.FindText should be initialized inside of or after this so that all our strings in tor_strings.xml are available.
        /// Alternatively, it goes in the global_strings.xml which is loaded into the TextManager used for the main menu and everything that precedes a Game being loaded.
        /// </remarks>
        protected override void InitializeGameStarter(Game game, IGameStarter starterObject)
        {
            CustomResourceManager.Initialize();
            AnimationTriggerManager.LoadAnimationTriggers();
            AnimationProgressTriggerManager.LoadTriggers();
            if (Game.Current.GameType is Campaign && starterObject is CampaignGameStarter)
            {
                var starter = starterObject as CampaignGameStarter;
                TORGameStarterHelper.CleanCampaignStarter(starter);
                TORFactionSceneRegistry.Load();
                starter.AddBehavior(new ExtendedInfoManager());
                starter.AddBehavior(new ChaosCampaignBehavior());
                starter.AddBehavior(new InventoryUseScriptsCampaignBehavior());
                starter.AddBehavior(new TORCustomSettlementCampaignBehavior());
                starter.AddBehavior(new TrollCaveCampaignBehavior());
                starter.AddBehavior(new RaidingPartyCampaignBehavior());
                starter.AddBehavior(new UniqueSpawnCampaignBehavior());
                starter.AddBehavior(new OrionCampaignBehavior());
                starter.AddBehavior(new ReinforcementBehavior());
                starter.AddBehavior(new TORFormationCampaignBehavior());
                starter.AddBehavior(new GreenKnightBehavior());
                starter.AddBehavior(new CustomDialogCampaignBehavior());
                starter.AddBehavior(new TORCompanionDialogBehavior());
                starter.AddBehavior(new PostBattleCampaignBehavior());
                starter.AddBehavior(new RaiseDeadInTownBehavior());
                starter.AddBehavior(new RORCampaignBehavior());
                starter.AddBehavior(new TORCaptivityCampaignBehavior());
                starter.AddBehavior(new AssimilationCampaignBehavior());
                starter.AddBehavior(new SpellCasterLordLevelBehavior());
                // SettlementPOI subclasses self-register via reflection on session launch;
                // SubModule only needs the manager behavior itself.
                starter.AddBehavior(new SettlementPOIManagerCampaignBehavior());
                starter.AddBehavior(new WitchHunterInquisitionBehavior());
                starter.AddBehavior(new PrestigeNobleTownBehavior());
                starter.AddBehavior(new EonirFavorEnvoyTownBehavior());
                starter.AddBehavior(new TORPerkHandlerCampaignBehavior());
                starter.AddBehavior(new TORAICompanionCampaignBehavior());
                starter.AddBehavior(new TORCompanionsCampaignBehavior());
                starter.AddBehavior(new CareerSwitchCampaignBehavior());
                starter.AddBehavior(new TORPartyUpgraderCampaignBehavior());
                starter.AddBehavior(new InkStoryCampaignBehavior());
                starter.AddBehavior(new ReligionCampaignBehavior());
                starter.AddBehavior(new HuntCultistsQuestCampaignBehavior());
                starter.AddBehavior(new TORCareerPerkCampaignBehavior());
                starter.AddBehavior(new RaceFixCampaignBehavior());
                starter.AddBehavior(new TORAIRecruitmentCampaignBehavior());
                starter.AddBehavior(new TORSpecialSettlementBehavior());
                starter.AddBehavior(new GreenskinAICampaignBehavior());
                starter.AddBehavior(new CustomEventsCampaignBehavior());
                starter.AddBehavior(new SimpleCareerQuestBehavior());
                starter.AddBehavior(new PlaguedVillageQuestCampaignBehavior());
                starter.AddBehavior(new CareerDialogOptionsCampaignBehavior());
                starter.AddBehavior(new TORFactionDiscontinuationCampaignBehavior());
                starter.AddBehavior(new ServeAsAHirelingCampaignBehavior());
                starter.AddBehavior(new TORStartupBehavior());
                starter.AddBehavior(new TORKingdomDecisionsCampaignBehavior());
                starter.AddBehavior(new TORAllianceWarBehavior());
                starter.AddBehavior(new SkillTrainerBehavior());
                starter.AddBehavior(new OathGoldBehavior());
                new CraftingModule().RegisterCampaignBehaviors(starter);
                starter.AddBehavior(new TeefBehavior());
                starter.AddBehavior(new WaaaghBehavior());
                starter.AddBehavior(new GreenskinBrawlBehavior());
                starter.AddBehavior(new GoblinRecruitmentBehavior());
                starter.AddBehavior(new DuelBehavior());
                starter.AddBehavior(new AmbushCampaignBehavior());
                starter.AddBehavior(new AiAmbushBehavior());
                starter.AddBehavior(new RogueryPerkBehavior());
                TORGameStarterHelper.AddVerifiedIssueBehaviors(starter);

            }
            else if (Game.Current.GameType is CustomGame && starterObject is BasicGameStarter)
            {
                ExtendedInfoManager.CreateDefaultInstanceAndLoad();
            }
        }

        // NoInlining: Harmony 2.4.2's string overloads resolve the caller assembly via StackTrace.
        // A Release JIT inline of this one-liner made LatePatches (custom races) apply to the wrong assembly.
        [MethodImpl(MethodImplOptions.NoInlining)]
        public override void OnGameInitializationFinished(Game game)
        {
            if (_latePatchesApplied)
            {
                return;
            }

            HarmonyInstance.PatchCategory(typeof(SubModule).Assembly, "LatePatches");
            _latePatchesApplied = true;
        }

        protected override void OnGameStart(Game game, IGameStarter gameStarterObject)
        {
            if (Game.Current.GameType is Campaign && gameStarterObject is CampaignGameStarter)
            {
                gameStarterObject.AddModel(new TORBattleMoraleModel());
                gameStarterObject.AddModel(new TORBuildingEffectModel());
                gameStarterObject.AddModel(new TOREncounterGameMenuModel());
                gameStarterObject.AddModel(new TORAgentStatCalculateModel());
                gameStarterObject.AddModel(new TORCompanionHiringPriceCalculationModel());
                gameStarterObject.AddModel(new TORBanditDensityModel());
                gameStarterObject.AddModel(new TORCharacterStatsModel());
                gameStarterObject.AddModel(new TORClanFinanceModel());
                gameStarterObject.AddModel(new TORCrimeModel());
                gameStarterObject.AddModel(new TORSettlementSecurityModel());
                gameStarterObject.AddModel(new TORMinorFactionsModel());
                gameStarterObject.AddModel(new TORWitchHunterInquisitionModel());
                gameStarterObject.AddModel(new TORClanTierModel());
                gameStarterObject.AddModel(new TORCombatXpModel());
                gameStarterObject.AddModel(new TORDamageParticleModel());
                gameStarterObject.AddModel(new TORMarriageModel());
                gameStarterObject.AddModel(new TORMobilePartyFoodConsumptionModel());
                gameStarterObject.AddModel(new TORPartyHealingModel());
                gameStarterObject.AddModel(new TORPartySizeLimitModel());
                gameStarterObject.AddModel(new TORPartySpeedCalculatingModel());
                gameStarterObject.AddModel(new TORPartyTroopUpgradeModel());
                gameStarterObject.AddModel(new TORPartyWageModel());
                gameStarterObject.AddModel(new TORPrisonerRecruitmentCalculationModel());
                gameStarterObject.AddModel(new TORSettlementMilitiaModel());
                gameStarterObject.AddModel(new TORSettlementAccessModel());
                gameStarterObject.AddModel(new TORSettlementGarrisonModel());
                gameStarterObject.AddModel(new TORAbilityModel());
                gameStarterObject.AddModel(new TORCharacterDevelopmentModel());
                gameStarterObject.AddModel(new TORPartyTrainingModel());
                gameStarterObject.AddModel(new TORInventoryCapacityModel());
                gameStarterObject.AddModel(new TORAgentApplyDamageModel());
                gameStarterObject.AddModel(new TORStrikeMagnitudeModel());
                gameStarterObject.AddModel(new TORCombatSimulationModel());
                gameStarterObject.AddModel(new TORPartyMoraleModel());
                gameStarterObject.AddModel(new TORPartyImpairmentModel());
                gameStarterObject.AddModel(new TORPartyDesertionModel());
                gameStarterObject.AddModel(new TORPersuasionModel());
                gameStarterObject.AddModel(new TORVoiceOverModel());
                gameStarterObject.AddModel(new TORFaithModel());
                gameStarterObject.AddModel(new TORCustomResourceModel());
                gameStarterObject.AddModel(new TORClanPoliticsModel());
                gameStarterObject.AddModel(new TORMapVisibilityModel());
                gameStarterObject.AddModel(new TORAmbushModel());
                gameStarterObject.AddModel(new TORMissionAmbushModel());
                gameStarterObject.AddModel(new TORMobilePartyAIModel());
                gameStarterObject.AddModel(new TORTournamentModel());
                gameStarterObject.AddModel(new TORAlleyModel());
                gameStarterObject.AddModel(new TORRaidModel());
                gameStarterObject.AddModel(new TORBattleBannerBearersModel());
                gameStarterObject.AddModel(new TORBattleSpawnModel());
                gameStarterObject.AddModel(new TORKingdomDecisionPermissionModel());
                gameStarterObject.AddModel(new TORDiplomacyModel());
                gameStarterObject.AddModel(new TORAllianceModel());
                gameStarterObject.AddModel(new TORTradeAgreementModel());
                gameStarterObject.AddModel(new TORTradeItemPriceFactorModel());
                gameStarterObject.AddModel(new TORSettlementLoyaltyModel());
                gameStarterObject.AddModel(new TORSettlementProsperityModel());
                gameStarterObject.AddModel(new TORBattleRewardModel());
                gameStarterObject.AddModel(new TORTroopSupplierModel());
                gameStarterObject.AddModel(new TORSettlementFoodModel());
                gameStarterObject.AddModel(new TOREquipmentSelectionModel());
                gameStarterObject.AddModel(new TOREncounterModel());
                gameStarterObject.AddModel(new TORTroopSacrificeModel());
                gameStarterObject.AddModel(new TORRansomValueCalculationModel());
                gameStarterObject.AddModel(new TORVolunteerModel());
                new CraftingModule().RegisterModels(gameStarterObject);
                gameStarterObject.AddModel(new TORCompanionTrainingModel());
                gameStarterObject.AddModel(new TORVillageProductionCalculatorModel());
                gameStarterObject.AddModel(new TORCampaignTimeModel());
                gameStarterObject.AddModel(new TORSiegeEngineCalculationModel());
                gameStarterObject.AddModel(new TORHiringCompatibilityModel());
                gameStarterObject.AddModel(new TORReinforcementRestrictionModel());

                CampaignOptions.IsLifeDeathCycleDisabled = true;
            }
            else if (Game.Current.GameType is CustomGame && gameStarterObject is BasicGameStarter)
            {
                gameStarterObject.AddModel(new TORDamageParticleModel());
                gameStarterObject.AddModel(new TORCustomBattleMoraleModel());
                gameStarterObject.AddModel(new TORCustomBattleAgentStatCalculateModel());
            }
        }

        public override void OnBeforeMissionBehaviorInitialize(Mission mission)
        {
            var missionCombatantsLogic = mission.GetMissionBehavior<MissionCombatantsLogic>();

            if (missionCombatantsLogic == null)
                return;

            mission.AddMissionLogicAtIndexOf(missionCombatantsLogic, TORMissionCombatantsLogic.CreateFromInstance(missionCombatantsLogic));
        }

        public override void OnMissionBehaviorInitialize(Mission mission)
        {
            var toRemove = mission.GetMissionBehavior<MissionGauntletCrosshair>();
            if (toRemove != null) mission.RemoveMissionBehavior(toRemove);

            mission.AddMissionBehavior(new StatusEffectMissionLogic());
            mission.AddMissionBehavior(new AbilityManagerMissionLogic());
            mission.AddMissionBehavior(new AbilityHUDMissionView());
            mission.AddMissionBehavior(new LevitationVisualLiftMissionView());
            mission.AddMissionBehavior(new CustomCrosshairMissionBehavior());
            mission.AddMissionBehavior(new WeaponHitScriptsMissionLogic());
            mission.AddMissionBehavior(new CustomBannerMissionLogic());
            mission.AddMissionBehavior(new DismembermentMissionLogic());
            mission.AddMissionBehavior(new ForearmVisualMissionBehavior());
            mission.AddMissionBehavior(new DualWieldMissionLogic());
            mission.AddMissionBehavior(new BattleMechanics.DualWield.DualWieldMissionBehavior());
            mission.AddMissionBehavior(new AddAgentComponentsMissionLogic());
            mission.AddMissionBehavior(new FirearmsMissionLogic());
            mission.AddMissionBehavior(new AnimationTriggerMissionLogic());
            mission.AddMissionBehavior(new AnimationProgressTriggerMissionLogic());
            mission.AddMissionBehavior(new CygorStepSoundMissionLogic());
            mission.AddMissionBehavior(new TORColossalMonsterPhysicsLogic());
            mission.AddMissionBehavior(new BattleShoutsMissionLogic());
            mission.AddMissionBehavior(new CinematicCameraMissionView());
            mission.AddMissionBehavior(new TORMonsterSiegeLogic());

            if (Game.Current.GameType is Campaign)
            {
                mission.AddMissionBehavior(new CareerPerkMissionBehavior());

                if (mission.GetMissionBehavior<DefaultBattleMissionAgentSpawnLogic>() != null)
                {
                    mission.AddMissionBehavior(new TORFormationMissionLogic());
                    mission.AddMissionBehavior(new ReinforcementMissionLogic());
                    mission.AddMissionBehavior(new GreenKnightMissionLogic());
                }

                if (mission.GetMissionBehavior<CampaignSiegeStateHandler>()?.IsSiege == true)
                {
                    mission.AddMissionBehavior(new SiegeEarlyVictoryMissionLogic());
                }

                if (mission.GetMissionBehavior<BattleAgentLogic>() != null)
                {
                    mission.RemoveMissionBehavior(mission.GetMissionBehavior<BattleAgentLogic>());
                    mission.AddMissionBehavior(new TORBattleAgentLogic());
                }
            }

            if (Debugger.IsAttached)
            {
                mission.AddMissionBehavior(new TORAnimationLogger());
            }
        }

        public override void BeginGameStart(Game game)
        {
            if (game.GameType is Campaign)
            {
                game.ObjectManager.RegisterType<ShrineComponent>("Shrine", "Components", 99U, true);
                game.ObjectManager.RegisterType<ChaosPortalComponent>("ChaosPortal", "Components", 100U, true);
                game.ObjectManager.RegisterType<HerdStoneComponent>("HerdStone", "Components", 101U, true);
                game.ObjectManager.RegisterType<CursedSiteComponent>("CursedSite", "Components", 102U, true);
                game.ObjectManager.RegisterType<CareerObject>("Career", "Careers", 103U, true);
                game.ObjectManager.RegisterType<CareerChoiceObject>("CareerChoice", "CareerChoices", 104U, true);
                game.ObjectManager.RegisterType<CareerChoiceGroupObject>("CareerChoiceGroup", "CareerChoiceGroups", 105U, true);
                game.ObjectManager.RegisterType<ReligionObject>("Religion", "Religions", 106U, true);
                game.ObjectManager.RegisterType<SlaverCampComponent>("SlaverCamp", "Components", 107U, true);
                game.ObjectManager.RegisterType<OakOfAgesComponent>("OakOfAges", "Components", 108U, true);
                game.ObjectManager.RegisterType<WorldRootsComponent>("WorldRoots", "Components", 109U, true);
                game.ObjectManager.RegisterType<TrollCaveComponent>("TrollCave", "Components", 110U, true);
                _ = new TORCareers();
                _ = new TORCareerChoiceGroups();
                _ = new TORCareerChoices();
                CraftingCareerHookRegistrations.RegisterAll();
                _ = new TORCampaignEvents();

                MBObjectManager.Instance.LoadXML("Religions", false);
                ReligionObject.FillAll();
            }
        }

        public override void OnGameEnd(Game game)
        {
            TORAudioManager.StopAll();
            base.OnGameEnd(game);
        }

        protected override void OnApplicationTick(float dt)
        {
            TOR_Core.CampaignMechanics.AiThinkLod.TickFrame();
            TOR_Core.CampaignMechanics.TORPerformancePreferences.Tick(dt);
            TORAudioManager.Tick(dt);
            _tick += dt;
            if (_tick > 1)
            {
                _tick = 0;
                if (!LoadingWindow.IsLoadingWindowActive)
                {
                    var lastnum = _num;
                    _num = TaleWorlds.Engine.Utilities.GetNumberOfShaderCompilationsInProgress();
                    if (_num > 0 && _num != lastnum)
                    {
                        TORCommon.Say("Shader compilation in progress. Remaining shaders to compile: " + _num);
                    }
                }
            }
        }
    }
}
