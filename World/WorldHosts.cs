using System.Collections.Concurrent;
using System.Numerics;
using Microsoft.AspNetCore.SignalR.Client;
using Myria.Lib.Core.Entities.Characters;
using Myria.Lib.Core.Entities.Maps;
using Myria.Lib.Core.Entities.Monsters;
using Myria.Lib.Core.Entities.Skills;
using Myria.Mono.Lib.Actions;
using Myria.Mono.Lib.Monsters;
using Myria.Mono.Lib.Navigation;
using Myria.Mono.Lib.Net;
using Myria.Mono.Lib.Simulation;
using Myria.Mono.Services;

namespace Myria.Mono.World;

/// <summary>
/// What <see cref="Screens.WorldScreen"/> plays through (option A): the world simulation's host.
/// Offline it's <see cref="LocalWorldHost"/>, the shared <see cref="WorldSim"/> running in-process;
/// online it's <see cref="RemoteWorldHost"/>, which sends intents to the Mono realm and mirrors its
/// world. The screen sends intents, reads <see cref="Player"/> and monsters, and presents
/// <see cref="DrainEvents"/>; it doesn't know which one it has.
/// </summary>
public interface IWorldHost : IDisposable
{
    SimPlayer Player { get; }
    bool IsOnline { get; }
    /// <summary>The world's clock online (the realm's); null offline, where the screen runs its own.</summary>
    WorldClock? Clock { get; }
    IReadOnlyList<Waypoint> Waypoints { get; }

    IReadOnlyList<SimMonster> MonstersOnFace(int face);
    /// <summary>The other players nearby (online only; offline the world is yours alone).</summary>
    IReadOnlyList<RemotePlayer> OtherPlayers { get; }
    void SetMoveDirection(Vector2 direction);
    void SetTarget(SimMonster? target);
    void StartAutoAttack();
    void StopAutoAttack();
    /// <summary>Online the realm answers later: refusals arrive as <see cref="SkillRefusedEvent"/>.</summary>
    SkillUse UseSkill(Skill skill);
    /// <summary>Online the realm answers later: refusals arrive as <see cref="TravelRefusedEvent"/>.</summary>
    TravelResult TravelTo(int roomId);
    /// <summary>Respawn a dead player at its nearest discovered waypoint.</summary>
    void Respawn();
    /// <summary>Where the player's own loot lies on the ground (items that didn't fit the bags).</summary>
    IReadOnlyList<Vector2> LootSpots { get; }
    /// <summary>Picks up the player's loot within <see cref="WorldSim.PickupRange"/> (the sim's rule;
    /// the realm's online, which also answers with the changed character).</summary>
    Task<PickupResult> PickUpLootAsync();
    void Tick(float dt);
    IReadOnlyList<SimEvent> DrainEvents();
}

/// <summary>Offline play: the shared simulation, in-process, with the local player as its only player.</summary>
public sealed class LocalWorldHost : IWorldHost
{
    private readonly WorldSim _sim;
    private readonly int _id;

    public LocalWorldHost(WorldSim sim, int playerId, Character character, Vector2 start, IEnumerable<int> discoveredWaypoints)
    {
        _sim = sim;
        _id  = playerId;
        Player = sim.AddPlayer(playerId, character, start, discoveredWaypoints);
    }

    public SimPlayer Player { get; }
    public bool IsOnline => false;
    public WorldClock? Clock => null;
    public IReadOnlyList<Waypoint> Waypoints => _sim.WorldWaypoints;

    public IReadOnlyList<SimMonster> MonstersOnFace(int face) => _sim.MonstersOnFace(face);
    public IReadOnlyList<RemotePlayer> OtherPlayers => [];
    public void SetMoveDirection(Vector2 direction) => _sim.SetMoveDirection(_id, direction);
    public void SetTarget(SimMonster? target) => _sim.SetTarget(_id, target);
    public void StartAutoAttack() => _sim.StartAutoAttack(_id);
    public void StopAutoAttack() => _sim.StopAutoAttack(_id);
    public SkillUse UseSkill(Skill skill) => _sim.UseSkill(_id, skill);
    public TravelResult TravelTo(int roomId) => _sim.TravelTo(_id, roomId);
    public void Respawn() => _sim.RespawnAtNearestWaypoint(_id);
    public IReadOnlyList<Vector2> LootSpots => _sim.DropsOf(_id).Select(d => d.Position).ToList();
    public Task<PickupResult> PickUpLootAsync() => Task.FromResult(_sim.PickUpLoot(_id));
    public void Tick(float dt) => _sim.Tick(dt);
    public IReadOnlyList<SimEvent> DrainEvents() => _sim.DrainEvents();
    public void Dispose() { }
}

/// <summary>
/// Online play (P2): the Mono realm runs the world. Intents go over the game connection; what the
/// realm sends is queued from SignalR's threads and applied to a <see cref="WorldReplica"/> on the
/// game thread in <see cref="Tick"/>. The world never pauses here (user decision 2026-11-28).
/// </summary>
public sealed class RemoteWorldHost : IWorldHost
{
    private readonly HubConnection _hub;
    private readonly WorldReplica _replica;
    private readonly ConcurrentQueue<Action> _inbox = new();
    private readonly List<IDisposable> _subscriptions = new();
    private bool _disposed;

    public RemoteWorldHost(OnlineSession session, NavMesh mesh, Character character, int playerId,
                           Func<int, Room?> roomById, Func<Character, Room, bool> canEnter, Func<int, Monster?> monsterTemplate)
    {
        _hub = session.Connection;
        var e = session.Entered;
        _replica = new WorldReplica(mesh, roomById, canEnter, monsterTemplate, Myria.Mono.Lib.Navigation.Waypoints.Build(mesh),
            playerId, character, new Vector2(e.X, e.Z), e.TimeOfDay);

        _subscriptions.Add(_hub.On<WorldSnapshot>(WorldHubNames.Snapshot, s => _inbox.Enqueue(() => _replica.ApplySnapshot(s))));
        _subscriptions.Add(_hub.On<NetEvent[]>(WorldHubNames.Events, evs => _inbox.Enqueue(() => _replica.ApplyEvents(evs))));
        _subscriptions.Add(_hub.On<string>(WorldHubNames.Character, json => _inbox.Enqueue(() => _replica.ApplyCharacter(json))));
        _subscriptions.Add(_hub.On<string>(WorldHubNames.Kicked, reason =>
            _inbox.Enqueue(() => _replica.AddLocalEvent(new DisconnectedEvent(playerId, reason)))));
        _subscriptions.Add(_hub.On<ChatLine>(WorldHubNames.Chat, line => _inbox.Enqueue(() => _chat.Add(line))));
        _subscriptions.Add(_hub.On<string>(WorldHubNames.PartyInvite, from => _inbox.Enqueue(() => PendingInvite = from)));
        _subscriptions.Add(_hub.On<string>(WorldHubNames.TradeInvite, from => _inbox.Enqueue(() => PendingTrade = from)));
        _subscriptions.Add(_hub.On<TradeState?>(WorldHubNames.Trade, state => _inbox.Enqueue(() => Trade = state)));
        _subscriptions.Add(_hub.On<ShopState?>(WorldHubNames.MyShop, state => _inbox.Enqueue(() => MyShop = state)));
        _subscriptions.Add(_hub.On<ShopView?>(WorldHubNames.ShopView, view => _inbox.Enqueue(() => ShopView = view)));
        _subscriptions.Add(_hub.On<GuildInfo>(WorldHubNames.Guild, info => _inbox.Enqueue(() => Guild = info)));
        _subscriptions.Add(_hub.On<FriendsInfo>(WorldHubNames.Friends, info => _inbox.Enqueue(() => Friends = info)));
        _hub.Closed += OnClosed;
    }

    private Task OnClosed(Exception? _)
    {
        if (!_disposed) _inbox.Enqueue(() => _replica.AddLocalEvent(new DisconnectedEvent(_replica.Player.Id, null)));
        return Task.CompletedTask;
    }

    public SimPlayer Player => _replica.Player;
    public bool IsOnline => true;
    public WorldClock? Clock => _replica.Clock;
    public IReadOnlyList<Waypoint> Waypoints => _replica.Waypoints;

    public IReadOnlyList<SimMonster> MonstersOnFace(int face) => _replica.MonstersOnFace(face);
    public IReadOnlyList<RemotePlayer> OtherPlayers => _replica.OtherPlayers;

    public void SetMoveDirection(Vector2 direction)
    {
        if (_replica.SetMoveDirection(direction) is { } input) Send(WorldHubNames.Input, input);
    }

    public void SetTarget(SimMonster? target)
    {
        _replica.SetTarget(target);
        Send(WorldHubNames.SetTarget, target?.Id);
    }

    public void StartAutoAttack() => Send(WorldHubNames.StartAutoAttack);   // the next snapshot shows it
    public void StopAutoAttack()  => Send(WorldHubNames.StopAutoAttack);

    public SkillUse UseSkill(Skill skill)
    {
        Ask(WorldHubNames.UseSkill, skill.Id, answer =>
        {
            if (Enum.TryParse<SkillUse>(answer, out var r) && r is not (SkillUse.Cast or SkillUse.Queued))
                _replica.AddLocalEvent(new SkillRefusedEvent(Player.Id, r));
        });
        return SkillUse.Cast;   // the realm decides; a refusal comes back as an event
    }

    public TravelResult TravelTo(int roomId)
    {
        Ask(WorldHubNames.TravelTo, roomId, answer =>
        {
            if (Enum.TryParse<TravelResult>(answer, out var r) && r != TravelResult.Travelled)
                _replica.AddLocalEvent(new TravelRefusedEvent(Player.Id, r));
        });
        return TravelResult.Travelled;   // the realm decides; the trip shows up in the next snapshot
    }

    public void Respawn() => Send(WorldHubNames.Respawn);

    public IReadOnlyList<Vector2> LootSpots => _replica.Drops.Select(d => new Vector2(d.X, d.Z)).ToList();
    public Task<PickupResult> PickUpLootAsync() => ActAsync(WorldHubNames.PickUpLoot, PickupResult.Nothing);

    // ── Chat and parties (P4) ─────────────────────────────────────────────────

    private readonly List<ChatLine> _chat = new();

    /// <summary>Chat lines that arrived since the last call (game thread).</summary>
    public IReadOnlyList<ChatLine> DrainChat()
    {
        var copy = _chat.ToArray();
        _chat.Clear();
        return copy;
    }

    /// <summary>The player's party as of the last snapshot, or null.</summary>
    public PartyState? Party => _replica.Party;

    /// <summary>Who invited the player into a party and is waiting for an answer, or null.</summary>
    public string? PendingInvite { get; private set; }

    public void SendChat(string channel, string text, string? target = null)
        => SendMany(WorldHubNames.SendChat, channel, text, target);

    public void InviteToParty(string name) => Send(WorldHubNames.InviteToParty, name);
    public void KickFromParty(string name) => Send(WorldHubNames.KickFromParty, name);
    public void MakePartyLeader(string name) => Send(WorldHubNames.TransferPartyLeader, name);
    /// <summary>The leader names the loot master, or with null goes back to own rolls.</summary>
    public void SetLootMaster(string? name) => SendMany(WorldHubNames.SetLootMaster, name);
    public void LeaveParty() => Send(WorldHubNames.LeaveParty);

    public void AnswerInvite(bool accept)
    {
        PendingInvite = null;
        Send(accept ? WorldHubNames.AcceptPartyInvite : WorldHubNames.DeclinePartyInvite);
    }

    // ── Trading (MP5) ─────────────────────────────────────────────────────────

    /// <summary>The running trade as the realm last sent it, or null.</summary>
    public TradeState? Trade { get; private set; }

    /// <summary>Who proposed a trade and is waiting for an answer, or null.</summary>
    public string? PendingTrade { get; private set; }

    public void ProposeTrade(string name) => Send(WorldHubNames.ProposeTrade, name);

    public void AnswerTrade(bool accept)
    {
        PendingTrade = null;
        Send(accept ? WorldHubNames.AcceptTrade : WorldHubNames.DeclineTrade);
    }

    public void OfferTradeItem(ItemRef item, int quantity) => SendMany(WorldHubNames.OfferTradeItem, item, quantity);
    public void RemoveTradeLine(int index) => Send(WorldHubNames.RemoveTradeLine, index);
    public void SetTradeGold(long bronze) => Send(WorldHubNames.SetTradeGold, bronze);
    public void ReadyTrade() => Send(WorldHubNames.ReadyTrade);
    public void CancelTrade() => Send(WorldHubNames.CancelTrade);

    // ── Friends and blocks (MP8) ──────────────────────────────────────────────

    /// <summary>Friends, requests and blocks as the realm last sent them (null until then).</summary>
    public FriendsInfo? Friends { get; private set; }

    public void RequestFriend(string name) => Send(WorldHubNames.RequestFriend, name);
    public void AcceptFriend(string name) => Send(WorldHubNames.AcceptFriend, name);
    public void RemoveFriend(string name) => Send(WorldHubNames.RemoveFriend, name);
    public void BlockCharacter(string name) => Send(WorldHubNames.BlockCharacter, name);
    public void UnblockCharacter(string name) => Send(WorldHubNames.UnblockCharacter, name);

    /// <summary>Whether the player blocks this character (its chat lines are hidden).</summary>
    public bool IsBlocked(string? name)
        => name is not null && Friends?.Blocked.Any(b => string.Equals(b, name, StringComparison.OrdinalIgnoreCase)) == true;

    // ── Guilds (MP7) ──────────────────────────────────────────────────────────

    /// <summary>The own guild and pending invites as the realm last sent them (null until then).</summary>
    public GuildInfo? Guild { get; private set; }

    public void CreateGuild(string tag, string name) => SendMany(WorldHubNames.CreateGuild, tag, name);
    public void InviteToGuild(string name) => Send(WorldHubNames.InviteToGuild, name);
    public void AcceptGuildInvite(int id) => Send(WorldHubNames.AcceptGuildInvite, id);
    public void DeclineGuildInvite(int id) => Send(WorldHubNames.DeclineGuildInvite, id);
    public void LeaveGuild() => Send(WorldHubNames.LeaveGuild);
    public void KickFromGuild(string name) => Send(WorldHubNames.KickFromGuild, name);
    public void PromoteInGuild(string name) => Send(WorldHubNames.PromoteInGuild, name);
    public void DemoteInGuild(string name) => Send(WorldHubNames.DemoteInGuild, name);
    public void TransferGuildLeader(string name) => Send(WorldHubNames.TransferGuildLeader, name);
    public void DisbandGuild() => Send(WorldHubNames.DisbandGuild);
    public void InviteRookieToGuild(string name) => Send(WorldHubNames.InviteRookieToGuild, name);
    /// <summary>Applies to the guild with this tag (or name), with an optional message.</summary>
    public void ApplyToGuild(string tagOrName, string? message) => SendMany(WorldHubNames.ApplyToGuild, tagOrName, message);
    public void ApproveGuildApplication(int id) => Send(WorldHubNames.ApproveGuildApplication, id);
    public void RejectGuildApplication(int id) => Send(WorldHubNames.RejectGuildApplication, id);
    public void SetGuildApplications(bool open) => SendMany(WorldHubNames.SetGuildApplications, open);
    public void BuyGuildHouse() => Send(WorldHubNames.BuyGuildHouse);
    public void FoundGuildBase() => Send(WorldHubNames.FoundGuildBase);
    public void BuildGuildRoom(GuildRoomType room) => Send(WorldHubNames.BuildGuildRoom, room);
    public void SetGuildRoomRank(GuildRoomType room, GuildRank rank) => SendMany(WorldHubNames.SetGuildRoomRank, room, rank);
    public void DonateToGuild(long bronze) => Send(WorldHubNames.DonateToGuild, bronze);
    public void EnterGuildHall() => Send(WorldHubNames.EnterGuildHall);
    public void LeaveGuildHall() => Send(WorldHubNames.LeaveGuildHall);

    /// <summary>Guild doors in sight as of the last snapshot.</summary>
    public IReadOnlyList<GuildDoorState> GuildDoors => _replica.GuildDoors;

    // ── Player shops (MP6) ────────────────────────────────────────────────────

    /// <summary>The own shop as the realm last sent it, or null: none.</summary>
    public ShopState? MyShop { get; private set; }

    /// <summary>The shop being browsed, or null.</summary>
    public ShopView? ShopView { get; private set; }

    /// <summary>Shop stalls in sight as of the last snapshot.</summary>
    public IReadOnlyList<ShopSpotState> ShopSpots => _replica.Shops;

    public void OpenShop() => Send(WorldHubNames.OpenShop);
    public void CloseShop() => Send(WorldHubNames.CloseShop);
    public void DepositShopItem(ItemRef item, int quantity) => SendMany(WorldHubNames.DepositShopItem, item, quantity);
    public void WithdrawShopItem(int index, string itemId, int quantity) => SendMany(WorldHubNames.WithdrawShopItem, index, itemId, quantity);
    /// <summary>Lists a stock line at <paramref name="price"/> bronze a unit; 0 takes it off sale.</summary>
    public void SetShopPrice(int index, string itemId, long price) => SendMany(WorldHubNames.SetShopPrice, index, itemId, price);
    public void BrowseShop(string owner) => Send(WorldHubNames.BrowseShop, owner);
    public void BuyFromShop(string owner, int index, string itemId, int quantity)
        => SendMany(WorldHubNames.BuyFromShop, owner, index, itemId, quantity);

    /// <summary>Closes the browsed shop's window at once; the realm stops sending it.</summary>
    public void StopBrowsingShop()
    {
        ShopView = null;
        Send(WorldHubNames.StopBrowsingShop);
    }

    private void SendMany(string method, params object?[] args)
    {
        if (_disposed) return;
        _hub.SendCoreAsync(method, args).ContinueWith(t => CrashLogService.Write($"RemoteWorldHost: {method}", t.Exception!),
                                                      TaskContinuationOptions.OnlyOnFaulted);
    }

    /// <summary>
    /// A non-combat action on the realm (P4). The realm's changed character is copied in on the
    /// game thread first, so whoever handles the result already sees the new state. A lost
    /// connection answers <paramref name="unreachable"/>.
    /// </summary>
    public async Task<T> ActAsync<T>(string method, T unreachable, params object?[] args)
    {
        if (_disposed) return unreachable;
        ActionReply<T> reply;
        try { reply = await _hub.InvokeCoreAsync<ActionReply<T>>(method, args); }
        catch (Exception ex)
        {
            CrashLogService.Write($"RemoteWorldHost: {method}", ex);
            return unreachable;
        }
        if (reply.CharacterJson is { } json)
        {
            var applied = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _inbox.Enqueue(() => { _replica.ApplyCharacter(json); applied.SetResult(); });
            await applied.Task;
        }
        return reply.Result;
    }

    public void Tick(float dt)
    {
        while (_inbox.TryDequeue(out var apply)) apply();
        _replica.Tick(dt);
    }

    public IReadOnlyList<SimEvent> DrainEvents() => _replica.DrainEvents();

    /// <summary>Fire-and-forget intent; a failed send means the connection is going away, which
    /// <see cref="HubConnection.Closed"/> reports.</summary>
    private void Send(string method, object? arg = null)
    {
        if (_disposed) return;
        var task = arg is null ? _hub.SendAsync(method) : _hub.SendAsync(method, arg);
        task.ContinueWith(t => CrashLogService.Write($"RemoteWorldHost: {method}", t.Exception!),
                          TaskContinuationOptions.OnlyOnFaulted);
    }

    /// <summary>An intent the realm answers; the answer is handled on the game thread.</summary>
    private void Ask(string method, object arg, Action<string> onAnswer)
    {
        if (_disposed) return;
        _hub.InvokeAsync<string>(method, arg).ContinueWith(t =>
        {
            if (t.IsCompletedSuccessfully) _inbox.Enqueue(() => onAnswer(t.Result));
        });
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _hub.Closed -= OnClosed;
        foreach (var s in _subscriptions) s.Dispose();
        // Leaving saves the character on the realm; the connection is closed afterwards.
        _ = Task.Run(async () =>
        {
            try { await _hub.InvokeAsync(WorldHubNames.LeaveWorld); } catch { /* closing anyway */ }
            await _hub.DisposeAsync();
        });
    }
}
