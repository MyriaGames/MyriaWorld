using System.Net;
using System.Text;
using System.Text.Json;
using Myria.Mono.Services;
using Xunit;

namespace Myria.Mono.Tests;

/// <summary>
/// SV1 — the auth REST client. Transport is replaced with a stub handler, so these exercise
/// URL building, status-code mapping and error-body parsing without a running auth server.
/// The status codes and body shapes mirror Myria.Server.Auth's AuthController.
/// </summary>
public class ServerApiServiceTests : IDisposable
{
    private readonly StubHandler _handler = new();
    private readonly string _originalBaseUrl = ServerApiService.AuthBaseUrl;

    public ServerApiServiceTests()
    {
        ServerApiService.UseHandlerForTests(_handler);
        ServerApiService.AuthBaseUrl = "https://auth.example";
    }

    public void Dispose()
    {
        ServerApiService.UseHandlerForTests(ServerApiService.CreateHttpMessageHandler());
        ServerApiService.AuthBaseUrl = _originalBaseUrl;
    }

    // ── Address handling ──────────────────────────────────────────────────────

    [Theory]
    [InlineData("myria.example.com",         "https://myria.example.com")]
    [InlineData("myria.example.com:5000/",   "https://myria.example.com:5000")]
    [InlineData("  myria.example.com/auth/ ", "https://myria.example.com/auth")]
    [InlineData("localhost:5050",            "http://localhost:5050")]
    [InlineData("127.0.0.1:5050",            "http://127.0.0.1:5050")]
    [InlineData("http://myria.example.com",  "http://myria.example.com")]
    [InlineData("HTTPS://myria.example.com", "HTTPS://myria.example.com")]
    public void NormalizeAddress_AddsSchemeAndStripsTrailingSlash(string input, string expected)
        => Assert.Equal(expected, ServerApiService.NormalizeAddress(input));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ResolveAuthBaseUrl_EmptyMeansOfficialServer(string? input)
        => Assert.Equal(ServerApiService.DefaultAuthBaseUrl, ServerApiService.ResolveAuthBaseUrl(input));

    [Fact]
    public void OfficialServerIsCaOnly()
        => Assert.Contains(new Uri(ServerApiService.DefaultAuthBaseUrl).Host, ServerApiService.CaOnlyHosts);

    [Theory]
    [InlineData("", true)]
    [InlineData("myria.example.com", true)]
    [InlineData("localhost:5050", true)]
    [InlineData("ftp://myria.example.com", false)]
    [InlineData("my server", false)]
    [InlineData("https://", false)]
    public void IsValidAddress(string input, bool expected)
        => Assert.Equal(expected, ServerApiService.IsValidAddress(input));

    // ── Login / Register ──────────────────────────────────────────────────────

    [Fact]
    public async Task EveryRequest_SaysItIsMyriaWorld_AndItsVersion()
    {
        _handler.Respond(HttpStatusCode.OK, """{"token":"jwt-123","username":"Alice"}""");
        await ServerApiService.LoginAsync("alice", "secret");

        var req = Assert.Single(_handler.Requests);
        Assert.Equal("mono", Assert.Single(req.Headers.GetValues(ServerApiService.ClientKindHeader)));
        string version = Assert.Single(req.Headers.GetValues(ServerApiService.ClientVersionHeader));
        Assert.Matches(@"^\d+\.\d+\.\d+$", version);   // major.minor.patch, as the servers compare it
    }

    [Fact]
    public async Task UpgradeRequired_IsOutdated_WithTheServersExplanation()
    {
        _handler.Respond(HttpStatusCode.UpgradeRequired, "Your Myria World is out of date - this realm needs version 0.3.5 or newer.");

        Assert.Equal(AuthResult.Outdated, await ServerApiService.LoginAsync("alice", "secret"));
        Assert.False(ServerApiService.IsLoggedIn);
        Assert.Contains("0.3.5", ServerApiService.LastError);
    }

    [Fact]
    public async Task Login_Success_StoresTokenAndPostsCredentials()
    {
        _handler.Respond(HttpStatusCode.OK, """{"token":"jwt-123","username":"Alice","expiresAt":"2030-01-01T00:00:00Z"}""");

        var result = await ServerApiService.LoginAsync("alice", "secret");

        Assert.Equal(AuthResult.Success, result);
        Assert.True(ServerApiService.IsLoggedIn);
        Assert.Equal("jwt-123", ServerApiService.Token);
        Assert.Equal("Alice", ServerApiService.LastUsername); // server's canonical spelling wins

        var req = Assert.Single(_handler.Requests);
        Assert.Equal(HttpMethod.Post, req.Method);
        Assert.Equal("https://auth.example/api/auth/login", req.Uri);
        using var body = JsonDocument.Parse(req.Body);
        Assert.Equal("alice", body.RootElement.GetProperty("username").GetString());
        Assert.Equal("secret", body.RootElement.GetProperty("password").GetString());
    }

    [Fact]
    public async Task Token_IsNeverAttachedToAuthRequests_AndLogoutClearsSession()
    {
        await LogInAsync();
        _handler.Respond(HttpStatusCode.Unauthorized, "");
        await ServerApiService.LoginAsync("alice", "secret");

        Assert.All(_handler.Requests, r => Assert.Null(r.Authorization));

        ServerApiService.Logout();
        Assert.False(ServerApiService.IsLoggedIn);
        Assert.Null(ServerApiService.LastUsername);
    }

    [Fact]
    public async Task Register_Created_LogsIn()
    {
        _handler.Respond(HttpStatusCode.Created, """{"token":"jwt-new","username":"bob"}""");

        Assert.Equal(AuthResult.Success, await ServerApiService.RegisterAsync("bob", "password1"));
        Assert.Equal("https://auth.example/api/auth/register", _handler.Requests[0].Uri);
        Assert.Equal("jwt-new", ServerApiService.Token);
    }

    [Fact]
    public async Task Success_WithoutToken_IsServerError()
    {
        _handler.Respond(HttpStatusCode.OK, "{}");
        Assert.Equal(AuthResult.ServerError, await ServerApiService.LoginAsync("alice", "secret"));
        Assert.False(ServerApiService.IsLoggedIn);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, """{"message":"Invalid username or password."}""", AuthResult.InvalidCredentials)]
    [InlineData(HttpStatusCode.Conflict, """{"message":"Username already taken."}""", AuthResult.Conflict)]
    [InlineData(HttpStatusCode.TooManyRequests, """{"message":"Too many failed attempts."}""", AuthResult.TooManyAttempts)]
    [InlineData(HttpStatusCode.Forbidden, """{"code":"PasswordChangeRequired","message":"Change it."}""", AuthResult.PasswordChangeRequired)]
    [InlineData(HttpStatusCode.Forbidden, "", AuthResult.ServerError)]
    [InlineData(HttpStatusCode.InternalServerError, "boom", AuthResult.ServerError)]
    [InlineData(HttpStatusCode.NotFound, "<html>not json</html>", AuthResult.ServerError)]
    public async Task ErrorStatusCodes_MapToResults(HttpStatusCode status, string body, AuthResult expected)
    {
        _handler.Respond(status, body);

        Assert.Equal(expected, await ServerApiService.LoginAsync("alice", "secret"));
        Assert.False(ServerApiService.IsLoggedIn);
        if (expected == AuthResult.ServerError)
            Assert.StartsWith($"HTTP {(int)status}", ServerApiService.LastError);
    }

    [Fact]
    public async Task ValidationError_ExposesFirstFieldMessage()
    {
        _handler.Respond(HttpStatusCode.BadRequest,
            """{"title":"One or more validation errors occurred.","errors":{"Password":["The field Password must be a string with a minimum length of 8."]}}""");

        Assert.Equal(AuthResult.ValidationError, await ServerApiService.RegisterAsync("bob", "short"));
        Assert.Equal("The field Password must be a string with a minimum length of 8.", ServerApiService.LastError);
    }

    [Fact]
    public async Task TransportFailure_IsServerErrorWithMessage()
    {
        _handler.Throw(new HttpRequestException("No such host is known."));

        Assert.Equal(AuthResult.ServerError, await ServerApiService.LoginAsync("alice", "secret"));
        Assert.Equal("No such host is known.", ServerApiService.LastError);
    }

    [Fact]
    public async Task FailedLogin_DoesNotDropAnExistingSession()
    {
        _handler.Respond(HttpStatusCode.OK, """{"token":"jwt-123","username":"alice"}""");
        await ServerApiService.LoginAsync("alice", "secret");
        _handler.Respond(HttpStatusCode.Unauthorized, "");
        await ServerApiService.LoginAsync("alice", "wrong");

        Assert.Equal("jwt-123", ServerApiService.Token);
    }

    // ── Realms (SV3) ──────────────────────────────────────────────────────────

    private const string RealmDirectory = """
        [
          {"id":"luria",  "name":"Luria",  "url":"https://luria.example/"},
          {"id":"xervur", "name":"Xervur", "url":"https://xervur.example"},
          {"id":"dead",   "name":"Dead",   "url":"https://dead.example"},
          {"id":"bad",    "name":"Bad",    "url":"not a url"},
          {"id":"ftp",    "name":"Ftp",    "url":"ftp://ftp.example"},
          {"id":"plain",  "name":"",       "url":"http://plain.example"}
        ]
        """;

    [Fact]
    public async Task GetRealms_MergesDirectoryWithEachRealmsStatus()
    {
        await LogInAsync();
        _handler.Route("https://auth.example/api/realms?client=mono", HttpStatusCode.OK, RealmDirectory);
        _handler.Route("https://luria.example/api/status", HttpStatusCode.OK, """{"playerCount":42}""");
        _handler.Route("https://xervur.example/api/status", HttpStatusCode.OK, """{"playerCount":0}""");
        _handler.Route("https://dead.example/api/status", new HttpRequestException("refused"));
        _handler.Route("http://plain.example/api/status", HttpStatusCode.ServiceUnavailable, "");

        var realms = await ServerApiService.GetRealmsAsync();

        Assert.NotNull(realms);
        Assert.Equal(["luria", "xervur", "dead", "plain"], realms.Select(r => r.Id)); // directory order, junk URLs dropped

        var luria = realms[0];
        Assert.Equal("https://luria.example", luria.Url); // trailing slash trimmed
        Assert.True(luria.IsOnline);
        Assert.Equal(42, luria.PlayerCount);
        Assert.Equal(RealmPopulation.Medium, luria.Population);

        Assert.Equal(RealmPopulation.Empty, realms[1].Population);
        Assert.Equal(RealmPopulation.Offline, realms[2].Population); // unreachable realm doesn't fail the list
        Assert.Equal(RealmPopulation.Offline, realms[3].Population);
        Assert.Equal("plain", realms[3].Name);                       // empty name falls back to id
        Assert.False(realms[3].IsSecure);

        // Anonymous: the token must not leak to every listed realm.
        Assert.All(_handler.Requests, r => Assert.Null(r.Authorization));
    }

    [Fact]
    public async Task GetRealms_DirectoryFailure_ReturnsNullNotEmpty()
    {
        _handler.Route("https://auth.example/api/realms?client=mono", HttpStatusCode.InternalServerError, "");
        Assert.Null(await ServerApiService.GetRealmsAsync());
        Assert.StartsWith("HTTP 500", ServerApiService.LastError);

        _handler.Route("https://auth.example/api/realms?client=mono", new HttpRequestException("No such host is known."));
        Assert.Null(await ServerApiService.GetRealmsAsync());
        Assert.Equal("No such host is known.", ServerApiService.LastError);
    }

    [Fact]
    public async Task GetRealms_EmptyDirectory_IsEmptyList()
    {
        _handler.Route("https://auth.example/api/realms?client=mono", HttpStatusCode.OK, "[]");
        Assert.Empty((await ServerApiService.GetRealmsAsync())!);
    }

    [Theory]
    [InlineData(0,   false, RealmPopulation.Offline)]
    [InlineData(0,   true,  RealmPopulation.Empty)]
    [InlineData(1,   true,  RealmPopulation.Low)]
    [InlineData(20,  true,  RealmPopulation.Low)]
    [InlineData(21,  true,  RealmPopulation.Medium)]
    [InlineData(100, true,  RealmPopulation.Medium)]
    [InlineData(101, true,  RealmPopulation.High)]
    public void Population_UsesWpfBuckets(int players, bool online, RealmPopulation expected)
        => Assert.Equal(expected, new RealmInfo("r", "R", "https://r.example", online, players).Population);

    [Theory]
    [InlineData("https://realm.example", true)]
    [InlineData("http://localhost:5001", true)]
    [InlineData("http://127.0.0.1:5001", true)]
    [InlineData("http://realm.example", false)]
    [InlineData("not a url", false)]
    public void IsSafeForToken(string url, bool expected)
        => Assert.Equal(expected, ServerApiService.IsSafeForToken(url));

    [Fact]
    public async Task JoinRealm_Success_SendsTokenToThatRealmOnly_AndStoresCharacters()
    {
        await LogInAsync();
        _handler.Route("https://luria.example/api/characters", HttpStatusCode.OK, """[{"name":"Aria","race":"Elf","class":"Archer","level":3},{"name":"Borin","race":"Rotuka","class":"Knight","level":1}]""");
        var luria = new RealmInfo("luria", "Luria", "https://luria.example", true, 3);

        Assert.Equal(RealmJoinResult.Success, await ServerApiService.JoinRealmAsync(luria));

        var req = _handler.Requests.Last();
        Assert.Equal("https://luria.example/api/characters", req.Uri);
        Assert.Equal("Bearer jwt-123", req.Authorization);
        Assert.Equal(luria, ServerApiService.CurrentRealm);
        Assert.Equal(["Aria", "Borin"], ServerApiService.CharacterNames);
    }

    [Fact]
    public async Task JoinRealm_InsecureRemoteRealm_IsRefusedWithoutSendingAnything()
    {
        await LogInAsync();
        int before = _handler.Requests.Count;

        var result = await ServerApiService.JoinRealmAsync(new RealmInfo("p", "Plain", "http://realm.example", true, 0));

        Assert.Equal(RealmJoinResult.Insecure, result);
        Assert.Equal(before, _handler.Requests.Count);
        Assert.Null(ServerApiService.CurrentRealm);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, RealmJoinResult.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden, RealmJoinResult.Unauthorized)]
    [InlineData(HttpStatusCode.InternalServerError, RealmJoinResult.ServerError)]
    public async Task JoinRealm_Failure_KeepsPreviousRealm(HttpStatusCode status, RealmJoinResult expected)
    {
        await LogInAsync();
        var luria = new RealmInfo("luria", "Luria", "https://luria.example", true, 3);
        _handler.Route("https://luria.example/api/characters", HttpStatusCode.OK, """[{"name":"Aria","race":"Elf","class":"Archer","level":3}]""");
        await ServerApiService.JoinRealmAsync(luria);

        _handler.Route("https://xervur.example/api/characters", status, "");
        var result = await ServerApiService.JoinRealmAsync(new RealmInfo("xervur", "Xervur", "https://xervur.example", true, 3));

        Assert.Equal(expected, result);
        Assert.Equal(luria, ServerApiService.CurrentRealm);
        Assert.Equal(["Aria"], ServerApiService.CharacterNames);
    }

    [Fact]
    public async Task JoinRealm_NotLoggedIn_IsUnauthorized()
        => Assert.Equal(RealmJoinResult.Unauthorized,
            await ServerApiService.JoinRealmAsync(new RealmInfo("l", "L", "https://l.example", true, 0)));

    [Fact]
    public async Task LoggingOutOrInAgain_ForgetsTheJoinedRealm()
    {
        await LogInAsync();
        _handler.Route("https://luria.example/api/characters", HttpStatusCode.OK, """[{"name":"Aria","race":"Elf","class":"Archer","level":3}]""");
        await ServerApiService.JoinRealmAsync(new RealmInfo("luria", "Luria", "https://luria.example", true, 3));

        await LogInAsync();
        Assert.Null(ServerApiService.CurrentRealm);
        Assert.Empty(ServerApiService.CharacterNames);
    }

    [Fact]
    public async Task JoinRealm_KeepsTheCharacterSummaries()
    {
        await JoinLuriaAsync();
        Assert.Equal([new RealmCharacter("Aria", "Elf", "Archer", 3)], ServerApiService.Characters);
    }

    // ── Characters on the joined Mono realm (P1) ──────────────────────────────

    [Fact]
    public async Task CreateCharacter_SendsOnlyNameRaceClass_AndAddsItToTheList()
    {
        await JoinLuriaAsync();
        _handler.Route("https://luria.example/api/characters", HttpStatusCode.Created,
            """{"name":"Borin","race":"Rotuka","class":"Knight","level":1}""");

        Assert.Equal(RealmCallResult.Success, await ServerApiService.CreateCharacterAsync("Borin", "Rotuka", "Knight"));

        var req = _handler.Requests.Last();
        Assert.Equal(HttpMethod.Post, req.Method);
        Assert.Equal("Bearer jwt-123", req.Authorization);
        using var body = JsonDocument.Parse(req.Body);
        Assert.Equal(["name", "race", "class"], body.RootElement.EnumerateObject().Select(p => p.Name));
        Assert.Equal(["Aria", "Borin"], ServerApiService.CharacterNames);
    }

    [Theory]
    [InlineData(HttpStatusCode.Conflict, """{"code":"name_taken","message":"That character name is already taken."}""",
        RealmCallResult.Refused, "name_taken")]
    [InlineData(HttpStatusCode.BadRequest, """{"code":"class_invalid","message":"nope"}""", RealmCallResult.Refused, "class_invalid")]
    [InlineData(HttpStatusCode.Forbidden, """{"code":"AccountBanned","message":"banned"}""", RealmCallResult.Banned, "AccountBanned")]
    [InlineData(HttpStatusCode.InternalServerError, "", RealmCallResult.ServerError, null)]
    public async Task CreateCharacter_Refused_ReportsTheRealmsCode(HttpStatusCode status, string body,
        RealmCallResult expected, string? code)
    {
        await JoinLuriaAsync();
        _handler.Route("https://luria.example/api/characters", status, body);

        Assert.Equal(expected, await ServerApiService.CreateCharacterAsync("Aria", "Elf", "Archer"));
        Assert.Equal(code, ServerApiService.LastErrorCode);
        Assert.NotNull(ServerApiService.LastError);
        Assert.Equal(["Aria"], ServerApiService.CharacterNames);
    }

    [Fact]
    public async Task DeleteCharacter_RemovesItFromTheList()
    {
        await JoinLuriaAsync();
        _handler.Route("https://luria.example/api/characters/Aria", HttpStatusCode.NoContent, "");

        Assert.Equal(RealmCallResult.Success, await ServerApiService.DeleteCharacterAsync("Aria"));
        Assert.Equal(HttpMethod.Delete, _handler.Requests.Last().Method);
        Assert.Empty(ServerApiService.Characters);
    }

    [Fact]
    public async Task LoadCharacterJson_ReturnsTheRealmsDocument_OrNull()
    {
        await JoinLuriaAsync();
        _handler.Route("https://luria.example/api/characters/Aria", HttpStatusCode.OK, """{"Name":"Aria"}""");
        Assert.Equal("""{"Name":"Aria"}""", await ServerApiService.LoadCharacterJsonAsync("Aria"));

        _handler.Route("https://luria.example/api/characters/Aria", HttpStatusCode.NotFound, "");
        Assert.Null(await ServerApiService.LoadCharacterJsonAsync("Aria"));
    }

    [Fact]
    public async Task CharacterCalls_WithoutAJoinedRealm_SendNothing()
    {
        await LogInAsync();
        int before = _handler.Requests.Count;
        Assert.Equal(RealmCallResult.Unauthorized, await ServerApiService.CreateCharacterAsync("Aria", "Elf", "Archer"));
        Assert.Equal(before, _handler.Requests.Count);
    }

    private async Task JoinLuriaAsync()
    {
        await LogInAsync();
        _handler.Route("https://luria.example/api/characters", HttpStatusCode.OK,
            """[{"name":"Aria","race":"Elf","class":"Archer","level":3}]""");
        Assert.Equal(RealmJoinResult.Success,
            await ServerApiService.JoinRealmAsync(new RealmInfo("luria", "Luria", "https://luria.example", true, 3)));
    }

    private async Task LogInAsync()
    {
        _handler.Route("https://auth.example/api/auth/login", HttpStatusCode.OK, """{"token":"jwt-123","username":"alice"}""");
        Assert.Equal(AuthResult.Success, await ServerApiService.LoginAsync("alice", "secret"));
    }

    // ── Stub transport ────────────────────────────────────────────────────────

    private sealed record CapturedRequest(HttpMethod Method, string Uri, string Body, string? Authorization,
                                          System.Net.Http.Headers.HttpRequestHeaders Headers);

    /// <summary>Answers per exact URL via <see cref="Route"/>, otherwise with the
    /// <see cref="Respond"/>/<see cref="Throw"/> default.</summary>
    private sealed class StubHandler : HttpMessageHandler
    {
        private HttpStatusCode _status = HttpStatusCode.OK;
        private string _body = "";
        private Exception? _throw;
        private readonly Dictionary<string, (HttpStatusCode Status, string Body, Exception? Throw)> _routes = new();

        public List<CapturedRequest> Requests { get; } = new();

        public void Respond(HttpStatusCode status, string body) { _status = status; _body = body; _throw = null; }
        public void Throw(Exception ex) => _throw = ex;
        public void Route(string url, HttpStatusCode status, string body) => _routes[url] = (status, body, null);
        public void Route(string url, Exception ex) => _routes[url] = (default, "", ex);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            string url = request.RequestUri!.ToString();
            string body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            lock (Requests)
                Requests.Add(new CapturedRequest(request.Method, url, body, request.Headers.Authorization?.ToString(), request.Headers));

            var (status, respBody, ex) = _routes.TryGetValue(url, out var route) ? route : (_status, _body, _throw);
            if (ex is not null) throw ex;
            return new HttpResponseMessage(status)
            {
                Content = new StringContent(respBody, Encoding.UTF8, "application/json"),
                ReasonPhrase = status.ToString(),
            };
        }
    }
}
