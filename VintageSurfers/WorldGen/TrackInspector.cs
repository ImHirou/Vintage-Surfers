using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using VintageSurfers.Track;
using static VintageSurfers.Track.TrackConstants;

namespace VintageSurfers.WorldGen;

/// <summary> Checks the generated road in loaded chunks. Used by <c>/vsurf track stats</c> and the server smoke test. </summary>
public static class TrackInspector
{
    public readonly struct Stats
    {
        public int Checked { get; init; }
        public int Unloaded { get; init; }
        public int Paved { get; init; }
        public int Clear { get; init; }
        public int Wet { get; init; }
        /// <summary> A few obstructions: block code, arc length, lateral offset, height above the deck. </summary>
        public string Samples { get; init; }

        public double PavedShare => Checked == 0 ? 0 : (double)Paved / Checked;
        public double ClearShare => Checked == 0 ? 0 : (double)Clear / Checked;

        public string Format() => string.Format(CultureInfo.InvariantCulture,
            "checked={0} unloaded={1} paved={2:0.0}% clear={3:0.0}% wet={4}{5}", Checked, Unloaded, PavedShare * 100, ClearShare * 100, Wet,
            string.IsNullOrEmpty(Samples) ? "" : " obstructions: " + Samples);
    }

    /// <summary>
    /// Samples the lanes every block between two arc lengths: the deck must be solid, the next four blocks above it
    /// empty, and no liquid anywhere in between. Positions in unloaded chunks are only counted.
    /// </summary>
    public static Stats Inspect(IWorldAccessor world, TrackPath track, double s0, double s1)
    {
        IBlockAccessor blocks = world.BlockAccessor;
        var pos = new BlockPos(0);
        int checkedCount = 0, unloaded = 0, paved = 0, clear = 0, wet = 0;
        var samples = new List<string>();
        for (double s = Math.Max(s0, StartLine); s < s1; s += 1)
        {
            TrackFrame frame = track.FrameAt(s + 0.5);
            for (double l = -LanesHalfWidth + 0.5; l <= LanesHalfWidth; l += 1)
            {
                pos.Set((int)Math.Floor(frame.PointX(l)), track.DeckY, (int)Math.Floor(frame.PointZ(l)));
                if (blocks.GetChunkAtBlockPos(pos) == null)
                {
                    unloaded++;
                    continue;
                }

                checkedCount++;
                if (blocks.GetBlock(pos).SideSolid[BlockFacing.UP.Index])
                {
                    paved++;
                }

                bool empty = true;
                for (int dy = 1; dy <= 4; dy++)
                {
                    pos.Y = track.DeckY + dy;
                    Block block = blocks.GetBlock(pos);
                    if (Obstructs(block))
                    {
                        empty = false;
                        if (samples.Count < 6)
                        {
                            samples.Add(string.Format(CultureInfo.InvariantCulture, "{0}@s{1:0}/l{2:0.#}/+{3}", block.Code?.ToShortString(), s, l, dy));
                        }
                    }

                    if (blocks.GetBlock(pos, BlockLayersAccess.Fluid).Id != 0)
                    {
                        empty = false;
                        wet++;
                    }
                }

                if (empty)
                {
                    clear++;
                }
            }
        }

        return new Stats { Checked = checkedCount, Unloaded = unloaded, Paved = paved, Clear = clear, Wet = wet, Samples = string.Join(", ", samples) };
    }

    private static string MergeSamples(string? first, string? second) => string.Join(", ",
        new[] { first, second }.Where(text => !string.IsNullOrEmpty(text)).SelectMany(text => text!.Split(", ")).Take(6));

    /// <summary> A thin worldgen snow layer does not count. </summary>
    private static bool Obstructs(Block block)
    {
        Cuboidf[]? boxes = block.CollisionBoxes;
        if (boxes == null)
        {
            return false;
        }

        foreach (Cuboidf box in boxes)
        {
            if (box.Y2 > 0.2f)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Loads the corridor slice by slice and inspects each slice as soon as it is loaded (an empty server unloads chunks
    /// quickly). Reports the totals once the last slice is done. Main thread.
    /// </summary>
    public static void InspectLoading(ICoreServerAPI sapi, TrackPath track, double s0, double s1, Action<Stats> done)
    {
        const double slice = 96;
        Stats total = default;
        void Next(double from)
        {
            if (from >= s1)
            {
                done(total);
                return;
            }

            double to = Math.Min(s1, from + slice);
            (int x1, int z1, int x2, int z2) = TrackChunkLoader.SliceRectangle(track, from, to);
            sapi.WorldManager.LoadChunkColumnPriority(x1, z1, x2, z2, new ChunkLoadOptions
            {
                OnLoaded = () =>
                {
                    Stats part = Inspect(sapi.World, track, from, to);
                    total = new Stats
                    {
                        Checked = total.Checked + part.Checked,
                        Unloaded = total.Unloaded + part.Unloaded,
                        Paved = total.Paved + part.Paved,
                        Clear = total.Clear + part.Clear,
                        Wet = total.Wet + part.Wet,
                        Samples = MergeSamples(total.Samples, part.Samples)
                    };
                    Next(to);
                }
            });
        }

        Next(s0);
    }

    public static string Describe(TrackPath track, double upTo)
    {
        var text = new StringBuilder();
        TrackFrame spawn = track.FrameAt(SpawnS);
        text.AppendFormat(CultureInfo.InvariantCulture, "origin=({0:0.#}, {1:0.#}) deckY={2} spawn=({3:0.#}, {4}, {5:0.#}) yaw={6:0.##}",
            track.OriginX, track.OriginZ, track.DeckY, spawn.X, track.DeckY + 1, spawn.Z, spawn.Yaw);
        foreach (TrackPath.Segment segment in track.SegmentsUpTo(upTo))
        {
            text.AppendFormat(CultureInfo.InvariantCulture, "\n  s {0,7:0.0} → {1,7:0.0}: heading {2,5:+0.0;-0.0;0.0}°",
                segment.Start, segment.End, segment.PhiTo * 180 / Math.PI);
        }

        return text.ToString();
    }
}
