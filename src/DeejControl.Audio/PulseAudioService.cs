using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using DeejControl.Models;

namespace DeejControl.Services;

/// <summary>
/// Linux audio backend driving PulseAudio (or PipeWire via the pipewire-pulse shim)
/// through the `pactl` CLI. No native dependency — robust across distros.
///
/// Mapping model (mirrors the Windows session model):
///   master  → the default sink (system output)
///   process → all "sink-inputs" (per-application streams) whose owning process
///             matches the configured target by binary name, app name, or PID.
///   others  → every sink-input that no process channel's target matches.
///
/// `pactl` is spawned as a subprocess, and channel state is read per channel per LED tick
/// (10 Hz) plus the UI refresh — polling that directly costs dozens of spawns a second, and
/// several % of a CPU core for an app that idles in the tray all day. So reads are cached, and
/// a long-lived `pactl subscribe` tells us when the cache is actually stale: while it runs,
/// a cached read stays valid until PulseAudio reports a sink / sink-input / server change
/// (<see cref="EventCacheTtl"/> is just a safety net). If the subscription dies, reads fall back
/// to a short <see cref="PollCacheTtl"/> until it's restarted. Writes always re-fetch fresh (so
/// they act on current indices) and invalidate right after, so the next read sees the change.
/// </summary>
public class PulseAudioService : IAudioService
{
    private static readonly TimeSpan PollCacheTtl = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan EventCacheTtl = TimeSpan.FromSeconds(5);
    private const int SubscribeRestartDelayMs = 2000;
    private static readonly Regex PercentRegex = new(@"(\d+)%", RegexOptions.Compiled);

    // Each cache is valid only for the generation it was fetched in: an invalidation that lands
    // *while* a fetch is running bumps the generation, so that (possibly stale) result is never
    // trusted afterwards — a plain "cached-at" timestamp would let it stick for the whole TTL.
    private readonly object _cacheLock = new();
    private List<SinkInput>? _cachedInputs;
    private DateTime _cachedAt = DateTime.MinValue;
    private long _inputsGen, _cachedInputsGen = -1;

    private readonly object _masterCacheLock = new();
    private (float volume, bool muted) _cachedMaster;
    private DateTime _masterCachedAt = DateTime.MinValue;
    private long _masterGen, _cachedMasterGen = -1;

    private Process? _subscribeProcess;
    private volatile bool _eventsLive;
    private volatile bool _disposed;

    private TimeSpan CacheTtl => _eventsLive ? EventCacheTtl : PollCacheTtl;

    private bool _available;
    private bool _initialized;

    // Swapped as a whole on config change, never mutated → safe to read without a lock.
    private volatile IReadOnlySet<string> _mappedProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    public void Initialize()
    {
        // Probe pactl. Don't hard-crash if missing — the UI/serial should still run;
        // audio control just won't work until the user installs pulseaudio-utils.
        var info = Run("info");
        _available = info.ok && !string.IsNullOrWhiteSpace(info.stdout);
        _initialized = true;
        if (!_available)
        {
            Console.WriteLine(
                "[PulseAudioService] `pactl` unavailable. Install it with: " +
                "sudo apt install pulseaudio-utils  (works with PulseAudio and PipeWire).");
            return;
        }

        StartEventSubscription();
    }

    // ── Change notifications (pactl subscribe) ────────────────────────────
    private void StartEventSubscription()
    {
        if (_disposed) return;
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "pactl",
                Arguments = "subscribe",
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.Environment["LC_ALL"] = "C";
            psi.Environment["LANG"] = "C";

            var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
            p.OutputDataReceived += (_, e) => { if (e.Data != null) OnPulseEvent(e.Data); };
            p.Exited += (_, _) => OnSubscriptionExited(p);
            p.Start();
            p.BeginOutputReadLine();
            _subscribeProcess = p;
            _eventsLive = true;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[PulseAudioService] pactl subscribe failed, polling instead: {ex.Message}");
            _eventsLive = false;
        }
    }

    private void OnSubscriptionExited(Process p)
    {
        _eventsLive = false;
        InvalidateInputsCache();
        InvalidateMasterCache();
        p.Dispose();
        if (_disposed) return;

        // PulseAudio/PipeWire restarted (or pactl crashed): poll meanwhile, then resubscribe.
        _ = Task.Delay(SubscribeRestartDelayMs).ContinueWith(_ => StartEventSubscription(), TaskScheduler.Default);
    }

    // Lines look like: Event 'change' on sink-input #42 / on sink #49 / on server #-1.
    // "client" events (every pactl we spawn connects as one) are deliberately ignored —
    // reacting to them would make our own reads invalidate the cache they just filled.
    private void OnPulseEvent(string line)
    {
        if (line.Contains(" on sink-input ", StringComparison.Ordinal))
        {
            InvalidateInputsCache();
        }
        else if (line.Contains(" on sink ", StringComparison.Ordinal) ||
                 line.Contains(" on server", StringComparison.Ordinal))
        {
            InvalidateMasterCache();
        }
    }

    // ── Master (default sink) ─────────────────────────────────────────────
    // Cached like the sink-inputs: a master channel is read on every LED tick (10 Hz) plus the
    // UI refresh, i.e. two pactl spawns per read — ~25 spawns/s for as long as the app runs.
    public float GetMasterVolume() => MasterStateCached().volume;

    public void SetMasterVolume(float volume)
    {
        var pct = (int)Math.Round(Math.Clamp(volume, 0f, 1f) * 100f);
        Run($"set-sink-volume @DEFAULT_SINK@ {pct.ToString(CultureInfo.InvariantCulture)}%");
        InvalidateMasterCache();
    }

    public bool GetMasterMute() => MasterStateCached().muted;

    public void SetMasterMute(bool mute)
    {
        Run($"set-sink-mute @DEFAULT_SINK@ {(mute ? 1 : 0)}");
        InvalidateMasterCache();
    }

    public void ToggleMasterMute() => SetMasterMute(!GetMasterMute());

    // ── Per-process (sink-inputs) ─────────────────────────────────────────
    public float GetProcessVolume(string processName)
        => MaxVolume(MatchingInputs(processName, freshRequired: false));

    public void SetProcessVolume(string processName, float volume)
        => SetVolume(MatchingInputs(processName, freshRequired: true), volume);

    public bool GetProcessMute(string processName)
        => AllMuted(MatchingInputs(processName, freshRequired: false));

    public void SetProcessMute(string processName, bool mute)
        => SetMute(MatchingInputs(processName, freshRequired: true), mute);

    public void ToggleProcessMute(string processName)
        => SetProcessMute(processName, !GetProcessMute(processName));

    // ── "Others" (every sink-input no process channel claims) ────────────
    public void SetMappedProcesses(IReadOnlySet<string> processNames)
        => _mappedProcesses = processNames;

    public float GetOthersVolume()
        => MaxVolume(UnmappedInputs(freshRequired: false));

    public void SetOthersVolume(float volume)
        => SetVolume(UnmappedInputs(freshRequired: true), volume);

    public void ToggleOthersMute()
        => SetMute(UnmappedInputs(freshRequired: true), !AllMuted(UnmappedInputs(freshRequired: false)));

    // ── Sink-input list helpers ───────────────────────────────────────────
    // Mirror Windows: report the highest stream volume of the group.
    private static float MaxVolume(List<SinkInput> inputs)
        => inputs.Count == 0 ? 0f : Math.Clamp(inputs.Max(i => i.VolumePercent) / 100f, 0f, 1f);

    private static bool AllMuted(List<SinkInput> inputs)
        => inputs.Count > 0 && inputs.All(i => i.Muted);

    private void SetVolume(List<SinkInput> inputs, float volume)
    {
        var pct = (int)Math.Round(Math.Clamp(volume, 0f, 1f) * 100f);
        try
        {
            foreach (var input in inputs)
                Run($"set-sink-input-volume {input.Index} {pct.ToString(CultureInfo.InvariantCulture)}%");
        }
        finally
        {
            InvalidateInputsCache();
        }
    }

    private void SetMute(List<SinkInput> inputs, bool mute)
    {
        try
        {
            foreach (var input in inputs)
                Run($"set-sink-input-mute {input.Index} {(mute ? 1 : 0)}");
        }
        finally
        {
            InvalidateInputsCache();
        }
    }

    public List<string> GetRunningAudioProcesses()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var input in ParseSinkInputsCached())
        {
            var name = !string.IsNullOrWhiteSpace(input.Binary) ? input.Binary
                     : !string.IsNullOrWhiteSpace(input.AppName) ? input.AppName
                     : null;
            if (name != null) names.Add(name);
        }
        return names.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public ChannelState GetChannelState(Channel channel)
    {
        var state = new ChannelState
        {
            ChannelId = channel.Id,
            Name = channel.Name,
            Target = AudioStateHelper.DisplayTarget(channel),
            Input = channel.Input
        };

        if (channel.TargetType == ChannelTargetType.Master)
        {
            state.Volume = GetMasterVolume() * 100f;
            state.IsMuted = GetMasterMute();
            state.IsActive = true;
            state.HasSession = true;
        }
        else
        {
            var isOthers = channel.TargetType == ChannelTargetType.Others;
            var inputs = isOthers
                ? UnmappedInputs(freshRequired: false)
                : MatchingInputs(channel.Target, freshRequired: false);

            state.Volume = MaxVolume(inputs) * 100f;
            state.IsMuted = AllMuted(inputs);
            state.HasSession = inputs.Count > 0;

            // "Process running" has no single process to look for on an "others" channel:
            // there, having any unmapped stream at all counts as running.
            state.IsActive = channel.LedMode == ChannelLedMode.Session
                ? inputs.Any(i => !i.Corked)   // a non-corked stream ≈ actively playing
                : isOthers ? inputs.Count > 0 : ProcessIsRunning(channel.Target);
        }

        state.Volume = AudioStateHelper.RoundVolumeForDisplay(state.Volume);
        state.LedState = AudioStateHelper.ComputeLedState(state.IsActive, state.IsMuted);
        return state;
    }

    public void Dispose()
    {
        _disposed = true;
        var p = _subscribeProcess;
        _subscribeProcess = null;
        try { if (p is { HasExited: false }) p.Kill(); } catch { /* already gone */ }
    }

    // ── Matching ──────────────────────────────────────────────────────────
    private List<SinkInput> MatchingInputs(string target, bool freshRequired)
    {
        var normalized = AudioStateHelper.NormalizeProcessName(target);
        if (string.IsNullOrWhiteSpace(normalized))
            return new List<SinkInput>();

        var inputs = freshRequired ? ParseSinkInputs() : ParseSinkInputsCached();
        return inputs.Where(i => Matches(i, normalized)).ToList();
    }

    private List<SinkInput> UnmappedInputs(bool freshRequired)
    {
        var mapped = _mappedProcesses;
        var inputs = freshRequired ? ParseSinkInputs() : ParseSinkInputsCached();
        return inputs.Where(i => !mapped.Any(m => Matches(i, m))).ToList();
    }

    private static bool Matches(SinkInput input, string normalizedTarget)
    {
        // Binary name (basename), application name, or the process comm via PID.
        if (!string.IsNullOrEmpty(input.Binary) &&
            string.Equals(StripPath(input.Binary), normalizedTarget, StringComparison.OrdinalIgnoreCase))
            return true;

        if (!string.IsNullOrEmpty(input.AppName) &&
            string.Equals(input.AppName, normalizedTarget, StringComparison.OrdinalIgnoreCase))
            return true;

        if (input.Pid is int pid)
        {
            var comm = ProcessComm(pid);
            if (!string.IsNullOrEmpty(comm) &&
                string.Equals(comm, normalizedTarget, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static bool ProcessIsRunning(string processName)
    {
        try
        {
            var normalized = AudioStateHelper.NormalizeProcessName(processName);
            if (string.IsNullOrWhiteSpace(normalized)) return false;
            return Process.GetProcessesByName(normalized).Length > 0;
        }
        catch { return false; }
    }

    private static string ProcessComm(int pid)
    {
        try
        {
            var path = $"/proc/{pid}/comm";
            if (File.Exists(path))
                return File.ReadAllText(path).Trim();
        }
        catch { }
        return "";
    }

    private static string StripPath(string binary)
    {
        try { return Path.GetFileName(binary); } catch { return binary; }
    }

    // ── Sink-input cache (shared across channels within a poll tick) ──────
    private List<SinkInput> ParseSinkInputsCached()
    {
        lock (_cacheLock)
        {
            var now = DateTime.UtcNow;
            var gen = Interlocked.Read(ref _inputsGen);
            if (_cachedInputs != null && _cachedInputsGen == gen && now - _cachedAt < CacheTtl)
                return _cachedInputs;

            var fresh = ParseSinkInputs();
            _cachedInputs = fresh;
            _cachedInputsGen = gen;
            _cachedAt = now;
            return fresh;
        }
    }

    // Lock-free on purpose: called from the pactl-subscribe reader thread, which must never
    // wait behind a fetch that is itself spawning pactl.
    private void InvalidateInputsCache() => Interlocked.Increment(ref _inputsGen);

    private (float volume, bool muted) MasterStateCached()
    {
        lock (_masterCacheLock)
        {
            var now = DateTime.UtcNow;
            var gen = Interlocked.Read(ref _masterGen);
            if (_cachedMasterGen == gen && now - _masterCachedAt < CacheTtl)
                return _cachedMaster;

            var volume = 0f;
            var v = Run("get-sink-volume @DEFAULT_SINK@");
            var m = v.ok ? PercentRegex.Match(v.stdout) : null;
            if (m is { Success: true } && int.TryParse(m.Groups[1].Value, out var pct))
                volume = Math.Clamp(pct / 100f, 0f, 1f);

            var mute = Run("get-sink-mute @DEFAULT_SINK@");
            var muted = mute.ok && mute.stdout.Contains("yes", StringComparison.OrdinalIgnoreCase);

            _cachedMaster = (volume, muted);
            _cachedMasterGen = gen;
            _masterCachedAt = now;
            return _cachedMaster;
        }
    }

    private void InvalidateMasterCache() => Interlocked.Increment(ref _masterGen);

    // ── pactl parsing ─────────────────────────────────────────────────────
    private sealed class SinkInput
    {
        public int Index;
        public float VolumePercent;
        public bool Muted;
        public bool Corked;
        public int? Pid;
        public string Binary = "";
        public string AppName = "";
    }

    /// <summary>Parse `pactl list sink-inputs` into structured per-stream records.</summary>
    private List<SinkInput> ParseSinkInputs()
    {
        var result = new List<SinkInput>();
        var r = Run("list sink-inputs");
        if (!r.ok) return result;

        SinkInput? current = null;
        var sawVolume = false;

        foreach (var rawLine in r.stdout.Split('\n'))
        {
            var line = rawLine.TrimEnd();
            var trimmed = line.TrimStart();

            if (trimmed.StartsWith("Sink Input #", StringComparison.Ordinal))
            {
                if (current != null) result.Add(current);
                current = new SinkInput();
                sawVolume = false;
                var idx = trimmed["Sink Input #".Length..].Trim();
                if (int.TryParse(idx, out var n)) current.Index = n;
                continue;
            }

            if (current == null) continue;

            // The first "Volume:" line in a block is the stream volume.
            if (!sawVolume && trimmed.StartsWith("Volume:", StringComparison.Ordinal))
            {
                var m = PercentRegex.Match(trimmed);
                if (m.Success && int.TryParse(m.Groups[1].Value, out var pct))
                    current.VolumePercent = pct;
                sawVolume = true;
                continue;
            }

            if (trimmed.StartsWith("Mute:", StringComparison.Ordinal))
            {
                current.Muted = trimmed.Contains("yes", StringComparison.OrdinalIgnoreCase);
                continue;
            }

            if (trimmed.StartsWith("Corked:", StringComparison.Ordinal))
            {
                current.Corked = trimmed.Contains("yes", StringComparison.OrdinalIgnoreCase);
                continue;
            }

            // Properties (indented under "Properties:")
            if (trimmed.StartsWith("application.process.id", StringComparison.Ordinal))
            {
                var val = PropValue(trimmed);
                if (int.TryParse(val, out var pid)) current.Pid = pid;
                continue;
            }
            if (trimmed.StartsWith("application.process.binary", StringComparison.Ordinal))
            {
                current.Binary = PropValue(trimmed);
                continue;
            }
            if (trimmed.StartsWith("application.name", StringComparison.Ordinal))
            {
                current.AppName = PropValue(trimmed);
                continue;
            }
        }

        if (current != null) result.Add(current);
        return result;
    }

    // Parses lines like:  application.process.binary = "chrome"
    private static string PropValue(string line)
    {
        var eq = line.IndexOf('=');
        if (eq < 0) return "";
        var val = line[(eq + 1)..].Trim();
        if (val.Length >= 2 && val[0] == '"' && val[^1] == '"')
            val = val[1..^1];
        return val.Trim();
    }

    // ── Process runner ────────────────────────────────────────────────────
    private (bool ok, string stdout) Run(string arguments)
    {
        // Once we know pactl isn't there, stop trying to spawn it on every poll tick —
        // Process.Start still fails fast, but at 10 Hz that's still 10 failed spawns/sec.
        if (_initialized && !_available) return (false, "");

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "pactl",
                Arguments = arguments,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            // Force C locale so labels stay "Volume:/Mute:/Corked:/yes/no" regardless of system language.
            psi.Environment["LC_ALL"] = "C";
            psi.Environment["LANG"] = "C";

            using var p = Process.Start(psi);
            if (p == null) return (false, "");

            var stdout = p.StandardOutput.ReadToEnd();
            if (!p.WaitForExit(2500))
            {
                try { p.Kill(true); } catch { }
                return (false, "");
            }
            return (p.ExitCode == 0, stdout);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[PulseAudioService] pactl {arguments} failed: {ex.Message}");
            return (false, "");
        }
    }
}
