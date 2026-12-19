using System;
using System.Collections.Generic;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using VintageSurfers.Track;
using static VintageSurfers.Track.TrackConstants;

namespace VintageSurfers.WorldGen;

/// <summary>
/// Frustum culling for chunk generation. The server loads, generates and sends chunks to each player ring by ring
/// (ServerSystemSendChunks.loadSendableChunksAtCurrentRadius → ShapeUtil.GetOctagonPoints). Near the track only the rings'
/// columns that the chase camera can see are kept: a small radius around the runner plus a wedge ahead along the track.
/// Nothing behind or far to the sides is generated or sent.
/// </summary>
public static class GenerationFrustum
{
    /// <summary> Rings up to this radius (chunks) are kept whole, around the runner and the camera behind them. </summary>
    public const int NearRadius = 1;
    /// <summary> Half of the kept view angle. A 16:9 screen at the default FOV sees about ±51°. </summary>
    public const double HalfAngleDegrees = 62;
    /// <summary> The wedge starts this far behind the runner, where the camera hangs. </summary>
    public const double ApexBehind = 24;
    /// <summary> Columns this close to the centre line ahead are always kept, whatever the angle. </summary>
    public const double CorridorHalfWidth = CutOuter + 32;
    /// <summary> Farther than this from the track (blocks), a player is not running: vanilla rings. </summary>
    public const double TrackReach = 96;

    private static readonly double Tan = Math.Tan(HalfAngleDegrees * Math.PI / 180);

    /// <summary> Set while the server runs a Vintage Surfers world. Null means vanilla behaviour. </summary>
    public static volatile TrackPath? Track;

    /// <summary> Replaces the ring query inside the chunk sending loop. </summary>
    public static Vec2i[] RingPoints(int chunkX, int chunkZ, int radius)
    {
        Vec2i[] ring = ShapeUtil.GetOctagonPoints(chunkX, chunkZ, radius);
        TrackPath? track = Track;
        if (track == null || radius <= NearRadius)
        {
            return ring;
        }

        double centerX = chunkX * 32 + 16;
        double centerZ = chunkZ * 32 + 16;
        (double s, double l) = track.Project(centerX, centerZ);
        if (s < GateStart - TrackReach || Math.Abs(l) > TrackReach)
        {
            return ring;
        }

        TrackFrame apex = track.FrameAt(s - ApexBehind);
        TrackFrame ahead = track.FrameAt(s + 64);
        double fx = ahead.X - apex.X;
        double fz = ahead.Z - apex.Z;
        double length = Math.Sqrt(fx * fx + fz * fz);
        fx /= length;
        fz /= length;

        var kept = new List<Vec2i>(ring.Length);
        foreach (Vec2i point in ring)
        {
            if (Visible(track, point, apex, fx, fz, s))
            {
                kept.Add(point);
            }
        }

        return kept.ToArray();
    }

    private static bool Visible(TrackPath track, Vec2i chunk, TrackFrame apex, double fx, double fz, double runnerS)
    {
        double x0 = chunk.X * 32;
        double z0 = chunk.Y * 32;
        for (int corner = 0; corner < 5; corner++)
        {
            double x = corner == 4 ? x0 + 16 : x0 + (corner & 1) * 32;
            double z = corner == 4 ? z0 + 16 : z0 + (corner >> 1) * 32;
            double vx = x - apex.X;
            double vz = z - apex.Z;
            double along = vx * fx + vz * fz;
            double across = Math.Abs(vz * fx - vx * fz);
            if (along > 0 && across <= along * Tan + 16)
            {
                return true;
            }

            (double s, double l) = track.Project(x, z, runnerS);
            if (s >= runnerS - ApexBehind && Math.Abs(l) <= CorridorHalfWidth)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary> Patches the sending loop. Returns false (and leaves vanilla untouched) if its IL no longer matches. </summary>
    public static bool Install(Harmony harmony, ILogger logger)
    {
        var target = AccessTools.Method(AccessTools.TypeByName("Vintagestory.Server.ServerSystemSendChunks"), "loadSendableChunksAtCurrentRadius");
        if (target == null)
        {
            logger.Warning("Generation frustum: ServerSystemSendChunks.loadSendableChunksAtCurrentRadius not found, chunks load in full rings.");
            return false;
        }

        harmony.Patch(target, transpiler: new HarmonyMethod(typeof(GenerationFrustum), nameof(Transpiler)));
        if (replacements != 1)
        {
            logger.Warning("Generation frustum: expected one ring query in the sending loop, found {0}. Chunks load in full rings.", replacements);
            return false;
        }

        return true;
    }

    private static int replacements;

    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var original = AccessTools.Method(typeof(ShapeUtil), nameof(ShapeUtil.GetOctagonPoints));
        var replacement = AccessTools.Method(typeof(GenerationFrustum), nameof(RingPoints));
        replacements = 0;
        foreach (CodeInstruction instruction in instructions)
        {
            if (instruction.Calls(original))
            {
                instruction.operand = replacement;
                replacements++;
            }

            yield return instruction;
        }
    }
}
