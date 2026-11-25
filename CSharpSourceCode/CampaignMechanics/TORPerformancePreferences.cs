using System;
using System.IO;
using System.Xml.Serialization;
using IOPath = System.IO.Path;
using SandBox.View.Map;
using TaleWorlds.Engine;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ScreenSystem;
using TOR_Core.Utilities;

namespace TOR_Core.CampaignMechanics;

/// <summary>
/// Persistent per-user performance preferences. Four knobs exposed as rows in
/// Options -> Performance -> The Old Realms. Backed by an XML file under the
/// user's Bannerlord <c>Configs</c> directory.
/// </summary>
public static class TORPerformancePreferences
{
    public const float DefaultShadowRadiusMultiplier = 0.25f;
    public const float DefaultAiLodNearRadius = 185f;
    public const float DefaultAiLodMidRadius = 300f;

    private const float ReapplyIntervalSeconds = 0.5f;
    private const string PrefsFileName = "TOR_PerformancePrefs.xml";

    private static float _shadowRadiusMultiplier = DefaultShadowRadiusMultiplier;
    private static bool _shadowsDisabled;
    private static float _aiLodNearRadius = DefaultAiLodNearRadius;
    private static float _aiLodMidRadius = DefaultAiLodMidRadius;
    private static bool _aiLodEnabled = true;
    private static bool _loaded;
    private static Scene _lastScene;
    private static float _reapplyTimer;

    public static float ShadowRadiusMultiplier => _shadowRadiusMultiplier;
    public static bool ShadowsDisabled => _shadowsDisabled;
    public static float AiLodNearRadius => _aiLodNearRadius;
    public static float AiLodMidRadius => _aiLodMidRadius;
    public static bool AiLodEnabled => _aiLodEnabled;

    /// <summary>
    /// Writes the dynamic shadow cascade radius multiplier (0..1) and persists it.
    /// </summary>
    public static void SetShadowRadiusMultiplier(float value)
    {
        value = ClampUnit(value);
        if (Math.Abs(_shadowRadiusMultiplier - value) < 1e-4f) return;
        _shadowRadiusMultiplier = value;
        Save();
    }

    /// <summary>
    /// Writes the shadows-disabled preference and persists it.
    /// </summary>
    public static void SetShadowsDisabled(bool value)
    {
        if (_shadowsDisabled == value) return;
        _shadowsDisabled = value;
        Save();
    }

    /// <summary>
    /// Writes the AI LOD near radius, pushes the value into
    /// <see cref="AiThinkLod"/>, and persists the setting.
    /// </summary>
    public static void SetAiLodNearRadius(float value)
    {
        value = ClampPositive(value);
        if (Math.Abs(_aiLodNearRadius - value) < 1e-3f) return;
        _aiLodNearRadius = value;
        AiThinkLod.NearRadius = value;
        Save();
    }

    /// <summary>
    /// Writes the AI LOD mid radius, pushes the value into
    /// <see cref="AiThinkLod"/>, and persists the setting.
    /// </summary>
    public static void SetAiLodMidRadius(float value)
    {
        value = ClampPositive(value);
        if (Math.Abs(_aiLodMidRadius - value) < 1e-3f) return;
        _aiLodMidRadius = value;
        AiThinkLod.MidRadius = value;
        Save();
    }

    /// <summary>
    /// Toggles the AI-LOD master switch. When disabled, all four
    /// <see cref="AiThinkLod"/>-gated Harmony prefixes short-circuit to vanilla,
    /// so every party and settlement thinks at full vanilla cadence regardless
    /// of distance from the player. Default on.
    /// </summary>
    public static void SetAiLodEnabled(bool value)
    {
        if (_aiLodEnabled == value) return;
        _aiLodEnabled = value;
        Save();
    }

    /// <summary>
    /// Reads persisted preferences from disk. Safe to call multiple times.
    /// </summary>
    public static void EnsureLoaded()
    {
        if (_loaded) return;
        _loaded = true;
        try
        {
            var path = GetPrefsPath();
            if (File.Exists(path))
            {
                using var stream = File.OpenRead(path);
                var ser = new XmlSerializer(typeof(PerformancePrefs));
                if (ser.Deserialize(stream) is PerformancePrefs prefs)
                {
                    _shadowRadiusMultiplier = ClampUnit(prefs.ShadowRadiusMultiplier);
                    _shadowsDisabled = prefs.ShadowsDisabled;
                    _aiLodNearRadius = ClampPositive(prefs.AiLodNearRadius);
                    _aiLodMidRadius = ClampPositive(prefs.AiLodMidRadius);
                    _aiLodEnabled = prefs.AiLodEnabled;
                }
            }
        }
        catch (Exception e)
        {
            TORCommon.Log("TOR performance prefs read failed: " + e.Message, NLog.LogLevel.Warn);
        }
        AiThinkLod.NearRadius = _aiLodNearRadius;
        AiThinkLod.MidRadius = _aiLodMidRadius;
    }

    /// <summary>
    /// Applies the current shadow settings to the active campaign map scene.
    /// Inert when the player is not on the map.
    /// </summary>
    public static void Tick(float dt)
    {
        var map = MapScreen.Instance;
        if (map == null || !ReferenceEquals(ScreenManager.TopScreen, map) || !map.IsReady)
        {
            _lastScene = null;
            return;
        }
        var scene = map.MapScene;
        if (scene == null) return;

        _reapplyTimer += dt;
        bool entering = !ReferenceEquals(scene, _lastScene);
        if (entering || _reapplyTimer >= ReapplyIntervalSeconds)
        {
            scene.SetDynamicShadowmapCascadesRadiusMultiplier(_shadowRadiusMultiplier);
            if (entering)
            {
                map.SceneLayer.SetSceneUsesShadows(!_shadowsDisabled);
            }
            _lastScene = scene;
            _reapplyTimer = 0f;
        }
    }

    /// <summary>
    /// Re-applies the shadows-on/off flag immediately to the current map scene.
    /// Used when the shadows-disabled toggle is flipped from the Options screen.
    /// </summary>
    public static void ApplyShadowsFlagImmediate()
    {
        var map = MapScreen.Instance;
        if (map?.MapScene == null) return;
        map.SceneLayer.SetSceneUsesShadows(!_shadowsDisabled);
    }

    private static void Save()
    {
        try
        {
            var path = GetPrefsPath();
            Directory.CreateDirectory(IOPath.GetDirectoryName(path));
            using var stream = File.Create(path);
            var ser = new XmlSerializer(typeof(PerformancePrefs));
            ser.Serialize(stream, new PerformancePrefs
            {
                ShadowRadiusMultiplier = _shadowRadiusMultiplier,
                ShadowsDisabled = _shadowsDisabled,
                AiLodNearRadius = _aiLodNearRadius,
                AiLodMidRadius = _aiLodMidRadius,
                AiLodEnabled = _aiLodEnabled
            });
        }
        catch (Exception e)
        {
            TORCommon.Log("TOR performance prefs write failed: " + e.Message, NLog.LogLevel.Warn);
        }
    }

    private static string GetPrefsPath()
    {
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        return IOPath.Combine(documents, "Mount and Blade II Bannerlord", "Configs", PrefsFileName);
    }

    private static float ClampUnit(float v)
    {
        if (v < 0f) return 0f;
        if (v > 1f) return 1f;
        return v;
    }

    private static float ClampPositive(float v)
    {
        return v < 1f ? 1f : v;
    }

    [Serializable]
    public class PerformancePrefs
    {
        [XmlAttribute]
        public float ShadowRadiusMultiplier { get; set; } = DefaultShadowRadiusMultiplier;
        [XmlAttribute]
        public bool ShadowsDisabled { get; set; }
        [XmlAttribute]
        public float AiLodNearRadius { get; set; } = DefaultAiLodNearRadius;
        [XmlAttribute]
        public float AiLodMidRadius { get; set; } = DefaultAiLodMidRadius;
        [XmlAttribute]
        public bool AiLodEnabled { get; set; } = true;
    }
}
