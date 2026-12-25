using System.IO;
using DesktopIsland.Core;
using DesktopIsland.Modules;
using DesktopIsland.Modules.HardwareHud;
using DesktopIsland.Services;
using DesktopIsland.UI;
using DesktopIsland.UI.Controls;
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

Run("AudioSpectrumProcessor: FFT maps 440Hz tone to 12 normalized bands and triggers >2s silence gate", () =>
{
    var nowMs = 0L;
    var processor = new AudioSpectrumProcessor(
        silenceTimeout: TimeSpan.FromSeconds(2),
        clock: () => TimeSpan.FromMilliseconds(nowMs));

    const int sampleRate = 48000;
    var sine = new float[AudioSpectrumProcessor.FftLength];
    for (var i = 0; i < sine.Length; i++)
    {
        sine[i] = 0.5f * MathF.Sin(2f * MathF.PI * 440f * i / sampleRate);
    }

    processor.ProcessMonoSamples(sine, sampleRate);
    var bands = new double[AudioSpectrumProcessor.BandCount];
    processor.CopyBands(bands, idleDecay: 0.5);

    AssertEqual(12, bands.Length, "Band count");
    AssertTrue(bands.Max() > 0.4, $"440Hz sine should energize spectrum (max={bands.Max():F3})");
    AssertTrue(bands.All(b => b is >= 0.0 and <= 1.0), "All bands must remain in [0..1]");
    AssertTrue(!processor.IsSilenceTimeoutElapsed(), "Active audio must not trigger silence timeout");

    // Feed silence and advance clock just before and past 2s
    var silence = new float[AudioSpectrumProcessor.FftLength];
    nowMs = 1999;
    processor.ProcessMonoSamples(silence, sampleRate);
    AssertTrue(!processor.IsSilenceTimeoutElapsed(), "Silence timeout must not trigger at 1999ms");

    nowMs = 2000;
    AssertTrue(processor.IsSilenceTimeoutElapsed(), "Silence timeout must trigger at >=2000ms");

    // New sound resets silence timer
    processor.ProcessMonoSamples(sine, sampleRate);
    AssertTrue(!processor.IsSilenceTimeoutElapsed(), "Audible frame must reset silence timeout");
});

Run("ClipboardHistoryStore: 20-item cap, pin preservation, dedup, self-copy suppression, clear unpinned", () =>
{
    var store = new ClipboardHistoryStore(maxItems: 20);
    ClipboardEntry MakeText(string s) => new(
        Id: Guid.NewGuid(),
        Kind: ClipboardEntryKind.Text,
        ContentHash: "T:" + s,
        Text: s,
        PreviewText: s,
        ImagePngBytes: null,
        Thumbnail: null,
        CapturedAt: DateTimeOffset.UtcNow);

    // Consecutive duplicates rejected
    var first = MakeText("hello");
    AssertTrue(store.TryAdd(first), "First entry should add");
    AssertTrue(!store.TryAdd(MakeText("hello")), "Consecutive duplicate must be skipped");
    AssertEqual(1, store.Items.Count);

    // Self-copy suppression ignores matching re-copy without duplicating
    store.MarkSelfCopy("T:hello");
    AssertTrue(!store.TryAdd(MakeText("hello")), "Self-triggered re-copy must be suppressed");
    AssertEqual(1, store.Items.Count);

    // Pin oldest entry, then push 25 more distinct entries -> cap stays 20 and pinned item survives
    AssertTrue(store.TogglePin(first.Id), "Pin should succeed");
    for (var i = 0; i < 25; i++)
    {
        AssertTrue(store.TryAdd(MakeText($"item-{i}")), $"Entry item-{i} should add");
    }

    AssertEqual(20, store.Items.Count, "History must cap at 20 items");
    AssertTrue(store.FindById(first.Id) is { IsPinned: true }, "Pinned item must survive eviction");

    // Delete one item
    var newestId = store.Items[0].Id;
    AssertTrue(store.Delete(newestId), "Delete should succeed");
    AssertEqual(19, store.Items.Count);

    // Clear unpinned leaves only pinned items
    var removed = store.ClearUnpinned();
    AssertEqual(18, removed, "Should remove all 18 unpinned items");
    AssertEqual(1, store.Items.Count);
    AssertEqual(first.Id, store.Items[0].Id);
});

Run("HardwareHudViewModel: external volume/mic change morphs HUD for 1.8s and resets on rapid events", () =>
{
    ManualTimer? hudTimer = null;
    using var vm = new HardwareHudViewModel(
        audioControl: null,
        dispatch: a => a(),
        timerFactory: () =>
        {
            hudTimer = new ManualTimer();
            return hudTimer;
        });

    AssertTrue(!vm.IsTransientHudVisible, "HUD starts hidden");

    vm.TriggerExternalHud(new ExternalHudEvent(HudNotificationKind.Volume, VolumePercent: 64, IsMuted: false));
    AssertTrue(vm.IsTransientHudVisible, "Volume event shows transient HUD");
    AssertTrue(vm.IsVolumeHud, "Kind should be Volume");
    AssertEqual("64%", vm.TransientHudLabel);
    AssertEqual(TimeSpan.FromMilliseconds(1800), hudTimer!.LastInterval, "HUD duration must be 1.8s");

    // External mic mute updates HUD and restarts timer
    vm.TriggerExternalHud(new ExternalHudEvent(HudNotificationKind.Microphone, VolumePercent: 64, IsMuted: true));
    AssertTrue(vm.IsTransientHudVisible, "HUD must remain visible on rapid mic event");
    AssertTrue(vm.IsMicHud, "Kind should switch to Microphone");
    AssertEqual("Mic Muted", vm.TransientHudLabel);
    AssertTrue(hudTimer.IsRunning, "Timer should be running after rapid update");

    // Timer expires -> HUD hides
    hudTimer.Trigger();
    AssertTrue(!vm.IsTransientHudVisible, "HUD must hide after 1.8s");
});

Run("MarqueeTextBlock.ComputeMetrics: static when text fits, exact overflow scroll when overflowing", () =>
{
    var fitting = MarqueeTextBlock.ComputeMetrics(textWidth: 110, viewportWidth: 140, scrollSpeed: 28, startPauseSeconds: 1.5, endPauseSeconds: 1.5);
    AssertTrue(!fitting.ShouldScroll, "Fitting text must not animate");
    AssertEqual(0.0, fitting.ScrollDistance);

    var exact = MarqueeTextBlock.ComputeMetrics(textWidth: 140.5, viewportWidth: 140, scrollSpeed: 28, startPauseSeconds: 1.5, endPauseSeconds: 1.5);
    AssertTrue(!exact.ShouldScroll, "Sub-pixel tolerance must stay static");

    var overflowing = MarqueeTextBlock.ComputeMetrics(textWidth: 252, viewportWidth: 140, scrollSpeed: 28, startPauseSeconds: 1.5, endPauseSeconds: 1.5);
    AssertTrue(overflowing.ShouldScroll, "Overflowing text must scroll");
    AssertEqual(112.0, overflowing.ScrollDistance, "Scroll distance must equal textWidth - viewportWidth");
    AssertEqual(TimeSpan.FromSeconds(1.5), overflowing.StartPause, "Start pause should be 1.5s");
    AssertEqual(TimeSpan.FromSeconds(4.0), overflowing.ScrollDuration, "112px / 28px/s = 4s");
    AssertEqual(TimeSpan.FromSeconds(1.5), overflowing.EndPause, "End pause should be 1.5s");
});

Run("IslandWindow: dynamic compact media width clamps [170..280] and triggers marquee only above max slot", () =>
{
    // Short title -> clamped to min 170, no marquee
    AssertEqual(170.0, IslandWindow.ComputeCompactMediaWidth(30), "Short title clamps to 170");
    AssertTrue(!IslandWindow.ShouldEnableCompactMarquee(30), "Short title must not marquee");

    // Medium title -> exact natural width between 170 and 280, no marquee
    var mediumTextWidth = 140.0;
    var expectedMediumWidth = IslandWindow.CompactMediaChromeWidth + mediumTextWidth;
    AssertEqual(expectedMediumWidth, IslandWindow.ComputeCompactMediaWidth(mediumTextWidth), "Medium title uses dynamic width");
    AssertTrue(!IslandWindow.ShouldEnableCompactMarquee(mediumTextWidth), "Medium title fitting within 280 must not marquee");

    // Long title -> clamped to max 280, marquee enabled
    AssertEqual(280.0, IslandWindow.ComputeCompactMediaWidth(320), "Long title clamps to 280");
    AssertTrue(IslandWindow.ShouldEnableCompactMarquee(320), "Long title exceeding max text slot must enable marquee");
});

Run("MarqueeTextBlock.ComputeStaticLeft: centers when CenterWhenStatic=true and left-aligns when false", () =>
{
    AssertEqual(35.0, MarqueeTextBlock.ComputeStaticLeft(textWidth: 70, viewportWidth: 140, centerWhenStatic: true), "Compact static title centers");
    AssertEqual(0.0, MarqueeTextBlock.ComputeStaticLeft(textWidth: 70, viewportWidth: 140, centerWhenStatic: false), "Expanded static title left-aligns");
    AssertEqual(0.0, MarqueeTextBlock.ComputeStaticLeft(textWidth: 70, viewportWidth: 140), "Default CenterWhenStatic is false");
    AssertEqual(0.0, MarqueeTextBlock.ComputeStaticLeft(textWidth: 140, viewportWidth: 140, centerWhenStatic: true), "Exact fit sits at 0");
    AssertEqual(0.0, MarqueeTextBlock.ComputeStaticLeft(textWidth: 200, viewportWidth: 140, centerWhenStatic: true), "Overflowing title sits at 0");
    AssertEqual(0.0, MarqueeTextBlock.ComputeStaticLeft(textWidth: 50, viewportWidth: 0, centerWhenStatic: true), "Zero viewport returns 0");
});

Run("MediaService.IsTrackChange: fires only on real title/artist change with non-empty title", () =>
{
    var trackA = new MediaSnapshot(true, true, "Track A", "Artist 1", null, "Spotify");
    var trackAPaused = trackA with { IsPlaying = false };
    var trackB = new MediaSnapshot(true, true, "Track B", "Artist 1", null, "Spotify");
    var trackACover = new MediaSnapshot(true, true, "Track A", "Artist 2", null, "Spotify");
    var emptyTitle = new MediaSnapshot(true, true, "   ", "Artist 1", null, "Spotify");

    AssertTrue(MediaService.IsTrackChange(MediaSnapshot.Empty, trackA), "Initial valid track counts as change");
    AssertTrue(!MediaService.IsTrackChange(trackA, trackAPaused), "Play/pause toggle must not trigger track change");
    AssertTrue(MediaService.IsTrackChange(trackA, trackB), "New title must trigger track change");
    AssertTrue(MediaService.IsTrackChange(trackA, trackACover), "New artist must trigger track change");
    AssertTrue(!MediaService.IsTrackChange(trackA, emptyTitle), "Empty title must be ignored");
    AssertTrue(!MediaService.IsTrackChange(trackA, MediaSnapshot.Empty), "Cleared session must be ignored");
});

Run("HoverStateMachine: fullscreen track-change auto-peek lasts 2.5s, resets on skip, respects manual dwell-peek", () =>
{
    var timers = new List<ManualTimer>();
    var nowMs = 0L;
    var stateHistory = new List<IslandVisualState>();
    using var sm = new HoverStateMachine(
        () =>
        {
            var t = new ManualTimer();
            timers.Add(t);
            return t;
        },
        clock: () => TimeSpan.FromMilliseconds(nowMs));
    sm.StateChanged += s => stateHistory.Add(s);

    var passiveTimer = timers[2];

    // Ignored while not fullscreen (Compact)
    sm.TriggerFullscreenTrackPeek();
    AssertEqual(IslandVisualState.Compact, sm.State, "Track peek ignored when already Compact");
    AssertTrue(!passiveTimer.IsRunning, "Timer must not start when not fullscreen");

    // Enter fullscreen -> Tucked
    sm.SetFullscreen(true);
    AssertEqual(IslandVisualState.Tucked, sm.State);
    stateHistory.Clear();

    // Track changes -> transitions Tucked -> PassivePeek for 2.5s
    sm.TriggerFullscreenTrackPeek();
    AssertEqual(IslandVisualState.PassivePeek, sm.State, "Should enter PassivePeek on track change");
    AssertEqual(TimeSpan.FromMilliseconds(2500), passiveTimer.LastInterval, "Passive peek duration must be 2.5s");
    AssertEqual(1, stateHistory.Count, "Single state transition");

    // Rapid skip while peeking resets timer without re-transitioning
    sm.TriggerFullscreenTrackPeek();
    AssertEqual(IslandVisualState.PassivePeek, sm.State);
    AssertEqual(1, stateHistory.Count, "Rapid skip must not stack transitions");
    AssertTrue(passiveTimer.IsRunning, "Timer stays active after reset");

    // Timer expires while fullscreen -> returns to Tucked
    passiveTimer.Trigger();
    AssertEqual(IslandVisualState.Tucked, sm.State, "Should return to Tucked after 2.5s");

    // Manual dwell-to-peek during PassivePeek cancels timer and stays Expanded
    sm.TriggerFullscreenTrackPeek();
    AssertEqual(IslandVisualState.PassivePeek, sm.State);
    sm.UpdateTuckHotzone(true);
    nowMs = 350;
    sm.UpdateTuckHotzone(true);
    AssertEqual(IslandVisualState.Expanded, sm.State, "Dwell-to-peek upgrades PassivePeek to Expanded");
    AssertTrue(!passiveTimer.IsRunning, "Manual expansion must stop passive peek timer");

    // Track change while manually Expanded must NOT collapse Expanded
    sm.TriggerFullscreenTrackPeek();
    AssertEqual(IslandVisualState.Expanded, sm.State, "Track change must not override manual Expanded");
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
