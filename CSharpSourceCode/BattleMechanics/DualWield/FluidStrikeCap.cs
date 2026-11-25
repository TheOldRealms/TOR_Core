using System;

namespace TOR_Core.BattleMechanics.DualWield;

/// <summary>
/// Adaptive cap on how many NPC left-strikes can run concurrently.
/// Watches frame time and the fraction of frame budget spent on
/// strike processing; raises the cap when the game is comfortably
/// above 55 fps AND strike cost is &lt;2% of frame, lowers it when
/// the game drops below 40 fps AND strike cost is &gt;5%.
///
/// Prevents large melee brawls with many dual-wielders from tanking
/// frame-rate -- individual strikes aren't skipped, just queued
/// against the current cap.
/// </summary>
public sealed class FluidStrikeCap
{
	public const int Min = 16;

	public const int Max = 128;

	public const int Start = 48;

	public const int Step = 4;

	public const float RaiseFps = 55f;

	public const float LowerFps = 40f;

	public const float Every = 0.5f;

	public const float CheapShare = 0.02f;

	public const float CostlyShare = 0.05f;

	private float _dt = 1f / 60f;

	private float _share = 0.035f;

	private float _in = 0.5f;

	public int Cap { get; private set; } = 48;

	/// <summary>
	/// Runs one sample of the adaptive controller. Accumulates the
	/// moving-average frame time and strike-cost share, then once
	/// every <see cref="Every"/> seconds decides to raise / lower /
	/// hold the cap. Returns the current <see cref="Cap"/>.
	/// </summary>
	public int Update(float dt, float strikeSeconds = 0f)
	{
		if (dt <= 0f || dt > 0.5f)
		{
			return Cap;
		}
		float num = Math.Min(1f, dt);
		_dt += (dt - _dt) * num;
		_share += (Math.Max(0f, strikeSeconds) / dt - _share) * num;
		if ((_in -= dt) > 0f)
		{
			return Cap;
		}
		_in = 0.5f;
		float num2 = 1f / Math.Max(0.0001f, _dt);
		if (num2 < 40f && _share > 0.05f)
		{
			Cap = Math.Max(16, Cap - 4);
		}
		else if (num2 >= 55f || _share < 0.02f)
		{
			Cap = Math.Min(128, Cap + 4);
		}
		return Cap;
	}
}
