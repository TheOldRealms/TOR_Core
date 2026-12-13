using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Xml;
using TaleWorlds.Library;

namespace TOR_Core.BattleMechanics.DualWield;

/// <summary>
/// Reads the vanilla <c>combat_parameters.xml</c> once and caches each
/// weapon action's "collision window" -- the normalised animation
/// progress range [start, end] during which a swing can actually
/// register a hit. Used by the left-strike pipeline to know when
/// the off-hand blade's cylinder sweep should check for contacts.
/// Falls back to [0.30, 0.55] if the file is missing or the
/// action-id has no combat parameter registered.
/// </summary>
public static class CombatWindows
{
	public struct Window
	{
		public float Start;

		public float End;

		public bool Contains(float progress)
		{
			if (progress >= Start)
			{
				return progress <= End;
			}
			return false;
		}
	}

	private static readonly Window Fallback = new Window
	{
		Start = 0.3f,
		End = 0.55f
	};

	private static Dictionary<string, Window> _byId;

	/// <summary>
	/// Resolves a swing action name to the combat_parameter id that
	/// vanilla associates with it (e.g. attack_1h -&gt; combat_1h).
	/// Delegates to <see cref="DualWieldRules.CombatParameterFor"/>
	/// so the mapping rules live in one place.
	/// </summary>
	public static string ParameterIdFor(string actionName)
	{
		return DualWieldRules.CombatParameterFor(actionName);
	}

	/// <summary>
	/// Returns the collision window for an action name, allowing
	/// <see cref="DualWieldRules.AdjustWindow"/> to nudge the start/end
	/// for specific DW cases (edge-lead on left strikes, dagger
	/// windows, etc). Returns <c>Fallback</c> if no mapping exists.
	/// </summary>
	public static Window For(string actionName)
	{
		Load();
		string text = ParameterIdFor(actionName);
		if (text != null && _byId.TryGetValue(text, out var value))
		{
			DualWieldRules.AdjustWindow(actionName, ref value.Start, ref value.End);
			return value;
		}
		return Fallback;
	}

	private static void Load()
	{
		if (_byId != null)
		{
			return;
		}
		_byId = new Dictionary<string, Window>();
		try
		{
			string text = Path.Combine(BasePath.Name, "Modules/Native/ModuleData/combat_parameters.xml");
			if (!File.Exists(text))
			{
				DualWieldLog.Log("[CombatWindows] not found: " + text);
				return;
			}
			XmlDocument xmlDocument = new XmlDocument();
			xmlDocument.Load(text);
			foreach (XmlNode item in xmlDocument.GetElementsByTagName("combat_parameter"))
			{
				XmlAttributeCollection attributes = item.Attributes;
				if (attributes != null)
				{
					XmlAttribute xmlAttribute = attributes["id"];
					XmlAttribute xmlAttribute2 = attributes["collision_check_starting_percent"];
					XmlAttribute xmlAttribute3 = attributes["collision_check_ending_percent"];
					if (xmlAttribute != null && xmlAttribute2 != null && xmlAttribute3 != null && float.TryParse(xmlAttribute2.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var result) && float.TryParse(xmlAttribute3.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var result2))
					{
						_byId[xmlAttribute.Value] = new Window
						{
							Start = result,
							End = result2
						};
					}
				}
			}
			DualWieldLog.Log($"[CombatWindows] {_byId.Count} collision windows from combat_parameters.xml");
		}
		catch (Exception ex)
		{
			DualWieldLog.Log("[CombatWindows] failed: " + ex.Message);
		}
	}
}
