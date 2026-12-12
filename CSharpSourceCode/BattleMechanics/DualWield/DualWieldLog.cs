using System;
using System.IO;

namespace TOR_Core.BattleMechanics.DualWield;

/// <summary>
/// DualWield-dedicated debug log file at
/// <c>%USERPROFILE%/Documents/Mount and Blade II Bannerlord/Logs/DualWield_debug.log</c>.
/// Separate from the general TOR log so DW's high-frequency wield /
/// strike / balance entries don't drown the main log. Capped at 25 MB
/// by default; <see cref="Unlimited"/> flips the cap off for deep-dive
/// debugging. All methods are thread-safe via a single static lock.
/// </summary>
public static class DualWieldLog
{
	private const long MaxBytes = 26214400L;

	private static readonly string LogPath;

	private static readonly object Lock;

	private static StreamWriter _writer;

	private static long _written;

	private static bool _capped;

	private static DateTime _lastFlush;

	public static bool Unlimited { get; set; }

	static DualWieldLog()
	{
		Lock = new object();
		_lastFlush = DateTime.MinValue;
		try
		{
			string text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Personal), "Mount and Blade II Bannerlord", "Logs");
			Directory.CreateDirectory(text);
			LogPath = Path.Combine(text, "DualWield_debug.log");
		}
		catch
		{
			LogPath = null;
		}
	}

	/// <summary>
	/// Rotates the log: current file is renamed to .prev.log (replacing
	/// any older .prev.log), a fresh log is opened with a timestamped
	/// header, and the write counter + cap flag reset. Called at
	/// session start so each run gets a clean log without losing the
	/// previous session for comparison.
	/// </summary>
	public static void Clear()
	{
		if (LogPath == null)
		{
			return;
		}
		try
		{
			lock (Lock)
			{
				_writer?.Dispose();
				_writer = null;
				try
				{
					if (File.Exists(LogPath))
					{
						string text = Path.ChangeExtension(LogPath, ".prev.log");
						if (File.Exists(text))
						{
							File.Delete(text);
						}
						File.Move(LogPath, text);
					}
				}
				catch
				{
				}
				_writer = new StreamWriter(new FileStream(LogPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite))
				{
					AutoFlush = false
				};
				_written = 0L;
				_capped = false;
				Write($"=== DualWield Debug Log — {DateTime.Now:yyyy-MM-dd HH:mm:ss} ===\n");
				_writer.Flush();
			}
		}
		catch
		{
			_writer = null;
		}
	}

	/// <summary>
	/// Appends a timestamped line to the DW log. Opens the writer
	/// lazily if needed. Hard-caps writes at <see cref="MaxBytes"/>
	/// (25 MB) with a one-shot "limit reached" sentinel line, unless
	/// <see cref="Unlimited"/> is set. Flushes at most twice per
	/// second to avoid flush-storm perf cost.
	/// </summary>
	public static void Log(string message)
	{
		if (LogPath == null)
		{
			return;
		}
		long started = DualWieldPerf.Start();
		try
		{
			lock (Lock)
			{
				if (_writer == null)
				{
					_writer = new StreamWriter(new FileStream(LogPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
					{
						AutoFlush = false
					};
				}
				if (_capped)
				{
					return;
				}
				if (!Unlimited && _written > 26214400)
				{
					_capped = true;
					Write($"[{DateTime.Now:HH:mm:ss.fff}] --- log size limit reached, further lines dropped (Debug Mode logs without limit) ---\n");
					_writer.Flush();
					return;
				}
				Write($"[{DateTime.Now:HH:mm:ss.fff}] {message}\n");
				DateTime utcNow = DateTime.UtcNow;
				if ((utcNow - _lastFlush).TotalSeconds >= 0.5)
				{
					_writer.Flush();
					_lastFlush = utcNow;
				}
			}
		}
		catch
		{
		}
		finally
		{
			DualWieldPerf.Stop(12, started);
		}
	}

	public static void Flush()
	{
		try
		{
			lock (Lock)
			{
				_writer?.Flush();
			}
		}
		catch
		{
		}
	}

	/// <summary>
	/// Verbose-only variant: emits the message ONLY when
	/// <see cref="Unlimited"/> is on. Use for high-frequency trace
	/// entries that would blow the 25 MB cap in a normal session.
	/// </summary>
	public static void Verbose(string message)
	{
		if (Unlimited)
		{
			Log(message);
		}
	}

	private static void Write(string line)
	{
		_writer.Write(line);
		_written += line.Length;
	}
}
