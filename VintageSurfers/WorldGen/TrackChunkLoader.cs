using System;
using Vintagestory.API.Server;
using VintageSurfers.Track;
using static VintageSurfers.Track.TrackConstants;

namespace VintageSurfers.WorldGen;

/// <summary>
/// Generates the corridor ahead of time, one slice of track at a time, so a runner rarely outruns world generation.
/// Only a narrow band along the track is requested; the view around it comes from the regular (frustum-filtered) loading.
/// Generated columns are saved, so later runs load them from disk.
/// </summary>
public sealed class TrackChunkLoader
{
    private const double SliceLength = 96;
    private const double BandHalfWidth = CutOuter + 8;

    private readonly ICoreServerAPI sapi;
    private readonly TrackPath track;
    private double target = GateStart;
    private double requested = GateStart;
    private bool busy;

    public TrackChunkLoader(ICoreServerAPI sapi, TrackPath track)
    {
        this.sapi = sapi;
        this.track = track;
    }

    /// <summary> The corridor is generated and loaded (or saved) up to this arc length. </summary>
    public double ReadyUpTo { get; private set; } = GateStart;

    public double Target => target;

    public event Action? Progressed;

    /// <summary> Extends the corridor to generate. Cheap to call often: one slice is in flight at a time. </summary>
    public void RequestUpTo(double s)
    {
        if (s > target)
        {
            target = s;
        }

        Pump();
    }

    private void Pump()
    {
        if (busy || requested >= target)
        {
            return;
        }

        double s0 = requested;
        double s1 = Math.Min(target, s0 + SliceLength);
        (int cx1, int cz1, int cx2, int cz2) = SliceRectangle(track, s0, s1);
        busy = true;
        requested = s1;
        sapi.WorldManager.LoadChunkColumnPriority(cx1, cz1, cx2, cz2, new ChunkLoadOptions
        {
            OnLoaded = () =>
            {
                busy = false;
                ReadyUpTo = Math.Max(ReadyUpTo, s1);
                Progressed?.Invoke();
                Pump();
            }
        });
    }

    /// <summary> Chunk columns covering the band along the track between two arc lengths. </summary>
    public static (int X1, int Z1, int X2, int Z2) SliceRectangle(TrackPath track, double s0, double s1)
    {
        double minX = double.MaxValue, minZ = double.MaxValue, maxX = double.MinValue, maxZ = double.MinValue;
        for (double s = s0; ; s = Math.Min(s1, s + 8))
        {
            TrackFrame frame = track.FrameAt(s);
            foreach (double side in new[] { -BandHalfWidth, BandHalfWidth })
            {
                double x = frame.PointX(side);
                double z = frame.PointZ(side);
                minX = Math.Min(minX, x);
                maxX = Math.Max(maxX, x);
                minZ = Math.Min(minZ, z);
                maxZ = Math.Max(maxZ, z);
            }

            if (s >= s1)
            {
                break;
            }
        }

        return ((int)Math.Floor(minX / 32), (int)Math.Floor(minZ / 32), (int)Math.Floor(maxX / 32), (int)Math.Floor(maxZ / 32));
    }
}
