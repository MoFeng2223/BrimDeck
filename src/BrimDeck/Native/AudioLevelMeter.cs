using System.Diagnostics;
using BrimDeck.Core;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace BrimDeck.Native;

// The UI reads one source at a time, including while the worker is opening the next capture.
internal readonly record struct AudioLevels(int Revision, float Peak, EqualizerSignal? Signal)
{
    // A capture owns its source from the start. A session peak shown until it hears sound would
    // animate the onset twice, once here and once in the captured samples.
    public static AudioLevels Read(int revision, ProcessLoopbackCapture? capture, float peak) =>
        capture is null ? new(revision, peak, null) : new(revision, 0, capture.Signal);
}

// Audio is a visualization input, never a discoverable media source. Every COM
// object is created, read, and released on this single worker thread.
// The level bars prefer the player's captured audio; when process capture is not
// available they fall back to the session peak meter. Bars shown at all times read the
// whole system's sound (every process but BrimDeck) and fall back to the devices' peak meters. While such bars are
// chosen, the system's sound also stands in for a playing player whose own sound is not found.
internal sealed class AudioLevelMeter : IDisposable
{
    private readonly AutoResetEvent _wake = new(false);
    private readonly object _gate = new();
    private readonly List<AudioSessionControl> _sessions = [];
    // The player's sessions held, for the checks (AudioMeterChecks).
    internal List<AudioSessionControl> Sessions => _sessions;
    private readonly List<MMDevice> _devices = [];
    private Thread? _thread;
    private MediaAppOwner? _requested;
    // The whole system's sound may stand in for the requested player's while that is not found.
    private bool _standIn;
    private int _revision;
    private bool _disposed;
    private AudioLevels _levels;
    private ProcessLoopbackCapture? _capture;
    // What the captures feed, one after another: the bars' flow goes on when another capture takes over. Meter's thread only.
    private EqualizerSignal? _signal;
    // The names of the processes of the sessions held.
    private readonly Dictionary<uint, string> _names = [];
    private volatile bool _idle = true;
    // The target that stands for the whole system; no application has this id or process name.
    private static readonly MediaAppOwner Everything = new(null, "\0", "\0");
    public AudioLevels Levels
    {
        get
        {
            // Until the next source is read, what was heard flows on; the last peak belongs to the source before.
            lock (_gate) return _levels.Revision == _revision ? _levels : new(_revision, 0, _requested is null ? null : _levels.Signal);
        }
    }
    // True while no audio is arriving (so always-on collapsed equalizers can pause 30 Hz UI ticks until sound resumes).
    public bool IsIdle => _idle;
    // Raised on the meter's thread when sound resumes after an idle stretch.
    public event Action? SoundResumed;
    public static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
    // How long (ms) the capture hears nothing before the meter looks where the player's sound is, and how often it looks again.
    private const int CheckDelay = 1500;
    // A player reports playback before its sound begins, and may only then open its audio session: the first look for it again
    // comes this soon (ms), the next ones after growing pauses.
    private const int FirstLook = 125;
    // How long (seconds) the captured process's own session must sound, unheard by the capture, before the capture is given up:
    // the session's meter shows a sound some 50 ms before the capture receives it.
    private const double UnheardFor = .5;
    // How long a capture keeps running after nothing asks for it (MemoryPlan.MediaLinger): a song paused and played again, or bars
    // hidden and shown again, within it find the capture running instead of starting it again, which waits up to two seconds for
    // the system and shows flat bars meanwhile.
    public TimeSpan Linger { get; set; }
    private Timer? _release;
    // standIn: bars shown at all times are chosen, so they move with the system's sound while the player's own is not found.
    public void SetSource(MediaAppOwner? owner, bool enabled, bool system = false, bool standIn = false)
    {
        var target = enabled ? owner : system ? Everything : null;
        standIn &= enabled && owner is not null;
        lock (_gate)
        {
            if (_disposed) return;
            if (target is not null || Linger <= TimeSpan.Zero) { _release?.Dispose(); _release = null; }
            else if (_requested is not null)
            {
                _release ??= new Timer(_ => Release(), null, Linger, Timeout.InfiniteTimeSpan);
                return;
            }
            if (_requested == target && _standIn == standIn) return;
            _requested = target; _standIn = standIn; _revision++;
            if (_thread is null)
            {
                _thread = new Thread(Run) { IsBackground = true, Name = "BrimDeck audio level" };
                _thread.SetApartmentState(ApartmentState.MTA); _thread.Start();
            }
            _wake.Set();
        }
    }
    // The linger ran out with nothing asking again: the capture stops.
    private void Release()
    {
        lock (_gate)
        {
            if (_disposed || _release is null) return;
            _release.Dispose(); _release = null;
            if (_requested is null) return;
            _requested = null; _revision++; _wake.Set();
        }
    }
    private void Run()
    {
        int revision = -1;
        MediaAppOwner? target = null;
        // allowed: the system's sound may stand in for the player's; standsIn: it does, the player's not being found.
        // systemIdle: whole-system loopback was paused during extended silence and watches MasterPeakValue at low rate.
        bool retried = false, allowed = false, standsIn = false, systemIdle = false;
        double nextPeak = 0, nextSearch = 0, nextCheck = 0, nextRelist = 0;
        float peak = 0;
        // A player may create its audio session after it reports playback; look again with growing pauses. While the capture hears
        // nothing, the player's sessions are listed again with the same kind of pauses.
        int searchDelay = FirstLook, relistDelay = FirstLook;
        // Since when the captured process's own session sounds without the capture hearing it; NaN when it does not.
        double unheardSince = double.NaN;
        // The player's processes whose own session sounded while their capture heard nothing, or whose capture did not start:
        // they are not captured again for this player.
        var unreadable = new HashSet<uint>();
        WaitHandle[]? waits = null;
        void Look()
        {
            // The capture that runs is stopped only once the next one is open (Open), so the bars keep their sound meanwhile.
            var before = _capture;
            ReleaseSessions(); standsIn = false; peak = 0; nextPeak = 0; unheardSince = double.NaN;
            if (target is null) { StopCapture(); _signal = null; return; }
            Enumerate(target);
            if (allowed && target != Everything && _sessions.Count == 0) { ReleaseSessions(); EnumerateEverything(); standsIn = true; }
            // Nothing took its place, and it is not the system's sound asked for again.
            if (before is not null && _capture == before && !(before.Excludes && (target == Everything || standsIn))) StopCapture();
        }
        try
        {
            while (true)
            {
                bool changed;
                lock (_gate)
                {
                    if (_disposed) break;
                    changed = revision != _revision;
                    if (changed) { revision = _revision; target = _requested; allowed = _standIn; }
                }
                try
                {
                    // Starting a capture waits for the system; do it outside the lock SetSource takes on the UI thread.
                    if (changed)
                    {
                        systemIdle = false; Look(); retried = false; searchDelay = relistDelay = FirstLook;
                        unreadable.Clear(); nextCheck = 0; nextSearch = nextRelist = Now + FirstLook / 1000d;
                    }
                    double now = Now;
                    // While the system's sound stands in, the player is looked for with the same growing pauses; the capture
                    // that runs is left alone until the player's sessions are there.
                    if (standsIn && now >= nextSearch)
                    {
                        if (Sounds(target!)) { systemIdle = false; Look(); }
                        searchDelay = Math.Min(searchDelay * 2, 30_000); nextSearch = now + searchDelay / 1000d;
                    }
                    var capture = _capture;
                    if (capture is not null && !capture.Drain(now)) { StopCapture(); capture = null; }
                    // For whole-system always-on bars (no song playing), pause WASAPI loopback after sustained silence
                    // (respecting MediaLinger, minimum 2 s) and poll device peak meters at 200 ms until sound returns.
                    if (target == Everything && capture is not null && now - Math.Max(capture.StartedAt, capture.LastSound) >= Math.Max(2.0, Linger.TotalSeconds))
                    {
                        StopCapture(); capture = null; systemIdle = true; nextPeak = now;
                    }
                    // While the capture hears the player, its sessions are left alone. Once it has heard nothing for a check's
                    // pause, or none runs while the player has sessions, the meter looks where the player's sound is. A capture
                    // that has heard nothing yet may be of the wrong process, chosen before any of them sounded: the sessions'
                    // peaks are followed closely until it hears something.
                    if (capture is { Heard: true } && now - capture.LastSound < CheckDelay / 1000d) { relistDelay = CheckDelay; nextRelist = 0; unheardSince = double.NaN; }
                    else if (target is not null && target != Everything && !standsIn && (capture is not null || _sessions.Count > 0) && now >= nextCheck)
                    {
                        nextCheck = now + (capture is { Heard: false } ? .033 : CheckDelay / 1000d);
                        bool relist = now >= nextRelist;
                        if (relist) { relistDelay = Math.Min(relistDelay * 2, 30_000); nextRelist = now + relistDelay / 1000d; }
                        capture = Recover(target, capture, relist, unreadable, now, ref unheardSince);
                        if (!double.IsNaN(unheardSince)) nextCheck = now + .033;
                    }
                    // Recover drops an unreadable player capture before falling back to session peaks.
                    if (capture is null && now >= nextPeak)
                    {
                        nextPeak = now + (systemIdle ? .20 : .033);
                        peak = 0;
                        try
                        {
                            if (target == Everything || standsIn) foreach (var device in _devices) peak = Math.Max(peak, device.AudioMeterInformation.MasterPeakValue);
                            else foreach (var session in _sessions) peak = Math.Max(peak, session.AudioMeterInformation.MasterPeakValue);
                        }
                        catch
                        {
                            peak = 0;
                            if (!retried && target is not null) { systemIdle = false; Look(); retried = true; } else { Clear(); standsIn = false; systemIdle = false; }
                            continue;
                        }
                    }
                    // While asleep the endpoint peak only wakes loopback. It includes BrimDeck's
                    // own sounds and can still report the player just after it paused.
                    if (systemIdle && peak > 0.0005f)
                    {
                        systemIdle = false;
                        capture = Open((uint)Environment.ProcessId, exclude: true);
                        nextPeak = 0; // If this capture fails, sample the device again before using its peak.
                    }
                    var levels = AudioLevels.Read(revision, capture, systemIdle ? 0 : peak);
                    lock (_gate)
                    {
                        if (revision != _revision) continue;
                        _levels = levels;
                    }
                    bool idleNow = target is null || systemIdle || (capture is null ? levels.Peak <= 0.0005f : capture.IsSilent(now));
                    if (_idle && !idleNow) { _idle = false; SoundResumed?.Invoke(); }
                    else _idle = idleNow;
                    if (capture is not null)
                    {
                        if (waits?[1] != capture.Ready) waits = [_wake, capture.Ready];
                        WaitHandle.WaitAny(waits, idleNow ? 100 : 20);
                    }
                    else if (systemIdle && _devices.Count > 0) _wake.WaitOne(200);
                    else if (_sessions.Count > 0 || (target == Everything || standsIn) && _devices.Count > 0) _wake.WaitOne(33);
                    else if (target is null) _wake.WaitOne();
                    else if (!_wake.WaitOne(searchDelay))
                    {
                        searchDelay = Math.Min(searchDelay * 2, 30_000);
                        Look();
                    }
                }
                // Whatever else an audio device that has just gone throws: nothing may leave this thread, where it would end the
                // process. The meter lets go of everything; holding nothing, it waits the growing pause and looks again.
                catch { Clear(); standsIn = false; peak = 0; }
            }
        }
        finally { Clear(); _wake.Dispose(); }
    }
    // Internal for the checks (AudioMeterChecks); called on the meter's thread only.
    internal void Enumerate(MediaAppOwner target)
    {
        if (target == Everything) { EnumerateEverything(); return; }
        if (!List(target)) return;
        // Capture the process the player's sound comes from (MediaRouting.PickAudioSession); its child processes are included. A
        // session asked after its device has gone throws; the meter lets go of the sessions, so the system's sound may stand in
        // while the player is looked for again.
        try
        {
            if (MediaRouting.PickAudioSession(Candidates(), target.ProcessName) is { } chosen) Open(chosen);
        }
        catch { Clear(); }
    }
    // The player's sessions on every render device, added to those held; false when the devices cannot be listed, and then none
    // are held.
    private bool List(MediaAppOwner target)
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            var devices = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
            // A process often has a session on several devices; it is described once.
            var plays = new Dictionary<uint, bool>();
            for (int d = 0; d < devices.Count; d++)
            {
                var device = devices[d]; _devices.Add(device);
                var sessions = device.AudioSessionManager.Sessions;
                for (int i = 0; i < sessions.Count; i++)
                {
                    var session = sessions[i]; bool keep = false;
                    try
                    {
                        uint pid = session.GetProcessID;
                        if (!plays.TryGetValue(pid, out bool own))
                        {
                            plays[pid] = own = Plays(target, pid);
                            if (own) _names[pid] = AppIdentity.Describe((int)pid).ProcessName;
                        }
                        if (own) { _sessions.Add(session); keep = true; }
                    }
                    catch { }
                    finally { if (!keep) session.Dispose(); }
                }
            }
            return true;
        }
        catch { ReleaseSessions(); return false; }
    }
    // A capture is listed as a session of this process, sounding with what it hears: it is never the player.
    private static bool Plays(MediaAppOwner target, uint pid) => pid != Environment.ProcessId && AppIdentity.Plays(target, (int)pid);
    // The sessions held as the choice of the captured process reads them. Throws when a session's device has gone.
    private List<MediaRouting.AudioSessionCandidate> Candidates()
    {
        var candidates = new List<MediaRouting.AudioSessionCandidate>(_sessions.Count);
        foreach (var s in _sessions)
        {
            // The state first: a session whose device has gone answers it with an error (AudioMeterChecks).
            bool active = s.State == AudioSessionState.AudioSessionStateActive;
            uint pid = s.GetProcessID;
            candidates.Add(new(pid, _names.GetValueOrDefault(pid, ""), active, s.AudioMeterInformation.MasterPeakValue));
        }
        return candidates;
    }
    // The capture hears nothing, or none runs while the player has sessions (MediaRouting.EvaluateSilentCapture): the sessions are
    // listed again when relist is due, leaving the capture running (a player may open the session its sound comes from after
    // another), and the capture moves to a process that sounds, or stops so that the session peaks drive the bars. A capture
    // whose own process sounds is given time to receive it (UnheardFor, from unheardSince). Returns the capture that runs afterwards.
    private ProcessLoopbackCapture? Recover(MediaAppOwner target, ProcessLoopbackCapture? capture, bool relist, HashSet<uint> unreadable, double now, ref double unheardSince)
    {
        List<MediaRouting.AudioSessionCandidate> sessions;
        try
        {
            if (relist) { ReleaseSessions(); List(target); }
            sessions = Candidates();
        }
        // A session whose device has gone: reading the session peaks finds it and looks again.
        catch { return capture; }
        var decision = MediaRouting.EvaluateSilentCapture(sessions, capture?.ProcessId, unreadable, target.ProcessName);
        if (decision.Unreadable && capture is not null)
        {
            if (double.IsNaN(unheardSince)) unheardSince = now;
            if (now - unheardSince < UnheardFor) return capture;
            unreadable.Add(capture.ProcessId);
        }
        unheardSince = double.NaN;
        if (decision.Action == MediaRouting.AudioCaptureAction.Keep) return capture;
        if (decision is { Action: MediaRouting.AudioCaptureAction.Switch, ProcessId: { } next })
        {
            if (Open(next) is null) unreadable.Add(next);
        }
        else StopCapture();
        return _capture;
    }
    // Every render device, for their peak meters, and a capture of every process but this one.
    private void EnumerateEverything()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            var devices = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
            for (int d = 0; d < devices.Count; d++) _devices.Add(devices[d]);
        }
        catch { Clear(); return; }
        if (_capture is not { Excludes: true }) Open((uint)Environment.ProcessId, exclude: true);
    }
    // Starts the next capture, which goes on with what the bars show, and then stops the one that ran. Null when it cannot start.
    private ProcessLoopbackCapture? Open(uint processId, bool exclude = false)
    {
        var next = ProcessLoopbackCapture.TryStart(processId, _signal ??= new(ProcessLoopbackCapture.SampleRate), exclude);
        StopCapture();
        return _capture = next;
    }
    // Whether the player has an audio session on one of the devices held (those of the system's sound standing in for it).
    private bool Sounds(MediaAppOwner target)
    {
        bool found = false;
        try
        {
            foreach (var device in _devices)
            {
                var manager = device.AudioSessionManager; manager.RefreshSessions();
                var sessions = manager.Sessions;
                for (int i = 0; i < sessions.Count; i++)
                {
                    var session = sessions[i];
                    try { found = found || Plays(target, session.GetProcessID); }
                    catch { }
                    finally { session.Dispose(); }
                }
            }
        }
        catch { }
        return found;
    }
    private void StopCapture()
    {
        var capture = _capture; _capture = null;
        // Clear runs in the thread's own catch, so stopping a capture of a device that has gone must not throw.
        try { capture?.Dispose(); } catch { }
    }
    private void Clear()
    {
        StopCapture();
        ReleaseSessions();
    }
    private void ReleaseSessions()
    {
        foreach (var session in _sessions) { try { session.Dispose(); } catch { } }
        _sessions.Clear(); _names.Clear();
        foreach (var device in _devices) { try { device.AudioSessionManager.Dispose(); device.Dispose(); } catch { } }
        _devices.Clear();
    }
    public void Dispose()
    {
        lock (_gate) { if (_disposed) return; _disposed = true; _release?.Dispose(); _release = null; if (_thread is null) _wake.Dispose(); else _wake.Set(); }
    }
}
