using System.Text;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Core.ViewModelCollection.Information;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TOR_Core.CampaignMechanics.TORCustomSettlement.Component;
using TOR_Core.Extensions;
using TOR_Core.Models;
using TOR_Core.Utilities;
using TOR_Core.Models.Ambush;

namespace TOR_Core.CampaignMechanics.Ambush.UI
{
    /// <summary>
    /// VM for the ambush HUD widget. Drives the eye sprite, event icons, terrain and context clusters, and the stealth toggle.
    /// </summary>
    public class AmbushButtonVM : ViewModel
    {
        private const string EyeSpritePrefix = "ambush_eye_";
        private const int EyeFullyExposedIndex = 9;    // wide open, exposed
        private const int EyeFullyCoveredIndex = 0;    // closed, hidden

        // UI-layer thresholds; independent of the gameplay model.

        /// <summary>
        /// Game-hours the Spotted icon stays lit after a detection roll success.
        /// </summary>
        private const float SpottedDisplayHours = 0.5f;

        /// <summary>
        /// Minimum simultaneous hostile observers before the Alert icon lights.
        /// </summary>
        private const int AlertObserverCountThreshold = 2;

        /// <summary>
        /// Map-unit distance within which a single observer lights the Enemies-Close icon.
        /// </summary>
        private const float CloseEnemyProximityRadius = 3.5f;

        // ---- Backing fields ----
        private bool _isVisible = true;
        private bool _isStealthActive;
        private bool _isStealthPreparing;
        private bool _isOnCooldown;
        private string _eyeSprite = EyeSpritePrefix + EyeFullyExposedIndex;
        private string _shineSprite;
        private bool _isShineVisible;
        private BasicTooltipViewModel _eyeTooltip;

        // Shine sprite behind the eye: gold glow when stealth is engaged,
        // red glow when stealth is on cooldown. Hidden otherwise.
        private const string ShineSpriteActive = "ambush_eye_active";
        private const string ShineSpriteError = "ambush_eye_error";
        // Eye face shown during the can't-stealth cooldown window.
        private const string EyeSpriteCooldown = "ambush_eye_cooldown";

        // Event cluster (left)
        private bool _isEventSpotted;
        private bool _isEventAlert;
        private bool _isEventEnemiesClose;
        private bool _isEventCooldown;
        private bool _isEventBackstab;
        private bool _isEventHooded;
        private BasicTooltipViewModel _spottedTooltip;
        private BasicTooltipViewModel _alertTooltip;
        private BasicTooltipViewModel _enemiesCloseTooltip;
        private BasicTooltipViewModel _cooldownTooltip;
        private BasicTooltipViewModel _backstabTooltip;
        private BasicTooltipViewModel _hoodedTooltip;

        // Terrain cluster (right, mutually exclusive)
        private bool _isTerrainForest;
        private bool _isTerrainMountain;
        private bool _isTerrainCanyon;
        private bool _isTerrainSwamp;
        private bool _isTerrainOpen;
        private BasicTooltipViewModel _terrainTooltip;

        // Context cluster (right, stackable). Settlement has hostile and neutral tiers.
        private bool _isContextSnowy;
        private bool _isContextRainy;
        private bool _isContextCursed;
        private bool _isContextSettlementHostile;
        private bool _isContextSettlementNeutral;
        private BasicTooltipViewModel _snowyTooltip;
        private BasicTooltipViewModel _rainyTooltip;
        private BasicTooltipViewModel _cursedTooltip;
        private BasicTooltipViewModel _settlementHostileTooltip;
        private BasicTooltipViewModel _settlementNeutralTooltip;

        public AmbushButtonVM()
        {
            _eyeTooltip = new BasicTooltipViewModel(ComputeEyeBreakdownText);
            _spottedTooltip = new BasicTooltipViewModel(() => TORTextHelper.GetText(
                "tor_ambush_widget_tt_spotted", "You were spotted recently. Enemies are alert."));
            _alertTooltip = new BasicTooltipViewModel(ComputeAlertText);
            _enemiesCloseTooltip = new BasicTooltipViewModel(() => TORTextHelper.GetText(
                "tor_ambush_widget_tt_enemies_close",
                "A hostile party is very close. Detection risk is high."));
            _cooldownTooltip = new BasicTooltipViewModel(ComputeCooldownText);
            _backstabTooltip = new BasicTooltipViewModel(ComputeBackstabText);
            _hoodedTooltip = new BasicTooltipViewModel(() => TORTextHelper.GetText(
                "tor_ambush_widget_tt_hooded",
                "No one escaped. You can slip straight back into cover."));
            _terrainTooltip = new BasicTooltipViewModel(ComputeTerrainText);
            _snowyTooltip = new BasicTooltipViewModel(() => TORTextHelper.GetText(
                "tor_ambush_widget_tt_snowy", "Snowy weather."));
            _rainyTooltip = new BasicTooltipViewModel(() => TORTextHelper.GetText(
                "tor_ambush_widget_tt_rainy", "Rainy weather."));
            _cursedTooltip = new BasicTooltipViewModel(() => TORTextHelper.GetText(
                "tor_ambush_widget_tt_cursed", "You are inside a cursed region."));
            _settlementHostileTooltip = new BasicTooltipViewModel(() => TORTextHelper.GetText(
                "tor_ambush_widget_tt_settlement_hostile",
                "A hostile settlement is nearby. Garrisons are watching."));
            _settlementNeutralTooltip = new BasicTooltipViewModel(() => TORTextHelper.GetText(
                "tor_ambush_widget_tt_settlement_neutral",
                "A neutral settlement is nearby. Passers-by notice more than empty roads do."));
            Refresh();
        }

        // ---------- Properties exposed to Gauntlet ----------

        [DataSourceProperty] public bool IsVisible { get => _isVisible; set { if (_isVisible == value) return; _isVisible = value; OnPropertyChangedWithValue(value); } }
        [DataSourceProperty] public bool IsStealthActive { get => _isStealthActive; set { if (_isStealthActive == value) return; _isStealthActive = value; OnPropertyChangedWithValue(value); } }
        [DataSourceProperty] public bool IsStealthPreparing { get => _isStealthPreparing; set { if (_isStealthPreparing == value) return; _isStealthPreparing = value; OnPropertyChangedWithValue(value); } }
        [DataSourceProperty] public bool IsOnCooldown { get => _isOnCooldown; set { if (_isOnCooldown == value) return; _isOnCooldown = value; OnPropertyChangedWithValue(value); } }

        /// <summary>
        /// Sprite rendered behind the eye as a "light from behind" glow.
        /// <see cref="ShineSpriteActive"/> when stealth is engaged or prepping,
        /// <see cref="ShineSpriteError"/> when stealth is on cooldown. Only
        /// used when <see cref="IsShineVisible"/> is true.
        /// </summary>
        [DataSourceProperty] public string ShineSprite { get => _shineSprite; set { if (_shineSprite == value) return; _shineSprite = value; OnPropertyChangedWithValue(value); } }
        [DataSourceProperty] public bool IsShineVisible { get => _isShineVisible; set { if (_isShineVisible == value) return; _isShineVisible = value; OnPropertyChangedWithValue(value); } }
        [DataSourceProperty] public string EyeSprite { get => _eyeSprite; set { if (_eyeSprite == value) return; _eyeSprite = value; OnPropertyChangedWithValue(value); } }
        [DataSourceProperty] public BasicTooltipViewModel EyeTooltip { get => _eyeTooltip; set { if (_eyeTooltip == value) return; _eyeTooltip = value; OnPropertyChangedWithValue(value); } }

        [DataSourceProperty] public bool IsEventSpotted { get => _isEventSpotted; set { if (_isEventSpotted == value) return; _isEventSpotted = value; OnPropertyChangedWithValue(value); } }
        [DataSourceProperty] public bool IsEventAlert { get => _isEventAlert; set { if (_isEventAlert == value) return; _isEventAlert = value; OnPropertyChangedWithValue(value); } }
        [DataSourceProperty] public bool IsEventEnemiesClose { get => _isEventEnemiesClose; set { if (_isEventEnemiesClose == value) return; _isEventEnemiesClose = value; OnPropertyChangedWithValue(value); } }
        [DataSourceProperty] public bool IsEventCooldown { get => _isEventCooldown; set { if (_isEventCooldown == value) return; _isEventCooldown = value; OnPropertyChangedWithValue(value); } }
        [DataSourceProperty] public bool IsEventBackstab { get => _isEventBackstab; set { if (_isEventBackstab == value) return; _isEventBackstab = value; OnPropertyChangedWithValue(value); } }
        [DataSourceProperty] public bool IsEventHooded { get => _isEventHooded; set { if (_isEventHooded == value) return; _isEventHooded = value; OnPropertyChangedWithValue(value); } }
        [DataSourceProperty] public BasicTooltipViewModel SpottedTooltip { get => _spottedTooltip; set { _spottedTooltip = value; OnPropertyChangedWithValue(value); } }
        [DataSourceProperty] public BasicTooltipViewModel AlertTooltip { get => _alertTooltip; set { _alertTooltip = value; OnPropertyChangedWithValue(value); } }
        [DataSourceProperty] public BasicTooltipViewModel EnemiesCloseTooltip { get => _enemiesCloseTooltip; set { _enemiesCloseTooltip = value; OnPropertyChangedWithValue(value); } }
        [DataSourceProperty] public BasicTooltipViewModel CooldownTooltip { get => _cooldownTooltip; set { _cooldownTooltip = value; OnPropertyChangedWithValue(value); } }
        [DataSourceProperty] public BasicTooltipViewModel BackstabTooltip { get => _backstabTooltip; set { _backstabTooltip = value; OnPropertyChangedWithValue(value); } }
        [DataSourceProperty] public BasicTooltipViewModel HoodedTooltip { get => _hoodedTooltip; set { _hoodedTooltip = value; OnPropertyChangedWithValue(value); } }

        [DataSourceProperty] public bool IsTerrainForest { get => _isTerrainForest; set { if (_isTerrainForest == value) return; _isTerrainForest = value; OnPropertyChangedWithValue(value); } }
        [DataSourceProperty] public bool IsTerrainMountain { get => _isTerrainMountain; set { if (_isTerrainMountain == value) return; _isTerrainMountain = value; OnPropertyChangedWithValue(value); } }
        [DataSourceProperty] public bool IsTerrainCanyon { get => _isTerrainCanyon; set { if (_isTerrainCanyon == value) return; _isTerrainCanyon = value; OnPropertyChangedWithValue(value); } }
        [DataSourceProperty] public bool IsTerrainSwamp { get => _isTerrainSwamp; set { if (_isTerrainSwamp == value) return; _isTerrainSwamp = value; OnPropertyChangedWithValue(value); } }
        [DataSourceProperty] public bool IsTerrainOpen { get => _isTerrainOpen; set { if (_isTerrainOpen == value) return; _isTerrainOpen = value; OnPropertyChangedWithValue(value); } }
        [DataSourceProperty] public BasicTooltipViewModel TerrainTooltip { get => _terrainTooltip; set { _terrainTooltip = value; OnPropertyChangedWithValue(value); } }

        [DataSourceProperty] public bool IsContextSnowy { get => _isContextSnowy; set { if (_isContextSnowy == value) return; _isContextSnowy = value; OnPropertyChangedWithValue(value); } }
        [DataSourceProperty] public bool IsContextRainy { get => _isContextRainy; set { if (_isContextRainy == value) return; _isContextRainy = value; OnPropertyChangedWithValue(value); } }
        [DataSourceProperty] public bool IsContextCursed { get => _isContextCursed; set { if (_isContextCursed == value) return; _isContextCursed = value; OnPropertyChangedWithValue(value); } }
        [DataSourceProperty] public bool IsContextSettlementHostile { get => _isContextSettlementHostile; set { if (_isContextSettlementHostile == value) return; _isContextSettlementHostile = value; OnPropertyChangedWithValue(value); } }
        [DataSourceProperty] public bool IsContextSettlementNeutral { get => _isContextSettlementNeutral; set { if (_isContextSettlementNeutral == value) return; _isContextSettlementNeutral = value; OnPropertyChangedWithValue(value); } }
        [DataSourceProperty] public BasicTooltipViewModel SnowyTooltip { get => _snowyTooltip; set { _snowyTooltip = value; OnPropertyChangedWithValue(value); } }
        [DataSourceProperty] public BasicTooltipViewModel RainyTooltip { get => _rainyTooltip; set { _rainyTooltip = value; OnPropertyChangedWithValue(value); } }
        [DataSourceProperty] public BasicTooltipViewModel CursedTooltip { get => _cursedTooltip; set { _cursedTooltip = value; OnPropertyChangedWithValue(value); } }
        [DataSourceProperty] public BasicTooltipViewModel SettlementHostileTooltip { get => _settlementHostileTooltip; set { _settlementHostileTooltip = value; OnPropertyChangedWithValue(value); } }
        [DataSourceProperty] public BasicTooltipViewModel SettlementNeutralTooltip { get => _settlementNeutralTooltip; set { _settlementNeutralTooltip = value; OnPropertyChangedWithValue(value); } }

        /// <summary>
        /// Click handler for the stealth toggle widget.
        /// </summary>
        public void ExecuteToggle()
        {
            Campaign.Current?.GetCampaignBehavior<AmbushCampaignBehavior>()?.OnStealthHotkeyPressed();
        }

        /// <summary>
        /// Recompute all widget state. Called per map-screen update.
        /// </summary>
        // Lazy, session-lifetime references. Campaign behaviors and models don't
        // change after session launch, and resolving them with GetCampaignBehavior<T>()
        // is a linear scan per call. Refresh ran that lookup 3x per frame before.
        private AmbushCampaignBehavior _ambushCache;
        private AiAmbushBehavior _aiAmbushCache;
        private TORAmbushModel _modelCache;

        private AmbushCampaignBehavior Ambush
            => _ambushCache ??= Campaign.Current?.GetCampaignBehavior<AmbushCampaignBehavior>();
        private AiAmbushBehavior AiAmbush
            => _aiAmbushCache ??= Campaign.Current?.GetCampaignBehavior<AiAmbushBehavior>();
        private TORAmbushModel Model
            => _modelCache ??= Campaign.Current?.Models?.GetAmbushModel();

        public void Refresh()
        {
            var ambush = Ambush;
            if (ambush == null)
            {
                IsVisible = false;
                return;
            }

            IsVisible = CanShow();
            if (!IsVisible) return;

            var mainParty = MobileParty.MainParty;
            var model = Model;
            if (mainParty == null || model == null) return;

            IsStealthActive = ambush.IsPlayerInStealth;
            IsStealthPreparing = ambush.IsPlayerPreppingStealth;
            IsOnCooldown = ambush.IsOnAmbushCooldown;

            if (IsStealthActive || IsStealthPreparing)
            {
                ShineSprite = ShineSpriteActive;
                IsShineVisible = true;
            }
            else if (IsOnCooldown)
            {
                ShineSprite = ShineSpriteError;
                IsShineVisible = true;
            }
            else
            {
                IsShineVisible = false;
            }

            EyeSprite = ComputeEyeSprite(ambush, mainParty, model);

            UpdateEventFlags(ambush, model);
            UpdateTerrainFlags(mainParty);
            UpdateContextFlags(mainParty, model);
        }

        /// <summary>
        /// Pick the eye-icon sprite. During the can't-stealth cooldown window
        /// the dedicated <see cref="EyeSpriteCooldown"/> face is shown instead
        /// of the gradient; the red shine around it carries the "unavailable"
        /// signal. Otherwise picks from the 0..9 gradient driven by entry
        /// failure (not-stealthed) or compounded detection risk (in stealth).
        /// </summary>
        private static string ComputeEyeSprite(AmbushCampaignBehavior ambush, MobileParty mainParty, TORAmbushModel model)
        {
            if (ambush.IsOnAmbushCooldown) return EyeSpriteCooldown;

            // Not stealthed: chance to fail entering stealth. In stealth: compounded detection chance over the horizon.
            float displayValue;
            if (ambush.IsPlayerInStealth)
            {
                float detection = model.CalculateAggregatedDetectionChanceOverHorizon(
                    mainParty, ambush.CachedObserversInRange, ambush.StealthEnteredAt);
                displayValue = detection;
            }
            else
            {
                // Entry failure as 1 - entry^2 (two implicit micro-attempts).
                float entry = model.CalculateEntryChance(mainParty, ambush.CachedObserversInRange);
                displayValue = 1f - entry * entry;
            }

            int idx = (int)(displayValue * 10f);
            if (idx < EyeFullyCoveredIndex) idx = EyeFullyCoveredIndex;
            if (idx > EyeFullyExposedIndex) idx = EyeFullyExposedIndex;
            return EyeSpritePrefix + idx;
        }

        /// <summary>
        /// Refresh event-row flags: spotted, alert, enemies-close, backstab, cooldown, and hooded.
        /// </summary>
        private void UpdateEventFlags(AmbushCampaignBehavior ambush, TORAmbushModel model)
        {
            var spottedAt = ambush.PlayerSpottedAt;
            IsEventSpotted = spottedAt != CampaignTime.Zero
                             && (CampaignTime.Now - spottedAt).ToHours < SpottedDisplayHours;
            IsEventAlert = ambush.CachedObserversInRange.Count >= AlertObserverCountThreshold;
            IsEventEnemiesClose = HasObserverWithinRadius(ambush, CloseEnemyProximityRadius);

            var ai = AiAmbush;
            // Backstab outranks Cooldown.
            IsEventBackstab = ai?.GetMostRecentActiveVictimRecord(MobileParty.MainParty) != null;
            IsEventCooldown = ambush.IsOnAmbushCooldown && !IsEventBackstab;

            var latest = ai?.GetMostRecentRecordInvolving(MobileParty.MainParty,
                model.InstantAmbushWindowHours);
            IsEventHooded = !ambush.IsPlayerInStealth
                            && model.IsInstantAmbushAllowed(latest);
        }

        /// <summary>
        /// Refresh terrain-row flags from the main party's current nav mesh face.
        /// </summary>
        private void UpdateTerrainFlags(MobileParty mainParty)
        {
            var face = mainParty.CurrentNavigationFace;
            if (!face.IsValid())
            {
                IsTerrainForest = IsTerrainMountain = IsTerrainCanyon = IsTerrainSwamp = IsTerrainOpen = false;
                return;
            }
            var terrain = Campaign.Current.MapSceneWrapper.GetFaceTerrainType(face);
            IsTerrainForest   = terrain == TerrainType.Forest;
            IsTerrainMountain = terrain == TerrainType.Mountain;
            IsTerrainCanyon   = terrain == TerrainType.Canyon;
            IsTerrainSwamp    = terrain == TerrainType.Swamp;
            IsTerrainOpen     = terrain == TerrainType.Plain || terrain == TerrainType.Desert
                                || terrain == TerrainType.Steppe || terrain == TerrainType.Dune;
        }

        /// <summary>
        /// Refresh context-row flags from weather, cursed-site proximity, and nearby settlements.
        /// </summary>
        private void UpdateContextFlags(MobileParty mainParty, TORAmbushModel model)
        {
            var weatherModel = Campaign.Current.Models.MapWeatherModel;
            var weather = weatherModel.GetWeatherEventInPosition(mainParty.Position.ToVec2());
            IsContextSnowy = weather == MapWeatherModel.WeatherEvent.Snowy
                             || weather == MapWeatherModel.WeatherEvent.Blizzard;
            IsContextRainy = weather == MapWeatherModel.WeatherEvent.LightRain
                             || weather == MapWeatherModel.WeatherEvent.HeavyRain;

            // Cursed region proximity. Reads from the shared hourly cache so this VM
            // refresh path does not re-run the settlement spatial query per frame.
            IsContextCursed = MainPartyContextCache.GetNearbyCursedSite(TORConstants.DEFAULT_CURSE_RADIUS) != null;

            // Settlement proximity, hostile beats neutral when both are in range.
            var kind = model.GetNearbySettlementKind(mainParty);
            IsContextSettlementHostile = kind == SettlementProximityKind.Hostile;
            IsContextSettlementNeutral = kind == SettlementProximityKind.Neutral;
        }

        /// <summary>
        /// True when any cached hostile observer sits within radius of the main party.
        /// </summary>
        private static bool HasObserverWithinRadius(AmbushCampaignBehavior ambush, float radius)
        {
            var main = MobileParty.MainParty;
            if (main == null) return false;
            var mainPos = main.Position.ToVec2();
            float radiusSq = radius * radius;
            foreach (var observer in ambush.CachedObserversInRange)
            {
                if (observer == null) continue;
                if (observer.Position.ToVec2().DistanceSquared(mainPos) <= radiusSq) return true;
            }
            return false;
        }

        /// <summary>
        /// Build the eye-icon tooltip text, routing to entry or detection breakdown depending on stealth state.
        /// </summary>
        private string ComputeEyeBreakdownText()
        {
            var mainParty = MobileParty.MainParty;
            var model = Campaign.Current?.Models?.GetAmbushModel();
            var ambush = Campaign.Current?.GetCampaignBehavior<AmbushCampaignBehavior>();
            if (mainParty == null || model == null || ambush == null)
                return TORTextHelper.GetText("tor_ambush_widget_tt_eye_unavailable",
                                              "Stealth information unavailable.");

            return IsStealthActive
                ? ComputeDetectionBreakdown(mainParty, model, ambush)
                : ComputeEntryBreakdown(mainParty, model, ambush);
        }

        /// <summary>
        /// Build the pre-stealth tooltip breakdown showing base chance, observer count, and night bonus.
        /// </summary>
        private string ComputeEntryBreakdown(MobileParty mainParty, TORAmbushModel model, AmbushCampaignBehavior ambush)
        {
            var observers = ambush.CachedObserversInRange;
            float chance = model.CalculateEntryChance(mainParty, observers);

            // Use GetTextObject so {VAR} slots are honoured; wrapping a string drops them.
            var sb = new StringBuilder();
            var header = TORTextHelper.GetTextObject(
                "tor_ambush_widget_tt_eye_header", "Stealth entry chance: {PCT}%");
            header.SetTextVariable("PCT", (int)(chance * 100f));
            sb.AppendLine(header.ToString());

            var baseLine = TORTextHelper.GetTextObject(
                "tor_ambush_widget_tt_eye_base", "  Base: {PCT}%");
            baseLine.SetTextVariable("PCT", (int)(model.BaseEntryChance * 100f));
            sb.AppendLine(baseLine.ToString());

            var obsLine = TORTextHelper.GetTextObject(
                "tor_ambush_widget_tt_eye_observers", "  Hostile observers in range: {COUNT}");
            obsLine.SetTextVariable("COUNT", observers.Count);
            sb.AppendLine(obsLine.ToString());

            if (Campaign.Current.IsNight)
            {
                var nightLine = TORTextHelper.GetTextObject(
                    "tor_ambush_widget_tt_eye_night", "  Night: +{PCT}%");
                nightLine.SetTextVariable("PCT", (int)(model.NightTimeBonus * 100f));
                sb.AppendLine(nightLine.ToString());
            }

            sb.AppendLine();
            sb.Append(TORTextHelper.GetText("tor_ambush_widget_tt_eye_click_enter",
                                             "(Click to enter stealth)"));
            return sb.ToString();
        }

        /// <summary>
        /// Build the in-stealth tooltip breakdown showing hourly detection chance and strong modifiers.
        /// </summary>
        private string ComputeDetectionBreakdown(MobileParty mainParty, TORAmbushModel model, AmbushCampaignBehavior ambush)
        {
            var observers = ambush.CachedObserversInRange;
            float perHorizon = model.CalculateAggregatedDetectionChanceOverHorizon(
                mainParty, observers, ambush.StealthEnteredAt);

            var sb = new StringBuilder();
            var header = TORTextHelper.GetTextObject(
                "tor_ambush_widget_tt_eye_detection_header",
                "Chance of being spotted within the next hour: {PCT}%");
            header.SetTextVariable("PCT", (int)(perHorizon * 100f));
            sb.AppendLine(header.ToString());

            var obsLine = TORTextHelper.GetTextObject(
                "tor_ambush_widget_tt_eye_observers", "  Hostile observers in range: {COUNT}");
            obsLine.SetTextVariable("COUNT", observers.Count);
            sb.AppendLine(obsLine.ToString());

            // Surface strong modifiers not already shown by observer count.
            var settlementKind = model.GetNearbySettlementKind(mainParty);
            if (settlementKind == SettlementProximityKind.Hostile)
                sb.AppendLine(TORTextHelper.GetText(
                    "tor_ambush_widget_tt_eye_settlement_hostile",
                    "  Hostile settlement nearby: strong pressure"));
            else if (settlementKind == SettlementProximityKind.Neutral)
                sb.AppendLine(TORTextHelper.GetText(
                    "tor_ambush_widget_tt_eye_settlement_neutral",
                    "  Neutral settlement nearby: slight pressure"));

            if (Campaign.Current.IsNight)
                sb.AppendLine(TORTextHelper.GetText(
                    "tor_ambush_widget_tt_eye_night_stealth",
                    "  Night: detection reduced"));

            sb.AppendLine();
            sb.Append(TORTextHelper.GetText("tor_ambush_widget_tt_eye_click_exit",
                                             "(In stealth. Click to break cover)"));
            return sb.ToString();
        }

        /// <summary>
        /// Tooltip text for the alert icon showing the number of hostile observers in range.
        /// </summary>
        private string ComputeAlertText()
        {
            var ambush = Campaign.Current?.GetCampaignBehavior<AmbushCampaignBehavior>();
            int count = ambush?.CachedObserversInRange.Count ?? 0;
            var text = TORTextHelper.GetTextObject(
                "tor_ambush_widget_tt_alert", "{COUNT} hostile parties in detection range.");
            text.SetTextVariable("COUNT", count);
            return text.ToString();
        }

        /// <summary>
        /// Tooltip text for the cooldown icon showing hours remaining before stealth re-enters.
        /// </summary>
        private string ComputeCooldownText()
        {
            var ambush = Campaign.Current?.GetCampaignBehavior<AmbushCampaignBehavior>();
            var until = ambush?.PlayerAmbushCooldownUntil;
            if (until.HasValue && until.Value.IsFuture)
            {
                int hours = (int)System.Math.Ceiling((until.Value - CampaignTime.Now).ToHours);
                if (hours > 0)
                {
                    var text = TORTextHelper.GetTextObject(
                        "tor_ambush_widget_tt_cooldown_hours",
                        "Stealth cooling down. Available in {HOURS}h.");
                    text.SetTextVariable("HOURS", hours);
                    return text.ToString();
                }
            }
            return TORTextHelper.GetText("tor_ambush_widget_tt_cooldown_now",
                                          "Stealth cooling down.");
        }

        /// <summary>
        /// Tooltip text for the backstab icon showing hours until recent-ambusher pressure clears.
        /// </summary>
        private string ComputeBackstabText()
        {
            var ai = Campaign.Current?.GetCampaignBehavior<AiAmbushBehavior>();
            var rec = ai?.GetMostRecentActiveVictimRecord(MobileParty.MainParty);
            var model = Campaign.Current?.Models?.GetAmbushModel();
            if (rec == null || model == null)
                return TORTextHelper.GetText("tor_ambush_widget_tt_backstab_now",
                                              "Recently ambushed. Enemies are still searching.");

            float cd = model.GetAmbushCooldownHours(rec);
            float elapsed = (float)(CampaignTime.Now - rec.At).ToHours;
            int remaining = (int)System.Math.Ceiling(cd - elapsed);
            if (remaining < 0) remaining = 0;
            var text = TORTextHelper.GetTextObject(
                "tor_ambush_widget_tt_backstab_hours",
                "Recently ambushed. Enemies still searching. Clear in {HOURS}h.");
            text.SetTextVariable("HOURS", remaining);
            return text.ToString();
        }

        /// <summary>
        /// Tooltip text describing the current terrain's effect on stealth entry.
        /// </summary>
        private string ComputeTerrainText()
        {
            if (IsTerrainForest)   return TORTextHelper.GetText("tor_ambush_widget_tt_terrain_forest",
                                                                 "Forest. Concealing terrain, bonus to entry chance.");
            if (IsTerrainMountain) return TORTextHelper.GetText("tor_ambush_widget_tt_terrain_mountain",
                                                                 "Mountain. Concealing terrain, bonus to entry chance.");
            if (IsTerrainCanyon)   return TORTextHelper.GetText("tor_ambush_widget_tt_terrain_canyon",
                                                                 "Canyon. Concealing terrain, bonus to entry chance.");
            if (IsTerrainSwamp)    return TORTextHelper.GetText("tor_ambush_widget_tt_terrain_swamp",
                                                                 "Swamp. Concealing terrain, bonus to entry chance.");
            if (IsTerrainOpen)     return TORTextHelper.GetText("tor_ambush_widget_tt_terrain_open",
                                                                 "Open ground. Exposing, penalty to entry chance.");
            return "";
        }

        /// <summary>
        /// Return true when the ambush widget should be visible on the map HUD.
        /// </summary>
        private static bool CanShow()
        {
            if (Hero.MainHero == null || Hero.MainHero.IsPrisoner) return false;
            if (TaleWorlds.MountAndBlade.Mission.Current != null) return false;
            if (MobileParty.MainParty == null || !MobileParty.MainParty.IsActive) return false;
            if (MobileParty.MainParty.CurrentSettlement != null) return false;
            if (MapEvent.PlayerMapEvent != null) return false;
            return true;
        }
    }
}
