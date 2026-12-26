using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using DesktopIsland.Core;
using DesktopIsland.Core.Win32;
using DesktopIsland.Modules.VirtualPet;
using DesktopIsland.Services;

namespace DesktopIsland.UI;

public partial class IslandWindow : Window
{
    public const double HostWidthDip = 500;
    public const double HostHeightDip = 356;

    private const double CompactIdleWidth = 180;
    private const double CompactIdleHeight = 32;
    private const double CompactPomodoroWidth = 112;
    private const double CompactPomodoroHeight = 32;
    public const double CompactMediaMinWidth = 170;
    public const double CompactMediaMaxWidth = 280;
    public const double CompactMediaPomodoroBadgeWidth = 54;
    private const double CompactMediaAlbumArtWidth = 22;
    private const double CompactMediaVisualizerWidth = 24;
    // Border (2) + outer grid margin (6+10) + title margin (8+8) + 2px glyph rounding buffer.
    private const double CompactMediaHorizontalPadding = 36;
    public const double CompactMediaChromeWidth =
        CompactMediaAlbumArtWidth + CompactMediaVisualizerWidth + CompactMediaHorizontalPadding;
    public const double CompactMediaMaxTextSlotWidth = CompactMediaMaxWidth - CompactMediaChromeWidth;
    private const double CompactMediaHeight = 34;
    private const double CompactHudWidth = 236;
    private const double CompactHudHeight = 36;
    private const double ExpandedWidth = 464;
    private const double ExpandedHeight = 286;
    private const double NotificationBannerHeight = 36;
    private const double NotificationWidth = 420;
    private const double NotificationHeight = 100;
    private const double DiscreetNotificationWidth = 220;
    private const double DiscreetNotificationHeight = 36;
    private const double TuckedWidth = 120;
    private const double TuckedHeight = 5;
    private const double TuckHotzoneHeightDip = 8;

    private static readonly TimeSpan TuckPollInterval = TimeSpan.FromMilliseconds(60);

    private static readonly TimeSpan PostDragPollInterval = TimeSpan.FromMilliseconds(150);

    private static readonly Thickness NormalMargin = new(0, 8, 0, 0);
    private static readonly Thickness TuckedMargin = new(0, 0, 0, 0);

    private static readonly CornerRadius CompactRadius = new(2);
    private static readonly CornerRadius ExpandedRadius = new(2);
    private static readonly CornerRadius TuckedRadius = new(0, 0, 2, 2);

    private readonly FocusController _focusController = new();
    private readonly HoverStateMachine _hoverStateMachine;
    private readonly DispatcherTimer _tuckPollTimer;
    private readonly DispatcherTimer _postDragTimer;
    private readonly IslandShellViewModel _shellViewModel;

    private MonitorInfo _monitor;
    private nint _hwnd;
    private int _animationGeneration;
    private bool _isHoldingNotification;
    private IslandVisualState _previousState = IslandVisualState.Compact;

    public FocusController FocusController => _focusController;
    public nint Handle => _hwnd;
    public IslandVisualState VisualState => _hoverStateMachine.State;

    public event Action<nint>? HandleInitialized;
    public event Action<nint>? HandleClosing;
    public event Action<IslandVisualState>? VisualStateChanged;

    public IslandWindow(MonitorInfo monitor, IslandShellViewModel shellViewModel)
    {
        InitializeComponent();
        UpdateCompactPetSize(monitor.ScaleY);

        _monitor = monitor;
        _shellViewModel = shellViewModel;
        DataContext = _shellViewModel;

        _hoverStateMachine = new HoverStateMachine(() => new DispatcherDebounceTimer(Dispatcher));
        _hoverStateMachine.StateChanged += OnVisualStateChanged;
        _shellViewModel.CompactModeChanged += OnCompactModeChanged;
        _shellViewModel.CompactMediaTitleChanged += OnCompactMediaTitleChanged;
        _shellViewModel.MediaTrackChanged += OnMediaTrackChanged;
        _shellViewModel.PomodoroCompactBadgeChanged += OnPomodoroCompactBadgeChanged;
        _shellViewModel.PomodoroCompleted += OnPomodoroCompleted;
        _shellViewModel.ActiveTabChanged += OnActiveTabChanged;
        _shellViewModel.Notifications.PresentationChanged += OnNotificationPresentationChanged;

        _tuckPollTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = TuckPollInterval
        };
        _tuckPollTimer.Tick += OnTuckPollTick;

        _postDragTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = PostDragPollInterval
        };
        _postDragTimer.Tick += OnPostDragTick;

        _focusController.TextInputActiveChanged += OnTextInputActiveChanged;
        _focusController.CollapseRequested += OnFocusCollapseRequested;
        _focusController.Attach(this);

        // Initial approximate DIP position prior to handle creation.
        var (leftDip, topDip) = monitor.GetTopCenterDip(HostWidthDip);
        Left = leftDip;
        Top = topDip;

        var (initialW, initialH) = GetCompactTargetSize(_shellViewModel.CompactMode);
        PillRoot.Width = initialW;
        PillRoot.Height = initialH;
        SyncCompactMarqueeEligibility();

        SourceInitialized += OnSourceInitialized;
        Closed += OnWindowClosed;
    }

    public void AnchorTo(MonitorInfo monitor)
    {
        _monitor = monitor;

        if (_hwnd != 0)
        {
            ApplyPhysicalPlacement(monitor);
        }
        else
        {
            var (leftDip, topDip) = monitor.GetTopCenterDip(HostWidthDip);
            Left = leftDip;
            Top = topDip;
        }
    }

    public void SetFullscreenTucked(bool isFullscreen)
    {
        _hoverStateMachine.SetFullscreen(isFullscreen);
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        UpdateCompactPetSize(newDpi.DpiScaleY);

        if (_hwnd != 0)
        {
            ApplyPhysicalPlacement(_monitor);
        }

        OnCompactMediaTitleChanged(_shellViewModel.Media.Title);
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        UpdateCompactPetSize(VisualTreeHelper.GetDpi(this).DpiScaleY);
        ApplyPhysicalPlacement(_monitor);
        ApplyClickThrough(_hoverStateMachine.State == IslandVisualState.Tucked);
        HandleInitialized?.Invoke(_hwnd);
    }

    /// <summary>Whole-pixel scale at which the 14 rows of a compact pet pose fit inside the idle pill.</summary>
    public static double ComputeCompactPetSize(double dpiScale)
    {
        const double innerHeight = CompactIdleHeight - 2;
        const int poseRows = 14;
        var pixelScale = Math.Max(1, (int)Math.Floor(innerHeight * dpiScale / poseRows));
        return PixelSpriteRenderer.SpriteSize * pixelScale / dpiScale;
    }

    private void UpdateCompactPetSize(double dpiScale)
    {
        var size = ComputeCompactPetSize(dpiScale);
        Resources["CompactPetSize"] = size;
        // CompactPetX addresses a 22-wide slot; keep the larger sprite centered on it.
        Resources["CompactPetMargin"] = new Thickness((22 - size) / 2, 0, 0, 0);
    }

    private void ApplyPhysicalPlacement(MonitorInfo monitor)
    {
        if (_hwnd == 0)
        {
            return;
        }

        var (leftPx, topPx, widthPx, heightPx) = monitor.GetTopCenterPlacementPx(HostWidthDip, HostHeightDip);
        NativeMethods.SetWindowPos(
            _hwnd,
            NativeMethods.HWND_TOPMOST,
            leftPx,
            topPx,
            widthPx,
            heightPx,
            NativeMethods.SWP_NOACTIVATE);
    }

    private void OnPillMouseEnter(object sender, MouseEventArgs e)
    {
        _hoverStateMachine.OnPointerEnter();
        SetNotificationHovered(_hoverStateMachine.State == IslandVisualState.Notification);
    }

    private void OnPillMouseLeave(object sender, MouseEventArgs e)
    {
        SetNotificationHovered(false);
        _hoverStateMachine.OnPointerLeave();
    }

    private double CurrentExpandedHeight =>
        ExpandedHeight + (_shellViewModel.Notifications.IsPresenting ? NotificationBannerHeight : 0);

    // Only the window that set the hold may clear it; the other monitors share the same view model.
    private void SetNotificationHovered(bool hovered)
    {
        if (_isHoldingNotification != hovered)
        {
            _isHoldingNotification = hovered;
            _shellViewModel.Notifications.SetHovered(hovered);
        }
    }

    private void OnNotificationPresentationChanged()
    {
        if (!_shellViewModel.Notifications.IsPresenting)
        {
            _hoverStateMachine.EndNotification();
        }
        else if (_hoverStateMachine.State == IslandVisualState.Notification)
        {
            // The next queued notification may need the other layout.
            ApplyNotificationLayout();
        }
        else
        {
            _hoverStateMachine.ShowNotification();
        }

        if (_hoverStateMachine.State == IslandVisualState.Expanded)
        {
            AnimateToExpanded(useSpring: false);
        }
    }

    private void ApplyNotificationLayout()
    {
        var discreet = _shellViewModel.Notifications.IsDiscreet;
        ApplyClickThrough(discreet);
        SetNotificationHovered(!discreet && PillHitArea.IsMouseOver);
        AnimatePill(
            targetWidth: discreet ? DiscreetNotificationWidth : NotificationWidth,
            targetHeight: discreet ? DiscreetNotificationHeight : NotificationHeight,
            targetMargin: NormalMargin,
            targetCornerRadius: CompactRadius,
            targetOpacity: 1.0,
            borderThickness: new Thickness(1),
            durationMs: 260,
            useSpring: !discreet);
    }

    private void AnimateToExpanded(bool useSpring)
    {
        AnimatePill(
            targetWidth: ExpandedWidth,
            targetHeight: CurrentExpandedHeight,
            targetMargin: NormalMargin,
            targetCornerRadius: ExpandedRadius,
            targetOpacity: 1.0,
            borderThickness: new Thickness(1),
            durationMs: 280,
            useSpring: useSpring);
    }

    // Preview (tunneling) events run before the TextBoxes, which would otherwise refuse file drops.
    private void OnPillPreviewDragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            return;
        }

        e.Handled = true;
        e.Effects = DragDropEffects.None;

        var shelf = _shellViewModel.Clipboard.Shelf;
        if (shelf.IsDraggingOut)
        {
            // Our own item passing by keeps an open island open but never re-opens a collapsed one.
            if (_hoverStateMachine.State == IslandVisualState.Expanded)
            {
                _hoverStateMachine.OnDragOver();
            }

            return;
        }

        e.Effects = ResolveShelfDropEffect(e.AllowedEffects);
        if (e.Effects == DragDropEffects.None)
        {
            return;
        }

        _postDragTimer.Stop();
        _shellViewModel.OpenShelf();
        shelf.IsDropTarget = true;
        _hoverStateMachine.OnDragOver();
    }

    // Also raised when moving between child elements; the DragOver that follows cancels the hover-out grace.
    private void OnPillPreviewDragLeave(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            return;
        }

        e.Handled = true;
        _shellViewModel.Clipboard.Shelf.IsDropTarget = false;
        _hoverStateMachine.OnPointerLeave();
    }

    private void OnPillPreviewDrop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            return;
        }

        e.Handled = true;
        var shelf = _shellViewModel.Clipboard.Shelf;
        shelf.IsDropTarget = false;
        e.Effects = shelf.IsDraggingOut ? DragDropEffects.None : ResolveShelfDropEffect(e.AllowedEffects);

        if (e.Effects != DragDropEffects.None)
        {
            try
            {
                if (e.Data.GetData(DataFormats.FileDrop) is string[] paths)
                {
                    shelf.AddFiles(paths);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[IslandWindow] Reading dropped files failed: {ex.Message}");
                e.Effects = DragDropEffects.None;
            }
        }

        TrackPointerAfterDrag();
    }

    /// <summary>Never reports Move: the drag source could delete the original after the drop.</summary>
    public static DragDropEffects ResolveShelfDropEffect(DragDropEffects allowed)
    {
        if (allowed.HasFlag(DragDropEffects.Copy))
        {
            return DragDropEffects.Copy;
        }

        return allowed.HasFlag(DragDropEffects.Link) ? DragDropEffects.Link : DragDropEffects.None;
    }

    /// <summary>
    /// WPF misses MouseEnter/MouseLeave around an OLE drag, so follow the cursor until it leaves the expanded island.
    /// </summary>
    public void TrackPointerAfterDrag()
    {
        if (_hwnd != 0 && _hoverStateMachine.State == IslandVisualState.Expanded)
        {
            _postDragTimer.Start();
        }
    }

    private void OnPostDragTick(object? sender, EventArgs e)
    {
        if (_hoverStateMachine.State != IslandVisualState.Expanded)
        {
            _postDragTimer.Stop();
            return;
        }

        if (NativeMethods.GetCursorPos(out var pt)
            && !_monitor.GetTopCenterHotzonePx(ExpandedWidth, NormalMargin.Top + CurrentExpandedHeight).Contains(pt.X, pt.Y))
        {
            _postDragTimer.Stop();
            Mouse.Synchronize();
            _hoverStateMachine.OnPointerLeave();
        }
    }

    private void OnCompactModeChanged(CompactPresentationMode mode)
    {
        SyncCompactMarqueeEligibility();

        // Only morph pill dimensions in Compact state; never interrupt Expanded or fullscreen Tucked.
        if (_hoverStateMachine.State != IslandVisualState.Compact)
        {
            return;
        }

        var (targetW, targetH) = GetCompactTargetSize(mode);
        AnimatePill(
            targetWidth: targetW,
            targetHeight: targetH,
            targetMargin: NormalMargin,
            targetCornerRadius: CompactRadius,
            targetOpacity: 1.0,
            borderThickness: new Thickness(1),
            durationMs: 210,
            useSpring: mode == CompactPresentationMode.TransientHud);
    }

    private void OnCompactMediaTitleChanged(string _)
    {
        SyncCompactMarqueeEligibility();

        var state = _hoverStateMachine.State;
        if (state != IslandVisualState.Compact && state != IslandVisualState.PassivePeek)
        {
            return;
        }

        if (state == IslandVisualState.Compact && _shellViewModel.CompactMode != CompactPresentationMode.Media)
        {
            return;
        }

        var (targetW, targetH) = GetCompactTargetSize(CompactPresentationMode.Media);
        AnimatePill(
            targetWidth: targetW,
            targetHeight: targetH,
            targetMargin: NormalMargin,
            targetCornerRadius: CompactRadius,
            targetOpacity: 1.0,
            borderThickness: new Thickness(1),
            durationMs: 220,
            useSpring: false);
    }

    private void OnMediaTrackChanged(MediaSnapshot _)
    {
        SyncCompactMarqueeEligibility();
        _hoverStateMachine.TriggerFullscreenTrackPeek();
    }

    private void OnPomodoroCompactBadgeChanged(bool _)
    {
        if (_hoverStateMachine.State == IslandVisualState.Compact
            && _shellViewModel.CompactMode == CompactPresentationMode.Media)
        {
            var (targetW, targetH) = GetCompactTargetSize(CompactPresentationMode.Media);
            AnimatePill(
                targetWidth: targetW,
                targetHeight: targetH,
                targetMargin: NormalMargin,
                targetCornerRadius: CompactRadius,
                targetOpacity: 1.0,
                borderThickness: new Thickness(1),
                durationMs: 200,
                useSpring: false);
        }
    }

    private void OnPomodoroCompleted(PomodoroPhase _)
    {
        var pulse = new DoubleAnimationUsingKeyFrames
        {
            Duration = new Duration(TimeSpan.FromMilliseconds(960))
        };
        pulse.KeyFrames.Add(new EasingDoubleKeyFrame(0.0, KeyTime.FromPercent(0.0)));
        pulse.KeyFrames.Add(new EasingDoubleKeyFrame(0.9, KeyTime.FromPercent(0.22)));
        pulse.KeyFrames.Add(new EasingDoubleKeyFrame(0.15, KeyTime.FromPercent(0.48)));
        pulse.KeyFrames.Add(new EasingDoubleKeyFrame(0.85, KeyTime.FromPercent(0.72)));
        pulse.KeyFrames.Add(new EasingDoubleKeyFrame(0.0, KeyTime.FromPercent(1.0)));
        CompletionPulseBorder.BeginAnimation(OpacityProperty, pulse);
    }

    private void OnTextInputActiveChanged(bool isActive)
    {
        _hoverStateMachine.SetCollapseLocked(isActive);
    }

    private void OnFocusCollapseRequested()
    {
        _shellViewModel.FlushPendingState();
        _hoverStateMachine.ForceCollapse();
    }

    private void OnActiveTabChanged(DesktopIsland.Modules.IslandModuleId _)
    {
        _focusController.EndTextInput(requestCollapse: false);
        _shellViewModel.FlushPendingState();
    }

    public static double ComputeCompactMediaWidth(double measuredTextWidth, bool includePomodoroBadge = false)
    {
        var badgeExtra = includePomodoroBadge ? CompactMediaPomodoroBadgeWidth : 0.0;
        var naturalWidth = CompactMediaChromeWidth + badgeExtra + Math.Max(0.0, measuredTextWidth);
        return Math.Clamp(naturalWidth, CompactMediaMinWidth + badgeExtra, CompactMediaMaxWidth + badgeExtra);
    }

    public static bool ShouldEnableCompactMarquee(double measuredTextWidth)
    {
        return measuredTextWidth > CompactMediaMaxTextSlotWidth + 1.0;
    }

    private double MeasureCompactTitleWidth(string? title)
    {
        if (string.IsNullOrEmpty(title))
        {
            return 0.0;
        }

        var pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if (pixelsPerDip <= 0)
        {
            pixelsPerDip = 1.0;
        }

        var typeface = new Typeface(
            CompactTitleMarquee.FontFamily,
            FontStyles.Normal,
            CompactTitleMarquee.FontWeight,
            FontStretches.Normal);

        var formatted = new FormattedText(
            title,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            typeface,
            CompactTitleMarquee.FontSize,
            Brushes.White,
            numberSubstitution: null,
            TextFormattingMode.Display,
            pixelsPerDip);

        return Math.Ceiling(formatted.WidthIncludingTrailingWhitespace);
    }

    private void SyncCompactMarqueeEligibility()
    {
        var measuredWidth = MeasureCompactTitleWidth(_shellViewModel.Media.Title);
        CompactTitleMarquee.AllowScroll = ShouldEnableCompactMarquee(measuredWidth);
    }

    private (double Width, double Height) GetCompactTargetSize(CompactPresentationMode mode) => mode switch
    {
        CompactPresentationMode.Media => (
            ComputeCompactMediaWidth(
                MeasureCompactTitleWidth(_shellViewModel.Media.Title),
                _shellViewModel.Pomodoro.IsRunning),
            CompactMediaHeight),
        CompactPresentationMode.Pomodoro => (CompactPomodoroWidth, CompactPomodoroHeight),
        CompactPresentationMode.TransientHud => (CompactHudWidth, CompactHudHeight),
        _ => (CompactIdleWidth, CompactIdleHeight)
    };

    private void OnVisualStateChanged(IslandVisualState state)
    {
        var previous = _previousState;
        _previousState = state;

        if (previous == IslandVisualState.Expanded && state != IslandVisualState.Expanded)
        {
            _focusController.EndTextInput(requestCollapse: false);
            _shellViewModel.FlushPendingState();
        }

        var generation = ++_animationGeneration;
        var isPassivePeek = state == IslandVisualState.PassivePeek;
        var isClickThrough = state is IslandVisualState.Tucked or IslandVisualState.PassivePeek;

        _shellViewModel.SetPassiveMediaPeek(isPassivePeek);

        // Poll GetCursorPos only while tucked or passively peeking so idle CPU stays < 1%.
        if (isClickThrough)
        {
            _tuckPollTimer.Start();
        }
        else
        {
            _tuckPollTimer.Stop();
        }

        ApplyClickThrough(isClickThrough);
        if (previous == IslandVisualState.Notification)
        {
            SetNotificationHovered(false);
        }

        CompactTitleMarquee.IsActive = state is IslandVisualState.Compact or IslandVisualState.PassivePeek;
        ExpandedMediaView.IsExpandedActive = state == IslandVisualState.Expanded;
        PeekTopBridge.Visibility = state == IslandVisualState.Expanded
            ? Visibility.Visible
            : Visibility.Collapsed;

        switch (state)
        {
            case IslandVisualState.Compact:
                var (compactW, compactH) = GetCompactTargetSize(_shellViewModel.CompactMode);
                AnimatePill(
                    targetWidth: compactW,
                    targetHeight: compactH,
                    targetMargin: NormalMargin,
                    targetCornerRadius: CompactRadius,
                    targetOpacity: 1.0,
                    borderThickness: new Thickness(1),
                    durationMs: 240,
                    useSpring: false);
                CrossFadeContent(generation, compactVisible: true, expandedVisible: false, tuckVisible: false);
                break;

            case IslandVisualState.PassivePeek:
                SyncCompactMarqueeEligibility();
                var (peekW, peekH) = GetCompactTargetSize(CompactPresentationMode.Media);
                AnimatePill(
                    targetWidth: peekW,
                    targetHeight: peekH,
                    targetMargin: NormalMargin,
                    targetCornerRadius: CompactRadius,
                    targetOpacity: 1.0,
                    borderThickness: new Thickness(1),
                    durationMs: 240,
                    useSpring: false);
                CrossFadeContent(generation, compactVisible: true, expandedVisible: false, tuckVisible: false);
                break;

            case IslandVisualState.Expanded:
                AnimateToExpanded(useSpring: true);
                CrossFadeContent(generation, compactVisible: false, expandedVisible: true, tuckVisible: false);

                if (previous is IslandVisualState.Tucked or IslandVisualState.PassivePeek)
                {
                    // Re-sync WPF hit-testing under a stationary cursor so MouseLeave fires reliably even on fast flicks.
                    PillHitArea.UpdateLayout();
                    Mouse.Synchronize();

                    if (NativeMethods.GetCursorPos(out var pt)
                        && !_monitor.GetTopCenterHotzonePx(ExpandedWidth, NormalMargin.Top + CurrentExpandedHeight).Contains(pt.X, pt.Y))
                    {
                        _hoverStateMachine.OnPointerLeave();
                    }
                }

                break;

            case IslandVisualState.Notification:
                ApplyNotificationLayout();
                CrossFadeContent(generation, compactVisible: false, expandedVisible: false, tuckVisible: false, notificationVisible: true);
                break;

            case IslandVisualState.Tucked:
                AnimatePill(
                    targetWidth: TuckedWidth,
                    targetHeight: TuckedHeight,
                    targetMargin: TuckedMargin,
                    targetCornerRadius: TuckedRadius,
                    targetOpacity: 0.28,
                    borderThickness: new Thickness(0),
                    durationMs: 220,
                    useSpring: false);
                CrossFadeContent(generation, compactVisible: false, expandedVisible: false, tuckVisible: true);
                break;
        }

        VisualStateChanged?.Invoke(state);
    }

    private void OnTuckPollTick(object? sender, EventArgs e)
    {
        if (_hoverStateMachine.State is not (IslandVisualState.Tucked or IslandVisualState.PassivePeek))
        {
            _tuckPollTimer.Stop();
            return;
        }

        var inHotzone = NativeMethods.GetCursorPos(out var pt)
            && _monitor.GetTopCenterHotzonePx(TuckedWidth, TuckHotzoneHeightDip).Contains(pt.X, pt.Y);
        _hoverStateMachine.UpdateTuckHotzone(inHotzone);
    }

    private void AnimatePill(
        double targetWidth,
        double targetHeight,
        Thickness targetMargin,
        CornerRadius targetCornerRadius,
        double targetOpacity,
        Thickness borderThickness,
        int durationMs,
        bool useSpring)
    {
        var duration = new Duration(TimeSpan.FromMilliseconds(durationMs));
        IEasingFunction sizeEase = useSpring
            ? new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.14 }
            : new CubicEase { EasingMode = EasingMode.EaseOut };
        var smoothEase = new CubicEase { EasingMode = EasingMode.EaseOut };

        PillRoot.CornerRadius = targetCornerRadius;
        CompletionPulseBorder.CornerRadius = targetCornerRadius;
        PillRoot.BorderThickness = borderThickness;

        PillRoot.BeginAnimation(WidthProperty, new DoubleAnimation(targetWidth, duration) { EasingFunction = sizeEase });
        PillRoot.BeginAnimation(HeightProperty, new DoubleAnimation(targetHeight, duration) { EasingFunction = sizeEase });
        PillRoot.BeginAnimation(MarginProperty, new ThicknessAnimation(targetMargin, duration) { EasingFunction = smoothEase });
        PillRoot.BeginAnimation(OpacityProperty, new DoubleAnimation(targetOpacity, duration) { EasingFunction = smoothEase });
    }

    private void CrossFadeContent(int generation, bool compactVisible, bool expandedVisible, bool tuckVisible, bool notificationVisible = false)
    {
        AnimateContentLayer(NotificationContent, notificationVisible, generation);
        AnimateContentLayer(CompactContent, compactVisible, generation);
        AnimateContentLayer(ExpandedContent, expandedVisible, generation);
        AnimateContentLayer(TuckStrip, tuckVisible, generation);
    }

    private void AnimateContentLayer(UIElement element, bool visible, int generation)
    {
        var duration = new Duration(TimeSpan.FromMilliseconds(150));
        if (visible)
        {
            element.Visibility = Visibility.Visible;
            element.BeginAnimation(OpacityProperty, new DoubleAnimation(1.0, duration));
        }
        else
        {
            var fadeOut = new DoubleAnimation(0.0, duration);
            fadeOut.Completed += (_, _) =>
            {
                if (generation == _animationGeneration)
                {
                    element.Visibility = Visibility.Collapsed;
                }
            };
            element.BeginAnimation(OpacityProperty, fadeOut);
        }
    }

    private void ApplyClickThrough(bool clickThrough)
    {
        if (_hwnd == 0)
        {
            return;
        }

        NativeMethods.SetExStyleFlag(_hwnd, NativeMethods.WS_EX_TRANSPARENT, clickThrough);
        NativeMethods.SetTopMostNoActivate(_hwnd);
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        if (_hwnd != 0)
        {
            HandleClosing?.Invoke(_hwnd);
        }

        SourceInitialized -= OnSourceInitialized;
        Closed -= OnWindowClosed;
        _tuckPollTimer.Stop();
        _tuckPollTimer.Tick -= OnTuckPollTick;
        _postDragTimer.Stop();
        _postDragTimer.Tick -= OnPostDragTick;
        _shellViewModel.CompactModeChanged -= OnCompactModeChanged;
        _shellViewModel.CompactMediaTitleChanged -= OnCompactMediaTitleChanged;
        _shellViewModel.MediaTrackChanged -= OnMediaTrackChanged;
        _shellViewModel.PomodoroCompactBadgeChanged -= OnPomodoroCompactBadgeChanged;
        _shellViewModel.PomodoroCompleted -= OnPomodoroCompleted;
        _shellViewModel.ActiveTabChanged -= OnActiveTabChanged;
        _shellViewModel.Notifications.PresentationChanged -= OnNotificationPresentationChanged;
        SetNotificationHovered(false);
        _focusController.TextInputActiveChanged -= OnTextInputActiveChanged;
        _focusController.CollapseRequested -= OnFocusCollapseRequested;
        _hoverStateMachine.StateChanged -= OnVisualStateChanged;
        _hoverStateMachine.Dispose();
        _focusController.Dispose();
    }
}
