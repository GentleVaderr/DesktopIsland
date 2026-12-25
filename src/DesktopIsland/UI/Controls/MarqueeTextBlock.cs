using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace DesktopIsland.UI.Controls;

public readonly record struct MarqueeMetrics(
    bool ShouldScroll,
    double ScrollDistance,
    TimeSpan StartPause,
    TimeSpan ScrollDuration,
    TimeSpan EndPause,
    TimeSpan ReturnDuration);

/// <summary>
/// Auto-scrolling single-line text control backed by a Canvas so WPF measures and renders
/// the full unconstrained text before applying TranslateTransform and outer ClipToBounds.
/// </summary>
public sealed class MarqueeTextBlock : Grid
{
    private const double OverflowTolerancePx = 1.0;
    private static readonly TimeSpan DefaultReturnDuration = TimeSpan.FromMilliseconds(550);

    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text),
        typeof(string),
        typeof(MarqueeTextBlock),
        new PropertyMetadata(string.Empty, OnVisualPropertyChanged));

    public static readonly DependencyProperty ForegroundProperty = DependencyProperty.Register(
        nameof(Foreground),
        typeof(Brush),
        typeof(MarqueeTextBlock),
        new PropertyMetadata(Brushes.White, OnTextStyleChanged));

    public static readonly DependencyProperty FontFamilyProperty = DependencyProperty.Register(
        nameof(FontFamily),
        typeof(FontFamily),
        typeof(MarqueeTextBlock),
        new PropertyMetadata(new FontFamily("Segoe UI Variable Text, Segoe UI"), OnTextStyleChanged));

    public static readonly DependencyProperty FontSizeProperty = DependencyProperty.Register(
        nameof(FontSize),
        typeof(double),
        typeof(MarqueeTextBlock),
        new PropertyMetadata(12.0, OnTextStyleChanged));

    public static readonly DependencyProperty FontWeightProperty = DependencyProperty.Register(
        nameof(FontWeight),
        typeof(FontWeight),
        typeof(MarqueeTextBlock),
        new PropertyMetadata(FontWeights.Normal, OnTextStyleChanged));

    public static readonly DependencyProperty IsActiveProperty = DependencyProperty.Register(
        nameof(IsActive),
        typeof(bool),
        typeof(MarqueeTextBlock),
        new PropertyMetadata(true, OnVisualPropertyChanged));

    public static readonly DependencyProperty AllowScrollProperty = DependencyProperty.Register(
        nameof(AllowScroll),
        typeof(bool),
        typeof(MarqueeTextBlock),
        new PropertyMetadata(true, OnVisualPropertyChanged));

    public static readonly DependencyProperty CenterWhenStaticProperty = DependencyProperty.Register(
        nameof(CenterWhenStatic),
        typeof(bool),
        typeof(MarqueeTextBlock),
        new PropertyMetadata(false, OnVisualPropertyChanged));

    public static readonly DependencyProperty ScrollSpeedProperty = DependencyProperty.Register(
        nameof(ScrollSpeed),
        typeof(double),
        typeof(MarqueeTextBlock),
        new PropertyMetadata(28.0, OnVisualPropertyChanged));

    public static readonly DependencyProperty StartPauseSecondsProperty = DependencyProperty.Register(
        nameof(StartPauseSeconds),
        typeof(double),
        typeof(MarqueeTextBlock),
        new PropertyMetadata(1.5, OnVisualPropertyChanged));

    public static readonly DependencyProperty EndPauseSecondsProperty = DependencyProperty.Register(
        nameof(EndPauseSeconds),
        typeof(double),
        typeof(MarqueeTextBlock),
        new PropertyMetadata(1.5, OnVisualPropertyChanged));

    private readonly Canvas _canvas;
    private readonly TextBlock _textBlock;
    private readonly TranslateTransform _translateTransform;

    private string _activeAnimatedText = string.Empty;
    private double _activeAnimatedViewportWidth = -1;
    private bool _isAnimating;

    public MarqueeTextBlock()
    {
        ClipToBounds = true;
        Focusable = false;
        VerticalAlignment = VerticalAlignment.Center;
        SnapsToDevicePixels = true;

        _translateTransform = new TranslateTransform();
        _textBlock = new TextBlock
        {
            TextWrapping = TextWrapping.NoWrap,
            TextTrimming = TextTrimming.None,
            RenderTransform = _translateTransform
        };
        Canvas.SetLeft(_textBlock, 0);
        Canvas.SetTop(_textBlock, 0);

        // Canvas measures its child with infinite width and never clips it prior to RenderTransform.
        _canvas = new Canvas
        {
            ClipToBounds = false,
            VerticalAlignment = VerticalAlignment.Center,
            Height = 16
        };
        _canvas.Children.Add(_textBlock);
        Children.Add(_canvas);

        Loaded += (_, _) => UpdateMarquee(forceRestart: true);
        Unloaded += (_, _) => StopMarquee();
        SizeChanged += (_, _) => UpdateMarquee(forceRestart: false);
        IsVisibleChanged += (_, _) => UpdateMarquee(forceRestart: true);
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public Brush Foreground
    {
        get => (Brush)GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public FontFamily FontFamily
    {
        get => (FontFamily)GetValue(FontFamilyProperty);
        set => SetValue(FontFamilyProperty, value);
    }

    public double FontSize
    {
        get => (double)GetValue(FontSizeProperty);
        set => SetValue(FontSizeProperty, value);
    }

    public FontWeight FontWeight
    {
        get => (FontWeight)GetValue(FontWeightProperty);
        set => SetValue(FontWeightProperty, value);
    }

    public bool IsActive
    {
        get => (bool)GetValue(IsActiveProperty);
        set => SetValue(IsActiveProperty, value);
    }

    public bool AllowScroll
    {
        get => (bool)GetValue(AllowScrollProperty);
        set => SetValue(AllowScrollProperty, value);
    }

    public bool CenterWhenStatic
    {
        get => (bool)GetValue(CenterWhenStaticProperty);
        set => SetValue(CenterWhenStaticProperty, value);
    }

    public double ScrollSpeed
    {
        get => (double)GetValue(ScrollSpeedProperty);
        set => SetValue(ScrollSpeedProperty, value);
    }

    public double StartPauseSeconds
    {
        get => (double)GetValue(StartPauseSecondsProperty);
        set => SetValue(StartPauseSecondsProperty, value);
    }

    public double EndPauseSeconds
    {
        get => (double)GetValue(EndPauseSecondsProperty);
        set => SetValue(EndPauseSecondsProperty, value);
    }

    public static double ComputeStaticLeft(double textWidth, double viewportWidth, bool centerWhenStatic = false)
    {
        if (!centerWhenStatic || viewportWidth <= 0 || textWidth >= viewportWidth)
        {
            return 0.0;
        }

        return Math.Max(0.0, (viewportWidth - textWidth) / 2.0);
    }

    public static MarqueeMetrics ComputeMetrics(
        double textWidth,
        double viewportWidth,
        double scrollSpeed,
        double startPauseSeconds,
        double endPauseSeconds)
    {
        if (viewportWidth <= 0 || textWidth <= viewportWidth + OverflowTolerancePx)
        {
            return new MarqueeMetrics(false, 0, TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero);
        }

        var overflow = textWidth - viewportWidth;
        var safeSpeed = Math.Max(8.0, scrollSpeed);
        var safeStartPause = Math.Max(0.0, startPauseSeconds);
        var safeEndPause = Math.Max(0.0, endPauseSeconds);
        var scrollSeconds = Math.Max(0.8, overflow / safeSpeed);

        return new MarqueeMetrics(
            ShouldScroll: true,
            ScrollDistance: overflow,
            StartPause: TimeSpan.FromSeconds(safeStartPause),
            ScrollDuration: TimeSpan.FromSeconds(scrollSeconds),
            EndPause: TimeSpan.FromSeconds(safeEndPause),
            ReturnDuration: DefaultReturnDuration);
    }

    private static void OnVisualPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is MarqueeTextBlock marquee)
        {
            marquee.SyncTextContent();
            marquee.UpdateMarquee(forceRestart: true);
        }
    }

    private static void OnTextStyleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is MarqueeTextBlock marquee)
        {
            marquee.ApplyTextStyles();
            marquee.UpdateMarquee(forceRestart: true);
        }
    }

    private void SyncTextContent()
    {
        _textBlock.Text = Text ?? string.Empty;
    }

    private void ApplyTextStyles()
    {
        _textBlock.Foreground = Foreground;
        _textBlock.FontFamily = FontFamily;
        _textBlock.FontSize = FontSize;
        _textBlock.FontWeight = FontWeight;
    }

    private void UpdateMarquee(bool forceRestart)
    {
        SyncTextContent();
        ApplyTextStyles();

        _textBlock.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var textWidth = _textBlock.DesiredSize.Width;
        var textHeight = _textBlock.DesiredSize.Height;
        if (textHeight > 0)
        {
            _canvas.Height = Math.Ceiling(textHeight);
        }

        var viewportWidth = ActualWidth;
        var staticLeft = ComputeStaticLeft(textWidth, viewportWidth, CenterWhenStatic);

        if (!IsLoaded || !IsVisible || !IsActive || !AllowScroll || viewportWidth <= 0)
        {
            StopMarquee(staticLeft);
            return;
        }

        var metrics = ComputeMetrics(textWidth, viewportWidth, ScrollSpeed, StartPauseSeconds, EndPauseSeconds);
        if (!metrics.ShouldScroll)
        {
            StopMarquee(staticLeft);
            return;
        }

        var currentText = Text ?? string.Empty;
        if (!forceRestart
            && _isAnimating
            && string.Equals(_activeAnimatedText, currentText, StringComparison.Ordinal)
            && Math.Abs(_activeAnimatedViewportWidth - viewportWidth) < 1.0)
        {
            return;
        }

        StartMarquee(metrics, currentText, viewportWidth);
    }

    private void StartMarquee(MarqueeMetrics metrics, string text, double viewportWidth)
    {
        StopAnimationClock();
        Canvas.SetLeft(_textBlock, 0.0);

        var endX = -metrics.ScrollDistance;
        var tStart = metrics.StartPause;
        var tEndScroll = tStart + metrics.ScrollDuration;
        var tEndPause = tEndScroll + metrics.EndPause;
        var tReturn = tEndPause + metrics.ReturnDuration;

        var frames = new DoubleAnimationUsingKeyFrames
        {
            RepeatBehavior = RepeatBehavior.Forever
        };
        frames.KeyFrames.Add(new DiscreteDoubleKeyFrame(0.0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        frames.KeyFrames.Add(new LinearDoubleKeyFrame(0.0, KeyTime.FromTimeSpan(tStart)));
        frames.KeyFrames.Add(new LinearDoubleKeyFrame(endX, KeyTime.FromTimeSpan(tEndScroll)));
        frames.KeyFrames.Add(new LinearDoubleKeyFrame(endX, KeyTime.FromTimeSpan(tEndPause)));
        frames.KeyFrames.Add(new EasingDoubleKeyFrame(
            0.0,
            KeyTime.FromTimeSpan(tReturn),
            new CubicEase { EasingMode = EasingMode.EaseInOut }));

        _activeAnimatedText = text;
        _activeAnimatedViewportWidth = viewportWidth;
        _isAnimating = true;

        _translateTransform.BeginAnimation(TranslateTransform.XProperty, frames, HandoffBehavior.SnapshotAndReplace);
    }

    private void StopMarquee(double staticLeft = 0.0)
    {
        StopAnimationClock();

        Canvas.SetLeft(_textBlock, staticLeft);
        _translateTransform.X = 0;
        _activeAnimatedText = string.Empty;
        _activeAnimatedViewportWidth = -1;
        _isAnimating = false;
    }

    private void StopAnimationClock()
    {
        _translateTransform.BeginAnimation(TranslateTransform.XProperty, null);
    }
}
