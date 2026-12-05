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

/// <summary>Drawing the 3-D world. (Part of <see cref="WorldScreen"/>, split by area.)</summary>
public partial class WorldScreen
{
    // ── Draw ──────────────────────────────────────────────────────────────────

    public override void Draw(SpriteBatch sb)
    {
        var gd = ScreenManager.Instance.GraphicsDevice;

        // First thing in the frame: re-render the world map for a new window size if it (or
        // fast travel, which shows the same texture) is on screen. It switches render targets,
        // which must not happen after drawing to the back buffer has started.
        _worldMap.Prepare(gd.Viewport.Width, gd.Viewport.Height, visible: _worldMap.IsOpen || _fastTravel.IsOpen);

        // Underground (a cave, a dungeon) the surface and the mountains over it are not drawn, and the
        // dark closes in.
        bool underground = Underground;
        gd.Clear(underground ? UndergroundDark : _weather.SkyColor);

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
            MathF.Sin(_camYaw) * cosP * _camDist,
           -MathF.Sin(_camPitch) * _camDist,
            MathF.Cos(_camYaw) * cosP * _camDist);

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
        if (underground)
        {
            _effect.FogEnabled = true;
            _effect.FogStart = 10f;
            _effect.FogEnd = 70f;
            _effect.FogColor = UndergroundDark.ToVector3();
        }

        // Navmesh floor
        _navRenderer.Draw(gd, _effect, underground);

        gd.RasterizerState = RasterizerState.CullClockwise;
        _effect.TextureEnabled = true;

        // Worn dirt path strips connecting rooms, and monster-spawn clearing decals —
        // both drawn flush against the floor, before props/characters on top of them.
        if (!underground) _paths.Draw(gd, _effect);

        // Brooks: channel, bridges and flowing water (Royas).
        if (!underground) _brooks.Draw(gd, _effect, (float)(Environment.TickCount64 % 1_000_000) / 1000f);
        if (!underground) _terraces.Draw(gd, _effect);   // terraces, stairs, arches, gates
        gd.RasterizerState = RasterizerState.CullClockwise;
        _effect.TextureEnabled = true;

        // Every prop/character mesh below shares the same neutral grain texture,
        // multiplied by each mesh's own per-face vertex-color shading.
        _effect.Texture = ProceduralTextures.Detail;

        // World decorations (trees, rocks, pillars, etc.)
        _decorations.Draw(gd, _effect);
        _scenery?.Batch.Draw(gd, _effect);

        // NPCs (this room and the next ones)
        foreach (var npc in _visibleNpcs)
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

        // Gather nodes (this room and the next ones)
        foreach (var node in _visibleGatherNodes)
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
        if (_townWallIdx.Length > 0)
        {
            _effect.World = Matrix.Identity;
            foreach (var pass in _effect.CurrentTechnique.Passes)
            {
                pass.Apply();
                gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, _townWallVerts, 0, _townWallVerts.Length,
                                             _townWallIdx, 0, _townWallIdx.Length / 3);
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
        if (nightTint.A > 0 && !Sheltered)
            Gfx.Rect(sb, 0, 0, _sw, _sh, nightTint);
        // Weather overlay (atmospheric darkening + rain drops): none indoors or underground
        if (!Sheltered) _weather.DrawOverlay(sb, _sw, _sh);
        DrawHud(sb);
        if (_remote != null)
        {
            DrawPartyFrames(sb);
            DrawInvitePrompt(sb);
            _chat.Draw(sb, _sw, _sh);
            if (_remote.Trade is { } openTrade)
                _tradeWindow.Draw(sb, _sw, _sh, openTrade, _player.Inventory.Items, Mouse.GetState().Position);
            else if (_guildOpen && _remote.Guild is { } guildInfo)
            {
                _guildWindow.Draw(sb, _sw, _sh, guildInfo, _player.Name, Mouse.GetState().Position);
                DrawSocialTabs(sb, Myria.Mono.UI.GuildOverlay.Bounds(_sw, _sh));
            }
            else if (_friendsOpen && _remote.Friends is { } friendsInfo)
            {
                _friendsWindow.Draw(sb, _sw, _sh, friendsInfo, Mouse.GetState().Position);
                DrawSocialTabs(sb, Myria.Mono.UI.FriendsOverlay.Bounds(_sw, _sh));
            }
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
        if (_characterOpen) _characterWindow.Draw(sb, _sw, _sh, _player, Myria.Mono.Services.SettingsService.Current.Keybindings.OpenCharacter, Mouse.GetState().Position);
        if (_jobsOpen)      _jobsWindow.Draw(sb, _sw, _sh, _player, Myria.Mono.Services.SettingsService.Current.Keybindings.OpenJobs, Mouse.GetState().Position);
        if (_skillsOpen)
        {
            var hotbarKeys = Myria.Mono.Services.SettingsService.Current.Keybindings.HotbarKeys();
            _skillsWindow.Draw(sb, _sw, _sh, _player, _hotbar, Myria.Mono.Services.SettingsService.Current.Keybindings.OpenSkills,
                i => hotbarKeys[i], Mouse.GetState().Position);
        }
        _worldMap.Draw(sb, _sw, _sh, Myria.Mono.Services.SettingsService.Current.Keybindings.OpenMap,
            _pos, _currentFace, _visitedFaces, _worldNpcs);
        _fastTravel.Draw(sb, _sw, _sh);

        // World-space name/prompt labels (NPCs, gather nodes) project straight from camera
        // position with no awareness of open panels — drawing them after inventory/pause/NPC
        // dialog would put "NpcName" / "[F] Talk" / "[G] Gather" text on top of those panels.
        // Same gating other nearby-interaction logic already uses elsewhere in this file.
        if (!_showInventory && !_showPause && _npcDialog == null && !_isDead && !_questLogOverlay.IsOpen && !_worldMap.IsOpen && !_fastTravel.IsOpen
            && !_characterOpen && !_jobsOpen && !_skillsOpen)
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

    private static readonly Color UndergroundDark = new(14, 12, 18);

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
}
