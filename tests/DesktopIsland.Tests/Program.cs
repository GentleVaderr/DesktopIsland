using System.IO;
using DesktopIsland.Core;
using DesktopIsland.Services;
using DesktopIsland.UI.Themes;

var failures = new List<string>();
var passed = 0;

void Run(string name, Action test)
{
    try
    {
        test();
        passed++;
        Console.WriteLine($"[PASS] {name}");
    }
    catch (Exception ex)
    {
        failures.Add($"{name}: {ex.Message}");
        Console.WriteLine($"[FAIL] {name}: {ex.Message}");
    }
}

void AssertEqual<T>(T expected, T actual, string? message = null)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
    {
        throw new Exception($"{message ?? "Assertion failed"} (expected: {expected}, actual: {actual})");
    }
}

void AssertTrue(bool condition, string message)
{
    if (!condition)
    {
        throw new Exception(message);
    }
}

Run("HoverStateMachine: 180ms hover-in debounce & cancel on early leave", () =>
{
    var timers = new List<ManualTimer>();
    using var sm = new HoverStateMachine(() =>
    {
        var t = new ManualTimer();
        timers.Add(t);
        return t;
    });

    var hoverInTimer = timers[0];
    sm.OnPointerEnter();
    AssertTrue(hoverInTimer.IsRunning, "Hover-in timer should start");
    AssertEqual(TimeSpan.FromMilliseconds(180), hoverInTimer.LastInterval, "Hover-in delay");
    AssertEqual(IslandVisualState.Compact, sm.State, "Should stay Compact before debounce");

    // Leave before 180ms -> cancels expand
    sm.OnPointerLeave();
    AssertTrue(!hoverInTimer.IsRunning, "Hover-in timer should stop on early leave");
    AssertEqual(IslandVisualState.Compact, sm.State, "Should stay Compact after early leave");

    // Re-enter and let 180ms elapse
    sm.OnPointerEnter();
    hoverInTimer.Trigger();
    AssertEqual(IslandVisualState.Expanded, sm.State, "Should expand after 180ms");
});

Run("HoverStateMachine: 300ms hover-out grace & cancel on re-enter", () =>
{
    var timers = new List<ManualTimer>();
    using var sm = new HoverStateMachine(() =>
    {
        var t = new ManualTimer();
        timers.Add(t);
        return t;
    });

    var hoverIn = timers[0];
    var hoverOut = timers[1];

    sm.OnPointerEnter();
    hoverIn.Trigger();
    AssertEqual(IslandVisualState.Expanded, sm.State);

    sm.OnPointerLeave();
    AssertTrue(hoverOut.IsRunning, "Hover-out grace timer should start");
    AssertEqual(TimeSpan.FromMilliseconds(300), hoverOut.LastInterval, "Hover-out grace");
    AssertEqual(IslandVisualState.Expanded, sm.State, "Should remain Expanded during grace");

    // Re-enter before 300ms -> stays Expanded
    sm.OnPointerEnter();
    AssertTrue(!hoverOut.IsRunning, "Hover-out timer should cancel on re-enter");
    AssertEqual(IslandVisualState.Expanded, sm.State);

    // Leave and wait 300ms -> collapses to Compact
    sm.OnPointerLeave();
    hoverOut.Trigger();
    AssertEqual(IslandVisualState.Compact, sm.State);
});

Run("HoverStateMachine: fullscreen tuck overrides hover and restores to Compact", () =>
{
    var timers = new List<ManualTimer>();
    using var sm = new HoverStateMachine(() =>
    {
        var t = new ManualTimer();
        timers.Add(t);
        return t;
    });

    sm.OnPointerEnter();
    timers[0].Trigger();
    AssertEqual(IslandVisualState.Expanded, sm.State);

    sm.SetFullscreen(true);
    AssertEqual(IslandVisualState.Tucked, sm.State, "Fullscreen should immediately tuck");

    // Pointer enter while tucked is ignored
    sm.OnPointerEnter();
    AssertTrue(!timers[0].IsRunning, "Hover must be ignored while tucked");
    AssertEqual(IslandVisualState.Tucked, sm.State);

    sm.SetFullscreen(false);
    AssertEqual(IslandVisualState.Compact, sm.State, "Exiting fullscreen restores Compact");
});

Run("HoverStateMachine: dwell-to-peek requires continuous 350ms and returns to Tucked on leave", () =>
{
    var timers = new List<ManualTimer>();
    var nowMs = 0L;
    using var sm = new HoverStateMachine(
        () =>
        {
            var t = new ManualTimer();
            timers.Add(t);
            return t;
        },
        clock: () => TimeSpan.FromMilliseconds(nowMs));

    var hoverOut = timers[1];

    sm.SetFullscreen(true);
    AssertEqual(IslandVisualState.Tucked, sm.State);

    // Dwell 300ms then leave -> resets dwell, stays Tucked
    sm.UpdateTuckHotzone(true);
    nowMs = 300;
    sm.UpdateTuckHotzone(true);
    AssertEqual(IslandVisualState.Tucked, sm.State, "300ms dwell must not peek yet");

    nowMs = 360;
    sm.UpdateTuckHotzone(false);
    nowMs = 420;
    sm.UpdateTuckHotzone(true);
    nowMs = 700; // only 280ms since re-enter
    sm.UpdateTuckHotzone(true);
    AssertEqual(IslandVisualState.Tucked, sm.State, "Dwell must restart after leaving hotzone");

    // Continuous 350ms from 420 -> 770ms -> expands to peek
    nowMs = 770;
    sm.UpdateTuckHotzone(true);
    AssertEqual(IslandVisualState.Expanded, sm.State, "350ms continuous dwell should peek/expand");

    // Leave while fullscreen still active -> waits 300ms grace -> returns to Tucked
    sm.OnPointerLeave();
    AssertTrue(hoverOut.IsRunning, "Hover-out grace should start on leave from peek");
    AssertEqual(TimeSpan.FromMilliseconds(300), hoverOut.LastInterval);
    hoverOut.Trigger();
    AssertEqual(IslandVisualState.Tucked, sm.State, "Should return to Tucked while fullscreen active");
});

Run("HoverStateMachine: exiting fullscreen while peeking collapses to Compact on leave", () =>
{
    var timers = new List<ManualTimer>();
    var nowMs = 0L;
    using var sm = new HoverStateMachine(
        () =>
        {
            var t = new ManualTimer();
            timers.Add(t);
            return t;
        },
        clock: () => TimeSpan.FromMilliseconds(nowMs));

    sm.SetFullscreen(true);
    sm.UpdateTuckHotzone(true);
    nowMs = 350;
    sm.UpdateTuckHotzone(true);
    AssertEqual(IslandVisualState.Expanded, sm.State);

    // Redundant SetFullscreen(true) does not cancel active peek
    sm.SetFullscreen(true);
    AssertEqual(IslandVisualState.Expanded, sm.State);

    // Fullscreen app exits while peeking -> remains Expanded until cursor leaves, then settles to Compact
    sm.SetFullscreen(false);
    AssertEqual(IslandVisualState.Expanded, sm.State);

    sm.OnPointerLeave();
    timers[1].Trigger();
    AssertEqual(IslandVisualState.Compact, sm.State);
});

Run("MonitorInfo: top-center tuck hotzone bounds and Contains across DPI", () =>
{
    var mon100 = new MonitorInfo(@"\\.\DISPLAY1", "Display 1", new PixelRect(0, 0, 1920, 1080), new PixelRect(0, 0, 1920, 1040), 96, 96, true);
    var hz100 = mon100.GetTopCenterHotzonePx(120, 8);
    AssertEqual(new PixelRect(900, 0, 1020, 8), hz100, "100% DPI 120x8 hotzone");
    AssertTrue(hz100.Contains(960, 0), "Top-center inside");
    AssertTrue(hz100.Contains(960, 7), "Bottom row inside");
    AssertTrue(!hz100.Contains(960, 8), "Below 8px outside");
    AssertTrue(!hz100.Contains(899, 3), "Left of bar outside");

    var mon150 = new MonitorInfo(@"\\.\DISPLAY2", "Display 2", new PixelRect(-1920, 0, 0, 1080), new PixelRect(-1920, 0, 0, 1040), 144, 144, false);
    var hz150 = mon150.GetTopCenterHotzonePx(120, 8);
    AssertEqual(new PixelRect(-1050, 0, -870, 12), hz150, "150% DPI scaled hotzone");
});

Run("FullscreenEvaluator: detects fullscreen per monitor and excludes shell/own/windowed", () =>
{
    var mon1 = new MonitorInfo(@"\\.\DISPLAY1", "Display 1", new PixelRect(0, 0, 2560, 1440), new PixelRect(0, 0, 2560, 1400), 96, 96, true);
    var mon2 = new MonitorInfo(@"\\.\DISPLAY2", "Display 2", new PixelRect(2560, 0, 4480, 1080), new PixelRect(2560, 0, 4480, 1040), 96, 96, false);

    const uint selfPid = 1000;
    const uint gamePid = 2000;

    // Borderless game covering monitor 1 (1px inside tolerance)
    var gameSnap = new ForegroundWindowSnapshot(123, gamePid, "UnrealWindow", new PixelRect(1, 0, 2559, 1440), true, false, false, false);
    AssertTrue(FullscreenEvaluator.IsFullscreenOnMonitor(gameSnap, mon1, selfPid), "Game on mon1 should match mon1");
    AssertTrue(!FullscreenEvaluator.IsFullscreenOnMonitor(gameSnap, mon2, selfPid), "Game on mon1 must not tuck mon2");

    // Windowed app (leaves taskbar visible)
    var maximizedSnap = new ForegroundWindowSnapshot(124, gamePid, "Chrome_WidgetWin_1", new PixelRect(0, 0, 2560, 1400), true, false, false, false);
    AssertTrue(!FullscreenEvaluator.IsFullscreenOnMonitor(maximizedSnap, mon1, selfPid), "Maximized window with taskbar must not count as fullscreen");

    // Desktop / Explorer shell excluded
    var desktopSnap = new ForegroundWindowSnapshot(125, gamePid, "WorkerW", new PixelRect(0, 0, 2560, 1440), true, false, false, false);
    AssertTrue(!FullscreenEvaluator.IsFullscreenOnMonitor(desktopSnap, mon1, selfPid), "WorkerW must be excluded");

    // Own process excluded
    var selfSnap = new ForegroundWindowSnapshot(126, selfPid, "HwndWrapper", new PixelRect(0, 0, 2560, 1440), true, false, false, false);
    AssertTrue(!FullscreenEvaluator.IsFullscreenOnMonitor(selfSnap, mon1, selfPid), "Own process must be excluded");

    // Cloaked/minimized excluded
    var cloakedSnap = gameSnap with { IsCloaked = true };
    AssertTrue(!FullscreenEvaluator.IsFullscreenOnMonitor(cloakedSnap, mon1, selfPid), "Cloaked window must be excluded");
});

Run("MonitorInfo: top-center pixel placement across DPI scales and negative offsets", () =>
{
    // Left secondary monitor at 150% DPI (144 DPI): -1920..0 x 0..1080
    var leftMonitor = new MonitorInfo(@"\\.\DISPLAY2", "Display 2", new PixelRect(-1920, 0, 0, 1080), new PixelRect(-1920, 0, 0, 1040), 144, 144, false);
    var (leftPx, topPx, widthPx, heightPx) = leftMonitor.GetTopCenterPlacementPx(440, 120);

    AssertEqual(660, widthPx, "440 DIP at 150% DPI = 660 px");
    AssertEqual(180, heightPx, "120 DIP at 150% DPI = 180 px");
    AssertEqual(-1920 + ((1920 - 660) / 2), leftPx, "Centered on negative-X monitor");
    AssertEqual(0, topPx, "Anchored to top edge");
});

Run("WindowManager.ResolveTargetMonitors: primary default, single select, fallback, all-monitors, hidden", () =>
{
    var mon1 = new MonitorInfo(@"\\.\DISPLAY1", "Display 1", new PixelRect(0, 0, 1920, 1080), new PixelRect(0, 0, 1920, 1040), 96, 96, true);
    var mon2 = new MonitorInfo(@"\\.\DISPLAY2", "Display 2", new PixelRect(1920, 0, 3840, 1080), new PixelRect(1920, 0, 3840, 1040), 96, 96, false);
    var monitors = new[] { mon1, mon2 };

    // Default -> Primary
    var resDefault = WindowManager.ResolveTargetMonitors(monitors, new AppSettings());
    AssertEqual(1, resDefault.Count);
    AssertEqual(mon1.DeviceName, resDefault[0].DeviceName);

    // Selected secondary
    var resSecond = WindowManager.ResolveTargetMonitors(monitors, new AppSettings(TargetMonitorDeviceName: mon2.DeviceName));
    AssertEqual(1, resSecond.Count);
    AssertEqual(mon2.DeviceName, resSecond[0].DeviceName);

    // Disconnected monitor -> fallback to Primary
    var resFallback = WindowManager.ResolveTargetMonitors(monitors, new AppSettings(TargetMonitorDeviceName: @"\\.\DISPLAY99"));
    AssertEqual(1, resFallback.Count);
    AssertEqual(mon1.DeviceName, resFallback[0].DeviceName);

    // All monitors
    var resAll = WindowManager.ResolveTargetMonitors(monitors, new AppSettings(ShowOnAllMonitors: true));
    AssertEqual(2, resAll.Count);

    // Hidden
    var resHidden = WindowManager.ResolveTargetMonitors(monitors, new AppSettings(ShowOnAllMonitors: true, IsVisible: false));
    AssertEqual(0, resHidden.Count);
});

Run("SettingsStore: JSON round-trip and corrupt-file fallback", () =>
{
    var tempDir = Path.Combine(Path.GetTempPath(), $"DesktopIslandTest_{Guid.NewGuid():N}");
    Directory.CreateDirectory(tempDir);
    var path = Path.Combine(tempDir, "settings.json");

    try
    {
        var store = new SettingsStore(path);
        var saved = new AppSettings(@"\\.\DISPLAY2", ShowOnAllMonitors: true, Theme: "Catppuccin", IsVisible: false);
        store.Save(saved);

        var loaded = store.Load();
        AssertEqual(saved, loaded, "Round-trip equality");

        // Unknown theme normalizes to Dark
        File.WriteAllText(path, """{"Theme":"UnknownTheme","ShowOnAllMonitors":true,"IsVisible":true}""");
        var normalized = store.Load();
        AssertEqual(ThemeManager.DefaultTheme, normalized.Theme, "Unknown theme fallback");

        // Corrupt JSON falls back cleanly
        File.WriteAllText(path, "{ broken json");
        var fallback = store.Load();
        AssertEqual(new AppSettings(), fallback, "Corrupt file fallback");
    }
    finally
    {
        if (Directory.Exists(tempDir))
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }
});

Console.WriteLine($"Summary: {passed} passed, {failures.Count} failed.");
return failures.Count == 0 ? 0 : 1;

sealed class ManualTimer : IDebounceTimer
{
    private Action? _callback;

    public bool IsRunning { get; private set; }
    public TimeSpan LastInterval { get; private set; }

    public void Start(TimeSpan interval, Action onElapsed)
    {
        LastInterval = interval;
        _callback = onElapsed;
        IsRunning = true;
    }

    public void Stop()
    {
        IsRunning = false;
        _callback = null;
    }

    public void Trigger()
    {
        if (!IsRunning)
        {
            return;
        }

        IsRunning = false;
        var cb = _callback;
        _callback = null;
        cb?.Invoke();
    }

    public void Dispose() => Stop();
}
