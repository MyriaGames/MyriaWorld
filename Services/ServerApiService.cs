using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Myria.Lib.Core.Utils;

namespace Myria.Mono.Services;

public enum AuthResult
{
    Success,
    InvalidCredentials,
    Conflict,
    ValidationError,
    PasswordChangeRequired,
    TooManyAttempts,
    ServerError,
}

/// <summary>
/// SV1 — REST client for the shared Myria auth server (login / register), ported from
/// Myria.Wpf's ServerApiService. Only the auth surface lives here for now; realm listing,
/// character persistence and the SignalR hub (SV3–SV5) build on top of <see cref="Token"/>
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
    public static bool IsValidAddress(string? address) =>
        Uri.TryCreate(ResolveAuthBaseUrl(address), UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) &&
        uri.Host.Length > 0;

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

    private static HttpClient CreateClient(HttpMessageHandler handler) =>
        // Short enough that a mistyped address fails visibly instead of leaving the login
        // screen spinning for the default 100 s.
        new(handler) { Timeout = TimeSpan.FromSeconds(15) };

    /// <summary>Tests only: swap the transport and reset auth state.</summary>
    internal static void UseHandlerForTests(HttpMessageHandler handler)
    {
        _http = CreateClient(handler);
        Token = null;
        LastUsername = null;
        LastError = null;
    }

    // ── Auth ──────────────────────────────────────────────────────────────────

    public static Task<AuthResult> LoginAsync(string username, string password) =>
        AuthenticateAsync("login", username, password);

    public static Task<AuthResult> RegisterAsync(string username, string password) =>
        AuthenticateAsync("register", username, password);

    /// <summary>Forgets the token locally (JWTs are stateless; there is no server-side logout).</summary>
    public static void Logout() => SetToken(null);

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

    private static void SetToken(string? token, string? username = null)
    {
        Token = token;
        LastUsername = token is null ? null : username;
        _http.DefaultRequestHeaders.Authorization = token is not null
            ? new AuthenticationHeaderValue("Bearer", token)
            : null;
    }

    private sealed record AuthResponse(string Token, string Username, DateTime ExpiresAt);
}
