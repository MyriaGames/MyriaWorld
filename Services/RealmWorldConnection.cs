using System.Net.Security;
using System.Security.Cryptography;
using Microsoft.AspNetCore.SignalR.Client;
using Myria.Lib.Core.Utils;
using Myria.Mono.Lib.Net;

namespace Myria.Mono.Services;

/// <summary>A character that has entered the joined realm's world: the open game connection and
/// the realm's answer (the character, where it stands, the time of day).</summary>
public sealed record OnlineSession(HubConnection Connection, EnterWorldResult Entered, string CharacterName);

/// <summary>Outcome of <see cref="RealmWorldConnection.EnterAsync"/>: a session, or why not.</summary>
public sealed record EnterOutcome(OnlineSession? Session, string? Error)
{
    public bool Ok => Session is not null;
}

/// <summary>
/// Opens the game connection (P2) to <see cref="ServerApiService.CurrentRealm"/> with the login
/// token, and enters the world with one character. Certificates are checked with the same
/// trust-on-first-use policy as every other realm call, WebSockets included.
/// </summary>
public static class RealmWorldConnection
{
    /// <summary>Error codes besides <see cref="EnterWorldErrors"/>'.</summary>
    public const string NotConnected = "not_connected";
    public const string Unreachable  = "unreachable";
    /// <summary>The realm refuses this client version (426).</summary>
    public const string Outdated     = "outdated";

    public static async Task<EnterOutcome> EnterAsync(string characterName)
    {
        if (ServerApiService.Token is not { } token || ServerApiService.CurrentRealm is not { } realm
            || !ServerApiService.IsSafeForToken(realm.Url))
            return new EnterOutcome(null, NotConnected);

        var uri = new Uri(realm.Url.TrimEnd('/') + WorldHubNames.Path);
        var connection = new HubConnectionBuilder()
            .WithUrl(uri, o =>
            {
                o.AccessTokenProvider = () => Task.FromResult<string?>(token);
                ServerApiService.AddClientHeaders(o.Headers);
                o.HttpMessageHandlerFactory = _ => ServerApiService.CreateHttpMessageHandler();
                o.WebSocketConfiguration = ws => ws.RemoteCertificateValidationCallback = (_, cert, _, errors) =>
                    TrustedServerCertStore.IsAcceptable(uri.Authority, uri.Host,
                        cert?.GetCertHashString(HashAlgorithmName.SHA256), errors, ServerApiService.CaOnlyHosts);
            })
            .Build();

        try
        {
            await connection.StartAsync();
            var entered = await connection.InvokeAsync<EnterWorldResult>(WorldHubNames.EnterWorld, characterName);
            if (entered.Ok) return new EnterOutcome(new OnlineSession(connection, entered, characterName), null);
            await connection.DisposeAsync();
            return new EnterOutcome(null, entered.Error);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.UpgradeRequired)
        {
            await connection.DisposeAsync();
            return new EnterOutcome(null, Outdated);
        }
        catch (Exception ex)
        {
            CrashLogService.Write("RealmWorldConnection: entering the world", ex);
            await connection.DisposeAsync();
            return new EnterOutcome(null, Unreachable);
        }
    }
}
