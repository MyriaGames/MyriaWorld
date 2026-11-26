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
    public async Task Login_Success_SendsBearerTokenOnLaterRequests_UntilLogout()
    {
        _handler.Respond(HttpStatusCode.OK, """{"token":"jwt-123","username":"alice"}""");
        await ServerApiService.LoginAsync("alice", "secret");
        _handler.Respond(HttpStatusCode.Unauthorized, "");
        await ServerApiService.LoginAsync("alice", "secret");

        Assert.Null(_handler.Requests[0].Authorization);
        Assert.Equal("Bearer jwt-123", _handler.Requests[1].Authorization);

        ServerApiService.Logout();
        Assert.False(ServerApiService.IsLoggedIn);
        Assert.Null(ServerApiService.LastUsername);

        await ServerApiService.LoginAsync("alice", "secret");
        Assert.Null(_handler.Requests[2].Authorization);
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

    // ── Stub transport ────────────────────────────────────────────────────────

    private sealed record CapturedRequest(HttpMethod Method, string Uri, string Body, string? Authorization);

    private sealed class StubHandler : HttpMessageHandler
    {
        private HttpStatusCode _status = HttpStatusCode.OK;
        private string _body = "";
        private Exception? _throw;

        public List<CapturedRequest> Requests { get; } = new();

        public void Respond(HttpStatusCode status, string body) { _status = status; _body = body; _throw = null; }
        public void Throw(Exception ex) => _throw = ex;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            string body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            Requests.Add(new CapturedRequest(request.Method, request.RequestUri!.ToString(), body,
                request.Headers.Authorization?.ToString()));

            if (_throw is not null) throw _throw;
            return new HttpResponseMessage(_status)
            {
                Content = new StringContent(_body, Encoding.UTF8, "application/json"),
                ReasonPhrase = _status.ToString(),
            };
        }
    }
}
