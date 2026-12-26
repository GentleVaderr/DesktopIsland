using System.IO;
using System.Text.Json;
using System.Windows.Threading;

namespace DesktopIsland.Services;

public enum PetSpecies
{
    Cat,
    Dog,
    Dino,
    Ghost,
    Fox,
    Frog
}

public enum PetAnimationState
{
    Idle,
    Walk,
    Eat,
    Wash,
    Play,
    Dance,
    Sleep,
    Dirty,

    /// <summary>Played by the view model when the pet is clicked; the service never reports it.</summary>
    Love
}

public enum PetParticleKind
{
    Heart,
    Bubble,
    FoodCrumb,
    MusicNote,
    SleepZzz,
    Poop
}

public sealed record PetState(
    PetSpecies Species = PetSpecies.Cat,
    string Name = "Pamuk",
    double Hunger = 85.0,
    double Cleanliness = 85.0,
    double Happiness = 85.0,
    double Energy = 85.0,
    int Xp = 0,
    int Level = 1,
    bool IsSleeping = false,
    bool UseClassicGreenLcd = false,
    DateTimeOffset LastUpdatedUtc = default)
{
    public const string DefaultName = "Pamuk";
    public const int MaxNameLength = 18;

    public PetState Normalized(DateTimeOffset nowUtc)
    {
        var species = Enum.IsDefined(Species) ? Species : PetSpecies.Cat;
        var cleanName = SanitizeName(Name);
        var level = Math.Max(1, Level);
        var xp = Math.Max(0, Xp);
        var timestamp = LastUpdatedUtc == default ? nowUtc : LastUpdatedUtc;

        return this with
        {
            Species = species,
            Name = cleanName,
            Hunger = Math.Clamp(Hunger, 0.0, 100.0),
            Cleanliness = Math.Clamp(Cleanliness, 0.0, 100.0),
            Happiness = Math.Clamp(Happiness, 0.0, 100.0),
            Energy = Math.Clamp(Energy, 0.0, 100.0),
            Xp = xp,
            Level = level,
            LastUpdatedUtc = timestamp
        };
    }

    public static string SanitizeName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return DefaultName;
        }

        var trimmed = raw.Trim();
        return trimmed.Length > MaxNameLength
            ? trimmed[..MaxNameLength]
            : trimmed;
    }
}

public sealed record PetSnapshot(
    PetSpecies Species,
    string Name,
    int Hunger,
    int Cleanliness,
    int Happiness,
    int Energy,
    int Xp,
    int XpToNextLevel,
    int Level,
    bool IsSleeping,
    bool IsDirty,
    bool IsMusicPlaying,
    bool IsMiniGameActive,
    bool? LastMiniGameLookRight,
    bool UseClassicGreenLcd,
    PetAnimationState AnimationState,
    string MoodMessage);

public sealed class VirtualPetService : IDisposable
{
    public const double DirtyThreshold = 25.0;

    private const double AwakeHungerDecayPerHour = 4.5;
    private const double AwakeCleanlinessDecayPerHour = 3.0;
    private const double AwakeHappinessDecayPerHour = 3.5;
    private const double AwakeEnergyDecayPerHour = 4.0;

    private const double SleepHungerDecayPerHour = 1.5;
    private const double SleepCleanlinessDecayPerHour = 1.0;
    private const double SleepHappinessDecayPerHour = 1.0;
    private const double SleepEnergyRecoveryPerHour = 18.0;

    private const double MinPlayEnergy = 8.0;

    private static readonly TimeSpan EatDuration = TimeSpan.FromMilliseconds(2600);
    private static readonly TimeSpan WashDuration = TimeSpan.FromMilliseconds(2600);
    private static readonly TimeSpan PlayDuration = TimeSpan.FromMilliseconds(2600);
    private static readonly TimeSpan PetXpCooldown = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan LiveDecayInterval = TimeSpan.FromSeconds(60);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly object _sync = new();
    private readonly string _stateFilePath;
    private readonly MediaService? _mediaService;
    private readonly Func<DateTimeOffset> _clock;
    private readonly Func<bool> _miniGameDirectionPicker;
    private readonly DispatcherTimer? _decayTimer;
    private readonly DispatcherTimer? _actionEndTimer;

    private PetState _state;
    private PetAnimationState? _transientAction;
    private DateTimeOffset _transientActionEndsUtc;
    private string? _transientMessage;
    private DateTimeOffset _transientMessageEndsUtc;
    private DateTimeOffset _lastPetXpUtc = DateTimeOffset.MinValue;
    private bool _isMusicPlaying;
    private bool _isMiniGameActive;
    private bool? _lastMiniGameLookRight;
    private bool _isDirtySave;
    private bool _isPaused;
    private bool _disposed;

    public VirtualPetService(
        MediaService? mediaService = null,
        Dispatcher? dispatcher = null,
        string? stateFilePath = null,
        Func<DateTimeOffset>? clock = null,
        Func<bool>? miniGameDirectionPicker = null)
    {
        _mediaService = mediaService;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _miniGameDirectionPicker = miniGameDirectionPicker ?? (() => Random.Shared.Next(2) == 1);
        _stateFilePath = stateFilePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "DesktopIsland",
            "pet_state.json");

        var now = _clock();
        _state = LoadAndApplyOfflineDecay(now);

        if (_mediaService is not null)
        {
            _isMusicPlaying = _mediaService.Current.IsPlaying;
            _mediaService.StateChanged += OnMediaStateChanged;
        }

        if (dispatcher is not null)
        {
            _decayTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher)
            {
                Interval = LiveDecayInterval
            };
            _decayTimer.Tick += OnDecayTimerTick;
            _decayTimer.Start();

            _actionEndTimer = new DispatcherTimer(DispatcherPriority.Normal, dispatcher);
            _actionEndTimer.Tick += OnActionEndTimerTick;
        }
    }

    public PetSnapshot CurrentSnapshot
    {
        get
        {
            lock (_sync)
            {
                return BuildSnapshotLocked(_clock());
            }
        }
    }

    public event Action<PetSnapshot>? StateChanged;
    public event Action<PetParticleKind, int>? ParticleBurstRequested;

    public static int XpRequiredForLevel(int level) => 40 + (Math.Max(1, level) - 1) * 25;

    public static string GetSpeciesDisplayName(PetSpecies species) => species switch
    {
        PetSpecies.Cat => "Kedi",
        PetSpecies.Dog => "Köpek",
        PetSpecies.Dino => "Dino",
        PetSpecies.Ghost => "Hayalet",
        PetSpecies.Fox => "Tilki",
        PetSpecies.Frog => "Kurbağa",
        _ => "Kedi"
    };

    public static PetState ApplyElapsedTime(PetState state, TimeSpan elapsed, DateTimeOffset nowUtc)
    {
        var normalized = state.Normalized(nowUtc);
        if (elapsed <= TimeSpan.Zero)
        {
            return normalized with { LastUpdatedUtc = nowUtc };
        }

        var hours = elapsed.TotalHours;
        if (normalized.IsSleeping)
        {
            return (normalized with
            {
                Hunger = normalized.Hunger - (hours * SleepHungerDecayPerHour),
                Cleanliness = normalized.Cleanliness - (hours * SleepCleanlinessDecayPerHour),
                Happiness = normalized.Happiness - (hours * SleepHappinessDecayPerHour),
                Energy = normalized.Energy + (hours * SleepEnergyRecoveryPerHour),
                LastUpdatedUtc = nowUtc
            }).Normalized(nowUtc);
        }

        return (normalized with
        {
            Hunger = normalized.Hunger - (hours * AwakeHungerDecayPerHour),
            Cleanliness = normalized.Cleanliness - (hours * AwakeCleanlinessDecayPerHour),
            Happiness = normalized.Happiness - (hours * AwakeHappinessDecayPerHour),
            Energy = normalized.Energy - (hours * AwakeEnergyDecayPerHour),
            LastUpdatedUtc = nowUtc
        }).Normalized(nowUtc);
    }

    public void SetTimersPaused(bool paused)
    {
        if (_disposed || _isPaused == paused)
        {
            return;
        }

        _isPaused = paused;
        if (paused)
        {
            _decayTimer?.Stop();
            _actionEndTimer?.Stop();
        }
        else
        {
            Tick();
            _decayTimer?.Start();
            SyncActionEndTimer();
        }
    }

    public void Tick()
    {
        if (_disposed)
        {
            return;
        }

        PetSnapshot snapshot;
        lock (_sync)
        {
            var now = _clock();
            AdvanceStateLocked(now);
            ClearExpiredTransientsLocked(now);
            snapshot = BuildSnapshotLocked(now);
        }

        StateChanged?.Invoke(snapshot);
    }

    public void SetMediaPlaying(bool isPlaying)
    {
        if (_disposed)
        {
            return;
        }

        PetSnapshot? snapshot = null;
        lock (_sync)
        {
            if (_isMusicPlaying == isPlaying)
            {
                return;
            }

            _isMusicPlaying = isPlaying;
            var now = _clock();
            ClearExpiredTransientsLocked(now);
            snapshot = BuildSnapshotLocked(now);
        }

        StateChanged?.Invoke(snapshot);
    }

    public void Feed()
    {
        if (_disposed)
        {
            return;
        }

        PetSnapshot snapshot;
        lock (_sync)
        {
            var now = _clock();
            AdvanceStateLocked(now);
            _isMiniGameActive = false;

            var wokeUp = _state.IsSleeping;
            _state = _state with
            {
                IsSleeping = false,
                Hunger = Math.Clamp(_state.Hunger + 28.0, 0.0, 100.0),
                Happiness = Math.Clamp(_state.Happiness + 5.0, 0.0, 100.0),
                Cleanliness = Math.Clamp(_state.Cleanliness - 2.0, 0.0, 100.0),
                LastUpdatedUtc = now
            };

            var leveledUp = AddXpLocked(10);
            StartTransientActionLocked(
                PetAnimationState.Eat,
                EatDuration,
                leveledUp ? $"Harika! Sv. {_state.Level} oldum!" : wokeUp ? "Yemek kokusuna uyandım!" : "Nefis! Ham hum!",
                now);
            _isDirtySave = true;
            SaveLocked();
            snapshot = BuildSnapshotLocked(now);
        }

        SyncActionEndTimer();
        ParticleBurstRequested?.Invoke(PetParticleKind.FoodCrumb, 5);
        StateChanged?.Invoke(snapshot);
    }

    public void Wash()
    {
        if (_disposed)
        {
            return;
        }

        PetSnapshot snapshot;
        lock (_sync)
        {
            var now = _clock();
            AdvanceStateLocked(now);
            _isMiniGameActive = false;

            _state = _state with
            {
                IsSleeping = false,
                Cleanliness = Math.Clamp(_state.Cleanliness + 40.0, 0.0, 100.0),
                Happiness = Math.Clamp(_state.Happiness + 6.0, 0.0, 100.0),
                Energy = Math.Clamp(_state.Energy - 3.0, 0.0, 100.0),
                LastUpdatedUtc = now
            };

            var leveledUp = AddXpLocked(10);
            StartTransientActionLocked(
                PetAnimationState.Wash,
                WashDuration,
                leveledUp ? $"Tertemiz ve Sv. {_state.Level}!" : "Tertemiz oldum, mis gibi!",
                now);
            _isDirtySave = true;
            SaveLocked();
            snapshot = BuildSnapshotLocked(now);
        }

        SyncActionEndTimer();
        ParticleBurstRequested?.Invoke(PetParticleKind.Bubble, 6);
        StateChanged?.Invoke(snapshot);
    }

    public bool StartMiniGame()
    {
        if (_disposed)
        {
            return false;
        }

        PetSnapshot snapshot;
        bool started;
        lock (_sync)
        {
            var now = _clock();
            AdvanceStateLocked(now);

            if (_state.Energy < MinPlayEnergy)
            {
                _isMiniGameActive = false;
                _transientMessage = "Çok yorgunum, biraz uyumalıyım...";
                _transientMessageEndsUtc = now.AddSeconds(2.5);
                started = false;
            }
            else
            {
                _state = _state with { IsSleeping = false, LastUpdatedUtc = now };
                _transientAction = null;
                _isMiniGameActive = true;
                _lastMiniGameLookRight = null;
                _transientMessage = "Hangi yöne bakacağım? Sol / Sağ";
                _transientMessageEndsUtc = now.AddSeconds(15);
                started = true;
            }

            snapshot = BuildSnapshotLocked(now);
        }

        SyncActionEndTimer();
        StateChanged?.Invoke(snapshot);
        return started;
    }

    public void CancelMiniGame()
    {
        if (_disposed)
        {
            return;
        }

        PetSnapshot? snapshot = null;
        lock (_sync)
        {
            if (!_isMiniGameActive)
            {
                return;
            }

            _isMiniGameActive = false;
            _transientMessage = null;
            snapshot = BuildSnapshotLocked(_clock());
        }

        StateChanged?.Invoke(snapshot);
    }

    public bool SubmitMiniGameGuess(bool guessRight)
    {
        if (_disposed)
        {
            return false;
        }

        PetSnapshot snapshot;
        bool won;
        lock (_sync)
        {
            var now = _clock();
            AdvanceStateLocked(now);

            if (_state.Energy < MinPlayEnergy)
            {
                _isMiniGameActive = false;
                _transientMessage = "Çok yorgunum, biraz uyumalıyım...";
                _transientMessageEndsUtc = now.AddSeconds(2.5);
                snapshot = BuildSnapshotLocked(now);
                won = false;
            }
            else
            {
                var actualRight = _miniGameDirectionPicker();
                won = actualRight == guessRight;
                _lastMiniGameLookRight = actualRight;
                _isMiniGameActive = false;

                var happinessGain = won ? 28.0 : 14.0;
                var xpGain = won ? 20 : 10;

                _state = _state with
                {
                    IsSleeping = false,
                    Happiness = Math.Clamp(_state.Happiness + happinessGain, 0.0, 100.0),
                    Energy = Math.Clamp(_state.Energy - 10.0, 0.0, 100.0),
                    Hunger = Math.Clamp(_state.Hunger - 5.0, 0.0, 100.0),
                    Cleanliness = Math.Clamp(_state.Cleanliness - 4.0, 0.0, 100.0),
                    LastUpdatedUtc = now
                };

                var leveledUp = AddXpLocked(xpGain);
                var dirText = actualRight ? "SAĞA" : "SOLA";
                var msg = leveledUp
                    ? $"Sv. {_state.Level} oldum! ({dirText} baktım)"
                    : won
                        ? $"Bildin! {dirText} baktım! (+{xpGain} XP)"
                        : $"{dirText} baktım! Yine de eğlendim!";

                StartTransientActionLocked(PetAnimationState.Play, PlayDuration, msg, now);
                _isDirtySave = true;
                SaveLocked();
                snapshot = BuildSnapshotLocked(now);
            }
        }

        SyncActionEndTimer();
        ParticleBurstRequested?.Invoke(PetParticleKind.Heart, won ? 6 : 3);
        StateChanged?.Invoke(snapshot);
        return won;
    }

    public bool Play()
    {
        if (_disposed)
        {
            return false;
        }

        if (!StartMiniGame())
        {
            return false;
        }

        SubmitMiniGameGuess(guessRight: true);
        return true;
    }

    public void ToggleSleep()
    {
        if (_disposed)
        {
            return;
        }

        PetSnapshot snapshot;
        bool nowSleeping;
        lock (_sync)
        {
            var now = _clock();
            AdvanceStateLocked(now);
            _isMiniGameActive = false;

            nowSleeping = !_state.IsSleeping;
            _state = _state with
            {
                IsSleeping = nowSleeping,
                LastUpdatedUtc = now
            };

            _transientAction = null;
            _transientMessage = nowSleeping ? "İyi uykular... Zzz" : "Günaydın! Hazırım!";
            _transientMessageEndsUtc = now.AddSeconds(2.2);
            _isDirtySave = true;
            SaveLocked();
            snapshot = BuildSnapshotLocked(now);
        }

        SyncActionEndTimer();
        if (nowSleeping)
        {
            ParticleBurstRequested?.Invoke(PetParticleKind.SleepZzz, 3);
        }

        StateChanged?.Invoke(snapshot);
    }

    public void ToggleLcdPalette()
    {
        if (_disposed)
        {
            return;
        }

        PetSnapshot snapshot;
        lock (_sync)
        {
            var now = _clock();
            _state = _state with
            {
                UseClassicGreenLcd = !_state.UseClassicGreenLcd,
                LastUpdatedUtc = now
            };
            _isDirtySave = true;
            SaveLocked();
            snapshot = BuildSnapshotLocked(now);
        }

        StateChanged?.Invoke(snapshot);
    }

    public void Pet()
    {
        if (_disposed)
        {
            return;
        }

        PetSnapshot snapshot;
        lock (_sync)
        {
            var now = _clock();
            AdvanceStateLocked(now);

            var happinessDelta = _state.IsSleeping ? 2.0 : 6.0;
            _state = _state with
            {
                Happiness = Math.Clamp(_state.Happiness + happinessDelta, 0.0, 100.0),
                LastUpdatedUtc = now
            };

            var leveledUp = false;
            if (now - _lastPetXpUtc >= PetXpCooldown)
            {
                _lastPetXpUtc = now;
                leveledUp = AddXpLocked(3);
            }

            _transientMessage = leveledUp
                ? $"Sevgiyle büyüdüm! Sv. {_state.Level}!"
                : _state.IsSleeping
                    ? "Mır mır... uyurken sevildim!"
                    : "Beni sevdin! Çok mutluyum!";
            _transientMessageEndsUtc = now.AddSeconds(2.2);
            _isDirtySave = true;
            SaveLocked();
            snapshot = BuildSnapshotLocked(now);
        }

        SyncActionEndTimer();
        ParticleBurstRequested?.Invoke(PetParticleKind.Heart, 4);
        StateChanged?.Invoke(snapshot);
    }

    public void Rename(string newName)
    {
        if (_disposed)
        {
            return;
        }

        PetSnapshot snapshot;
        lock (_sync)
        {
            var now = _clock();
            var sanitized = PetState.SanitizeName(newName);
            if (string.Equals(_state.Name, sanitized, StringComparison.Ordinal))
            {
                return;
            }

            _state = _state with
            {
                Name = sanitized,
                LastUpdatedUtc = now
            };
            _transientMessage = $"Yeni adım {sanitized}!";
            _transientMessageEndsUtc = now.AddSeconds(2.2);
            _isDirtySave = true;
            SaveLocked();
            snapshot = BuildSnapshotLocked(now);
        }

        SyncActionEndTimer();
        StateChanged?.Invoke(snapshot);
    }

    public void ChangeSpecies(PetSpecies species)
    {
        if (_disposed || !Enum.IsDefined(species))
        {
            return;
        }

        PetSnapshot snapshot;
        lock (_sync)
        {
            if (_state.Species == species)
            {
                return;
            }

            var now = _clock();
            AdvanceStateLocked(now);
            _state = _state with
            {
                Species = species,
                LastUpdatedUtc = now
            };
            _transientMessage = $"Tür değiştirildi: {GetSpeciesDisplayName(species)}!";
            _transientMessageEndsUtc = now.AddSeconds(2.2);
            _isDirtySave = true;
            SaveLocked();
            snapshot = BuildSnapshotLocked(now);
        }

        SyncActionEndTimer();
        ParticleBurstRequested?.Invoke(PetParticleKind.Heart, 3);
        StateChanged?.Invoke(snapshot);
    }

    public void FlushPendingSave()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            AdvanceStateLocked(_clock());
            if (_isDirtySave)
            {
                SaveLocked();
            }
        }
    }

    private void OnMediaStateChanged(MediaSnapshot mediaSnapshot)
    {
        SetMediaPlaying(mediaSnapshot.IsPlaying);
    }

    private void OnDecayTimerTick(object? sender, EventArgs e)
    {
        Tick();
    }

    private void OnActionEndTimerTick(object? sender, EventArgs e)
    {
        _actionEndTimer?.Stop();

        PetSnapshot snapshot;
        lock (_sync)
        {
            var now = _clock();
            ClearExpiredTransientsLocked(now);
            snapshot = BuildSnapshotLocked(now);
        }

        SyncActionEndTimer();
        StateChanged?.Invoke(snapshot);
    }

    private void SyncActionEndTimer()
    {
        if (_actionEndTimer is null || _isPaused || _disposed)
        {
            return;
        }

        TimeSpan? delay = null;
        lock (_sync)
        {
            var now = _clock();
            DateTimeOffset? nextExpiry = null;

            if (_transientAction.HasValue && _transientActionEndsUtc > now)
            {
                nextExpiry = _transientActionEndsUtc;
            }

            if (_transientMessage is not null && _transientMessageEndsUtc > now)
            {
                nextExpiry = nextExpiry.HasValue && nextExpiry.Value < _transientMessageEndsUtc
                    ? nextExpiry
                    : _transientMessageEndsUtc;
            }

            if (nextExpiry.HasValue)
            {
                var remaining = nextExpiry.Value - now;
                delay = remaining < TimeSpan.FromMilliseconds(50)
                    ? TimeSpan.FromMilliseconds(50)
                    : remaining;
            }
        }

        if (delay.HasValue)
        {
            _actionEndTimer.Interval = delay.Value;
            _actionEndTimer.Start();
        }
        else
        {
            _actionEndTimer.Stop();
        }
    }

    private void StartTransientActionLocked(
        PetAnimationState action,
        TimeSpan duration,
        string message,
        DateTimeOffset now)
    {
        _transientAction = action;
        _transientActionEndsUtc = now + duration;
        _transientMessage = message;
        _transientMessageEndsUtc = now + duration;
    }

    private void ClearExpiredTransientsLocked(DateTimeOffset now)
    {
        if (_transientAction.HasValue && now >= _transientActionEndsUtc)
        {
            _transientAction = null;
        }

        if (_transientMessage is not null && now >= _transientMessageEndsUtc)
        {
            _transientMessage = null;
        }
    }

    private void AdvanceStateLocked(DateTimeOffset now)
    {
        var elapsed = now - _state.LastUpdatedUtc;
        if (elapsed <= TimeSpan.Zero)
        {
            return;
        }

        var next = ApplyElapsedTime(_state, elapsed, now);
        if (next != _state)
        {
            _state = next;
            _isDirtySave = true;
        }
    }

    private bool AddXpLocked(int amount)
    {
        if (amount <= 0)
        {
            return false;
        }

        var xp = _state.Xp + amount;
        var level = _state.Level;
        var leveledUp = false;

        while (xp >= XpRequiredForLevel(level))
        {
            xp -= XpRequiredForLevel(level);
            level++;
            leveledUp = true;
        }

        _state = _state with { Xp = xp, Level = level };
        return leveledUp;
    }

    private PetSnapshot BuildSnapshotLocked(DateTimeOffset now)
    {
        ClearExpiredTransientsLocked(now);

        var isDirty = _state.Cleanliness <= DirtyThreshold;
        var animation = ResolveAnimationStateLocked(now, isDirty);
        var mood = ResolveMoodMessageLocked(now, animation, isDirty);

        return new PetSnapshot(
            Species: _state.Species,
            Name: _state.Name,
            Hunger: (int)Math.Round(_state.Hunger),
            Cleanliness: (int)Math.Round(_state.Cleanliness),
            Happiness: (int)Math.Round(_state.Happiness),
            Energy: (int)Math.Round(_state.Energy),
            Xp: _state.Xp,
            XpToNextLevel: XpRequiredForLevel(_state.Level),
            Level: _state.Level,
            IsSleeping: _state.IsSleeping,
            IsDirty: isDirty,
            IsMusicPlaying: _isMusicPlaying,
            IsMiniGameActive: _isMiniGameActive,
            LastMiniGameLookRight: _lastMiniGameLookRight,
            UseClassicGreenLcd: _state.UseClassicGreenLcd,
            AnimationState: animation,
            MoodMessage: mood);
    }

    private PetAnimationState ResolveAnimationStateLocked(DateTimeOffset now, bool isDirty)
    {
        if (_state.IsSleeping)
        {
            return PetAnimationState.Sleep;
        }

        if (_transientAction.HasValue && now < _transientActionEndsUtc)
        {
            return _transientAction.Value;
        }

        if (_isMusicPlaying)
        {
            return PetAnimationState.Dance;
        }

        if (isDirty)
        {
            return PetAnimationState.Dirty;
        }

        return PetAnimationState.Idle;
    }

    private string ResolveMoodMessageLocked(DateTimeOffset now, PetAnimationState animation, bool isDirty)
    {
        if (_transientMessage is not null && now < _transientMessageEndsUtc)
        {
            return _transientMessage;
        }

        if (animation == PetAnimationState.Sleep)
        {
            return "Mışıl mışıl uyuyor... Zzz";
        }

        if (animation == PetAnimationState.Dance)
        {
            return "Müziğin ritmine kapıldı! ♪";
        }

        if (isDirty)
        {
            return "Banyo zamanı! Etrafta kirlilik var.";
        }

        if (_state.Hunger <= 15)
        {
            return "Karnı gurulduyor, acıktı!";
        }

        if (_state.Energy <= 15)
        {
            return "Gözleri kapanıyor, uykusu geldi.";
        }

        if (_state.Happiness <= 25)
        {
            return "Canı sıkılmış, biraz oyun ister.";
        }

        if (_state.Hunger >= 80 && _state.Happiness >= 80 && _state.Energy >= 70 && _state.Cleanliness >= 75)
        {
            return "Keyfi yerinde, çok mutlu!";
        }

        return "LCD ekranda dolaşıyor...";
    }

    private PetState LoadAndApplyOfflineDecay(DateTimeOffset now)
    {
        try
        {
            if (!File.Exists(_stateFilePath))
            {
                var fresh = new PetState(LastUpdatedUtc: now).Normalized(now);
                _isDirtySave = true;
                return fresh;
            }

            var json = File.ReadAllText(_stateFilePath);
            var loaded = JsonSerializer.Deserialize<PetState>(json, JsonOptions);
            if (loaded is null)
            {
                var fallback = new PetState(LastUpdatedUtc: now).Normalized(now);
                _isDirtySave = true;
                return fallback;
            }

            var normalized = loaded.Normalized(now);
            var elapsed = now - normalized.LastUpdatedUtc;
            var updated = elapsed > TimeSpan.Zero
                ? ApplyElapsedTime(normalized, elapsed, now)
                : normalized with { LastUpdatedUtc = now };

            _isDirtySave = true;
            return updated;
        }
        catch
        {
            var fallback = new PetState(LastUpdatedUtc: now).Normalized(now);
            _isDirtySave = true;
            return fallback;
        }
    }

    private void SaveLocked()
    {
        try
        {
            var directory = Path.GetDirectoryName(_stateFilePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var json = JsonSerializer.Serialize(_state, JsonOptions);
            var tempPath = _stateFilePath + ".tmp";
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, _stateFilePath, overwrite: true);
            _isDirtySave = false;
        }
        catch
        {
            // Keep dirty flag so a subsequent save or exit flush can retry without throwing.
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        FlushPendingSave();
        _disposed = true;

        if (_decayTimer is not null)
        {
            _decayTimer.Stop();
            _decayTimer.Tick -= OnDecayTimerTick;
        }

        if (_actionEndTimer is not null)
        {
            _actionEndTimer.Stop();
            _actionEndTimer.Tick -= OnActionEndTimerTick;
        }

        if (_mediaService is not null)
        {
            _mediaService.StateChanged -= OnMediaStateChanged;
        }
    }
}
