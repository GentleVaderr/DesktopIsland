using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using DesktopIsland.Core;
using DesktopIsland.Core.Win32;
using DesktopIsland.Services;

namespace DesktopIsland.UI;

public partial class IslandWindow : Window
{
    public const double HostWidthDip = 440;
    public const double HostHeightDip = 120;

    private const double CompactWidth = 180;
    private const double CompactHeight = 32;
    private const double ExpandedWidth = 380;
    private const double ExpandedHeight = 84;
    private const double TuckedWidth = 120;
    private const double TuckedHeight = 5;

    private static readonly Thickness NormalMargin = new(0, 8, 0, 0);
    private static readonly Thickness TuckedMargin = new(0, 0, 0, 0);

    private static readonly CornerRadius CompactRadius = new(16);
    private static readonly CornerRadius ExpandedRadius = new(22);
    private static readonly CornerRadius TuckedRadius = new(0, 0, 4, 4);

    private readonly FocusController _focusController = new();
    private readonly HoverStateMachine _hoverStateMachine;

    private MonitorInfo _monitor;
    private nint _hwnd;
    private int _animationGeneration;

    public FocusController FocusController => _focusController;

    public IslandWindow(MonitorInfo monitor)
    {
        InitializeComponent();

        _monitor = monitor;
        UpdateMonitorBadge(monitor);

        _hoverStateMachine = new HoverStateMachine(() => new DispatcherDebounceTimer(Dispatcher));
        _hoverStateMachine.StateChanged += OnVisualStateChanged;

        _focusController.Attach(this);

        // Initial approximate DIP position prior to handle creation.
        var (leftDip, topDip) = monitor.GetTopCenterDip(HostWidthDip);
        Left = leftDip;
        Top = topDip;

        SourceInitialized += OnSourceInitialized;
        Closed += OnWindowClosed;
    }

    public void AnchorTo(MonitorInfo monitor)
    {
        _monitor = monitor;
        UpdateMonitorBadge(monitor);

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

        if (_hwnd != 0)
        {
            ApplyPhysicalPlacement(_monitor);
        }
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        ApplyPhysicalPlacement(_monitor);
        ApplyClickThrough(_hoverStateMachine.State == IslandVisualState.Tucked);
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
    }

    private void OnPillMouseLeave(object sender, MouseEventArgs e)
    {
        _hoverStateMachine.OnPointerLeave();
    }

    private void OnVisualStateChanged(IslandVisualState state)
    {
        var generation = ++_animationGeneration;
        var isTucked = state == IslandVisualState.Tucked;
        ApplyClickThrough(isTucked);

        switch (state)
        {
            case IslandVisualState.Compact:
                AnimatePill(
                    targetWidth: CompactWidth,
                    targetHeight: CompactHeight,
                    targetMargin: NormalMargin,
                    targetCornerRadius: CompactRadius,
                    targetOpacity: 1.0,
                    borderThickness: new Thickness(1),
                    durationMs: 240,
                    useSpring: false);
                CrossFadeContent(generation, compactVisible: true, expandedVisible: false, tuckVisible: false);
                break;

            case IslandVisualState.Expanded:
                AnimatePill(
                    targetWidth: ExpandedWidth,
                    targetHeight: ExpandedHeight,
                    targetMargin: NormalMargin,
                    targetCornerRadius: ExpandedRadius,
                    targetOpacity: 1.0,
                    borderThickness: new Thickness(1),
                    durationMs: 280,
                    useSpring: true);
                CrossFadeContent(generation, compactVisible: false, expandedVisible: true, tuckVisible: false);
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
            ? new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.16 }
            : new CubicEase { EasingMode = EasingMode.EaseOut };
        var smoothEase = new CubicEase { EasingMode = EasingMode.EaseOut };

        PillRoot.CornerRadius = targetCornerRadius;
        PillRoot.BorderThickness = borderThickness;

        PillRoot.BeginAnimation(WidthProperty, new DoubleAnimation(targetWidth, duration) { EasingFunction = sizeEase });
        PillRoot.BeginAnimation(HeightProperty, new DoubleAnimation(targetHeight, duration) { EasingFunction = sizeEase });
        PillRoot.BeginAnimation(MarginProperty, new ThicknessAnimation(targetMargin, duration) { EasingFunction = smoothEase });
        PillRoot.BeginAnimation(OpacityProperty, new DoubleAnimation(targetOpacity, duration) { EasingFunction = smoothEase });
    }

    private void CrossFadeContent(int generation, bool compactVisible, bool expandedVisible, bool tuckVisible)
    {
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

    private void UpdateMonitorBadge(MonitorInfo monitor)
    {
        MonitorBadgeText.Text = monitor.IsPrimary
            ? $"PRIMARY · {monitor.BoundsPx.Width}×{monitor.BoundsPx.Height}"
            : $"{monitor.BoundsPx.Width}×{monitor.BoundsPx.Height}";
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        SourceInitialized -= OnSourceInitialized;
        Closed -= OnWindowClosed;
        _hoverStateMachine.StateChanged -= OnVisualStateChanged;
        _hoverStateMachine.Dispose();
        _focusController.Dispose();
    }
}
