using System.IO;
using DesktopIsland.Core;
using DesktopIsland.Modules;
using DesktopIsland.Modules.Calendar;
using DesktopIsland.Modules.Clipboard;
using DesktopIsland.Modules.HardwareHud;
using DesktopIsland.Modules.Notifications;
using DesktopIsland.Modules.VirtualPet;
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
        var saved = new AppSettings(
            @"\\.\DISPLAY2",
            ShowOnAllMonitors: true,
            Theme: "tokyo-night",
            IsVisible: false,
            BackgroundOpacity: 0.65,
            CustomColors: new CustomThemeColors(Background: "#101018", Accent: "#00FFAA")).Normalized();
        store.Save(saved);

        var loaded = store.Load();
        AssertEqual(saved, loaded, "Round-trip equality");

        // Legacy alias and unknown theme normalize cleanly
        File.WriteAllText(path, """{"Theme":"Catppuccin","ShowOnAllMonitors":true,"IsVisible":true}""");
        AssertEqual(ThemeService.DefaultThemeId, store.Load().Theme, "Legacy Catppuccin alias maps to catppuccin-mocha");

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
    AssertEqual("%64", vm.TransientHudLabel);
    AssertEqual(TimeSpan.FromMilliseconds(1800), hudTimer!.LastInterval, "HUD duration must be 1.8s");

    // External mic mute updates HUD and restarts timer
    vm.TriggerExternalHud(new ExternalHudEvent(HudNotificationKind.Microphone, VolumePercent: 64, IsMuted: true));
    AssertTrue(vm.IsTransientHudVisible, "HUD must remain visible on rapid mic event");
    AssertTrue(vm.IsMicHud, "Kind should switch to Microphone");
    AssertEqual("Mikrofon: Kapalı", vm.TransientHudLabel);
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

Run("HoverStateMachine: collapse lock suppresses hover-out and ForceCollapse releases", () =>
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

    // Lock open while typing -> leaving pointer must NOT start hover-out collapse
    sm.SetCollapseLocked(true);
    sm.OnPointerLeave();
    AssertTrue(!hoverOut.IsRunning, "Hover-out timer must stay stopped while collapse-locked");
    AssertEqual(IslandVisualState.Expanded, sm.State, "Island stays expanded while typing");

    // Unlocking while pointer is outside resumes normal grace collapse
    sm.SetCollapseLocked(false);
    AssertTrue(hoverOut.IsRunning, "Hover-out grace starts after unlock when pointer outside");
    sm.OnPointerEnter();
    AssertTrue(!hoverOut.IsRunning, "Re-entering cancels grace timer");

    // ForceCollapse (Esc / Window.Deactivated) immediately unlocks and collapses
    sm.SetCollapseLocked(true);
    sm.ForceCollapse();
    AssertTrue(!sm.IsCollapseLocked, "ForceCollapse must clear lock");
    AssertEqual(IslandVisualState.Compact, sm.State, "ForceCollapse returns to Compact");
});

Run("NotesService: CRUD, filename sanitization, and path traversal guard", () =>
{
    var tempDir = Path.Combine(Path.GetTempPath(), "DesktopIsland.NotesTest." + Guid.NewGuid().ToString("N"));
    try
    {
        var svc = new NotesService(tempDir);
        AssertEqual(0, svc.ListNotes().Count, "Starts empty");

        var created = svc.CreateNote("Daily Plan");
        AssertEqual("Daily Plan.md", created.FileName);

        svc.SaveNote(created.FileName, "# Tasks\n- Ship Phase 3");
        AssertEqual("# Tasks\n- Ship Phase 3", svc.ReadNote(created.FileName));

        var renamed = svc.RenameNote(created.FileName, "Sprint Notes.txt");
        AssertEqual("Sprint Notes.txt", renamed.FileName);
        AssertEqual("# Tasks\n- Ship Phase 3", svc.ReadNote("Sprint Notes.txt"));

        AssertEqual("Untitled.md", NotesService.SanitizeFileName("   "));
        AssertEqual("_CON.md", NotesService.SanitizeFileName("CON"));

        var threwOnTraversal = false;
        try
        {
            svc.ReadNote("..\\outside.md");
        }
        catch (ArgumentException)
        {
            threwOnTraversal = true;
        }
        AssertTrue(threwOnTraversal, "Path traversal must throw ArgumentException");

        AssertTrue(svc.DeleteNote("Sprint Notes.txt"), "Delete should succeed");
        AssertEqual(0, svc.ListNotes().Count, "List empty after delete");
    }
    finally
    {
        if (Directory.Exists(tempDir))
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }
});

Run("PomodoroService: countdown, pause/resume, completion chime, and long break cycle", () =>
{
    var now = new DateTimeOffset(2026, 12, 26, 10, 0, 0, TimeSpan.Zero);
    var chimes = 0;
    var completed = new List<PomodoroPhase>();

    using var svc = new PomodoroService(
        dispatcher: null,
        initialConfig: new PomodoroConfig(WorkMinutes: 1, ShortBreakMinutes: 1, LongBreakMinutes: 2, SessionsBeforeLongBreak: 2, ChimeEnabled: true),
        clock: () => now,
        playChime: () => chimes++);
    svc.PhaseCompleted += p => completed.Add(p);

    AssertEqual("01:00", svc.CurrentSnapshot.FormattedRemaining);
    AssertTrue(!svc.CurrentSnapshot.IsRunning, "Starts idle");

    svc.Start();
    AssertTrue(svc.CurrentSnapshot.IsRunning, "Running after Start");

    now = now.AddSeconds(25);
    svc.Tick();
    AssertEqual("00:35", svc.CurrentSnapshot.FormattedRemaining);

    // Pause freezes remaining time
    svc.Pause();
    now = now.AddSeconds(100);
    svc.Tick();
    AssertEqual("00:35", svc.CurrentSnapshot.FormattedRemaining, "Paused timer must not advance");

    // Resume and finish Work #1 -> ShortBreak
    svc.Start();
    now = now.AddSeconds(35);
    svc.Tick();
    AssertEqual(1, chimes, "Chime fires once on completion");
    AssertEqual(1, svc.CurrentSnapshot.CompletedWorkSessions, "Work session counted");
    AssertEqual(PomodoroPhase.ShortBreak, svc.CurrentSnapshot.Phase, "Transitions to ShortBreak");
    AssertTrue(!svc.CurrentSnapshot.IsRunning, "Returns to idle after completion");

    // Skip break -> Work #2 -> complete -> LongBreak (2nd session)
    svc.Skip();
    AssertEqual(PomodoroPhase.Work, svc.CurrentSnapshot.Phase);
    svc.Start();
    now = now.AddMinutes(1);
    svc.Tick();
    AssertEqual(2, svc.CurrentSnapshot.CompletedWorkSessions);
    AssertEqual(PomodoroPhase.LongBreak, svc.CurrentSnapshot.Phase, "2nd session enters LongBreak");
    AssertEqual("02:00", svc.CurrentSnapshot.FormattedRemaining);
});

Run("DpapiDataStore: encrypts OAuth tokens at rest and round-trips", () =>
{
    var tempDir = Path.Combine(Path.GetTempPath(), "DesktopIsland.DpapiTest." + Guid.NewGuid().ToString("N"));
    try
    {
        var store = new DpapiDataStore(tempDir);
        AssertTrue(!store.HasStoredTokens(), "Initially empty");

        var secretPayload = new TestTokenPayload("ya29.super-secret-access-token", "1//refresh-token-value");
        store.StoreAsync("user", secretPayload).GetAwaiter().GetResult();

        AssertTrue(store.HasStoredTokens(), "Token file should exist");
        var files = Directory.GetFiles(tempDir, "*.dpapi");
        AssertEqual(1, files.Length, "Single encrypted token file expected");

        var rawDiskText = File.ReadAllText(files[0]);
        AssertTrue(!rawDiskText.Contains("super-secret-access-token", StringComparison.Ordinal), "Access token must NOT appear in plain text on disk");
        AssertTrue(!rawDiskText.Contains("refresh-token-value", StringComparison.Ordinal), "Refresh token must NOT appear in plain text on disk");

        var restored = store.GetAsync<TestTokenPayload>("user").GetAwaiter().GetResult();
        AssertEqual(secretPayload.AccessToken, restored.AccessToken, "Decrypted access token matches");
        AssertEqual(secretPayload.RefreshToken, restored.RefreshToken, "Decrypted refresh token matches");

        store.ClearAsync().GetAwaiter().GetResult();
        AssertTrue(!store.HasStoredTokens(), "ClearAsync removes all tokens");
    }
    finally
    {
        if (Directory.Exists(tempDir))
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }
});

Run("GoogleCalendarService: app-level oauth.config.json loading, placeholder guard, and event date span", () =>
{
    var tempDir = Path.Combine(Path.GetTempPath(), "DesktopIsland.CalTest." + Guid.NewGuid().ToString("N"));
    try
    {
        Directory.CreateDirectory(tempDir);
        var missingConfig = Path.Combine(tempDir, "missing.oauth.config.json");

        using (var unconfigured = new GoogleCalendarService(oauthConfigPath: missingConfig, baseDataDirectory: tempDir))
        {
            AssertEqual(CalendarConnectionState.NotConfigured, unconfigured.State, "Missing oauth.config.json stays NotConfigured");
            AssertTrue(!unconfigured.IsConfigured, "Not configured when file missing");
            AssertTrue(!unconfigured.TryRestoreSessionAsync().GetAwaiter().GetResult(), "Restore returns false when unconfigured");
        }

        // Placeholder template values rejected cleanly
        var placeholderPath = Path.Combine(tempDir, "placeholder.json");
        File.WriteAllText(placeholderPath, "{\"GoogleOAuth\":{\"ClientId\":\"YOUR_GOOGLE_DESKTOP_CLIENT_ID.apps.googleusercontent.com\",\"ClientSecret\":\"YOUR_SECRET\"}}");
        AssertTrue(GoogleOAuthConfig.TryLoadFromFile(placeholderPath) is null, "Placeholder ClientId must be rejected");

        // Valid app-level oauth.config.json transitions to Disconnected (ready for one-click sign-in)
        var validPath = Path.Combine(tempDir, "oauth.config.json");
        File.WriteAllText(validPath, "{\"GoogleOAuth\":{\"ClientId\":\"12345.apps.googleusercontent.com\",\"ClientSecret\":\"app-secret\"}}");
        var loaded = GoogleOAuthConfig.TryLoadFromFile(validPath);
        AssertTrue(loaded is not null && loaded.IsValid, "Valid oauth.config.json loads cleanly");
        AssertEqual("12345.apps.googleusercontent.com", loaded!.ClientId);
        AssertEqual("app-secret", loaded.ClientSecret);

        using (var ready = new GoogleCalendarService(oauthConfigPath: validPath, baseDataDirectory: tempDir))
        {
            AssertTrue(ready.IsConfigured, "Service marked configured");
            AssertEqual(CalendarConnectionState.Disconnected, ready.State, "Ready to connect");
            AssertTrue(!ready.TryRestoreSessionAsync().GetAwaiter().GetResult(), "No silent restore without stored DPAPI token");
        }

        // All-day event date span respects exclusive Google end date
        var allDay = new CalendarEventInfo(
            "1",
            "Holiday",
            new DateTimeOffset(2026, 12, 26, 0, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 12, 27, 0, 0, 0, TimeSpan.Zero),
            IsAllDay: true);
        AssertTrue(allDay.OccursOnDate(new DateOnly(2026, 12, 26)), "Occurs on start day");
        AssertTrue(!allDay.OccursOnDate(new DateOnly(2026, 12, 27)), "Exclusive end day excluded");
    }
    finally
    {
        if (Directory.Exists(tempDir))
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }
});

Run("AudioSpectrumProcessor: AGC normalizes quiet audio to full range while noise floor drops to zero", () =>
{
    var nowMs = 0L;
    var processor = new AudioSpectrumProcessor(
        silenceTimeout: TimeSpan.FromSeconds(2),
        clock: () => TimeSpan.FromMilliseconds(nowMs));

    const int sampleRate = 48000;
    var quietSine = new float[AudioSpectrumProcessor.FftLength];
    for (var i = 0; i < quietSine.Length; i++)
    {
        quietSine[i] = 0.008f * MathF.Sin(2f * MathF.PI * 440f * i / sampleRate);
    }

    // Feed a few frames of quiet audio (0.008 amplitude, well above 0.0005 noise floor)
    for (var frame = 0; frame < 4; frame++)
    {
        processor.ProcessMonoSamples(quietSine, sampleRate);
    }

    var quietBands = new double[AudioSpectrumProcessor.BandCount];
    processor.CopyBands(quietBands, idleDecay: 1.0);
    AssertTrue(quietBands.Max() > 0.75, $"AGC should lift quiet signal to full range (max={quietBands.Max():F3})");
    AssertTrue(!processor.IsSilenceTimeoutElapsed(), "Quiet audio above noise floor keeps visualizer active");

    // Feed sub-noise-floor signal (< 0.0005) -> decays cleanly to 0 and trips 2s silence gate
    var floorNoise = new float[AudioSpectrumProcessor.FftLength];
    for (var i = 0; i < floorNoise.Length; i++)
    {
        floorNoise[i] = 0.0002f * MathF.Sin(2f * MathF.PI * 440f * i / sampleRate);
    }

    nowMs = 2100;
    for (var frame = 0; frame < 20; frame++)
    {
        processor.ProcessMonoSamples(floorNoise, sampleRate);
    }

    var silentBands = new double[AudioSpectrumProcessor.BandCount];
    processor.CopyBands(silentBands, idleDecay: 1.0);
    AssertEqual(0.0, silentBands.Max(), "Sub-noise-floor signal must drop cleanly to 0");
    AssertTrue(processor.IsSilenceTimeoutElapsed(), "Sub-noise-floor signal must trigger silence auto-suspend");
});

Run("IslandWindow: compact media width expands cleanly for Pomodoro badge coexistence", () =>
{
    var baseWidth = IslandWindow.ComputeCompactMediaWidth(120, includePomodoroBadge: false);
    var withBadge = IslandWindow.ComputeCompactMediaWidth(120, includePomodoroBadge: true);
    AssertEqual(baseWidth + IslandWindow.CompactMediaPomodoroBadgeWidth, withBadge, "Badge adds exact extra width");
});

Run("TuiFormatters: FormatBlockBar produces exact segmented terminal bars", () =>
{
    AssertEqual("[░░░░░░░░░░]", TuiFormatters.FormatBlockBar(0, 10));
    AssertEqual("[█████░░░░░]", TuiFormatters.FormatBlockBar(50, 10));
    AssertEqual("[████████░░]", TuiFormatters.FormatBlockBar(80, 10));
    AssertEqual("[██████████]", TuiFormatters.FormatBlockBar(120, 10));
    AssertEqual("[░░░░░░░░░░]", TuiFormatters.FormatBlockBar(-10, 10));
});

Run("VirtualPetService: offline decay clamps at 0, dirty alert, sleep recovery, Sol/Sağ mini-game, media dance, persistence", () =>
{
    var tempDir = Path.Combine(Path.GetTempPath(), $"DesktopIsland.PetTest.{Guid.NewGuid():N}");
    var statePath = Path.Combine(tempDir, "pet_state.json");
    try
    {
        var now = new DateTimeOffset(2026, 12, 26, 10, 0, 0, TimeSpan.Zero);

        // 1. Offline decay clamps safely at 0 (never kills pet)
        var initial = new PetState(
            Species: PetSpecies.Dino,
            Name: "Rex",
            Hunger: 50,
            Cleanliness: 50,
            Happiness: 50,
            Energy: 50,
            Xp: 0,
            Level: 1,
            IsSleeping: false,
            LastUpdatedUtc: now.AddHours(-48));
        var decayed = VirtualPetService.ApplyElapsedTime(initial, TimeSpan.FromHours(48), now);
        AssertEqual(0.0, decayed.Hunger, "Hunger clamps at 0");
        AssertEqual(0.0, decayed.Cleanliness, "Cleanliness clamps at 0");
        AssertEqual(0.0, decayed.Happiness, "Happiness clamps at 0");
        AssertEqual(0.0, decayed.Energy, "Energy clamps at 0");

        // 2. Sleeping recovers energy
        var sleeping = initial with { Energy = 20, IsSleeping = true };
        var rested = VirtualPetService.ApplyElapsedTime(sleeping, TimeSpan.FromHours(2), now);
        AssertTrue(rested.Energy > 50.0, "Sleeping must restore energy");

        // 3. Actions, Sol/Sağ mini-game, XP/Level progression, media dance, LCD mode, and persistence
        var particleEvents = new List<PetParticleKind>();
        using (var svc = new VirtualPetService(
            mediaService: null,
            dispatcher: null,
            stateFilePath: statePath,
            clock: () => now,
            miniGameDirectionPicker: () => true))
        {
            svc.ParticleBurstRequested += (kind, _) => particleEvents.Add(kind);

            AssertEqual(PetSpecies.Cat, svc.CurrentSnapshot.Species, "Default species is Cat");
            AssertEqual("Pamuk", svc.CurrentSnapshot.Name, "Default Turkish name");

            svc.Rename("Mırnav");
            svc.ChangeSpecies(PetSpecies.Ghost);
            svc.ToggleLcdPalette();
            AssertEqual("Mırnav", svc.CurrentSnapshot.Name);
            AssertEqual(PetSpecies.Ghost, svc.CurrentSnapshot.Species);
            AssertTrue(svc.CurrentSnapshot.UseClassicGreenLcd, "LCD toggle switches to classic green");

            // Media playback triggers Dance while awake & idle
            svc.SetMediaPlaying(true);
            AssertEqual(PetAnimationState.Dance, svc.CurrentSnapshot.AnimationState, "Playing media triggers Dance");
            svc.SetMediaPlaying(false);
            AssertEqual(PetAnimationState.Idle, svc.CurrentSnapshot.AnimationState, "Paused media returns to Idle");

            // Feed (10 XP), Wash (10 XP), Mini-game win (20 XP) -> 40 XP -> Sv. 2
            svc.Feed();
            AssertEqual(PetAnimationState.Eat, svc.CurrentSnapshot.AnimationState);
            now = now.AddSeconds(4);
            svc.Wash();
            AssertEqual(PetAnimationState.Wash, svc.CurrentSnapshot.AnimationState);
            now = now.AddSeconds(4);

            AssertTrue(svc.StartMiniGame(), "Mini-game starts when energy sufficient");
            AssertTrue(svc.CurrentSnapshot.IsMiniGameActive, "Snapshot marks mini-game active");
            AssertTrue(svc.SubmitMiniGameGuess(guessRight: true), "Matching right guess wins mini-game");
            AssertTrue(!svc.CurrentSnapshot.IsMiniGameActive, "Mini-game finishes after guess");
            AssertEqual(PetAnimationState.Play, svc.CurrentSnapshot.AnimationState);
            AssertEqual(2, svc.CurrentSnapshot.Level, "40 XP levels pet from 1 to 2");

            AssertTrue(particleEvents.Contains(PetParticleKind.FoodCrumb), "Feed emits crumbs");
            AssertTrue(particleEvents.Contains(PetParticleKind.Bubble), "Wash emits bubbles");
            AssertTrue(particleEvents.Contains(PetParticleKind.Heart), "Play emits hearts");

            // Sleep overrides media dance
            svc.ToggleSleep();
            svc.SetMediaPlaying(true);
            AssertEqual(PetAnimationState.Sleep, svc.CurrentSnapshot.AnimationState, "Sleep overrides music dance");

            svc.FlushPendingSave();
        }

        AssertTrue(File.Exists(statePath), "pet_state.json must be written to disk");

        // Reload 1 hour later -> state persists
        now = now.AddHours(1);
        using (var reloaded = new VirtualPetService(mediaService: null, dispatcher: null, stateFilePath: statePath, clock: () => now))
        {
            AssertEqual("Mırnav", reloaded.CurrentSnapshot.Name, "Name persisted");
            AssertEqual(PetSpecies.Ghost, reloaded.CurrentSnapshot.Species, "Species persisted");
            AssertEqual(2, reloaded.CurrentSnapshot.Level, "Level persisted");
            AssertTrue(reloaded.CurrentSnapshot.IsSleeping, "Sleep state persisted");
            AssertTrue(reloaded.CurrentSnapshot.UseClassicGreenLcd, "LCD preference persisted");
        }

        // Dirty state triggers Dirty animation when awake & Cleanliness <= 25
        var dirtyJson = System.Text.Json.JsonSerializer.Serialize(new PetState(
            Species: PetSpecies.Cat,
            Name: "Pamuk",
            Hunger: 80,
            Cleanliness: 15,
            Happiness: 80,
            Energy: 80,
            IsSleeping: false,
            LastUpdatedUtc: now));
        File.WriteAllText(statePath, dirtyJson);
        using (var dirtySvc = new VirtualPetService(mediaService: null, dispatcher: null, stateFilePath: statePath, clock: () => now))
        {
            AssertTrue(dirtySvc.CurrentSnapshot.IsDirty, "Low cleanliness sets IsDirty");
            AssertEqual(PetAnimationState.Dirty, dirtySvc.CurrentSnapshot.AnimationState, "Dirty pet shows Dirty animation");
        }

        // Corrupt JSON recovers safely
        File.WriteAllText(statePath, "{ invalid json");
        using (var recovered = new VirtualPetService(mediaService: null, dispatcher: null, stateFilePath: statePath, clock: () => now))
        {
            AssertEqual("Pamuk", recovered.CurrentSnapshot.Name, "Corrupt file falls back cleanly");
        }
    }
    finally
    {
        if (Directory.Exists(tempDir))
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }
});

Run("PixelSpriteRenderer: 6 species (incl. Fox/Frog) x 9 Tamagotchi states, 6 particles, and custom PNG sprite-sheet loader", () =>
{
    var allSpecies = Enum.GetValues<PetSpecies>();
    AssertEqual(6, allSpecies.Length, "Must include 6 species: Cat, Dog, Dino, Ghost, Fox, Frog");
    AssertEqual("Tilki", VirtualPetService.GetSpeciesDisplayName(PetSpecies.Fox));
    AssertEqual("Kurbağa", VirtualPetService.GetSpeciesDisplayName(PetSpecies.Frog));

    var emptyCustomDir = Path.Combine(Path.GetTempPath(), $"DesktopIsland.NoSprites.{Guid.NewGuid():N}");
    foreach (var species in allSpecies)
    {
        foreach (var state in Enum.GetValues<PetAnimationState>())
        {
            var frames = PixelSpriteRenderer.GetFrames(species, state, customSpritesDirectory: emptyCustomDir);
            AssertTrue(frames.Count >= 2, $"{species}/{state} must have multi-frame animation");
            foreach (var frame in frames)
            {
                AssertEqual(PixelSpriteRenderer.SpriteSize, frame.PixelWidth, $"{species}/{state} width");
                AssertEqual(PixelSpriteRenderer.SpriteSize, frame.PixelHeight, $"{species}/{state} height");
                AssertTrue(frame.IsFrozen, $"{species}/{state} frame must be frozen");

                var buf = new byte[frame.PixelWidth * frame.PixelHeight * 4];
                frame.CopyPixels(buf, frame.PixelWidth * 4, 0);
                var opaqueCount = 0;
                for (var i = 3; i < buf.Length; i += 4)
                {
                    if (buf[i] > 0)
                    {
                        opaqueCount++;
                    }
                }

                AssertTrue(opaqueCount >= 20, $"{species}/{state} must contain visible 1-bit pixel art");
            }

            // The compact pill shows only the bottom 15 rows, so nothing may be drawn above them.
            foreach (var frame in PixelSpriteRenderer.GetFrames(species, state, customSpritesDirectory: emptyCustomDir, compact: true))
            {
                var top = new byte[24 * 9 * 4];
                frame.CopyPixels(new System.Windows.Int32Rect(0, 0, 24, 9), top, 24 * 4, 0);
                AssertTrue(top.All(b => b == 0), $"{species}/{state} compact pose must not be clipped");
            }
        }
    }

    foreach (var kind in Enum.GetValues<PetParticleKind>())
    {
        var bmp = PixelSpriteRenderer.GetParticleSprite(kind);
        AssertEqual(PixelSpriteRenderer.ParticleSize, bmp.PixelWidth, $"{kind} width");
        AssertEqual(PixelSpriteRenderer.ParticleSize, bmp.PixelHeight, $"{kind} height");
        AssertTrue(bmp.IsFrozen, $"{kind} particle must be frozen");
    }

    // Custom horizontal PNG sprite strip (48x16 -> 3 frames of 16x16) overrides built-in frames
    var customDir = Path.Combine(Path.GetTempPath(), $"DesktopIsland.CustomSprites.{Guid.NewGuid():N}");
    Directory.CreateDirectory(customDir);
    try
    {
        var strip = new System.Windows.Media.Imaging.WriteableBitmap(48, 16, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null);
        var bytes = new byte[48 * 16 * 4];
        for (var i = 3; i < bytes.Length; i += 4)
        {
            bytes[i] = 255;
        }
        strip.WritePixels(new System.Windows.Int32Rect(0, 0, 48, 16), bytes, 48 * 4, 0);

        var pngPath = Path.Combine(customDir, "cat_idle.png");
        using (var fs = File.Create(pngPath))
        {
            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(strip));
            encoder.Save(fs);
        }

        PixelSpriteRenderer.ClearCustomSpriteCache();
        var customFrames = PixelSpriteRenderer.GetFrames(PetSpecies.Cat, PetAnimationState.Idle, customSpritesDirectory: customDir);
        AssertEqual(3, customFrames.Count, "48x16 PNG strip should auto-slice into 3 frames");
        AssertEqual(16, customFrames[0].PixelWidth, "Sliced frame width is 16");
        AssertEqual(16, customFrames[0].PixelHeight, "Sliced frame height is 16");
    }
    finally
    {
        PixelSpriteRenderer.ClearCustomSpriteCache();
        if (Directory.Exists(customDir))
        {
            Directory.Delete(customDir, recursive: true);
        }
    }
});

Run("SettingsStore: ShowPetInCompactIsland defaults to true and round-trips", () =>
{
    var tempDir = Path.Combine(Path.GetTempPath(), $"DesktopIsland.PetSettingTest.{Guid.NewGuid():N}");
    Directory.CreateDirectory(tempDir);
    var path = Path.Combine(tempDir, "settings.json");
    try
    {
        var store = new SettingsStore(path);
        AssertTrue(store.Load().ShowPetInCompactIsland, "ShowPetInCompactIsland defaults to true");

        var disabled = new AppSettings(ShowPetInCompactIsland: false);
        store.Save(disabled);
        AssertTrue(!store.Load().ShowPetInCompactIsland, "ShowPetInCompactIsland=false persists");
    }
    finally
    {
        if (Directory.Exists(tempDir))
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }
});

Run("VirtualPetViewModel: compact mode roams horizontally when awake, walks to the center to sleep, pauses timer on expand/tuck", () =>
{
    var tempDir = Path.Combine(Path.GetTempPath(), $"DesktopIsland.CompactRoamTest.{Guid.NewGuid():N}");
    var statePath = Path.Combine(tempDir, "pet_state.json");
    try
    {
        using var svc = new VirtualPetService(mediaService: null, dispatcher: null, stateFilePath: statePath);
        using var vm = new VirtualPetViewModel(svc, System.Windows.Threading.Dispatcher.CurrentDispatcher, rng: new Random(42));

        // Timer lifecycle: starts only in Compact idle, immediately pauses on Expanded or Tucked/hidden
        vm.UpdateActivity(stageActive: false, compactActive: true, anyWindowVisibleAndUntucked: true);
        AssertTrue(vm.IsCompactTimerRunning, "Compact roaming timer runs in Compact idle");

        vm.UpdateActivity(stageActive: true, compactActive: false, anyWindowVisibleAndUntucked: true);
        AssertTrue(!vm.IsCompactTimerRunning, "Compact roaming timer stops when Expanded");

        vm.UpdateActivity(stageActive: false, compactActive: false, anyWindowVisibleAndUntucked: false);
        AssertTrue(!vm.IsCompactTimerRunning, "Compact roaming timer stops when Tucked/hidden");

        // Awake roaming moves X within safe pill bounds and flips facing direction
        var startX = vm.CompactPetX;
        var moved = false;
        var sawWalk = false;
        for (var i = 0; i < 60; i++)
        {
            vm.StepCompactTick();
            AssertTrue(
                vm.CompactPetX >= VirtualPetViewModel.CompactMinX && vm.CompactPetX <= VirtualPetViewModel.CompactMaxX,
                $"CompactPetX={vm.CompactPetX} must stay within safe pill bounds");
            if (Math.Abs(vm.CompactPetX - startX) > 1.0)
            {
                moved = true;
            }

            if (vm.IsCompactWalking)
            {
                sawWalk = true;
            }
        }

        AssertTrue(moved && sawWalk, "Awake compact pet must roam horizontally");

        // Sleeping: walk to the exact center first, lie down only there, then stay put
        bool ShowsSleep() => PixelSpriteRenderer
            .GetFrames(svc.CurrentSnapshot.Species, PetAnimationState.Sleep, compact: true)
            .Any(f => ReferenceEquals(f, vm.CompactSprite));
        AssertTrue(vm.CompactPetX != VirtualPetViewModel.CompactCenterX, "Test needs an off-center start");
        svc.ToggleSleep();
        for (var i = 0; i < 40 && vm.CompactPetX != VirtualPetViewModel.CompactCenterX; i++)
        {
            AssertTrue(!ShowsSleep(), "Must not sleep before reaching the center");
            var before = Math.Abs(vm.CompactPetX - VirtualPetViewModel.CompactCenterX);
            vm.StepCompactTick();
            AssertTrue(Math.Abs(vm.CompactPetX - VirtualPetViewModel.CompactCenterX) < before, "Moves toward the center");
        }

        AssertEqual(VirtualPetViewModel.CompactCenterX, vm.CompactPetX, "Reaches the exact center");
        AssertTrue(ShowsSleep(), "Falls asleep at the center");
        for (var i = 0; i < 40; i++)
        {
            vm.StepCompactTick();
            AssertEqual(VirtualPetViewModel.CompactCenterX, vm.CompactPetX, "Sleeping compact pet must stay centered");
            AssertTrue(!vm.IsCompactWalking, "Sleeping compact pet must not walk");
        }
    }
    finally
    {
        if (Directory.Exists(tempDir))
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }
});

Run("VirtualPetViewModel: petting plays the love animation once and never wakes a sleeping pet", () =>
{
    var tempDir = Path.Combine(Path.GetTempPath(), $"DesktopIsland.PetLoveTest.{Guid.NewGuid():N}");
    try
    {
        using var svc = new VirtualPetService(mediaService: null, dispatcher: null, stateFilePath: Path.Combine(tempDir, "pet_state.json"));
        using var vm = new VirtualPetViewModel(svc, System.Windows.Threading.Dispatcher.CurrentDispatcher, rng: new Random(42));
        bool Shows(PetAnimationState state) => PixelSpriteRenderer
            .GetFrames(svc.CurrentSnapshot.Species, state)
            .Any(f => ReferenceEquals(f, vm.CurrentSprite));

        vm.PetCommand.Execute(null);
        vm.StepStageTick();
        AssertTrue(Shows(PetAnimationState.Love), "Click shows love frames");
        for (var i = 0; i < 16; i++)
        {
            vm.StepStageTick();
        }

        AssertTrue(!Shows(PetAnimationState.Love), "Love ends on its own");

        svc.ToggleSleep();
        vm.PetCommand.Execute(null);
        vm.StepStageTick();
        AssertTrue(Shows(PetAnimationState.Sleep), "Sleeping pet keeps sleeping");
    }
    finally
    {
        if (Directory.Exists(tempDir))
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }
});

Run("IslandWindow: compact pet always uses a whole-pixel scale", () =>
{
    foreach (var dpi in new[] { 1.0, 1.25, 1.5, 1.75, 2.0 })
    {
        var pixelScale = IslandWindow.ComputeCompactPetSize(dpi) * dpi / PixelSpriteRenderer.SpriteSize;
        AssertTrue(Math.Abs(pixelScale - Math.Round(pixelScale)) < 0.0001 && pixelScale >= 2, $"Scale {pixelScale} at {dpi}");
        AssertTrue(14 * pixelScale / dpi <= 30, $"Pose fits the pill at {dpi}");
    }
});

Run("ThemeService: 13 presets + Custom palette, hex validation, and alpha-only BackgroundOpacity clamping", () =>
{
    var palettes = ThemeService.GetAllPalettes();
    AssertEqual(14, palettes.Count, "13 built-in palettes + Özel (Custom)");
    AssertEqual(ThemeService.DefaultThemeId, ThemeService.NormalizeThemeId(null), "Default is catppuccin-mocha");
    AssertEqual("monokai", ThemeService.NormalizeThemeId("Monokai"), "Name/legacy normalization");
    AssertEqual("kanagawa-wave", ThemeService.NormalizeThemeId("Kanagawa Wave"), "Full name normalization");
    AssertEqual(ThemeService.CustomThemeId, ThemeService.NormalizeThemeId("Özel (Custom)"), "Custom alias normalization");

    // Hex validation
    AssertTrue(ThemeService.TryNormalizeHex("#aabbcc", out var hex1) && hex1 == "#AABBCC", "Lowercase hex normalizes");
    AssertTrue(ThemeService.TryNormalizeHex("00ff88", out var hex2) && hex2 == "#00FF88", "Bare 6-digit hex normalizes");
    AssertTrue(!ThemeService.TryNormalizeHex("#12345", out _), "5-digit hex rejected");
    AssertTrue(!ThemeService.TryNormalizeHex("#GGGGGG", out _), "Non-hex chars rejected");

    // Opacity clamping [0.20..1.00]
    AssertEqual(0.20, ThemeService.NormalizeOpacity(0.05), "Clamps min opacity to 0.20");
    AssertEqual(1.00, ThemeService.NormalizeOpacity(1.50), "Clamps max opacity to 1.00");
    AssertEqual(0.88, ThemeService.NormalizeOpacity(double.NaN), "NaN falls back to 0.88");

    // ResourceDictionary applies opacity ONLY to background/surface alpha; text/border/accent stay 100% opaque
    var custom = new CustomThemeColors(
        Background: "#101420",
        Surface: "#181E2E",
        Border: "#445566",
        Accent: "#00F0FF",
        SecondaryAccent: "#FF2E97",
        TextPrimary: "#E0F7FF");
    var customPalette = ThemeService.ResolvePalette(ThemeService.CustomThemeId, custom);
    var dict = ThemeService.BuildResourceDictionary(customPalette, backgroundOpacity: 0.50);

    var bgBrush = (System.Windows.Media.SolidColorBrush)dict["IslandBackgroundBrush"];
    var textBrush = (System.Windows.Media.SolidColorBrush)dict["IslandTextBrush"];
    var borderBrush = (System.Windows.Media.SolidColorBrush)dict["IslandBorderBrush"];
    var accentBrush = (System.Windows.Media.SolidColorBrush)dict["IslandAccentBrush"];

    AssertEqual((byte)128, bgBrush.Color.A, "50% BackgroundOpacity yields ~128 alpha on IslandBackgroundBrush");
    AssertEqual((byte)255, textBrush.Color.A, "Text remains 100% opaque");
    AssertEqual((byte)255, borderBrush.Color.A, "Border remains 100% opaque");
    AssertEqual((byte)255, accentBrush.Color.A, "Accent remains 100% opaque");
    AssertEqual("#00F0FF", ThemeService.ToHex(accentBrush.Color), "Custom accent color applied");
});

Run("StartupService: quoted command formatting, path extraction, and Run key toggle sync", () =>
{
    var sampleExe = @"C:\Program Files\DesktopIsland\DesktopIsland.exe";
    var formatted = StartupService.FormatLaunchCommand(sampleExe);
    AssertEqual($"\"{Path.GetFullPath(sampleExe)}\"", formatted, "Executable path wrapped in quotes");
    AssertEqual(Path.GetFullPath(sampleExe), StartupService.ExtractExecutablePath(formatted), "Quoted path extracted");
    AssertEqual(Path.GetFullPath(sampleExe), StartupService.ExtractExecutablePath($"{sampleExe} --minimized"), "Unquoted path with args extracted");

    var memStore = new InMemoryStartupRegistryStore();
    var startup = new StartupService(
        processPathProvider: () => sampleExe,
        registryStore: memStore);

    AssertTrue(!startup.IsEnabled(), "Disabled initially when Run key absent");
    AssertTrue(startup.SetEnabled(true), "Enable writes Run value");
    AssertTrue(startup.IsEnabled(), "IsEnabled syncs true after write");
    AssertEqual(formatted, startup.GetRegisteredCommand(), "Registry value stores quoted process path");
    AssertEqual(StartupService.DefaultRunSubKeyPath, memStore.LastSubKey, "Uses HKCU Run subkey");
    AssertEqual(StartupService.DefaultValueName, memStore.LastValueName, "Uses DesktopIsland value name");

    // Moved executable path does not falsely report enabled until updated
    var movedStartup = new StartupService(
        processPathProvider: () => @"D:\Tools\DesktopIsland.exe",
        registryStore: memStore);
    AssertTrue(!movedStartup.IsEnabled(), "Different exe path reports disabled");

    AssertTrue(startup.SetEnabled(false), "Disable removes Run value");
    AssertTrue(!startup.IsEnabled(), "IsEnabled syncs false after delete");
});

Run("CrashLogger: appends timestamped diagnostics and enforces bounded log file size", () =>
{
    var tempDir = Path.Combine(Path.GetTempPath(), $"DesktopIsland_CrashTest_{Guid.NewGuid():N}");
    var logPath = Path.Combine(tempDir, "logs", "crash.log");
    try
    {
        CrashLogger.LogException("Dispatcher", new InvalidOperationException("Test patlaması"), isTerminating: false, logFilePath: logPath, maxBytes: 4096);
        AssertTrue(File.Exists(logPath), "crash.log created");
        var firstContent = File.ReadAllText(logPath);
        AssertTrue(firstContent.Contains("[Dispatcher]", StringComparison.Ordinal), "Source logged");
        AssertTrue(firstContent.Contains("Test patlaması", StringComparison.Ordinal), "Exception message logged");

        // Write many large entries to exceed cap and ensure file stays bounded and retains latest entries
        for (var i = 0; i < 40; i++)
        {
            CrashLogger.LogRaw("TaskScheduler", $"Entry-{i:D2}: " + new string('X', 220), logFilePath: logPath, maxBytes: 2048);
        }

        var fileInfo = new FileInfo(logPath);
        AssertTrue(fileInfo.Length <= 2048, $"crash.log size {fileInfo.Length} must stay <= 2048 bytes");
        var boundedText = File.ReadAllText(logPath);
        AssertTrue(boundedText.Contains("Entry-39", StringComparison.Ordinal), "Newest entry preserved after truncation");
    }
    finally
    {
        if (Directory.Exists(tempDir))
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }
});

Run("ClipboardHistoryStore: enforces total image byte cap while prioritizing unpinned eviction", () =>
{
    var store = new ClipboardHistoryStore(maxItems: 20, maxImageBytes: 2500);
    ClipboardEntry MakeImg(string tag, int size, bool pinned = false) => new(
        Id: Guid.NewGuid(),
        Kind: ClipboardEntryKind.Image,
        ContentHash: "I:" + tag,
        Text: null,
        PreviewText: tag,
        ImagePngBytes: new byte[size],
        Thumbnail: null,
        CapturedAt: DateTimeOffset.UtcNow,
        IsPinned: pinned);

    var pinnedImg = MakeImg("pinned-1", 1000, pinned: false);
    AssertTrue(store.TryAdd(pinnedImg), "Add first image");
    AssertTrue(store.TogglePin(pinnedImg.Id), "Pin first image");

    AssertTrue(store.TryAdd(MakeImg("unpinned-2", 1000)), "Add second image (total 2000)");
    AssertEqual(2000L, store.TotalImageBytes, "Total image bytes tracked");

    // Adding a 3rd 1000-byte image pushes total to 3000 > 2500 -> must evict unpinned-2, keeping pinned-1 and new-3
    AssertTrue(store.TryAdd(MakeImg("new-3", 1000)), "Add third image triggers byte cap eviction");
    AssertTrue(store.TotalImageBytes <= 2500, $"Total image bytes {store.TotalImageBytes} <= 2500");
    AssertTrue(store.Items.Any(x => x.ContentHash == "I:pinned-1"), "Pinned image preserved");
    AssertTrue(store.Items.Any(x => x.ContentHash == "I:new-3"), "Newest image preserved");
    AssertTrue(store.Items.All(x => x.ContentHash != "I:unpinned-2"), "Oldest unpinned image evicted");
});

Run("AudioVisualizerService: SetSuspended pauses visualizer when island is tucked or hidden", () =>
{
    using var media = new MediaService();
    using var visualizer = new AudioVisualizerService(media, System.Windows.Threading.Dispatcher.CurrentDispatcher);
    AssertTrue(!visualizer.IsSuspended, "Not suspended initially");

    visualizer.SetSuspended(true);
    AssertTrue(visualizer.IsSuspended, "Suspended when island tucked/hidden");
    AssertTrue(!visualizer.IsCapturing, "Not capturing while suspended");

    visualizer.SetSuspended(false);
    AssertTrue(!visualizer.IsSuspended, "Resumes suspension flag when untucked");
});

Run("GoogleCalendarService: embedded oauth.config.json fallback and external override order", () =>
{
    using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(
        "{\"GoogleOAuth\":{\"ClientId\":\"stream-id.apps.googleusercontent.com\",\"ClientSecret\":\"stream-sec\"}}"));
    var fromStream = GoogleOAuthConfig.TryLoadFromStream(stream);
    AssertTrue(fromStream is not null && fromStream.IsValid, "Stream OAuth config parses cleanly");
    AssertEqual("stream-id.apps.googleusercontent.com", fromStream!.ClientId);

    var embeddedAvailable = typeof(GoogleCalendarService).Assembly
        .GetManifestResourceStream(GoogleCalendarService.EmbeddedConfigResourceName) is not null;

    var tempDir = Path.Combine(Path.GetTempPath(), $"DesktopIsland.OAuthEmbedTest.{Guid.NewGuid():N}");
    Directory.CreateDirectory(tempDir);
    try
    {
        var missingPath = Path.Combine(tempDir, "missing.oauth.config.json");
        if (embeddedAvailable)
        {
            var embeddedCfg = GoogleOAuthConfig.TryLoadFromEmbeddedResource(typeof(GoogleCalendarService).Assembly);
            AssertTrue(embeddedCfg is not null && embeddedCfg.IsValid, "Embedded DesktopIsland.oauth.config.json is valid");

            using var fallbackSvc = new GoogleCalendarService(
                oauthConfigPath: missingPath,
                baseDataDirectory: tempDir,
                allowEmbeddedFallback: true);
            AssertTrue(fallbackSvc.IsConfigured, "Falls back to embedded resource when external oauth.config.json is absent");
            AssertEqual(CalendarConnectionState.Disconnected, fallbackSvc.State, "Ready to connect using embedded OAuth");
        }

        // External file overrides embedded resource when present
        var externalPath = Path.Combine(tempDir, "oauth.config.json");
        File.WriteAllText(externalPath, "{\"GoogleOAuth\":{\"ClientId\":\"ext-override.apps.googleusercontent.com\",\"ClientSecret\":\"ext-sec\"}}");
        var extCfg = GoogleOAuthConfig.TryLoadFromFile(externalPath);
        AssertEqual("ext-override.apps.googleusercontent.com", extCfg?.ClientId, "External config takes precedence");
    }
    finally
    {
        if (Directory.Exists(tempDir))
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }
});

Run("FullscreenDetector: 8px physical tolerance, MonitorFromWindow scoping, live monitor bounds, and optional D3D fallback", () =>
{
    var mon1 = new MonitorInfo(@"\\.\DISPLAY1", "Display 1", new PixelRect(0, 0, 3840, 2160), new PixelRect(0, 0, 3840, 2100), 144, 144, true);
    var mon2 = new MonitorInfo(@"\\.\DISPLAY2", "Display 2", new PixelRect(3840, 0, 5760, 1080), new PixelRect(3840, 0, 5760, 1040), 96, 96, false);

    const uint selfPid = 1000;
    const uint appPid = 2000;

    // 1. Borderless/YouTube fullscreen within 8px physical tolerance on high-DPI Display 1 (without D3D flag)
    var videoSnap = new ForegroundWindowSnapshot(
        Handle: 501,
        ProcessId: appPid,
        ClassName: "Chrome_WidgetWin_1",
        RectPx: new PixelRect(6, 4, 3834, 2154),
        IsVisible: true,
        IsMinimized: false,
        IsCloaked: false,
        IsShellOrDesktop: false,
        MonitorDeviceName: mon1.DeviceName,
        MonitorBoundsPx: mon1.BoundsPx,
        IsD3DFullscreenFallback: false);
    AssertTrue(FullscreenDetector.IsFullscreenOnMonitor(videoSnap, mon1, selfPid), "Fullscreen within 8px tolerance detected on Display 1");
    AssertTrue(!FullscreenDetector.IsFullscreenOnMonitor(videoSnap, mon2, selfPid), "Fullscreen on Display 1 must never tuck Display 2");

    // 2. Dynamic game resolution switch: live MonitorBoundsPx is 1920x1080 while cached MonitorInfo is 3840x2160
    var scaledGameSnap = new ForegroundWindowSnapshot(
        Handle: 502,
        ProcessId: appPid,
        ClassName: "UnrealWindow",
        RectPx: new PixelRect(0, 0, 1920, 1080),
        IsVisible: true,
        IsMinimized: false,
        IsCloaked: false,
        IsShellOrDesktop: false,
        MonitorDeviceName: mon1.DeviceName,
        MonitorBoundsPx: new PixelRect(0, 0, 1920, 1080),
        IsD3DFullscreenFallback: false);
    AssertTrue(FullscreenDetector.IsFullscreenOnMonitor(scaledGameSnap, mon1, selfPid), "Live GetMonitorInfo bounds match scaled fullscreen game");

    // 3. Optional SHQueryUserNotificationState (QUNS_RUNNING_D3D_FULL_SCREEN) fallback on foreground monitor only
    var d3dFallbackSnap = new ForegroundWindowSnapshot(
        Handle: 503,
        ProcessId: appPid,
        ClassName: "Direct3DWindowClass",
        RectPx: new PixelRect(0, 0, 0, 0),
        IsVisible: true,
        IsMinimized: false,
        IsCloaked: false,
        IsShellOrDesktop: false,
        MonitorDeviceName: mon2.DeviceName,
        MonitorBoundsPx: mon2.BoundsPx,
        IsD3DFullscreenFallback: true);
    AssertTrue(FullscreenDetector.IsFullscreenOnMonitor(d3dFallbackSnap, mon2, selfPid), "D3D fallback tucks foreground window's monitor");
    AssertTrue(!FullscreenDetector.IsFullscreenOnMonitor(d3dFallbackSnap, mon1, selfPid), "D3D fallback does not tuck other monitors");

    // 4. Shell window ignored even if D3D flag is set
    var shellSnap = d3dFallbackSnap with { ClassName = "Shell_SecondaryTrayWnd" };
    AssertTrue(!FullscreenDetector.IsFullscreenOnMonitor(shellSnap, mon2, selfPid), "Shell classes remain excluded even with D3D fallback");

    // 5. Direct HMONITOR handle comparison (zero coordinate/DPI math)
    nint hMon1 = new(0x10001);
    nint hMon2 = new(0x20002);
    var hMonSnap = videoSnap with { MonitorHandle = hMon1 };
    AssertEqual(hMon1, FullscreenDetector.GetFullscreenMonitorHandle(hMonSnap, selfPid), "Resolves active fullscreen HMONITOR");
    AssertTrue(FullscreenDetector.IsFullscreenOnMonitorHandle(hMonSnap, hMon1, selfPid), "Matches same HMONITOR handle directly");
    AssertTrue(!FullscreenDetector.IsFullscreenOnMonitorHandle(hMonSnap, hMon2, selfPid), "Does not match different HMONITOR handle");
    AssertTrue(!FullscreenDetector.IsFullscreenOnMonitorHandle(hMonSnap, 0, selfPid), "Zero target HMONITOR never matches");

    // 6. CoreWindow: Start/Search excluded, fullscreen UWP app (or elevated unknown process) allowed
    var startMenuCore = new ForegroundWindowSnapshot(
        Handle: 601,
        ProcessId: appPid,
        ClassName: "Windows.UI.Core.CoreWindow",
        RectPx: new PixelRect(0, 0, 3840, 2160),
        IsVisible: true,
        IsMinimized: false,
        IsCloaked: false,
        IsShellOrDesktop: false,
        MonitorDeviceName: mon1.DeviceName,
        MonitorBoundsPx: mon1.BoundsPx,
        MonitorHandle: hMon1,
        ProcessExecutableName: "SearchHost.exe",
        WindowTitle: "Search");
    AssertTrue(!FullscreenDetector.IsFullscreenOnMonitorHandle(startMenuCore, hMon1, selfPid), "Start/Search CoreWindow excluded");

    var uwpFullscreenApp = startMenuCore with
    {
        Handle = 602,
        ProcessExecutableName = "Minecraft.Windows.exe",
        WindowTitle = "Minecraft"
    };
    AssertTrue(FullscreenDetector.IsFullscreenOnMonitorHandle(uwpFullscreenApp, hMon1, selfPid), "Fullscreen UWP CoreWindow app allowed");

    var elevatedUnknownCore = startMenuCore with
    {
        Handle = 603,
        ProcessExecutableName = null,
        WindowTitle = "Netflix"
    };
    AssertTrue(FullscreenDetector.IsFullscreenOnMonitorHandle(elevatedUnknownCore, hMon1, selfPid), "CoreWindow with OpenProcess denied still triggers fullscreen");
});

Run("HoverStateMachine: file drag expands immediately, survives child leave/over, collapses on leave", () =>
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
    sm.OnDragOver();
    AssertEqual(IslandVisualState.Expanded, sm.State, "Drag expands without debounce");
    AssertTrue(!hoverIn.IsRunning, "Pending hover-in is cancelled");

    sm.OnPointerLeave();
    AssertTrue(hoverOut.IsRunning, "Leave starts grace");
    sm.OnDragOver();
    AssertTrue(!hoverOut.IsRunning, "DragOver cancels grace");

    sm.OnPointerLeave();
    hoverOut.Trigger();
    AssertEqual(IslandVisualState.Compact, sm.State, "Collapses after leaving");

    sm.SetFullscreen(true);
    sm.OnDragOver();
    AssertEqual(IslandVisualState.Tucked, sm.State, "Tucked strip only opens through the dwell");
});

Run("FileShelfService: add, dedupe, cap, persistence, removal keeps files, corrupt fallback", () =>
{
    var root = Path.Combine(Path.GetTempPath(), "DesktopIslandShelf_" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(root);
    try
    {
        var store = Path.Combine(root, "state", "shelf.json");
        string MakeFile(string name)
        {
            var p = Path.Combine(root, name);
            File.WriteAllText(p, "x");
            return p;
        }

        var a = MakeFile("a.txt");
        var b = MakeFile("b.txt");
        var folder = Path.Combine(root, "folder");
        Directory.CreateDirectory(folder);

        var shelf = new FileShelfService(store);
        var first = shelf.AddPaths(new[] { a, b, folder + Path.DirectorySeparatorChar, Path.Combine(root, "missing.txt") });
        AssertEqual(new ShelfAddResult(3, 0, 1, false), first);
        AssertTrue(shelf.Items.Select(x => x.Path).SequenceEqual(new[] { a, b, folder }), "Drop order kept");
        AssertTrue(shelf.Items[2].IsDirectory, "Folder detected");

        AssertEqual(new ShelfAddResult(0, 1, 0, false), shelf.AddPaths(new[] { b.ToUpperInvariant() }));
        AssertEqual(b, shelf.Items[0].Path, "Duplicate moves to top");

        var reloaded = new FileShelfService(store);
        AssertTrue(reloaded.Items.SequenceEqual(shelf.Items), "Survives restart");

        AssertTrue(reloaded.Remove(reloaded.Items[0].Id), "Remove");
        AssertTrue(File.Exists(b), "Removing never deletes the file");

        var many = Enumerable.Range(0, FileShelfService.MaxItems).Select(i => MakeFile($"m{i}.txt")).ToArray();
        var overflow = reloaded.AddPaths(many);
        AssertTrue(overflow.IsFull, "Full reported");
        AssertEqual(2, overflow.Rejected);
        AssertTrue(reloaded.Items.Any(x => x.Path == a), "Existing items are not evicted");

        File.WriteAllText(store, "{broken");
        AssertEqual(0, new FileShelfService(store).Items.Count, "Corrupt file falls back to empty");
    }
    finally
    {
        Directory.Delete(root, recursive: true);
    }
});

Run("Shelf: drop effect never moves and sizes format cleanly", () =>
{
    var all = System.Windows.DragDropEffects.Copy | System.Windows.DragDropEffects.Move | System.Windows.DragDropEffects.Link;
    AssertEqual(System.Windows.DragDropEffects.Copy, IslandWindow.ResolveShelfDropEffect(all));
    AssertEqual(System.Windows.DragDropEffects.None, IslandWindow.ResolveShelfDropEffect(System.Windows.DragDropEffects.Move));
    AssertEqual("512 B", ShelfItemViewModel.FormatSize(512));
    AssertEqual("1,5 MB", ShelfItemViewModel.FormatSize(1536 * 1024));
});

Run("HoverStateMachine: notification surfaces from compact and tucked, waits behind an expanded panel", () =>
{
    var timers = new List<ManualTimer>();
    using var sm = new HoverStateMachine(() =>
    {
        var t = new ManualTimer();
        timers.Add(t);
        return t;
    });

    sm.OnPointerEnter();
    sm.ShowNotification();
    AssertEqual(IslandVisualState.Notification, sm.State);
    AssertTrue(!timers[0].IsRunning, "Pending hover-in must not replace the notification");
    sm.EndNotification();
    AssertEqual(IslandVisualState.Compact, sm.State);

    sm.SetFullscreen(true);
    sm.ShowNotification();
    AssertEqual(IslandVisualState.Notification, sm.State, "Fullscreen still shows notifications");
    sm.EndNotification();
    AssertEqual(IslandVisualState.Tucked, sm.State, "Returns to the tucked strip");
    sm.SetFullscreen(false);

    sm.OnPointerEnter();
    timers[0].Trigger();
    sm.ShowNotification();
    AssertEqual(IslandVisualState.Expanded, sm.State, "An open panel is not interrupted");
    sm.OnPointerLeave();
    timers[1].Trigger();
    AssertEqual(IslandVisualState.Notification, sm.State, "Collapses to the active notification");
    sm.SetFullscreen(true);
    AssertEqual(IslandVisualState.Tucked, sm.State);
});

Run("DoNotDisturbService: silences, restores the original, survives a crash, respects user changes", () =>
{
    var marker = Path.Combine(Path.GetTempPath(), "DesktopIslandDnd_" + Guid.NewGuid().ToString("N"), "dnd.txt");
    const string original = "Microsoft.QuietHoursProfile.Unrestricted";
    const string priority = "Microsoft.QuietHoursProfile.PriorityOnly";
    try
    {
        var profile = new FakeQuietHours { Value = original };
        DoNotDisturbService Create() => new(profile, marker, TimeSpan.Zero);

        AssertTrue(Create().Release(), "Nothing to restore");
        AssertEqual(0, profile.Writes, "Never touches Windows without a saved original");

        AssertTrue(Create().Acquire(), "Acquire");
        AssertTrue(Create().Acquire(), "Acquire again, as after a crash");
        AssertEqual(DoNotDisturbService.SilentProfile, profile.Value);
        AssertTrue(Create().Release(), "Release");
        AssertEqual(original, profile.Value, "Original restored by a new instance");
        AssertTrue(!File.Exists(marker), "Marker removed");

        Create().Acquire();
        profile.Value = priority;
        Create().Release();
        AssertEqual(priority, profile.Value, "A change made by the user is kept");

        profile.Value = original;
        profile.IgnoreWrites = true;
        AssertTrue(!Create().Acquire(), "Reports when Windows ignores the change");
    }
    finally
    {
        Directory.Delete(Path.GetDirectoryName(marker)!, recursive: true);
    }
});

Run("NotificationService: baseline is silent, new items announced, Windows restored on failure and stop", () =>
{
    var marker = Path.Combine(Path.GetTempPath(), "DesktopIslandDnd_" + Guid.NewGuid().ToString("N"), "dnd.txt");
    const string original = "Microsoft.QuietHoursProfile.Unrestricted";
    try
    {
        var profile = new FakeQuietHours { Value = original };
        var source = new FakeNotificationSource();
        source.Entries = [FakeNotificationSource.Entry(1)];
        using var service = new NotificationService(
            null, source, new DoNotDisturbService(profile, marker, TimeSpan.Zero), TimeSpan.FromMilliseconds(5));
        var fresh = new System.Collections.Concurrent.ConcurrentQueue<uint>();
        var updates = 0;
        service.Updated += (_, added) =>
        {
            foreach (var entry in added)
            {
                fresh.Enqueue(entry.Id);
            }

            Interlocked.Increment(ref updates);
        };
        void Until(Func<bool> condition, string message) =>
            AssertTrue(SpinWait.SpinUntil(condition, TimeSpan.FromSeconds(5)), message);

        source.AccessAllowed = false;
        service.SetEnabled(true);
        Until(() => service.State == NotificationServiceState.AccessDenied, "Denied");
        AssertEqual(0, profile.Writes, "Windows stays untouched without access");
        service.SetEnabled(false);

        source.AccessAllowed = true;
        service.SetEnabled(true);
        Until(() => service.State == NotificationServiceState.Active && updates > 0, "Active");
        AssertEqual(DoNotDisturbService.SilentProfile, profile.Value);
        AssertEqual(0, fresh.Count, "Existing notifications are not announced");

        source.Entries = [FakeNotificationSource.Entry(1), FakeNotificationSource.Entry(2)];
        Until(() => !fresh.IsEmpty, "New notification");
        AssertEqual("2", string.Join(",", fresh));

        source.Fail = true;
        Until(() => service.State == NotificationServiceState.ReadFailed, "Failure noticed");
        AssertEqual(original, profile.Value, "Windows banners return when reading fails");
        source.Fail = false;
        Until(() => service.State == NotificationServiceState.Active, "Recovers");
        AssertEqual(DoNotDisturbService.SilentProfile, profile.Value);

        service.Dispose();
        AssertEqual(original, profile.Value, "Restored before exit");
    }
    finally
    {
        Directory.Delete(Path.GetDirectoryName(marker)!, recursive: true);
    }
});

Run("NotificationsViewModel: queue, hover hold, removal, discreet mode in games, sound switch", () =>
{
    var root = Path.Combine(Path.GetTempPath(), "DesktopIslandDnd_" + Guid.NewGuid().ToString("N"));
    var source = new FakeNotificationSource();
    var timers = new List<ManualTimer>();
    var sounds = 0;
    var playing = false;
    var service = new NotificationService(
        null,
        source,
        new DoNotDisturbService(new FakeQuietHours(), Path.Combine(root, "dnd.txt"), TimeSpan.Zero),
        TimeSpan.FromMilliseconds(5));
    using var vm = new NotificationsViewModel(
        service,
        () =>
        {
            var t = new ManualTimer();
            timers.Add(t);
            return t;
        },
        () => playing,
        () => sounds++);
    var update = typeof(NotificationsViewModel).GetMethod(
        "OnUpdated", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
    var e = Enumerable.Range(0, 5).Select(i => FakeNotificationSource.Entry((uint)i)).ToArray();
    void Push(NotificationEntry[] all, params NotificationEntry[] added) => update.Invoke(vm, [all, added]);

    Push([e[0]]);
    AssertTrue(!vm.IsPresenting && vm.Items.Count == 1 && sounds == 0, "Baseline is only listed");

    Push([e[0], e[1], e[2]], e[1], e[2]);
    AssertEqual(1, sounds, "One sound per batch");
    AssertEqual(e[1], vm.Current!.Entry);
    AssertEqual(e[2], vm.Items[0].Entry, "Newest first");
    AssertEqual(NotificationsViewModel.QueuedDuration, timers[0].LastInterval, "Shorter while others wait");

    vm.SetHovered(true);
    AssertTrue(!timers[0].IsRunning, "Hover holds the notification");
    vm.SetHovered(false);
    AssertEqual(NotificationsViewModel.AfterHoverDuration, timers[0].LastInterval);
    timers[0].Trigger();
    AssertEqual(e[2], vm.Current!.Entry, "Next in queue");

    vm.RemoveItemCommand.Execute(vm.Current);
    AssertTrue(!vm.IsPresenting && vm.Items.Count == 2, "Removing the presented item ends it");
    Push([e[0], e[1], e[2]]);
    AssertEqual(2, vm.Items.Count, "A stale read does not bring a removed item back");

    playing = true;
    vm.SoundEnabled = false;
    Push([e[0], e[1], e[3]], e[3]);
    AssertTrue(vm.IsPresenting && vm.IsDiscreet, "Discreet in games");
    AssertEqual(NotificationsViewModel.DiscreetDuration, timers[0].LastInterval);
    AssertEqual(1, sounds, "Sound switched off");
    Push([e[0], e[1]]);
    AssertTrue(!vm.IsPresenting, "Ends when handled elsewhere");

    vm.ClearCommand.Execute(null);
    AssertTrue(!vm.HasItems, "Cleared");
    AssertTrue(SpinWait.SpinUntil(() => source.Removed.Count == 3, TimeSpan.FromSeconds(5)), "Also removed from Windows");
    service.Dispose();
});

Run("GameDetector: games are discreet, videos and browsers are not", () =>
{
    bool Known(string path) => path.EndsWith("known.exe", StringComparison.OrdinalIgnoreCase);
    AssertTrue(GameDetector.IsGame(@"D:\SteamLibrary\steamapps\common\X\x.exe", false, Known), "Steam");
    AssertTrue(GameDetector.IsGame(@"C:\Any\known.exe", false, Known), "Known to Game Bar");
    AssertTrue(GameDetector.IsGame(@"C:\Any\other.exe", true, Known), "Exclusive fullscreen");
    AssertTrue(GameDetector.IsGame(null, false, Known), "Protected process");
    AssertTrue(!GameDetector.IsGame(@"C:\Any\other.exe", false, Known), "Normal app");
    AssertTrue(!GameDetector.IsGame(@"C:\Google\chrome.exe", true, _ => true), "Browser");
});

Run("PixelIconFactory: crops padding, separates symbol from tile, ignores empty icons", () =>
{
    // 32x32 with 8px padding: a 16x16 tile holding a 4x4 symbol in its middle.
    System.Windows.Media.Imaging.BitmapSource Icon(byte tile, byte symbol)
    {
        var px = new byte[32 * 32 * 4];
        for (var y = 8; y < 24; y++)
        {
            for (var x = 8; x < 24; x++)
            {
                var p = (y * 32 + x) * 4;
                px[p] = px[p + 1] = px[p + 2] = x is >= 14 and < 18 && y is >= 14 and < 18 ? symbol : tile;
                px[p + 3] = 255;
            }
        }

        return System.Windows.Media.Imaging.BitmapSource.Create(
            32, 32, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, px, 32 * 4);
    }

    foreach (var (tile, symbol) in new[] { ((byte)30, (byte)250), ((byte)250, (byte)30) })
    {
        var mask = PixelIconFactory.Create(Icon(tile, symbol))!;
        const int size = PixelIconFactory.GridSize * PixelIconFactory.BlockSize;
        var px = new byte[size * size * 4];
        AssertEqual(size, mask.PixelWidth);
        mask.CopyPixels(px, size * 4, 0);
        AssertTrue(px[3] is > 0 and < 100, "Tile is dim and reaches the edge");
        AssertEqual((byte)255, px[(size / 2 * size + size / 2) * 4 + 3], "Symbol glows");
    }

    var empty = System.Windows.Media.Imaging.BitmapSource.Create(
        8, 8, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, new byte[8 * 8 * 4], 8 * 4);
    AssertTrue(PixelIconFactory.Create(empty) is null, "Falls back to the letter");
});

Run("FullscreenDetector: maximized windows tuck the island only when enabled", () =>
{
    var mon1 = new MonitorInfo("M1", "M1", new PixelRect(0, 0, 1920, 1080), new PixelRect(0, 0, 1920, 1040), 96, 96, true);
    var mon2 = new MonitorInfo("M2", "M2", new PixelRect(1920, 0, 3840, 1080), new PixelRect(1920, 0, 3840, 1040), 96, 96, false);
    var maximized = new ForegroundWindowSnapshot(
        (nint)5, 42, "Chrome_WidgetWin_1", new PixelRect(0, 0, 1920, 1040), true, false, false, false,
        MonitorDeviceName: "M1", MonitorBoundsPx: mon1.BoundsPx, MonitorHandle: (nint)11, IsMaximized: true);
    var normal = maximized with { IsMaximized = false };

    AssertEqual((nint)0, FullscreenDetector.GetFullscreenMonitorHandle(maximized, 1), "Off by default for other callers");
    AssertEqual((nint)11, FullscreenDetector.GetFullscreenMonitorHandle(maximized, 1, includeMaximized: true));
    AssertEqual((nint)0, FullscreenDetector.GetFullscreenMonitorHandle(normal, 1, includeMaximized: true), "Large but not maximized");
    AssertEqual((nint)0, FullscreenDetector.GetFullscreenMonitorHandle(maximized, 42, includeMaximized: true), "Own windows never tuck");
    AssertTrue(FullscreenDetector.IsFullscreenOnMonitor(maximized, mon1, 1, includeMaximized: true), "Its own monitor");
    AssertTrue(!FullscreenDetector.IsFullscreenOnMonitor(maximized, mon2, 1, includeMaximized: true), "Other monitors stay");
});

Run("LocalCalendarService: add, order, persist, remove, validation, unreadable file kept", () =>
{
    var root = Path.Combine(Path.GetTempPath(), "DesktopIslandCal_" + Guid.NewGuid().ToString("N"));
    var file = Path.Combine(root, "calendar.json");
    try
    {
        var day = new DateOnly(2027, 1, 5);
        var calendar = new LocalCalendarService(file);
        calendar.Add("  Öğle  ", day, new TimeOnly(12, 0), new TimeOnly(13, 0));
        calendar.Add("Sabah", day, new TimeOnly(9, 0), new TimeOnly(9, 30));
        calendar.Add("Başka ay", day.AddMonths(2), new TimeOnly(9, 0), new TimeOnly(10, 0));

        var reloaded = new LocalCalendarService(file);
        var events = reloaded.GetEvents(day, day);
        AssertEqual("Sabah,Öğle", string.Join(",", events.Select(x => x.Title)));
        AssertEqual("09:00–09:30", events[0].TimeRangeText);
        AssertTrue(events[0].OccursOnDate(day), "Occurs on its day");

        AssertTrue(reloaded.Remove(events[0].Id), "Remove");
        AssertTrue(!reloaded.Remove(events[0].Id), "Already removed");
        AssertEqual(1, new LocalCalendarService(file).GetEvents(day, day).Count, "Removal persisted");

        var rejected = false;
        try
        {
            reloaded.Add("Ters", day, new TimeOnly(10, 0), new TimeOnly(9, 0));
        }
        catch (ArgumentException)
        {
            rejected = true;
        }

        AssertTrue(rejected, "End before start is rejected");

        File.WriteAllText(file, "{ broken");
        AssertEqual(0, new LocalCalendarService(file).GetEvents(day, day).Count);
        AssertEqual("{ broken", File.ReadAllText(file + ".bak"), "Unreadable file is kept");
    }
    finally
    {
        Directory.Delete(root, recursive: true);
    }
});

Run("CalendarViewModel: works without any account, switches to Google and back without losing events", () =>
{
    var root = Path.Combine(Path.GetTempPath(), "DesktopIslandCal_" + Guid.NewGuid().ToString("N"));
    try
    {
        using var google = new GoogleCalendarService(Path.Combine(root, "missing.json"), baseDataDirectory: root);
        var local = new LocalCalendarService(Path.Combine(root, "calendar.json"));
        using var vm = new CalendarViewModel(google, local, System.Windows.Threading.Dispatcher.CurrentDispatcher);
        AssertTrue(vm.IsConnected && !vm.UsesGoogle && !vm.IsNotConnected, "Usable immediately");
        AssertTrue(!google.HasStoredSession, "No session means local by default");

        vm.ToggleQuickAddCommand.Execute(null);
        vm.QuickAddTitle = "Deneme";
        vm.QuickAddStart = "09:00";
        vm.QuickAddEnd = "10:00";
        vm.SubmitQuickAddCommand.Execute(null);
        AssertTrue(!vm.IsQuickAddOpen, "Form closes after saving");
        AssertEqual("Deneme", vm.SelectedDayEvents.Single().Title);
        AssertTrue(vm.SelectedDayEvents[0].CanRemove, "Local events can be removed");
        AssertTrue(vm.DayCells.Single(x => x.IsSelected).HasEvents, "Day is marked");

        vm.NextMonthCommand.Execute(null);
        vm.PreviousMonthCommand.Execute(null);
        AssertTrue(vm.DayCells.Single(x => x.IsSelected).HasEvents, "Marker survives month changes");

        vm.SetUseGoogle(true);
        AssertTrue(vm.IsDisconnectedView && vm.SelectedDayEvents.Count == 0, "Google asks for sign-in");
        vm.SetUseGoogle(false);
        AssertEqual(1, vm.SelectedDayEvents.Count, "Local events are back");

        vm.RemoveEventCommand.Execute(vm.SelectedDayEvents[0].Id);
        AssertEqual(0, vm.SelectedDayEvents.Count, "Removed");
    }
    finally
    {
        Directory.Delete(root, recursive: true);
    }
});

Console.WriteLine($"Summary: {passed} passed, {failures.Count} failed.");
return failures.Count == 0 ? 0 : 1;

sealed record TestTokenPayload(string AccessToken, string RefreshToken);

sealed class InMemoryStartupRegistryStore : IStartupRegistryStore
{
    private readonly Dictionary<(string, string), string> _values = new();

    public string? LastSubKey { get; private set; }
    public string? LastValueName { get; private set; }

    public string? ReadValue(string subKeyPath, string valueName) =>
        _values.TryGetValue((subKeyPath, valueName), out var value) ? value : null;

    public void WriteValue(string subKeyPath, string valueName, string value)
    {
        LastSubKey = subKeyPath;
        LastValueName = valueName;
        _values[(subKeyPath, valueName)] = value;
    }

    public void DeleteValue(string subKeyPath, string valueName)
    {
        LastSubKey = subKeyPath;
        LastValueName = valueName;
        _values.Remove((subKeyPath, valueName));
    }
}

sealed class FakeQuietHours : IQuietHoursProfile
{
    public string Value { get; set; } = "Microsoft.QuietHoursProfile.Unrestricted";
    public int Writes { get; private set; }
    public bool IgnoreWrites { get; set; }

    public string Get() => Value;

    public void Set(string profile)
    {
        Writes++;
        if (!IgnoreWrites)
        {
            Value = profile;
        }
    }
}

sealed class FakeNotificationSource : INotificationSource
{
    public volatile bool AccessAllowed = true;
    public volatile bool Fail;
    public volatile NotificationEntry[] Entries = [];
    public System.Collections.Concurrent.ConcurrentQueue<uint> Removed { get; } = new();

    public static NotificationEntry Entry(uint id) =>
        new(id, DateTimeOffset.UnixEpoch.AddSeconds(id), "app", "App", $"Title {id}", "Body");

    public Task<bool> RequestAccessAsync() => Task.FromResult(AccessAllowed);

    public Task<IReadOnlyList<NotificationEntry>> ReadAsync() => Fail
        ? Task.FromException<IReadOnlyList<NotificationEntry>>(new InvalidOperationException("fail"))
        : Task.FromResult<IReadOnlyList<NotificationEntry>>(Entries);

    public void Remove(uint id) => Removed.Enqueue(id);
}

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
