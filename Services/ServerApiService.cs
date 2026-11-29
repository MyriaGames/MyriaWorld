using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Myria.Lib.Core.Utils;

namespace Myria.Mono.Services;

public enum RealmJoinResult
{
    Success,
    /// <summary>The realm rejected the token (expired, or the realm doesn't trust this auth server).</summary>
    Unauthorized,
    /// <summary>Refused client-side: the realm is plain HTTP on a remote host, so the token would travel unencrypted.</summary>
    Insecure,
    ServerError,
}

/// <summary>One character in the Mono realm's character list.</summary>
public sealed record RealmCharacter(string Name, string Race, string Class, int Level);

public enum RealmCallResult
{
    Success,
    /// <summary>The realm refused the request; <see cref="ServerApiService.LastErrorCode"/> says why.</summary>
    Refused,
    NotFound,
    /// <summary>Token rejected, or no realm joined.</summary>
    Unauthorized,
    /// <summary>Account or character banned on this realm.</summary>
    Banned,
    ServerError,
}

/// <summary>One entry of the auth server's realm directory plus that realm's own live status.</summary>
public sealed record RealmInfo(string Id, string Name, string Url, bool IsOnline, int PlayerCount)
{
    /// <summary>Same buckets as Wpf's LobbyInfo.PopulationLabel.</summary>
    public RealmPopulation Population => !IsOnline ? RealmPopulation.Offline : PlayerCount switch
    {
        0      => RealmPopulation.Empty,
        <= 20  => RealmPopulation.Low,
        <= 100 => RealmPopulation.Medium,
        _      => RealmPopulation.High,
    };

    /// <summary>False for plain-HTTP realms on another machine: joining would send the bearer token in clear text.</summary>
    public bool IsSecure => ServerApiService.IsSafeForToken(Url);
}

public enum RealmPopulation { Offline, Empty, Low, Medium, High }

public enum AuthResult
{
    Success,
    InvalidCredentials,
    Conflict,
    ValidationError,
    PasswordChangeRequired,
    TooManyAttempts,
    /// <summary>The server refuses this client version (426): restart the game to update it.</summary>
    Outdated,
    ServerError,
}

/// <summary>
/// REST client for the shared Myria auth server (SV1: login / register) and realm discovery
/// and selection (SV3), ported from Myria.Wpf's ServerApiService. Character persistence and
/// the SignalR hub (SV4/SV5) build on top of <see cref="Token"/>, <see cref="CurrentRealm"/>
/// and <see cref="CreateHttpMessageHandler"/>.
///
/// Threading: the async methods complete on thread-pool threads (MonoGame has no
/// SynchronizationContext), so callers on the game loop should hold the returned Task and
/// poll it from Update rather than touching game state from a continuation.
/// </summary>
public static class ServerApiService
{
    /// <summary>The official auth server, used whenever no server address is configured.
    /// Must stay identical to Myria.Wpf's DefaultAuthBaseUrl.</summary>
    public const string DefaultAuthBaseUrl = "https://myria.myria-games.duckdns.org/auth";

    /// <summary>Hosts with a publicly trusted certificate: an untrusted certificate for them is
    /// always an attack, never a self-hosted server, so TOFU never applies.</summary>
    public static readonly IReadOnlyList<string> CaOnlyHosts = [new Uri(DefaultAuthBaseUrl).Host];

    public static string AuthBaseUrl { get; set; } = DefaultAuthBaseUrl;

    public static string? Token        { get; private set; }
    public static string? LastUsername { get; private set; }
    /// <summary>Human-readable detail for the last non-success result (server message or exception text).</summary>
    public static string? LastError    { get; private set; }

    public static bool IsLoggedIn => Token is not null;

    /// <summary>SV3 — the realm joined via <see cref="JoinRealmAsync"/>; null until then and after logout.</summary>
    public static RealmInfo? CurrentRealm { get; private set; }
    /// <summary>The account's characters on <see cref="CurrentRealm"/>: fetched on joining, kept
    /// current by <see cref="CreateCharacterAsync"/>/<see cref="DeleteCharacterAsync"/>.</summary>
    public static IReadOnlyList<RealmCharacter> Characters { get; private set; } = [];
    public static IReadOnlyList<string> CharacterNames => Characters.Select(c => c.Name).ToList();

    /// <summary>The Mono realm's machine-readable refusal code from the last failed call
    /// (e.g. <c>name_taken</c>, <c>too_many</c>, <c>CharacterBanned</c>), or null.</summary>
    public static string? LastErrorCode { get; private set; }

    private static readonly TimeSpan RealmStatusTimeout = TimeSpan.FromSeconds(3);

    private static HttpClient _http = CreateClient(CreateHttpMessageHandler());
    private static readonly JsonSerializerOptions _jsonOpts = new() { PropertyNameCaseInsensitive = true };

    // ── Address handling ──────────────────────────────────────────────────────

    /// <summary>Prepends a scheme if the user typed an address without one and strips trailing
    /// slashes. Defaults to https:// for anything but loopback, so credentials never go over
    /// plain HTTP to a remote host unless the player explicitly typed http://.</summary>
    public static string NormalizeAddress(string address)
    {
        address = address.Trim();
        if (address.Length == 0) return address;

        // Any explicit scheme is left alone (so "ftp://x" fails IsValidAddress instead of
        // becoming "https://ftp://x", which Uri happily parses with host "ftp").
        if (!address.Contains("://", StringComparison.Ordinal))
        {
            var host = address.Split('/')[0].Split(':')[0];
            var isLoopback = host is "localhost" or "127.0.0.1" or "::1";
            address = (isLoopback ? "http://" : "https://") + address;
        }

        return address.TrimEnd('/');
    }

    /// <summary>An empty/whitespace address means the official server.</summary>
    public static string ResolveAuthBaseUrl(string? address) =>
        string.IsNullOrWhiteSpace(address) ? DefaultAuthBaseUrl : NormalizeAddress(address);

    /// <summary>True if <paramref name="address"/> resolves to a usable absolute http(s) URL.</summary>
    public static bool IsValidAddress(string? address) => IsHttpUrl(ResolveAuthBaseUrl(address));

    // ── Certificate trust ─────────────────────────────────────────────────────

    /// <summary>Handler whose certificate validation follows the shared trust-on-first-use
    /// policy (Myria.Lib.Core's TrustedServerCertStore), same as Wpf/Console. Exposed so the
    /// future SignalR hub client (SV4) trusts exactly the same certificates.</summary>
    public static HttpMessageHandler CreateHttpMessageHandler() => new HttpClientHandler
    {
        ServerCertificateCustomValidationCallback = (request, cert, _, errors) =>
        {
            if (request.RequestUri is null) return false;
            return TrustedServerCertStore.IsAcceptable(
                request.RequestUri.Authority, request.RequestUri.Host,
                cert?.GetCertHashString(HashAlgorithmName.SHA256), errors, CaOnlyHosts);
        }
    };

    // Every request says which client and version it comes from: servers refuse versions older than
    // themselves with 426 (Myria.Server.*'s ClientVersionGate). "mono" tells the shared Auth server
    // this is Myria World, whose version line is the Mono realm's, not the WPF client's.
    public const string ClientVersionHeader = "X-Myria-Client-Version";
    public const string ClientKindHeader    = "X-Myria-Client";
    public const string ClientKind          = "mono";
    public static string ClientVersion { get; } = ReadClientVersion();

    private static string ReadClientVersion()
    {
        var v = typeof(ServerApiService).Assembly.GetName().Version ?? new Version(0, 0, 0);
        return $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}";
    }

    /// <summary>The client headers on any request (also used for the hub connection).</summary>
    public static void AddClientHeaders(IDictionary<string, string> headers)
    {
        headers[ClientVersionHeader] = ClientVersion;
        headers[ClientKindHeader]    = ClientKind;
    }

    private static HttpClient CreateClient(HttpMessageHandler handler)
    {
        // Short enough that a mistyped address fails visibly instead of leaving the login
        // screen spinning for the default 100 s.
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.Add(ClientVersionHeader, ClientVersion);
        client.DefaultRequestHeaders.Add(ClientKindHeader, ClientKind);
        return client;
    }

    /// <summary>Tests only: swap the transport and reset auth state.</summary>
    internal static void UseHandlerForTests(HttpMessageHandler handler)
    {
        _http = CreateClient(handler);
        SetToken(null);
        LastError = null;
    }

    /// <summary>https anywhere, or http only to this machine. The bearer token is only ever
    /// attached to requests for URLs that pass this.</summary>
    public static bool IsSafeForToken(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme == Uri.UriSchemeHttps) return true;
        return uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback;
    }

    // ── Auth ──────────────────────────────────────────────────────────────────

    public static Task<AuthResult> LoginAsync(string username, string password) =>
        AuthenticateAsync("login", username, password);

    public static Task<AuthResult> RegisterAsync(string username, string password) =>
        AuthenticateAsync("register", username, password);

    /// <summary>Forgets the token and joined realm locally (JWTs are stateless; there is no server-side logout).</summary>
    public static void Logout() => SetToken(null);

    // ── Realms (SV3) ──────────────────────────────────────────────────────────

    /// <summary>
    /// The auth server's realm directory, each entry enriched with that realm's own
    /// <c>/api/status</c> (polled concurrently, <see cref="RealmStatusTimeout"/> each — one dead
    /// realm shows as offline without stalling the rest). Returns null if the directory itself
    /// couldn't be fetched (see <see cref="LastError"/>), so callers can tell that apart from a
    /// server that genuinely lists no realms. Directory entries without a usable http(s) URL
    /// are dropped. Status requests are anonymous: the token never goes to a realm the player
    /// hasn't chosen to join.
    /// </summary>
    public static async Task<List<RealmInfo>?> GetRealmsAsync()
    {
        LastError = null;
        List<RealmDto> directory;
        try
        {
            // Mono realms only (Auth v0.3, MONO-006): WPF/Console realms run a different ruleset.
            using var resp = await _http.GetAsync($"{AuthBaseUrl}/api/realms?client=mono").ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                LastError = $"HTTP {(int)resp.StatusCode} {resp.ReasonPhrase}";
                return null;
            }
            directory = await resp.Content.ReadFromJsonAsync<List<RealmDto>>(_jsonOpts).ConfigureAwait(false) ?? [];
        }
        catch (Exception ex)
        {
            LastError = ex is TaskCanceledException ? "The server did not respond in time." : ex.Message;
            return null;
        }

        var usable = directory
            .Where(r => !string.IsNullOrWhiteSpace(r.Id) && IsHttpUrl(r.Url))
            .Select(r => r with { Url = r.Url.TrimEnd('/'), Name = string.IsNullOrWhiteSpace(r.Name) ? r.Id : r.Name });

        return (await Task.WhenAll(usable.Select(GetRealmStatusAsync)).ConfigureAwait(false)).ToList();
    }

    private static async Task<RealmInfo> GetRealmStatusAsync(RealmDto realm)
    {
        try
        {
            using var cts = new CancellationTokenSource(RealmStatusTimeout);
            using var resp = await _http.GetAsync($"{realm.Url}/api/status", cts.Token).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                return new RealmInfo(realm.Id, realm.Name, realm.Url, IsOnline: false, PlayerCount: 0);

            var status = await resp.Content.ReadFromJsonAsync<StatusDto>(_jsonOpts, cts.Token).ConfigureAwait(false);
            return new RealmInfo(realm.Id, realm.Name, realm.Url, IsOnline: true, Math.Max(0, status?.PlayerCount ?? 0));
        }
        catch
        {
            return new RealmInfo(realm.Id, realm.Name, realm.Url, IsOnline: false, PlayerCount: 0);
        }
    }

    /// <summary>
    /// Selects <paramref name="realm"/> by fetching the account's character names from it — the
    /// first authenticated realm call, so it also proves the realm accepts this token. Only on
    /// success are <see cref="CurrentRealm"/>/<see cref="CharacterNames"/> replaced; a failed
    /// join leaves any previously joined realm in place.
    /// </summary>
    public static async Task<RealmJoinResult> JoinRealmAsync(RealmInfo realm)
    {
        LastError = null;
        if (Token is null) { LastError = "Not logged in."; return RealmJoinResult.Unauthorized; }
        if (!IsSafeForToken(realm.Url)) return RealmJoinResult.Insecure;

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"{realm.Url}/api/characters");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token);
            using var resp = await _http.SendAsync(req).ConfigureAwait(false);

            if (resp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                return RealmJoinResult.Unauthorized;
            if (!resp.IsSuccessStatusCode)
            {
                ServerError(resp, (await ReadErrorAsync(resp).ConfigureAwait(false)).Message);
                return RealmJoinResult.ServerError;
            }

            var list = await resp.Content.ReadFromJsonAsync<List<RealmCharacter>>(_jsonOpts).ConfigureAwait(false) ?? [];
            Characters = list.Where(c => !string.IsNullOrWhiteSpace(c.Name)).ToList();
            CurrentRealm = realm;
            return RealmJoinResult.Success;
        }
        catch (Exception ex)
        {
            LastError = ex is TaskCanceledException ? "The realm did not respond in time." : ex.Message;
            return RealmJoinResult.ServerError;
        }
    }

    private static bool IsHttpUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) && uri.Host.Length > 0;

    private static async Task<AuthResult> AuthenticateAsync(string endpoint, string username, string password)
    {
        LastError = null;
        try
        {
            using var resp = await _http.PostAsJsonAsync(
                $"{AuthBaseUrl}/api/auth/{endpoint}", new { username, password }).ConfigureAwait(false);

            if (resp.IsSuccessStatusCode)
            {
                var result = await resp.Content.ReadFromJsonAsync<AuthResponse>(_jsonOpts).ConfigureAwait(false);
                if (string.IsNullOrEmpty(result?.Token))
                {
                    LastError = "Server returned no token.";
                    return AuthResult.ServerError;
                }
                SetToken(result.Token, string.IsNullOrEmpty(result.Username) ? username : result.Username);
                return AuthResult.Success;
            }

            if (resp.StatusCode == HttpStatusCode.UpgradeRequired)
            {
                // The server's own plain-text "please update" explanation.
                LastError = (await resp.Content.ReadAsStringAsync().ConfigureAwait(false)).Trim();
                return AuthResult.Outdated;
            }

            var (code, message) = await ReadErrorAsync(resp).ConfigureAwait(false);
            LastError = message;

            return resp.StatusCode switch
            {
                HttpStatusCode.Unauthorized        => AuthResult.InvalidCredentials,
                HttpStatusCode.Conflict            => AuthResult.Conflict,
                HttpStatusCode.BadRequest          => AuthResult.ValidationError,
                HttpStatusCode.TooManyRequests     => AuthResult.TooManyAttempts,
                HttpStatusCode.Forbidden when code == "PasswordChangeRequired"
                                                   => AuthResult.PasswordChangeRequired,
                _ => ServerError(resp, message),
            };
        }
        catch (Exception ex)
        {
            // Timeouts surface as TaskCanceledException; TLS/DNS/connection failures as
            // HttpRequestException — both are "can't reach the server" from the player's view.
            LastError = ex is TaskCanceledException ? "The server did not respond in time." : ex.Message;
            return AuthResult.ServerError;
        }
    }

    private static AuthResult ServerError(HttpResponseMessage resp, string? message)
    {
        LastError = $"HTTP {(int)resp.StatusCode} {resp.ReasonPhrase}"
                  + (string.IsNullOrEmpty(message) ? "" : $": {message}");
        return AuthResult.ServerError;
    }

    /// <summary>Extracts <c>code</c> and a display message from either the server's
    /// <c>{ message }</c> shape or an ASP.NET ValidationProblemDetails <c>{ errors: { field: [..] } }</c>.</summary>
    private static async Task<(string? Code, string? Message)> ReadErrorAsync(HttpResponseMessage resp)
    {
        try
        {
            var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(body)) return (null, null);

            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return (null, null);

            string? code = root.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String
                ? c.GetString() : null;

            if (root.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Object)
                foreach (var field in errors.EnumerateObject())
                    if (field.Value.ValueKind == JsonValueKind.Array && field.Value.GetArrayLength() > 0)
                        return (code, field.Value[0].GetString());

            if (root.TryGetProperty("message", out var msg) && msg.ValueKind == JsonValueKind.String)
                return (code, msg.GetString());

            return (code, null);
        }
        catch (JsonException)
        {
            return (null, null);
        }
    }

    // The token is deliberately NOT put on _http.DefaultRequestHeaders (Wpf does): that would
    // also send it on anonymous calls, e.g. every listed realm's /api/status. Authenticated
    // calls attach it per request, and only to URLs passing IsSafeForToken.
    private static void SetToken(string? token, string? username = null)
    {
        Token = token;
        LastUsername = token is null ? null : username;
        // A realm session belongs to the token it was joined with.
        CurrentRealm = null;
        Characters = [];
    }

    // ── Characters on the joined Mono realm (P1) ──────────────────────────────

    /// <summary>
    /// Asks the realm to create a character. Only name, race and class are sent: the realm builds it
    /// with the same rules as offline creation (Myria.Mono.Lib's CharacterCreation). On a refusal,
    /// <see cref="LastErrorCode"/> says why (<c>name_invalid</c>, <c>name_too_long</c>,
    /// <c>race_invalid</c>, <c>class_invalid</c>, <c>name_taken</c>, <c>too_many</c>).
    /// </summary>
    public static async Task<RealmCallResult> CreateCharacterAsync(string name, string race, string cls)
    {
        var (result, resp) = await SendToRealmAsync(HttpMethod.Post, "/api/characters",
            JsonContent.Create(new { name, race, @class = cls })).ConfigureAwait(false);
        using (resp)
        {
            if (result != RealmCallResult.Success) return result;
            var created = await resp!.Content.ReadFromJsonAsync<RealmCharacter>(_jsonOpts).ConfigureAwait(false);
            if (created is not null)
                Characters = [.. Characters, created];
            return RealmCallResult.Success;
        }
    }

    public static async Task<RealmCallResult> DeleteCharacterAsync(string name)
    {
        var (result, resp) = await SendToRealmAsync(HttpMethod.Delete, $"/api/characters/{Uri.EscapeDataString(name)}")
            .ConfigureAwait(false);
        resp?.Dispose();
        if (result == RealmCallResult.Success)
            Characters = Characters.Where(c => !c.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        return result;
    }

    /// <summary>The character in Myria.Lib's save format (read it with Myria.Mono.Lib's
    /// <c>CharacterJson.Deserialize</c> once game data is loaded), or null on failure.</summary>
    public static async Task<string?> LoadCharacterJsonAsync(string name)
    {
        var (result, resp) = await SendToRealmAsync(HttpMethod.Get, $"/api/characters/{Uri.EscapeDataString(name)}")
            .ConfigureAwait(false);
        using (resp)
            return result == RealmCallResult.Success
                ? await resp!.Content.ReadAsStringAsync().ConfigureAwait(false)
                : null;
    }

    /// <summary>An authenticated call to <see cref="CurrentRealm"/>. On success the response is
    /// returned (caller disposes); otherwise <see cref="LastError"/>/<see cref="LastErrorCode"/> are set.</summary>
    private static async Task<(RealmCallResult, HttpResponseMessage?)> SendToRealmAsync(
        HttpMethod method, string path, HttpContent? content = null)
    {
        LastError = null;
        LastErrorCode = null;
        if (Token is null || CurrentRealm is null) { LastError = "Not connected to a realm."; return (RealmCallResult.Unauthorized, null); }
        if (!IsSafeForToken(CurrentRealm.Url)) return (RealmCallResult.Unauthorized, null);

        try
        {
            using var req = new HttpRequestMessage(method, CurrentRealm.Url + path) { Content = content };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token);
            var resp = await _http.SendAsync(req).ConfigureAwait(false);
            if (resp.IsSuccessStatusCode) return (RealmCallResult.Success, resp);

            using (resp)
            {
                var (code, message) = await ReadErrorAsync(resp).ConfigureAwait(false);
                LastErrorCode = code;
                LastError = message ?? $"HTTP {(int)resp.StatusCode} {resp.ReasonPhrase}";
                return (resp.StatusCode switch
                {
                    HttpStatusCode.BadRequest   => RealmCallResult.Refused,
                    HttpStatusCode.Conflict     => RealmCallResult.Refused,
                    HttpStatusCode.NotFound     => RealmCallResult.NotFound,
                    HttpStatusCode.Unauthorized => RealmCallResult.Unauthorized,
                    HttpStatusCode.Forbidden    => RealmCallResult.Banned,
                    _                           => RealmCallResult.ServerError,
                }, null);
            }
        }
        catch (Exception ex)
        {
            LastError = ex is TaskCanceledException ? "The realm did not respond in time." : ex.Message;
            return (RealmCallResult.ServerError, null);
        }
    }

    private sealed record AuthResponse(string Token, string Username, DateTime ExpiresAt);
    private sealed record RealmDto(string Id, string Name, string Url);
    private sealed record StatusDto(int PlayerCount);
}
