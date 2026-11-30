namespace Pawse.Core;

/// <summary>
/// The lock state machine. Hook callbacks arrive on the dedicated hook thread
/// (see <see cref="HookThread"/>); Engage/Disengage/RebuildMatchers are also
/// called from the UI thread (tray, auto-unlock timer, hold button, settings),
/// so all mutable state is guarded by <see cref="_gate"/>. Everything inside the
/// lock is set arithmetic - microseconds - so the hook path never waits long.
///
/// <para><see cref="LockedChanged"/> is raised synchronously on whichever thread
/// flipped the state, while still holding <see cref="_gate"/> - so two racing
/// transitions can never deliver their notifications in the opposite order to the
/// state changes (the UI would latch the stale one). Handlers must not block:
/// App only does a <c>BeginInvoke</c> onto the dispatcher.</para>
///
/// <para>Which keys are held is decided differently in the two states. While UNLOCKED every
/// key passes through, so the OS agrees with us and <see cref="PruneReleased"/> can heal our
/// set from <c>GetAsyncKeyState</c>. While LOCKED that state is useless - it is updated
/// downstream of WH_KEYBOARD_LL, so a key-down we swallow never registers there - and this
/// class's own down/up record is the only truth. The one thing that can make that record
/// drift is a desktop switch eating key-ups, which is what <see cref="ForgetHeldKeys"/> is
/// for.</para>
/// </summary>
public sealed class LockController
{
    private readonly object _gate = new();
    private readonly HashSet<int> _pressed = new();

    /// <summary>Raw (side-specific) VKs whose key-DOWN we passed to the foreground
    /// while unlocked and haven't seen released. If we lock mid-combo (e.g. the Ctrl
    /// of a Ctrl+L lock hotkey), these keys are still "held" by the app, so we let
    /// their key-UPs through while locked to avoid a stuck modifier.</summary>
    private readonly HashSet<int> _leakedDown = new();

    /// <summary>Normalized VKs that were physically held when the lock engaged (e.g. the lock
    /// hotkey's own keys). The OS autorepeats a held key, and to the hook those repeats are
    /// ordinary key-downs: feeding them to the matchers would let a key the user never pressed
    /// again type the lockphrase or complete the unlock chord by itself. Repeats of these keys
    /// are therefore ignored until the key's real key-UP (or <see cref="ForgetHeldKeys"/>)
    /// drops it from the set. It stays in <see cref="_pressed"/> throughout - it really is
    /// held, and the unlock chord is entitled to count it once the chord is re-formed.</summary>
    private readonly HashSet<int> _staleSinceEngage = new();

    /// <summary>Keys already reported as a skipped stale repeat this lock. The OS autorepeats
    /// many times a second, so without this one held key would fill pawse.log (which resets
    /// itself past ~1 MB) and bury the very evidence it was added to capture.</summary>
    private readonly HashSet<int> _staleReported = new();

    /// <summary>"Is this normalized VK physically down?" - the OS by default, swappable in
    /// tests. Only meaningful for keys the system actually processed (see OnKeyboard).</summary>
    private readonly Func<int, bool> _isPhysicallyDown;

    /// <summary>Injects modifier key-UPs; <see cref="Input.ClearModifiers"/> by default.</summary>
    private readonly Action _clearModifiers;

    private ChordMatcher? _unlockChord;
    private ChordMatcher? _lockHotkey;
    private LockphraseMatcher? _lockphrase;

    private volatile bool _isLocked;
    private volatile bool _suppressLockHotkey;
    private volatile Action<int, bool>? _captureSink;

    public Config Config { get; }
    public bool IsLocked => _isLocked;

    /// <summary>When true, the lock hotkey is ignored - set while the Settings window is
    /// open so recording a new shortcut can't lock the machine mid-capture.</summary>
    public bool SuppressLockHotkey
    {
        get => _suppressLockHotkey;
        set => _suppressLockHotkey = value;
    }

    /// <summary>Set while the shortcut recorder is open: every key event is handed to it and
    /// swallowed, so a chord being recorded cannot leak into the window behind, fire the lock
    /// hotkey, or feed an unlock matcher.
    /// <para>This is the whole point of recording through the hook rather than through WPF:
    /// the hook sees every key system-wide no matter which window has focus, so recording
    /// cannot be defeated by an activation, focus or text-input problem in the UI.</para>
    /// <para>Raised on the HOOK thread. The recorder marshals to its own dispatcher, and must
    /// clear this in a finally - a sink left set would swallow the keyboard for good.</para>
    /// </summary>
    public Action<int, bool>? CaptureSink
    {
        get => _captureSink;
        set => _captureSink = value;
    }

    /// <summary>Raised with the new locked state. Handlers should be quick or defer.</summary>
    public event Action<bool>? LockedChanged;

    public LockController(Config config) : this(config, null, null) { }

    /// <summary>Test seam: the two calls into the OS this class makes are injectable so the
    /// state machine can be driven without a keyboard (see Pawse.Tests).</summary>
    internal LockController(Config config, Func<int, bool>? isPhysicallyDown, Action? clearModifiers)
    {
        Config = config;
        _isPhysicallyDown = isPhysicallyDown ?? PhysicallyDown;
        _clearModifiers = clearModifiers ?? Input.ClearModifiers;
        RebuildMatchers();
    }

    /// <summary>Key names for a log line, e.g. "Ctrl+L". "-" when nothing is held.</summary>
    private static string Describe(IEnumerable<int> vks)
    {
        var names = vks.Select(Keys.VkToName).OrderBy(n => n, StringComparer.Ordinal).ToList();
        return names.Count == 0 ? "-" : string.Join("+", names);
    }

    /// <summary>Rebuild matchers after a config change.</summary>
    public void RebuildMatchers()
    {
        lock (_gate)
        {
            // The unlock chord requires the pressed set to EQUAL the chord: a cat
            // sprawled over a dozen keys that happen to include Ctrl and L must not
            // unlock. The lock hotkey stays subset-matched - locking is allowed to
            // be easy (Ctrl+L should lock even mid-Ctrl-combo).
            _unlockChord = Config.Unlock.Chord.Enabled
                ? new ChordMatcher(Keys.ParseChord(Config.Unlock.Chord.Keys), requireExact: true)
                : null;
            _lockHotkey = Config.LockHotkey.Enabled
                ? new ChordMatcher(Keys.ParseChord(Config.LockHotkey.Keys))
                : null;
            _lockphrase = Config.Unlock.Lockphrase.Enabled
                ? new LockphraseMatcher(Config.Unlock.Lockphrase.Text, Config.Unlock.Lockphrase.ResetOnWrongKey)
                : null;
            // Re-bound mid-lock (Settings → Apply): a brand-new matcher is armed, so if the
            // new chord happens to be held right now, the next autorepeat would unlock.
            if (_isLocked)
            {
                _unlockChord?.Prime(_pressed);
            }
        }
    }

    /// <summary>
    /// Process one key event. Returns <c>true</c> to swallow it.
    /// While locked EVERYTHING is swallowed; while unlocked keys pass through and
    /// we only watch for the lock hotkey.
    /// </summary>
    /// <param name="injected">The event was generated by software, not by a key going down
    /// (KBDLLHOOKSTRUCT's LLKHF_INJECTED) - an on-screen keyboard, say. Such events are still
    /// watched, but they are only swallowed when the user asked for it: see
    /// <see cref="Config.GeneralCfg.BlockScreenKeyboard"/>.</param>
    public bool OnKeyboard(int vk, bool isDown, bool ours, bool injected)
    {
        // Our own injected modifier-clear: pass it through - but ONLY that. The tag
        // is a public constant any process could stamp on SendInput, so it buys
        // exactly what Pawse injects (modifier key-UPs) and nothing else; tagged
        // key-downs or non-modifier keys are treated like any other input.
        if (ours && !isDown && Input.IsClearedModifier(vk))
        {
            return false;
        }

        // A recorder is open: the key belongs to it and to nothing else. Deliberately ahead of
        // the _gate bookkeeping - these keys are swallowed, so no window ever sees them and
        // _pressed must not start tracking them (PruneReleased reconciles it on the next
        // ordinary key anyway). An exception here must not escape into the hook callback,
        // which would cost us the hook itself.
        if (_captureSink is { } sink)
        {
            try { sink(vk, isDown); }
            catch (Exception ex) { Log.Error("shortcut recorder sink", ex); }
            return true;
        }

        lock (_gate)
        {
            int nv = Keys.Normalize(vk);
            bool staleRepeat = isDown && _staleSinceEngage.Contains(nv);
            if (isDown)
            {
                _pressed.Add(nv);
            }
            else
            {
                _pressed.Remove(nv);
                _staleSinceEngage.Remove(nv);
            }

            // Key-ups delivered on another desktop (Win+L's Winlogon, a UAC prompt) never
            // reach a LL hook, leaving phantom entries in _pressed - and a phantom plus
            // subset matching would let a single real keypress complete the lock hotkey.
            // Reconcile against the OS's async key state; the sets are tiny, so this is a
            // handful of user32 calls.
            //
            // ONLY while unlocked. That state is updated downstream of WH_KEYBOARD_LL ("the
            // callback function is called before the asynchronous state of the key is
            // updated"), so it only ever knows about events the system actually processed -
            // and while locked we swallow every key-down, so the OS never records it.
            // Pruning there would evict the very keys being held for the unlock chord: the
            // Ctrl of a Ctrl+L would be gone by the time L arrives, and no multi-key chord
            // could ever complete. While locked, our own down/up record is the only truth;
            // phantoms are healed by ForgetHeldKeys when the input desktop comes back.
            if (!_isLocked)
            {
                PruneReleased(exceptNv: nv);
            }

            if (_isLocked)
            {
                if (staleRepeat && _staleReported.Add(nv))
                {
                    Log.Info($"lock: {Keys.VkToName(nv)} is still held from the lock - "
                             + "release it before it counts towards unlocking");
                }
                if (!staleRepeat)
                {
                    if (_unlockChord != null && _unlockChord.Feed(_pressed, nv, isDown))
                    {
                        Disengage("chord");
                        return true;
                    }
                    if (isDown && _lockphrase != null)
                    {
                        char? c = Keys.TryVkToChar(vk);
                        if (c.HasValue && _lockphrase.Feed(c.Value))
                        {
                            Disengage("lockphrase");
                            return true;
                        }
                    }
                }
                // Block every key-down (no typing / shortcuts). But if this key's DOWN
                // leaked to the foreground before we locked (e.g. the Ctrl of a Ctrl+L
                // lock hotkey), let its key-UP through so the system sees the release -
                // otherwise that modifier stays stuck (its real up would be swallowed here).
                if (!isDown && _leakedDown.Remove(vk))
                {
                    return false;
                }
                // An on-screen / touch keyboard reaches the hook as injected input. Unless
                // the user asked for that to be blocked too, don't swallow it - the lock is
                // about the hardware keyboard. Everything above still ran, so Ctrl+L tapped
                // on the on-screen keyboard unlocks exactly like the physical one.
                if (injected && !Config.General.BlockScreenKeyboard)
                {
                    return false;
                }

                return true;
            }

            if (!_suppressLockHotkey && _lockHotkey != null && _lockHotkey.Feed(_pressed, nv, isDown))
            {
                // EngageCore, not Engage: the prune above ran with this key exempt (its async
                // state is not updated yet), and pruning again without the exemption would evict
                // it - so it would not count as stale, and its autorepeat could complete the
                // unlock chord. ClearModifiers runs on this thread, the hook's own, where it
                // cannot wait on anyone.
                EngageCore("hotkey");
                _clearModifiers();             // fast; kills stuck-modifier / zoom-on-scroll bug
                return true; // swallow the completing key so it doesn't leak to the app
            }

            // Unlocked pass-through: remember which physical keys the app has seen go
            // down, so we can release them if we lock mid-combo (see _leakedDown).
            if (isDown)
            {
                _leakedDown.Add(vk);
            }
            else
            {
                _leakedDown.Remove(vk);
            }

            return false;
        }
    }

    public void Toggle()
    {
        if (_isLocked)
        {
            Disengage("toggle");
        }
        else
        {
            Engage("toggle");
        }
    }

    /// <summary>Lock, from anywhere but the hook callback (tray, StartLocked, tests). Reconciles
    /// the held set against the OS first: between key events nothing prunes it, so a Win+L whose
    /// key-ups happened on the secure desktop and a Windows Hello unlock quicker than the 5 s
    /// desktop-switch tick leave phantoms behind - and once locked they are frozen in, where the
    /// exact-match unlock chord can never equal the held set again.</summary>
    public void Engage(string source)
    {
        lock (_gate)
        {
            if (_isLocked)
            {
                return;
            }

            PruneReleased(exceptNv: -1);
            EngageCore(source);
        }
        // Outside the lock: SendInput from a thread other than the hook's waits for the hook
        // thread to see the injected events, and that thread may be waiting for _gate on a real
        // key that arrived at the same instant - a wait cycle that runs out the low-level hook
        // timeout and leaks the key. The injected key-ups never touch state (OnKeyboard passes
        // them through before taking the lock), so the order does not matter.
        _clearModifiers();
    }

    /// <summary>The state flip itself. Caller holds <see cref="_gate"/>; the hook path calls
    /// this directly, everyone else goes through <see cref="Engage"/>.</summary>
    private void EngageCore(string source)
    {
        if (_isLocked)
        {
            return;
        }

        _isLocked = true;
        // Held and stale are logged because between them they decide whether the unlock
        // chord can match at all: the chord matches EXACTLY, so a phantom left in
        // _pressed blocks it outright, and a key stuck in _staleSinceEngage makes every
        // later press of it skip both matchers. Neither is visible any other way.
        Log.Info($"LOCK engaged (source={source}) held={Describe(_pressed)}");
        _staleSinceEngage.Clear();
        _staleReported.Clear();
        _staleSinceEngage.UnionWith(_pressed); // their autorepeat must not feed the matchers
        if (_staleSinceEngage.Count > 0)
        {
            Log.Info($"lock: ignoring repeats of {Describe(_staleSinceEngage)} until released");
        }
        // _pressed is NOT cleared: it is what the user is physically holding, and while
        // locked nothing else can tell us (see the pruning note in OnKeyboard). Priming
        // the chord instead of resetting it is what keeps a held Ctrl+L from unlocking
        // the moment it autorepeats - an already-satisfied chord must be broken first.
        _unlockChord?.Prime(_pressed);
        _lockphrase?.Reset();
        // Inside the lock on purpose: raised after release, a hook-thread transition
        // squeezing into that gap could get its notification out first and the UI
        // would end up showing the stale state (see the class doc).
        RaiseLocked(true);
    }

    public void Disengage(string source)
    {
        lock (_gate)
        {
            if (!_isLocked)
            {
                return;
            }

            _isLocked = false;
            Log.Info($"UNLOCK ({source})");
            // Re-arm the lock hotkey against what is held right now. Its edge latch was set by
            // the press that locked (or is stale from before), and while locked it is never
            // fed - so a single-key hotkey such as F12 would otherwise be ignored on its first
            // press after a tray, timer or hold unlock (and, unlocked, reach the app). Priming
            // rather than resetting keeps a hotkey that is still physically held latched, so
            // its autorepeat cannot lock again on its own.
            _lockHotkey?.Prime(_pressed);
            // Clearing is truthful here: ClearModifiers (below, outside the lock) makes the
            // OS-level modifier state "up", so the foreground app holds nothing either. Real
            // keys still held announce themselves again on their next event, and while
            // unlocked every event reconciles against the OS anyway.
            _pressed.Clear();
            _leakedDown.Clear();
            _staleSinceEngage.Clear();
            _staleReported.Clear();
            RaiseLocked(false); // inside the lock - see Engage
        }
        _clearModifiers();      // outside the lock - see Engage
    }

    /// <summary>
    /// Drop everything we believe is held. Called when key-ups were provably missed - input
    /// went to a desktop we don't own (Win+L's Winlogon, a UAC prompt, Ctrl+Alt+Del), where
    /// no LL hook of ours runs. Without this a key released over there stays "held" forever
    /// and, under exact matching, blocks the unlock chord for good.
    /// <para><see cref="_leakedDown"/> is deliberately kept: its entries only ever let a
    /// key-UP through to the foreground, and dropping them risks a stuck modifier.</para>
    /// </summary>
    public void ForgetHeldKeys()
    {
        lock (_gate)
        {
            if (_pressed.Count == 0 && _staleSinceEngage.Count == 0)
            {
                return;
            }

            Log.Info($"forgetting held keys: held={Describe(_pressed)} stale={Describe(_staleSinceEngage)}");
            _pressed.Clear();
            _staleSinceEngage.Clear();
            _staleReported.Clear();
            _unlockChord?.Reset();
            _lockHotkey?.Reset();
        }
    }

    // State for PruneReleased's cached predicate; only ever touched under _gate.
    private int _pruneExceptNv;
    private Predicate<int>? _prunePredicate;

    /// <summary>Only called while unlocked (the caller guards). The predicate is a cached
    /// closure reading <see cref="_pruneExceptNv"/>, not a per-call lambda: this runs on
    /// every key event while unlocked, and capturing the parameter fresh each time
    /// allocated a closure per keystroke in an otherwise allocation-free hot path. Safe
    /// because everything here runs under <see cref="_gate"/>.</summary>
    private void PruneReleased(int exceptNv)
    {
        // The current event's own key is exempt: for the key being processed the
        // async state may not be updated yet (LL hooks run ahead of it).
        _pruneExceptNv = exceptNv;
        _prunePredicate ??= nv => nv != _pruneExceptNv && !_isPhysicallyDown(nv);
        _pressed.RemoveWhere(_prunePredicate);
        // Empty on every unlocked event (Engage fills it, Disengage/ForgetHeldKeys clear
        // it, all under _gate) - skip the scan rather than prove it forever.
        if (_staleSinceEngage.Count > 0)
        {
            _staleSinceEngage.RemoveWhere(_prunePredicate);
        }
    }

    private static bool PhysicallyDown(int nv)
    {
        if (nv == Keys.VK_LWIN) // both Win keys normalize onto VK_LWIN
        {
            return (NativeMethods.GetAsyncKeyState(Keys.VK_LWIN) & 0x8000) != 0
                || (NativeMethods.GetAsyncKeyState(Keys.VK_RWIN) & 0x8000) != 0;
        }
        // Generic VK_SHIFT/VK_CONTROL/VK_MENU are valid GetAsyncKeyState queries
        // (they report "either side down"), matching how Normalize folds them.
        return (NativeMethods.GetAsyncKeyState(nv) & 0x8000) != 0;
    }

    private void RaiseLocked(bool locked)
    {
        try { LockedChanged?.Invoke(locked); }
        catch (Exception ex) { Log.Error("LockedChanged handler", ex); }
    }
}
