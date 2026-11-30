using System.Management;

namespace Pawse.Core;

/// <summary>
/// Blocks the browser / calculator / media / volume keys - which bypass
/// <c>WH_KEYBOARD_LL</c> by arriving as <c>WM_APPCOMMAND</c> - using the Windows
/// <b>Keyboard Filter</b> feature via its WMI class <c>WEKF_PredefinedKey</c>
/// (namespace <c>root\standardcimv2\embedded</c>).
///
/// <para>Only usable on Windows Enterprise / Education / IoT Enterprise with the
/// "Keyboard Filter" optional feature installed, and only when Pawse runs elevated
/// (the WMI writes require admin). <see cref="IsAvailable"/> reports this; when it
/// is false, <see cref="Set"/> is a safe no-op. Rules toggle live (no reboot), so
/// we enable them on lock and disable them on unlock.</para>
/// </summary>
public sealed class KeyboardFilterGuard
{
    private const string WmiScope = @"root\standardcimv2\embedded";
    private const string PredefinedClass = "WEKF_PredefinedKey";

    /// <summary>Browser / calculator (LaunchApp2) / media / volume keys.</summary>
    public static readonly string[] LaunchMediaIds =
    {
        "BrowserBack", "BrowserForward", "BrowserRefresh", "BrowserStop",
        "BrowserSearch", "BrowserFavorites", "BrowserHome",
        "LaunchMail", "LaunchMediaSelect", "LaunchApp1", "LaunchApp2",
        "MediaNext", "MediaPrev", "MediaStop", "MediaPlayPause",
        "VolumeMute", "VolumeDown", "VolumeUp",
    };

    private bool? _available;

    /// <summary>
    /// True only when Pawse is elevated AND the Keyboard Filter WMI class is
    /// present. Cached after the first probe. The elevation check short-circuits
    /// first, so the common (non-elevated) case never touches WMI.
    /// </summary>
    public bool IsAvailable()
    {
        _available ??= Probe();
        return _available.Value;
    }

    private static bool Probe()
    {
        if (!Elevation.IsElevated())
        {
            Log.Warn("keyboard-filter: Pawse is not elevated - media-key blocking unavailable");
            return false;
        }
        try
        {
            var scope = new ManagementScope(WmiScope);
            scope.Connect(); // throws if the namespace/feature is absent
            using var searcher = new ManagementObjectSearcher(
                scope, new ObjectQuery($"SELECT Id FROM {PredefinedClass}"));
            using var results = searcher.Get();
            _ = results.Count; // force the query - throws if the class is missing
            Log.Info("keyboard-filter: feature available");
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn("keyboard-filter: feature not present (needs Enterprise/Education/IoT + the Keyboard Filter feature) :: " + ex.Message);
            return false;
        }
    }

    /// <summary>Which of <paramref name="ids"/> are enabled right now - what a revert has to
    /// leave alone, because Pawse did not turn them on. Null when the feature is unavailable or
    /// the query failed, which the caller treats as "do not enable anything". One query, like
    /// <see cref="Set"/>.</summary>
    public IReadOnlyCollection<string>? ReadEnabled(IReadOnlyCollection<string> ids)
    {
        if (!IsAvailable())
        {
            return null;
        }

        var wanted = new HashSet<string>(ids, StringComparer.OrdinalIgnoreCase);
        var enabled = new List<string>();
        try
        {
            using var searcher = new ManagementObjectSearcher(
                WmiScope, $"SELECT Id, Enabled FROM {PredefinedClass}");
            using var col = searcher.Get();
            foreach (ManagementObject mo in col)
            {
                using (mo)
                {
                    if (mo["Id"] is string id && wanted.Contains(id) && mo["Enabled"] is true)
                    {
                        enabled.Add(id);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error("keyboard-filter read", ex);
            return null;
        }
        return enabled;
    }

    /// <summary>
    /// Enable or disable the given predefined key combinations. No-op (safe) when
    /// the feature is unavailable. Intended to be called off the UI thread.
    /// One query for the whole batch - a WHERE-per-id loop cost 18 WMI round-trips
    /// on every lock/unlock. Returns true only when every requested rule was
    /// actually written (missing ids are tolerated - nothing to revert there);
    /// SystemBlock keeps its owed-revert marker unless a revert reports true, so a
    /// failed Put can never orphan machine-wide rules with the marker already gone.
    /// </summary>
    public bool Set(IReadOnlyCollection<string> ids, bool enabled)
    {
        if (ids.Count == 0)
        {
            return true;      // nothing asked for - vacuously done
        }

        if (!IsAvailable())
        {
            return false;     // rules (if any) were definitely not written
        }

        var wanted = new HashSet<string>(ids, StringComparer.OrdinalIgnoreCase);
        bool ok = true;
        try
        {
            using var searcher = new ManagementObjectSearcher(
                WmiScope, $"SELECT * FROM {PredefinedClass}");
            using var col = searcher.Get();
            foreach (ManagementObject mo in col)
            {
                using (mo)
                {
                    if (mo["Id"] is not string id || !wanted.Remove(id))
                    {
                        continue;
                    }

                    try
                    {
                        mo["Enabled"] = enabled;
                        mo.Put();
                    }
                    catch (Exception ex)
                    {
                        ok = false;
                        Log.Error($"keyboard-filter set {id}={enabled}", ex);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error($"keyboard-filter set [{string.Join(", ", ids)}]={enabled}", ex);
            return false;
        }
        if (wanted.Count > 0)
        {
            Log.Warn($"keyboard-filter: predefined keys not found on this build: [{string.Join(", ", wanted)}]");
        }

        Log.Info($"keyboard-filter: {(enabled ? "enabled" : "disabled")} [{string.Join(", ", ids)}]");
        return ok;
    }
}
