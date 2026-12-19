using System;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
using VintageSurfers.Track;
using static VintageSurfers.Track.TrackConstants;

namespace VintageSurfers.WorldGen;

/// <summary>
/// Server side of the track: the lobby is the world spawn, the first kilometre of corridor is generated in the background
/// while players wait, and chunk loading around runners is cut down to what the chase camera sees.
/// </summary>
public sealed class TrackServer : ModSystem
{
    /// <summary> Generated right after start-up, so the first run never waits for the world. </summary>
    public const double PregenerateOnStart = 1024;

    private ICoreServerAPI? sapi;
    private Harmony? harmony;

    public TrackPath? Track { get; private set; }

    public TrackChunkLoader? Loader { get; private set; }

    public override bool ShouldLoad(EnumAppSide forSide) => forSide == EnumAppSide.Server;

    public override void StartServerSide(ICoreServerAPI api)
    {
        if (!SurfersMode.IsActive(api))
        {
            return;
        }

        sapi = api;
        Track = api.ModLoader.GetModSystem<VintageSurfersModSystem>()!.Track;
        Loader = new TrackChunkLoader(api, Track);

        GenerationFrustum.Track = Track;
        harmony = new Harmony(VintageSurfersModSystem.Domain + ".server");
        if (GenerationFrustum.Install(harmony, Mod.Logger))
        {
            Mod.Logger.Notification("Generation frustum installed: chunks only load ahead of runners.");
        }

        api.Event.SaveGameLoaded += SetLobbySpawn;
        api.Event.ServerRunPhase(EnumServerRunPhase.RunGame, () => Loader.RequestUpTo(PregenerateOnStart));
        TrackCommands.Register(api, this);
    }

    /// <summary> Where players spawn and wait between runs: on the lobby plaza, facing down the track. </summary>
    public static PlayerSpawnPos LobbySpawn(TrackPath track)
    {
        TrackFrame frame = track.FrameAt(SpawnS);
        return new PlayerSpawnPos((int)Math.Floor(frame.X), track.DeckY + 1, (int)Math.Floor(frame.Z)) { yaw = frame.Yaw, pitch = 0 };
    }

    private void SetLobbySpawn()
    {
        if (sapi == null || Track == null)
        {
            return;
        }

        // SetDefaultSpawnPosition throws on a fresh world (no spawn yet), so the save game is written directly.
        PlayerSpawnPos spawn = LobbySpawn(Track);
        sapi.WorldManager.SaveGame.DefaultSpawn = spawn;
        Mod.Logger.Notification("lobby spawn at {0}, {1}, {2} (deck {3})", spawn.x, spawn.y, spawn.z, Track.DeckY);
    }

    public override void Dispose()
    {
        GenerationFrustum.Track = null;
        harmony?.UnpatchAll(harmony.Id);
        harmony = null;
    }
}
