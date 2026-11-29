// End-to-end smoke run (run-smoke.ps1 starts the servers): two scripted players against a real Auth
// (v0.3) and Mono realm, through the Mono client's own login / realm list / join / create / enter
// code, then chat, parties, trading, friends, guilds and shops. Args: [authUrl] [realmUrl] [realmId].
using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR.Client;
using Myria.Lib.Core.Entities.Characters;
using Myria.Lib.Core.Services;
using Myria.Mono.Lib.Characters;
using Myria.Mono.Lib.Net;
using Myria.Mono.Services;

int failures = 0;
void Check(bool ok, string what) { Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {what}"); if (!ok) failures++; }

Directory.SetCurrentDirectory(AppContext.BaseDirectory);
GameService.InitializeGame();   // race/class data, to pick a valid pair like the creation screen
var (race, cls) = RaceProfile.All.Keys.SelectMany(r => ClassProfile.All.Keys.Select(c => (r, c)))
                                .First(p => CharacterCreation.IsSelectableClass(p.r, p.c));

ServerApiService.AuthBaseUrl = args.Length > 0 ? args[0] : "http://localhost:5150";
string realmUrl = args.Length > 1 ? args[1] : "http://localhost:5151";
string realmId  = args.Length > 2 ? args[2] : "mono-smoke";
string suffix = Guid.NewGuid().ToString("N")[..6];

async Task<(Player P, string Name)> Join(string user, string charName)
{
    var reg = await ServerApiService.RegisterAsync(user, "Smoke-Test-Pass-42!");
    Check(reg == AuthResult.Success, $"{user}: register ({reg} {ServerApiService.LastError})");
    if (reg != AuthResult.Success)
        Check(await ServerApiService.LoginAsync(user, "Smoke-Test-Pass-42!") == AuthResult.Success, $"{user}: login");
    var realms = await ServerApiService.GetRealmsAsync();
    var realm = realms?.FirstOrDefault(r => r.Id == realmId);
    Check(realm is { IsOnline: true }, $"{user}: realm list shows {realmId} online ({realms?.Count} realms, {ServerApiService.LastError})");
    var joined = await ServerApiService.JoinRealmAsync(realm!);
    Check(joined == RealmJoinResult.Success, $"{user}: join realm ({joined})");
    var created = await ServerApiService.CreateCharacterAsync(charName, race, cls);
    Check(created == RealmCallResult.Success, $"{user}: create {charName} ({race}/{cls}) ({created} {ServerApiService.LastError})");
    var json = await ServerApiService.LoadCharacterJsonAsync(charName);
    Check(json is not null && CharacterJson.Deserialize(json)?.Name == charName, $"{user}: load character json");
    var outcome = await RealmWorldConnection.EnterAsync(charName);
    Check(outcome.Session is not null, $"{user}: enter the world ({outcome.Error})");
    return (new Player(outcome.Session!), charName);
}

var (bob, bobName) = await Join($"smokebob{suffix}", $"Brom{suffix}");
var (alice, aliceName) = await Join($"smokealice{suffix}", $"Aria{suffix}");

try
{
    var e = alice.Session.Entered; var face = Myria.Mono.Lib.Navigation.WorldData.LoadNavMesh().FindFaceIndex(new System.Numerics.Vector2(e.X, e.Z));
    Check(e.Ok && face >= 0, $"entry places the character on the map ({e.X:0.#}, {e.Z:0.#}), face {face}, start room {CharacterJson.Deserialize(e.CharacterJson!)?.CurrentRoomId}");
    var snap = await alice.Wait(alice.Snapshots, s => s.Players.Any(p => p.Name == bobName));
    Check(snap is not null, "Alice's snapshots show Bob nearby");

    await alice.C.InvokeAsync(WorldHubNames.SendChat, ChatChannels.Say, "hello from the smoke run", null);
    Check(await bob.Wait(bob.Chat, l => l.Channel == ChatChannels.Say && l.From == aliceName) is not null, "say chat reaches Bob");
    await bob.C.InvokeAsync(WorldHubNames.SendChat, ChatChannels.Whisper, "psst", aliceName);
    Check(await alice.Wait(alice.Chat, l => l.Channel == ChatChannels.Whisper) is not null, "whisper reaches Alice");

    await alice.C.InvokeAsync(WorldHubNames.InviteToParty, bobName);
    Check(await bob.Wait(bob.Invites, _ => true) == aliceName, "party invite arrives");
    await bob.C.InvokeAsync(WorldHubNames.AcceptPartyInvite);
    Check(await alice.Wait(alice.Snapshots, s => s.Party is { Members.Count: 2 }) is not null, "party shows in snapshots");
    await alice.C.InvokeAsync(WorldHubNames.SendChat, ChatChannels.Party, "party line", null);
    Check(await bob.Wait(bob.Chat, l => l.Channel == ChatChannels.Party) is not null, "party chat");

    await alice.C.InvokeAsync(WorldHubNames.ProposeTrade, bobName);
    Check(await bob.Wait(bob.TradeInvites, _ => true) == aliceName, "trade proposal arrives");
    await bob.C.InvokeAsync(WorldHubNames.AcceptTrade);
    Check(await alice.Wait(alice.Trades, t => t is not null) is not null, "trade window opens");
    await alice.C.InvokeAsync(WorldHubNames.CancelTrade);
    Check(await bob.Wait(bob.Trades, t => t is null, allowNull: true) is null && bob.SawNullTrade, "trade cancel closes both windows");

    await alice.C.InvokeAsync(WorldHubNames.RequestFriend, bobName);
    Check(await bob.Wait(bob.Friends, f => f.Incoming.Contains(aliceName)) is not null, "friend request arrives");
    await bob.C.InvokeAsync(WorldHubNames.AcceptFriend, aliceName);
    Check(await alice.Wait(alice.Friends, f => f.Friends.Any(x => x.Name == bobName && x.Online)) is not null, "friends, online");

    string tag = "S" + suffix[..3].ToUpperInvariant();
    await alice.C.InvokeAsync(WorldHubNames.CreateGuild, tag, $"Smoke Guild {suffix}");
    Check(await alice.Wait(alice.Guilds, g => g.Guild?.Tag == tag) is not null, "guild created");
    await alice.C.InvokeAsync(WorldHubNames.InviteToGuild, bobName);
    var inv = await bob.Wait(bob.Guilds, g => g.Invites.Count > 0);
    Check(inv is not null, "guild invite arrives");
    if (inv is not null) await bob.C.InvokeAsync(WorldHubNames.AcceptGuildInvite, inv.Invites[0].Id);
    Check(await alice.Wait(alice.Guilds, g => g.Guild?.Members.Count == 2) is not null, "guild has two members");
    Check(await alice.Wait(alice.Snapshots, s => s.Players.Any(p => p.Name == bobName && p.GuildTag == tag)) is not null, "guild tag in snapshots");

    await alice.C.InvokeAsync(WorldHubNames.OpenShop);
    var shopAnswer = await alice.Wait(alice.Chat, l => l.Code is ChatCodes.ShopOpened or ChatCodes.ShopRefused);
    Check(shopAnswer is not null, $"shop request answered ({shopAnswer?.Code} {string.Join(",", shopAnswer?.Args ?? [])})");

    Check(await RealmPlayers(realmUrl) == 2, "realm status counts two players");
}
finally
{
    await alice.C.InvokeAsync(WorldHubNames.LeaveWorld);
    await bob.C.InvokeAsync(WorldHubNames.LeaveWorld);
    await alice.C.DisposeAsync();
    await bob.C.DisposeAsync();
}
Check(await RealmPlayers(realmUrl) == 0, "both left; the realm is empty");
Console.WriteLine(failures == 0 ? "SMOKE OK" : $"SMOKE FAILED: {failures}");
return failures == 0 ? 0 : 1;

static async Task<int> RealmPlayers(string realmUrl)
{
    using var http = new HttpClient();
    var json = await http.GetStringAsync($"{realmUrl}/api/status");
    return System.Text.Json.JsonDocument.Parse(json).RootElement.GetProperty("playerCount").GetInt32();
}

sealed class Player
{
    public OnlineSession Session { get; }
    public HubConnection C => Session.Connection;
    public ConcurrentQueue<WorldSnapshot> Snapshots { get; } = new();
    public ConcurrentQueue<ChatLine> Chat { get; } = new();
    public ConcurrentQueue<string> Invites { get; } = new();
    public ConcurrentQueue<string> TradeInvites { get; } = new();
    public ConcurrentQueue<TradeState?> Trades { get; } = new();
    public ConcurrentQueue<FriendsInfo> Friends { get; } = new();
    public ConcurrentQueue<GuildInfo> Guilds { get; } = new();
    public bool SawNullTrade { get; private set; }

    public Player(OnlineSession s)
    {
        Session = s;
        C.On<WorldSnapshot>(WorldHubNames.Snapshot, x => Snapshots.Enqueue(x));
        C.On<ChatLine>(WorldHubNames.Chat, x => Chat.Enqueue(x));
        C.On<string>(WorldHubNames.PartyInvite, x => Invites.Enqueue(x));
        C.On<string>(WorldHubNames.TradeInvite, x => TradeInvites.Enqueue(x));
        C.On<TradeState?>(WorldHubNames.Trade, x => Trades.Enqueue(x));
        C.On<FriendsInfo>(WorldHubNames.Friends, x => Friends.Enqueue(x));
        C.On<GuildInfo>(WorldHubNames.Guild, x => Guilds.Enqueue(x));
    }

    public async Task<T?> Wait<T>(ConcurrentQueue<T> q, Func<T, bool> match, bool allowNull = false)
    {
        var until = DateTime.UtcNow.AddSeconds(6);
        while (DateTime.UtcNow < until)
        {
            while (q.TryDequeue(out var x))
            {
                if (x is null && typeof(T) == typeof(TradeState)) SawNullTrade = true;
                if (match(x)) return x;
            }
            await Task.Delay(25);
        }
        return default;
    }
}
