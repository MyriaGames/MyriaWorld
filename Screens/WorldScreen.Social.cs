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

/// <summary>Chat and parties, friends, guilds and player shops (online only). (Part of <see cref="WorldScreen"/>, split by area.)</summary>
public partial class WorldScreen
{
    // ── Chat and parties (P4, online only) ────────────────────────────────────

    private bool AnyPanelOpen => _npcDialog != null || _showInventory || _showPause || _dialogueOverlay.IsOpen
                              || _worldMap.IsOpen || _fastTravel.IsOpen || _questLogOverlay.IsOpen || _characterOpen || _jobsOpen || _skillsOpen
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

    // ── Social window (online only): friends and guild, one window with a tab each ──

    /// <summary>The social key: the friends or guild window, whichever was shown last; offline, a note.</summary>
    private void OpenSocial()
    {
        if (_remote is null) { AddFloatText(L("mono.social.online_only"), Theme.ForegroundDim); return; }
        if (_socialShowsGuild) { _guildOpen = true; _guildWindow.Reset(); }
        else { _friendsOpen = true; _friendsWindow.Reset(); }
    }

    private bool _socialShowsGuild;

    private static Rectangle SocialTab(Rectangle window, int i) => new(window.X + i * 132, window.Y - 30, 128, 28);

    private void DrawSocialTabs(SpriteBatch sb, Rectangle window)
    {
        var mouse = Mouse.GetState().Position;
        string[] labels = [L("mono.social.friends"), L("mono.social.guild")];
        for (int i = 0; i < 2; i++)
        {
            var t = SocialTab(window, i);
            bool on = (i == 1) == _guildOpen;
            Gfx.Rect(sb, t, on ? Theme.BlueActive : t.Contains(mouse) ? Theme.NavHover : Theme.PanelDark);
            Gfx.Border(sb, t, Theme.Gold * (on ? 0.9f : 0.45f));
            Gfx.TextCentered(sb, Assets.FontSmall, labels[i], t, on ? Theme.GoldSoft : Theme.ForegroundDim);
        }
    }

    /// <summary>A click on the social tabs above the open friends or guild window switches between
    /// them (true: handled). The key toggles the window shut, like the other windows.</summary>
    private bool HandleSocialTabs(MouseState ms, KeyboardState kb)
    {
        if (KeyBinding.WasJustPressed(kb, _prevKb, Myria.Mono.Services.SettingsService.Current.Keybindings.OpenSocial))
        {
            _friendsOpen = _guildOpen = false;
            return true;
        }
        bool clicked = ms.LeftButton == ButtonState.Released && _prevMouse.LeftButton == ButtonState.Pressed;
        if (!clicked) return false;
        var window = _guildOpen ? Myria.Mono.UI.GuildOverlay.Bounds(_sw, _sh) : Myria.Mono.UI.FriendsOverlay.Bounds(_sw, _sh);
        for (int i = 0; i < 2; i++)
        {
            if (!SocialTab(window, i).Contains(ms.Position)) continue;
            _socialShowsGuild = i == 1;
            _guildOpen   = _socialShowsGuild;
            _friendsOpen = !_socialShowsGuild;
            if (_guildOpen) _guildWindow.Reset(); else _friendsWindow.Reset();
            return true;
        }
        return false;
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

    /// <summary>In a cave or a dungeon, under the mountains.</summary>
    private bool Underground => _currentTerrain is "cave" or "dungeon";

    /// <summary>Out of the weather and the night sky: in a guild interior or underground.</summary>
    private bool Sheltered => Indoors || Underground;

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
}
