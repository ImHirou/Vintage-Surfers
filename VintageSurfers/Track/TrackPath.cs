using System;
using System.Threading;
using static VintageSurfers.Track.TrackConstants;

namespace VintageSurfers.Track;

/// <summary>
/// The track's centre line: a pure function of the world seed, identical on client and server.
/// The heading alternates between straight stretches and gentle diagonals of 5–10° joined by smoothstep transitions,
/// so |heading| never exceeds 10° and world X grows monotonically with the arc length.
/// The centre line is integrated lazily in fixed steps; readers use immutable snapshots and may run on any thread.
/// </summary>
public sealed class TrackPath
{
    public const double Step = 0.5;
    private const double ExtendAhead = 512;
    private const double MaxArcLength = 4_000_000;

    private readonly object extendLock = new();
    private Snapshot snapshot;

    public long Seed { get; }
    public double OriginX { get; }
    public double OriginZ { get; }
    /// <summary> Y of the paved surface block. Runners stand on DeckY + 1. </summary>
    public int DeckY { get; }

    public TrackPath(long seed, double originX, double originZ, int deckY)
    {
        Seed = seed;
        OriginX = originX;
        OriginZ = originZ;
        DeckY = deckY;

        var segments = new Segment[64];
        segments[0] = new Segment(DomainStart, StraightStart, 0, 0);
        var xs = new double[8192];
        var zs = new double[8192];
        xs[0] = originX + DomainStart;
        zs[0] = originZ;
        snapshot = new Snapshot(xs, zs, 1, segments, 1);
    }

    /// <summary> A straight or diagonal stretch. Its first <see cref="TrackConstants.TransitionLength"/> blocks turn from the previous heading. </summary>
    public readonly struct Segment
    {
        public readonly double Start;
        public readonly double End;
        public readonly double PhiFrom;
        public readonly double PhiTo;

        public Segment(double start, double end, double phiFrom, double phiTo)
        {
            Start = start;
            End = end;
            PhiFrom = phiFrom;
            PhiTo = phiTo;
        }

        public bool Turns => PhiFrom != PhiTo;
        public double TransitionEnd => Turns ? Start + TransitionLength : Start;
    }

    private sealed class Snapshot
    {
        public readonly double[] X;
        public readonly double[] Z;
        public readonly int Count;
        public readonly Segment[] Segments;
        public readonly int SegmentCount;

        public Snapshot(double[] x, double[] z, int count, Segment[] segments, int segmentCount)
        {
            X = x;
            Z = z;
            Count = count;
            Segments = segments;
            SegmentCount = segmentCount;
        }

        public double SampledEnd => DomainStart + (Count - 1) * Step;
    }

    #region Queries

    /// <summary> Heading at an arc length, radians from +X towards +Z. </summary>
    public double HeadingAt(double s) => Heading(Ensure(s), s);

    /// <summary> d(heading)/ds. Non-zero only inside transitions. </summary>
    public double CurvatureAt(double s) => Curvature(Ensure(s), s);

    public TrackFrame FrameAt(double s)
    {
        Snapshot snap = Ensure(s + Step);
        if (s <= DomainStart)
        {
            return new TrackFrame(s, snap.X[0] + (s - DomainStart), snap.Z[0], 0);
        }

        int i = (int)((s - DomainStart) / Step);
        if (i > snap.Count - 2)
        {
            i = snap.Count - 2;
        }

        double si = DomainStart + i * Step;
        double ds = s - si;
        double phiMid = Heading(snap, si + ds * 0.5);
        return new TrackFrame(s, snap.X[i] + ds * Math.Cos(phiMid), snap.Z[i] + ds * Math.Sin(phiMid), Heading(snap, s));
    }

    /// <summary>
    /// Closest centre-line point to a horizontal world position: returns its arc length and the signed lateral offset.
    /// Pass the result for a nearby position as <paramref name="hint"/> to converge in one or two iterations.
    /// </summary>
    public (double S, double L) Project(double x, double z, double hint = double.NaN)
    {
        double s = double.IsNaN(hint) ? InitialGuess(x) : hint;
        TrackFrame frame = default;
        double lateral = 0;

        for (int iteration = 0; iteration < 10; iteration++)
        {
            frame = FrameAt(s);
            double dx = x - frame.X;
            double dz = z - frame.Z;
            double along = dx * frame.Fx + dz * frame.Fz;
            lateral = dx * frame.Rx + dz * frame.Rz;

            // Newton on d/ds dot(P - C(s), F(s)) = -1 + curvature * lateral.
            double denominator = Math.Max(0.25, 1 - CurvatureAt(s) * lateral);
            double step = Math.Clamp(along / denominator, -16, 16);
            s += step;
            if (Math.Abs(step) < 1e-9)
            {
                return (s, lateral);
            }
        }

        frame = FrameAt(s);
        lateral = (x - frame.X) * frame.Rx + (z - frame.Z) * frame.Rz;
        return (s, lateral);
    }

    /// <summary> True when the heading is constant over the whole interval (no transition touches it). </summary>
    public bool IsStraightBetween(double s0, double s1)
    {
        Snapshot snap = Ensure(s1);
        for (int i = FindSegment(snap, s0); i < snap.SegmentCount; i++)
        {
            Segment segment = snap.Segments[i];
            if (segment.Start > s1)
            {
                break;
            }

            if (segment.Turns && segment.TransitionEnd > s0 && segment.Start < s1)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary> The heading schedule up to an arc length, for tests and debug output. </summary>
    public Segment[] SegmentsUpTo(double s)
    {
        Snapshot snap = Ensure(s);
        int count = Math.Min(snap.SegmentCount, FindSegment(snap, s) + 1);
        var result = new Segment[count];
        Array.Copy(snap.Segments, result, count);
        return result;
    }

    #endregion

    #region Integration

    private Snapshot Ensure(double s)
    {
        Snapshot snap = Volatile.Read(ref snapshot);
        return snap.SampledEnd >= s ? snap : Extend(s);
    }

    private Snapshot Extend(double target)
    {
        if (double.IsNaN(target) || target > MaxArcLength)
        {
            throw new ArgumentOutOfRangeException(nameof(target), target, "Track queried beyond its supported length.");
        }

        lock (extendLock)
        {
            Snapshot snap = snapshot;
            if (snap.SampledEnd >= target)
            {
                return snap;
            }

            double goal = target + ExtendAhead;
            int needed = (int)Math.Ceiling((goal - DomainStart) / Step) + 2;
            double[] xs = snap.X;
            double[] zs = snap.Z;
            if (needed > xs.Length)
            {
                int capacity = Math.Max(needed, xs.Length * 2);
                Array.Resize(ref xs, capacity);
                Array.Resize(ref zs, capacity);
            }

            Segment[] segments = snap.Segments;
            int segmentCount = snap.SegmentCount;
            int count = snap.Count;

            // Writes only go past the published counts, so readers of older snapshots never see them.
            while (DomainStart + (count - 1) * Step < goal)
            {
                double sampled = DomainStart + (count - 1) * Step;
                double segmentsEnd = segments[segmentCount - 1].End;
                if (sampled + Step > segmentsEnd)
                {
                    Segment last = segments[segmentCount - 1];
                    double drift = zs[count - 1] + (segmentsEnd - sampled) * Math.Sin(last.PhiTo) - OriginZ;
                    if (segmentCount == segments.Length)
                    {
                        Array.Resize(ref segments, segments.Length * 2);
                    }

                    segments[segmentCount] = NextSegment(segmentCount, segmentsEnd, last.PhiTo, drift);
                    segmentCount++;
                }

                double phi = Heading(segments, segmentCount, sampled + Step * 0.5);
                xs[count] = xs[count - 1] + Step * Math.Cos(phi);
                zs[count] = zs[count - 1] + Step * Math.Sin(phi);
                count++;
            }

            var next = new Snapshot(xs, zs, count, segments, segmentCount);
            Volatile.Write(ref snapshot, next);
            return next;
        }
    }

    private Segment NextSegment(int index, double start, double previousPhi, double drift)
    {
        TrackRng rng = TrackRng.For(Seed, 0x7EAC, index);
        double length = rng.Range(SegmentMinLength, SegmentMaxLength);
        double phi = 0;

        // A diagonal always returns to straight; a straight turns diagonal 60% of the time.
        if (previousPhi == 0 && rng.Chance(0.6))
        {
            double magnitude = rng.Range(MinDiagonalDegrees, MaxDiagonalDegrees) * Math.PI / 180;
            double towardsAxis = drift > DriftSoftLimit ? -1 : drift < -DriftSoftLimit ? 1 : 0;
            double sign = towardsAxis != 0
                ? (rng.Chance(0.85) ? towardsAxis : -towardsAxis)
                : (rng.Chance(0.5) ? 1 : -1);
            phi = sign * magnitude;
        }

        return new Segment(start, start + length, previousPhi, phi);
    }

    private double InitialGuess(double x)
    {
        Snapshot snap = Volatile.Read(ref snapshot);
        if (x <= snap.X[0])
        {
            return DomainStart + (x - snap.X[0]);
        }

        // X grows by at least cos(10°) per block of arc length.
        while (snap.X[snap.Count - 1] < x)
        {
            double behind = x - snap.X[snap.Count - 1];
            snap = Extend(snap.SampledEnd + behind / 0.98 + 1);
        }

        int lo = 0;
        int hi = snap.Count - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) >> 1;
            if (snap.X[mid] <= x)
            {
                lo = mid;
            }
            else
            {
                hi = mid - 1;
            }
        }

        return DomainStart + lo * Step;
    }

    private static double Heading(Snapshot snap, double s) => Heading(snap.Segments, snap.SegmentCount, s);

    private static double Heading(Segment[] segments, int count, double s)
    {
        Segment segment = segments[FindSegment(segments, count, s)];
        if (!segment.Turns)
        {
            return segment.PhiTo;
        }

        double t = (s - segment.Start) / TransitionLength;
        if (t <= 0)
        {
            return segment.PhiFrom;
        }

        if (t >= 1)
        {
            return segment.PhiTo;
        }

        return segment.PhiFrom + (segment.PhiTo - segment.PhiFrom) * t * t * (3 - 2 * t);
    }

    private static double Curvature(Snapshot snap, double s)
    {
        Segment segment = snap.Segments[FindSegment(snap, s)];
        double t = (s - segment.Start) / TransitionLength;
        if (!segment.Turns || t <= 0 || t >= 1)
        {
            return 0;
        }

        return (segment.PhiTo - segment.PhiFrom) / TransitionLength * 6 * t * (1 - t);
    }

    private static int FindSegment(Snapshot snap, double s) => FindSegment(snap.Segments, snap.SegmentCount, s);

    private static int FindSegment(Segment[] segments, int count, double s)
    {
        int lo = 0;
        int hi = count - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) >> 1;
            if (segments[mid].Start <= s)
            {
                lo = mid;
            }
            else
            {
                hi = mid - 1;
            }
        }

        return lo;
    }

    #endregion
}
