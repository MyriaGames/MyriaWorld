using Myria.Mono.Lib.Net;

namespace Myria.Mono.Services;

public enum ChatCommandKind
{
    None,        // nothing typed
    Message,     // Channel, Text (and Target for whispers)
    Reply,       // Text, to whoever whispered last
    Invite,      // Target
    Accept,
    Decline,
    LeaveParty,
    Kick,        // Target
    MakeLeader,  // Target
    Trade,       // Target (MP5)
    LootMaster,  // Target, or null: everyone rolls their own loot again
    Shop,        // open the own shop here, or show it (MP6)
    Guild,       // Text: the /guild subcommand ("" opens the window), Target: its argument (MP7)
    Friend,      // Text: "" (open the window), add, accept, remove; Target: the name (MP8)
    Block,       // Target
    Unblock,     // Target
    Help,
    Unknown,     // Text: the command as typed
    Incomplete,  // Text: the command, missing its name or message
}

/// <summary>What a line typed into the chat box asks for.</summary>
public sealed record ChatCommand(ChatCommandKind Kind, string? Channel = null, string? Target = null, string Text = "");

/// <summary>
/// Parses the chat box (P4). Plain text is said to the players around; slash commands pick another
/// channel or manage the party:
/// <c>/p</c> party, <c>/g</c> global, <c>/s</c> say, <c>/w name text</c> whisper, <c>/r text</c> reply,
/// <c>/invite name</c>, <c>/accept</c>, <c>/decline</c>, <c>/leave</c>, <c>/kick name</c>,
/// <c>/leader name</c>, <c>/lootmaster [name]</c>, <c>/trade name</c>, <c>/shop</c>, <c>/gu text</c> (guild chat),
/// <c>/guild [create TAG name | invite name | rookie name | apply TAG [message] | accept | decline |
/// leave | kick name | promote name | demote name | leader name | disband | buyhouse | foundbase |
/// donate silver]</c>, <c>/friends</c>, <c>/friend [add | accept | remove] name</c>, <c>/block name</c>,
/// <c>/unblock name</c>, <c>/help</c>. Long forms (<c>/party</c>, <c>/global</c>, <c>/say</c>,
/// <c>/whisper</c>, <c>/tell</c>, <c>/reply</c>) work too. Character names have no spaces.
/// </summary>
public static class ChatCommands
{
    public static ChatCommand Parse(string? line)
    {
        line = (line ?? "").Trim();
        if (line.Length == 0) return new(ChatCommandKind.None);
        if (line[0] != '/') return new(ChatCommandKind.Message, ChatChannels.Say, Text: line);

        int space = line.IndexOf(' ');
        string cmd  = (space < 0 ? line[1..] : line[1..space]).ToLowerInvariant();
        string rest = space < 0 ? "" : line[(space + 1)..].Trim();

        switch (cmd)
        {
            case "s" or "say":     return Message(ChatChannels.Say, rest, cmd);
            case "p" or "party":   return Message(ChatChannels.Party, rest, cmd);
            case "g" or "global":  return Message(ChatChannels.Global, rest, cmd);
            case "gu":             return Message(ChatChannels.Guild, rest, cmd);
            case "guild":          return Guild(rest);
            case "friends":        return new(ChatCommandKind.Friend, Text: "");
            case "friend":         return Friend(rest);
            case "block":          return Named(ChatCommandKind.Block, rest, cmd);
            case "unblock":        return Named(ChatCommandKind.Unblock, rest, cmd);
            case "r" or "reply":   return rest.Length == 0 ? Incomplete(cmd) : new(ChatCommandKind.Reply, Text: rest);
            case "w" or "whisper" or "tell":
            {
                int gap = rest.IndexOf(' ');
                if (gap <= 0) return Incomplete(cmd);
                string text = rest[(gap + 1)..].Trim();
                return text.Length == 0 ? Incomplete(cmd)
                     : new(ChatCommandKind.Message, ChatChannels.Whisper, rest[..gap], text);
            }
            case "invite": return Named(ChatCommandKind.Invite, rest, cmd);
            case "kick":   return Named(ChatCommandKind.Kick, rest, cmd);
            case "leader": return Named(ChatCommandKind.MakeLeader, rest, cmd);
            case "trade":  return Named(ChatCommandKind.Trade, rest, cmd);
            case "lootmaster" or "loot":
                return new(ChatCommandKind.LootMaster, Target: rest.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault());
            case "accept":  return new(ChatCommandKind.Accept);
            case "decline": return new(ChatCommandKind.Decline);
            case "leave":   return new(ChatCommandKind.LeaveParty);
            case "shop":        return new(ChatCommandKind.Shop);
            case "help" or "?": return new(ChatCommandKind.Help);
            default:        return new(ChatCommandKind.Unknown, Text: "/" + cmd);
        }
    }

    private static readonly HashSet<string> GuildNamed = ["invite", "rookie", "kick", "promote", "demote", "leader"];
    private static readonly HashSet<string> GuildPlain = ["", "accept", "decline", "leave", "disband", "buyhouse", "foundbase"];

    /// <summary><c>/guild</c> and its subcommands; <c>create</c> takes a tag and a name (the name may
    /// have spaces), the rank commands a character name.</summary>
    private static ChatCommand Guild(string rest)
    {
        int gap = rest.IndexOf(' ');
        string sub = (gap < 0 ? rest : rest[..gap]).ToLowerInvariant();
        string arg = gap < 0 ? "" : rest[(gap + 1)..].Trim();
        if (GuildPlain.Contains(sub)) return new(ChatCommandKind.Guild, Text: sub);
        if (GuildNamed.Contains(sub))
        {
            string name = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
            return name.Length == 0 ? Incomplete("guild " + sub) : new(ChatCommandKind.Guild, Target: name, Text: sub);
        }
        if (sub == "donate")
            return int.TryParse(arg, out int silver) && silver > 0
                ? new(ChatCommandKind.Guild, Target: silver.ToString(), Text: sub) : Incomplete("guild donate");
        if (sub == "apply")
            return arg.Length == 0 ? Incomplete("guild apply") : new(ChatCommandKind.Guild, Target: arg, Text: sub);
        if (sub == "create")
            return arg.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries).Length < 2
                ? Incomplete("guild create") : new(ChatCommandKind.Guild, Target: arg, Text: sub);
        return new(ChatCommandKind.Unknown, Text: "/guild " + sub);
    }

    /// <summary><c>/friend</c> alone opens the window; <c>add</c>, <c>accept</c>, <c>remove</c>
    /// (also <c>decline</c>) take a name.</summary>
    private static ChatCommand Friend(string rest)
    {
        var parts = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return new(ChatCommandKind.Friend, Text: "");
        string sub = parts[0].ToLowerInvariant();
        if (sub == "decline") sub = "remove";
        if (sub is not ("add" or "accept" or "remove")) return new(ChatCommandKind.Unknown, Text: "/friend " + sub);
        return parts.Length < 2 ? Incomplete("friend " + sub) : new(ChatCommandKind.Friend, Target: parts[1], Text: sub);
    }

    private static ChatCommand Message(string channel, string text, string cmd)
        => text.Length == 0 ? Incomplete(cmd) : new(ChatCommandKind.Message, channel, Text: text);

    private static ChatCommand Named(ChatCommandKind kind, string rest, string cmd)
    {
        string name = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        return name.Length == 0 ? Incomplete(cmd) : new(kind, Target: name);
    }

    private static ChatCommand Incomplete(string cmd) => new(ChatCommandKind.Incomplete, Text: "/" + cmd);
}
