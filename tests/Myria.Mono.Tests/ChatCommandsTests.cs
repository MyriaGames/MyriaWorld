using Myria.Mono.Lib.Net;
using Myria.Mono.Services;
using Xunit;

namespace Myria.Mono.Tests;

/// <summary>P4: what a line typed into the chat box asks for.</summary>
public class ChatCommandsTests
{
    [Theory]
    [InlineData("hello there", ChatChannels.Say, "hello there")]
    [InlineData("  /p  on my way ", ChatChannels.Party, "on my way")]
    [InlineData("/party ready?", ChatChannels.Party, "ready?")]
    [InlineData("/G selling ore", ChatChannels.Global, "selling ore")]
    [InlineData("/say hi", ChatChannels.Say, "hi")]
    [InlineData("/gu for the wolves", ChatChannels.Guild, "for the wolves")]
    public void Messages_GoToTheirChannel(string typed, string channel, string text)
    {
        var c = ChatCommands.Parse(typed);
        Assert.Equal((ChatCommandKind.Message, channel, text), (c.Kind, c.Channel, c.Text));
    }

    [Fact]
    public void Whispers_NameTheTarget()
    {
        var c = ChatCommands.Parse("/w Brom meet at the shrine");
        Assert.Equal((ChatCommandKind.Message, ChatChannels.Whisper, "Brom", "meet at the shrine"), (c.Kind, c.Channel, c.Target, c.Text));
        Assert.Equal("Brom", ChatCommands.Parse("/tell Brom hi").Target);
    }

    [Theory]
    [InlineData("/invite Brom", ChatCommandKind.Invite, "Brom")]
    [InlineData("/kick Brom extra words", ChatCommandKind.Kick, "Brom")]
    [InlineData("/leader Aria", ChatCommandKind.MakeLeader, "Aria")]
    [InlineData("/trade Brom", ChatCommandKind.Trade, "Brom")]
    [InlineData("/lootmaster Brom", ChatCommandKind.LootMaster, "Brom")]
    [InlineData("/lootmaster", ChatCommandKind.LootMaster, null)]
    [InlineData("/shop", ChatCommandKind.Shop, null)]
    [InlineData("/accept", ChatCommandKind.Accept, null)]
    [InlineData("/decline", ChatCommandKind.Decline, null)]
    [InlineData("/leave", ChatCommandKind.LeaveParty, null)]
    [InlineData("/help", ChatCommandKind.Help, null)]
    public void PartyCommands(string typed, ChatCommandKind kind, string? target)
    {
        var c = ChatCommands.Parse(typed);
        Assert.Equal((kind, target), (c.Kind, c.Target));
    }

    [Theory]
    [InlineData("/guild", "", null)]
    [InlineData("/guild create IRW Iron Wolves", "create", "IRW Iron Wolves")]
    [InlineData("/guild invite Brom", "invite", "Brom")]
    [InlineData("/guild rookie Brom", "rookie", "Brom")]
    [InlineData("/guild apply IRW strong arm, good company", "apply", "IRW strong arm, good company")]
    [InlineData("/Guild PROMOTE Brom extra", "promote", "Brom")]
    [InlineData("/guild accept", "accept", null)]
    [InlineData("/guild disband", "disband", null)]
    [InlineData("/guild buyhouse", "buyhouse", null)]
    [InlineData("/guild foundbase", "foundbase", null)]
    [InlineData("/guild donate 25", "donate", "25")]
    public void GuildCommands(string typed, string sub, string? target)
    {
        var c = ChatCommands.Parse(typed);
        Assert.Equal((ChatCommandKind.Guild, sub, target), (c.Kind, c.Text, c.Target));
    }

    [Fact]
    public void FriendCommands()
    {
        Assert.Equal((ChatCommandKind.Friend, ""), ChatCommands.Parse("/friends") is var a ? (a.Kind, a.Text) : default);
        Assert.Equal((ChatCommandKind.Friend, "add", "Brom"), ChatCommands.Parse("/friend add Brom") is var b ? (b.Kind, b.Text, b.Target) : default);
        Assert.Equal(("remove", "Brom"), ChatCommands.Parse("/friend decline Brom") is var c ? (c.Text, c.Target) : default);
        Assert.Equal((ChatCommandKind.Block, "Brom"), ChatCommands.Parse("/block Brom") is var d ? (d.Kind, d.Target) : default);
        Assert.Equal((ChatCommandKind.Unblock, "Brom"), ChatCommands.Parse("/unblock Brom") is var e ? (e.Kind, e.Target) : default);
        Assert.Equal(ChatCommandKind.Incomplete, ChatCommands.Parse("/friend add").Kind);
        Assert.Equal(ChatCommandKind.Incomplete, ChatCommands.Parse("/block").Kind);
    }

    [Fact]
    public void GuildCommands_MissingParts_OrUnknown()
    {
        Assert.Equal(ChatCommandKind.Incomplete, ChatCommands.Parse("/guild create IRW").Kind);
        Assert.Equal(ChatCommandKind.Incomplete, ChatCommands.Parse("/guild kick").Kind);
        Assert.Equal(ChatCommandKind.Incomplete, ChatCommands.Parse("/guild apply").Kind);
        Assert.Equal(ChatCommandKind.Incomplete, ChatCommands.Parse("/guild donate lots").Kind);
        Assert.Equal(ChatCommandKind.Unknown, ChatCommands.Parse("/guild dance").Kind);
    }

    [Theory]
    [InlineData("/w Brom")]
    [InlineData("/w")]
    [InlineData("/p")]
    [InlineData("/invite")]
    [InlineData("/r")]
    public void MissingNamesOrMessages_AreIncomplete(string typed)
        => Assert.Equal(ChatCommandKind.Incomplete, ChatCommands.Parse(typed).Kind);

    [Fact]
    public void Nothing_Reply_AndUnknown()
    {
        Assert.Equal(ChatCommandKind.None, ChatCommands.Parse("   ").Kind);
        Assert.Equal((ChatCommandKind.Reply, "ok"), (ChatCommands.Parse("/r ok").Kind, ChatCommands.Parse("/r ok").Text));
        var unknown = ChatCommands.Parse("/dance now");
        Assert.Equal((ChatCommandKind.Unknown, "/dance"), (unknown.Kind, unknown.Text));
    }
}
