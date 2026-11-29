using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Myria.Lib.Core.Entities.Effects;
using Myria.Lib.Core.Entities.Maps;
using Myria.Lib.Core.Entities.Characters;
using Myria.Lib.Core.Entities.NPCs;
using Myria.Lib.Core.Entities.Skills;
using Myria.Lib.Core.Entities.Items;
using Myria.Lib.Core.Services;
using Myria.Lib.Core.Services.Manager;
using Myria.Lib.Core.Systems;
using Myria.Lib.Core.Systems.Enums;
using Myria.Lib.Core.Systems.Events;
using Myria.Mono.Actions;
using Myria.Mono.Lib.Actions;
using Myria.Mono.Lib.Net;
using Myria.Mono.Services;
using Myria.Mono.UI;
using Myria.Mono.World;
using Sfx = Myria.Mono.Services.AudioService.Sfx;

namespace Myria.Mono.Screens;

public class WorldScreen : Screen
{
    private readonly Character _player;

    // ── 3-D ───────────────────────────────────────────────────────────────────
    private BasicEffect _effect = null!;

    // Navigation mesh + world decorations
    private NavMesh          _navMesh      = null!;
    private NavMeshRenderer   _navRenderer  = null!;
    private WorldDecorations  _decorations  = null!;
    private WorldPaths        _paths        = null!;
    private SpawnZoneDecals   _spawnZones   = null!;
    private SpawnZoneLayout   _spawnLayout  = null!; // shared with the future Mono realm (Myria.Mono.Lib)

    // Character mesh
    private VertexPositionColorTexture[] _playerVerts = null!;
    private int[]                        _playerIdx   = null!;
    private VertexPositionColorTexture[] _otherPlayerVerts = null!;

    // 3D models (Data/models, KayKit): null pieces fall back to the box meshes.
    private Myria.Mono.Models.ModelLibrary? _models;
    private SceneryPlacer? _scenery;
    private Myria.Mono.Models.Avatar? _playerAvatar;
    private string? _playerAvatarClass;
    private readonly Dictionary<int, (Myria.Mono.Models.Avatar? Avatar, string Class, float NextSwing)> _otherAvatars = new();

    // ── Room tracking ─────────────────────────────────────────────────────────
    private int    _currentFace = -1;
    private Room?  _currentRoom;
    private string _roomName    = "";

    // ── World simulation (Myria.Mono.Lib) ─────────────────────────────────────────
    // The real-time world runs in a WorldSim: in-process offline (LocalWorldHost), on the Mono realm
    // online (RemoteWorldHost, P2). This screen only sends intents (move, target, attack, skill,
    // travel, respawn) through _host and draws what it reports.
    private IWorldHost _host     = null!;
    private SimPlayer _simPlayer = null!;
    private readonly OnlineSession? _online;
    private bool Online => _online != null;

    // Chat and parties (P4, online only)
    private RemoteWorldHost? _remote;
    private readonly ChatOverlay _chat = new();
    private KeyboardState _chatPrevKb;
    private bool _chatSwallow;          // hide Enter/Escape from the game until released
    private string? _lastWhisperFrom;   // for /r
    private Rectangle _inviteAccept, _inviteDecline;
    private Rectangle _tradeAccept, _tradeDecline;
    private readonly Myria.Mono.UI.TradeOverlay _tradeWindow = new();
    private readonly Myria.Mono.UI.ShopOverlay _shopWindow = new();
    private readonly Myria.Mono.UI.GuildOverlay _guildWindow = new();
    private readonly Myria.Mono.UI.FriendsOverlay _friendsWindow = new();
    private bool _friendsOpen;
    private bool _guildOpen;
    /// <summary>Guild invites already announced in chat (MP7).</summary>
    private readonly HashSet<int> _seenGuildInvites = new();
    private GuildInfo? _lastGuildInfo;
    /// <summary>Disband was clicked once; a second click before this time confirms it.</summary>
    private double _disbandArmedUntil;
    private Myria.Mono.Lib.Navigation.GuildPlots? _plots;
    /// <summary>The own shop's window is wanted (MP6); it shows once the realm sent the shop.</summary>
    private bool _ownShopOpen;
    /// <summary>The movement the player holds this frame; online it's sent once at the end of the
    /// frame, so it drops to zero whenever a menu takes the input.</summary>
    private System.Numerics.Vector2 _moveIntent;
    private const int LocalPlayerId = WorldMonster.LocalPlayerId;
    // One client-side view (model, hit flash, height) per simulated monster.
    private readonly Dictionary<SimMonster, WorldMonster> _monsterViews = new();

    // ── Monster state ─────────────────────────────────────────────────────────
    private List<WorldMonster> _monsters = new();   // views of the monsters on the current face

    /// <summary>The player's target, as its client view. Setting it tells the sim.</summary>
    private WorldMonster? _target
    {
        get => _simPlayer.Target is { } t ? ViewOf(t) : null;
        set => _host.SetTarget(value?.Sim);
    }

    // ── NPC state ─────────────────────────────────────────────────────────────
    private readonly Dictionary<int, List<WorldNpc>> _faceNpcs = new();
    private List<WorldNpc> _npcs      = new();
    private WorldNpc?      _nearbyNpc;       // NPC within interact range
    private WorldNpc?      _npcDialog;       // NPC whose panel is currently open

    // Every non-combat state change goes through here (offline: LocalGameActions; online later:
    // the realm hub). Results arrive via _runner on the game thread.
    private IGameActions        _actions = null!;
    private readonly ActionRunner _runner = new();

    // ── Gather node state ─────────────────────────────────────────────────────
    private readonly Dictionary<int, List<WorldGatherNode>> _faceGatherNodes = new();
    private List<WorldGatherNode> _gatherNodes = new();
    private WorldGatherNode?      _nearbyNode;
    private string         _npcDialogFeedback = "";
    private float          _npcDialogFeedbackTimer;

    // ── NPC sub-panel state ───────────────────────────────────────────────────
    private string   _activeService = "";
    private int      _shopScroll    = 0;
    private int      _shopItemIdx   = -1;
    private int      _sellScroll    = 0;
    private int      _sellItemIdx   = -1;
    private int      _classScroll   = 0;
    private int      _classIdx      = -1;
    private string[] _classChoices  = [];
    private int      _craftScroll   = 0;
    private int      _craftIdx      = -1;
    private int      _craftQty      = 1;
    private CraftingRecipe[] _craftRecipes = [];
    private int      _upgradeScroll = 0;
    private int      _upgradeIdx    = -1;
    private EquipmentItem[] _upgradeItems = [];

    // FG1: quest accept/turn-in sub-panel. _questTarget is a fresh template (from
    // QuestManager.GetQuestById) when offering to accept, or the character's live in-progress
    // instance (from _player.ActiveQuests) when offering to turn in — see AcceptQuest/TurnInQuest.
    private Quest?   _questTarget   = null;
    private bool     _questIsReturn = false;

    // ── Combat / skills ───────────────────────────────────────────────────────
    // Auto-attack, queued skills and cooldowns live in the sim's player (_simPlayer); tuning in
    // Myria.Mono.Lib's CombatRules.
    private IReadOnlyDictionary<string, float> _cooldowns => _simPlayer.Cooldowns;  // for the skill bar
    private const float GlobalCooldown  = CombatRules.GlobalCooldown;

    // Double-click tracking for auto-attack start
    private double        _lastClickTime;
    private WorldMonster? _lastClickedMonster;

    // ── Loot drops ────────────────────────────────────────────────────────────

    // Minimap
    private MinimapRenderer _minimapRenderer = null!;

    // NPCs, dialogue, shop & quest log
    private readonly List<WorldNpc>    _worldNpcs         = new();
    private readonly DialogueOverlay   _dialogueOverlay   = new();
    private readonly QuestLogOverlay   _questLogOverlay   = new();
    private readonly ZoneTransitionOverlay _zoneOverlay   = new();
    private readonly DayNightCycle     _dayNight          = new();
    private readonly WeatherSystem    _weather           = new();
    private readonly WorldMapOverlay  _worldMap          = new();
    private readonly HashSet<int>     _visitedFaces      = new();

    // ── Static world decorations ──────────────────────────────────────────────
    // Guild interiors' walls (MP7 slice 3), built once.
    private VertexPositionColor[] _interiorVerts = [];
    private int[]                 _interiorIdx   = [];

    // ── Buildings (NPC placement) ─────────────────────────────────────────────
    private IReadOnlyList<WorldBuilding> _buildings = [];

    // ── Waypoints ─────────────────────────────────────────────────────────────
    private IReadOnlyList<WorldWaypoint>  _waypoints         = [];   // the shrines' visuals
    private readonly FastTravelOverlay    _fastTravel        = new();
    // Which shrines are discovered is the simulation's (the realm's, online): it decides
    // discovery, travel and respawn.
    private IReadOnlyCollection<int> _discoveredWpRooms => _simPlayer.DiscoveredWaypoints;

    // ── Terrain height data ───────────────────────────────────────────────────
    private float[] _heights = [];

    // ── Zone / ambient tracking ───────────────────────────────────────────────
    private string _currentTerrain = "grass";

    // ── Footstep timer ────────────────────────────────────────────────────────
    private float _footstepTimer;
    private const float FootstepInterval = 0.38f;

    // ── Quest tracking ────────────────────────────────────────────────────────
    private Quest? _trackedQuest;   // the active quest shown in the HUD

    // ── Notifications ─────────────────────────────────────────────────────────
    private float  _roomNameTimer;
    private string _infoMessage  = "";
    private float  _infoMsgTimer;
    private Color  _infoMsgColor = Color.White;
    private const float RoomNameTime = 3f;
    private const float InfoMsgTime  = 2f;

    // ── Quest / save notifications ────────────────────────────────────────────
    private string _questMsg      = "";
    private float  _questMsgTimer;
    private const float QuestMsgTime = 3.5f;

    // ── Level-up banner ───────────────────────────────────────────────────────
    private string _levelUpMsg   = "";
    private float  _levelUpTimer;
    private int    _levelUpTo;
    private const float LevelUpBannerTime = 3f;
    private const float LevelUpTime       = 4f;

    // ── Death / respawn ───────────────────────────────────────────────────────
    private bool  _isDead => _simPlayer.IsDead;   // decided by the sim
    private float _deathTimer;
    private const float DeathRespawnDelay = CombatRules.DeathRespawnDelay;

    // ── Character spatial ────────────────────────────────────────────────────────
    private Vector3 _pos = Vector3.Zero;
    private float   _yaw;

    // ── Camera ────────────────────────────────────────────────────────────────
    private float _camYaw   = 0f;
    private float _camPitch = -0.35f;
    private const float CamDist   = 7f;
    private const float MouseSens = 0.004f;

    // ── Camera matrices (set in Draw, used in HUD for NPC name projection) ────
    private Matrix _lastView = Matrix.Identity;
    private readonly BoundingFrustum _frustum = new(Matrix.Identity);
    private Vector3 _cameraPos;
    private int _frameNo;
    private const float NearSkinDistance = 40f;   // closer figures re-skin every frame, farther every other

    /// <summary>Whether a figure standing at <paramref name="feet"/> can be seen: inside the camera's
    /// view and nearer than the fog's end. Sets <paramref name="reskin"/> for <see cref="Avatar.Draw"/>.</summary>
    private bool Visible(Vector3 feet, float height, out bool reskin)
    {
        float dist = Vector3.Distance(_cameraPos, feet);
        reskin = dist < NearSkinDistance || (_frameNo & 1) == 0;
        if (dist > _weather.FogEnd + height) return false;
        var sphere = new BoundingSphere(feet + Vector3.Up * (height * 0.5f), Math.Max(1f, height * 0.75f));
        return _frustum.Contains(sphere) != ContainmentType.Disjoint;
    }
    private Matrix _lastProj = Matrix.Identity;

    // ── Input ─────────────────────────────────────────────────────────────────
    private MouseState _prevMouse;
    private Point      _lastMousePos;

    // Floating text entries (combat numbers, status messages, loot)
    /// <summary>A rising text: a message on screen (X, StartY), or a combat number over someone in
    /// the world (<see cref="World"/>, projected every frame so it stays over them).</summary>
    private record struct FloatText(string Msg, Color Color, float Timer, float X, float StartY, Vector3? World = null);
    private readonly List<FloatText> _floatTexts = new();
    private const float FloatTextTime  = 2.2f;
    private const float FloatDriftPx   = 50f;   // total vertical drift over full lifetime

    // ── HUD layout ────────────────────────────────────────────────────────────
    private int       _sw, _sh;
    private Rectangle _skillBarBounds;   // used for right-click UI-hit test

    // UI4: Inventory overlay
    private bool _showInventory;
    private readonly Myria.Mono.UI.InventoryOverlay _inventoryWindow = new();

    // Pause / ESC menu
    private bool  _showPause;
    private float _savedFlashTimer;
    private const float SavedFlashTime = 2.5f;

    // Autosave: periodically, after each respawn, on leaving the screen and on window close.
    private const float AutosaveInterval = 60f;
    private float _autosaveTimer = AutosaveInterval;

    // ─────────────────────────────────────────────────────────────────────────
    /// <param name="online">Online play on the joined Mono realm (P2): the character has entered the
    /// realm's world through this session. Null for offline play.</param>
    public WorldScreen(Character player, OnlineSession? online = null)
    {
        _player = player;
        _online = online;
    }

    // Online the realm changes the level (the character arrives already levelled), so Lib's
    // LeveledUp never fires here; the screen notices the change instead.
    private int _shownLevel;

    // ── Lifecycle ─────────────────────────────────────────────────────────────

    public override void LoadContent()
    {
        var gd = ScreenManager.Instance.GraphicsDevice;
        _sw = gd.Viewport.Width;
        _sh = gd.Viewport.Height;

        _effect = new BasicEffect(gd) { VertexColorEnabled = true, LightingEnabled = false };

        _navMesh     = WorldData.LoadNavMesh();
        _heights     = TerrainHeights.Build(_navMesh);
        _navRenderer = new NavMeshRenderer();
        _navRenderer.Build(gd, _navMesh, _heights);
        _models = Myria.Mono.Models.ModelLibrary.TryLoad(gd);
        _ = _models?.PreloadInBackground();   // figures parse meanwhile; no hitch when one first appears
        _scenery = _models is null ? null : new SceneryPlacer(_models);
        _decorations = new WorldDecorations();
        _decorations.Build(gd, _navMesh, _heights, _scenery);
        _paths = new WorldPaths();
        _paths.Build(gd, _navMesh, _heights);
        _spawnLayout = SpawnZoneLayout.Build(_navMesh,
            roomId => WorldDataService.GetRoom(roomId) is { Monsters.Count: > 0 });
        _spawnZones = new SpawnZoneDecals();
        _spawnZones.Build(gd, _navMesh, _heights, _spawnLayout);
        (_buildings, _waypoints) = WorldDecorationSpawner.Build(_navMesh, _heights);
        (_interiorVerts, _interiorIdx) = InteriorWalls.Build(_navMesh);
        _plots = Myria.Mono.Lib.Navigation.GuildPlots.From(_navMesh);

        // Offline, actions run here on the local character (online: RemoteGameActions, set up
        // with the world host below).
        if (!Online)
            _actions = new LocalGameActions(_player, () => _currentRoom?.Id, IsNpcInRange,
                isInCombat: () => _monsters.Any(m => m.State == MonsterAiState.Aggroed));

        // Offline progress (local file). Online the realm keeps position, waypoints and the map's
        // explored faces (sent with the entry answer).
        var progress = _online is { } entered
            ? new Myria.Mono.Services.WorldProgressService.Progress(new(), entered.Entered.VisitedFaces ?? new())
            : Myria.Mono.Services.WorldProgressService.Load(_player.Name);
        foreach (int face in progress.VisitedFaces) _visitedFaces.Add(face);
        _minimapRenderer = new MinimapRenderer();
        _minimapRenderer.Build(gd, _navMesh, _effect);
        _worldMap.Build(gd, _navMesh, _effect, _sw, _sh);
        _worldNpcs.AddRange(WorldNpc.SpawnAll(_navMesh, _buildings, _heights));

        BuildCharacterMesh();
        if (_scenery != null)
        {
            // The buildings NPCs live in, then a few houses on town faces clear of NPCs and shrines.
            _scenery.PlaceBuildings(_navMesh, _heights, _buildings);
            var clear = _worldNpcs.Select(n => new Vector2(n.Position.X, n.Position.Z))
                .Concat(_waypoints.Select(w => new Vector2(w.Position.X, w.Position.Z)))
                .Concat(_buildings.Select(b => new Vector2(b.CenterX, b.CenterZ))).ToList();
            _scenery.PlaceTownHouses(_navMesh, _heights, clear);
            _scenery.PlaceDungeonDressing(_navMesh, _heights, clear);
            _scenery.Batch.Build(gd);
        }
        ComputeSkillBarBounds();

        _questLogOverlay.Tracked   += q => _trackedQuest = q;
        _questLogOverlay.Abandoned += q =>
        {
            if (_trackedQuest == q) _trackedQuest = null;
            AddFloatText(LF("mono.world.quest_abandoned", WorldDataService.Localize(q.Name)), Theme.ForegroundDim);
        };

        _player.LeveledUp += OnLevelUp;
        _player.LeveledUp += (_, e) => ShowLevelUpBanner(e.NewLevel);
        _shownLevel = _player.Level;

        System.Numerics.Vector2 start;
        if (_online is { } session)
        {
            // Online: the realm placed the character; it runs the world, this mirrors it.
            start = new System.Numerics.Vector2(session.Entered.X, session.Entered.Z);
            var remote = new RemoteWorldHost(session, _navMesh, _player, LocalPlayerId,
                roomById:        WorldDataService.GetRoom,
                canEnter:        WorldDataService.CanEnter,
                monsterTemplate: id => MonsterService.GetMonsterById(id));
            _host = remote;
            _remote = remote;
            _chat.Add(L("mono.chat.welcome"), ChatSystemColor);
            // P4: actions go to the realm, which runs the same rules on the character it holds.
            _actions = new RemoteGameActions(remote);
        }
        else
        {
            // Restore where the character last saved (falls back to its saved room, then the origin).
            System.Numerics.Vector2? savedPos = progress.PosX is { } sx && progress.PosZ is { } sz
                ? new System.Numerics.Vector2(sx, sz) : null;
            start = SpawnLocator.ResolveStart(_navMesh, savedPos, _player.CurrentRoomId, CanEnterRoomId);

            // Offline the world simulation (Myria.Mono.Lib) runs here, in-process, with the local
            // player as its only player; the Mono realm runs the same WorldSim for everyone.
            var sim = new WorldSim(_navMesh, _spawnLayout,
                roomById:  WorldDataService.GetRoom,
                canEnter:  WorldDataService.CanEnter,
                waypoints: Waypoints.Build(_navMesh));
            _host = new LocalWorldHost(sim, LocalPlayerId, _player, start, progress.DiscoveredWaypointRooms);
        }
        _simPlayer = _host.Player;
        _host.DrainEvents();   // discoveries made just by being placed aren't announced

        // Resolve starting face without announcing the room name
        UpdateFace(_navMesh.FindFaceIndex(start), announce: false);
        SyncPlayerFromSim();
    }

    public override void OnEnter()
    {
        // Cursor is always visible — camera rotates only while RMB is held
        Game1.Instance.IsMouseVisible = true;
        var ms = Mouse.GetState();
        _prevMouse    = ms;
        _lastMousePos = new Point(ms.X, ms.Y);
    }

    public override void OnExit()
    {
        // Leaving to the main menu (or settings): don't lose progress since the last save. Not when
        // a crash is replacing this screen with ErrorScreen: the crashed frame may have left the
        // character half-updated, and the last good save is the safer copy.
        if (!Game1.Instance.IsInCrashState) SaveGame();
        Game1.Instance.IsMouseVisible = true;
    }

    // Only when the world is left for good. Opening Settings from the pause menu merely covers
    // this screen (OnExit) and must keep the GPU buffers and the level-up subscription alive:
    // releasing them in OnExit used to leave an invisible world (and no level-up banner) after
    // returning from Settings, since LoadContent doesn't run again for a loaded screen.
    public override void Unload()
    {
        _player.LeveledUp -= OnLevelUp;
        _host.Dispose();   // online: leaves the realm's world, which saves the character
        _effect.Dispose();
        _navRenderer.Dispose();
        _minimapRenderer.Dispose();
        _worldMap.Dispose();
        _decorations.Dispose();
        _scenery?.Batch.Dispose();
        _paths.Dispose();
        _spawnZones.Dispose();
    }

    private void OnLevelUp(object? sender, LevelUpEventArgs e)
    {
        _levelUpMsg   = LF("mono.world.level_up", e.NewLevel);
        _levelUpTimer = LevelUpBannerTime;
        AudioService.Play(Sfx.LevelUp, 0.85f);
    }

    private void ShowLevelUpBanner(int newLevel)
    {
        _levelUpTimer = LevelUpTime;
        _levelUpTo    = newLevel;
    }

    // ── Update ────────────────────────────────────────────────────────────────

    /// <summary>
    /// One frame. Offline the world only advances inside <see cref="UpdateFrame"/>, past every menu,
    /// dialog and the death screen, so it pauses there as before. Online it never pauses (user
    /// decision 2026-11-28): the realm's world is stepped first, whatever is open, and the movement
    /// held this frame is sent at the end (zero when a menu took the input).
    /// </summary>
    public override void Update(GameTime gt)
    {
        _moveIntent = System.Numerics.Vector2.Zero;
        if (Online)
        {
            StepWorld((float)gt.ElapsedGameTime.TotalSeconds);
            if (_player.Level > _shownLevel)
            {
                OnLevelUp(this, new LevelUpEventArgs(_shownLevel, _player.Level));
                ShowLevelUpBanner(_player.Level);
            }
        }
        _shownLevel = _player.Level;

        UpdateFrame(gt);

        if (Online) _host.SetMoveDirection(_moveIntent);
    }

    /// <summary>Advances the world (in-process or mirrored) and presents what happened.</summary>
    private void StepWorld(float dt)
    {
        // Online the realm's time; offline the clock runs here (and so pauses with the world in
        // menus).
        if (_host.Clock is { } clock) _dayNight.Clock.Set(clock.TimeOfDay);
        else _dayNight.Update(dt);
        _weather.Update(dt, _sw, _sh);   // visual only, local in both modes (not shared online yet)
        _inventoryWindow.Update(dt);
        UpdateShots(dt);
        var posBefore = _simPlayer.Position;
        _host.Tick(dt);
        ApplySimEvents();
        if (_remote != null)
            foreach (var line in _remote.DrainChat()) ShowChatLine(line);
        SyncPlayerFromSim();
        // Online, monsters arrive with snapshots after a face change: refresh the list every frame.
        if (Online) _monsters = GetOrSpawnMonsters(_currentFace);
        UpdateAvatars(dt);
        UpdateMusic(dt);
        if (_simPlayer.Position != posBefore && _footstepTimer <= 0f)
        {
            float pitch = _currentTerrain is "dungeon" or "cave" ? -0.3f : 0f;
            AudioService.Play(Sfx.Footstep, 0.55f, pitch);
            _footstepTimer = FootstepInterval;
        }
    }

    private void UpdateFrame(GameTime gt)
    {
        float dt = (float)gt.ElapsedGameTime.TotalSeconds;
        var   kb = Keyboard.GetState();
        var   ms = Mouse.GetState();

        _runner.Pump(); // deliver results of actions that completed since last frame (online only)

        if (_remote != null)
        {
            _chat.Update(dt);
            if (HandleInviteClick(ms)) { _prevMouse = ms; _prevKb = kb; return; }
            if (HandleChatKeys(kb)) kb = default;   // typing: the game sees no keys
            // The trade window blocks gameplay input while open (the world goes on).
            AnnounceGuildInvites();
            if (_remote.Trade is { } trade) { HandleTradeWindow(trade, ms, kb); _prevMouse = ms; _prevKb = kb; return; }
            if (_guildOpen && _remote.Guild is { } guild) { HandleGuildWindow(guild, ms, kb, gt); _prevMouse = ms; _prevKb = kb; return; }
            if (_friendsOpen && _remote.Friends is { } friends) { HandleFriendsWindow(friends, ms, kb); _prevMouse = ms; _prevKb = kb; return; }
            // Shop windows too (MP6).
            if (_remote.ShopView is { } view) { HandleBrowseWindow(view, ms, kb); _prevMouse = ms; _prevKb = kb; return; }
            if (_ownShopOpen && _remote.MyShop is { } own) { HandleOwnShopWindow(own, ms, kb); _prevMouse = ms; _prevKb = kb; return; }
            if (_ownShopOpen && _remote.MyShop is null && !_shopRequested) _ownShopOpen = false;   // closed
        }

        // Quest talking screen — advance/cancel its own way, block everything else while a line
        // is showing (matches the priority every other blocking panel in this file gets).
        if (_dialogueOverlay.IsOpen)
        {
            var dlgKb = Myria.Mono.Services.SettingsService.Current.Keybindings;
            bool dlgClicked = ms.LeftButton == ButtonState.Released && _prevMouse.LeftButton == ButtonState.Pressed;
            if (WasKeyJustPressed(kb, Keys.Escape))
                _dialogueOverlay.Cancel();
            else if (KeyBinding.WasJustPressed(kb, _prevKb, dlgKb.Interact)
                     || WasKeyJustPressed(kb, Keys.Enter) || WasKeyJustPressed(kb, Keys.Space) || dlgClicked)
                _dialogueOverlay.Advance();

            _prevMouse = ms; _prevKb = kb; return;
        }

        // Quest log — modal like the other blocking panels; Escape first dismisses its abandon
        // confirmation, and only closes the journal itself if none was showing.
        if (_questLogOverlay.IsOpen)
        {
            var qlKeys = Myria.Mono.Services.SettingsService.Current.Keybindings;
            if (WasKeyJustPressed(kb, Keys.Escape))
            {
                if (!_questLogOverlay.CancelSubState()) _questLogOverlay.Close();
            }
            else if (KeyBinding.WasJustPressed(kb, _prevKb, qlKeys.OpenQuestLog))
                _questLogOverlay.Close();
            else
                _questLogOverlay.Update(ms, _prevMouse);

            _prevMouse = ms; _prevKb = kb; return;
        }

        _zoneOverlay.Update(dt);

        // Fast travel — click a discovered waypoint on the map; Escape cancels.
        if (_fastTravel.IsOpen)
        {
            if (WasKeyJustPressed(kb, Keys.Escape)) _fastTravel.Close();
            else _fastTravel.Update(ms, _prevMouse);

            var destination = _fastTravel.ConsumeTravel();
            if (destination != null) TravelTo(destination);

            _prevMouse = ms; _prevKb = kb; return;
        }

        // World map — read-only full-screen view; the toggle key or Escape closes it.
        if (_worldMap.IsOpen)
        {
            if (WasKeyJustPressed(kb, Keys.Escape)
                || KeyBinding.WasJustPressed(kb, _prevKb, Myria.Mono.Services.SettingsService.Current.Keybindings.OpenMap))
                _worldMap.Close();

            _prevMouse = ms; _prevKb = kb; return;
        }

        // ESC — priority: close inventory → back from sub-panel → close NPC dialog → toggle pause
        if (WasKeyJustPressed(kb, Keys.Escape))
        {
            if (_showInventory)      { _showInventory = false; _prevKb = kb; return; }
            if (_activeService != "") { _activeService = ""; _prevKb = kb; return; }
            if (_npcDialog != null)  { _npcDialog = null; _npcDialogFeedback = ""; _prevKb = kb; return; }
            _showPause = !_showPause;
            _prevKb = kb; return;
        }

        // Interact (rebindable) / E (fixed alternate) — talk to nearby NPC
        var kbb = Myria.Mono.Services.SettingsService.Current.Keybindings;
        if ((KeyBinding.WasJustPressed(kb, _prevKb, kbb.Interact) || WasKeyJustPressed(kb, Keys.E))
            && _nearbyNpc != null && !_showPause && !_showInventory && _npcDialog == null)
        {
            _npcDialog = _nearbyNpc;
            _npcDialogFeedback = "";
            _prevKb = kb; return;
        }

        // Interact with no NPC to talk to — pick up nearby loot, else open fast travel at a
        // waypoint (same priority as the on-screen prompt in Draw).
        if (KeyBinding.WasJustPressed(kb, _prevKb, kbb.Interact) && _nearbyNpc == null
            && !_showPause && !_showInventory && _npcDialog == null && !_isDead)
        {
            if (IsNearLoot())
            {
                TryPickupNearbyLoot();
                _prevMouse = ms; _prevKb = kb; return;
            }

            if (GuildDoorAction() is { } door)
            {
                if (door) _remote!.EnterGuildHall(); else _remote!.LeaveGuildHall();
                AudioService.Play(door ? Sfx.DoorOpen : Sfx.DoorClose, 0.6f);
                _prevMouse = ms; _prevKb = kb; return;
            }

            if (NearbyShop() is { } stall)
            {
                if (!stall.Open || IsMe(stall.Owner)) { _ownShopOpen = true; _shopWindow.Reset(); }
                else { _remote!.BrowseShop(stall.Owner); _shopWindow.Reset(); }
                _prevMouse = ms; _prevKb = kb; return;
            }

            var wp = NearbyWaypoint();
            if (wp != null)
            {
                // The shrine stood at counts as known; the sim records it when travelling from it.
                var known = _waypoints.Where(w => w.RoomId == wp.RoomId || _discoveredWpRooms.Contains(w.RoomId)).ToList();
                _fastTravel.Open(wp.RoomId, known, _worldMap);
                _prevMouse = ms; _prevKb = kb; return;
            }
        }

        // OpenQuestLog (rebindable) — journal of active/completed quests
        if (KeyBinding.WasJustPressed(kb, _prevKb, kbb.OpenQuestLog)
            && !_showPause && !_showInventory && _npcDialog == null)
        {
            _questLogOverlay.Open(_player, _trackedQuest ?? _player.ActiveQuests.FirstOrDefault());
            _prevMouse = ms; _prevKb = kb; return;
        }

        // OpenMap (rebindable) — full-screen world map
        if (KeyBinding.WasJustPressed(kb, _prevKb, kbb.OpenMap)
            && !_showPause && !_showInventory && _npcDialog == null)
        {
            _worldMap.Toggle();
            _prevMouse = ms; _prevKb = kb; return;
        }

        // Gather (rebindable) — gather from nearby resource node
        if (KeyBinding.WasJustPressed(kb, _prevKb, kbb.Gather) && _nearbyNode != null
            && !_showPause && !_showInventory && _npcDialog == null && !_isDead)
        {
            HandleGather();
        }

        // NPC dialog open — handle clicks and block gameplay
        if (_npcDialog != null)
        {
            HandleNpcDialogClick(ms);
            if (_activeService is "shop" or "sell" or "class")
            {
                if (WasKeyJustPressed(kb, Keys.PageUp))   ScrollSubPanel(-1);
                if (WasKeyJustPressed(kb, Keys.PageDown)) ScrollSubPanel(+1);
            }
            _prevMouse = ms; _prevKb = kb; return;
        }

        // Quick-save (rebindable)
        if (KeyBinding.WasJustPressed(kb, _prevKb, kbb.QuickSave))
            QuickSave();

        // Pause menu — handle mouse clicks then block everything else
        if (_showPause)
        {
            HandlePauseClick(ms);
            _prevMouse = ms;
            _prevKb    = kb;
            return;
        }

        // ToggleInventory (rebindable) / B (fixed alternate)
        if (KeyBinding.WasJustPressed(kb, _prevKb, kbb.ToggleInventory) || WasKeyJustPressed(kb, Keys.B))
        {
            _showInventory = !_showInventory;
            AudioService.Play(_showInventory ? Sfx.OpenMenu : Sfx.CloseMenu, 0.5f);
            _inventoryWindow.Reset();
        }

        // The inventory window takes the mouse while open (the world goes on).
        if (_showInventory)
        {
            if (_inventoryWindow.Handle(ms, _prevMouse, _player) is { } action) RunInventoryAction(action);
            _prevMouse = ms;
            _prevKb = kb;
            return;   // block gameplay input while inventory is open
        }

        // ── Dead — only handle respawn input, skip all gameplay ───────────────
        if (_isDead)
        {
            _deathTimer -= dt;
            if (_deathTimer <= 0f || KeyBinding.WasJustPressed(kb, _prevKb, kbb.Respawn))
            {
                Respawn();
                SaveGame(); // locks in the death XP penalty and the respawn spot
            }
            _prevKb = kb;
            return;
        }

        // Skill bar slots 1-9 (rebindable)
        string[] skillKeys =
        {
            kbb.SkillSlot1, kbb.SkillSlot2, kbb.SkillSlot3,
            kbb.SkillSlot4, kbb.SkillSlot5, kbb.SkillSlot6,
            kbb.SkillSlot7, kbb.SkillSlot8, kbb.SkillSlot9,
        };
        for (int k = 0; k < Math.Min(_player.Skills.Count, skillKeys.Length); k++)
        {
            if (KeyBinding.WasJustPressed(kb, _prevKb, skillKeys[k]))
            {
                TryActivateSkill(_player.Skills[k]);
                break;
            }
        }

        // SelectTarget (rebindable) — nearest alive monster that isn't the current target
        if (KeyBinding.WasJustPressed(kb, _prevKb, kbb.SelectTarget))
            SelectNearestTarget();

        // ── Mouse ──────────────────────────────────────────────────────────────

        // Right-click drag on non-UI → rotate camera
        if (ms.RightButton == ButtonState.Pressed && !IsOverUI(ms.X, ms.Y))
        {
            int dx = ms.X - _lastMousePos.X;
            int dy = ms.Y - _lastMousePos.Y;
            _camYaw   += dx * MouseSens;
            _camPitch  = MathHelper.Clamp(_camPitch + dy * MouseSens, -1.35f, 0.1f);
        }
        _lastMousePos = new Point(ms.X, ms.Y);

        // Left-click on world (not UI) → ray-pick / double-click auto-attack
        bool leftClicked = ms.LeftButton == ButtonState.Released
                        && _prevMouse.LeftButton == ButtonState.Pressed
                        && !IsOverUI(ms.X, ms.Y);
        _prevMouse = ms;
        bool hasManualInput = KeyBinding.IsDown(kb, kbb.MoveForward)  || kb.IsKeyDown(Keys.Up)
                           || KeyBinding.IsDown(kb, kbb.MoveBackward) || kb.IsKeyDown(Keys.Down)
                           || KeyBinding.IsDown(kb, kbb.MoveLeft)     || kb.IsKeyDown(Keys.Left)
                           || KeyBinding.IsDown(kb, kbb.MoveRight)    || kb.IsKeyDown(Keys.Right);

        // ── Movement intent (camera-relative) ─────────────────────────────────
        // The sim moves the player: manual movement, walking toward a queued skill (which takes
        // priority) or toward the auto-attack target. Moving by hand cancels auto-attack there.
        Vector3 camForward = new Vector3(-MathF.Sin(_camYaw), 0f, -MathF.Cos(_camYaw));
        Vector3 camRight   = Vector3.Cross(camForward, Vector3.Up);
        Vector3 move = Vector3.Zero;
        if (hasManualInput)
        {
            if (KeyBinding.IsDown(kb, kbb.MoveForward)  || kb.IsKeyDown(Keys.Up))    move += camForward;
            if (KeyBinding.IsDown(kb, kbb.MoveBackward) || kb.IsKeyDown(Keys.Down))  move -= camForward;
            if (KeyBinding.IsDown(kb, kbb.MoveLeft)     || kb.IsKeyDown(Keys.Left))  move -= camRight;
            if (KeyBinding.IsDown(kb, kbb.MoveRight)    || kb.IsKeyDown(Keys.Right)) move += camRight;
            if (move.LengthSquared() <= 0.01f) move = Vector3.Zero;
        }
        _moveIntent = new System.Numerics.Vector2(move.X, move.Z);
        if (!Online) _host.SetMoveDirection(_moveIntent);   // online: sent once at the end of Update

        // ── Ray-pick: click selects a target, double-click starts auto-attack ─
        if (leftClicked)
        {
            var picked = TryPickTarget(ms.X, ms.Y);
            bool isDoubleClick = picked != null
                              && picked == _lastClickedMonster
                              && gt.TotalGameTime.TotalSeconds - _lastClickTime < 0.4;
            if (isDoubleClick)       _host.StartAutoAttack();   // first swing right away
            else if (picked == null) _host.StopAutoAttack();
            _lastClickedMonster = picked;
            _lastClickTime      = gt.TotalGameTime.TotalSeconds;
        }

        // ── Advance the world ─────────────────────────────────────────────────
        // Offline only here, so the world still pauses while a menu, dialog or the inventory is
        // open, or the player is dead (those branches return above), exactly as before. Online the
        // realm's world was already stepped at the top of Update: it never pauses.
        if (!Online) StepWorld(dt);

        // Client-side monster views: keep them on the terrain, fade hit flashes.
        foreach (var m in _monsters)
        {
            if (m.IsAlive)
                m.Position = new Vector3(m.Position.X,
                    TerrainHeights.GetHeight(_heights, _navMesh, m.SpawnFace, m.Position.X, m.Position.Z),
                    m.Position.Z);
            if (m.HitFlashTimer > 0f) m.HitFlashTimer = Math.Max(0f, m.HitFlashTimer - dt);
        }

        // UI1: viewport resize
        var vp = ScreenManager.Instance.GraphicsDevice.Viewport;
        if (vp.Width != _sw || vp.Height != _sh)
        {
            _sw = vp.Width;
            _sh = vp.Height;
            ComputeSkillBarBounds();
        }

        // ── Timers ────────────────────────────────────────────────────────────
        if (_roomNameTimer         > 0f) _roomNameTimer         -= dt;
        if (_infoMsgTimer          > 0f) _infoMsgTimer          -= dt;
        if (_levelUpTimer          > 0f) _levelUpTimer          -= dt;
        if (_savedFlashTimer       > 0f) _savedFlashTimer       -= dt;
        if (!_isDead && !Online)   // online the realm saves
        {
            _autosaveTimer -= dt;
            if (_autosaveTimer <= 0f)
            {
                SaveGame();
                _autosaveTimer = AutosaveInterval; // also after a failed save: retry next interval, not every frame
            }
        }
        if (_npcDialogFeedbackTimer> 0f) _npcDialogFeedbackTimer -= dt;

        // Nearby-NPC detection (disabled when dialogs/menus are open)
        _nearbyNpc = null;
        if (!_showPause && !_showInventory && _npcDialog == null && !_isDead)
        {
            WorldNpc? closest  = null;
            float     bestDist = WorldNpc.InteractRange;
            foreach (var npc in _npcs)
            {
                float d = Vector3.Distance(
                    new Vector3(_pos.X, 0f, _pos.Z),
                    new Vector3(npc.Position.X, 0f, npc.Position.Z));
                if (d < bestDist) { bestDist = d; closest = npc; }
            }
            _nearbyNpc = closest;
        }

        // Nearby gather node detection
        _nearbyNode = null;
        if (!_showPause && !_showInventory && _npcDialog == null && !_isDead)
        {
            WorldGatherNode? closestNode = null;
            float            bestDist    = WorldGatherNode.InteractRange;
            foreach (var node in _gatherNodes)
            {
                float d = Vector3.Distance(
                    new Vector3(_pos.X, 0f, _pos.Z),
                    new Vector3(node.Position.X, 0f, node.Position.Z));
                if (d < bestDist) { bestDist = d; closestNode = node; }
            }
            _nearbyNode = closestNode;
        }

        // Float text lifetime
        for (int i = _floatTexts.Count - 1; i >= 0; i--)
        {
            var ft = _floatTexts[i];
            _floatTexts[i] = ft with { Timer = ft.Timer - dt };
            if (_floatTexts[i].Timer <= 0f) _floatTexts.RemoveAt(i);
        }

        // GM4: mana regeneration happens in the sim (WorldSim.Tick).

        _prevKb = kb;
    }

    // ── Input helpers ─────────────────────────────────────────────────────────

    private KeyboardState _prevKb;
    private bool WasKeyJustPressed(KeyboardState current, Keys key)
        => current.IsKeyDown(key) && !_prevKb.IsKeyDown(key);

    private bool IsOverUI(int x, int y) =>
        _questLogOverlay.IsOpen || _skillBarBounds.Contains(x, y);

    // ── Movement ──────────────────────────────────────────────────────────────

    /// <summary>Same rule MoveCharacter applies when crossing faces: faces without a room, or
    /// with an unknown room, are open; otherwise the room's level/quest requirements apply.</summary>
    private bool CanEnterRoomId(int? roomId)
    {
        var room = roomId.HasValue ? WorldDataService.GetRoom(roomId.Value) : null;
        return room == null || WorldDataService.CanEnter(_player, room);
    }

    /// <summary>Same rule as the nearby-NPC detection in Update: an NPC on the current face within
    /// interact range. The action backend asks this before any NPC service (shop, craft, quest...).</summary>
    private bool IsNpcInRange(string npcId) => _npcs.Any(n =>
        string.Equals(n.Data.Id, npcId, StringComparison.OrdinalIgnoreCase) &&
        Vector3.Distance(new Vector3(_pos.X, 0f, _pos.Z), new Vector3(n.Position.X, 0f, n.Position.Z))
            < WorldNpc.InteractRange);

    // ── Chat and parties (P4, online only) ────────────────────────────────────

    private bool AnyPanelOpen => _npcDialog != null || _showInventory || _showPause || _dialogueOverlay.IsOpen
                              || _worldMap.IsOpen || _fastTravel.IsOpen || _questLogOverlay.IsOpen
                              || _remote?.Trade != null || _remote?.ShopView != null || (_guildOpen && _remote?.Guild != null) || (_friendsOpen && _remote?.Friends != null) || (_ownShopOpen && _remote?.MyShop != null);

    /// <summary>Enter opens the chat box and sends; Escape closes it. True while the game must not
    /// see the keyboard (typing, or the Enter/Escape that just closed the box is still held).</summary>
    private bool HandleChatKeys(KeyboardState kb)
    {
        bool Pressed(Keys k) => kb.IsKeyDown(k) && !_chatPrevKb.IsKeyDown(k);

        if (_chat.IsTyping)
        {
            if (Pressed(Keys.Escape))     { _chat.Close(); _chatSwallow = true; }
            else if (Pressed(Keys.Enter)) { RunChat(_chat.Submit()); _chatSwallow = true; }
        }
        else if (Pressed(Keys.Enter) && !AnyPanelOpen)
        {
            _chat.Open();
            _chatSwallow = true;
        }

        if (_chatSwallow && !_chat.IsTyping && !kb.IsKeyDown(Keys.Enter) && !kb.IsKeyDown(Keys.Escape))
            _chatSwallow = false;
        _chatPrevKb = kb;
        return _chat.IsTyping || _chatSwallow;
    }

    public override void OnTextInput(char c)
    {
        if (_chat.IsTyping) _chat.OnTextInput(c);
    }

    private void RunChat(string line)
    {
        if (_remote == null) return;
        var cmd = ChatCommands.Parse(line);
        switch (cmd.Kind)
        {
            case ChatCommandKind.Message:    _remote.SendChat(cmd.Channel!, cmd.Text, cmd.Target); break;
            case ChatCommandKind.Reply:
                if (_lastWhisperFrom is { } to) _remote.SendChat(ChatChannels.Whisper, cmd.Text, to);
                else _chat.Add(L("mono.chat.no_reply"), ChatSystemColor);
                break;
            case ChatCommandKind.Invite:     _remote.InviteToParty(cmd.Target!); break;
            case ChatCommandKind.Accept:     _remote.AnswerInvite(true); break;
            case ChatCommandKind.Decline:    _remote.AnswerInvite(false); break;
            case ChatCommandKind.LeaveParty: _remote.LeaveParty(); break;
            case ChatCommandKind.Kick:       _remote.KickFromParty(cmd.Target!); break;
            case ChatCommandKind.MakeLeader: _remote.MakePartyLeader(cmd.Target!); break;
            case ChatCommandKind.Trade:      _remote.ProposeTrade(cmd.Target!); break;
            case ChatCommandKind.LootMaster: _remote.SetLootMaster(cmd.Target); break;
            case ChatCommandKind.Guild:      RunGuildCommand(cmd); break;
            case ChatCommandKind.Friend:
                switch (cmd.Text)
                {
                    case "":       _friendsOpen = true; _friendsWindow.Reset(); break;
                    case "add":    _remote.RequestFriend(cmd.Target!); break;
                    case "accept": _remote.AcceptFriend(cmd.Target!); break;
                    case "remove": _remote.RemoveFriend(cmd.Target!); break;
                }
                break;
            case ChatCommandKind.Block:      _remote.BlockCharacter(cmd.Target!); break;
            case ChatCommandKind.Unblock:    _remote.UnblockCharacter(cmd.Target!); break;
            case ChatCommandKind.Shop:
                // MP6: opens a stall here if there's none yet; the window shows once the realm answers.
                if (_remote.MyShop is null) { _remote.OpenShop(); _shopRequested = true; }
                _ownShopOpen = true;
                _shopWindow.Reset();
                break;
            case ChatCommandKind.Help:
                foreach (var help in L("mono.chat.help").Split('|')) _chat.Add(help, ChatSystemColor);
                break;
            case ChatCommandKind.Unknown:    _chat.Add(LF("mono.chat.unknown_command", cmd.Text), ChatSystemColor); break;
            case ChatCommandKind.Incomplete: _chat.Add(LF("mono.chat.incomplete", cmd.Text), ChatSystemColor); break;
        }
    }

    private static readonly Color ChatSystemColor = new(230, 200, 110);

    private void ShowChatLine(ChatLine line)
    {
        string from = line.From ?? "";
        // MP8: lines from characters the player blocks aren't shown (the realm already stops whispers).
        if (line.Channel != ChatChannels.System && line.To is null && _remote?.IsBlocked(line.From) == true) return;
        switch (line.Channel)
        {
            case ChatChannels.System:
                var args = (line.Args ?? []).Cast<object>().ToArray();
                // A trade refusal's argument is a TradeRules reason: worded here too.
                if (line.Code is ChatCodes.TradeFailed or ChatCodes.TradeRefused && args.Length > 0)
                    args[0] = L($"mono.trade.reason.{args[0]}");
                ShopChatArgs(line.Code, args);
                if (line.Code == ChatCodes.GuildRefused && args.Length > 0) args[0] = L($"mono.guild.reason.{args[0]}");
                if (line.Code == ChatCodes.FriendRefused && args.Length > 0) args[0] = L($"mono.friends.reason.{args[0]}");
                if (line.Code == ChatCodes.GuildRankChanged && args.Length > 1) args[1] = L($"mono.guild.rank.{args[1]}");
                if (line.Code == ChatCodes.GuildApplications && args.Length > 0) args[0] = L($"mono.guild.apps_state.{args[0]}");
                if (line.Code == ChatCodes.GuildHallAcquired && args.Length > 0) args[0] = L($"mono.guild.hall_type.{args[0]}");
                if (line.Code is ChatCodes.GuildRoomBuilt or ChatCodes.GuildRoomRank && args.Length > 0) args[0] = L($"mono.guild.room.{args[0]}");
                if (line.Code == ChatCodes.GuildRoomRank && args.Length > 1) args[1] = L($"mono.guild.rank.{args[1]}");
                if (line.Code == ChatCodes.GuildDonated && args.Length > 1 && long.TryParse(args[1].ToString(), out long gift))
                    args[1] = new Money(gift).ToString();
                if (line.Code is ChatCodes.ShopRefused or ChatCodes.ShopOpened) _shopRequested = false;
                if (line.Code == ChatCodes.ShopRefused && _remote?.MyShop is null) _ownShopOpen = false;
                _chat.Add(LF($"mono.chat.{line.Code}", args), ChatSystemColor);
                if (line.Code is ChatCodes.TradeDone or ChatCodes.ShopBought or ChatCodes.ShopSold) AudioService.Play(Sfx.Coins, 0.6f);
                break;
            case ChatChannels.Party:
                _chat.Add(LF("mono.chat.line_party", from, line.Text), new Color(120, 180, 255));
                break;
            case ChatChannels.Global:
                _chat.Add(LF("mono.chat.line_global", from, line.Text), new Color(240, 160, 90));
                break;
            case ChatChannels.Whisper when line.To is { } to:
                _chat.Add(LF("mono.chat.line_whisper_to", to, line.Text), new Color(230, 140, 220));
                break;
            case ChatChannels.Guild:
                _chat.Add(LF("mono.chat.line_guild", from, line.Text), new Color(120, 220, 140));
                break;
            case ChatChannels.Whisper:
                _lastWhisperFrom = from;
                _chat.Add(LF("mono.chat.line_whisper_from", from, line.Text), new Color(230, 140, 220));
                AudioService.Play(Sfx.PickUp, 0.4f);
                break;
            default:
                _chat.Add(LF("mono.chat.line_say", from, line.Text), Theme.Foreground);
                break;
        }
    }

    private bool InParty(string name)
        => _remote?.Party?.Members.Any(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)) == true;

    /// <summary>The other party members, top left under the HUD: name (the leader starred), level,
    /// health; dimmed when out of sight (they don't share kills or group heals then).</summary>
    private void DrawPartyFrames(SpriteBatch sb)
    {
        if (_remote?.Party is not { } party) return;
        var font = Assets.FontSmall;
        int x = 14, y = 128;
        Gfx.Text(sb, font, L("mono.party.title"), new Vector2(x, y), Theme.GoldSoft);
        y += 18;
        if (string.Equals(party.LootMaster, _player.Name, StringComparison.OrdinalIgnoreCase))
        {
            Gfx.Text(sb, font, L("mono.party.you_loot_master"), new Vector2(x, y), new Color(220, 185, 60));
            y += 16;
        }
        foreach (var m in party.Members)
        {
            if (string.Equals(m.Name, _player.Name, StringComparison.OrdinalIgnoreCase)) continue;
            float a = m.Near ? 1f : 0.5f;
            string star = string.Equals(m.Name, party.Leader, StringComparison.OrdinalIgnoreCase) ? "* " : "";
            string loot = string.Equals(m.Name, party.LootMaster, StringComparison.OrdinalIgnoreCase) ? " " + L("mono.party.loot_tag") : "";
            Gfx.Text(sb, font, Assets.SafeString(LF("mono.world.player_label", star + m.Name, m.Level) + loot),
                     new Vector2(x, y), (m.Dead ? Theme.Error : new Color(120, 180, 255)) * a);
            y += 16;
            float frac = m.MaxHp > 0 ? Math.Clamp(m.Hp / (float)m.MaxHp, 0f, 1f) : 0f;
            Gfx.Rect(sb, x, y, 140, 6, Color.Black * (0.6f * a));
            Gfx.Rect(sb, x, y, (int)(140 * frac), 6, new Color(90, 200, 110) * a);
            y += 12;
        }
    }

    private void DrawInvitePrompt(SpriteBatch sb)
    {
        (_inviteAccept, _inviteDecline) = _remote?.PendingInvite is { } from
            ? DrawPrompt(sb, LF("mono.party.invited", from), 150, L("mono.party.accept"), L("mono.party.decline"))
            : (Rectangle.Empty, Rectangle.Empty);
        (_tradeAccept, _tradeDecline) = _remote?.PendingTrade is { } trader && _remote.Trade == null
            ? DrawPrompt(sb, LF("mono.trade.invited", trader), 244, L("mono.trade.accept"), L("mono.party.decline"))
            : (Rectangle.Empty, Rectangle.Empty);
    }

    /// <summary>A question with two buttons, centred at <paramref name="y"/>; returns the buttons.</summary>
    private (Rectangle Yes, Rectangle No) DrawPrompt(SpriteBatch sb, string question, int y, string yes, string no)
    {
        string text = Assets.SafeString(question);
        var font = Assets.FontNormal;
        var size = font.MeasureString(text);
        int w = Math.Max((int)size.X + 32, 300), h = 84;
        int x = (_sw - w) / 2;
        Gfx.Rect(sb, x, y, w, h, Theme.PanelDark * 0.95f);
        Gfx.Border(sb, new Rectangle(x, y, w, h), Theme.Gold);
        Gfx.Text(sb, font, text, new Vector2(x + (w - size.X) / 2f, y + 10), Theme.Foreground);

        var accept  = new Rectangle(x + w / 2 - 130, y + 44, 120, 30);
        var decline = new Rectangle(x + w / 2 + 10,  y + 44, 120, 30);
        foreach (var (r, label) in new[] { (accept, yes), (decline, no) })
        {
            Gfx.Rect(sb, r, Theme.NavHover);
            Gfx.Border(sb, r, Theme.Gold);
            Gfx.TextCentered(sb, Assets.FontSmall, label, r, Theme.Foreground);
        }
        return (accept, decline);
    }

    private bool HandleInviteClick(MouseState ms)
    {
        if (_remote == null) return false;
        bool clicked = ms.LeftButton == ButtonState.Released && _prevMouse.LeftButton == ButtonState.Pressed;
        if (!clicked) return false;
        if (_remote.PendingInvite != null)
        {
            if (_inviteAccept.Contains(ms.Position))  { _remote.AnswerInvite(true);  return true; }
            if (_inviteDecline.Contains(ms.Position)) { _remote.AnswerInvite(false); return true; }
        }
        if (_remote.PendingTrade != null)
        {
            if (_tradeAccept.Contains(ms.Position))  { _remote.AnswerTrade(true);  _tradeWindow.Reset(); return true; }
            if (_tradeDecline.Contains(ms.Position)) { _remote.AnswerTrade(false); return true; }
        }
        return false;
    }

    /// <summary>The trade window's input (MP5): clicks become realm calls, the wheel scrolls the
    /// bags, Escape cancels the trade.</summary>
    private void HandleTradeWindow(TradeState trade, MouseState ms, KeyboardState kb)
    {
        var bags = _player.Inventory.Items;
        var remote = _remote!;
        if (kb.IsKeyDown(Keys.Escape) && !_prevKb.IsKeyDown(Keys.Escape)) { remote.CancelTrade(); return; }
        int wheel = ms.ScrollWheelValue - _prevMouse.ScrollWheelValue;
        if (wheel != 0) _tradeWindow.Scroll(Math.Sign(wheel), bags.Count);

        bool left  = ms.LeftButton  == ButtonState.Released && _prevMouse.LeftButton  == ButtonState.Pressed;
        bool right = ms.RightButton == ButtonState.Released && _prevMouse.RightButton == ButtonState.Pressed;
        if (!left && !right) return;
        var action = _tradeWindow.Click(ms.Position, right);
        switch (action.Kind)
        {
            case Myria.Mono.UI.TradeActionKind.Offer or Myria.Mono.UI.TradeActionKind.OfferAll
                when action.Index < bags.Count:
                var item = bags[action.Index];
                int qty = action.Kind == Myria.Mono.UI.TradeActionKind.OfferAll ? Math.Max(1, item.StackSize) : 1;
                remote.OfferTradeItem(new ItemRef(item.Id, action.Index), qty);
                break;
            case Myria.Mono.UI.TradeActionKind.Take:      remote.RemoveTradeLine(action.Index); break;
            case Myria.Mono.UI.TradeActionKind.AddGold:
                remote.SetTradeGold(Math.Min(_player.Money.Balance.BronzeTotal, trade.MyGold + action.Amount));
                break;
            case Myria.Mono.UI.TradeActionKind.ClearGold: remote.SetTradeGold(0); break;
            case Myria.Mono.UI.TradeActionKind.Ready:     remote.ReadyTrade(); break;
            case Myria.Mono.UI.TradeActionKind.Cancel:    remote.CancelTrade(); break;
        }
    }

    // ── Friends (MP8, online only) ────────────────────────────────────────────

    private void HandleFriendsWindow(FriendsInfo info, MouseState ms, KeyboardState kb)
    {
        var remote = _remote!;
        if (kb.IsKeyDown(Keys.Escape) && !_prevKb.IsKeyDown(Keys.Escape)) { _friendsOpen = false; return; }
        int wheel = ms.ScrollWheelValue - _prevMouse.ScrollWheelValue;
        if (wheel != 0) _friendsWindow.Scroll(Math.Sign(wheel), _friendsWindow.Rows(info));

        bool left = ms.LeftButton == ButtonState.Released && _prevMouse.LeftButton == ButtonState.Pressed;
        if (!left) return;
        var a = _friendsWindow.Click(ms.Position);
        switch (a.Kind)
        {
            case Myria.Mono.UI.FriendActionKind.Tab:     _friendsWindow.ShowTab(a.Tab); break;
            case Myria.Mono.UI.FriendActionKind.Accept:  remote.AcceptFriend(a.Name!); break;
            case Myria.Mono.UI.FriendActionKind.Remove or Myria.Mono.UI.FriendActionKind.Decline
                or Myria.Mono.UI.FriendActionKind.Withdraw: remote.RemoveFriend(a.Name!); break;
            case Myria.Mono.UI.FriendActionKind.Unblock: remote.UnblockCharacter(a.Name!); break;
            case Myria.Mono.UI.FriendActionKind.Close:   _friendsOpen = false; break;
        }
    }

    // ── Guilds (MP7, online only) ─────────────────────────────────────────────

    private void RunGuildCommand(ChatCommand cmd)
    {
        var remote = _remote!;
        var invites = remote.Guild?.Invites ?? [];
        switch (cmd.Text)
        {
            case "":        _guildOpen = true; _guildWindow.Reset(); break;
            case "create":
                var parts = cmd.Target!.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                remote.CreateGuild(parts[0], parts[1]);
                break;
            case "invite":  remote.InviteToGuild(cmd.Target!); break;
            case "rookie":  remote.InviteRookieToGuild(cmd.Target!); break;
            case "apply":
                var apply = cmd.Target!.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                remote.ApplyToGuild(apply[0], apply.Length > 1 ? apply[1] : null);
                break;
            case "accept" or "decline" when invites.Count == 0:
                _chat.Add(LF("mono.chat.guild_refused", L("mono.guild.reason.no_invite")), ChatSystemColor);
                break;
            case "accept":  remote.AcceptGuildInvite(invites[0].Id); break;
            case "decline": remote.DeclineGuildInvite(invites[0].Id); break;
            case "leave":   remote.LeaveGuild(); break;
            case "kick":    remote.KickFromGuild(cmd.Target!); break;
            case "promote": remote.PromoteInGuild(cmd.Target!); break;
            case "demote":  remote.DemoteInGuild(cmd.Target!); break;
            case "leader":  remote.TransferGuildLeader(cmd.Target!); break;
            case "disband": remote.DisbandGuild(); break;
            case "buyhouse":  remote.BuyGuildHouse(); break;
            case "foundbase": remote.FoundGuildBase(); break;
            case "donate":    remote.DonateToGuild(long.Parse(cmd.Target!) * Myria.Mono.Lib.Guilds.GuildHallRules.Silver); break;
        }
    }

    /// <summary>A new guild invite (the realm keeps them 7 days, so this also covers ones that came
    /// while offline) gets a chat line.</summary>
    private void AnnounceGuildInvites()
    {
        var info = _remote?.Guild;
        if (info is null || ReferenceEquals(info, _lastGuildInfo)) return;
        _lastGuildInfo = info;
        foreach (var invite in info.Invites)
            if (_seenGuildInvites.Add(invite.Id))
                _chat.Add(LF(invite.AsRookie ? "mono.chat.guild_invited_rookie" : "mono.chat.guild_invited",
                             invite.GuildName, invite.Tag, invite.Inviter), ChatSystemColor);
    }

    private void HandleGuildWindow(GuildInfo info, MouseState ms, KeyboardState kb, GameTime gameTime)
    {
        var remote = _remote!;
        if (kb.IsKeyDown(Keys.Escape) && !_prevKb.IsKeyDown(Keys.Escape)) { _guildOpen = false; return; }
        int wheel = ms.ScrollWheelValue - _prevMouse.ScrollWheelValue;
        if (wheel != 0) _guildWindow.Scroll(Math.Sign(wheel),
            (_guildWindow.ShowingApplications ? info.Guild?.Applications?.Count : info.Guild?.Members.Count) ?? 0);

        bool left = ms.LeftButton == ButtonState.Released && _prevMouse.LeftButton == ButtonState.Pressed;
        if (!left) return;
        var a = _guildWindow.Click(ms.Position);
        double now = gameTime.TotalGameTime.TotalSeconds;
        switch (a.Kind)
        {
            case Myria.Mono.UI.GuildActionKind.Select:     _guildWindow.Select(a.Name); break;
            case Myria.Mono.UI.GuildActionKind.Promote:    remote.PromoteInGuild(a.Name!); break;
            case Myria.Mono.UI.GuildActionKind.Demote:     remote.DemoteInGuild(a.Name!); break;
            case Myria.Mono.UI.GuildActionKind.Kick:       remote.KickFromGuild(a.Name!); break;
            case Myria.Mono.UI.GuildActionKind.MakeLeader: remote.TransferGuildLeader(a.Name!); break;
            case Myria.Mono.UI.GuildActionKind.Leave:      remote.LeaveGuild(); break;
            case Myria.Mono.UI.GuildActionKind.Disband when now < _disbandArmedUntil:
                remote.DisbandGuild();
                _disbandArmedUntil = 0;
                break;
            case Myria.Mono.UI.GuildActionKind.Disband:
                _disbandArmedUntil = now + 5;
                _chat.Add(L("mono.guild.disband_confirm"), ChatSystemColor);
                break;
            case Myria.Mono.UI.GuildActionKind.Accept:     remote.AcceptGuildInvite(a.Id); break;
            case Myria.Mono.UI.GuildActionKind.Decline:    remote.DeclineGuildInvite(a.Id); break;
            case Myria.Mono.UI.GuildActionKind.Approve:    remote.ApproveGuildApplication(a.Id); break;
            case Myria.Mono.UI.GuildActionKind.Reject:     remote.RejectGuildApplication(a.Id); break;
            case Myria.Mono.UI.GuildActionKind.ShowApplications: _guildWindow.Show(applications: true); break;
            case Myria.Mono.UI.GuildActionKind.ShowRoster: _guildWindow.Show(applications: false); break;
            case Myria.Mono.UI.GuildActionKind.ToggleApplications when info.Guild is { } g:
                remote.SetGuildApplications(!g.ApplicationsOpen);
                break;
            case Myria.Mono.UI.GuildActionKind.ShowHall:  _guildWindow.ShowHall(); break;
            case Myria.Mono.UI.GuildActionKind.BuyHouse:  remote.BuyGuildHouse(); break;
            case Myria.Mono.UI.GuildActionKind.FoundBase: remote.FoundGuildBase(); break;
            case Myria.Mono.UI.GuildActionKind.Donate:    remote.DonateToGuild(a.Amount); break;
            case Myria.Mono.UI.GuildActionKind.BuildRoom: remote.BuildGuildRoom((GuildRoomType)a.Id); break;
            case Myria.Mono.UI.GuildActionKind.RankUp or Myria.Mono.UI.GuildActionKind.RankDown
                when info.Guild?.Hall?.Rooms.FirstOrDefault(x => (int)x.Room == a.Id) is { } room:
                var next = room.MinRank + (a.Kind == Myria.Mono.UI.GuildActionKind.RankUp ? 1 : -1);
                if (next is >= GuildRank.Member and <= GuildRank.Leader) remote.SetGuildRoomRank(room.Room, next);
                break;
            case Myria.Mono.UI.GuildActionKind.Close:      _guildOpen = false; break;
        }
    }

    // ── Player shops (MP6, online only) ───────────────────────────────────────

    /// <summary>/shop asked the realm to open a stall and no answer came yet.</summary>
    private bool _shopRequested;

    private bool IsMe(string name) => string.Equals(name, _player.Name, StringComparison.OrdinalIgnoreCase);

    /// <summary>Standing in a guild interior (MP7 slice 3): no weather, no night sky.</summary>
    private bool Indoors => _plots?.IsInterior(_currentFace) == true;

    /// <summary>At the own guild's door (true: go in) or the hall's way out (false: leave), else null.</summary>
    private bool? GuildDoorAction()
    {
        if (_remote == null || _plots == null) return null;
        var me = new System.Numerics.Vector2(_pos.X, _pos.Z);
        if (_plots.RoomAt(_currentFace) is { Room: GuildRoomType.GatheringPlace, Plot: var plot })
            return System.Numerics.Vector2.Distance(me, _plots.ExitDoor(plot)) <= Myria.Mono.Lib.Guilds.GuildHallRules.DoorRange ? false : null;
        string? myTag = _remote.Guild?.Guild?.Tag;
        if (myTag is null) return null;
        return _remote.GuildDoors.Any(d => d.Tag == myTag
            && System.Numerics.Vector2.Distance(me, new(d.X, d.Z)) <= Myria.Mono.Lib.Guilds.GuildHallRules.DoorRange) ? true : null;
    }

    private void DrawGuildDoor(GraphicsDevice gd, GuildDoorState door)
    {
        // A door frame: two posts and a lintel, green for houses, brown for bases.
        var col = door.Type == GuildPropertyType.House ? new Color(70, 140, 90) : new Color(130, 95, 60);
        float x = door.X, z = door.Z;
        float y = TerrainHeights.GetHeight(_heights, _navMesh, _navMesh.FindFaceIndex(new System.Numerics.Vector2(x, z)), x, z);
        var verts = new List<VertexPositionColor>();
        var idx = new List<int>();
        void Box(float x0, float x1, float y0, float y1, float z0, float z1)
        {
            int n = verts.Count;
            foreach (var (bx, by, bz) in new[] { (x0, y0, z0), (x1, y0, z0), (x1, y1, z0), (x0, y1, z0), (x0, y0, z1), (x1, y0, z1), (x1, y1, z1), (x0, y1, z1) })
                verts.Add(new(new Vector3(bx, by, bz), col));
            foreach (var (a, b, c, d) in new[] { (0, 1, 2, 3), (5, 4, 7, 6), (4, 0, 3, 7), (1, 5, 6, 2), (3, 2, 6, 7), (4, 5, 1, 0) })
                idx.AddRange([n + a, n + b, n + c, n + a, n + c, n + d, n + a, n + c, n + b, n + a, n + d, n + c]);
        }
        Box(x - 1.3f, x - 1.0f, y, y + 3f, z - 0.15f, z + 0.15f);
        Box(x + 1.0f, x + 1.3f, y, y + 3f, z - 0.15f, z + 0.15f);
        Box(x - 1.3f, x + 1.3f, y + 3f, y + 3.4f, z - 0.15f, z + 0.15f);
        _effect.World = Matrix.Identity;
        foreach (var pass in _effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, verts.ToArray(), 0, verts.Count, idx.ToArray(), 0, idx.Count / 3);
        }
    }

    private void DrawGuildDoorLabels(SpriteBatch sb)
    {
        if (_remote == null) return;
        var gd = ScreenManager.Instance.GraphicsDevice;
        foreach (var door in _remote.GuildDoors)
        {
            float y = TerrainHeights.GetHeight(_heights, _navMesh, _navMesh.FindFaceIndex(new System.Numerics.Vector2(door.X, door.Z)), door.X, door.Z);
            Vector3 screen = gd.Viewport.Project(new Vector3(door.X, y + 3.9f, door.Z), _lastProj, _lastView, Matrix.Identity);
            if (screen.Z >= 1f) continue;
            string text = Assets.SafeString(LF("mono.guild.door_label", door.Tag, L($"mono.guild.hall_type.{door.Type}")));
            var size = Assets.FontSmall.MeasureString(text);
            var pos = new Vector2(screen.X - size.X / 2f, screen.Y - size.Y);
            Gfx.Text(sb, Assets.FontSmall, text, pos + Vector2.One, Color.Black * 0.6f);
            Gfx.Text(sb, Assets.FontSmall, text, pos, new Color(150, 220, 160));
        }
    }

    /// <summary>The shop stall within reach, if any (the nearest).</summary>
    private ShopSpotState? NearbyShop()
    {
        if (_remote == null) return null;
        var me = new System.Numerics.Vector2(_pos.X, _pos.Z);
        return _remote.ShopSpots
            .Select(s => (Spot: s, Dist: System.Numerics.Vector2.Distance(me, new(s.X, s.Z))))
            .Where(x => x.Dist <= Myria.Mono.Lib.Trading.ShopRules.BrowseRange)
            .OrderBy(x => x.Dist).Select(x => x.Spot).FirstOrDefault();
    }

    /// <summary>Words a shop notice's arguments: reasons, item names and prices.</summary>
    private static void ShopChatArgs(string? code, object[] args)
    {
        static string Coins(object o) => long.TryParse(o.ToString(), out long b) ? new Money(b).ToString() : o.ToString() ?? "";
        switch (code)
        {
            case ChatCodes.ShopRefused when args.Length > 0:
                args[0] = L($"mono.shop.reason.{args[0]}");
                break;
            case ChatCodes.ShopSold when args.Length >= 5:
                args[1] = WorldDataService.GetItemName(args[1].ToString() ?? "");
                args[3] = Coins(args[3]);
                args[4] = Coins(args[4]);
                break;
            case ChatCodes.ShopBought when args.Length >= 3:
                args[0] = WorldDataService.GetItemName(args[0].ToString() ?? "");
                args[2] = Coins(args[2]);
                break;
        }
    }

    /// <summary>The own shop's window: stock it from the bags, price lines, take them back, close
    /// the shop. Escape (or Done) only closes the window; the shop stays.</summary>
    private void HandleOwnShopWindow(ShopState shop, MouseState ms, KeyboardState kb)
    {
        var remote = _remote!;
        var bags = _player.Inventory.Items;
        if (kb.IsKeyDown(Keys.Escape) && !_prevKb.IsKeyDown(Keys.Escape)) { _ownShopOpen = false; return; }
        int wheel = ms.ScrollWheelValue - _prevMouse.ScrollWheelValue;
        if (wheel != 0) _shopWindow.Scroll(Math.Sign(wheel), ms.Position, _sw, _sh, bags.Count, shop.Stock.Count);

        bool left  = ms.LeftButton  == ButtonState.Released && _prevMouse.LeftButton  == ButtonState.Pressed;
        bool right = ms.RightButton == ButtonState.Released && _prevMouse.RightButton == ButtonState.Pressed;
        if (!left && !right) return;
        var action = _shopWindow.Click(ms.Position, right);
        var line = shop.Stock.FirstOrDefault(l => l.Index == action.Index);
        switch (action.Kind)
        {
            case Myria.Mono.UI.ShopActionKind.Deposit or Myria.Mono.UI.ShopActionKind.DepositAll when action.Index < bags.Count:
                var item = bags[action.Index];
                int qty = action.Kind == Myria.Mono.UI.ShopActionKind.DepositAll ? Math.Max(1, item.StackSize) : 1;
                remote.DepositShopItem(new ItemRef(item.Id, action.Index), qty);
                break;
            case Myria.Mono.UI.ShopActionKind.Select: _shopWindow.Select(action.Index); break;
            case Myria.Mono.UI.ShopActionKind.AddPrice when line != null:
                remote.SetShopPrice(line.Index, line.ItemId,
                    Math.Min(Myria.Mono.Lib.Trading.ShopRules.MaxUnitPrice, (line.Price ?? 0) + action.Amount));
                break;
            case Myria.Mono.UI.ShopActionKind.OffSale when line != null:     remote.SetShopPrice(line.Index, line.ItemId, 0); break;
            case Myria.Mono.UI.ShopActionKind.Withdraw when line != null:    remote.WithdrawShopItem(line.Index, line.ItemId, 1); break;
            case Myria.Mono.UI.ShopActionKind.WithdrawAll when line != null: remote.WithdrawShopItem(line.Index, line.ItemId, line.Quantity); break;
            case Myria.Mono.UI.ShopActionKind.CloseShop: remote.CloseShop(); break;
            case Myria.Mono.UI.ShopActionKind.Done:      _ownShopOpen = false; break;
        }
    }

    /// <summary>Someone else's shop: pick a listing and an amount, Buy. Walking away, Escape or
    /// Done close it.</summary>
    private void HandleBrowseWindow(ShopView view, MouseState ms, KeyboardState kb)
    {
        var remote = _remote!;
        bool stillThere = remote.ShopSpots.Any(s => string.Equals(s.Owner, view.Owner, StringComparison.OrdinalIgnoreCase)
            && System.Numerics.Vector2.Distance(new(_pos.X, _pos.Z), new(s.X, s.Z)) <= Myria.Mono.Lib.Trading.ShopRules.BrowseRange + 1f);
        if (!stillThere || (kb.IsKeyDown(Keys.Escape) && !_prevKb.IsKeyDown(Keys.Escape))) { remote.StopBrowsingShop(); return; }
        int wheel = ms.ScrollWheelValue - _prevMouse.ScrollWheelValue;
        if (wheel != 0) _shopWindow.Scroll(Math.Sign(wheel), ms.Position, _sw, _sh, 0, view.Listings.Count);

        bool left = ms.LeftButton == ButtonState.Released && _prevMouse.LeftButton == ButtonState.Pressed;
        if (!left) return;
        var action = _shopWindow.Click(ms.Position, false);
        var line = view.Listings.FirstOrDefault(l => l.Index == action.Index);
        switch (action.Kind)
        {
            case Myria.Mono.UI.ShopActionKind.Select:  _shopWindow.Select(action.Index); break;
            case Myria.Mono.UI.ShopActionKind.MoreQty when line != null: _shopWindow.ChangeQuantity(+1, line.Quantity); break;
            case Myria.Mono.UI.ShopActionKind.LessQty when line != null: _shopWindow.ChangeQuantity(-1, line.Quantity); break;
            case Myria.Mono.UI.ShopActionKind.Buy when line != null:
                remote.BuyFromShop(view.Owner, line.Index, line.ItemId, Math.Min(_shopWindow.Quantity, line.Quantity));
                break;
            case Myria.Mono.UI.ShopActionKind.Done: remote.StopBrowsingShop(); break;
        }
    }

    private void DrawShopStall(GraphicsDevice gd, ShopSpotState stall)
    {
        // A small raised awning: two coloured quads, gold when open, grey for the own hidden one.
        var col = stall.Open ? new Color(200, 90, 60) : new Color(110, 110, 110);
        float x = stall.X, z = stall.Z;
        float y = TerrainHeights.GetHeight(_heights, _navMesh, _navMesh.FindFaceIndex(new System.Numerics.Vector2(x, z)), x, z);
        const float hs = 0.7f, top = 1.6f;
        var verts = new VertexPositionColor[]
        {
            new(new Vector3(x - hs, y + top, z - hs), col),
            new(new Vector3(x + hs, y + top, z - hs), col),
            new(new Vector3(x - hs, y + top, z + hs), col),
            new(new Vector3(x + hs, y + top, z + hs), col),
            new(new Vector3(x - 0.08f, y, z), Color.SaddleBrown),
            new(new Vector3(x + 0.08f, y, z), Color.SaddleBrown),
            new(new Vector3(x - 0.08f, y + top, z), Color.SaddleBrown),
            new(new Vector3(x + 0.08f, y + top, z), Color.SaddleBrown),
        };
        int[] idx = [0, 1, 2, 1, 3, 2, 0, 2, 1, 1, 2, 3, 4, 5, 6, 5, 7, 6, 4, 6, 5, 5, 6, 7];
        _effect.World = Matrix.Identity;
        foreach (var pass in _effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, verts, 0, verts.Length, idx, 0, idx.Length / 3);
        }
    }

    private void DrawShopLabels(SpriteBatch sb)
    {
        if (_remote == null) return;
        var gd = ScreenManager.Instance.GraphicsDevice;
        foreach (var stall in _remote.ShopSpots)
        {
            float y = TerrainHeights.GetHeight(_heights, _navMesh, _navMesh.FindFaceIndex(new System.Numerics.Vector2(stall.X, stall.Z)), stall.X, stall.Z);
            Vector3 screen = gd.Viewport.Project(new Vector3(stall.X, y + 2.0f, stall.Z), _lastProj, _lastView, Matrix.Identity);
            if (screen.Z >= 1f) continue;
            string text = Assets.SafeString(LF("mono.shop.stall_label", stall.Owner));
            var size = Assets.FontSmall.MeasureString(text);
            var pos = new Vector2(screen.X - size.X / 2f, screen.Y - size.Y);
            Gfx.Text(sb, Assets.FontSmall, text, pos + Vector2.One, Color.Black * 0.6f);
            Gfx.Text(sb, Assets.FontSmall, text, pos, stall.Open ? new Color(240, 170, 120) : Theme.ForegroundDim);
        }
    }

    // ── Sim bridge ────────────────────────────────────────────────────────────

    /// <summary>The client view of a simulated monster, created on first sight with the terrain
    /// height at its position.</summary>
    // ── Ranged monsters' shots (RT3): a short streak from the monster to the player ──────────

    private readonly List<(Vector3 From, float Life)> _shots = new();
    private const float ShotLife = 0.25f;

    private void Shoot(SimMonster from) => _shots.Add((ViewOf(from).Position + new Vector3(0f, 1.2f, 0f), ShotLife));

    private void UpdateShots(float dt)
    {
        for (int i = _shots.Count - 1; i >= 0; i--)
        {
            var (from, life) = _shots[i];
            if ((life -= dt) <= 0f) _shots.RemoveAt(i);
            else _shots[i] = (from, life);
        }
    }

    private void DrawShots(GraphicsDevice gd)
    {
        if (_shots.Count == 0) return;
        var to = _pos + new Vector3(0f, 1.1f, 0f);
        var verts = new List<VertexPositionColor>();
        var idx = new List<int>();
        foreach (var (from, life) in _shots)
        {
            // A thin quad facing up and one facing sideways, so it reads from any camera angle.
            var col = new Color(255, 220, 140) * (life / ShotLife);
            var dir = to - from;
            if (dir.LengthSquared() < 0.01f) continue;
            var side = Vector3.Normalize(Vector3.Cross(dir, Vector3.Up)) * 0.06f;
            var up = new Vector3(0f, 0.06f, 0f);
            foreach (var w in new[] { side, up })
            {
                int n = verts.Count;
                verts.Add(new(from - w, col)); verts.Add(new(from + w, col));
                verts.Add(new(to - w, col));   verts.Add(new(to + w, col));
                idx.AddRange([n, n + 1, n + 2, n + 1, n + 3, n + 2, n, n + 2, n + 1, n + 1, n + 2, n + 3]);
            }
        }
        if (idx.Count == 0) return;
        _effect.World = Matrix.Identity;
        foreach (var pass in _effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, verts.ToArray(), 0, verts.Count, idx.ToArray(), 0, idx.Count / 3);
        }
    }

    private float _battleMusicHold;

    /// <summary>Picks the music for where the player is: battle while a monster is after them (and
    /// a few seconds after), the death tune while dead, otherwise by place (town, dungeon, hall, field).</summary>
    private void UpdateMusic(float dt)
    {
        bool fighting = _monsters.Any(m => m.IsAlive && TargetOf(m) is { } who
                                          && string.Equals(who, _player.Name, StringComparison.OrdinalIgnoreCase));
        _battleMusicHold = fighting ? 6f : Math.Max(0f, _battleMusicHold - dt);
        string ctx = _isDead               ? "death"
                   : _battleMusicHold > 0f ? "battle"
                   : Indoors               ? "interior"
                   : _currentTerrain switch
                     {
                         "city"              => "town",
                         "cave" or "dungeon" => "dungeon",
                         _                   => "field",
                     };
        MusicPlayer.SetContext(ctx);
    }

    private static string PlayCoins(string text) { AudioService.Play(Sfx.Coins, 0.6f); return text; }

    /// <summary>Creates the models on first sight and advances their animations (player, other
    /// players, monsters, NPCs). Without Data/models nothing happens and the boxes are drawn.</summary>
    private void UpdateAvatars(float dt)
    {
        if (_models is null) return;
        var cfg = _models.Config;

        if (_playerAvatarClass != _player.Class)
        {
            _playerAvatarClass = _player.Class;
            _playerAvatar = _models.Create(cfg.ForClass(_player.Class));
        }
        _playerAvatar?.Update(dt, _pos, _isDead);

        var seen = new HashSet<int>();
        foreach (var other in _host.OtherPlayers)
        {
            seen.Add(other.Id);
            if (!_otherAvatars.TryGetValue(other.Id, out var entry) || entry.Class != other.Class)
                entry = (_models.Create(cfg.ForClass(other.Class)), other.Class, 0f);
            if (entry.Avatar is { } av)
            {
                // Snapshots say whether they're fighting, not each swing: swing every 1.4 s meanwhile.
                entry.NextSwing -= dt;
                if (other.Attacking && !other.IsDead && entry.NextSwing <= 0f) { av.Attack(); entry.NextSwing = 1.4f; }
                av.Update(dt, PositionOf(other), other.IsDead);
            }
            _otherAvatars[other.Id] = entry;
        }
        foreach (int gone in _otherAvatars.Keys.Where(id => !seen.Contains(id)).ToList()) _otherAvatars.Remove(gone);

        foreach (var m in _monsters)
        {
            if (!m.AvatarResolved) { m.AvatarResolved = true; m.Avatar = _models.Create(cfg.ForMonster(m.Data.Name)); }
            m.Avatar?.Update(dt, m.Position, !m.IsAlive);
        }

        foreach (var npc in _npcs.Concat(_worldNpcs))
        {
            if (!npc.AvatarResolved) { npc.AvatarResolved = true; npc.Avatar = _models.Create(cfg.ForNpc(npc.Source?.Id ?? npc.Name)); }
            if (npc.Avatar is not { } av) continue;
            var to = _pos - npc.Position; to.Y = 0f;
            float target = to.LengthSquared() < 64f ? MathF.Atan2(to.X, to.Z) : npc.Yaw;
            float diff = MathHelper.WrapAngle(target - npc.Yaw);
            npc.Yaw += diff * Math.Min(1f, dt * 5f);
            av.Update(dt, npc.Position);
        }
    }

    private WorldMonster ViewOf(SimMonster sim)
    {
        if (_monsterViews.TryGetValue(sim, out var view)) return view;
        float h = TerrainHeights.GetHeight(_heights, _navMesh, sim.SpawnFace, sim.Position.X, sim.Position.Y);
        view = new WorldMonster(sim, h);
        _monsterViews[sim] = view;
        return view;
    }

    /// <summary>Copies the sim's player position and facing into the client's view (plus height).</summary>
    private void SyncPlayerFromSim()
    {
        var p = _simPlayer.Position;
        int face = _currentFace >= 0 ? _currentFace : _navMesh.FindFaceIndex(p);
        _pos = new Vector3(p.X, TerrainHeights.GetHeight(_heights, _navMesh, face, p.X, p.Y), p.Y);
        _yaw = _simPlayer.Yaw;
    }

    /// <summary>Turns what the sim reported into the screen's feedback (text, sound, effects).</summary>
    private void ApplySimEvents()
    {
        foreach (var e in _host.DrainEvents())
        {
            switch (e)
            {
                case MonsterDamagedEvent d when d.Source == DamageSource.AutoAttack:
                    AudioService.Play(Sfx.Hit, d.Crit ? 0.7f : 0.5f, d.Crit ? -0.2f : (Random.Shared.NextSingle() - 0.5f) * 0.2f);
                    _playerAvatar?.Attack();
                    ViewOf(d.Monster).Avatar?.Hit();
                    AddWorldText(d.Crit ? LF("mono.world.crit", d.Damage) : $"-{d.Damage}",
                                 d.Crit ? new Color(255, 200, 60) : new Color(220, 120, 80), HeadOf(ViewOf(d.Monster)));
                    break;
                case MonsterDamagedEvent d when d.Source == DamageSource.Skill:
                    AudioService.Play(Sfx.Hit, 0.55f, -0.1f);
                    ViewOf(d.Monster).Avatar?.Hit();
                    AddWorldText($"-{d.Damage}", new Color(220, 80, 80), HeadOf(ViewOf(d.Monster)));
                    break;
                case MonsterDamagedEvent d when d.Source == DamageSource.AreaSkill:
                    ViewOf(d.Monster).HitFlashTimer = 0.22f;
                    break;
                case MonsterDamagedEvent d when d.Source == DamageSource.Poison:
                    ShowInfo(LF("mono.world.poison_tick", d.Damage), new Color(80, 200, 80));
                    break;
                case MissedEvent:
                    _playerAvatar?.Attack();
                    ShowInfo(L("mono.world.miss"), new Color(180, 180, 180));
                    break;
                case DodgedEvent dodged:
                    ViewOf(dodged.Monster).Avatar?.Attack();
                    AddWorldText(L("mono.world.dodge"), new Color(170, 200, 230), PlayerHead);
                    if (dodged.Monster.IsRanged) Shoot(dodged.Monster);
                    break;
                case EffectAppliedEvent fx:
                    ShowEffect(fx);
                    break;
                case ManaRestoredEvent mana:
                    AddWorldText(LF("mono.world.mana_mp", mana.Amount), new Color(60, 120, 210), PlayerHead);
                    break;
                case AreaHitEvent a:
                    AddFloatText(LF("mono.world.aoe_hit", a.TotalDamage, a.Hits), new Color(220, 160, 60));
                    break;
                case HealedEvent h:
                    AddWorldText(LF("mono.world.heal_hp", h.Amount), new Color(80, 200, 80), PlayerHead);
                    break;
                case SkillCastEvent:
                    _playerAvatar?.Cast();
                    AudioService.Play(Sfx.SkillCast, 0.55f);
                    break;
                case MonsterKilledEvent k:
                    AudioService.Play(Sfx.MonsterDeath, 0.5f);
                    PresentKill(KillSummary.From(k));
                    break;
                case RemoteKillEvent rk:
                    AudioService.Play(Sfx.MonsterDeath, 0.5f);
                    PresentKill(rk.Summary);
                    break;
                case WaypointDiscoveredEvent wd:
                    ShowQuestMsg(LF("mono.world.waypoint_discovered", wd.Waypoint.Name), new Color(100, 180, 255));
                    break;
                case TravelledEvent tr:
                    UpdateFace(_simPlayer.Face, announce: true);
                    AddFloatText(LF("mono.world.travelled", tr.Waypoint.Name), new Color(100, 180, 255));
                    break;
                case SkillRefusedEvent sr:
                    ShowSkillRefusal(sr.Result);
                    break;
                case TravelRefusedEvent trr:
                    ShowTravelRefusal(trr.Result);
                    break;
                case DisconnectedEvent dc:
                    LeaveOnline(dc.Reason);
                    return;
                case PlayerHitEvent hit:
                    AudioService.Play(Sfx.PlayerHurt, 0.45f);
                    ViewOf(hit.Monster).Avatar?.Attack();
                    _playerAvatar?.Hit();
                    AddWorldText(LF("mono.world.dmg_hp", hit.Damage), new Color(200, 80, 60), PlayerHead);
                    if (hit.Monster.IsRanged) Shoot(hit.Monster);
                    break;
                case PlayerDiedEvent:
                    OnPlayerDied();
                    break;
                case MoveDeniedEvent denied:
                    AddFloatText(WorldDataService.DeniedReason(_player, denied.Room), new Color(200, 80, 80));
                    break;
                case FaceChangedEvent f:
                    UpdateFace(f.ToFace, announce: true);
                    break;
            }
        }
    }

    /// <summary>Feedback for a Lib effect a skill applied: the common ones by their own text, the
    /// rest by the effect's name.</summary>
    private void ShowEffect(EffectAppliedEvent fx)
    {
        switch (fx.Effect.Type)
        {
            case EffectType.Poison:  ShowInfo(L("mono.world.poisoned"), new Color(60, 200, 60));   break;
            case EffectType.Stun:    ShowInfo(L("mono.world.stunned"), new Color(140, 140, 220));  break;
            case EffectType.Silence: ShowInfo(L("mono.world.silenced"), new Color(170, 120, 200)); break;
            default:
                ShowInfo(LF(fx.Monster == null ? "mono.world.effect_self" : "mono.world.effect_target", fx.Effect.Name),
                         new Color(200, 190, 140));
                break;
        }
    }

    // ── Room tracking ─────────────────────────────────────────────────────────

    private void UpdateFace(int faceIndex, bool announce)
    {
        _currentFace = faceIndex;
        if (faceIndex >= 0) _visitedFaces.Add(faceIndex);
        var face     = faceIndex >= 0 ? _navMesh.Faces[faceIndex] : null;

        _currentRoom = face?.RoomId.HasValue == true
            ? WorldDataService.GetRoom(face.RoomId.Value) : null;
        // Keep the character's room current, not only at save time: Lib rules read it (room-bound
        // quest objectives, for one).
        if (_currentRoom != null) _player.CurrentRoomId = _currentRoom.Id;

        _roomName = _currentRoom != null
            ? WorldDataService.GetRoomName(_currentRoom)
            : face?.RoomName ?? "";

        // Zone / terrain transition
        string newTerrain = face?.Terrain ?? "grass";
        if (newTerrain != _currentTerrain)
        {
            bool enteringUnderground = newTerrain is "dungeon" or "cave";
            bool leavingUnderground  = _currentTerrain is "dungeon" or "cave";

            if (announce && (enteringUnderground || leavingUnderground))
            {
                string zoneLabel = enteringUnderground
                    ? LF("mono.world.entering", _roomName)
                    : L("mono.world.returning_surface");
                _zoneOverlay.Trigger(WorldDataService.AsciiSafe(zoneLabel));
                AudioService.Play(Sfx.EnterDungeon, 0.7f);
            }

            _currentTerrain = newTerrain;
            AudioService.SetAmbientZone(_currentTerrain);
        }

        if (announce && _roomName.Length > 0)
        {
            _roomNameTimer = RoomNameTime;   // the banner says "hostile area" under the name itself
        }

        // Waypoint discovery is the simulation's (WaypointDiscoveredEvent), the realm's online.

        // Swap monster list to the current face's pool (spawn if first visit)
        _monsters = GetOrSpawnMonsters(faceIndex);

        // Swap NPC list for this face
        _npcs = GetOrSpawnNpcs(faceIndex);

        // Swap gather node list for this face
        _gatherNodes = GetOrSpawnGatherNodes(faceIndex);

        // Clear any target that no longer belongs to this face
        if (_target != null && !_monsters.Contains(_target))
            _target = null;
    }

    /// <summary>Views of the monsters on a face. The sim decides which monsters exist (spawning them
    /// on first visit, at any time of day).</summary>
    private List<WorldMonster> GetOrSpawnMonsters(int faceIndex)
    {
        var sims = _host.MonstersOnFace(faceIndex);
        // Online, monster mirrors come and go with snapshots: forget the views of ones that left.
        if (Online && _monsterViews.Count > sims.Count)
            foreach (var gone in _monsterViews.Keys.Where(k => !sims.Contains(k)).ToList())
                _monsterViews.Remove(gone);
        return sims.Select(ViewOf).ToList();
    }

    private List<WorldNpc> GetOrSpawnNpcs(int faceIndex)
    {
        if (faceIndex < 0) return new();
        if (_faceNpcs.TryGetValue(faceIndex, out var cached)) return cached;

        var list = _worldNpcs
            .Where(n => _navMesh.FindFaceIndex(new Vector2(n.Position.X, n.Position.Z)) == faceIndex)
            .ToList();
        _faceNpcs[faceIndex] = list;
        return list;
    }

    private List<WorldGatherNode> GetOrSpawnGatherNodes(int faceIndex)
    {
        if (faceIndex < 0) return new();
        if (_faceGatherNodes.TryGetValue(faceIndex, out var cached)) return cached;

        var face = _navMesh.Faces[faceIndex];
        var room = face.RoomId.HasValue ? WorldDataService.GetRoom(face.RoomId.Value) : null;

        var list = new List<WorldGatherNode>();
        foreach (var p in face.GatherNodes)
        {
            var spot = room?.GatheringSpots.FirstOrDefault(s => s.Type == p.Type);
            list.Add(new WorldGatherNode(p.Type, new Vector3(p.X, 0f, p.Z), p.Label, spot));
        }

        _faceGatherNodes[faceIndex] = list;
        return list;
    }

    private void HandleGather()
    {
        if (_nearbyNode == null) return;

        if (_nearbyNode.IsDepleted)
        {
            AddFloatText(LF("mono.world.node_depleted", _nearbyNode.Label), new Color(160, 140, 100));
            return;
        }

        if (_nearbyNode.Spot == null || _currentRoom == null)
        {
            AddFloatText(L("mono.world.nothing_to_gather"), Theme.ForegroundDim);
            return;
        }

        var node = _nearbyNode; // the player may walk off before an online result arrives
        _runner.Run(_actions.GatherAsync(_currentRoom.Id), r =>
        {
            if (r.Success)
            {
                node.TryConsume(); // the node's visual charges are client-side presentation
                AudioService.Play(node.Type switch
                {
                    GatheringType.Ore  => Sfx.GatherOre,
                    GatheringType.Tree => Sfx.GatherWood,
                    _                  => Sfx.GatherHerb,
                }, 0.6f);
                AddFloatText($"+ {node.Label}", new Color(120, 200, 120));
                return;
            }
            switch (r.Reason)
            {
                case "no_tool":
                    string toolHint = node.Type switch
                    {
                        GatheringType.Ore  => L("mono.world.need_pickaxe"),
                        GatheringType.Tree => L("mono.world.need_axe"),
                        _                  => L("mono.world.need_tool"),
                    };
                    AddFloatText(toolHint, new Color(200, 165, 60));
                    break;
                case "inventory_full":
                    AddFloatText(L("mono.world.inventory_full"), new Color(200, 80, 60));
                    break;
                case "skill_too_low": // spots can require a job skill level (Lib v0.3)
                    AddFloatText(L("mono.world.gather_skill_low"), new Color(200, 165, 60));
                    break;
                case "in_combat":
                    AddFloatText(L("mono.world.gather_in_combat"), new Color(200, 120, 60));
                    break;
                case "dead":
                    AddFloatText(L("mono.world.gather_dead"), new Color(200, 80, 60));
                    break;
                default: // depleted, no_spots, wrong_room
                    AddFloatText(LF("mono.world.node_depleted", node.Label), new Color(160, 140, 100));
                    break;
            }
        });
    }

    // ── Targeting ─────────────────────────────────────────────────────────────

    private void SelectNearestTarget()
    {
        WorldMonster? nearest  = null;
        float         bestDist = float.MaxValue;
        Vector3       flat     = new(_pos.X, 0f, _pos.Z);

        foreach (var m in _monsters)
        {
            if (!m.IsAlive || m == _target) continue;
            float d = Vector3.Distance(flat, new Vector3(m.Position.X, 0f, m.Position.Z));
            if (d < bestDist) { bestDist = d; nearest = m; }
        }

        if (nearest != null) _target = nearest;
    }

    private WorldMonster? TryPickTarget(int mouseX, int mouseY)
    {
        var gd = ScreenManager.Instance.GraphicsDevice;

        // Rebuild matrices to match Draw
        float cosP      = MathF.Cos(_camPitch);
        Vector3 headPos = _pos + new Vector3(0f, 1.4f, 0f);
        Vector3 camOff  = new Vector3(
            MathF.Sin(_camYaw) * cosP * CamDist,
           -MathF.Sin(_camPitch) * CamDist,
            MathF.Cos(_camYaw) * cosP * CamDist);

        Matrix view = Matrix.CreateLookAt(headPos + camOff, headPos, Vector3.Up);
        Matrix proj = Matrix.CreatePerspectiveFieldOfView(
            MathHelper.ToRadians(70f), (float)_sw / _sh, 0.05f, 600f);

        Vector3 nearPt = gd.Viewport.Unproject(new Vector3(mouseX, mouseY, 0f), proj, view, Matrix.Identity);
        Vector3 farPt  = gd.Viewport.Unproject(new Vector3(mouseX, mouseY, 1f), proj, view, Matrix.Identity);
        Vector3 ray    = Vector3.Normalize(farPt - nearPt);

        WorldMonster? best    = null;
        float         bestDist = float.MaxValue;
        foreach (var m in _monsters)
        {
            if (!m.IsAlive) continue;
            float t = RaySphere(nearPt, ray, m.Position + new Vector3(0f, 0.9f, 0f), 0.65f);
            if (t >= 0f && t < bestDist) { bestDist = t; best = m; }
        }
        _target = best;   // null clears the target if clicking empty space
        return best;
    }

    private static float RaySphere(Vector3 origin, Vector3 dir, Vector3 center, float r)
    {
        Vector3 oc = origin - center;
        float b = Vector3.Dot(oc, dir);
        float c = Vector3.Dot(oc, oc) - r * r;
        float d = b * b - c;
        return d < 0f ? -1f : -b - MathF.Sqrt(d);
    }

    // ── Skills ────────────────────────────────────────────────────────────────

    /// <summary>Asks the sim to use a skill: it casts now, or queues it and walks into range.
    /// Feedback for refusals is shown here; hits, kills and heals arrive as sim events.</summary>
    private void TryActivateSkill(Skill skill) => ShowSkillRefusal(_host.UseSkill(skill));

    /// <summary>Feedback for a refused skill: right away offline, when the realm answers online.</summary>
    private void ShowSkillRefusal(SkillUse result)
    {
        switch (result)
        {
            case SkillUse.NotReady:      AddFloatText(L("mono.world.not_ready"), Theme.ForegroundDim);          break;
            case SkillUse.NotEnoughMana: AddFloatText(L("mono.world.not_enough_mana"), new Color(60, 120, 210)); break;
            case SkillUse.NoTarget:      AddFloatText(L("mono.world.no_target"), new Color(200, 100, 60));       break;
            case SkillUse.Stunned:       AddFloatText(L("mono.world.cant_act_stunned"), new Color(140, 140, 220)); break;
            case SkillUse.Silenced:      AddFloatText(L("mono.world.cant_cast_silenced"), new Color(170, 120, 200)); break;
        }
    }

    // GM1/GM3/GM6: presents a kill. The sim already paid the rewards (Myria.Mono.Lib's KillRewards;
    // the realm online): XP, quest kill progress and loot. Items that didn't fit a full inventory
    // lie at the kill site (the sim's, the realm's online), picked up later with Interact.
    private void PresentKill(KillSummary kill)
    {
        // No XP: you fell in the fight and the others finished it (P3; quests still count).
        AddFloatText(kill.Xp > 0 ? LF("mono.world.defeated", kill.Xp) : L("mono.world.defeated_fallen"), Theme.GoldSoft);
        foreach (var quest in kill.QuestNames)
            AddFloatText(LF("mono.world.quest_complete", WorldDataService.Localize(quest)), Theme.GoldSoft);

        // MP5: the loot lies on the ground; the side with the most damage owns it.
        if (kill.LootMaster is { } master)
            AddFloatText(LF("mono.world.loot_to_master", master), new Color(120, 180, 255));
        else if (kill.Loot.Count > 0)
            AddFloatText(LF("mono.world.loot_on_ground", LootText(kill.Loot)), new Color(170, 210, 120));
    }

    private static string LootText(IEnumerable<LootLine> loot)
        => string.Join(", ", loot.Select(l => l.Count > 1 ? $"{l.Count} {WorldDataService.GetItemName(l.Name)}"
                                                          : WorldDataService.GetItemName(l.Name)));

    /// <summary>Interact near your loot: the sim (the realm online) picks up what fits.</summary>
    private void TryPickupNearbyLoot()
    {
        _runner.Run(_host.PickUpLootAsync(), r =>
        {
            if (!r.Nearby) { ShowInfo(L("mono.world.nothing_nearby"), Theme.ForegroundDim); return; }
            if (r.PickedUp.Count > 0) AudioService.Play(Sfx.PickUp, 0.6f);
            foreach (var line in r.PickedUp)
            {
                string name = WorldDataService.GetItemName(line.Name);
                ShowInfo(line.Count > 1 ? $"+ {line.Count} {name}" : $"+ {name}", new Color(180, 220, 120));
            }
            if (r.Full) ShowInfo(L("mono.world.inventory_full"), Theme.Error);
        });
    }

    private bool IsNearLoot() => _host.LootSpots.Any(spot =>
        System.Numerics.Vector2.Distance(new(_pos.X, _pos.Z), spot) <= WorldSim.PickupRange);

    // ── Death / respawn ───────────────────────────────────────────────────────

    /// <summary>The sim reported the player's death (it already cleared combat state and applied
    /// the death XP penalty, GM5). Only the screen's side remains.</summary>
    private void OnPlayerDied()
    {
        _deathTimer = DeathRespawnDelay;
        _floatTexts.Clear();
    }

    private WorldWaypoint? NearbyWaypoint()
        => _waypoints.FirstOrDefault(w =>
            Vector3.Distance(new Vector3(_pos.X, 0f, _pos.Z), new Vector3(w.Position.X, 0f, w.Position.Z))
            <= WorldWaypoint.InteractRange);

    /// <summary>Asks the host to travel to <paramref name="wp"/>'s shrine. The simulation checks it
    /// (standing at a shrine, destination discovered) and reports the trip as a TravelledEvent;
    /// online the realm decides and refusals come back as TravelRefusedEvent.</summary>
    private void TravelTo(WorldWaypoint wp) => ShowTravelRefusal(_host.TravelTo(wp.RoomId));

    private void ShowTravelRefusal(TravelResult result)
    {
        if (result != TravelResult.Travelled)
            AddFloatText(L("mono.world.travel_refused"), Theme.Error);
    }

    /// <summary>The realm ended the game connection (kick, ban, revoked login, or it went away):
    /// back to the character list, saying why.</summary>
    private void LeaveOnline(string? reason)
    {
        string notice = L(reason switch
        {
            KickReasons.Banned         => "mono.online.left.banned",
            KickReasons.SessionRevoked => "mono.online.left.session_revoked",
            KickReasons.AccountDeleted or KickReasons.AccountRenamed => "mono.online.left.account_changed",
            KickReasons.Kicked         => "mono.online.left.kicked",
            _                          => "mono.online.left.connection_lost",
        });
        OnlineCharacterSelectScreen.PendingNotice = notice;   // shown when the list reappears
        ScreenManager.Instance.GoBack();
    }

    /// <summary>Back to life at the nearest discovered waypoint (the simulation's rule; online the
    /// realm's record of discoveries), with full HP/MP.</summary>
    private void Respawn()
    {
        _host.Respawn();
        if (Online)
        {
            // The realm's next snapshot brings the player back; ask again only if it doesn't.
            _deathTimer = 1f;
            return;
        }
        UpdateFace(_navMesh.FindFaceIndex(_simPlayer.Position), announce: false);
        SyncPlayerFromSim();
    }

    // ── Draw ──────────────────────────────────────────────────────────────────

    public override void Draw(SpriteBatch sb)
    {
        var gd = ScreenManager.Instance.GraphicsDevice;

        // First thing in the frame: re-render the world map for a new window size if it (or
        // fast travel, which shows the same texture) is on screen. It switches render targets,
        // which must not happen after drawing to the back buffer has started.
        _worldMap.Prepare(gd.Viewport.Width, gd.Viewport.Height, visible: _worldMap.IsOpen || _fastTravel.IsOpen);

        gd.Clear(_weather.SkyColor);

        gd.DepthStencilState = DepthStencilState.Default;
        gd.RasterizerState   = RasterizerState.CullClockwise;   // fronts are counter-clockwise (glTF and MeshBuilder)
        gd.BlendState        = BlendState.Opaque;
        // Wrap (not Clamp) so every textured mesh's UVs — computed from world-space
        // edge lengths in MeshBuilder/NavMeshRenderer — repeat instead of stretching
        // a single texel across the whole surface.
        gd.SamplerStates[0]  = SamplerState.LinearWrap;

        float cosP     = MathF.Cos(_camPitch);
        Vector3 headPos = _pos + new Vector3(0f, 1.4f, 0f);
        Vector3 camOff  = new Vector3(
            MathF.Sin(_camYaw) * cosP * CamDist,
           -MathF.Sin(_camPitch) * CamDist,
            MathF.Cos(_camYaw) * cosP * CamDist);

        Matrix view = Matrix.CreateLookAt(headPos + camOff, headPos, Vector3.Up);
        Matrix proj = Matrix.CreatePerspectiveFieldOfView(
            MathHelper.ToRadians(70f), (float)_sw / _sh, 0.05f, 600f);

        _effect.View       = view;
        _effect.Projection = proj;
        _lastView = view;
        _lastProj = proj;
        _frustum.Matrix = view * proj;
        _cameraPos = headPos + camOff;
        _frameNo++;
        _weather.ApplyFog(_effect);   // distance fog from the weather; fades into SkyColor

        // Navmesh floor
        _navRenderer.Draw(gd, _effect);

        gd.RasterizerState = RasterizerState.CullClockwise;
        _effect.TextureEnabled = true;

        // Worn dirt path strips connecting rooms, and monster-spawn clearing decals —
        // both drawn flush against the floor, before props/characters on top of them.
        _paths.Draw(gd, _effect);
        _spawnZones.Draw(gd, _effect);

        // Every prop/character mesh below shares the same neutral grain texture,
        // multiplied by each mesh's own per-face vertex-color shading.
        _effect.Texture = ProceduralTextures.Detail;

        // World decorations (trees, rocks, pillars, etc.)
        _decorations.Draw(gd, _effect);
        _scenery?.Batch.Draw(gd, _effect);

        // NPCs
        foreach (var npc in _npcs)
        {
            if (npc.Avatar is { } npcAvatar)
            {
                if (Visible(npc.Position, npcAvatar.Height, out bool reskin))
                    npcAvatar.Draw(gd, _effect, npcAvatar.WorldAt(npc.Position, npc.Yaw), reskin: reskin);
                continue;
            }
            _effect.World = Matrix.CreateTranslation(npc.Position);
            foreach (var pass in _effect.CurrentTechnique.Passes)
            {
                pass.Apply();
                gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList,
                    npc.MeshVerts, 0, npc.MeshVerts.Length,
                    npc.MeshIdx,   0, npc.MeshIdx.Length / 3);
            }
        }

        // Gather nodes
        foreach (var node in _gatherNodes)
        {
            _effect.World = Matrix.CreateTranslation(node.Position);
            foreach (var pass in _effect.CurrentTechnique.Passes)
            {
                pass.Apply();
                gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList,
                    node.MeshVerts, 0, node.MeshVerts.Length,
                    node.MeshIdx,   0, node.MeshIdx.Length / 3);
            }
        }

        // Monsters
        foreach (var m in _monsters)
        {
            if (!m.IsAlive) continue;

            // Target ring (plain vertex-colored line loop — no texture stage)
            if (m == _target)
            {
                _effect.TextureEnabled = false;
                DrawTargetRing(gd, m.Position);
                _effect.TextureEnabled = true;
            }

            // Status overlay (additive): white flash on hit, dim colour tint for poison/stun
            float flashAmt  = m.HitFlashTimer > 0f ? Math.Clamp(m.HitFlashTimer / 0.18f, 0f, 1f) : 0f;
            Color overlayCol = m.HitFlashTimer > 0f ? Color.White
                             : m.IsPoisoned         ? new Color(30, 130, 30)
                             : m.IsStunned           ? new Color(60, 60, 160)
                             : Color.Transparent;

            if (m.Avatar is { } monsterAvatar)
            {
                if (!Visible(m.Position, monsterAvatar.Height, out bool reskin)) continue;
                float oa0 = m.HitFlashTimer > 0f ? flashAmt * 0.6f : 0.30f;
                monsterAvatar.Draw(gd, _effect, monsterAvatar.WorldAt(m.Position, m.Yaw),
                                   overlayCol == Color.Transparent ? null : overlayCol * oa0, reskin || m == _target);
                continue;
            }

            _effect.World = Matrix.CreateRotationY(m.Yaw) * Matrix.CreateTranslation(m.Position);
            foreach (var pass in _effect.CurrentTechnique.Passes)
            {
                pass.Apply();
                gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList,
                    m.MeshVerts, 0, m.MeshVerts.Length,
                    m.MeshIdx,   0, m.MeshIdx.Length / 3);
            }

            if (overlayCol != Color.Transparent)
            {
                float oa = m.HitFlashTimer > 0f ? flashAmt * 0.85f : 0.30f;
                _effect.TextureEnabled = false;
                DrawMonsterOverlay(gd, m, overlayCol * oa);
                _effect.TextureEnabled = true;
            }
        }

        // Character: the model (which plays its death), or the box figure (hidden while dead)
        if (_playerAvatar != null)
            _playerAvatar.Draw(gd, _effect, _playerAvatar.WorldAt(_pos, _yaw));
        else if (!_isDead)
        {
            _effect.World = Matrix.CreateRotationY(_yaw) * Matrix.CreateTranslation(_pos);
            foreach (var pass in _effect.CurrentTechnique.Passes)
            {
                pass.Apply();
                gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList,
                    _playerVerts, 0, _playerVerts.Length,
                    _playerIdx,   0, _playerIdx.Length / 3);
            }
        }

        // Other players (online, P3): the same figure in other colours, hidden while dead
        foreach (var other in _host.OtherPlayers)
        {
            if (_otherAvatars.TryGetValue(other.Id, out var oa) && oa.Avatar is { } otherAvatar)
            {
                if (Visible(PositionOf(other), otherAvatar.Height, out bool reskin))
                    otherAvatar.Draw(gd, _effect, otherAvatar.WorldAt(PositionOf(other), other.Yaw), reskin: reskin);
                continue;
            }
            if (other.IsDead) continue;
            _effect.World = Matrix.CreateRotationY(other.Yaw) * Matrix.CreateTranslation(PositionOf(other));
            foreach (var pass in _effect.CurrentTechnique.Passes)
            {
                pass.Apply();
                gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList,
                    _otherPlayerVerts, 0, _otherPlayerVerts.Length,
                    _playerIdx,        0, _playerIdx.Length / 3);
            }
        }

        // Loot drops (flat quads on the floor — plain vertex-colored, no texture stage)
        _effect.TextureEnabled = false;
        foreach (var spot in _host.LootSpots)
            DrawLootDrop(gd, spot);
        if (_remote != null)
        {
            foreach (var stall in _remote.ShopSpots) DrawShopStall(gd, stall);
            foreach (var door in _remote.GuildDoors) DrawGuildDoor(gd, door);
        }
        DrawShots(gd);
        if (_interiorIdx.Length > 0)
        {
            _effect.World = Matrix.Identity;
            foreach (var pass in _effect.CurrentTechnique.Passes)
            {
                pass.Apply();
                gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, _interiorVerts, 0, _interiorVerts.Length,
                                             _interiorIdx, 0, _interiorIdx.Length / 3);
            }
        }
        _effect.TextureEnabled = true;

        // Waypoint shrines (each WorldWaypoint has its own mesh)
        _effect.World = Matrix.Identity;
        foreach (var wp in _waypoints)
        {
            _effect.World = Matrix.CreateTranslation(wp.Position);
            foreach (var pass in _effect.CurrentTechnique.Passes)
            {
                pass.Apply();
                gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList,
                    wp.MeshVerts, 0, wp.MeshVerts.Length,
                    wp.MeshIdx,   0, wp.MeshIdx.Length / 3);
            }
        }
        _effect.World = Matrix.Identity;

        // NPCs (static entities; a model turns toward a nearby player)
        foreach (var npc in _worldNpcs)
        {
            if (npc.Avatar is { } npcAvatar)
            {
                if (Visible(npc.Position, npcAvatar.Height, out bool reskin))
                    npcAvatar.Draw(gd, _effect, npcAvatar.WorldAt(npc.Position, npc.Yaw), reskin: reskin);
                continue;
            }
            _effect.World = Matrix.CreateTranslation(npc.Position);
            foreach (var pass in _effect.CurrentTechnique.Passes)
            {
                pass.Apply();
                gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList,
                    npc.MeshVerts, 0, npc.MeshVerts.Length,
                    npc.MeshIdx,   0, npc.MeshIdx.Length / 3);
            }
        }

        // 2-D HUD
        gd.DepthStencilState = DepthStencilState.None;
        gd.BlendState        = BlendState.AlphaBlend;
        sb.Begin();
        // Day/night tint over the 3D world, under the HUD
        Color nightTint = _dayNight.GetOverlayColor();
        if (nightTint.A > 0 && !Indoors)
            Gfx.Rect(sb, 0, 0, _sw, _sh, nightTint);
        // Weather overlay (atmospheric darkening + rain drops)
        if (!Indoors) _weather.DrawOverlay(sb, _sw, _sh);
        DrawHud(sb);
        if (_remote != null)
        {
            DrawPartyFrames(sb);
            DrawInvitePrompt(sb);
            _chat.Draw(sb, _sw, _sh);
            if (_remote.Trade is { } openTrade)
                _tradeWindow.Draw(sb, _sw, _sh, openTrade, _player.Inventory.Items, Mouse.GetState().Position);
            else if (_guildOpen && _remote.Guild is { } guildInfo)
                _guildWindow.Draw(sb, _sw, _sh, guildInfo, _player.Name, Mouse.GetState().Position);
            else if (_friendsOpen && _remote.Friends is { } friendsInfo)
                _friendsWindow.Draw(sb, _sw, _sh, friendsInfo, Mouse.GetState().Position);
            else if (_remote.ShopView is { } browsed)
                _shopWindow.DrawBrowse(sb, _sw, _sh, browsed, _player.Money.Balance.BronzeTotal, Mouse.GetState().Position);
            else if (_ownShopOpen && _remote.MyShop is { } myShop)
                _shopWindow.DrawOwn(sb, _sw, _sh, myShop, _player.Inventory.Items, Mouse.GetState().Position);
        }
        if (_isDead)          DrawDeathOverlay(sb);
        if (_showInventory)   _inventoryWindow.Draw(sb, _sw, _sh, _player, Mouse.GetState().Position);
        if (_showPause)       DrawPauseOverlay(sb);
        if (_npcDialog != null) DrawNpcDialog(sb);
        _dialogueOverlay.Draw(sb, _sw, _sh);
        _questLogOverlay.Draw(sb, Myria.Mono.Services.SettingsService.Current.Keybindings.OpenQuestLog);
        _worldMap.Draw(sb, _sw, _sh, Myria.Mono.Services.SettingsService.Current.Keybindings.OpenMap,
            _pos, _currentFace, _visitedFaces, _worldNpcs);
        _fastTravel.Draw(sb, _sw, _sh);

        // World-space name/prompt labels (NPCs, gather nodes) project straight from camera
        // position with no awareness of open panels — drawing them after inventory/pause/NPC
        // dialog would put "NpcName" / "[F] Talk" / "[G] Gather" text on top of those panels.
        // Same gating other nearby-interaction logic already uses elsewhere in this file.
        if (!_showInventory && !_showPause && _npcDialog == null && !_isDead && !_questLogOverlay.IsOpen && !_worldMap.IsOpen && !_fastTravel.IsOpen)
        {
            DrawNpcLabels(sb);
            DrawNodeLabels(sb);
            DrawOtherPlayerLabels(sb);
            DrawShopLabels(sb);
            DrawGuildDoorLabels(sb);
        }

        DrawSavedFlash(sb);
        _zoneOverlay.Draw(sb, _sw, _sh);   // fade banner sits on top of everything else
        sb.End();
    }

    private void DrawTargetRing(GraphicsDevice gd, Vector3 center)
    {
        const int   segs   = 20;
        const float radius = 0.75f;
        var verts = new VertexPositionColor[segs * 2];
        var gold  = new Color(220, 185, 60);
        for (int i = 0; i < segs; i++)
        {
            float a0 = MathF.Tau * i / segs;
            float a1 = MathF.Tau * (i + 1) / segs;
            verts[i * 2]     = new VertexPositionColor(
                new Vector3(center.X + MathF.Cos(a0) * radius, 0.06f, center.Z + MathF.Sin(a0) * radius), gold);
            verts[i * 2 + 1] = new VertexPositionColor(
                new Vector3(center.X + MathF.Cos(a1) * radius, 0.06f, center.Z + MathF.Sin(a1) * radius), gold);
        }
        _effect.World = Matrix.Identity;
        foreach (var pass in _effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            gd.DrawUserPrimitives(PrimitiveType.LineList, verts, 0, segs);
        }
    }

    private void DrawMonsterOverlay(GraphicsDevice gd, WorldMonster m, Color col)
    {
        // Re-upload mesh with flat overlay colour in additive blend
        var verts = new VertexPositionColor[m.MeshVerts.Length];
        for (int i = 0; i < verts.Length; i++)
            verts[i] = new VertexPositionColor(m.MeshVerts[i].Position, col);

        var prevBlend = gd.BlendState;
        gd.BlendState = BlendState.Additive;
        _effect.World = Matrix.CreateRotationY(m.Yaw) * Matrix.CreateTranslation(m.Position);
        foreach (var pass in _effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList,
                verts, 0, verts.Length, m.MeshIdx, 0, m.MeshIdx.Length / 3);
        }
        gd.BlendState = prevBlend;
    }

    private void DrawLootDrop(GraphicsDevice gd, System.Numerics.Vector2 spot)
    {
        const float hs = 0.28f;
        const float y  = 0.07f;

        var gold  = new Color(220, 185, 60);
        var verts = new VertexPositionColor[]
        {
            new(new Vector3(spot.X - hs, y, spot.Y - hs), gold),
            new(new Vector3(spot.X + hs, y, spot.Y - hs), gold),
            new(new Vector3(spot.X - hs, y, spot.Y + hs), gold),
            new(new Vector3(spot.X + hs, y, spot.Y + hs), gold),
        };
        int[] idx = [0, 2, 1, 1, 2, 3]   /* facing up */;

        _effect.World = Matrix.Identity;
        foreach (var pass in _effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, verts, 0, 4, idx, 0, 2);
        }
    }

    // ── HUD ───────────────────────────────────────────────────────────────────

    private void DrawHud(SpriteBatch sb)
    {
        // ── Character info (top-left) ────────────────────────────────────────────
        string info = LF("mono.world.hud_info", _player.Name, _player.Level, _player.Class);
        Gfx.Rect(sb, 0, 0, (int)Assets.FontNormal.MeasureString(info).X + 28, 40,
            new Color(0, 0, 0, 140));
        Gfx.Text(sb, Assets.FontNormal, info, new Vector2(14, 10), Theme.GoldSoft);

        // HP / MP / XP: bars tall enough for their value written inside
        const int barW = 220, barH = 20, barStep = 24, barTop = 46;
        DrawBar(sb, 14, barTop, barW, barH, _player.CurrentHealth, _player.MaxHealth,
            new Color(80, 180, 80), "HP");
        DrawBar(sb, 14, barTop + barStep, barW, barH, _player.CurrentMana, _player.MaxMana,
            new Color(60, 120, 210), "MP");
        DrawBar(sb, 14, barTop + 2 * barStep, barW, barH,
            (int)Math.Min(_player.Experience, int.MaxValue),
            (int)Math.Min(Math.Max(1, _player.ExpForNextLvl), int.MaxValue),
            new Color(170, 130, 40), "XP");

        // Money display
        int belowBars = barTop + 3 * barStep + 2;
        string moneyStr = _player.Money.Balance.ToString();
        var mSz = Assets.FontSmall.MeasureString(moneyStr);
        Gfx.Rect(sb, 14, belowBars, (int)mSz.X + 12, (int)mSz.Y + 2, new Color(0, 0, 0, 110));
        Gfx.Text(sb, Assets.FontSmall, moneyStr, new Vector2(20, belowBars + 1), new Color(200, 185, 115));

        if (_currentRoom?.HasMonsters == true)
        {
            int alive      = _monsters.Count(m => m.IsAlive);
            int respawning = _monsters.Count(m => m.IsRespawning);
            string danger  = LF("mono.world.hostile_hud", alive, respawning);
            var dSz = Assets.FontSmall.MeasureString(danger);
            int dy = belowBars + (int)mSz.Y + 8;
            Gfx.Rect(sb, 14, dy, (int)dSz.X + 16, (int)dSz.Y + 2, new Color(100, 30, 30, 180));
            Gfx.Text(sb, Assets.FontSmall, danger, new Vector2(22, dy + 1), new Color(220, 100, 80));
        }

        // GM2: Level-up overlay
        if (_levelUpTimer > 0f)
        {
            float alpha = MathHelper.Clamp(_levelUpTimer, 0f, 1f);
            string lvMsg = LF("mono.world.level_up_now", _levelUpTo);
            var lvSz = Assets.FontMedium.MeasureString(lvMsg);
            int lvY = _sh / 4;
            Gfx.Rect(sb, (int)((_sw - lvSz.X) / 2f) - 28, lvY - 10,
                (int)lvSz.X + 56, (int)lvSz.Y + 20, new Color(0, 0, 0, (int)(160 * alpha)));
            Gfx.Text(sb, Assets.FontMedium, lvMsg,
                new Vector2((_sw - lvSz.X) / 2f, lvY), Theme.GoldSoft * alpha);
        }

        // ── Minimap + clock (top-right) ───────────────────────────────────────
        int mapX = _sw - MinimapRenderer.Size - 14;
        int mapY = 14;
        _minimapRenderer.Draw(sb, mapX, mapY, _pos, _worldNpcs);

        // Clock under the minimap: time of day (the realm's online), night, and the weather.
        string weather = WeatherName(_weather.Current);
        string timeStr = (_dayNight.IsNight ? L("mono.world.night_tag") + " " : "")
                       + _dayNight.FormatTime()
                       + (weather.Length > 0 ? $"  {weather}" : "");
        var   timeSz  = Assets.FontSmall.MeasureString(Assets.SafeString(timeStr));
        int   timeX   = _sw - (int)timeSz.X - 14;
        int   timeY   = mapY + MinimapRenderer.Size + 6;
        Color timeCol = _dayNight.IsNight ? new Color(140, 160, 220) : new Color(220, 200, 120);
        Gfx.Rect(sb, timeX - 6, timeY - 2, (int)timeSz.X + 12, (int)timeSz.Y + 4, new Color(0, 0, 0, 130));
        Gfx.Text(sb, Assets.FontSmall, timeStr, new Vector2(timeX, timeY), timeCol);

        // ── Target panel (top centre), and below it who the monster is after ──
        if (_target != null)
        {
            // The painted portrait (shared with Wpf) on the left, if this monster has one.
            var portrait = GameArt.MonsterPortrait(_target.Data.Id);
            const int panelH = 58, portraitSz = panelH - 8;
            string targetName = Assets.SafeString(WorldDataService.Localize(_target.Data.Name));
            int nameW = (int)Assets.FontNormal.MeasureString(targetName).X + 20;
            int panelW = Math.Max(260, nameW) + (portrait != null ? portraitSz + 6 : 0);
            int px = (_sw - panelW) / 2, py = 14;
            int tx = portrait != null ? px + portraitSz + 10 : px;   // where name and bar start
            int textW = panelW - (tx - px);
            Gfx.Rect(sb, px, py, panelW, panelH, Theme.PanelBg);
            Gfx.Border(sb, new Rectangle(px, py, panelW, panelH),
                _target.IsAlive ? Theme.Gold * 0.7f : Theme.Gold * 0.3f);
            if (portrait != null)
            {
                var pr = new Rectangle(px + 4, py + 4, portraitSz, portraitSz);
                sb.Draw(portrait, pr, _target.IsAlive ? Color.White : Color.Gray * 0.6f);
                Gfx.Border(sb, pr, Theme.Gold * 0.5f);
            }
            Gfx.Text(sb, Assets.FontNormal, targetName, new Vector2(tx + 10, py + 6),
                _target.IsAlive ? Theme.Foreground : Theme.ForegroundDim);
            if (_target.IsAlive)
            {
                DrawBar(sb, tx + 10, py + 34, textW - 20, 18,
                    _target.Data.CurrentHealth, _target.Data.MaxHealth,
                    new Color(180, 60, 60), "HP");
            }
            else if (_target.IsRespawning)
            {
                string rt = LF("mono.world.respawn_timer", (int)Math.Ceiling(_target.RespawnTimeRemaining));
                var rtSz = Assets.FontSmall.MeasureString(rt);
                Gfx.Text(sb, Assets.FontSmall, rt,
                    new Vector2(tx + (textW - rtSz.X) / 2f, py + 34),
                    new Color(140, 140, 220));
            }

            if (_target.IsAlive && TargetOf(_target) is { } victim)
            {
                bool me = string.Equals(victim, _player.Name, StringComparison.OrdinalIgnoreCase);
                string line = Assets.SafeString(me ? L("mono.world.targeting_you") : LF("mono.world.targeting", victim));
                var lSz = Assets.FontSmall.MeasureString(line);
                var box = new Rectangle((int)((_sw - lSz.X) / 2f) - 8, py + panelH + 4, (int)lSz.X + 16, (int)lSz.Y + 4);
                Gfx.Rect(sb, box, new Color(0, 0, 0, 150));
                Gfx.Text(sb, Assets.FontSmall, line, new Vector2(box.X + 8, box.Y + 2),
                         me ? new Color(230, 110, 90) : new Color(150, 200, 240));
            }
        }

        // ── Active quest tracker (top-right, below the clock) ─────────────────
        DrawQuestTracker(sb, timeY + (int)timeSz.Y + 10);

        // ── Room name announcement ────────────────────────────────────────────
        if (_roomNameTimer > 0f && _roomName.Length > 0)
        {
            float alpha = MathHelper.Clamp(_roomNameTimer, 0f, 1f);
            var   sz    = Assets.FontMedium.MeasureString(_roomName);
            string? sub = _currentRoom?.HasMonsters == true ? L("mono.world.hostile_area") : null;
            var   subSz = sub is null ? Vector2.Zero : Assets.FontNormal.MeasureString(sub);
            int   ry    = _sh / 3;
            float w     = Math.Max(sz.X, subSz.X);
            Gfx.Rect(sb, (int)((_sw - w) / 2f) - 24, ry - 8,
                (int)w + 48, (int)(sz.Y + subSz.Y) + 16, new Color(0, 0, 0, (int)(130 * alpha)));
            Gfx.Text(sb, Assets.FontMedium, _roomName,
                new Vector2((_sw - sz.X) / 2f, ry), Theme.GoldSoft * alpha);
            if (sub != null)
                Gfx.Text(sb, Assets.FontNormal, sub, new Vector2((_sw - subSz.X) / 2f, ry + sz.Y), new Color(220, 130, 60) * alpha);
        }

        // UI3: Floating combat / status text
        foreach (var ft in _floatTexts)
        {
            float elapsed = FloatTextTime - ft.Timer;
            float dy      = elapsed / FloatTextTime * FloatDriftPx;
            float alpha   = MathHelper.Clamp(ft.Timer / (FloatTextTime * 0.4f), 0f, 1f);
            var   sz      = Assets.FontNormal.MeasureString(ft.Msg);
            Vector2 at;
            if (ft.World is { } world)
            {
                // Over its spot in the world, rising in world units; hidden while behind the camera.
                var right = Vector3.Normalize(new Vector3(_lastView.M11, _lastView.M21, _lastView.M31));
                var p = ScreenManager.Instance.GraphicsDevice.Viewport.Project(
                    world + right * ft.X + Vector3.Up * (elapsed / FloatTextTime * 1.2f), _lastProj, _lastView, Matrix.Identity);
                if (p.Z is < 0f or > 1f) continue;
                at = new Vector2(p.X - sz.X / 2f, p.Y - sz.Y);
                Gfx.Text(sb, Assets.FontNormal, ft.Msg, at + Vector2.One, Color.Black * (0.7f * alpha));
            }
            else at = new Vector2(ft.X - sz.X / 2f, ft.StartY - dy);
            Gfx.Text(sb, Assets.FontNormal, ft.Msg, at, ft.Color * alpha);
        }

        // ── Level-up banner (above room name) ────────────────────────────────
        if (_levelUpTimer > 0f && _levelUpMsg.Length > 0)
        {
            float alpha = MathHelper.Clamp(_levelUpTimer, 0f, 1f);
            var   sz    = Assets.FontMedium.MeasureString(_levelUpMsg);
            int   ry    = _sh / 3 - 60;
            Gfx.Rect(sb, (int)((_sw - sz.X) / 2f) - 36, ry - 12,
                (int)sz.X + 72, (int)sz.Y + 24, new Color(0, 0, 0, (int)(190 * alpha)));
            Gfx.Text(sb, Assets.FontMedium, _levelUpMsg,
                new Vector2((_sw - sz.X) / 2f, ry), new Color(220, 185, 60) * alpha);
        }

        // ── Nearby interaction prompt (NPC talk or loot pickup) ───────────────
        if (!_isDead && !_dialogueOverlay.IsOpen)
        {
            WorldNpc? nearNpc = _worldNpcs.FirstOrDefault(n =>
                Vector3.Distance(new Vector3(_pos.X, 0f, _pos.Z),
                                 new Vector3(n.Position.X, 0f, n.Position.Z)) <= WorldNpc.InteractRange);
            bool nearLoot = IsNearLoot();

            string? prompt     = null;
            Color   promptCol  = Color.White;
            if (nearNpc != null)   { prompt = LF("mono.world.talk_to", nearNpc.Name); promptCol = new Color(80, 200, 120); }
            else if (nearLoot)     { prompt = L("mono.world.pick_up");                 promptCol = Theme.GoldSoft; }
            else if (GuildDoorAction() is { } door)
            {
                prompt = L(door ? "mono.guild.prompt_enter" : "mono.guild.prompt_leave");
                promptCol = new Color(120, 220, 140);
            }
            else if (NearbyShop() is { } stall)
            {
                prompt = !stall.Open || IsMe(stall.Owner) ? L("mono.shop.prompt_own") : LF("mono.shop.prompt", stall.Owner);
                promptCol = new Color(240, 170, 120);
            }
            else if (NearbyWaypoint() != null) { prompt = L("mono.world.use_waypoint"); promptCol = new Color(100, 180, 255); }

            if (prompt != null)
            {
                var phSz = Assets.FontNormal.MeasureString(prompt);
                int phY  = _sh / 2 + 50;
                Gfx.Rect(sb, (int)((_sw - phSz.X) / 2f) - 14, phY - 4,
                    (int)phSz.X + 28, (int)phSz.Y + 8, new Color(0, 0, 0, 150));
                Gfx.Text(sb, Assets.FontNormal, prompt,
                    new Vector2((_sw - phSz.X) / 2f, phY), promptCol);
            }
        }

        // ── Skill bar (bottom centre) ─────────────────────────────────────────
        DrawSkillBar(sb);

        // ── Control hint (very bottom) ────────────────────────────────────────
        string hint = L("mono.world.controls_hint");
        var hSz = Assets.FontSmall.MeasureString(hint);
        Gfx.Rect(sb, (int)((_sw - hSz.X) / 2f) - 8, _sh - 28, (int)hSz.X + 16, 22,
            new Color(0, 0, 0, 120));
        Gfx.Text(sb, Assets.FontSmall, hint,
            new Vector2((_sw - hSz.X) / 2f, _sh - 24), Theme.ForegroundDim);
    }

    /// <summary>Who a monster is after, by name: the realm says it online; offline it can only be
    /// the player. Null while it isn't after anyone.</summary>
    private string? TargetOf(WorldMonster m)
    {
        if (m.State != MonsterAiState.Aggroed) return null;
        if (_remote != null) return m.Sim.RemoteTargetName;
        return m.Sim.TargetId == LocalPlayerId ? _player.Name : null;
    }

    private void DrawQuestTracker(SpriteBatch sb, int py)
    {
        // Pick the first in-progress or just-completed quest if tracked one is gone
        if (_trackedQuest == null || !_player.ActiveQuests.Contains(_trackedQuest))
            _trackedQuest = _player.ActiveQuests.FirstOrDefault();
        if (_trackedQuest == null) return;

        var q = _trackedQuest;
        const int panelW = 230;
        int px = _sw - panelW - 14;

        bool ready = q.Status == QuestStatus.Completed;

        // Collect objective lines
        var lines = new List<(string text, bool done)>();
        foreach (var (id, req) in q.RequiredKills)
        {
            q.KillProgress.TryGetValue(id, out int got);
            string mobName = GetMonsterName(id);
            lines.Add(($"  {mobName}: {got}/{req}", got >= req));
        }
        foreach (var (itemId, req) in q.RequiredItems)
            lines.Add(($"  {WorldDataService.Localize($"item.{itemId}")} (x{req})", false));

        if (lines.Count == 0)
            lines.Add((L("mono.world.tracker_return"), ready));

        if (ready && q.RequiredKills.Count > 0)
            lines.Add((L("mono.world.tracker_return_ready"), true));

        int lh = Assets.FontSmall.LineSpacing;   // the font's own line height, so lines never touch
        int panelH = 6 + lh + lines.Count * lh + 6;
        Gfx.Rect(sb, px, py, panelW, panelH, Theme.PanelBg);
        Gfx.Border(sb, new Rectangle(px, py, panelW, panelH),
            ready ? new Color(120, 220, 80) * 0.8f : Theme.Gold * 0.45f);

        // Title
        string title = WorldDataService.Localize(q.Name);
        if (title.Length > 25) title = title[..25] + "..";
        Gfx.Text(sb, Assets.FontSmall, title, new Vector2(px + 8, py + 6),
            ready ? new Color(120, 220, 80) : Theme.GoldSoft);

        for (int i = 0; i < lines.Count; i++)
        {
            Color col = lines[i].done ? new Color(120, 220, 80) : Theme.ForegroundDim;
            Gfx.Text(sb, Assets.FontSmall, lines[i].text,
                new Vector2(px + 8, py + 6 + lh + i * lh), col);
        }
    }

    private static string GetMonsterName(int monsterId)
    {
        var m = Myria.Lib.Core.Services.MonsterService.GetMonsterById(monsterId);
        return m != null ? WorldDataService.Localize(m.Name) : $"#{monsterId}";
    }

    private void DrawSkillBar(SpriteBatch sb)
    {
        const int slotSz = 62, gap = 4;
        int count = Math.Min(_player.Skills.Count, 9);
        if (count == 0) return;

        int barX = (_sw - (count * (slotSz + gap) - gap)) / 2;
        int barY = _sh - slotSz - 38;
        (Skill Skill, Rectangle Slot, bool HasTarget, bool HasMana)? hovered = null;

        for (int i = 0; i < count; i++)
        {
            var  skill    = _player.Skills[i];
            int  sx       = barX + i * (slotSz + gap);
            bool hasMana  = _player.CurrentMana >= skill.ManaCost;
            bool hasTarget = skill.Target != SkillTarget.SingleEnemy || (_target is { IsAlive: true });
            bool onCd     = _cooldowns.ContainsKey(skill.Id);
            bool usable   = hasMana && hasTarget && !onCd;

            var slot = new Rectangle(sx, barY, slotSz, slotSz);

            // Slot background, then the painted skill icon (shared with Wpf) or the name
            Color bg = usable ? Theme.PanelDark : new Color(18, 14, 22, 210);
            Gfx.Rect(sb, sx, barY, slotSz, slotSz, bg);
            var icon = GameArt.SkillIcon(skill.Id);
            if (icon != null)
                sb.Draw(icon, new Rectangle(sx + 2, barY + 2, slotSz - 4, slotSz - 4), onCd ? Color.Gray * 0.6f : Color.White);
            else
            {
                string name = skill.Name.Length > 9 ? skill.Name[..9] : skill.Name;
                var    nSz  = Assets.FontSmall.MeasureString(name);
                Gfx.Text(sb, Assets.FontSmall, name,
                    new Vector2(sx + (slotSz - nSz.X) / 2f, barY + 22),
                    usable ? Theme.Foreground : Theme.ForegroundDim);
            }
            // Why it can't be used, as a tint: red = no target, blue = not enough mana
            if (!hasTarget)      Gfx.Rect(sb, sx, barY, slotSz, slotSz, new Color(120, 20, 10, 45));
            else if (!hasMana)   Gfx.Rect(sb, sx, barY, slotSz, slotSz, new Color(10, 20, 120, 110));
            Gfx.Border(sb, slot, !hasTarget ? new Color(200, 80, 50) : usable ? Theme.Gold * 0.75f : Theme.Gold * 0.25f);

            // Hotkey number (top-left) and mana cost (bottom-left), on small dark backs
            string key = $"{i + 1}";
            var kSz = Assets.FontSmall.MeasureString(key);
            Gfx.Rect(sb, sx + 2, barY + 2, (int)kSz.X + 6, (int)kSz.Y, new Color(0, 0, 0, 150));
            Gfx.Text(sb, Assets.FontSmall, key, new Vector2(sx + 5, barY + 2), Theme.Foreground);
            string mp = $"{skill.ManaCost}";
            var mSz = Assets.FontSmall.MeasureString(mp);
            Gfx.Rect(sb, sx + 2, barY + slotSz - (int)mSz.Y - 2, (int)mSz.X + 6, (int)mSz.Y, new Color(0, 0, 0, 150));
            Gfx.Text(sb, Assets.FontSmall, mp, new Vector2(sx + 5, barY + slotSz - mSz.Y - 2),
                     hasMana ? new Color(120, 170, 255) : new Color(230, 100, 90));

            if (slot.Contains(Mouse.GetState().Position)) hovered = (skill, slot, hasTarget, hasMana);

            // Cooldown overlay
            if (onCd && _cooldowns.TryGetValue(skill.Id, out float cd))
            {
                float frac = Math.Clamp(cd / GlobalCooldown, 0f, 1f);
                int   coverH = (int)(slotSz * frac);
                Gfx.Rect(sb, sx, barY, slotSz, coverH, new Color(0, 0, 0, 160));
                var cdSz = Assets.FontSmall.MeasureString($"{cd:F1}");
                Gfx.Text(sb, Assets.FontSmall, $"{cd:F1}",
                    new Vector2(sx + (slotSz - cdSz.X) / 2f, barY + slotSz / 2f - 7f),
                    Theme.Gold);
            }

        }

        // Hover: the skill's name, cost and why it can't be used right now
        if (hovered is { } h)
        {
            var lines = new List<(string Text, Color Color)> { (Assets.SafeString(h.Skill.Name), Theme.GoldSoft),
                                                               (LF("mono.world.skill_mana", h.Skill.ManaCost), new Color(120, 170, 255)) };
            if (!h.HasTarget) lines.Add((L("mono.world.target_label"), new Color(220, 100, 70)));
            else if (!h.HasMana) lines.Add((L("mono.world.skill_no_mana"), new Color(220, 100, 70)));
            float w = lines.Max(l => Assets.FontSmall.MeasureString(l.Text).X) + 16;
            int lh = (int)Assets.FontSmall.LineSpacing;
            var box = new Rectangle((int)(h.Slot.Center.X - w / 2f), h.Slot.Y - lines.Count * lh - 14, (int)w, lines.Count * lh + 8);
            box.X = Math.Clamp(box.X, 4, _sw - box.Width - 4);
            Gfx.Rect(sb, box, Theme.PanelBg);
            Gfx.Border(sb, box, Theme.Gold * 0.7f);
            for (int l = 0; l < lines.Count; l++)
                Gfx.Text(sb, Assets.FontSmall, lines[l].Text, new Vector2(box.X + 8, box.Y + 4 + l * lh), lines[l].Color);
        }
    }

    private void DrawDeathOverlay(SpriteBatch sb)
    {
        // Full-screen dark vignette
        Gfx.Rect(sb, 0, 0, _sw, _sh, new Color(40, 0, 0, 200));

        float cx = _sw / 2f;
        float cy = _sh / 2f;

        // "You Died"
        var titleSz = Assets.FontMedium.MeasureString(L("mono.world.you_died"));
        Gfx.Text(sb, Assets.FontMedium, L("mono.world.you_died"),
            new Vector2(cx - titleSz.X / 2f, cy - 60),
            new Color(210, 50, 50));

        // Countdown / prompt
        int secs   = Math.Max(0, (int)Math.Ceiling(_deathTimer));
        string sub = secs > 0
            ? LF("mono.world.respawning_in", secs)
            : L("mono.world.respawning");
        var subSz = Assets.FontNormal.MeasureString(sub);
        Gfx.Text(sb, Assets.FontNormal, sub,
            new Vector2(cx - subSz.X / 2f, cy),
            new Color(180, 120, 120));
    }

    private static void DrawBar(SpriteBatch sb, int x, int y, int w, int h,
        int current, int max, Color fill, string label)
    {
        Gfx.Rect(sb, x, y, w, h, new Color(30, 30, 30, 180));
        if (max > 0)
            Gfx.Rect(sb, x, y, (int)(w * Math.Clamp((float)current / max, 0f, 1f)), h, fill);
        Gfx.Border(sb, new Rectangle(x, y, w, h), Theme.Gold * 0.5f);
        string text = $"{label} {current}/{max}";
        var size = Assets.FontSmall.MeasureString(text);
        if (h >= 16)
        {
            // Inside the bar, centred, with a shadow so it reads on every fill colour.
            var at = new Vector2(x + (w - size.X) / 2f, y + (h - size.Y) / 2f);
            Gfx.Text(sb, Assets.FontSmall, text, at + Vector2.One, Color.Black * 0.8f);
            Gfx.Text(sb, Assets.FontSmall, text, at, Color.White);
        }
        else
            Gfx.Text(sb, Assets.FontSmall, text, new Vector2(x + w + 6, y + (h - size.Y) / 2f), Theme.ForegroundDim);
    }

    // NPC labels + dialog ─────────────────────────────────────────────────────

    private void DrawNpcLabels(SpriteBatch sb)
    {
        var gd = ScreenManager.Instance.GraphicsDevice;
        foreach (var npc in _npcs)
        {
            // Project a point 2.1 units above the NPC's feet to screen space
            Vector3 worldTop = npc.Position + new Vector3(0f, 2.15f, 0f);
            Vector3 screen   = gd.Viewport.Project(worldTop, _lastProj, _lastView, Matrix.Identity);
            if (screen.Z >= 1f) continue;   // behind camera

            bool isNearby = npc == _nearbyNpc;

            // Name label
            string name = npc.DisplayName;
            var    nSz  = Assets.FontSmall.MeasureString(name);
            float  nx   = screen.X - nSz.X / 2f;
            float  ny   = screen.Y - nSz.Y;

            // Shadow
            Gfx.Text(sb, Assets.FontSmall, name, new Vector2(nx + 1, ny + 1),
                Color.Black * 0.6f);
            Gfx.Text(sb, Assets.FontSmall, name, new Vector2(nx, ny),
                isNearby ? Theme.GoldSoft : Theme.Foreground * 0.85f);

            // "Press F" prompt when nearby
            if (isNearby)
            {
                string prompt = L("mono.world.talk_prompt");
                var pSz = Assets.FontSmall.MeasureString(prompt);
                float px = screen.X - pSz.X / 2f;
                float py = ny - pSz.Y - 2f;
                Gfx.Text(sb, Assets.FontSmall, prompt, new Vector2(px + 1, py + 1),
                    Color.Black * 0.5f);
                Gfx.Text(sb, Assets.FontSmall, prompt, new Vector2(px, py), Theme.Gold);
            }
        }
    }

    /// <summary>Where another player stands in 3D (terrain height under them).</summary>
    private Vector3 PositionOf(RemotePlayer o)
    {
        int face = o.Face >= 0 ? o.Face : _navMesh.FindFaceIndex(o.Position);
        return new Vector3(o.Position.X, TerrainHeights.GetHeight(_heights, _navMesh, face, o.Position.X, o.Position.Y), o.Position.Y);
    }

    /// <summary>Name, level and health above each other player (online, P3).</summary>
    private void DrawOtherPlayerLabels(SpriteBatch sb)
    {
        var gd = ScreenManager.Instance.GraphicsDevice;
        foreach (var o in _host.OtherPlayers)
        {
            if (o.IsDead) continue;
            Vector3 screen = gd.Viewport.Project(PositionOf(o) + new Vector3(0f, 2.15f, 0f), _lastProj, _lastView, Matrix.Identity);
            if (screen.Z >= 1f) continue;   // behind camera

            const int barW = 46, barH = 4;
            int bx = (int)screen.X - barW / 2, by = (int)screen.Y - barH;
            float frac = o.MaxHp > 0 ? Math.Clamp(o.Hp / (float)o.MaxHp, 0f, 1f) : 0f;
            Gfx.Rect(sb, bx - 1, by - 1, barW + 2, barH + 2, Color.Black * 0.6f);
            Gfx.Rect(sb, bx, by, (int)(barW * frac), barH, new Color(90, 200, 110));

            string name = (o.GuildTag is { } tag ? $"<{tag}> " : "") + LF("mono.world.player_label", o.Name, o.Level);
            var    nSz  = Assets.FontSmall.MeasureString(name);
            var    pos  = new Vector2(screen.X - nSz.X / 2f, by - 2 - nSz.Y);
            Gfx.Text(sb, Assets.FontSmall, name, pos + Vector2.One, Color.Black * 0.6f);
            Gfx.Text(sb, Assets.FontSmall, name, pos, InParty(o.Name) ? new Color(120, 180, 255) : new Color(150, 220, 160));
        }
    }

    private void DrawNodeLabels(SpriteBatch sb)
    {
        var gd = ScreenManager.Instance.GraphicsDevice;

        foreach (var node in _gatherNodes)
        {
            float topOffset = node.Type == GatheringType.Tree ? 3.2f : 1.0f;
            Vector3 worldTop = node.Position + new Vector3(0f, topOffset, 0f);
            Vector3 screen   = gd.Viewport.Project(worldTop, _lastProj, _lastView, Matrix.Identity);
            if (screen.Z >= 1f) continue;

            bool isNearby = node == _nearbyNode;
            bool depleted = node.IsDepleted;
            Color textColor = depleted
                ? Theme.ForegroundDim * 0.7f
                : (isNearby ? Theme.GoldSoft : new Color(180, 210, 170));

            var  lSz = Assets.FontSmall.MeasureString(node.Label);
            float lx = screen.X - lSz.X / 2f;
            float ly = screen.Y - lSz.Y;

            Gfx.Text(sb, Assets.FontSmall, node.Label, new Vector2(lx + 1, ly + 1), Color.Black * 0.55f);
            Gfx.Text(sb, Assets.FontSmall, node.Label, new Vector2(lx, ly), textColor);

            if (isNearby)
            {
                string prompt = depleted ? L("mono.world.depleted_tag") : L("mono.world.gather_prompt");
                Color  pc     = depleted ? new Color(160, 140, 100) : Theme.Gold;
                var    pSz    = Assets.FontSmall.MeasureString(prompt);
                float  px     = screen.X - pSz.X / 2f;
                float  py     = ly - pSz.Y - 2f;
                Gfx.Text(sb, Assets.FontSmall, prompt, new Vector2(px + 1, py + 1), Color.Black * 0.5f);
                Gfx.Text(sb, Assets.FontSmall, prompt, new Vector2(px, py), pc);
            }
        }
    }

    private void HandleNpcDialogClick(MouseState ms)
    {
        if (ms.LeftButton != ButtonState.Released ||
            _prevMouse.LeftButton != ButtonState.Pressed) return;

        var pos = ms.Position;
        if (_npcDialog == null) return;

        // Sub-panel is open — route to its own handler
        if (_activeService != "") { HandleSubPanelClick(pos); return; }

        int panW = 460, panH = 320;
        int px = (_sw - panW) / 2;
        int py = (_sh - panH) / 2;

        // Close button
        var closeR = new Rectangle(px + panW / 2 - 60, py + panH - 58, 120, 42);
        if (closeR.Contains(pos)) { _npcDialog = null; _npcDialogFeedback = ""; _activeService = ""; return; }

        // Service buttons
        var services = BuildServiceIds(_npcDialog);
        int btnW = 130, btnH = 38, btnGap = 8;
        int rowStartX = px + (panW - (services.Count * (btnW + btnGap) - btnGap)) / 2;
        int btnY = py + 188;

        for (int si = 0; si < services.Count; si++)
        {
            if (!new Rectangle(rowStartX + si * (btnW + btnGap), btnY, btnW, btnH).Contains(pos)) continue;

            switch (services[si])
            {
                case "heal":
                    _runner.Run(_actions.HealAsync(_npcDialog.Data.Id), r =>
                        NpcFeedback(r.Success ? L("mono.world.healed")
                                  : r.Reason == "in_combat" ? L("mono.world.heal_in_combat")
                                  : L("mono.world.cannot_heal"), 2.5f));
                    break;
                case "shop_equipment":
                case "buy_items":
                case "shop_general":
                    _activeService = "shop"; _shopScroll = 0; _shopItemIdx = -1;
                    break;
                case "sell_items":
                    _activeService = "sell"; _sellScroll = 0; _sellItemIdx = -1;
                    break;
                case "learn_job":
                    HandleLearnJob();
                    break;
                case "change_class":
                    _activeService  = "class"; _classScroll = 0; _classIdx = -1;
                    // Runic Mage isn't offered: rune magic is out of v0.3's scope (as in Wpf).
                    _classChoices   = ClassManager.GetAllowedClasses(_player.Race)
                        .Where(c => !c.Equals(CharacterClass.RunicMage, StringComparison.OrdinalIgnoreCase))
                        .OrderBy(c => c).ToArray();
                    break;
                case "craft":
                    _activeService = "craft"; _craftScroll = 0; _craftIdx = -1; _craftQty = 1;
                    LoadCraftRecipes();
                    break;
                case "upgrade":
                    _activeService = "upgrade"; _upgradeScroll = 0; _upgradeIdx = -1;
                    LoadUpgradeItems();
                    break;
                case "talk":
                    _npcDialogFeedback      = "...";
                    _npcDialogFeedbackTimer = 1.5f;
                    break;
                case var s when s.StartsWith("quest_return:"):
                {
                    var active = _player.ActiveQuests.FirstOrDefault(q => q.Id == s["quest_return:".Length..]);
                    if (active != null) OpenQuestDialogue(active, isReturn: true);
                    break;
                }
                case var s when s.StartsWith("quest:"):
                {
                    var template = QuestManager.GetQuestById(s["quest:".Length..]);
                    if (template != null) OpenQuestDialogue(template, isReturn: false);
                    break;
                }
                default:
                    _npcDialogFeedback      = LF("mono.world.coming_soon", ServiceLabel(services[si]));
                    _npcDialogFeedbackTimer = 2f;
                    break;
            }
            break;
        }
    }

    private void HandleLearnJob()
    {
        if (_npcDialog == null) return;
        string jobId = _npcDialog.Data.MasterJobId ?? "";
        _runner.Run(_actions.SetActiveJobAsync(_npcDialog.Data.Id, jobId), r =>
        {
            if (r.Success)
            {
                var job = JobManager.GetById(jobId);
                string name = job?.Name?.Length > 0 ? job.Name : (char.ToUpper(jobId[0]) + jobId[1..]);
                NpcFeedback(LF("mono.world.job_active", name), 3f);
                return;
            }
            switch (r.Reason)
            {
                case "no_job":             NpcFeedback(L("mono.world.no_job"), 2f); break;
                case "job_already_active": NpcFeedback(L("mono.world.job_already"), 2f); break;
                case "job_cooldown":
                    int days = (int)JobManager.GetCooldownRemaining(_player).TotalDays + 1;
                    NpcFeedback(LF("mono.world.job_cooldown", days), 3f);
                    break;
                default:                   NpcFeedback(L("mono.world.no_job"), 2f); break;
            }
        });
    }

    private void NpcFeedback(string text, float seconds)
    {
        _npcDialogFeedback      = text;
        _npcDialogFeedbackTimer = seconds;
    }

    private void HandleSubPanelClick(Point pos)
    {
        switch (_activeService)
        {
            case "shop":    HandleShopClick(pos);    break;
            case "sell":    HandleSellClick(pos);    break;
            case "class":   HandleClassClick(pos);   break;
            case "craft":   HandleCraftClick(pos);   break;
            case "upgrade": HandleUpgradeClick(pos); break;
            case "quest":   HandleQuestClick(pos);   break;
        }
    }

    private void ScrollSubPanel(int delta)
    {
        if (_activeService == "shop")
            _shopScroll  = Math.Clamp(_shopScroll  + delta, 0, Math.Max(0, (_npcDialog?.Data.ItemRefs.Count  ?? 0) - 12));
        else if (_activeService == "sell")
            _sellScroll  = Math.Clamp(_sellScroll  + delta, 0, Math.Max(0, _player.Inventory.Items.Count - 12));
        else if (_activeService == "class")
            _classScroll = Math.Clamp(_classScroll + delta, 0, Math.Max(0, _classChoices.Length - 12));
        else if (_activeService == "craft")
            _craftScroll = Math.Clamp(_craftScroll + delta, 0, Math.Max(0, _craftRecipes.Length - 12));
        else if (_activeService == "upgrade")
            _upgradeScroll = Math.Clamp(_upgradeScroll + delta, 0, Math.Max(0, _upgradeItems.Length - 12));
    }

    private void LoadCraftRecipes(string? keepId = null)
    {
        string jobId = _npcDialog?.Data.MasterJobId ?? "blacksmith";
        int knowledge = JobXpService.GetLevel(JobManager.GetOrAdd(_player, jobId).KnowledgeXp);
        _craftRecipes = CraftingService.GetRecipes(_npcDialog!.Data.Id)
            .Where(r => r.RequiredKnowledgeLevel <= knowledge)
            .ToArray();

        _craftIdx = keepId != null
            ? Array.FindIndex(_craftRecipes, r => r.OutputId == keepId)
            : -1;
        if (_craftIdx < 0 && _craftRecipes.Length > 0) _craftIdx = 0;
        _craftQty = 1;
    }

    private void LoadUpgradeItems(string? keepId = null)
    {
        string category = _npcDialog?.Data.UpgradeCategory ?? "";
        _upgradeItems = _player.Inventory.Items.OfType<EquipmentItem>()
            .Where(e => e.UpgradeCategory == category)
            .ToArray();

        _upgradeIdx = keepId != null
            ? Array.FindIndex(_upgradeItems, e => e.Id == keepId)
            : -1;
        if (_upgradeIdx < 0 && _upgradeItems.Length > 0) _upgradeIdx = 0;
    }

    private int CraftMaxQuantity(CraftingRecipe recipe)
    {
        int max = int.MaxValue;
        foreach (var ing in recipe.Ingredients)
        {
            if (ing.Amount <= 0) continue;
            int owned = _player.Inventory.Items.Where(i => i.Id == ing.ItemId).Sum(i => i.StackSize);
            max = Math.Min(max, owned / ing.Amount);
        }
        return max == int.MaxValue ? 0 : max;
    }

    private void HandleCraftClick(Point pos)
    {
        const int W = 560, H = 400;
        int px = (_sw - W) / 2, py = (_sh - H) / 2;
        const int listX = 10, listY = 52, listW = 248, rowH = 23, visRows = 12;
        int dx = px + listX + listW + 14;

        if (new Rectangle(px + W / 2 - 60, py + H - 46, 120, 36).Contains(pos)) { _activeService = ""; return; }

        for (int i = 0; i < visRows; i++)
        {
            int idx = _craftScroll + i;
            if (idx >= _craftRecipes.Length) break;
            if (new Rectangle(px + listX, py + listY + i * rowH, listW, rowH - 1).Contains(pos))
            { _craftIdx = idx; _craftQty = 1; return; }
        }

        if (_craftIdx < 0 || _craftIdx >= _craftRecipes.Length) return;
        var recipe = _craftRecipes[_craftIdx];
        int maxQty = CraftMaxQuantity(recipe);

        if (new Rectangle(dx, py + 250, 30, 30).Contains(pos)) { _craftQty = Math.Max(1, _craftQty - 1); return; }
        if (new Rectangle(dx + 100, py + 250, 30, 30).Contains(pos)) { _craftQty = maxQty > 0 ? Math.Min(maxQty, _craftQty + 1) : _craftQty; return; }
        if (new Rectangle(dx + 140, py + 250, 60, 30).Contains(pos)) { _craftQty = Math.Max(1, maxQty); return; }

        if (maxQty > 0 && _craftQty > 0 && new Rectangle(dx, py + 300, 120, 36).Contains(pos))
        {
            _runner.Run(_actions.CraftAsync(_npcDialog!.Data.Id, recipe.OutputId, _craftQty), r =>
            {
                NpcFeedback(r.Success
                    ? LF("mono.world.crafted", r.Amount, WorldDataService.Localize($"item.{recipe.OutputId}"))
                    : r.Reason switch
                    {
                        "missing_ingredients" => L("mono.world.not_enough_materials"),
                        "inventory_full"      => L("mono.world.inventory_full"),
                        _                     => L("mono.world.cannot_craft")
                    }, 2.5f);
                if (r.Success) LoadCraftRecipes(recipe.OutputId);
            });
        }
    }

    private void HandleUpgradeClick(Point pos)
    {
        const int W = 560, H = 400;
        int px = (_sw - W) / 2, py = (_sh - H) / 2;
        const int listX = 10, listY = 52, listW = 248, rowH = 23, visRows = 12;
        int dx = px + listX + listW + 14;

        if (new Rectangle(px + W / 2 - 60, py + H - 46, 120, 36).Contains(pos)) { _activeService = ""; return; }

        for (int i = 0; i < visRows; i++)
        {
            int idx = _upgradeScroll + i;
            if (idx >= _upgradeItems.Length) break;
            if (new Rectangle(px + listX, py + listY + i * rowH, listW, rowH - 1).Contains(pos)) { _upgradeIdx = idx; return; }
        }

        if (_upgradeIdx < 0 || _upgradeIdx >= _upgradeItems.Length) return;
        var item = _upgradeItems[_upgradeIdx];

        if (new Rectangle(dx, py + 300, 120, 36).Contains(pos))
        {
            string currentId = item.Id;
            var itemRef = new ItemRef(item.Id, _player.Inventory.Items.IndexOf(item));
            _runner.Run(_actions.UpgradeAsync(_npcDialog!.Data.Id, itemRef), r =>
            {
                NpcFeedback(r.Success
                    ? LF("mono.world.upgraded", WorldDataService.Localize($"item.{currentId}"), r.UpgradeLevel)
                    : r.Reason switch
                    {
                        "knowledge_required" => L("mono.world.knowledge_low"),
                        "missing_materials"  => L("mono.world.not_enough_materials"),
                        _                    => L("mono.world.cannot_upgrade")
                    }, 2.5f);
                if (r.Success) LoadUpgradeItems(currentId);
            });
        }
    }

    /// <summary>
    /// FG1 follow-up: quests were jumping straight to the objective/reward summary panel,
    /// skipping the authored AcceptDialog/ReturnDialog conversation entirely. This walks those
    /// lines one at a time on the dedicated "talking screen" (DialogueOverlay) first — a quest
    /// with no authored lines (AcceptDialog/ReturnDialog empty) falls straight through to the
    /// summary panel exactly as before, via DialogueOverlay.Open's own empty-list fallback.
    /// </summary>
    private void OpenQuestDialogue(Quest quest, bool isReturn)
    {
        string npcName = _npcDialog?.DisplayName ?? "";
        var    lines   = isReturn ? quest.ReturnDialog : quest.AcceptDialog;
        string voiceCtx = $"{quest.Id}_{(isReturn ? "return" : "accept")}";

        _dialogueOverlay.Open(npcName, lines, voiceCtx,
            onFinished: () =>
            {
                _activeService = "quest";
                _questIsReturn = isReturn;
                _questTarget   = quest;
            });
    }

    private void HandleQuestClick(Point pos)
    {
        const int W = 460, H = 340;
        int px = (_sw - W) / 2, py = (_sh - H) / 2;

        if (new Rectangle(px + W / 2 - 60, py + H - 46, 120, 36).Contains(pos))
        { _activeService = ""; _questTarget = null; return; }

        if (_questTarget == null) return;
        if (!new Rectangle(px + W - 150, py + H - 46, 130, 36).Contains(pos)) return;

        if (_questIsReturn) TurnInQuest(_questTarget);
        else                AcceptQuest(_questTarget);

        _activeService = "";
        _questTarget   = null;
    }

    /// <summary>Mirrors Console's OfferQuestAcceptance / Wpf's ExecuteQuestAction accept branch —
    /// <paramref name="template"/> is the shared quest definition (never mutated directly), so a
    /// fresh Clone() becomes the character's own progress-tracking instance.</summary>
    private void AcceptQuest(Quest template)
    {
        if (_player.ActiveQuests.Any(q => q.Id == template.Id)) return;

        string name = WorldDataService.Localize(template.Name);
        _runner.Run(_actions.AcceptQuestAsync(template.Id), r =>
        {
            if (r.Success) AudioService.Play(Sfx.QuestAccept, 0.7f);
            NpcFeedback(r.Success ? LF("mono.world.quest_accepted", name) : L("mono.world.quest_not_acceptable"), 3f);
        });
    }

    /// <summary>Mirrors Console's OfferQuestReturns / Wpf's ExecuteQuestAction return branch.
    /// The backend re-verifies the objectives before paying out, as the server does.</summary>
    private void TurnInQuest(Quest active)
    {
        string name = WorldDataService.Localize(active.Name);
        _runner.Run(_actions.TurnInQuestAsync(active.Id), r =>
        {
            if (r.Success) AudioService.Play(Sfx.QuestComplete, 0.7f);
            NpcFeedback(r.Success ? LF("mono.world.quest_turned_in", name)
                      : r.Reason == "objectives_not_met" ? L("mono.world.quest_not_done")
                      : r.Reason == "rewards_dont_fit"   ? L("mono.world.quest_rewards_dont_fit")
                      : L("mono.world.quest_not_acceptable"), 3f);
        });
    }

    private void HandleShopClick(Point pos)
    {
        const int W = 560, H = 400;
        int px = (_sw - W) / 2, py = (_sh - H) / 2;
        const int listX = 10, listY = 52, listW = 248, rowH = 23, visRows = 12;
        int dx = px + listX + listW + 14;

        if (new Rectangle(px + W / 2 - 60, py + H - 46, 120, 36).Contains(pos)) { _activeService = ""; return; }

        var items = _npcDialog!.Data.ItemRefs;
        for (int i = 0; i < visRows; i++)
        {
            int idx = _shopScroll + i;
            if (idx >= items.Count) break;
            if (new Rectangle(px + listX, py + listY + i * rowH, listW, rowH - 1).Contains(pos)) { _shopItemIdx = idx; return; }
        }

        if (_shopItemIdx >= 0 && _shopItemIdx < items.Count
            && new Rectangle(dx, py + 300, 120, 36).Contains(pos))
        {
            _runner.Run(_actions.BuyAsync(_npcDialog.Data.Id, items[_shopItemIdx].Id, 1), r =>
                NpcFeedback(r.Success ? PlayCoins(L("mono.world.purchased")) : r.Reason switch
                {
                    "not_enough_money" => L("mono.world.not_enough_money"),
                    "inventory_full"   => L("mono.world.inventory_full"),
                    _                  => L("mono.world.cannot_purchase")
                }, 2.5f));
        }
    }

    private void HandleSellClick(Point pos)
    {
        const int W = 560, H = 400;
        int px = (_sw - W) / 2, py = (_sh - H) / 2;
        const int listX = 10, listY = 52, listW = 248, rowH = 23, visRows = 12;
        int dx = px + listX + listW + 14;

        if (new Rectangle(px + W / 2 - 60, py + H - 46, 120, 36).Contains(pos)) { _activeService = ""; return; }

        var items = _player.Inventory.Items;
        for (int i = 0; i < visRows; i++)
        {
            int idx = _sellScroll + i;
            if (idx >= items.Count) break;
            if (new Rectangle(px + listX, py + listY + i * rowH, listW, rowH - 1).Contains(pos)) { _sellItemIdx = idx; return; }
        }

        if (_sellItemIdx >= 0 && _sellItemIdx < items.Count)
        {
            var item    = items[_sellItemIdx];
            var itemRef = new ItemRef(item.Id, _sellItemIdx);
            // Sell 1, or Sell All of the stack
            bool sellOne = new Rectangle(dx, py + 296, 110, 34).Contains(pos);
            bool sellAll = !sellOne && item.StackSize > 1 && new Rectangle(dx + 118, py + 296, 110, 34).Contains(pos);
            if (sellOne || sellAll)
            {
                int qty = sellOne ? 1 : item.StackSize;
                _runner.Run(_actions.SellAsync(_npcDialog!.Data.Id, itemRef, qty), r =>
                {
                    NpcFeedback(!r.Success ? L("mono.world.cannot_sell")
                              : sellOne    ? PlayCoins(LF("mono.world.sold", r.TotalGain))
                              :              PlayCoins(LF("mono.world.sold_all", r.TotalGain)), 2.5f);
                    _sellItemIdx = Math.Min(_sellItemIdx, Math.Max(0, _player.Inventory.Items.Count - 1));
                });
            }
        }
    }

    private void HandleClassClick(Point pos)
    {
        const int W = 560, H = 400;
        int px = (_sw - W) / 2, py = (_sh - H) / 2;
        const int listX = 10, listY = 52, listW = 248, rowH = 23, visRows = 12;
        int dx = px + listX + listW + 14;

        if (new Rectangle(px + W / 2 - 60, py + H - 46, 120, 36).Contains(pos)) { _activeService = ""; return; }

        for (int i = 0; i < visRows; i++)
        {
            int idx = _classScroll + i;
            if (idx >= _classChoices.Length) break;
            if (new Rectangle(px + listX, py + listY + i * rowH, listW, rowH - 1).Contains(pos)) { _classIdx = idx; return; }
        }

        if (_classIdx >= 0 && _classIdx < _classChoices.Length)
        {
            string selCls = _classChoices[_classIdx];
            bool isSame   = selCls.Equals(_player.Class, StringComparison.OrdinalIgnoreCase);
            if (!isSame && new Rectangle(dx, py + H - 94, 160, 36).Contains(pos))
            {
                _runner.Run(_actions.ChangeClassAsync(_npcDialog!.Data.Id, selCls), r =>
                    NpcFeedback(r.Success ? LF("mono.world.class_changed", selCls)
                              : r.Reason == "class_cooldown"
                                  ? LF("mono.world.class_cooldown", (int)ClassManager.GetClassChangeCooldownRemaining(_player).TotalDays + 1)
                                  : L("mono.world.cannot_change_class"), 3f));
            }
        }
    }

    private void DrawNpcDialog(SpriteBatch sb)
    {
        if (_npcDialog == null) return;
        // The quest talking screen takes over the scene on its own (see _dialogueOverlay.Draw in
        // Draw()) — hide the button panel underneath instead of layering it behind the dialogue box.
        if (_dialogueOverlay.IsOpen) return;
        if (_activeService == "shop")    { DrawShopPanel(sb);    return; }
        if (_activeService == "sell")    { DrawSellPanel(sb);    return; }
        if (_activeService == "class")   { DrawClassPanel(sb);   return; }
        if (_activeService == "craft")   { DrawCraftPanel(sb);   return; }
        if (_activeService == "upgrade") { DrawUpgradePanel(sb); return; }
        if (_activeService == "quest")   { DrawQuestPanel(sb);   return; }

        const int panW = 460, panH = 320;
        int px = (_sw - panW) / 2;
        int py = (_sh - panH) / 2;

        // Backdrop
        Gfx.Rect(sb, 0, 0, _sw, _sh, new Color(0, 0, 0, 120));
        Gfx.Rect(sb, px, py, panW, panH, Theme.PanelBg);
        Gfx.Border(sb, new Rectangle(px, py, panW, panH), Theme.Gold);

        // NPC name
        var  nSz = Assets.FontMedium.MeasureString(_npcDialog.DisplayName);
        Gfx.Text(sb, Assets.FontMedium, _npcDialog.DisplayName,
            new Vector2(px + (panW - nSz.X) / 2f, py + 12), Theme.GoldSoft);

        Gfx.Rect(sb, px + 20, py + 48, panW - 40, 1, Theme.Gold * 0.35f);

        // Description (word-wrap to ~panW-50 px)
        string desc = _npcDialog.Description.Length > 0
            ? _npcDialog.Description
            : L("mono.world.nothing_to_say");
        DrawWrapped(sb, Assets.FontSmall, desc, px + 24, py + 56, panW - 48, Theme.Foreground);

        // Feedback message
        if (_npcDialogFeedbackTimer > 0f)
        {
            float alpha = MathHelper.Clamp(_npcDialogFeedbackTimer, 0f, 1f);
            var fSz = Assets.FontSmall.MeasureString(_npcDialogFeedback);
            Gfx.Text(sb, Assets.FontSmall, _npcDialogFeedback,
                new Vector2(px + (panW - fSz.X) / 2f, py + 150),
                new Color(100, 220, 130) * alpha);
        }

        Gfx.Rect(sb, px + 20, py + 178, panW - 40, 1, Theme.Gold * 0.25f);

        // Service buttons
        var services = BuildServiceIds(_npcDialog);
        int btnW = 130, btnH = 38, btnGap = 8;
        int totalBtns = services.Count;
        int rowStartX = px + (panW - (totalBtns * (btnW + btnGap) - btnGap)) / 2;
        int btnY = py + 188;
        var hover = Mouse.GetState().Position;

        for (int si = 0; si < services.Count; si++)
        {
            var r    = new Rectangle(rowStartX + si * (btnW + btnGap), btnY, btnW, btnH);
            bool ov  = r.Contains(hover);
            Gfx.Rect(sb, r, ov ? Theme.NavHover : Theme.PanelDark);
            Gfx.Border(sb, r, Theme.Gold * (ov ? 0.85f : 0.35f));
            Gfx.TextCentered(sb, Assets.FontSmall, ServiceLabel(services[si]), r,
                ov ? Theme.GoldSoft : Theme.Foreground);
        }

        // Close button
        var closeR = new Rectangle(px + panW / 2 - 60, py + panH - 58, 120, 42);
        bool cov = closeR.Contains(hover);
        Gfx.Rect(sb, closeR, cov ? Theme.NavHover : Theme.PanelDark);
        Gfx.Border(sb, closeR, Theme.Gold * (cov ? 0.85f : 0.4f));
        Gfx.TextCentered(sb, Assets.FontNormal, L("mono.common.close"), closeR,
            cov ? Theme.GoldSoft : Theme.ForegroundDim);

        // ESC hint
        Gfx.Text(sb, Assets.FontSmall, L("mono.world.esc_close"),
            new Vector2(px + 10, py + panH - 18), Theme.ForegroundDim * 0.6f);
    }

    // ── NPC sub-panels ────────────────────────────────────────────────────────

    private void DrawSubPanelFrame(SpriteBatch sb, int px, int py,
        int W, int H, string title, string? rightHeader = null)
    {
        Gfx.Rect(sb, 0, 0, _sw, _sh, new Color(0, 0, 0, 130));
        Gfx.Rect(sb, px, py, W, H, Theme.PanelBg);
        Gfx.Border(sb, new Rectangle(px, py, W, H), Theme.Gold);
        Gfx.Text(sb, Assets.FontNormal, title, new Vector2(px + 12, py + 10), Theme.GoldSoft);
        if (rightHeader != null)
        {
            var rSz = Assets.FontSmall.MeasureString(rightHeader);
            Gfx.Text(sb, Assets.FontSmall, rightHeader, new Vector2(px + W - rSz.X - 12, py + 14),
                new Color(200, 185, 115));
        }
        Gfx.Rect(sb, px + 10, py + 36, W - 20, 1, Theme.Gold * 0.35f);
    }

    private void DrawSubPanelList<T>(SpriteBatch sb, int px, int py,
        IReadOnlyList<T> items, int scroll, int selected,
        Func<T, (string label, string right, Color col)> rowData)
    {
        const int listX = 10, listY = 52, listW = 248, rowH = 23, visRows = 12;
        var hover = Mouse.GetState().Position;

        if (items.Count == 0)
        { Gfx.Text(sb, Assets.FontSmall, L("mono.world.nothing_here"), new Vector2(px + listX + 4, py + listY + 4), Theme.ForegroundDim); }

        for (int i = 0; i < visRows; i++)
        {
            int idx = scroll + i;
            if (idx >= items.Count) break;
            var (lbl, right, col) = rowData(items[idx]);
            bool sel = idx == selected;
            var rowR = new Rectangle(px + listX, py + listY + i * rowH, listW, rowH - 1);
            if (sel)                   Gfx.Rect(sb, rowR, Theme.NavHover);
            else if (rowR.Contains(hover)) Gfx.Rect(sb, rowR, new Color(60, 55, 50, 100));
            Gfx.Text(sb, Assets.FontSmall, (sel ? "> " : "  ") + lbl,
                new Vector2(px + listX + 4, py + listY + i * rowH + 4), col);
            if (right.Length > 0)
            {
                var rSz = Assets.FontSmall.MeasureString(right);
                Gfx.Text(sb, Assets.FontSmall, right,
                    new Vector2(px + listX + listW - rSz.X - 4, py + listY + i * rowH + 4), Theme.ForegroundDim);
            }
        }

        if (items.Count > visRows)
        {
            string pg = LF("mono.world.page_hint", scroll + 1, Math.Min(scroll + visRows, items.Count), items.Count);
            Gfx.Text(sb, Assets.FontSmall, pg, new Vector2(px + listX, py + listY + visRows * rowH + 2), Theme.ForegroundDim * 0.7f);
        }

        Gfx.Rect(sb, px + listX + listW + 4, py + 40, 1, 300, Theme.Gold * 0.25f);
    }

    private void DrawSubPanelBack(SpriteBatch sb, int px, int py, int W, int H)
    {
        Gfx.Rect(sb, px + 10, py + H - 54, W - 20, 1, Theme.Gold * 0.3f);
        var backR  = new Rectangle(px + W / 2 - 60, py + H - 46, 120, 36);
        bool backOv = backR.Contains(Mouse.GetState().Position);
        Gfx.Rect(sb, backR, backOv ? Theme.NavHover : Theme.PanelDark);
        Gfx.Border(sb, backR, Theme.Gold * (backOv ? 0.85f : 0.35f));
        Gfx.TextCentered(sb, Assets.FontNormal, L("mono.common.back"), backR, backOv ? Theme.GoldSoft : Theme.ForegroundDim);
        Gfx.Text(sb, Assets.FontSmall, L("mono.world.esc_close"), new Vector2(px + 10, py + H - 14), Theme.ForegroundDim * 0.6f);
    }

    private void DrawShopPanel(SpriteBatch sb)
    {
        if (_npcDialog == null) return;
        const int W = 560, H = 400;
        int px = (_sw - W) / 2, py = (_sh - H) / 2;
        int dx = px + 272;

        DrawSubPanelFrame(sb, px, py, W, H,
            LF("mono.world.title_equipment", _npcDialog.DisplayName),
            _player.Money.Balance.ToString());

        var items = _npcDialog.Data.ItemRefs;
        DrawSubPanelList(sb, px, py, items, _shopScroll, _shopItemIdx,
            item =>
            {
                string name = WorldDataService.GetItemName(item);
                if (name.Length > 21) name = name[..21];
                return (name, $"{item.BuyPrice}br", RarityColor(item.Rarity));
            });

        // Detail pane
        int dy = py + 52;
        if (_shopItemIdx >= 0 && _shopItemIdx < items.Count)
        {
            var sel = items[_shopItemIdx];
            string dname = WorldDataService.GetItemName(sel);
            Gfx.Text(sb, Assets.FontNormal, dname, new Vector2(dx, dy), RarityColor(sel.Rarity)); dy += 24;
            Gfx.Text(sb, Assets.FontSmall, sel.Rarity.ToString(), new Vector2(dx, dy), Theme.ForegroundDim); dy += 20;
            if (!string.IsNullOrEmpty(sel.Description))
            { DrawWrapped(sb, Assets.FontSmall, sel.Description, dx, dy, 270, Theme.Foreground * 0.85f); }

            dy = py + 210;
            Gfx.Text(sb, Assets.FontSmall, LF("mono.world.price", sel.BuyPrice), new Vector2(dx, dy), Theme.Foreground); dy += 20;
            bool canAfford = _player.Money.CanAfford(sel.BuyPrice);
            Gfx.Text(sb, Assets.FontSmall, canAfford ? LF("mono.world.balance", _player.Money.Balance.ToString()) : L("mono.world.not_enough_money"),
                new Vector2(dx, dy), canAfford ? Theme.ForegroundDim : new Color(200, 80, 60));

            if (_npcDialogFeedbackTimer > 0f)
            {
                float a = MathHelper.Clamp(_npcDialogFeedbackTimer, 0f, 1f);
                Gfx.Text(sb, Assets.FontSmall, _npcDialogFeedback, new Vector2(dx, py + 258), new Color(100, 220, 130) * a);
            }

            var buyR  = new Rectangle(dx, py + 300, 120, 36);
            bool buyOv = buyR.Contains(Mouse.GetState().Position) && canAfford;
            Gfx.Rect(sb, buyR, canAfford ? (buyOv ? Theme.NavHover : Theme.PanelDark) : new Color(28, 24, 32, 200));
            Gfx.Border(sb, buyR, Theme.Gold * (canAfford ? (buyOv ? 0.9f : 0.5f) : 0.2f));
            Gfx.TextCentered(sb, Assets.FontNormal, L("mono.world.buy"), buyR,
                canAfford ? (buyOv ? Theme.GoldSoft : Theme.Foreground) : Theme.ForegroundDim);
        }
        else
        {
            Gfx.Text(sb, Assets.FontSmall, L("mono.world.select_item"), new Vector2(dx, dy + 10), Theme.ForegroundDim);
        }

        DrawSubPanelBack(sb, px, py, W, H);
    }

    private void DrawSellPanel(SpriteBatch sb)
    {
        if (_npcDialog == null) return;
        const int W = 560, H = 400;
        int px = (_sw - W) / 2, py = (_sh - H) / 2;
        int dx = px + 272;

        DrawSubPanelFrame(sb, px, py, W, H,
            LF("mono.world.title_sell", _npcDialog.DisplayName),
            _player.Money.Balance.ToString());

        var items = _player.Inventory.Items;
        DrawSubPanelList(sb, px, py, (IReadOnlyList<Item>)items, _sellScroll, _sellItemIdx,
            item =>
            {
                string name = WorldDataService.GetItemName(item);
                if (name.Length > 16) name = name[..16];
                int sv = JobManager.GetSellValue(item, _player);
                return (name, $"x{item.StackSize} {sv}br", RarityColor(item.Rarity));
            });

        // Detail pane
        int dy = py + 52;
        if (_sellItemIdx >= 0 && _sellItemIdx < items.Count)
        {
            var item  = items[_sellItemIdx];
            string dname = WorldDataService.GetItemName(item);
            Gfx.Text(sb, Assets.FontNormal, dname, new Vector2(dx, dy), RarityColor(item.Rarity)); dy += 24;
            Gfx.Text(sb, Assets.FontSmall, item.Rarity.ToString(), new Vector2(dx, dy), Theme.ForegroundDim);

            int sv = JobManager.GetSellValue(item, _player);
            dy = py + 210;
            Gfx.Text(sb, Assets.FontSmall, LF("mono.world.sell_value", sv), new Vector2(dx, dy), Theme.Foreground); dy += 20;
            Gfx.Text(sb, Assets.FontSmall, LF("mono.world.sell_stack", item.StackSize, sv * item.StackSize),
                new Vector2(dx, dy), Theme.ForegroundDim);

            if (_npcDialogFeedbackTimer > 0f)
            {
                float a = MathHelper.Clamp(_npcDialogFeedbackTimer, 0f, 1f);
                Gfx.Text(sb, Assets.FontSmall, _npcDialogFeedback, new Vector2(dx, py + 258), new Color(100, 220, 130) * a);
            }

            var hover = Mouse.GetState().Position;
            // Sell 1
            var s1R   = new Rectangle(dx, py + 296, 110, 34);
            bool s1ov = s1R.Contains(hover);
            Gfx.Rect(sb, s1R, s1ov ? Theme.NavHover : Theme.PanelDark);
            Gfx.Border(sb, s1R, Theme.Gold * (s1ov ? 0.85f : 0.4f));
            Gfx.TextCentered(sb, Assets.FontSmall, L("mono.world.sell_one"), s1R, s1ov ? Theme.GoldSoft : Theme.Foreground);
            // Sell All
            if (item.StackSize > 1)
            {
                var saR   = new Rectangle(dx + 118, py + 296, 110, 34);
                bool saov = saR.Contains(hover);
                Gfx.Rect(sb, saR, saov ? Theme.NavHover : Theme.PanelDark);
                Gfx.Border(sb, saR, Theme.Gold * (saov ? 0.85f : 0.4f));
                Gfx.TextCentered(sb, Assets.FontSmall, L("mono.world.sell_all"), saR, saov ? Theme.GoldSoft : Theme.Foreground);
            }
        }
        else
        {
            Gfx.Text(sb, Assets.FontSmall, items.Count == 0 ? L("mono.world.inventory_empty") : L("mono.world.select_to_sell"),
                new Vector2(dx, dy + 10), Theme.ForegroundDim);
        }

        DrawSubPanelBack(sb, px, py, W, H);
    }

    private void DrawClassPanel(SpriteBatch sb)
    {
        if (_npcDialog == null) return;
        const int W = 560, H = 400;
        int px = (_sw - W) / 2, py = (_sh - H) / 2;
        int dx = px + 272;

        DrawSubPanelFrame(sb, px, py, W, H, LF("mono.world.title_class", _npcDialog.DisplayName));

        DrawSubPanelList(sb, px, py, _classChoices, _classScroll, _classIdx,
            cls =>
            {
                bool cur = cls.Equals(_player.Class, StringComparison.OrdinalIgnoreCase);
                string lbl = cls + (cur ? " *" : "");
                if (lbl.Length > 22) lbl = lbl[..22];
                return (lbl, ClassManager.GetClassGroup(cls), cur ? Theme.GoldSoft : Theme.Foreground);
            });

        // Detail pane
        int dy = py + 52;
        Gfx.Text(sb, Assets.FontSmall, L("mono.world.current_class"), new Vector2(dx, dy), Theme.ForegroundDim); dy += 18;
        Gfx.Text(sb, Assets.FontNormal, _player.Class, new Vector2(dx, dy), Theme.GoldSoft); dy += 26;
        Gfx.Text(sb, Assets.FontSmall, LF("mono.world.group", ClassManager.GetClassGroup(_player.Class)), new Vector2(dx, dy), Theme.ForegroundDim); dy += 18;
        Gfx.Text(sb, Assets.FontSmall, LF("mono.world.level", ClassManager.GetClassLevel(_player, _player.Class)), new Vector2(dx, dy), Theme.ForegroundDim);

        if (_classIdx >= 0 && _classIdx < _classChoices.Length)
        {
            string selCls = _classChoices[_classIdx];
            bool   isSame = selCls.Equals(_player.Class, StringComparison.OrdinalIgnoreCase);
            dy = py + 165;
            Gfx.Rect(sb, dx - 4, dy, W - 272 - 8, 1, Theme.Gold * 0.25f); dy += 8;
            Gfx.Text(sb, Assets.FontSmall, L("mono.world.selected"), new Vector2(dx, dy), Theme.ForegroundDim); dy += 18;
            Gfx.Text(sb, Assets.FontNormal, selCls, new Vector2(dx, dy), Theme.Foreground); dy += 24;
            Gfx.Text(sb, Assets.FontSmall, LF("mono.world.group", ClassManager.GetClassGroup(selCls)), new Vector2(dx, dy), Theme.ForegroundDim); dy += 18;
            Gfx.Text(sb, Assets.FontSmall, LF("mono.world.level_in_class", ClassManager.GetClassLevel(_player, selCls)), new Vector2(dx, dy), Theme.ForegroundDim);

            if (_npcDialogFeedbackTimer > 0f)
            {
                float a = MathHelper.Clamp(_npcDialogFeedbackTimer, 0f, 1f);
                Gfx.Text(sb, Assets.FontSmall, _npcDialogFeedback, new Vector2(dx, py + 280), new Color(100, 220, 130) * a);
            }

            bool canChange = !isSame && ClassManager.CanChangeClass(_player);
            string btnLbl = isSame ? L("mono.world.class_btn_current") : (canChange ? L("mono.world.class_btn_change") : L("mono.world.class_btn_cooldown"));
            var chR  = new Rectangle(dx, py + H - 94, 160, 36);
            bool chOv = chR.Contains(Mouse.GetState().Position) && canChange;
            Gfx.Rect(sb, chR, canChange ? (chOv ? Theme.NavHover : Theme.PanelDark) : new Color(28, 24, 32, 200));
            Gfx.Border(sb, chR, Theme.Gold * (canChange ? (chOv ? 0.9f : 0.5f) : 0.2f));
            Gfx.TextCentered(sb, Assets.FontSmall, btnLbl, chR,
                canChange ? (chOv ? Theme.GoldSoft : Theme.Foreground) : Theme.ForegroundDim);
            if (!canChange && !isSame)
            {
                var rem = ClassManager.GetClassChangeCooldownRemaining(_player);
                if (rem > TimeSpan.Zero)
                    Gfx.Text(sb, Assets.FontSmall, LF("mono.world.ready_in", (int)rem.TotalDays + 1),
                        new Vector2(dx, py + H - 52), Theme.ForegroundDim);
            }
        }
        else
        {
            Gfx.Text(sb, Assets.FontSmall, L("mono.world.select_class"), new Vector2(dx, dy + 20), Theme.ForegroundDim);
        }

        DrawSubPanelBack(sb, px, py, W, H);
    }

    private void DrawCraftPanel(SpriteBatch sb)
    {
        if (_npcDialog == null) return;
        const int W = 560, H = 400;
        int px = (_sw - W) / 2, py = (_sh - H) / 2;
        int dx = px + 272;

        DrawSubPanelFrame(sb, px, py, W, H, LF("mono.world.title_craft", _npcDialog.DisplayName));

        DrawSubPanelList(sb, px, py, _craftRecipes, _craftScroll, _craftIdx,
            r =>
            {
                string name = WorldDataService.Localize($"item.{r.OutputId}");
                if (name.Length > 21) name = name[..21];
                return (name, "", Theme.Foreground);
            });

        int dy = py + 52;
        if (_craftIdx >= 0 && _craftIdx < _craftRecipes.Length)
        {
            var recipe = _craftRecipes[_craftIdx];
            string dname = WorldDataService.Localize($"item.{recipe.OutputId}");
            Gfx.Text(sb, Assets.FontNormal, dname, new Vector2(dx, dy), Theme.GoldSoft); dy += 26;

            Gfx.Text(sb, Assets.FontSmall, L("mono.world.ingredients"), new Vector2(dx, dy), Theme.ForegroundDim); dy += 18;
            foreach (var ing in recipe.Ingredients)
            {
                int owned = _player.Inventory.Items.Where(i => i.Id == ing.ItemId).Sum(i => i.StackSize);
                string ingName = WorldDataService.Localize($"item.{ing.ItemId}");
                bool enough = owned >= ing.Amount;
                Gfx.Text(sb, Assets.FontSmall, LF("mono.world.ingredient_line", ingName, ing.Amount, owned),
                    new Vector2(dx, dy), enough ? Theme.Foreground : new Color(200, 80, 60));
                dy += 18;
            }

            int maxQty = CraftMaxQuantity(recipe);
            dy = py + 220;
            Gfx.Text(sb, Assets.FontSmall, LF("mono.world.xp_reward", recipe.XpReward), new Vector2(dx, dy), Theme.ForegroundDim);

            var hover = Mouse.GetState().Position;
            var minusR = new Rectangle(dx, py + 250, 30, 30);
            Gfx.Rect(sb, minusR, minusR.Contains(hover) ? Theme.NavHover : Theme.PanelDark);
            Gfx.Border(sb, minusR, Theme.Gold * 0.4f);
            Gfx.TextCentered(sb, Assets.FontNormal, "-", minusR, Theme.Foreground);

            var qtyR = new Rectangle(dx + 34, py + 250, 62, 30);
            Gfx.TextCentered(sb, Assets.FontNormal, _craftQty.ToString(), qtyR, Theme.Foreground);

            var plusR = new Rectangle(dx + 100, py + 250, 30, 30);
            Gfx.Rect(sb, plusR, plusR.Contains(hover) ? Theme.NavHover : Theme.PanelDark);
            Gfx.Border(sb, plusR, Theme.Gold * 0.4f);
            Gfx.TextCentered(sb, Assets.FontNormal, "+", plusR, Theme.Foreground);

            var maxR = new Rectangle(dx + 140, py + 250, 60, 30);
            Gfx.Rect(sb, maxR, maxR.Contains(hover) ? Theme.NavHover : Theme.PanelDark);
            Gfx.Border(sb, maxR, Theme.Gold * 0.4f);
            Gfx.TextCentered(sb, Assets.FontSmall, L("mono.world.max"), maxR, Theme.Foreground);

            if (_npcDialogFeedbackTimer > 0f)
            {
                float a = MathHelper.Clamp(_npcDialogFeedbackTimer, 0f, 1f);
                Gfx.Text(sb, Assets.FontSmall, _npcDialogFeedback, new Vector2(dx, py + 288), new Color(100, 220, 130) * a);
            }

            bool canCraft = maxQty > 0 && _craftQty > 0;
            var craftR  = new Rectangle(dx, py + 300, 120, 36);
            bool craftOv = craftR.Contains(hover) && canCraft;
            Gfx.Rect(sb, craftR, canCraft ? (craftOv ? Theme.NavHover : Theme.PanelDark) : new Color(28, 24, 32, 200));
            Gfx.Border(sb, craftR, Theme.Gold * (canCraft ? (craftOv ? 0.9f : 0.5f) : 0.2f));
            Gfx.TextCentered(sb, Assets.FontNormal, L("mono.world.craft"), craftR,
                canCraft ? (craftOv ? Theme.GoldSoft : Theme.Foreground) : Theme.ForegroundDim);
        }
        else
        {
            Gfx.Text(sb, Assets.FontSmall, _craftRecipes.Length == 0 ? L("mono.world.no_recipes") : L("mono.world.select_recipe"),
                new Vector2(dx, dy + 10), Theme.ForegroundDim);
        }

        DrawSubPanelBack(sb, px, py, W, H);
    }

    private void DrawUpgradePanel(SpriteBatch sb)
    {
        if (_npcDialog == null) return;
        const int W = 560, H = 400;
        int px = (_sw - W) / 2, py = (_sh - H) / 2;
        int dx = px + 272;

        DrawSubPanelFrame(sb, px, py, W, H, LF("mono.world.title_upgrade", _npcDialog.DisplayName));

        DrawSubPanelList(sb, px, py, _upgradeItems, _upgradeScroll, _upgradeIdx,
            eq =>
            {
                string name = WorldDataService.Localize($"item.{eq.Id}");
                if (eq.UpgradeLevel > 0) name += $" +{eq.UpgradeLevel}";
                if (name.Length > 21) name = name[..21];
                return (name, "", Theme.Foreground);
            });

        int dy2 = py + 52;
        if (_upgradeIdx >= 0 && _upgradeIdx < _upgradeItems.Length)
        {
            var item = _upgradeItems[_upgradeIdx];
            string dname = WorldDataService.Localize($"item.{item.Id}");
            Gfx.Text(sb, Assets.FontNormal, dname, new Vector2(dx, dy2), Theme.GoldSoft); dy2 += 24;
            Gfx.Text(sb, Assets.FontSmall, LF("mono.world.upgrade_level", item.UpgradeLevel), new Vector2(dx, dy2), Theme.ForegroundDim);

            string jobId = _npcDialog.Data.MasterJobId ?? "blacksmith";
            int knowledgeLevel = JobXpService.GetLevel(JobManager.GetOrAdd(_player, jobId).KnowledgeXp);
            int knowledgeMax   = JobXpService.GetMaxUpgradeLevel(knowledgeLevel);
            string matId = CraftingService.UpgradeMaterialFor(_npcDialog.Data.UpgradeCategory);
            int matCount = CraftingService.UpgradeMaterialCount(item.UpgradeLevel);
            int have     = _player.Inventory.Items.Where(i => i.Id == matId).Sum(i => i.StackSize);
            string matName = WorldDataService.Localize($"item.{matId}");

            bool atMax = item.UpgradeLevel >= knowledgeMax;
            dy2 = py + 210;
            if (atMax)
            {
                Gfx.Text(sb, Assets.FontSmall, L("mono.world.max_level"), new Vector2(dx, dy2), new Color(200, 80, 60));
            }
            else
            {
                Gfx.Text(sb, Assets.FontSmall, LF("mono.world.cost", matCount, matName), new Vector2(dx, dy2), Theme.Foreground); dy2 += 20;
                Gfx.Text(sb, Assets.FontSmall, LF("mono.world.you_have", have), new Vector2(dx, dy2),
                    have >= matCount ? Theme.ForegroundDim : new Color(200, 80, 60));
            }

            if (_npcDialogFeedbackTimer > 0f)
            {
                float a = MathHelper.Clamp(_npcDialogFeedbackTimer, 0f, 1f);
                Gfx.Text(sb, Assets.FontSmall, _npcDialogFeedback, new Vector2(dx, py + 258), new Color(100, 220, 130) * a);
            }

            bool canUpgrade = !atMax && have >= matCount;
            var upR  = new Rectangle(dx, py + 300, 120, 36);
            bool upOv = upR.Contains(Mouse.GetState().Position) && canUpgrade;
            Gfx.Rect(sb, upR, canUpgrade ? (upOv ? Theme.NavHover : Theme.PanelDark) : new Color(28, 24, 32, 200));
            Gfx.Border(sb, upR, Theme.Gold * (canUpgrade ? (upOv ? 0.9f : 0.5f) : 0.2f));
            Gfx.TextCentered(sb, Assets.FontNormal, L("mono.world.upgrade"), upR,
                canUpgrade ? (upOv ? Theme.GoldSoft : Theme.Foreground) : Theme.ForegroundDim);
        }
        else
        {
            Gfx.Text(sb, Assets.FontSmall, _upgradeItems.Length == 0 ? L("mono.world.no_equipment") : L("mono.world.select_item"),
                new Vector2(dx, dy2 + 10), Theme.ForegroundDim);
        }

        DrawSubPanelBack(sb, px, py, W, H);
    }

    private void DrawQuestPanel(SpriteBatch sb)
    {
        if (_npcDialog == null || _questTarget == null) return;
        const int W = 460, H = 340;
        int px = (_sw - W) / 2, py = (_sh - H) / 2;
        var q = _questTarget;

        DrawSubPanelFrame(sb, px, py, W, H, _questIsReturn ? L("mono.world.quest_turn_in_title") : L("mono.world.quest_offer_title"));

        string name = WorldDataService.Localize(q.Name);
        Gfx.Text(sb, Assets.FontNormal, name, new Vector2(px + 20, py + 48), Theme.GoldSoft);

        string desc = WorldDataService.Localize(q.Description);
        DrawWrapped(sb, Assets.FontSmall, desc, px + 20, py + 76, W - 40, Theme.Foreground);

        int dy = py + 190;
        if (_questIsReturn)
        {
            Gfx.Text(sb, Assets.FontSmall, L("mono.world.ready_to_turn_in"), new Vector2(px + 20, dy), new Color(120, 210, 140));
        }
        else
        {
            string progress = Myria.Lib.Core.Services.Formatter.QuestFormatter.BuildProgressText(q);
            Gfx.Text(sb, Assets.FontSmall, progress, new Vector2(px + 20, dy), Theme.ForegroundDim);
        }
        dy += 24;

        var rewardParts = new List<string>();
        if (q.RewardXp > 0)   rewardParts.Add(LF("mono.world.reward_xp", q.RewardXp));
        if (q.RewardGold > 0) rewardParts.Add(LF("mono.world.gold_gain", q.RewardGold).TrimStart('+'));
        foreach (var itemId in q.RewardItems) rewardParts.Add(WorldDataService.Localize($"item.{itemId}"));
        if (rewardParts.Count > 0)
            Gfx.Text(sb, Assets.FontSmall, L("mono.world.reward") + string.Join(", ", rewardParts),
                new Vector2(px + 20, dy), Theme.Foreground);

        if (_npcDialogFeedbackTimer > 0f)
        {
            float a = MathHelper.Clamp(_npcDialogFeedbackTimer, 0f, 1f);
            Gfx.Text(sb, Assets.FontSmall, _npcDialogFeedback, new Vector2(px + 20, py + 258), new Color(100, 220, 130) * a);
        }

        // Action button (Accept / Turn In) — kept in sync with HandleQuestClick's hit rect
        var actR  = new Rectangle(px + W - 150, py + H - 46, 130, 36);
        bool actOv = actR.Contains(Mouse.GetState().Position);
        Gfx.Rect(sb, actR, actOv ? Theme.NavHover : Theme.PanelDark);
        Gfx.Border(sb, actR, Theme.Gold * (actOv ? 0.9f : 0.5f));
        Gfx.TextCentered(sb, Assets.FontNormal, _questIsReturn ? L("mono.world.turn_in") : L("mono.world.accept"), actR,
            actOv ? Theme.GoldSoft : Theme.Foreground);

        DrawSubPanelBack(sb, px, py, W, H);
    }

    private static string L(string key) => WorldDataService.Localize(key);

    /// <summary>The weather for the HUD clock; clear weather shows nothing.</summary>
    private static string WeatherName(WeatherType w) => w switch
    {
        WeatherType.Cloudy    => L("mono.weather.cloudy"),
        WeatherType.LightRain => L("mono.weather.rain"),
        WeatherType.HeavyRain => L("mono.weather.heavy_rain"),
        WeatherType.Fog       => L("mono.weather.fog"),
        WeatherType.Storm     => L("mono.weather.storm"),
        _                     => "",
    };
    private static string LF(string key, params object[] args) => WorldDataService.LocalizeFormat(key, args);

    private static string ServiceLabel(string svc)
    {
        if (svc.StartsWith("quest_return:")) return L("mono.world.turn_in");
        if (svc.StartsWith("quest:"))        return L("mono.world.quest");
        return svc switch
        {
            "heal"            => L("mono.svc.heal"),
            "shop_equipment"  => L("mono.svc.equipment"),
            "shop_general"    => L("mono.svc.shop"),
            "buy_items"       => L("mono.svc.buy"),
            "sell_items"      => L("mono.svc.sell"),
            "upgrade"         => L("mono.svc.upgrade"),
            "craft"           => L("mono.svc.craft"),
            "learn_job"       => L("mono.svc.learn_job"),
            "talk"            => L("mono.svc.talk"),
            _                 => svc,
        };
    }

    /// <summary>
    /// FG1: quest offers aren't stored on Npc.Services (that field only lists real service
    /// buttons — shop/craft/etc); they're discovered dynamically the same way Wpf/Console do it,
    /// via QuestManager's giver/return NPC lookups. Injecting them as synthetic "quest:<id>" /
    /// "quest_return:<id>" pseudo-ids keeps the existing flat service-button list/click-dispatch
    /// working unchanged for both real and quest buttons.
    /// </summary>
    /// <summary>Services Mono has a panel or action for. Anything else in the data (e.g. Lib v0.3's
    /// "adventurers_guild") is hidden instead of showing a button that does nothing.</summary>
    private static readonly HashSet<string> SupportedServices = new(StringComparer.OrdinalIgnoreCase)
    {
        "heal", "shop_equipment", "buy_items", "sell_items", "learn_job", "change_class", "craft", "upgrade", "talk",
    };

    private List<string> BuildServiceIds(WorldNpc npc)
    {
        var ids = new List<string>();
        foreach (var svc in npc.Data.Services)
        {
            // A general shop buys and sells (as in Wpf). Mono has separate Buy and Sell panels, so
            // it shows both. Mono's old data copy patched this into trader_default instead.
            if (svc.Equals("shop_general", StringComparison.OrdinalIgnoreCase)) { ids.Add("buy_items"); ids.Add("sell_items"); }
            else if (SupportedServices.Contains(svc)) ids.Add(svc);
        }
        ids = ids.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var q in QuestManager.GetAcceptableForNpc(_player, npc.Data.Id))
            ids.Add($"quest:{q.Id}");
        foreach (var q in QuestManager.GetReturnableForNpc(_player, npc.Data.Id))
            ids.Add($"quest_return:{q.Id}");
        return ids;
    }

    private static void DrawWrapped(SpriteBatch sb, SpriteFont font, string text,
                                    int x, int y, int maxW, Color color)
    {
        var words  = text.Split(' ');
        var lineW  = 0f;
        var line   = new System.Text.StringBuilder();
        float lineH = font.MeasureString("A").Y;

        foreach (var word in words)
        {
            float ww = font.MeasureString(word + " ").X;
            if (lineW + ww > maxW && line.Length > 0)
            {
                Gfx.Text(sb, font, line.ToString().TrimEnd(), new Vector2(x, y), color);
                y    += (int)lineH + 2;
                line.Clear();
                lineW = 0f;
            }
            line.Append(word + " ");
            lineW += ww;
        }
        if (line.Length > 0)
            Gfx.Text(sb, font, line.ToString().TrimEnd(), new Vector2(x, y), color);
    }

    // Pause menu ──────────────────────────────────────────────────────────────

    private Rectangle PausePanel()
    {
        const int w = 320, h = 308;
        return new Rectangle((_sw - w) / 2, (_sh - h) / 2, w, h);
    }

    private Rectangle PauseBtn(Rectangle panel, int index)
    {
        const int bw = 260, bh = 50, gap = 10;
        int x = panel.X + (panel.Width - bw) / 2;
        int y = panel.Y + 60 + index * (bh + gap);
        return new Rectangle(x, y, bw, bh);
    }

    private void HandlePauseClick(MouseState ms)
    {
        if (ms.LeftButton != ButtonState.Released || _prevMouse.LeftButton != ButtonState.Pressed) return;
        var pos = ms.Position;
        var pan = PausePanel();
        if (PauseBtn(pan, 0).Contains(pos)) { _showPause = false; }               // Resume
        if (PauseBtn(pan, 1).Contains(pos)) QuickSave();                           // Save
        if (PauseBtn(pan, 2).Contains(pos)) { _showPause = false;                 // Settings
            ScreenManager.Instance.Navigate(new SettingsScreen()); }
        if (PauseBtn(pan, 3).Contains(pos)) { _showPause = false;                 // Main Menu
            ScreenManager.Instance.GoBack(); }
    }

    private void DrawPauseOverlay(SpriteBatch sb)
    {
        Gfx.Rect(sb, 0, 0, _sw, _sh, new Color(0, 0, 0, 150));

        var pan = PausePanel();
        Gfx.Rect(sb, pan, Theme.PanelBg);
        Gfx.Border(sb, pan, Theme.Gold);

        // Title
        string ttl = WorldDataService.Localize("mono.pause.title");
        var tSz = Assets.FontMedium.MeasureString(ttl);
        Gfx.Text(sb, Assets.FontMedium, ttl,
            new Vector2(pan.X + (pan.Width - tSz.X) / 2f, pan.Y + 10), Theme.GoldSoft);

        // Buttons
        (string Label, bool Enabled)[] items =
        {
            (WorldDataService.Localize("mono.pause.resume"),   true),
            (WorldDataService.Localize("mono.pause.save"),     true),
            (WorldDataService.Localize("mono.pause.settings"), true),
            (WorldDataService.Localize("mono.pause.main_menu"),true),
        };

        var hovered = Mouse.GetState().Position;
        for (int i = 0; i < items.Length; i++)
        {
            var r = PauseBtn(pan, i);
            bool over = r.Contains(hovered);
            Gfx.Rect(sb, r, over ? Theme.NavHover : Theme.PanelDark);
            Gfx.Border(sb, r, Theme.Gold * (over ? 0.9f : 0.35f));
            if (over) Gfx.Rect(sb, r.X, r.Y, 4, r.Height, Theme.Gold);
            Gfx.TextCentered(sb, Assets.FontNormal, items[i].Label, r,
                over ? Theme.GoldSoft : Theme.Foreground);
        }
    }

    private void QuickSave()
    {
        _showPause = false;
        if (Online) { AddFloatText(L("mono.world.online_autosave"), Theme.ForegroundDim); return; }
        if (SaveGame()) _savedFlashTimer = SavedFlashTime;
    }

    /// <summary>
    /// Writes the character and its world progress (incl. exact position). Used by quicksave and
    /// every autosave trigger. Never throws: a failed save (disk full, file locked) is logged and
    /// shown, but must not take the player to the crash screen or block leaving the world.
    /// </summary>
    private bool SaveGame()
    {
        // Online the realm owns and saves the character (every minute and on leaving); nothing is
        // written locally, so an offline save of the same name is never touched.
        if (Online) return false;

        // Saving a dead character would store 0 HP at the death spot; finish the respawn first
        // (the XP penalty was already applied in TriggerDeath, so it can't be dodged by quitting).
        if (_isDead) Respawn();

        try
        {
            _player.CurrentRoomId = _currentRoom?.Id ?? _player.CurrentRoomId;
            Myria.Mono.Services.LocalSaveService.Save(_player);
            Myria.Mono.Services.WorldProgressService.Save(_player.Name, _discoveredWpRooms, _visitedFaces,
                                                          (_pos.X, _pos.Z));
            _autosaveTimer = AutosaveInterval;
            return true;
        }
        catch (Exception ex)
        {
            CrashLogService.Write("WorldScreen: saving character", ex);
            AddFloatText(L("mono.world.save_failed"), Theme.Error);
            return false;
        }
    }

    /// <summary>Window closed while in the world (ScreenManager forwards Game.Exiting).</summary>
    public override void OnAppExiting()
    {
        if (!Game1.Instance.IsInCrashState) SaveGame();
    }

    private void DrawSavedFlash(SpriteBatch sb)
    {
        if (_savedFlashTimer <= 0f) return;
        float alpha = MathHelper.Clamp(_savedFlashTimer / (SavedFlashTime * 0.4f), 0f, 1f);
        string msg = L("mono.world.saved");
        var sz = Assets.FontNormal.MeasureString(msg);
        Gfx.Text(sb, Assets.FontNormal, msg,
            new Vector2((_sw - sz.X) / 2f, _sh * 0.12f),
            new Color(100, 210, 120) * alpha);
    }

    // UI4: the inventory window (UI/InventoryOverlay, modelled on Myria.Wpf's) ─────────────────

    /// <summary>Runs what the inventory window asked for through the actions (offline the local rules,
    /// online the realm) and words a refusal in the window's banner.</summary>
    private void RunInventoryAction(Myria.Mono.UI.InventoryAction a)
    {
        var items = _player.Inventory.Items;
        switch (a.Kind)
        {
            case Myria.Mono.UI.InventoryActionKind.Equip when a.ItemIndex >= 0 && a.ItemIndex < items.Count:
                var item = items[a.ItemIndex];
                string name = WorldDataService.GetItemName(item);
                _runner.Run(_actions.EquipAsync(new ItemRef(item.Id, a.ItemIndex), a.Slot), r =>
                {
                    if (r.Success) { AddFloatText(LF("mono.world.equipped", name), new Color(120, 200, 120)); AudioService.Play(Sfx.Equip, 0.6f); }
                    else _inventoryWindow.Notify(GearRefusal(r.Reason, (item as EquipmentItem)?.RequiredLevel ?? 0));
                });
                break;
            case Myria.Mono.UI.InventoryActionKind.Unequip when a.Slot is { } slot:
                string worn = _player.InSlot(slot) is { } w ? WorldDataService.GetItemName(w) : "";
                _runner.Run(_actions.UnequipAsync(slot), r =>
                {
                    if (r.Success) { AddFloatText(LF("mono.world.unequipped", worn), Theme.ForegroundDim); AudioService.Play(Sfx.Equip, 0.5f, -0.2f); }
                    else _inventoryWindow.Notify(GearRefusal(r.Reason, 0));
                });
                break;
            case Myria.Mono.UI.InventoryActionKind.Use when a.ItemIndex >= 0 && a.ItemIndex < items.Count:
                var used = items[a.ItemIndex];
                _runner.Run(_actions.UseItemAsync(new ItemRef(used.Id, a.ItemIndex)), r =>
                {
                    if (!r.Success) _inventoryWindow.Notify(GearRefusal(r.Reason, 0));
                });
                break;
        }
    }

    private string GearRefusal(string? reason, int requiredLevel) => reason switch
    {
        "wrong_class"    => L("mono.inventory.wrong_class"),
        "level_too_low"  => LF("mono.inventory.level_too_low", requiredLevel),
        "wrong_slot"     => L("mono.inventory.wrong_slot"),
        "in_combat"      => L("mono.world.gear_in_combat"),
        "dead"           => L("mono.world.gear_dead"),
        "inventory_full" => L("mono.world.unequip_full"),
        "two_handed"     => L("mono.inventory.two_handed"),
        _                => L("mono.world.cannot_equip"),
    };

    private static Color RarityColor(string rarity) => rarity switch
    {
        Myria.Lib.Core.Systems.Enums.ItemRarity.Common    => new Color(180, 180, 180),
        Myria.Lib.Core.Systems.Enums.ItemRarity.Uncommon  => new Color(60,  180, 70),
        Myria.Lib.Core.Systems.Enums.ItemRarity.Rare      => new Color(60,  120, 210),
        Myria.Lib.Core.Systems.Enums.ItemRarity.Epic      => new Color(155, 60,  210),
        Myria.Lib.Core.Systems.Enums.ItemRarity.Unique    => new Color(210, 130, 40),
        Myria.Lib.Core.Systems.Enums.ItemRarity.Legendary => new Color(210, 155, 30),
        Myria.Lib.Core.Systems.Enums.ItemRarity.Godly     => new Color(210, 210, 70),
        _                                           => Color.White,
    };

    private void AddFloatText(string msg, Color color, float x = -1f, float y = -1f)
    {
        float fx = x < 0f ? _sw * 0.5f : x;
        // The same message again while it's still fresh (e.g. "not enough mana" on every key
        // press): restart that one instead of stacking copies.
        int same = _floatTexts.FindIndex(f => f.Msg == msg && f.Timer > FloatTextTime * 0.5f);
        if (same >= 0) { _floatTexts[same] = _floatTexts[same] with { Timer = FloatTextTime }; return; }
        // Messages stack downward from above the character (below the target frame), so they
        // never cover the character or the fight.
        int onScreen = _floatTexts.Count(f => f.World is null);
        float fy = y < 0f ? Math.Max(170f, _sh * 0.2f) + onScreen * Assets.FontNormal.LineSpacing : y;
        _floatTexts.Add(new FloatText(msg, color, FloatTextTime, fx, fy));
    }

    /// <summary>A combat number rising over a spot in the world (a monster's or the player's head),
    /// nudged sideways a little so quick hits don't sit on top of each other.</summary>
    private void AddWorldText(string msg, Color color, Vector3 world)
    {
        float nudge = (Random.Shared.NextSingle() - 0.5f) * 0.8f;
        _floatTexts.Add(new FloatText(msg, color, FloatTextTime, nudge, 0f, world));
    }

    private Vector3 HeadOf(WorldMonster m) => m.Position + Vector3.Up * ((m.Avatar?.Height ?? 1.8f) + 0.3f);
    private Vector3 PlayerHead => _pos + Vector3.Up * ((_playerAvatar?.Height ?? 1.85f) + 0.3f);

    private void ShowInfo(string msg, Color color)
    {
        _infoMessage  = msg;
        _infoMsgColor = color;
        _infoMsgTimer = InfoMsgTime;
    }

    private void ShowQuestMsg(string msg, Color color)
    {
        string safe    = WorldDataService.AsciiSafe(msg);
        _questMsg      = safe;
        _questMsgTimer = QuestMsgTime;
        ShowInfo(safe, color);
    }

    // ── Layout helpers ────────────────────────────────────────────────────────

    private void ComputeSkillBarBounds()
    {
        const int slotSz = 62, gap = 4;
        int count = Math.Min(_player.Skills.Count, 9);
        if (count == 0) { _skillBarBounds = Rectangle.Empty; return; }
        int barW = count * (slotSz + gap) - gap;
        int barX = (_sw - barW) / 2;
        int barY = _sh - slotSz - 38;
        _skillBarBounds = new Rectangle(barX - 8, barY - 4, barW + 16, slotSz + 8);
    }

    // ── Geometry ──────────────────────────────────────────────────────────────

    private void BuildCharacterMesh()
    {
        var verts = new List<VertexPositionColorTexture>();
        var idx   = new List<int>();

        MeshBuilder.AddBox(verts, idx,
            new Vector3(-0.3f, 0f,    -0.2f),
            new Vector3( 0.3f, 1.4f,   0.2f),
            new Color(60, 90, 150), new Color(35, 60, 110));

        MeshBuilder.AddBox(verts, idx,
            new Vector3(-0.2f, 1.4f,  -0.2f),
            new Vector3( 0.2f, 1.85f,  0.2f),
            new Color(220, 175, 135), new Color(180, 140, 105));

        _playerVerts = [.. verts];
        _playerIdx   = [.. idx];

        // Other players (P3): the same shape (same indices) with a green tunic, so you can tell
        // yourself apart in a crowd.
        var others = new List<VertexPositionColorTexture>();
        var unusedIdx = new List<int>();
        MeshBuilder.AddBox(others, unusedIdx,
            new Vector3(-0.3f, 0f,    -0.2f),
            new Vector3( 0.3f, 1.4f,   0.2f),
            new Color(60, 140, 85), new Color(35, 95, 55));
        MeshBuilder.AddBox(others, unusedIdx,
            new Vector3(-0.2f, 1.4f,  -0.2f),
            new Vector3( 0.2f, 1.85f,  0.2f),
            new Color(220, 175, 135), new Color(180, 140, 105));
        _otherPlayerVerts = [.. others];
    }
}
