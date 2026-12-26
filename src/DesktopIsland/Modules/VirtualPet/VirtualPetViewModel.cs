using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DesktopIsland.Core;
using DesktopIsland.Services;
using DesktopIsland.UI.Controls;
using DesktopIsland.UI.Themes;

namespace DesktopIsland.Modules.VirtualPet;

public sealed class PetSpeciesOption : ObservableObject
{
    private bool _isSelected;

    public PetSpeciesOption(PetSpecies species, string displayName)
    {
        Species = species;
        DisplayName = displayName;
    }

    public PetSpecies Species { get; }
    public string DisplayName { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }
}

public sealed class PetParticleItem : ObservableObject
{
    private double _x;
    private double _y;
    private double _opacity = 1.0;

    public PetParticleItem(BitmapSource sprite, double x, double y, double vx, double vy, int maxTicks)
    {
        Sprite = sprite;
        _x = x;
        _y = y;
        Vx = vx;
        Vy = vy;
        MaxTicks = maxTicks;
    }

    public BitmapSource Sprite { get; }
    public double Vx { get; }
    public double Vy { get; }
    public int MaxTicks { get; }
    public int AgeTicks { get; set; }

    public double X
    {
        get => _x;
        set => SetProperty(ref _x, value);
    }

    public double Y
    {
        get => _y;
        set => SetProperty(ref _y, value);
    }

    public double Opacity
    {
        get => _opacity;
        set => SetProperty(ref _opacity, value);
    }
}

public sealed class VirtualPetViewModel : ObservableObject, IDisposable
{
    private const double StageMinX = 12.0;
    private const double StageMaxX = 116.0;
    private const double StageBaseY = 44.0;

    public const double CompactMinX = 10.0;
    public const double CompactMaxX = 146.0;
    private const double CompactCenterX = 78.0;
    private const double CompactWalkStep = 2.6;

    private static readonly TimeSpan StageTickInterval = TimeSpan.FromMilliseconds(160);
    private static readonly TimeSpan CompactTickInterval = TimeSpan.FromMilliseconds(150);

    private readonly VirtualPetService _petService;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _stageTimer;
    private readonly DispatcherTimer _compactTimer;
    private readonly Random _rng;

    private PetSnapshot _snapshot;
    private Color _lcdPixelColor;
    private Color _lcdMutedColor;
    private Color _compactPixelColor;
    private Color _compactMutedColor;
    private Brush _lcdBackground;
    private Brush _lcdGridBrush;
    private Brush _lcdPixelBrush;
    private Brush _lcdMutedBrush;
    private Brush _lcdBorder;

    private BitmapSource _currentSprite;
    private BitmapSource _compactSprite;
    private BitmapSource _poopSprite;
    private double _petX = 64.0;
    private double _petY = StageBaseY;
    private double _facingScaleX = 1.0;
    private double _compactPetX = CompactCenterX;
    private double _compactFacingScaleX = 1.0;
    private bool _isEditingName;
    private string _editableName = string.Empty;

    private bool _isStageActive;
    private bool _isCompactActive;
    private bool _isPatrolWalking;
    private double _patrolTargetX = 64.0;
    private int _patrolRestTicks = 12;
    private bool _isCompactWalking;
    private double _compactTargetX = CompactCenterX;
    private int _compactRestTicks = 14;
    private int _animTick;
    private int _compactAnimTick;
    private int _frameIndex;
    private int _compactFrameIndex;
    private int _petBounceTicks;
    private bool _disposed;

    public VirtualPetViewModel(VirtualPetService petService, Dispatcher dispatcher, Random? rng = null)
    {
        _petService = petService;
        _dispatcher = dispatcher;
        _rng = rng ?? new Random();
        _snapshot = petService.CurrentSnapshot;

        _lcdBackground = new SolidColorBrush(Color.FromRgb(24, 27, 41));
        _lcdGridBrush = new SolidColorBrush(Color.FromArgb(30, 203, 166, 247));
        _lcdPixelBrush = new SolidColorBrush(PixelSpriteRenderer.DefaultLavenderLcdPixel);
        _lcdMutedBrush = new SolidColorBrush(PixelSpriteRenderer.DefaultLavenderLcdMuted);
        _lcdBorder = new SolidColorBrush(Color.FromRgb(83, 91, 122));
        _lcdPixelColor = PixelSpriteRenderer.DefaultLavenderLcdPixel;
        _lcdMutedColor = PixelSpriteRenderer.DefaultLavenderLcdMuted;
        _compactPixelColor = PixelSpriteRenderer.DefaultLavenderLcdPixel;
        _compactMutedColor = PixelSpriteRenderer.DefaultLavenderLcdMuted;

        RefreshLcdPalette(notify: false);

        _currentSprite = PixelSpriteRenderer.GetFrame(_snapshot.Species, _snapshot.AnimationState, 0, _lcdPixelColor, _lcdMutedColor);
        _compactSprite = PixelSpriteRenderer.GetFrame(_snapshot.Species, GetEffectiveCompactAnimation(), 0, _compactPixelColor, _compactMutedColor);
        _poopSprite = PixelSpriteRenderer.GetParticleSprite(PetParticleKind.Poop, _lcdPixelColor, _lcdMutedColor);

        SpeciesOptions = new[]
        {
            new PetSpeciesOption(PetSpecies.Cat, "Kedi"),
            new PetSpeciesOption(PetSpecies.Dog, "Köpek"),
            new PetSpeciesOption(PetSpecies.Dino, "Dino"),
            new PetSpeciesOption(PetSpecies.Ghost, "Hayalet"),
            new PetSpeciesOption(PetSpecies.Fox, "Tilki"),
            new PetSpeciesOption(PetSpecies.Frog, "Kurbağa")
        };
        SyncSpeciesSelection(_snapshot.Species);

        Particles = new ObservableCollection<PetParticleItem>();

        FeedCommand = new RelayCommand(() => _petService.Feed());
        WashCommand = new RelayCommand(() => _petService.Wash());
        PlayCommand = new RelayCommand(OnPlayClicked);
        GuessLeftCommand = new RelayCommand(() => _petService.SubmitMiniGameGuess(guessRight: false));
        GuessRightCommand = new RelayCommand(() => _petService.SubmitMiniGameGuess(guessRight: true));
        CancelMiniGameCommand = new RelayCommand(() => _petService.CancelMiniGame());
        ToggleSleepCommand = new RelayCommand(() => _petService.ToggleSleep());
        ToggleLcdPaletteCommand = new RelayCommand(() => _petService.ToggleLcdPalette());
        PetCommand = new RelayCommand(OnPetClicked);
        SelectSpeciesCommand = new RelayCommand<PetSpecies>(s => _petService.ChangeSpecies(s));
        BeginEditNameCommand = new RelayCommand(BeginEditName);
        CommitRenameCommand = new RelayCommand(CommitRename);
        CancelEditNameCommand = new RelayCommand(CancelEditName);

        _stageTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
        {
            Interval = StageTickInterval
        };
        _stageTimer.Tick += OnStageTick;

        _compactTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
        {
            Interval = CompactTickInterval
        };
        _compactTimer.Tick += OnCompactTick;

        _petService.StateChanged += OnServiceStateChanged;
        _petService.ParticleBurstRequested += OnParticleBurstRequested;
        ThemeManager.ThemeChanged += OnThemeChanged;
    }

    public IReadOnlyList<PetSpeciesOption> SpeciesOptions { get; }
    public ObservableCollection<PetParticleItem> Particles { get; }

    public ICommand FeedCommand { get; }
    public ICommand WashCommand { get; }
    public ICommand PlayCommand { get; }
    public ICommand GuessLeftCommand { get; }
    public ICommand GuessRightCommand { get; }
    public ICommand CancelMiniGameCommand { get; }
    public ICommand ToggleSleepCommand { get; }
    public ICommand ToggleLcdPaletteCommand { get; }
    public ICommand PetCommand { get; }
    public ICommand SelectSpeciesCommand { get; }
    public ICommand BeginEditNameCommand { get; }
    public ICommand CommitRenameCommand { get; }
    public ICommand CancelEditNameCommand { get; }

    public string Name => _snapshot.Name;
    public string LevelText => $"Sv.{_snapshot.Level}";
    public string LevelBadgeText => $"[Sv.{_snapshot.Level}]";
    public string XpText => $"{_snapshot.Xp}/{_snapshot.XpToNextLevel} XP";

    public string HungerBlockBar => TuiFormatters.FormatBlockBar(_snapshot.Hunger, segments: 10);
    public string CleanlinessBlockBar => TuiFormatters.FormatBlockBar(_snapshot.Cleanliness, segments: 10);
    public string HappinessBlockBar => TuiFormatters.FormatBlockBar(_snapshot.Happiness, segments: 10);
    public string EnergyBlockBar => TuiFormatters.FormatBlockBar(_snapshot.Energy, segments: 10);

    public string HungerText => $"%{_snapshot.Hunger}";
    public string CleanlinessText => $"%{_snapshot.Cleanliness}";
    public string HappinessText => $"%{_snapshot.Happiness}";
    public string EnergyText => $"%{_snapshot.Energy}";

    public bool IsHungerLow => _snapshot.Hunger <= 25;
    public bool IsCleanlinessLow => _snapshot.Cleanliness <= 25;
    public bool IsHappinessLow => _snapshot.Happiness <= 25;
    public bool IsEnergyLow => _snapshot.Energy <= 25;

    // Classic Tamagotchi Top LCD Icon Bar active/alert states
    public bool IsFeedIconActive => IsHungerLow || _snapshot.AnimationState == PetAnimationState.Eat;
    public bool IsWashIconActive => _snapshot.IsDirty || _snapshot.AnimationState == PetAnimationState.Wash;
    public bool IsPlayIconActive => IsHappinessLow || _snapshot.IsMiniGameActive || _snapshot.AnimationState == PetAnimationState.Play;
    public bool IsSleepIconActive => IsEnergyLow || _snapshot.IsSleeping;
    public bool IsLoveIconActive => _snapshot.Happiness >= 80 || _snapshot.AnimationState == PetAnimationState.Dance;

    public bool IsSleeping => _snapshot.IsSleeping;
    public bool IsDirty => _snapshot.IsDirty;
    public bool IsMusicDancing => _snapshot.AnimationState == PetAnimationState.Dance;
    public bool IsMiniGameActive => _snapshot.IsMiniGameActive;
    public string SleepActionLabel => _snapshot.IsSleeping ? "[ UYANDIR ]" : "[ UYUT ]";
    public string SleepActionToolTip => _snapshot.IsSleeping
        ? "Evcil hayvanı uyandır"
        : "Enerji toplamak için uyut";
    public string LcdToggleLabel => _snapshot.UseClassicGreenLcd ? "LCD:Y" : "LCD:T";
    public string LcdToggleToolTip => _snapshot.UseClassicGreenLcd
        ? "Tema uyumlu LCD rengine geç"
        : "Klasik yeşil Tamagotchi LCD'ye geç";
    public string MoodMessage => _snapshot.MoodMessage;

    public Brush LcdBackground
    {
        get => _lcdBackground;
        private set => SetProperty(ref _lcdBackground, value);
    }

    public Brush LcdGridBrush
    {
        get => _lcdGridBrush;
        private set => SetProperty(ref _lcdGridBrush, value);
    }

    public Brush LcdPixelBrush
    {
        get => _lcdPixelBrush;
        private set => SetProperty(ref _lcdPixelBrush, value);
    }

    public Brush LcdMutedBrush
    {
        get => _lcdMutedBrush;
        private set => SetProperty(ref _lcdMutedBrush, value);
    }

    public Brush LcdBorder
    {
        get => _lcdBorder;
        private set => SetProperty(ref _lcdBorder, value);
    }

    public BitmapSource CurrentSprite
    {
        get => _currentSprite;
        private set => SetProperty(ref _currentSprite, value);
    }

    public BitmapSource CompactSprite
    {
        get => _compactSprite;
        private set => SetProperty(ref _compactSprite, value);
    }

    public BitmapSource PoopSprite
    {
        get => _poopSprite;
        private set => SetProperty(ref _poopSprite, value);
    }

    public double PetX
    {
        get => _petX;
        private set => SetProperty(ref _petX, value);
    }

    public double PetY
    {
        get => _petY;
        private set => SetProperty(ref _petY, value);
    }

    public double FacingScaleX
    {
        get => _facingScaleX;
        private set => SetProperty(ref _facingScaleX, value);
    }

    public double CompactPetX
    {
        get => _compactPetX;
        private set => SetProperty(ref _compactPetX, value);
    }

    public double CompactFacingScaleX
    {
        get => _compactFacingScaleX;
        private set => SetProperty(ref _compactFacingScaleX, value);
    }

    public bool IsCompactWalking => _isCompactWalking;
    public bool IsCompactTimerRunning => _compactTimer.IsEnabled;

    public bool IsEditingName
    {
        get => _isEditingName;
        private set => SetProperty(ref _isEditingName, value);
    }

    public string EditableName
    {
        get => _editableName;
        set => SetProperty(ref _editableName, value);
    }

    public void UpdateActivity(bool stageActive, bool compactActive, bool anyWindowVisibleAndUntucked)
    {
        if (_disposed)
        {
            return;
        }

        _isStageActive = stageActive;
        _isCompactActive = compactActive;
        _petService.SetTimersPaused(!anyWindowVisibleAndUntucked);

        SyncTimers();
    }

    public void FlushPendingState()
    {
        if (IsEditingName)
        {
            CancelEditName();
        }

        _petService.CancelMiniGame();
        _petService.FlushPendingSave();
    }

    public void CancelEditName()
    {
        IsEditingName = false;
        EditableName = _snapshot.Name;
    }

    private void BeginEditName()
    {
        EditableName = _snapshot.Name;
        IsEditingName = true;
    }

    private void CommitRename()
    {
        if (!IsEditingName)
        {
            return;
        }

        var proposed = EditableName;
        IsEditingName = false;
        _petService.Rename(proposed);
    }

    private void OnPlayClicked()
    {
        if (_snapshot.IsMiniGameActive)
        {
            _petService.CancelMiniGame();
            return;
        }

        _petService.StartMiniGame();
    }

    private void OnPetClicked()
    {
        _petBounceTicks = 4;
        _petService.Pet();
    }

    private void OnThemeChanged(string _)
    {
        if (_disposed)
        {
            return;
        }

        if (!_dispatcher.CheckAccess())
        {
            _dispatcher.BeginInvoke(() =>
            {
                RefreshLcdPalette(notify: true);
                RefreshSprites();
            });
            return;
        }

        RefreshLcdPalette(notify: true);
        RefreshSprites();
    }

    private void OnServiceStateChanged(PetSnapshot next)
    {
        if (_disposed)
        {
            return;
        }

        if (!_dispatcher.CheckAccess())
        {
            _dispatcher.BeginInvoke(() => ApplySnapshot(next));
            return;
        }

        ApplySnapshot(next);
    }

    private void ApplySnapshot(PetSnapshot next)
    {
        if (_disposed)
        {
            return;
        }

        var speciesChanged = _snapshot.Species != next.Species;
        var animChanged = _snapshot.AnimationState != next.AnimationState;
        var lcdModeChanged = _snapshot.UseClassicGreenLcd != next.UseClassicGreenLcd;
        _snapshot = next;

        if (speciesChanged)
        {
            SyncSpeciesSelection(next.Species);
        }

        if (next.LastMiniGameLookRight.HasValue && next.AnimationState == PetAnimationState.Play)
        {
            FacingScaleX = next.LastMiniGameLookRight.Value ? 1.0 : -1.0;
        }

        if (lcdModeChanged)
        {
            RefreshLcdPalette(notify: true);
        }

        if (animChanged || speciesChanged || lcdModeChanged)
        {
            _frameIndex = 0;
            _compactFrameIndex = 0;
            if (next.AnimationState != PetAnimationState.Idle)
            {
                _isPatrolWalking = false;
            }

            if (next.IsSleeping)
            {
                _isCompactWalking = false;
            }

            RefreshSprites();
        }

        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(LevelText));
        OnPropertyChanged(nameof(LevelBadgeText));
        OnPropertyChanged(nameof(XpText));
        OnPropertyChanged(nameof(HungerBlockBar));
        OnPropertyChanged(nameof(CleanlinessBlockBar));
        OnPropertyChanged(nameof(HappinessBlockBar));
        OnPropertyChanged(nameof(EnergyBlockBar));
        OnPropertyChanged(nameof(HungerText));
        OnPropertyChanged(nameof(CleanlinessText));
        OnPropertyChanged(nameof(HappinessText));
        OnPropertyChanged(nameof(EnergyText));
        OnPropertyChanged(nameof(IsHungerLow));
        OnPropertyChanged(nameof(IsCleanlinessLow));
        OnPropertyChanged(nameof(IsHappinessLow));
        OnPropertyChanged(nameof(IsEnergyLow));
        OnPropertyChanged(nameof(IsFeedIconActive));
        OnPropertyChanged(nameof(IsWashIconActive));
        OnPropertyChanged(nameof(IsPlayIconActive));
        OnPropertyChanged(nameof(IsSleepIconActive));
        OnPropertyChanged(nameof(IsLoveIconActive));
        OnPropertyChanged(nameof(IsSleeping));
        OnPropertyChanged(nameof(IsDirty));
        OnPropertyChanged(nameof(IsMusicDancing));
        OnPropertyChanged(nameof(IsMiniGameActive));
        OnPropertyChanged(nameof(SleepActionLabel));
        OnPropertyChanged(nameof(SleepActionToolTip));
        OnPropertyChanged(nameof(LcdToggleLabel));
        OnPropertyChanged(nameof(LcdToggleToolTip));
        OnPropertyChanged(nameof(MoodMessage));
    }

    private void RefreshLcdPalette(bool notify)
    {
        Brush bg;
        Brush grid;
        Brush pixel;
        Brush muted;
        Brush border;

        var app = Application.Current;
        var themePixelBrush = TryThemeBrush(app, "LcdPixelBrush", PixelSpriteRenderer.DefaultLavenderLcdPixel);
        var themeMutedBrush = TryThemeBrush(app, "LcdPixelMutedBrush", PixelSpriteRenderer.DefaultLavenderLcdMuted);
        _compactPixelColor = themePixelBrush is SolidColorBrush tsp ? tsp.Color : PixelSpriteRenderer.DefaultLavenderLcdPixel;
        _compactMutedColor = themeMutedBrush is SolidColorBrush tsm ? tsm.Color : PixelSpriteRenderer.DefaultLavenderLcdMuted;

        if (_snapshot.UseClassicGreenLcd)
        {
            _lcdPixelColor = PixelSpriteRenderer.ClassicGreenLcdPixel;
            _lcdMutedColor = PixelSpriteRenderer.ClassicGreenLcdMuted;
            bg = CreateFrozenBrush(PixelSpriteRenderer.ClassicGreenLcdBg);
            grid = CreateFrozenBrush(PixelSpriteRenderer.ClassicGreenLcdGrid);
            pixel = CreateFrozenBrush(_lcdPixelColor);
            muted = CreateFrozenBrush(_lcdMutedColor);
            border = CreateFrozenBrush(PixelSpriteRenderer.ClassicGreenLcdBorder);
        }
        else
        {
            bg = TryThemeBrush(app, "LcdBackgroundBrush", Color.FromRgb(24, 27, 41));
            grid = TryThemeBrush(app, "LcdGridBrush", Color.FromArgb(30, 203, 166, 247));
            pixel = themePixelBrush;
            muted = themeMutedBrush;
            border = TryThemeBrush(app, "LcdBorderBrush", Color.FromRgb(83, 91, 122));

            _lcdPixelColor = _compactPixelColor;
            _lcdMutedColor = _compactMutedColor;
        }

        if (notify)
        {
            LcdBackground = bg;
            LcdGridBrush = grid;
            LcdPixelBrush = pixel;
            LcdMutedBrush = muted;
            LcdBorder = border;
        }
        else
        {
            _lcdBackground = bg;
            _lcdGridBrush = grid;
            _lcdPixelBrush = pixel;
            _lcdMutedBrush = muted;
            _lcdBorder = border;
        }
    }

    private void RefreshSprites()
    {
        CurrentSprite = PixelSpriteRenderer.GetFrame(
            _snapshot.Species,
            GetEffectiveStageAnimation(),
            _frameIndex,
            _lcdPixelColor,
            _lcdMutedColor);
        CompactSprite = PixelSpriteRenderer.GetFrame(
            _snapshot.Species,
            GetEffectiveCompactAnimation(),
            _compactFrameIndex,
            _compactPixelColor,
            _compactMutedColor);
        PoopSprite = PixelSpriteRenderer.GetParticleSprite(PetParticleKind.Poop, _lcdPixelColor, _lcdMutedColor);
    }

    private static Brush TryThemeBrush(Application? app, string key, Color fallback)
    {
        if (app?.TryFindResource(key) is SolidColorBrush brush)
        {
            return brush;
        }

        return CreateFrozenBrush(fallback);
    }

    private static SolidColorBrush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private void OnParticleBurstRequested(PetParticleKind kind, int count)
    {
        if (_disposed || !_isStageActive)
        {
            return;
        }

        if (!_dispatcher.CheckAccess())
        {
            _dispatcher.BeginInvoke(() => SpawnParticles(kind, count));
            return;
        }

        SpawnParticles(kind, count);
    }

    private void SpawnParticles(PetParticleKind kind, int count)
    {
        var sprite = PixelSpriteRenderer.GetParticleSprite(kind, _lcdPixelColor, _lcdMutedColor);
        var centerX = _petX + 20.0;
        var baseY = _petY + 4.0;

        for (var i = 0; i < count; i++)
        {
            if (Particles.Count >= 16)
            {
                Particles.RemoveAt(0);
            }

            var ox = (_rng.NextDouble() - 0.5) * 40.0;
            var oy = (_rng.NextDouble() - 0.5) * 14.0;
            var vx = (_rng.NextDouble() - 0.5) * 2.0;
            var vy = -(1.4 + (_rng.NextDouble() * 1.3));
            var lifetime = _rng.Next(9, 14);
            Particles.Add(new PetParticleItem(sprite, centerX + ox, baseY + oy, vx, vy, lifetime));
        }
    }

    private void SyncTimers()
    {
        if (_isStageActive)
        {
            _compactTimer.Stop();
            if (!_stageTimer.IsEnabled)
            {
                _stageTimer.Start();
            }

            return;
        }

        _stageTimer.Stop();
        if (Particles.Count > 0)
        {
            Particles.Clear();
        }

        if (_isCompactActive)
        {
            if (!_compactTimer.IsEnabled)
            {
                _compactTimer.Start();
            }
        }
        else
        {
            _compactTimer.Stop();
        }
    }

    private PetAnimationState GetEffectiveStageAnimation()
    {
        if (_snapshot.AnimationState == PetAnimationState.Idle && _isPatrolWalking)
        {
            return PetAnimationState.Walk;
        }

        return _snapshot.AnimationState;
    }

    private PetAnimationState GetEffectiveCompactAnimation()
    {
        if (_snapshot.IsSleeping)
        {
            return PetAnimationState.Sleep;
        }

        if (_isCompactWalking)
        {
            return PetAnimationState.Walk;
        }

        return _snapshot.AnimationState;
    }

    private void OnStageTick(object? sender, EventArgs e)
    {
        if (_disposed || !_isStageActive)
        {
            _stageTimer.Stop();
            return;
        }

        _animTick++;
        UpdatePatrol();

        var effectiveAnim = GetEffectiveStageAnimation();
        var stepDivider = effectiveAnim switch
        {
            PetAnimationState.Dance => 1,
            PetAnimationState.Play => 1,
            PetAnimationState.Walk => 2,
            PetAnimationState.Eat => 2,
            PetAnimationState.Wash => 2,
            PetAnimationState.Dirty => 3,
            PetAnimationState.Sleep => 5,
            _ => 4
        };

        if (_animTick % stepDivider == 0)
        {
            _frameIndex++;
            CurrentSprite = PixelSpriteRenderer.GetFrame(_snapshot.Species, effectiveAnim, _frameIndex, _lcdPixelColor, _lcdMutedColor);
            CompactSprite = PixelSpriteRenderer.GetFrame(_snapshot.Species, GetEffectiveCompactAnimation(), _frameIndex, _compactPixelColor, _compactMutedColor);
        }

        if (_petBounceTicks > 0)
        {
            PetY = StageBaseY - (_petBounceTicks % 2 == 0 ? 8.0 : 3.0);
            _petBounceTicks--;
        }
        else if (effectiveAnim == PetAnimationState.Play)
        {
            PetY = StageBaseY - ((_animTick % 4) switch { 1 => 9.0, 2 => 12.0, 3 => 5.0, _ => 0.0 });
        }
        else if (effectiveAnim == PetAnimationState.Dance)
        {
            PetY = StageBaseY - ((_animTick % 2 == 0) ? 4.0 : 0.0);
        }
        else
        {
            PetY = StageBaseY;
        }

        if (effectiveAnim == PetAnimationState.Dance && _animTick % 7 == 0)
        {
            SpawnParticles(PetParticleKind.MusicNote, 1);
        }
        else if (effectiveAnim == PetAnimationState.Sleep && _animTick % 11 == 0)
        {
            SpawnParticles(PetParticleKind.SleepZzz, 1);
        }

        UpdateParticles();
    }

    private void OnCompactTick(object? sender, EventArgs e)
    {
        if (_disposed || !_isCompactActive || _isStageActive)
        {
            _compactTimer.Stop();
            return;
        }

        StepCompactTick();
    }

    public void StepCompactTick()
    {
        _compactAnimTick++;

        if (_snapshot.IsSleeping)
        {
            _isCompactWalking = false;
        }
        else
        {
            UpdateCompactRoam();
        }

        var effectiveAnim = GetEffectiveCompactAnimation();
        var stepDivider = effectiveAnim switch
        {
            PetAnimationState.Walk => 2,
            PetAnimationState.Dance => 1,
            PetAnimationState.Play => 1,
            PetAnimationState.Sleep => 4,
            _ => 4
        };

        if (_compactAnimTick % stepDivider == 0)
        {
            _compactFrameIndex++;
            CompactSprite = PixelSpriteRenderer.GetFrame(
                _snapshot.Species,
                effectiveAnim,
                _compactFrameIndex,
                _compactPixelColor,
                _compactMutedColor);
        }
    }

    private void UpdateCompactRoam()
    {
        if (_snapshot.AnimationState is not (PetAnimationState.Idle or PetAnimationState.Dirty))
        {
            _isCompactWalking = false;
            return;
        }

        if (_isCompactWalking)
        {
            var delta = _compactTargetX - _compactPetX;
            if (Math.Abs(delta) <= CompactWalkStep)
            {
                CompactPetX = _compactTargetX;
                _isCompactWalking = false;
                // 10..27 ticks @ 150ms = 1.5s..4.05s brief idle pause
                _compactRestTicks = _rng.Next(10, 28);
            }
            else
            {
                var dir = Math.Sign(delta);
                CompactFacingScaleX = dir >= 0 ? 1.0 : -1.0;
                CompactPetX = Math.Clamp(_compactPetX + (dir * CompactWalkStep), CompactMinX, CompactMaxX);
            }
        }
        else
        {
            _compactRestTicks--;
            if (_compactRestTicks <= 0)
            {
                var candidate = CompactMinX + (_rng.NextDouble() * (CompactMaxX - CompactMinX));
                if (Math.Abs(candidate - _compactPetX) >= 16.0)
                {
                    _compactTargetX = candidate;
                    _isCompactWalking = true;
                }
                else
                {
                    _compactRestTicks = 10;
                }
            }
        }
    }

    private void UpdatePatrol()
    {
        if (_snapshot.AnimationState != PetAnimationState.Idle || _snapshot.IsMiniGameActive)
        {
            _isPatrolWalking = false;
            return;
        }

        if (_isPatrolWalking)
        {
            var delta = _patrolTargetX - _petX;
            const double step = 3.0;
            if (Math.Abs(delta) <= step)
            {
                PetX = _patrolTargetX;
                _isPatrolWalking = false;
                _patrolRestTicks = _rng.Next(12, 22);
            }
            else
            {
                var dir = Math.Sign(delta);
                FacingScaleX = dir >= 0 ? 1.0 : -1.0;
                PetX = Math.Clamp(_petX + (dir * step), StageMinX, StageMaxX);
            }
        }
        else
        {
            _patrolRestTicks--;
            if (_patrolRestTicks <= 0)
            {
                _patrolTargetX = StageMinX + (_rng.NextDouble() * (StageMaxX - StageMinX));
                if (Math.Abs(_patrolTargetX - _petX) > 14.0)
                {
                    _isPatrolWalking = true;
                }
                else
                {
                    _patrolRestTicks = 10;
                }
            }
        }
    }

    private void UpdateParticles()
    {
        for (var i = Particles.Count - 1; i >= 0; i--)
        {
            var p = Particles[i];
            p.AgeTicks++;
            if (p.AgeTicks >= p.MaxTicks)
            {
                Particles.RemoveAt(i);
                continue;
            }

            p.X += p.Vx;
            p.Y += p.Vy;
            p.Opacity = Math.Max(0.0, 1.0 - ((double)p.AgeTicks / p.MaxTicks));
        }
    }

    private void SyncSpeciesSelection(PetSpecies species)
    {
        foreach (var option in SpeciesOptions)
        {
            option.IsSelected = option.Species == species;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _stageTimer.Stop();
        _compactTimer.Stop();
        _stageTimer.Tick -= OnStageTick;
        _compactTimer.Tick -= OnCompactTick;
        _petService.StateChanged -= OnServiceStateChanged;
        _petService.ParticleBurstRequested -= OnParticleBurstRequested;
        ThemeManager.ThemeChanged -= OnThemeChanged;
    }
}
