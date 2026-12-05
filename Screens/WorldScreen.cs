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

public partial class WorldScreen : Screen
{
    private readonly Character _player;

    // ── 3-D ───────────────────────────────────────────────────────────────────
    private BasicEffect _effect = null!;

    // Navigation mesh + world decorations
    private NavMesh          _navMesh      = null!;
    private NavMeshRenderer   _navRenderer  = null!;
    private WorldDecorations  _decorations  = null!;
    private WorldPaths        _paths        = null!;
    private readonly BrookRenderer _brooks = new();
    private readonly TerraceRenderer _terraces = new();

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
    private List<WorldMonster> _monsters = new();   // views of the monsters on the current face and its neighbours

    /// <summary>The player's target, as its client view. Setting it tells the sim.</summary>
    private WorldMonster? _target
    {
        get => _simPlayer.Target is { } t ? ViewOf(t) : null;
        set => _host.SetTarget(value?.Sim);
    }

    // ── NPC state ─────────────────────────────────────────────────────────────
    private readonly Dictionary<int, List<WorldNpc>> _faceNpcs = new();
    private List<WorldNpc> _npcs      = new();          // on the current face: the ones to talk to
    private List<WorldNpc> _visibleNpcs = new();        // current face and neighbours: drawn and labelled
    private WorldNpc?      _nearbyNpc;       // NPC within interact range
    private WorldNpc?      _npcDialog;       // NPC whose panel is currently open

    // Every non-combat state change goes through here (offline: LocalGameActions; online later:
    // the realm hub). Results arrive via _runner on the game thread.
    private IGameActions        _actions = null!;
    private readonly ActionRunner _runner = new();

    // ── Gather node state ─────────────────────────────────────────────────────
    private readonly Dictionary<int, List<WorldGatherNode>> _faceGatherNodes = new();
    private List<WorldGatherNode> _gatherNodes = new();          // on the current face: the ones to gather
    private List<WorldGatherNode> _visibleGatherNodes = new();   // current face and neighbours: drawn and labelled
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
    private readonly CharacterOverlay  _characterWindow   = new();
    private readonly JobsOverlay       _jobsWindow        = new();
    private bool _characterOpen;
    private bool _jobsOpen;
    private readonly SkillsOverlay     _skillsWindow      = new();
    private bool _skillsOpen;

    // The hotbar (skills and items, per character) and a slot being pressed or dragged.
    private Hotbar _hotbar = new();
    private bool   _hotbarLoaded;
    private (int Slot, Point Start)? _hotbarPress;
    private bool   _hotbarDragging;
    private float  _itemCooldown;   // seconds until the next item in a fight (shown on the bar)
    private readonly ZoneTransitionOverlay _zoneOverlay   = new();
    private readonly DayNightCycle     _dayNight          = new();
    private readonly WeatherSystem    _weather           = new();
    private readonly WorldMapOverlay  _worldMap          = new();
    private readonly HashSet<int>     _visitedFaces      = new();

    // ── Static world decorations ──────────────────────────────────────────────
    // Guild interiors' walls (MP7 slice 3), built once.
    private VertexPositionColor[] _interiorVerts = [];
    private int[]                 _interiorIdx   = [];
    // Plain town walls, only when the wall models are missing (otherwise they are in the scenery batch).
    private VertexPositionColor[] _townWallVerts = [];
    private int[]                 _townWallIdx   = [];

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
    // The active quest shown in the HUD, by id (online the realm refills the quest list with new
    // objects), kept per character in the settings; none or gone: the first active quest.
    private string? _trackedQuestId;
    private Quest? _trackedQuest => _player.ActiveQuests.FirstOrDefault(q => q.Id == _trackedQuestId) ?? _player.ActiveQuests.FirstOrDefault();
    private string TrackKey => (_remote != null ? Myria.Mono.Services.SettingsService.Current.LastRealmId : "offline") + "/" + _player.Name;

    private void TrackQuest(string? questId)
    {
        _trackedQuestId = questId;
        var all = Myria.Mono.Services.SettingsService.Current.TrackedQuests;
        if (questId is null) all.Remove(TrackKey); else all[TrackKey] = questId;
        Myria.Mono.Services.SettingsService.Save();
    }

    // ── Notifications ─────────────────────────────────────────────────────────
    private float  _roomNameTimer;
    private string _infoMessage  = "";
    private float  _infoMsgTimer;
    private Color  _infoMsgColor = Color.White;
    private const float RoomNameTime = 3f;
    private const float InfoMsgTime  = 2f;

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
    // Mouse-wheel zoom: from the default distance (the farthest) in to just behind the head.
    public  const float MaxCamDist = 7f;
    public  const float MinCamDist = 1.2f;
    private const float ZoomStep   = 0.8f;   // per wheel notch
    private float _camDist       = MaxCamDist;   // drawn (eases toward the target)
    private float _camDistTarget = MaxCamDist;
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
    private Point      _lastMousePos;   // while looking around: where the cursor stays
    private bool       _mouseLook;      // right button held on the world: looking around

    /// <summary>Stops looking around: the cursor shows again where it was pressed.</summary>
    private void EndMouseLook()
    {
        if (!_mouseLook) return;
        _mouseLook = false;
        Game1.Instance.IsMouseVisible = true;
    }

    // Floating text entries (combat numbers, status messages, loot)
    /// <summary>A rising text: a message on screen (X, StartY), or a combat number over someone in
    /// the world (<see cref="World"/>, projected every frame so it stays over them).</summary>
    private record struct FloatText(string Msg, Color Color, float Timer, float X, float StartY, Vector3? World = null);
    private readonly List<FloatText> _floatTexts = new();
    private const float FloatTextTime  = 2.2f;
    private const float FloatDriftPx   = 50f;   // total vertical drift over full lifetime

    // ── HUD layout ────────────────────────────────────────────────────────────
    private int       _sw, _sh;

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
        _brooks.Build(_navMesh, _heights);
        _terraces.Build(_navMesh, _heights);
        _paths = new WorldPaths();
        _paths.Build(gd, _navMesh, _heights);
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
            if (!_scenery.PlaceTownWalls(_navMesh, _heights))
                (_townWallVerts, _townWallIdx) = TownWallMesh.Build(_navMesh, _heights);
            _scenery.PlaceTownHouses(_navMesh, _heights, clear);
            _scenery.PlaceDungeonDressing(_navMesh, _heights, clear);
            _scenery.Batch.Build(gd);
        }
        else (_townWallVerts, _townWallIdx) = TownWallMesh.Build(_navMesh, _heights);

        _questLogOverlay.Tracked   += q => TrackQuest(q.Id);
        _questLogOverlay.Accepted  += q =>
            _runner.Run(_actions.AcceptQuestAsync(q.Id), r =>
            {
                if (r.Success) AddFloatText(LF("mono.world.quest_accepted", WorldDataService.Localize(q.Name)), Theme.GoldSoft);
                _questLogOverlay.Refresh();
            });
        _questLogOverlay.Returned  += q =>
            _runner.Run(_actions.TurnInQuestAsync(q.Id), r =>
            {
                if (r.Success) AddFloatText(LF("mono.world.quest_returned", WorldDataService.Localize(q.Name)), new Color(120, 220, 80));
                else AddFloatText(L(r.Reason == "rewards_dont_fit" ? "mono.qlog.rewards_dont_fit" : "mono.qlog.cannot_return"), Theme.Error);
                _questLogOverlay.Refresh();
            });
        _questLogOverlay.Abandoned += q =>
            _runner.Run(_actions.AbandonQuestAsync(q.Id), r =>
            {
                if (!r.Success) return;   // already gone (e.g. turned in meanwhile)
                if (_trackedQuestId == q.Id) TrackQuest(null);
                _questLogOverlay.QuestRemoved();
                AddFloatText(LF("mono.world.quest_abandoned", WorldDataService.Localize(q.Name)), Theme.ForegroundDim);
            });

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
            var sim = new WorldSim(_navMesh,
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
        _trackedQuestId ??= Myria.Mono.Services.SettingsService.Current.TrackedQuests.GetValueOrDefault(TrackKey);
        if (!_hotbarLoaded)
        {
            _hotbar = Hotbar.Load(Myria.Mono.Services.SettingsService.Current.Hotbars.GetValueOrDefault(TrackKey), _player);
            _hotbarLoaded = true;
            SaveHotbar();
        }
        _prevMouse    = ms;
        _lastMousePos = new Point(ms.X, ms.Y);
    }

    public override void OnExit()
    {
        // Leaving to the main menu (or settings): don't lose progress since the last save. Not when
        // a crash is replacing this screen with ErrorScreen: the crashed frame may have left the
        // character half-updated, and the last good save is the safer copy.
        if (!Game1.Instance.IsInCrashState) SaveGame();
        _mouseLook = false;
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
        // Looking around ends with the right button or the window's focus, whatever this frame does
        // (a window opening returns before the camera code below).
        if (_mouseLook && (ms.RightButton != ButtonState.Pressed || !Game1.Instance.IsActive)) EndMouseLook();

        _runner.Pump(); // deliver results of actions that completed since last frame (online only)
        if (_itemCooldown > 0f) _itemCooldown = Math.Max(0f, _itemCooldown - dt);
        if (_hotbarLoaded && _hotbar.Sync(_player)) SaveHotbar();   // a skill learned or a class changed

        // The window icons (bottom right) work over every window but a trade, a talk or death.
        if (HandleShortcutClick(ms)) { _prevMouse = ms; _prevKb = kb; return; }

        if (_remote != null)
        {
            _chat.Update(dt);
            if (HandleInviteClick(ms)) { _prevMouse = ms; _prevKb = kb; return; }
            if (HandleChatKeys(kb)) kb = default;   // typing: the game sees no keys
            // The trade window blocks gameplay input while open (the world goes on).
            AnnounceGuildInvites();
            if (_remote.Trade is { } trade) { HandleTradeWindow(trade, ms, kb); _prevMouse = ms; _prevKb = kb; return; }
            if (((_guildOpen && _remote.Guild != null) || (_friendsOpen && _remote.Friends != null)) && HandleSocialTabs(ms, kb)) { _prevMouse = ms; _prevKb = kb; return; }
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

        // Skills window: modal too, but a skill dragged out of it lands on the hotbar.
        if (_skillsOpen)
        {
            if (WasKeyJustPressed(kb, Keys.Escape)
                || KeyBinding.WasJustPressed(kb, _prevKb, Myria.Mono.Services.SettingsService.Current.Keybindings.OpenSkills))
                _skillsOpen = false;
            else RunSkillsAction(_skillsWindow.Handle(ms, _prevMouse, _player, _hotbar));
            _prevMouse = ms; _prevKb = kb; return;
        }

        // Character and jobs windows: modal like the quest log; their key or Escape closes them.
        if (_characterOpen || _jobsOpen)
        {
            var wk = Myria.Mono.Services.SettingsService.Current.Keybindings;
            bool clicked = ms.LeftButton == ButtonState.Released && _prevMouse.LeftButton == ButtonState.Pressed;
            if (WasKeyJustPressed(kb, Keys.Escape)
                || KeyBinding.WasJustPressed(kb, _prevKb, _characterOpen ? wk.OpenCharacter : wk.OpenJobs))
                _characterOpen = _jobsOpen = false;
            else if (clicked && _characterOpen) RunCharacterAction(_characterWindow.Click(ms.Position));
            else if (clicked && _jobsOpen)      RunJobAction(_jobsWindow.Click(ms.Position));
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
            _questLogOverlay.Open(_player, _trackedQuest);
            _prevMouse = ms; _prevKb = kb; return;
        }

        // OpenCharacter / OpenJobs / OpenSocial (rebindable)
        if (!_showPause && !_showInventory && _npcDialog == null)
        {
            if (KeyBinding.WasJustPressed(kb, _prevKb, kbb.OpenCharacter)) { _characterOpen = true; _prevMouse = ms; _prevKb = kb; return; }
            if (KeyBinding.WasJustPressed(kb, _prevKb, kbb.OpenJobs))      { _jobsOpen = true;      _prevMouse = ms; _prevKb = kb; return; }
            if (KeyBinding.WasJustPressed(kb, _prevKb, kbb.OpenSocial))    { OpenSocial(); _prevMouse = ms; _prevKb = kb; return; }
            if (KeyBinding.WasJustPressed(kb, _prevKb, kbb.OpenSkills))    { _skillsOpen = true; _skillsWindow.Reset(); _prevMouse = ms; _prevKb = kb; return; }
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

        // Hotbar slots 1-12 (rebindable): a key uses its slot; the mouse uses, moves or clears one.
        var hotbarKeys = kbb.HotbarKeys();
        for (int k = 0; k < hotbarKeys.Length; k++)
        {
            if (KeyBinding.WasJustPressed(kb, _prevKb, hotbarKeys[k]))
            {
                UseHotbarSlot(k);
                break;
            }
        }
        HandleHotbarMouse(ms);

        // SelectTarget (rebindable) — nearest alive monster that isn't the current target
        if (KeyBinding.WasJustPressed(kb, _prevKb, kbb.SelectTarget))
            SelectNearestTarget();

        // ── Mouse ──────────────────────────────────────────────────────────────

        // Right-click held on the world (not UI) → look around: the cursor hides and stays where it
        // was pressed (put back there every frame), so it never runs into the screen's edge or out
        // of the window; the camera turns by how far the mouse moved.
        bool rightDown = ms.RightButton == ButtonState.Pressed;
        if (rightDown && !_mouseLook && _prevMouse.RightButton == ButtonState.Released && !IsOverUI(ms.X, ms.Y)
            && Game1.Instance.IsActive)
        {
            _mouseLook = true;
            _lastMousePos = new Point(ms.X, ms.Y);
            Game1.Instance.IsMouseVisible = false;
        }
        if (_mouseLook && (!rightDown || !Game1.Instance.IsActive))
            EndMouseLook();
        if (_mouseLook)
        {
            int dx = ms.X - _lastMousePos.X;
            int dy = ms.Y - _lastMousePos.Y;
            _camYaw   += dx * MouseSens;
            _camPitch  = MathHelper.Clamp(_camPitch + dy * MouseSens, -1.35f, 0.1f);
            if (dx != 0 || dy != 0) Mouse.SetPosition(_lastMousePos.X, _lastMousePos.Y);
        }
        else _lastMousePos = new Point(ms.X, ms.Y);

        // Mouse wheel on the world (not UI) → zoom in or out.
        int wheel = ms.ScrollWheelValue - _prevMouse.ScrollWheelValue;
        if (wheel != 0 && !IsOverUI(ms.X, ms.Y))
            _camDistTarget = ZoomTarget(_camDistTarget, wheel);
        _camDist = MathHelper.Lerp(_camDist, _camDistTarget, 1f - MathF.Exp(-12f * dt));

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

    /// <summary>Where a wheel turn moves the zoom: one step per notch (120 units), in for a
    /// positive turn, kept between <see cref="MinCamDist"/> and <see cref="MaxCamDist"/>.</summary>
    public static float ZoomTarget(float current, int wheelDelta) =>
        MathHelper.Clamp(current - wheelDelta / 120f * ZoomStep, MinCamDist, MaxCamDist);

    private void RunCharacterAction(CharacterAction a)
    {
        switch (a.Kind)
        {
            case CharacterActionKind.Close: _characterOpen = false; break;
            case CharacterActionKind.Allocate:
                _runner.Run(_actions.AllocateStatAsync(a.Stat!, a.Delta), r =>
                {
                    if (r.Success) AudioService.Play(Sfx.Equip, 0.3f, 0.3f);
                });
                break;
        }
    }

    private void RunJobAction(JobAction a)
    {
        switch (a.Kind)
        {
            case JobActionKind.Close: _jobsOpen = false; break;
            case JobActionKind.Choose:
                _runner.Run(_actions.ChooseJobAsync(a.JobId), r =>
                {
                    if (r.Success)
                        AddFloatText(a.JobId is { } id && JobManager.GetById(id) is { } job
                            ? LF("mono.jobs.now_working", WorldDataService.Localize(job.Name)) : L("mono.jobs.stopped"), Theme.GoldSoft);
                    else if (r.Reason == "job_cooldown")
                        AddFloatText(L("mono.jobs.on_cooldown"), Theme.Error);
                });
                break;
        }
    }

    private bool IsOverUI(int x, int y) =>
        _questLogOverlay.IsOpen || ShortcutBar.HotbarBounds(_sw, _sh).Contains(x, y) || ShortcutBar.Bounds(_sw, _sh).Contains(x, y)
        || _hotbarDragging;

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
}
