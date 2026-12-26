using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.Json;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Auth.OAuth2.Flows;
using Google.Apis.Calendar.v3;
using Google.Apis.Calendar.v3.Data;
using Google.Apis.Services;

namespace DesktopIsland.Services;

public enum CalendarConnectionState
{
    NotConfigured,
    Disconnected,
    Connecting,
    Connected,
    Error
}

public sealed record GoogleOAuthConfig(string ClientId, string ClientSecret)
{
    public bool IsValid =>
        !string.IsNullOrWhiteSpace(ClientId)
        && !ClientId.StartsWith("YOUR_", StringComparison.OrdinalIgnoreCase);

    public static GoogleOAuthConfig? TryLoadFromFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return null;
        }

        try
        {
            return TryParseJson(File.ReadAllText(filePath));
        }
        catch
        {
            // Invalid or unreadable config fails closed to NotConfigured.
            return null;
        }
    }

    public static GoogleOAuthConfig? TryLoadFromEmbeddedResource(
        Assembly? assembly = null,
        string resourceName = GoogleCalendarService.EmbeddedConfigResourceName)
    {
        try
        {
            var sourceAssembly = assembly ?? Assembly.GetExecutingAssembly();
            using var stream = sourceAssembly.GetManifestResourceStream(resourceName);
            return TryLoadFromStream(stream);
        }
        catch
        {
            return null;
        }
    }

    public static GoogleOAuthConfig? TryLoadFromStream(Stream? stream)
    {
        if (stream is null)
        {
            return null;
        }

        try
        {
            using var reader = new StreamReader(stream);
            return TryParseJson(reader.ReadToEnd());
        }
        catch
        {
            return null;
        }
    }

    public static GoogleOAuthConfig? TryParseJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            // Supports { "GoogleOAuth": { "ClientId": "...", "ClientSecret": "..." } },
            // flat { "ClientId": "...", "ClientSecret": "..." },
            // or Google's standard { "installed": { "client_id": "...", "client_secret": "..." } }.
            if (TryReadPair(root, "GoogleOAuth", "ClientId", "ClientSecret", out var cfg)
                || TryReadPair(root, null, "ClientId", "ClientSecret", out cfg)
                || TryReadPair(root, "installed", "client_id", "client_secret", out cfg))
            {
                return cfg.IsValid ? cfg : null;
            }
        }
        catch
        {
            // Invalid JSON fails closed to NotConfigured.
        }

        return null;
    }

    private static bool TryReadPair(
        JsonElement root,
        string? sectionName,
        string idProp,
        string secretProp,
        out GoogleOAuthConfig config)
    {
        config = null!;
        var target = root;
        if (!string.IsNullOrEmpty(sectionName))
        {
            if (!root.TryGetProperty(sectionName, out target) || target.ValueKind != JsonValueKind.Object)
            {
                return false;
            }
        }

        if (!target.TryGetProperty(idProp, out var idEl) || idEl.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        var clientId = idEl.GetString()?.Trim() ?? string.Empty;
        var clientSecret = target.TryGetProperty(secretProp, out var secEl) && secEl.ValueKind == JsonValueKind.String
            ? (secEl.GetString()?.Trim() ?? string.Empty)
            : string.Empty;

        if (clientSecret.StartsWith("YOUR_", StringComparison.OrdinalIgnoreCase))
        {
            clientSecret = string.Empty;
        }

        config = new GoogleOAuthConfig(clientId, clientSecret);
        return true;
    }
}

public sealed record CalendarEventInfo(
    string Id,
    string Title,
    DateTimeOffset StartLocal,
    DateTimeOffset EndLocal,
    bool IsAllDay)
{
    public string TimeRangeText => IsAllDay
        ? "Tüm gün"
        : $"{StartLocal:HH:mm}–{EndLocal:HH:mm}";

    public bool OccursOnDate(DateOnly date)
    {
        var startDate = DateOnly.FromDateTime(StartLocal.DateTime);
        if (IsAllDay)
        {
            // Google all-day End.Date is exclusive.
            var endExclusive = DateOnly.FromDateTime(EndLocal.DateTime);
            var endInclusive = endExclusive > startDate ? endExclusive.AddDays(-1) : startDate;
            return date >= startDate && date <= endInclusive;
        }

        var endDate = DateOnly.FromDateTime(EndLocal.DateTime);
        return date >= startDate && date <= endDate;
    }
}

/// <summary>
/// Google Calendar v3 client using app-level OAuth config (oauth.config.json),
/// desktop loopback (http://127.0.0.1) + PKCE sign-in, and DPAPI-encrypted token storage.
/// </summary>
public sealed class GoogleCalendarService : IDisposable
{
    public const string DefaultConfigFileName = "oauth.config.json";
    public const string EmbeddedConfigResourceName = "DesktopIsland.oauth.config.json";
    private static readonly string[] Scopes = { CalendarService.Scope.CalendarEvents };

    private readonly DpapiDataStore _dataStore;
    private readonly GoogleOAuthConfig? _oauthConfig;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _cancelLock = new();

    private CancellationTokenSource? _activeAuthCts;
    private UserCredential? _credential;
    private CalendarService? _calendarService;
    private CalendarConnectionState _state;
    private string _statusMessage;
    private string? _connectedAccount;
    private bool _disposed;

    public GoogleCalendarService(
        string? oauthConfigPath = null,
        DpapiDataStore? dataStore = null,
        string? baseDataDirectory = null,
        bool? allowEmbeddedFallback = null)
    {
        var baseDir = baseDataDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DesktopIsland",
            "GoogleCalendar");
        _dataStore = dataStore ?? new DpapiDataStore(Path.Combine(baseDir, "Tokens"));

        var externalPath = oauthConfigPath ?? Path.Combine(AppContext.BaseDirectory, DefaultConfigFileName);
        var useEmbeddedFallback = allowEmbeddedFallback ?? (oauthConfigPath is null);

        // 1. Prefer external oauth.config.json next to executable; 2. Fall back to embedded resource.
        _oauthConfig = GoogleOAuthConfig.TryLoadFromFile(externalPath);
        if (_oauthConfig is not { IsValid: true } && useEmbeddedFallback)
        {
            _oauthConfig = GoogleOAuthConfig.TryLoadFromEmbeddedResource();
        }

        if (_oauthConfig is { IsValid: true })
        {
            _state = CalendarConnectionState.Disconnected;
            _statusMessage = "Google Takvim bağlı değil";
        }
        else
        {
            _state = CalendarConnectionState.NotConfigured;
            _statusMessage = "Uygulama OAuth yapılandırması eksik (oauth.config.json)";
        }
    }

    public CalendarConnectionState State => _state;
    public string StatusMessage => _statusMessage;
    public string? ConnectedAccount => _connectedAccount;
    public bool IsConfigured => _oauthConfig is { IsValid: true };
    public bool HasStoredSession => IsConfigured && _dataStore.HasStoredTokens();
    public bool IsConnecting => _state == CalendarConnectionState.Connecting;
    public bool IsConnected => _state == CalendarConnectionState.Connected && _calendarService is not null;

    public event Action<CalendarConnectionState, string>? StateChanged;

    /// <summary>
    /// Restores an existing DPAPI-backed OAuth session silently on startup without opening a browser.
    /// </summary>
    public async Task<bool> TryRestoreSessionAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed || IsConnected || IsConnecting || !HasStoredSession)
        {
            return false;
        }

        return await ConnectAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> ConnectAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed)
        {
            return false;
        }

        if (_oauthConfig is not { IsValid: true })
        {
            SetState(CalendarConnectionState.NotConfigured, "Uygulama OAuth yapılandırması eksik (oauth.config.json)");
            return false;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        CancellationTokenSource? linkedCts = null;
        try
        {
            linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            lock (_cancelLock)
            {
                _activeAuthCts = linkedCts;
            }

            SetState(CalendarConnectionState.Connecting, "Tarayıcıda giriş bekleniyor...");

            var initializer = new GoogleAuthorizationCodeFlow.Initializer
            {
                ClientSecrets = new ClientSecrets
                {
                    ClientId = _oauthConfig.ClientId,
                    ClientSecret = _oauthConfig.ClientSecret
                },
                Scopes = Scopes,
                DataStore = _dataStore
            };

            // Explicit PKCE + loopback http://127.0.0.1 redirect via LocalServerCodeReceiver.
            var credential = await GoogleWebAuthorizationBroker.AuthorizeAsync(
                initializer,
                Scopes,
                "user",
                usePkce: true,
                linkedCts.Token,
                _dataStore,
                new LocalServerCodeReceiver()).ConfigureAwait(false);

            DisposeClient();
            _credential = credential;
            _calendarService = new CalendarService(new BaseClientService.Initializer
            {
                HttpClientInitializer = credential,
                ApplicationName = "DesktopIsland"
            });

            _connectedAccount = await TryResolvePrimaryAccountAsync(_calendarService, linkedCts.Token)
                .ConfigureAwait(false);

            var label = string.IsNullOrWhiteSpace(_connectedAccount)
                ? "Google Takvim bağlı"
                : $"Bağlı: {_connectedAccount}";
            SetState(CalendarConnectionState.Connected, label);
            return true;
        }
        catch (OperationCanceledException)
        {
            SetState(CalendarConnectionState.Disconnected, "Giriş iptal edildi");
            return false;
        }
        catch (Exception ex)
        {
            DisposeClient();
            SetState(CalendarConnectionState.Error, $"Bağlantı hatası: {ShortenError(ex.Message)}");
            return false;
        }
        finally
        {
            lock (_cancelLock)
            {
                if (ReferenceEquals(_activeAuthCts, linkedCts))
                {
                    _activeAuthCts = null;
                }
            }

            linkedCts?.Dispose();
            TryReleaseGate();
        }
    }

    public void CancelConnect()
    {
        lock (_cancelLock)
        {
            try
            {
                _activeAuthCts?.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Auth attempt already finished.
            }
        }
    }

    public async Task DisconnectAsync()
    {
        if (_disposed)
        {
            return;
        }

        CancelConnect();

        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_credential is not null)
            {
                try
                {
                    using var revokeCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                    await _credential.RevokeTokenAsync(revokeCts.Token).ConfigureAwait(false);
                }
                catch
                {
                    // Offline or already-revoked token must still clear local DPAPI store.
                }
            }

            DisposeClient();
            await _dataStore.ClearAsync().ConfigureAwait(false);
            SetState(
                IsConfigured ? CalendarConnectionState.Disconnected : CalendarConnectionState.NotConfigured,
                IsConfigured ? "Google Takvim bağlantısı kesildi" : "Uygulama OAuth yapılandırması eksik (oauth.config.json)");
        }
        finally
        {
            TryReleaseGate();
        }
    }

    public async Task<IReadOnlyList<CalendarEventInfo>> GetEventsAsync(
        DateTimeOffset rangeStart,
        DateTimeOffset rangeEnd,
        CancellationToken cancellationToken = default)
    {
        var client = _calendarService;
        if (_disposed || client is null)
        {
            return Array.Empty<CalendarEventInfo>();
        }

        var request = client.Events.List("primary");
        request.TimeMinDateTimeOffset = rangeStart;
        request.TimeMaxDateTimeOffset = rangeEnd;
        request.SingleEvents = true;
        request.OrderBy = EventsResource.ListRequest.OrderByEnum.StartTime;
        request.MaxResults = 250;

        var response = await request.ExecuteAsync(cancellationToken).ConfigureAwait(false);
        if (response?.Items is null || response.Items.Count == 0)
        {
            return Array.Empty<CalendarEventInfo>();
        }

        var result = new List<CalendarEventInfo>(response.Items.Count);
        foreach (var ev in response.Items)
        {
            if (TryMapEvent(ev, out var mapped))
            {
                result.Add(mapped);
            }
        }

        return result;
    }

    public async Task<CalendarEventInfo> QuickAddEventAsync(
        string title,
        DateOnly date,
        TimeOnly startTime,
        TimeOnly endTime,
        CancellationToken cancellationToken = default)
    {
        var client = _calendarService;
        if (_disposed || client is null)
        {
            throw new InvalidOperationException("Google Takvim bağlı değil.");
        }

        if (string.IsNullOrWhiteSpace(title))
        {
            throw new ArgumentException("Etkinlik başlığı gerekli.", nameof(title));
        }

        if (endTime <= startTime)
        {
            throw new ArgumentException("Bitiş saati başlangıçtan sonra olmalı.", nameof(endTime));
        }

        var localZone = TimeZoneInfo.Local;
        var startLocalDt = date.ToDateTime(startTime);
        var endLocalDt = date.ToDateTime(endTime);
        var startOffset = new DateTimeOffset(startLocalDt, localZone.GetUtcOffset(startLocalDt));
        var endOffset = new DateTimeOffset(endLocalDt, localZone.GetUtcOffset(endLocalDt));

        var ianaZone = TimeZoneInfo.TryConvertWindowsIdToIanaId(localZone.Id, out var converted)
            ? converted
            : null;

        var newEvent = new Event
        {
            Summary = title.Trim(),
            Start = new EventDateTime
            {
                DateTimeDateTimeOffset = startOffset,
                TimeZone = ianaZone
            },
            End = new EventDateTime
            {
                DateTimeDateTimeOffset = endOffset,
                TimeZone = ianaZone
            }
        };

        var created = await client.Events
            .Insert(newEvent, "primary")
            .ExecuteAsync(cancellationToken)
            .ConfigureAwait(false);

        return TryMapEvent(created, out var mapped)
            ? mapped
            : new CalendarEventInfo(created?.Id ?? Guid.NewGuid().ToString("N"), title.Trim(), startOffset, endOffset, IsAllDay: false);
    }

    private static async Task<string?> TryResolvePrimaryAccountAsync(CalendarService client, CancellationToken ct)
    {
        try
        {
            var primary = await client.Calendars.Get("primary").ExecuteAsync(ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(primary?.Id))
            {
                return primary.Id;
            }

            return !string.IsNullOrWhiteSpace(primary?.Summary) ? primary.Summary : null;
        }
        catch
        {
            return null;
        }
    }

    private static bool TryMapEvent(Event? ev, out CalendarEventInfo info)
    {
        info = null!;
        if (ev?.Start is null)
        {
            return false;
        }

        var title = string.IsNullOrWhiteSpace(ev.Summary) ? "(Başlıksız)" : ev.Summary.Trim();

        if (ev.Start.DateTimeDateTimeOffset.HasValue)
        {
            var start = ev.Start.DateTimeDateTimeOffset.Value.ToLocalTime();
            var end = ev.End?.DateTimeDateTimeOffset?.ToLocalTime() ?? start.AddHours(1);
            info = new CalendarEventInfo(ev.Id ?? string.Empty, title, start, end, IsAllDay: false);
            return true;
        }

        if (!string.IsNullOrWhiteSpace(ev.Start.Date)
            && DateOnly.TryParseExact(ev.Start.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var startDate))
        {
            var endDate = !string.IsNullOrWhiteSpace(ev.End?.Date)
                && DateOnly.TryParseExact(ev.End.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedEnd)
                ? parsedEnd
                : startDate.AddDays(1);

            var startDt = startDate.ToDateTime(TimeOnly.MinValue);
            var endDt = endDate.ToDateTime(TimeOnly.MinValue);
            var zone = TimeZoneInfo.Local;
            info = new CalendarEventInfo(
                ev.Id ?? string.Empty,
                title,
                new DateTimeOffset(startDt, zone.GetUtcOffset(startDt)),
                new DateTimeOffset(endDt, zone.GetUtcOffset(endDt)),
                IsAllDay: true);
            return true;
        }

        return false;
    }

    private static string ShortenError(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return "Bilinmeyen hata";
        }

        var firstLine = message.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? message;
        return firstLine.Length > 72 ? firstLine[..72] + "..." : firstLine;
    }

    private void SetState(CalendarConnectionState next, string message)
    {
        _state = next;
        _statusMessage = message;
        StateChanged?.Invoke(next, message);
    }

    private void DisposeClient()
    {
        _calendarService?.Dispose();
        _calendarService = null;
        _credential = null;
        _connectedAccount = null;
    }

    private void TryReleaseGate()
    {
        try
        {
            _gate.Release();
        }
        catch (ObjectDisposedException)
        {
            // Service disposed while an async connect/disconnect was unwinding.
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        CancelConnect();
        DisposeClient();
        _gate.Dispose();
    }
}
