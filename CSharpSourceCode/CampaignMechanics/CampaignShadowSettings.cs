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
/// Campaign-map shadow tuning knobs exposed as main-menu toggles. Both affect
/// the campaign map scene only; neither touches combat missions.
/// Settings persist to a small XML file under the user's Bannerlord
/// <c>Configs</c> folder so the choice survives between sessions.
/// </summary>
public static class CampaignShadowSettings
{
    private const float ReducedRadiusValue = 0.25f;
    private const float FullRadiusValue = 1.0f;
    private const float ReapplyIntervalSeconds = 0.5f;
    private const string PrefsFileName = "TOR_ShadowPrefs.xml";

    private static bool _reducedRadius = true;
    private static bool _shadowsDisabled;
    private static bool _loaded;
    private static Scene _lastScene;
    private static float _reapplyTimer;

    public static bool ReducedRadius => _reducedRadius;
    public static bool ShadowsDisabled => _shadowsDisabled;

    /// <summary>
    /// Writes the reduced shadow radius preference and persists it to disk.
    /// </summary>
    public static void SetReducedRadius(bool value)
    {
        if (_reducedRadius == value) return;
        _reducedRadius = value;
        Save();
    }

    /// <summary>
    /// Writes the shadows-disabled preference and persists it to disk.
    /// </summary>
    public static void SetShadowsDisabled(bool value)
    {
        if (_shadowsDisabled == value) return;
        _shadowsDisabled = value;
        Save();
    }

    /// <summary>
    /// Reads persisted shadow preferences from disk. Safe to call multiple
    /// times; subsequent calls are a no-op.
    /// </summary>
    public static void EnsureLoaded()
    {
        if (_loaded) return;
        _loaded = true;
        try
        {
            var path = GetPrefsPath();
            if (!File.Exists(path)) return;
            using var stream = File.OpenRead(path);
            var ser = new XmlSerializer(typeof(ShadowPrefs));
            if (ser.Deserialize(stream) is ShadowPrefs prefs)
            {
                _reducedRadius = prefs.ReducedRadius;
                _shadowsDisabled = prefs.ShadowsDisabled;
            }
        }
        catch (Exception e)
        {
            TORCommon.Log("TOR shadow prefs read failed: " + e.Message, NLog.LogLevel.Warn);
        }
    }

    /// <summary>
    /// Applies the current settings to the active map scene. Called from
    /// SubModule.OnApplicationTick. Inert when the player is not on the map.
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
            scene.SetDynamicShadowmapCascadesRadiusMultiplier(_reducedRadius ? ReducedRadiusValue : FullRadiusValue);
            if (entering)
            {
                map.SceneLayer.SetSceneUsesShadows(!_shadowsDisabled);
            }
            _lastScene = scene;
            _reapplyTimer = 0f;
        }
    }

    /// <summary>
    /// Re-applies <see cref="SetSceneUsesShadows"/> on the currently active
    /// map scene so toggles from the main menu propagate if the player
    /// returns to an already-live map.
    /// </summary>
    public static void ApplyShadowsFlagImmediate()
    {
        var map = MapScreen.Instance;
        if (map?.MapScene == null) return;
        map.SceneLayer.SetSceneUsesShadows(!_shadowsDisabled);
    }

    /// <summary>
    /// Writes the current preferences to the persistence file. Swallows IO
    /// errors with a log entry since a failed save is not a game breaker.
    /// </summary>
    private static void Save()
    {
        try
        {
            var path = GetPrefsPath();
            Directory.CreateDirectory(IOPath.GetDirectoryName(path));
            using var stream = File.Create(path);
            var ser = new XmlSerializer(typeof(ShadowPrefs));
            ser.Serialize(stream, new ShadowPrefs { ReducedRadius = _reducedRadius, ShadowsDisabled = _shadowsDisabled });
        }
        catch (Exception e)
        {
            TORCommon.Log("TOR shadow prefs write failed: " + e.Message, NLog.LogLevel.Warn);
        }
    }

    /// <summary>
    /// Resolves the full path to the preferences XML under the user's
    /// Bannerlord Configs directory.
    /// </summary>
    private static string GetPrefsPath()
    {
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        return IOPath.Combine(documents, "Mount and Blade II Bannerlord", "Configs", PrefsFileName);
    }

    [Serializable]
    public class ShadowPrefs
    {
        [XmlAttribute]
        public bool ReducedRadius { get; set; } = true;
        [XmlAttribute]
        public bool ShadowsDisabled { get; set; }
    }
}
