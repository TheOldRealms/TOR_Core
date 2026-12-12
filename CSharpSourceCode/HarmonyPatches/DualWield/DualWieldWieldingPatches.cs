using System;
using System.Collections.Generic;
using TOR_Core.BattleMechanics.DualWield;
using TOR_Core.Extensions;
using HarmonyLib;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace TOR_Core.HarmonyPatches.DualWield;

/// <summary>
/// The central wield-state manager for DualWield. Postfix on
/// <c>OnWieldedItemIndexChange</c> runs every time any hand's
/// wielded slot changes and keeps the dual-wield pair coherent:
/// re-pairs the off-hand when the mainhand changes, clears the
/// off-hand when the mainhand goes empty, maintains the player's
/// "left as main" draw gesture, re-attaches claws (natural
/// weapons) that the engine tries to sheath mid-combat, and
/// publishes helper APIs used by the sibling DualWield patches
/// (<c>ForceOffHandPairing</c>, <c>PrepareLeftAsMain</c>,
/// <c>ScrollUp</c>/<c>Down</c>, <c>TryGetPlayerLeft</c>, etc).
///
/// Problem: vanilla's wield pipeline fires one event — "slot X is
/// now in hand Y" — and has no notion of "these two slots form a
/// dual-wield pair, keep them in lockstep". When the engine
/// un-wields the off-hand for ANY reason (weapon-rater decision,
/// ranged swap, animation state change, formation order) the pair
/// breaks and vanilla will never put it back. For natural-weapon
/// loadouts (slaangor claws) this means the agent silently drops
/// to single-wielding ~90 ms after spawn even though both items
/// are still in equipment slots.
///
/// Why not non-patching: the agent's wielded-item-change event is
/// the only reliable moment where we know a hand just changed AND
/// the engine has settled its own state. A MissionBehavior watching
/// for changes would miss sub-frame re-wield loops; reflecting on
/// <c>Agent</c> internals every frame would be worse. The one
/// postfix also publishes a <c>_isAutoEquipping</c> re-entry guard
/// so our own re-wields don't recursively fire the same path.
///
/// Scope: single postfix on <c>Agent.OnWieldedItemIndexChange</c>,
/// taking <c>(isOffHand, isWieldedInstantly, isWieldedOnSpawn)</c>
/// as its decision inputs. Off-hand events route to re-pair carve-
/// outs (claws stay in hand) + the player-left tracking table.
/// Main-hand events drive <c>ForceOffHandPairing</c> for NPCs and
/// player left-as-main reshuffling. Hard-gated on
/// <c>DualWieldMissionBehavior.IsActive</c> and the <c>_isAutoEquipping</c>
/// flag so the postfix is a no-op outside missions and during our
/// own synchronous re-wields.
/// </summary>
[HarmonyPatchCategory("LatePatches")]
[HarmonyPatch(typeof(Agent), "OnWieldedItemIndexChange")]
public static class DualWieldWieldingPatches
{
	private sealed class LeftGesture
	{
		public EquipmentIndex Slot;

		public string Equip;

		public float Arrived;
	}

	private sealed class LeftSheath
	{
		public int Action;

		public float TakeOutAt;

		public float Until;

		public string Name;
	}

	private static bool _isAutoEquipping;

	private static readonly Dictionary<int, EquipmentIndex> _trackedOffHand = new Dictionary<int, EquipmentIndex>();

	private static readonly HashSet<int> _singleByChoice = new HashSet<int>();

	private static readonly Dictionary<int, EquipmentIndex> _playerLeft = new Dictionary<int, EquipmentIndex>();

	private const float LeftGestureSeconds = 2f;

	private static readonly Dictionary<int, KeyValuePair<EquipmentIndex, float>> _leftDrawing = new Dictionary<int, KeyValuePair<EquipmentIndex, float>>();

	private static readonly Dictionary<int, LeftGesture> _leftGesture = new Dictionary<int, LeftGesture>();

	private static readonly Dictionary<int, LeftGesture> _leftSeen = new Dictionary<int, LeftGesture>();

	private static readonly Dictionary<int, LeftSheath> _leftSheathing = new Dictionary<int, LeftSheath>();

	private static bool LeftGestures
	{
		get
		{
			try
			{
				return DualWieldSettings.Get().LeftDrawGesture;
			}
			catch
			{
				return true;
			}
		}
	}

	[HarmonyPostfix]
	public static void Postfix(Agent __instance, bool isOffHand, bool isWieldedInstantly, bool isWieldedOnSpawn)
	{
		long started = DualWieldPerf.Start();
		try
		{
			if (!DualWieldMissionBehavior.IsActive || _isAutoEquipping)
			{
				return;
			}
			if (DualWieldLog.Unlimited)
			{
				DualWieldLog.Log(string.Format("[Wield] OnWieldedItemIndexChange: agent={0}, isOffHand={1}, instant={2}, onSpawn={3}", new object[4]
				{
					(__instance != null) ? __instance.Name : null,
					isOffHand,
					isWieldedInstantly,
					isWieldedOnSpawn
				}));
			}
			if (Mission.Current == null || !DualWieldSettings.Get().EnableDualWield || __instance == null || !__instance.IsHuman)
			{
				return;
			}
			if (isOffHand)
			{
				// The engine un-wields natural-weapon offhands (claws) shortly
				// after Yotthani's spawn-postfix attaches them -- confirmed
				// via DW log: nine isOffHand=True events (one per slaangor)
				// ~90ms after AttachOffHandWeapon fires, with no re-wield.
				// This carve-out re-attaches when the offhand is empty and
				// slot 1 holds a DualWield-governed item.
				if (DualWieldStateManager.IsDualWielding(__instance)
					&& __instance.GetOffhandWieldedItemIndex() == (EquipmentIndex)(-1)
					&& __instance.Equipment[(EquipmentIndex)1].Item?.IsDualWieldItem() == true)
				{
					ForceOffHandPairing(__instance, isWieldedInstantly, isWieldedOnSpawn);
				}
				return;
			}
			if (!DualWieldStateManager.IsDualWielding(__instance))
			{
				if (DualWieldLog.Unlimited)
				{
					DualWieldLog.Log("[Wield] Agent " + __instance.Name + ": NOT in StateManager, skipping");
				}
			}
			else
			{
				ForceOffHandPairing(__instance, isWieldedInstantly, isWieldedOnSpawn);
			}
		}
		catch (Exception ex)
		{
			DualWieldLog.Log($"[Wield] ERROR: {ex}");
			DualWieldSettings.DebugLog("WieldingPatch error: " + ex.Message);
		}
		finally
		{
			DualWieldPerf.Stop(5, started);
		}
	}

	/// <summary>
	/// Public re-pair entry point: given an agent whose mainhand is a
	/// 1h melee weapon but off-hand is empty (or the wrong weapon),
	/// finds a valid partner weapon in equipment and wields it in the
	/// off-hand. Called from the spawn postfix, the un-wield carve-
	/// out, and the ranged hybrid "pair again" path. Early-outs if
	/// mainhand is empty / not 1h melee / shield.
	/// </summary>
	public static void ForceOffHandPairing(Agent agent, bool instant = true, bool onSpawn = false)
	{
		if (agent == null || Mission.Current == null)
		{
			return;
		}
		DualWieldMissionBehavior missionBehavior = Mission.Current.GetMissionBehavior<DualWieldMissionBehavior>();
		if (missionBehavior == null)
		{
			return;
		}
		EquipmentIndex primaryWieldedItemIndex = agent.GetPrimaryWieldedItemIndex();
		if (DualWieldLog.Unlimited)
		{
			DualWieldLog.Log($"[Wield] ForceOffHandPairing: agent={agent.Name}, mainSlot={primaryWieldedItemIndex}, onSpawn={onSpawn}");
		}
		if ((int)primaryWieldedItemIndex == -1)
		{
			_trackedOffHand.Remove(agent.Index);
			if (DualWieldLog.Unlimited)
			{
				DualWieldLog.Log("[Wield] No weapon wielded → removing off-hand");
			}
			missionBehavior.RemoveOffHandAttachment(agent);
			return;
		}
		MissionWeapon weapon = agent.Equipment[primaryWieldedItemIndex];
		if (weapon.IsEmpty || !IsOneHandedMeleeWeapon(weapon))
		{
			_trackedOffHand.Remove(agent.Index);
			if (DualWieldLog.Unlimited)
			{
				DualWieldLog.Log("[Wield] Main weapon not 1h melee → removing off-hand");
			}
			missionBehavior.RemoveOffHandAttachment(agent);
			return;
		}
		if (agent.IsPlayerControlled && _singleByChoice.Contains(agent.Index))
		{
			_trackedOffHand.Remove(agent.Index);
			missionBehavior.RemoveOffHandAttachment(agent);
			ClearHeldOffhand(agent, "single weapon by choice");
			return;
		}
		if (agent.IsPlayerControlled && !HasXmlOffhandItem(agent))
		{
			EquipmentIndex val = ChooseLeft(agent, primaryWieldedItemIndex);
			if ((int)val != -1)
			{
				SetLeftSlot(agent, val);
				AttachPartner(agent, missionBehavior, val, primaryWieldedItemIndex);
			}
			else
			{
				_trackedOffHand.Remove(agent.Index);
				missionBehavior.RemoveOffHandAttachment(agent);
			}
			return;
		}
		for (EquipmentIndex val2 = (EquipmentIndex)0; (int)val2 < 5; val2 = (EquipmentIndex)(val2 + 1))
		{
			if (val2 == primaryWieldedItemIndex || ((int)val2 != 1 && (int)val2 != 4 && !CarriesOffhandFlag(agent.Equipment[val2])))
			{
				continue;
			}
			MissionWeapon weapon2 = agent.Equipment[val2];
			if (!weapon2.IsEmpty && IsOneHandedMeleeWeapon(weapon2))
			{
				if (DualWieldLog.Unlimited)
				{
					DualWieldLog.Log($"[Wield] Found partner: slot {(int)val2}, main: slot {(int)primaryWieldedItemIndex}");
				}
				AttachPartner(agent, missionBehavior, val2, primaryWieldedItemIndex);
				return;
			}
		}
		_trackedOffHand.Remove(agent.Index);
		if (DualWieldLog.Unlimited)
		{
			DualWieldLog.Log("[Wield] No partner 1h weapon found → removing off-hand");
		}
		missionBehavior.RemoveOffHandAttachment(agent);
	}

	/// <summary>
	/// Latches onto a dual-wield pair that the engine has ALREADY
	/// established on its own (both hands hold valid 1h melee weapons).
	/// Registers the agent in the state manager and tracks the off-hand
	/// slot so our wield-change postfix knows what pair to maintain.
	/// Used when an NPC loadout naturally produces a DW state without
	/// going through our ForceOffHandPairing path.
	/// </summary>
	public static void AdoptHeldOffhand(Agent agent, DualWieldMissionBehavior behavior)
	{
		EquipmentIndex offhandWieldedItemIndex = agent.GetOffhandWieldedItemIndex();
		EquipmentIndex primaryWieldedItemIndex = agent.GetPrimaryWieldedItemIndex();
		if ((int)offhandWieldedItemIndex == -1 || (int)primaryWieldedItemIndex == -1 || offhandWieldedItemIndex == primaryWieldedItemIndex || !IsOneHandedMeleeWeapon(agent.Equipment[offhandWieldedItemIndex]) || !IsOneHandedMeleeWeapon(agent.Equipment[primaryWieldedItemIndex]))
		{
			return;
		}
		if (agent.IsPlayerControlled && _singleByChoice.Contains(agent.Index))
		{
			if (!_leftSheathing.ContainsKey(agent.Index))
			{
				ClearHeldOffhand(agent, "single weapon by choice");
			}
			return;
		}
		_isAutoEquipping = true;
		try
		{
			behavior.AttachOffHandWeapon(agent, offhandWieldedItemIndex);
			_trackedOffHand[agent.Index] = offhandWieldedItemIndex;
		}
		finally
		{
			_isAutoEquipping = false;
		}
		string name = agent.Name;
		object arg = (int)offhandWieldedItemIndex;
		MissionWeapon val = agent.Equipment[offhandWieldedItemIndex];
		ItemObject item = val.Item;
		DualWieldLog.Log($"[Wield] {name}: left hand took slot {arg} '{((item != null) ? ((MBObjectBase)item).StringId : null)}' on its own - dual wield on");
	}

	/// <summary>
	/// Wipes every per-agent tracking dictionary used by the wielding
	/// patch (off-hand slots, player-left table, draw-gesture state,
	/// sheath timers, etc). Called on mission teardown so nothing
	/// from the previous mission leaks into the next.
	/// </summary>
	public static void ClearTrackingState()
	{
		_trackedOffHand.Clear();
		_singleByChoice.Clear();
		_playerLeft.Clear();
		_leftDrawing.Clear();
		_leftGesture.Clear();
		_leftSeen.Clear();
		_leftSheathing.Clear();
	}

	/// <summary>
	/// Low-level partner attach: wraps a <c>AttachOffHandWeapon</c>
	/// call in the <c>_isAutoEquipping</c> re-entry guard so our own
	/// re-wield doesn't recursively trip our wield-change postfix.
	/// Records the paired slot for later tracking.
	/// </summary>
	private static void AttachPartner(Agent agent, DualWieldMissionBehavior behavior, EquipmentIndex slot, EquipmentIndex mainIndex)
	{
		_isAutoEquipping = true;
		try
		{
			behavior.AttachOffHandWeapon(agent, slot);
			_trackedOffHand[agent.Index] = slot;
			if (DualWieldSettings.Get().DebugMode)
			{
				DualWieldSettings.DebugLog($"Paired off-hand slot {(int)slot} (main: slot {(int)mainIndex})");
			}
		}
		finally
		{
			_isAutoEquipping = false;
		}
	}

	/// <summary>
	/// Look up which equipment slot the player explicitly chose to be
	/// their off-hand (via draw-left-as-main or scroll-cycle). Used by
	/// <see cref="DualWieldOffhandFlagsPatch"/> to distinguish the
	/// player's chosen off-hand from the auto-paired NPC one.
	/// Returns false (and <c>left = -1</c>) if the agent hasn't made
	/// an explicit off-hand choice yet.
	/// </summary>
	internal static bool TryGetPlayerLeft(Agent agent, out EquipmentIndex left)
	{
		left = (EquipmentIndex)(-1);
		if (agent != null)
		{
			return _playerLeft.TryGetValue(agent.Index, out left);
		}
		return false;
	}

	/// <summary>
	/// Gate helper used by the player-only interception patches
	/// (DualWieldDrawLeftAsMainPatch, DualWieldScrollPatch): returns
	/// true when the given agent is the main player, the DW mission
	/// behavior is active, and DW is enabled. <c>behavior</c> comes
	/// back populated for the caller to act on. Also suppresses when
	/// the <c>_isAutoEquipping</c> re-entry guard is set.
	/// </summary>
	internal static bool OwnsPlayerWield(Agent agent, out DualWieldMissionBehavior behavior)
	{
		behavior = null;
		if (!DualWieldMissionBehavior.IsActive || _isAutoEquipping)
		{
			return false;
		}
		if (agent == null || !agent.IsMainAgent || !agent.IsActive() || Mission.Current == null)
		{
			return false;
		}
		if (!DualWieldSettings.Get().EnableDualWield || !DualWieldStateManager.IsDualWielding(agent))
		{
			return false;
		}
		behavior = Mission.Current.GetMissionBehavior<DualWieldMissionBehavior>();
		return behavior != null;
	}

	/// <summary>
	/// True if the agent carries any item with the HeldInOffHand
	/// item flag (<c>0x80000</c>) in their equipment. Used to
	/// distinguish naturally-off-hand items (torches, chalices,
	/// etc.) from regular 1h weapons that we're putting in the
	/// off-hand via DW logic.
	/// </summary>
	private static bool HasXmlOffhandItem(Agent agent)
	{
		for (EquipmentIndex val = (EquipmentIndex)0; (int)val <= 3; val = (EquipmentIndex)(val + 1))
		{
			if (CarriesOffhandFlag(agent.Equipment[val]))
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// Returns the agent's currently tracked off-hand slot, or
	/// <c>EquipmentIndex.None</c> if they aren't paired. Helper for
	/// the scroll-cycle / reshuffle paths that need to know "what's
	/// currently the player's left" before computing the next state.
	/// </summary>
	private static EquipmentIndex LeftSlotOf(Agent agent)
	{
		for (EquipmentIndex val = (EquipmentIndex)0; (int)val <= 3; val = (EquipmentIndex)(val + 1))
		{
			if (CarriesOffhandFlag(agent.Equipment[val]))
			{
				return val;
			}
		}
		if (_playerLeft.TryGetValue(agent.Index, out var value))
		{
			return value;
		}
		if (IsOneHandedMeleeWeapon(agent.Equipment[(EquipmentIndex)1]))
		{
			return (EquipmentIndex)1;
		}
		return (EquipmentIndex)(-1);
	}

	/// <summary>
	/// Picks which equipment slot should become the player's off-hand
	/// given their current mainhand. Iterates slots 0-3 looking for
	/// the next populated 1h melee weapon that isn't the mainhand
	/// itself. Returns <c>None</c> if no candidate exists.
	/// </summary>
	private static EquipmentIndex ChooseLeft(Agent agent, EquipmentIndex main)
	{
		EquipmentIndex val = LeftSlotOf(agent);
		if ((int)val != -1 && val != main && IsOneHandedMeleeWeapon(agent.Equipment[val]))
		{
			return val;
		}
		if (!HasXmlOffhandItem(agent))
		{
			bool[] array = new bool[4];
			for (int i = 0; i < 4; i++)
			{
				array[i] = IsOneHandedMeleeWeapon(agent.Equipment[(EquipmentIndex)i]);
			}
			int num = DualWieldRules.LeftSlot((int)main, -1, array);
			if (num < 0)
			{
				return (EquipmentIndex)(-1);
			}
			return (EquipmentIndex)num;
		}
		return (EquipmentIndex)(-1);
	}

	/// <summary>
	/// Predicate: is this weapon eligible to BE the mainhand of a
	/// dual-wield pair? True for non-empty 1h melee weapons.
	/// Used when scrolling to pick the next valid mainhand in the
	/// cycle.
	/// </summary>
	private static bool MainHandCandidate(MissionWeapon weapon)
	{
		if (weapon.IsEmpty || weapon.Item == null || weapon.CurrentUsageItem == null)
		{
			return false;
		}
		switch (((object)weapon.Item.Type/*cast due to constrained. prefix*/).ToString())
		{
		case "Arrows":
		case "Bolts":
		case "SlingStones":
		case "Bullets":
		case "Shield":
		case "Banner":
			return false;
		default:
			return true;
		}
	}

	/// <summary>
	/// Handles mousewheel-up weapon cycle for a dual-wielding player.
	/// Rotates through DW-coherent pair combinations: if currently
	/// single-wielding and another 1h is available, pair in; if
	/// already dual, cycle to the next (main, off) pair; if no more
	/// pairs available, fall through to vanilla cycle. Returns true
	/// if we handled the scroll (suppress vanilla).
	/// </summary>
	internal static bool ScrollUp(Agent agent, DualWieldMissionBehavior behavior, EquipmentIndex main)
	{
		FinishLeftSheath(agent, "put away, the wheel was turned again");
		_leftDrawing.Remove(agent.Index);
		bool flag = DualWieldStateManager.IsPaired(agent);
		EquipmentIndex val = LeftSlotOf(agent);
		int num = (((int)main > 3) ? (-1) : ((int)main));
		for (int i = 1; i <= 4; i++)
		{
			int num2 = (num + i) % 4;
			if (num2 == (int)main)
			{
				break;
			}
			EquipmentIndex val2 = (EquipmentIndex)num2;
			if ((!flag || val2 != val) && MainHandCandidate(agent.Equipment[val2]) && !CarriesOffhandFlag(agent.Equipment[val2]))
			{
				string arg = (flag ? "pair" : "single");
				object arg2 = num2 + 1;
				MissionWeapon val3 = agent.Equipment[val2];
				ItemObject item = val3.Item;
				DualWieldLog.Log($"[Wield] wheel up ({arg}): slot {arg2} '{((item != null) ? ((MBObjectBase)item).StringId : null)}'");
				agent.TryToWieldWeaponInSlot(val2, (Agent.WeaponWieldActionType)0, false);
				return true;
			}
		}
		if (flag)
		{
			PutLeftAway(agent, behavior, "wheel up past the last combination");
		}
		return true;
	}

	/// <summary>
	/// Reads the current equip-weapon animation on animation channel 1
	/// (the off-hand channel). Returns the action name + normalised
	/// progress through the clip, or ("", 0) if no equip clip is
	/// running right now.
	/// </summary>
	private static string EquipActionNow(Agent agent, out float progress)
	{
		progress = 0f;
		for (int num = 1; num >= 0; num--)
		{
			try
			{
				string text = ActionCache.NameOf(agent.GetCurrentAction(num));
				if (!string.IsNullOrEmpty(text) && text.StartsWith("act_equip_", StringComparison.Ordinal))
				{
					progress = agent.GetCurrentActionProgress(num);
					return text;
				}
			}
			catch
			{
			}
		}
		return null;
	}

	/// <summary>
	/// Given a draw/equip action name, finds its matching sheath
	/// action (reverse-direction animation) so an aborted draw can
	/// be played out via its unsheath counterpart. Returns the
	/// cached <see cref="ActionIndexCache"/> and the resolved name.
	/// </summary>
	private static ActionIndexCache SheathTwin(string equip, out string name)
	{
		string text = equip.Substring("act_equip_".Length);
		name = "act_tor_dwc_unequip_" + text;
		ActionIndexCache result = ActionCache.Get(name);
		if (result.Index < 0 && text.EndsWith("_left_stance", StringComparison.Ordinal))
		{
			name = "act_tor_dwc_unequip_" + text.Substring(0, text.Length - "_left_stance".Length);
			result = ActionCache.Get(name);
		}
		return result;
	}

	/// <summary>
	/// Kicks off the left-hand sheathing sequence: picks the
	/// appropriate sheath animation for the held item, schedules
	/// the "actually un-wield" callback for mid-animation, and
	/// registers an entry in <c>_leftSheathing</c> so the tick
	/// path knows a sheath is in-flight. Returns false if the item
	/// has no matching sheath animation.
	/// </summary>
	private static bool StartLeftSheath(Agent agent, EquipmentIndex held)
	{
		try
		{
			if (!_leftGesture.TryGetValue(agent.Index, out var value) || value.Slot != held || string.IsNullOrEmpty(value.Equip))
			{
				return false;
			}
			ActionIndexCache val = SheathTwin(value.Equip, out var name);
			if (val.Index < 0)
			{
				return false;
			}
			if (!agent.SetActionChannel(1, ref val, true, (AnimFlags)0, 0f, 1f, -0.2f, 0.4f, 0f, false, -0.2f, 0, true))
			{
				return false;
			}
			float takeOutAt = Math.Max(0.35f, Math.Min(0.9f, 1f - value.Arrived));
			_leftSheathing[agent.Index] = new LeftSheath
			{
				Action = val.Index,
				TakeOutAt = takeOutAt,
				Until = Mission.Current.CurrentTime + 2f,
				Name = name
			};
			return true;
		}
		catch (Exception ex)
		{
			DualWieldLog.Log("[Wield] the sheath gesture failed: " + ex.Message);
			return false;
		}
	}

	/// <summary>
	/// Terminal step of the sheath sequence: calls
	/// <see cref="ClearHeldOffhand"/> to actually un-wield the
	/// off-hand (now that the animation is past the "contact point"
	/// where the weapon leaves the hand) and clears the sheath
	/// tracking entry.
	/// </summary>
	private static void FinishLeftSheath(Agent agent, string why)
	{
		if (_leftSheathing.TryGetValue(agent.Index, out var _))
		{
			_leftSheathing.Remove(agent.Index);
			ClearHeldOffhand(agent, why);
			PlayLeftSound(agent, "event:/mission/combat/equip/sword_unequip");
		}
	}

	/// <summary>
	/// Counterpart to <see cref="StartLeftSheath"/>: fires the draw
	/// animation for the left-hand weapon and registers a
	/// <c>_leftDrawing</c> entry. Used when the player cycles to a
	/// paired loadout and the off-hand needs to be visibly drawn.
	/// </summary>
	private static bool DrawLeft(Agent agent, EquipmentIndex left)
	{
		if (!LeftGestures)
		{
			return false;
		}
		try
		{
			SetLeftSlot(agent, left);
			_isAutoEquipping = true;
			try
			{
				agent.TryToWieldWeaponInSlot(left, (Agent.WeaponWieldActionType)0, false);
			}
			finally
			{
				_isAutoEquipping = false;
			}
			_leftDrawing[agent.Index] = new KeyValuePair<EquipmentIndex, float>(left, Mission.Current.CurrentTime + 2f);
			return true;
		}
		catch (Exception ex)
		{
			DualWieldLog.Log("[Wield] drawing the left weapon failed: " + ex.Message);
			return false;
		}
	}

	/// <summary>
	/// Per-tick driver for the left-hand draw and sheath gesture
	/// state machines. Advances entries in <c>_leftGesture</c> and
	/// <c>_leftSheathing</c>, fires the "actually wield" / "actually
	/// un-wield" callbacks at the right animation progress. Called
	/// from the mission behavior's main tick for the player only.
	/// </summary>
	internal static void TickLeftGestures(Agent agent, DualWieldMissionBehavior behavior)
	{
		if (agent == null || Mission.Current == null)
		{
			return;
		}
		float currentTime = Mission.Current.CurrentTime;
		if (_leftDrawing.TryGetValue(agent.Index, out var value))
		{
			string text = EquipActionNow(agent, out var progress);
			if (text != null)
			{
				_leftSeen[agent.Index] = new LeftGesture
				{
					Slot = value.Key,
					Equip = text,
					Arrived = progress
				};
			}
			if (agent.GetOffhandWieldedItemIndex() == value.Key)
			{
				_leftDrawing.Remove(agent.Index);
				if (_leftSeen.TryGetValue(agent.Index, out var value2) && value2.Slot == value.Key)
				{
					_leftGesture[agent.Index] = value2;
					DualWieldLog.Log($"[Wield] left draw: the engine played {value2.Equip}, the weapon was in the hand at progress {value2.Arrived:0.00}");
				}
				else
				{
					_leftGesture.Remove(agent.Index);
					DualWieldLog.Log("[Wield] left draw: no equip action seen on the agent - no gesture to put it away with");
				}
				_leftSeen.Remove(agent.Index);
				if (!DualWieldStateManager.IsPaired(agent))
				{
					AdoptHeldOffhand(agent, behavior);
				}
			}
			else if (currentTime >= value.Value)
			{
				_leftDrawing.Remove(agent.Index);
				_leftSeen.Remove(agent.Index);
				DualWieldLog.Log($"[Wield] {agent.Name}: the engine did not draw the left weapon (slot {value.Key + 1}) - set into the hand");
				if (!_singleByChoice.Contains(agent.Index))
				{
					ForceOffHandPairing(agent);
				}
			}
		}
		if (!_leftSheathing.TryGetValue(agent.Index, out var value3))
		{
			return;
		}
		bool flag = false;
		float num = 1f;
		try
		{
			ActionIndexCache currentAction = agent.GetCurrentAction(1);
			flag = currentAction.Index == value3.Action;
			if (flag)
			{
				num = agent.GetCurrentActionProgress(1);
			}
		}
		catch
		{
		}
		if (!flag || num >= value3.TakeOutAt || currentTime >= value3.Until)
		{
			FinishLeftSheath(agent, flag ? "put away" : "put away, the gesture was cut short");
		}
	}

	/// <summary>
	/// Marks the player as "single-wielding by choice" so the DW
	/// pipeline won't auto-pair them until they explicitly opt back
	/// in via scroll / draw-left gesture. Adds them to
	/// <c>_singleByChoice</c>.
	/// </summary>
	internal static void StartSingle(Agent agent)
	{
		if (agent != null)
		{
			_singleByChoice.Add(agent.Index);
		}
	}

	/// <summary>
	/// True if the weapon is non-empty and its current usage item is
	/// a shield. Local helper so the scroll-cycle paths can quickly
	/// distinguish shields from 1h melee partners.
	/// </summary>
	private static bool IsShield(MissionWeapon weapon)
	{
		if (!weapon.IsEmpty && weapon.CurrentUsageItem != null)
		{
			return weapon.CurrentUsageItem.IsShield;
		}
		return false;
	}

	/// <summary>
	/// Scans forward from the given slot for the next populated
	/// shield in equipment. Used by the scroll-cycle path so wheeling
	/// up past a DW pair reaches a sword+shield option.
	/// </summary>
	private static EquipmentIndex NextShield(Agent agent, EquipmentIndex after)
	{
		for (int i = (((int)after != -1) ? (int)(after + 1) : 0); i <= 3; i++)
		{
			if (IsShield(agent.Equipment[(EquipmentIndex)i]))
			{
				return (EquipmentIndex)i;
			}
		}
		return (EquipmentIndex)(-1);
	}

	/// <summary>
	/// Mirror of <see cref="ScrollUp"/>: handles mousewheel-down
	/// weapon cycle for a dual-wielding player. Rotates through the
	/// coherent (main, off) pair combinations in reverse order,
	/// returning true when handled so the vanilla cycle is suppressed.
	/// </summary>
	internal static bool ScrollDown(Agent agent, DualWieldMissionBehavior behavior, EquipmentIndex main)
	{
		FinishLeftSheath(agent, "put away, the wheel was turned again");
		_leftDrawing.Remove(agent.Index);
		bool flag = DualWieldStateManager.IsPaired(agent);
		bool flag2 = IsOneHandedMeleeWeapon(agent.Equipment[main]);
		EquipmentIndex offhandWieldedItemIndex = agent.GetOffhandWieldedItemIndex();
		bool flag3 = (int)offhandWieldedItemIndex != -1 && IsShield(agent.Equipment[offhandWieldedItemIndex]);
		EquipmentIndex val = NextShield(agent, (EquipmentIndex)((!flag3) ? (-1) : ((int)offhandWieldedItemIndex)));
		EquipmentIndex val2 = (EquipmentIndex)(-1);
		if (flag2)
		{
			if (HasXmlOffhandItem(agent))
			{
				val2 = (EquipmentIndex)(flag ? (-1) : ((int)ChooseLeft(agent, main)));
			}
			else
			{
				bool[] array = new bool[4];
				for (int i = 0; i < 4; i++)
				{
					array[i] = IsOneHandedMeleeWeapon(agent.Equipment[(EquipmentIndex)i]);
				}
				int num = ((!flag || (int)offhandWieldedItemIndex == -1 || !IsOneHandedMeleeWeapon(agent.Equipment[offhandWieldedItemIndex])) ? (-1) : ((int)offhandWieldedItemIndex));
				int num2 = ((flag && num < 0) ? (-1) : DualWieldRules.NextLeftOnWheel((int)main, num, array));
				val2 = (EquipmentIndex)((num2 < 0) ? (-1) : num2);
			}
		}
		MissionWeapon val3;
		switch (DualWieldRules.WheelDownOffhand(flag, flag2, (int)val2 != -1, (int)val != -1))
		{
		case 0:
			PutLeftAway(agent, behavior, "wheel down");
			return true;
		case 1:
		{
			object arg = val + 1;
			val3 = agent.Equipment[val];
			ItemObject item2 = val3.Item;
			DualWieldLog.Log($"[Wield] wheel down: shield slot {arg} '{((item2 != null) ? ((MBObjectBase)item2).StringId : null)}' in");
			agent.TryToWieldWeaponInSlot(val, (Agent.WeaponWieldActionType)0, false);
			return true;
		}
		case 2:
		{
			if (flag)
			{
				_trackedOffHand.Remove(agent.Index);
				behavior.RemoveOffHandAttachment(agent);
				ClearHeldOffhand(agent, "wheel down to the next left weapon");
			}
			_singleByChoice.Remove(agent.Index);
			bool flag4 = DrawLeft(agent, val2);
			object[] array2 = new object[5]
			{
				val2 + 1,
				null,
				null,
				null,
				null
			};
			val3 = agent.Equipment[val2];
			ItemObject item = val3.Item;
			array2[1] = ((item != null) ? ((MBObjectBase)item).StringId : null);
			array2[2] = (flag3 ? " (the shield goes)" : "");
			array2[3] = (flag ? " (the other left weapon goes)" : "");
			array2[4] = (flag4 ? " - drawn" : " - at once");
			DualWieldLog.Log(string.Format("[Wield] wheel down: left weapon slot {0} '{1}' in{2}{3}{4}", array2));
			if (!flag4)
			{
				SetLeftSlot(agent, val2);
				ForceOffHandPairing(agent);
			}
			return true;
		}
		default:
			DualWieldLog.Log($"[Wield] wheel down: vanilla's (right hand one-handed: {flag2}, a blade for the left: {(int)val2 != -1})");
			return false;
		}
	}

	/// <summary>
	/// Clean exit from dual-wielding for the player: plays the left-
	/// sheath animation if one's available, otherwise immediately
	/// clears the held off-hand. Also tells the mission behavior to
	/// drop its off-hand attachment (visuals + stat updates). Reason
	/// string goes into the DW log for later diagnosis.
	/// </summary>
	private static void PutLeftAway(Agent agent, DualWieldMissionBehavior behavior, string why)
	{
		_singleByChoice.Add(agent.Index);
		_trackedOffHand.Remove(agent.Index);
		_leftDrawing.Remove(agent.Index);
		bool flag = false;
		EquipmentIndex val = (EquipmentIndex)(-1);
		try
		{
			val = agent.GetOffhandWieldedItemIndex();
			flag = (int)val != -1 && IsOneHandedMeleeWeapon(agent.Equipment[val]);
		}
		catch
		{
		}
		if (flag && LeftGestures)
		{
			behavior.RemoveOffHandAttachment(agent, keepInHand: true);
			if (StartLeftSheath(agent, val))
			{
				DualWieldLog.Log(string.Format("[Wield] {0}: left weapon away ({1}) with {2}, out of the hand at progress {3:0.00} - single weapon", new object[4]
				{
					agent.Name,
					why,
					_leftSheathing[agent.Index].Name,
					_leftSheathing[agent.Index].TakeOutAt
				}));
				return;
			}
		}
		behavior.RemoveOffHandAttachment(agent);
		ClearHeldOffhand(agent, why);
		if (flag && LeftGestures)
		{
			PlayLeftSound(agent, "event:/mission/combat/equip/sword_unequip");
		}
		DualWieldLog.Log("[Wield] " + agent.Name + ": left weapon away (" + why + ") - single weapon");
	}

	/// <summary>
	/// Plays a sound at the agent's left-hand position via the
	/// mission's sound manager. Used by the sheath/draw gesture code
	/// to trigger the vanilla "sheathe" / "unsheathe" sound effects
	/// at the right moment in the animation.
	/// </summary>
	private static void PlayLeftSound(Agent agent, string path)
	{
		try
		{
			int eventIdFromString = SoundEvent.GetEventIdFromString(path);
			if (eventIdFromString >= 0)
			{
				Mission.Current.MakeSound(eventIdFromString, agent.Position, false, true, agent.Index, -1);
			}
		}
		catch (Exception ex)
		{
			DualWieldLog.Log("[Wield] left weapon sound failed: " + ex.Message);
		}
	}

	/// <summary>
	/// Implements "draw this slot as main-hand while keeping the
	/// existing mainhand in the off-hand" for the player. Called from
	/// <see cref="DualWieldDrawLeftAsMainPatch"/> before vanilla's
	/// wield runs: we reshuffle so vanilla's upcoming wield puts the
	/// requested slot in main, and we put the former mainhand back
	/// via <see cref="SetLeftSlot"/>.
	/// </summary>
	internal static void PrepareLeftAsMain(Agent agent, DualWieldMissionBehavior behavior, EquipmentIndex slot)
	{
		if ((int)slot == -1 || HasXmlOffhandItem(agent))
		{
			return;
		}
		if (slot != LeftSlotOf(agent) && !IsOneHandedMeleeWeapon(agent.Equipment[slot]))
		{
			EquipmentIndex offhandWieldedItemIndex = agent.GetOffhandWieldedItemIndex();
			if ((int)offhandWieldedItemIndex != -1 && IsOneHandedMeleeWeapon(agent.Equipment[offhandWieldedItemIndex]))
			{
				FinishLeftSheath(agent, "another weapon drawn");
				_trackedOffHand.Remove(agent.Index);
				_leftDrawing.Remove(agent.Index);
				behavior.RemoveOffHandAttachment(agent);
				object arg = slot + 1;
				MissionWeapon val = agent.Equipment[slot];
				ItemObject item = val.Item;
				ClearHeldOffhand(agent, $"slot {arg} '{((item != null) ? ((MBObjectBase)item).StringId : null)}' needs the left hand");
				if (LeftGestures)
				{
					PlayLeftSound(agent, "event:/mission/combat/equip/sword_unequip");
				}
			}
		}
		else if (slot == LeftSlotOf(agent))
		{
			if (agent.GetOffhandWieldedItemIndex() == slot)
			{
				_trackedOffHand.Remove(agent.Index);
				behavior.RemoveOffHandAttachment(agent);
				ClearHeldOffhand(agent, "left weapon drawn to the right hand");
			}
			SetLeftSlot(agent, (EquipmentIndex)(-1));
		}
	}

	/// <summary>
	/// Sets the player's explicit left-hand slot choice, triggering a
	/// re-equip of both the new off-hand and the previous off-hand
	/// (which now goes back as a plain stored weapon). Diff-based --
	/// no-op if the choice hasn't changed.
	/// </summary>
	private static void SetLeftSlot(Agent agent, EquipmentIndex left)
	{
		EquipmentIndex val = LeftSlotOf(agent);
		if (val != left)
		{
			_playerLeft[agent.Index] = left;
			Reequip(agent, val, "plain (right hand)");
			Reequip(agent, left, "as the left weapon");
		}
	}

	/// <summary>
	/// Re-fires <c>EquipWeaponWithNewEntity</c> for a slot to create a
	/// fresh weapon entity — necessary when the DW pair layout changes
	/// so the engine rebuilds the visual + physics representation
	/// with the correct hand bone. Skips if the slot's weapon is
	/// already wielded on the correct hand. Wrapped in the
	/// <c>_isAutoEquipping</c> guard so our re-equip doesn't recurse.
	/// </summary>
	private static void Reequip(Agent agent, EquipmentIndex slot, string how)
	{
		if ((int)slot == -1)
		{
			return;
		}
		MissionWeapon val = agent.Equipment[slot];
		if (val.IsEmpty)
		{
			return;
		}
		if (agent.GetPrimaryWieldedItemIndex() == slot || agent.GetOffhandWieldedItemIndex() == slot)
		{
			DualWieldLog.Log($"[Wield] {agent.Name}: slot {slot + 1} is in the hand - not equipped again");
			return;
		}
		_isAutoEquipping = true;
		try
		{
			agent.EquipWeaponWithNewEntity(slot, ref val);
		}
		finally
		{
			_isAutoEquipping = false;
		}
		object[] array = new object[4]
		{
			agent.Name,
			slot + 1,
			null,
			null
		};
		ItemObject item = val.Item;
		array[2] = ((item != null) ? ((MBObjectBase)item).StringId : null);
		array[3] = how;
		DualWieldLog.Log(string.Format("[Wield] {0}: slot {1} '{2}' equipped {3}", array));
	}

	/// <summary>
	/// Drops the off-hand blade specifically so a two-handed ranged
	/// weapon can be drawn. Called from <see cref="NpcRangedHybrids"/>
	/// when a hybrid NPC's enemy moves out of melee range and they
	/// want the bow back. Removes the attachment, un-pairs, and
	/// clears the held off-hand via <see cref="ClearHeldOffhand"/>.
	/// </summary>
	internal static void ReleaseLeftForRanged(Agent agent, DualWieldMissionBehavior behavior, string why)
	{
		_trackedOffHand.Remove(agent.Index);
		behavior.RemoveOffHandAttachment(agent);
		ClearHeldOffhand(agent, why);
		if (DualWieldStateManager.IsPaired(agent))
		{
			DualWieldStateManager.SetPaired(agent, paired: false);
			try
			{
				agent.UpdateAgentProperties();
			}
			catch
			{
			}
		}
		DualWieldLog.Log("[Ranged] " + agent.Name + ": left blade away (" + why + ") - the AI may take the bow");
	}

	/// <summary>
	/// Un-wields whatever is in the off-hand via a direct
	/// <c>SetWieldedItemIndexAsClient(OffHand, -1)</c>. Carves out
	/// DualWield-governed natural weapons (claws): those are part of
	/// the body and must stay in the hand for the agent's lifetime
	/// -- the carve-out prevents the engine from sheathing claws
	/// mid-combat. Wrapped in <c>_isAutoEquipping</c> to prevent
	/// recursive re-firing of our wield-change postfix.
	/// </summary>
	private static void ClearHeldOffhand(Agent agent, string why)
	{
		try
		{
			EquipmentIndex offhandWieldedItemIndex = agent.GetOffhandWieldedItemIndex();
			// Claws (GovernedBy=DualWield) are part of the body and must stay in
			// hand for the agent's lifetime. Covers both single-hand-claw and
			// dual-wielded-claw agents; the engine must not sheath the claw
			// mid-combat.
			if ((int)offhandWieldedItemIndex != -1 && agent.Equipment[offhandWieldedItemIndex].Item?.IsDualWieldItem() == true)
			{
				return;
			}
			if ((int)offhandWieldedItemIndex != -1 && IsOneHandedMeleeWeapon(agent.Equipment[offhandWieldedItemIndex]))
			{
				_isAutoEquipping = true;
				try
				{
					agent.SetWieldedItemIndexAsClient((Agent.HandIndex)1, (EquipmentIndex)(-1), true, false, 0);
				}
				finally
				{
					_isAutoEquipping = false;
				}
				DualWieldLog.Log("[Wield] " + agent.Name + ": left hand emptied (" + why + ")");
			}
		}
		catch (Exception ex)
		{
			DualWieldLog.Log("[Wield] clear left hand failed: " + ex.Message);
		}
	}

	/// <summary>
	/// True if the weapon's item flags include HeldInOffHand
	/// (<c>0x80000</c>) AND it's a 1h melee weapon. Used to spot
	/// naturally-off-hand items (chalices etc.) that qualify as a
	/// DW partner.
	/// </summary>
	private static bool CarriesOffhandFlag(MissionWeapon weapon)
	{
		if (!weapon.IsEmpty && weapon.Item != null && (weapon.Item.ItemFlags & (ItemFlags)0x80000) != 0)
		{
			return IsOneHandedMeleeWeapon(weapon);
		}
		return false;
	}

	/// <summary>
	/// Classifier used throughout the wielding pipeline: true iff the
	/// weapon is non-empty, non-shield, and has a WeaponClass of
	/// OneHandedSword / OneHandedAxe / Mace / Dagger. Reads the
	/// current usage item so switch-configurable weapons are
	/// evaluated by what they ARE right now.
	/// </summary>
	internal static bool IsOneHandedMeleeWeapon(MissionWeapon weapon)
	{
		if (weapon.IsEmpty || weapon.CurrentUsageItem == null)
		{
			return false;
		}
		if (weapon.CurrentUsageItem.IsShield)
		{
			return false;
		}
		WeaponClass weaponClass = weapon.CurrentUsageItem.WeaponClass;
		if ((int)weaponClass != 2 && (int)weaponClass != 1 && (int)weaponClass != 4)
		{
			return (int)weaponClass == 6;
		}
		return true;
	}
}
