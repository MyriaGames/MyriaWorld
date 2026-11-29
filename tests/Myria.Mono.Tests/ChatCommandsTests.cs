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
