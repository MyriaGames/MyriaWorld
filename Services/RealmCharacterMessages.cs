namespace Myria.Mono.Services;

/// <summary>
/// Which text to show for the outcome of a character call to the Mono realm (SV5). The realm's
/// refusal codes are the same names the offline checks use, so most map onto the creation
/// screen's existing messages. Pure, so the mapping is testable without a running game.
/// </summary>
public static class RealmCharacterMessages
{
    /// <summary>Locale key for a failed create (format argument {0}: the name, where used).</summary>
    public static string CreateErrorKey(RealmCallResult result, string? code) => result switch
    {
        RealmCallResult.Refused => code switch
        {
            "name_taken"    => "mono.create.err.name_exists",
            "name_too_long" => "mono.create.err.name_too_long",
            "name_invalid"  => "mono.create.err.name_invalid",
            "race_invalid"  => "mono.create.err.select_race",
            "class_invalid" => "mono.create.err.select_class",
            "too_many"      => "mono.online.err.too_many",
            _               => "mono.online.err.refused",
        },
        RealmCallResult.Banned => "mono.online.err.banned",
        _                      => "mono.online.err.server",
    };

    /// <summary>Locale key for a failed delete ({0}: the name).</summary>
    public static string DeleteErrorKey(RealmCallResult result, string? code = null) => result switch
    {
        RealmCallResult.Refused when code == "in_play" => "mono.online.err.in_play",
        RealmCallResult.NotFound => "mono.online.err.not_found",
        RealmCallResult.Banned   => "mono.online.err.banned",
        _                        => "mono.online.err.server",
    };
}
