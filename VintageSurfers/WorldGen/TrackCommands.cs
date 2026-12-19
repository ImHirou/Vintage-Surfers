using System.Globalization;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
using static VintageSurfers.Track.TrackConstants;

namespace VintageSurfers.WorldGen;

/// <summary> <c>/vsurf track info | track stats [from] [to] | pregen [length]</c> — inspection for admins and the smoke test. </summary>
internal static class TrackCommands
{
    public static void Register(ICoreServerAPI api, TrackServer server)
    {
        CommandArgumentParsers parsers = api.ChatCommands.Parsers;
        api.ChatCommands.GetOrCreate("vsurf")
            .WithDescription("Vintage Surfers administration")
            .RequiresPrivilege(Privilege.controlserver)
            .BeginSubCommand("track")
                .WithDescription("Inspect the generated track")
                .BeginSubCommand("info")
                    .WithDescription("Origin, deck height, spawn and heading schedule")
                    .WithArgs(parsers.OptionalDouble("upTo", 2000))
                    .HandleWith(args => TextCommandResult.Success(TrackInspector.Describe(server.Track!, (double)args[0])))
                .EndSubCommand()
                .BeginSubCommand("stats")
                    .WithDescription("Check the road surface and clearance in loaded chunks")
                    .WithArgs(parsers.OptionalDouble("from", StartLine), parsers.OptionalDouble("to", 512))
                    .HandleWith(args =>
                    {
                        double from = (double)args[0], to = (double)args[1];
                        TrackInspector.InspectLoading(api, server.Track!, from, to, stats =>
                            server.Mod.Logger.Notification("track stats {0:0}..{1:0}: {2}", from, to, stats.Format()));
                        return TextCommandResult.Success(string.Format(CultureInfo.InvariantCulture,
                            "[vintagesurfers] inspecting the track from {0:0} to {1:0}, results go to the server log", from, to));
                    })
                .EndSubCommand()
            .EndSubCommand()
            .BeginSubCommand("pregen")
                .WithDescription("Generate the corridor up to an arc length")
                .WithArgs(parsers.OptionalDouble("upTo", 1024))
                .HandleWith(args =>
                {
                    double upTo = (double)args[0];
                    server.Loader!.RequestUpTo(upTo);
                    return TextCommandResult.Success(string.Format(CultureInfo.InvariantCulture,
                        "[vintagesurfers] pregen requested up to {0:0}, ready up to {1:0}", upTo, server.Loader.ReadyUpTo));
                })
            .EndSubCommand()
            .BeginSubCommand("pregenstatus")
                .WithDescription("How far the corridor is generated")
                .HandleWith(_ => TextCommandResult.Success(string.Format(CultureInfo.InvariantCulture,
                    "[vintagesurfers] pregen ready up to {0:0} of {1:0}", server.Loader!.ReadyUpTo, server.Loader.Target)))
            .EndSubCommand();
    }
}
