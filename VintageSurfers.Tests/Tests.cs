using System.Runtime.CompilerServices;
using VintageSurfers.Track;
using VintageSurfers.WorldGen;
using static VintageSurfers.Track.TrackConstants;

internal static partial class Tests
{
    private static int checks;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int Run()
    {
        TrackDeterminism();
        TrackHeadingLimits();
        TrackStraightStart();
        TrackMonotonicX();
        TrackProjection();
        TrackDrift();
        TrackSegmentRules();
        TrackConcurrency();
        Profile();

        string assets = typeof(Tests).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false)
            .Cast<System.Reflection.AssemblyMetadataAttribute>().First(attribute => attribute.Key == "AssetsDirectory").Value!;
        RampCollider();
        ObstacleDefinitions(assets);
        ObstacleModels(assets);
        SlidePose(assets);
        LayoutDeterminism(assets);
        LayoutFairness(assets);
        Routes();
        YardsNeedTheRoofs(assets);
        Economy(assets);
        Boosters();
        Packets();
        return checks;
    }

    #region Helpers

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new Exception("Check failed: " + message);
        }

        checks++;
    }

    private static void Near(double actual, double expected, double epsilon, string message) =>
        Check(Math.Abs(actual - expected) <= epsilon, $"{message}: expected {expected}, got {actual}");

    private static TrackPath NewTrack(long seed = 12345) => new(seed, 512000.5, 512000.5, 115);

    #endregion

    #region Track

    private static void TrackDeterminism()
    {
        TrackPath a = NewTrack(), b = NewTrack(), other = NewTrack(54321);
        bool differs = false;
        for (double s = -60; s < 20000; s += 37.3)
        {
            TrackFrame fa = a.FrameAt(s), fb = b.FrameAt(s);
            Check(fa.X == fb.X && fa.Z == fb.Z && fa.Phi == fb.Phi, $"same seed, same frame at s={s}");
            differs |= Math.Abs(other.FrameAt(s).Z - fa.Z) > 1;
        }

        Check(differs, "another seed gives another track");

        // Querying far ahead first must not change what nearby queries return.
        TrackPath lazy = NewTrack();
        lazy.FrameAt(15000);
        for (double s = 0; s < 15000; s += 111.1)
        {
            Check(lazy.FrameAt(s).Z == a.FrameAt(s).Z, $"extension order does not matter at s={s}");
        }
    }

    private static void TrackHeadingLimits()
    {
        TrackPath track = NewTrack();
        double limit = MaxDiagonalDegrees * Math.PI / 180 + 1e-12;
        for (double s = DomainStart; s < 50000; s += 0.75)
        {
            Check(Math.Abs(track.HeadingAt(s)) <= limit, $"|heading| <= 10° at s={s}");
        }
    }

    private static void TrackStraightStart()
    {
        TrackPath track = NewTrack(7);
        for (double s = DomainStart; s <= StraightStart; s += 0.5)
        {
            TrackFrame frame = track.FrameAt(s);
            Near(frame.Phi, 0, 0, $"straight start at s={s}");
            Near(frame.Z, track.OriginZ, 1e-9, $"start runs along the axis at s={s}");
            Near(frame.X, track.OriginX + s, 1e-9, $"start x = origin + s at s={s}");
        }

        TrackFrame spawn = track.FrameAt(SpawnS);
        Near(spawn.Yaw, Math.PI / 2, 1e-6, "spawn faces east (+X), float yaw");
    }

    private static void TrackMonotonicX()
    {
        TrackPath track = NewTrack(99);
        double previous = double.MinValue;
        for (double s = DomainStart; s < 30000; s += 0.25)
        {
            double x = track.FrameAt(s).X;
            Check(x > previous, $"x grows with s at s={s}");
            previous = x;
        }
    }

    private static void TrackProjection()
    {
        TrackPath track = NewTrack(2024);
        var rng = new TrackRng(5);
        double worst = 0;
        for (int i = 0; i < 20000; i++)
        {
            double s = rng.Range(-40, 25000);
            double l = rng.Range(-40, 40);
            TrackFrame frame = track.FrameAt(s);
            double x = frame.PointX(l), z = frame.PointZ(l);

            (double ps, double pl) = track.Project(x, z);
            worst = Math.Max(worst, Math.Max(Math.Abs(ps - s), Math.Abs(pl - l)));
            Near(ps, s, 1e-6, $"projection s at s={s}, l={l}");
            Near(pl, l, 1e-6, $"projection l at s={s}, l={l}");

            (double hs, double hl) = track.Project(x, z, s + rng.Range(-30, 30));
            Near(hs, s, 1e-6, $"projection with a hint at s={s}, l={l}");
            Near(hl, l, 1e-6, $"projection l with a hint at s={s}, l={l}");
        }

        // Behind the track's domain the projection extrapolates straight west.
        (double bs, double bl) = track.Project(track.OriginX - 500, track.OriginZ + 3);
        Near(bs, -500, 1e-9, "projection behind the domain");
        Near(bl, 3, 1e-9, "lateral behind the domain");
        Check(worst < 1e-6, "worst projection error " + worst);
    }

    private static void TrackDrift()
    {
        for (long seed = 1; seed <= 40; seed++)
        {
            TrackPath track = NewTrack(seed * 7919);
            double worst = 0;
            for (double s = 0; s < 60000; s += 50)
            {
                worst = Math.Max(worst, Math.Abs(track.FrameAt(s).Z - track.OriginZ));
            }

            Check(worst < 400, $"seed {seed}: lateral drift stays bounded (max {worst:0})");
        }
    }

    private static void TrackSegmentRules()
    {
        TrackPath track = NewTrack(31337);
        TrackPath.Segment[] segments = track.SegmentsUpTo(100000);
        Check(segments.Length > 300, "plenty of segments in 100 km");
        int diagonals = 0;
        for (int i = 0; i < segments.Length; i++)
        {
            TrackPath.Segment segment = segments[i];
            double degrees = Math.Abs(segment.PhiTo) * 180 / Math.PI;
            Check(segment.PhiTo == 0 || (degrees >= MinDiagonalDegrees - 1e-9 && degrees <= MaxDiagonalDegrees + 1e-9),
                $"segment {i} heading {degrees:0.00}° is straight or 5–10°");
            if (i > 0)
            {
                Check(segment.Start == segments[i - 1].End, $"segment {i} starts where {i - 1} ends");
                Check(segment.PhiFrom == segments[i - 1].PhiTo, $"segment {i} turns from the previous heading");
                Check(segments[i - 1].PhiTo == 0 || segment.PhiTo == 0, $"a diagonal ({i - 1}) is followed by a straight");
                Check(segment.End - segment.Start >= SegmentMinLength - 1e-9, $"segment {i} long enough");
            }

            if (segment.PhiTo != 0)
            {
                diagonals++;
            }
        }

        double share = (double)diagonals / segments.Length;
        Check(share > 0.25 && share < 0.5, $"about a third of the segments are diagonal ({share:P0})");

        foreach (TrackPath.Segment segment in segments.Take(50))
        {
            if (segment.Turns)
            {
                Check(!track.IsStraightBetween(segment.Start + 1, segment.Start + 2), "inside a transition is not straight");
                Check(track.IsStraightBetween(segment.TransitionEnd + 0.01, Math.Min(segment.End - 0.01, segment.TransitionEnd + 40)),
                    "after a transition the heading is constant");
            }
        }
    }

    private static void TrackConcurrency()
    {
        TrackPath shared = NewTrack(42), reference = NewTrack(42);
        var failures = 0;
        Parallel.For(0, 8, worker =>
        {
            var rng = new TrackRng((ulong)worker + 1);
            for (int i = 0; i < 4000; i++)
            {
                double s = rng.Range(0, 40000);
                TrackFrame frame = shared.FrameAt(s);
                (double ps, _) = shared.Project(frame.X, frame.Z, s + 3);
                if (Math.Abs(ps - s) > 1e-6)
                {
                    Interlocked.Increment(ref failures);
                }
            }
        });
        Check(failures == 0, "concurrent queries agree with themselves");
        for (double s = 0; s < 40000; s += 333)
        {
            Check(shared.FrameAt(s).Z == reference.FrameAt(s).Z, $"concurrent extension builds the same track at s={s}");
        }
    }

    #endregion

    #region Profile

    private static void Profile()
    {
        const int deck = 115;
        Check(TrackProfile.ZoneAt(GateStart - 0.1, 0) == TrackProfile.Zone.Outside, "behind the gate is outside");
        Check(TrackProfile.ZoneAt(GateStart, 0) == TrackProfile.Zone.Gate, "the gate");
        Check(TrackProfile.ZoneAt(LobbyStart + 1, 0) == TrackProfile.Zone.Lobby, "the lobby");
        Check(TrackProfile.ZoneAt(StartLine, 0) == TrackProfile.Zone.Road, "the road from the start line");
        Check(TrackProfile.ZoneAt(100, CutOuter + 0.1) == TrackProfile.Zone.Outside, "beyond the cut");
        Check(TrackProfile.CutClearFrom(deck, RoadHalfWidth + 0.5) == deck + 1 + RetainingWallHeight, "the retaining wall is 3 high");
        int previous = 0;
        for (double d = RoadHalfWidth + 0.5; d <= CutOuter; d += 1)
        {
            int clearFrom = TrackProfile.CutClearFrom(deck, d);
            Check(clearFrom >= previous, $"the cut widens upwards at d={d}");
            Check(TrackProfile.EmbankmentTop(deck, d) <= deck, $"the embankment slopes down at d={d}");
            previous = clearFrom;
        }

        Check(TrackProfile.IsBridge(deck, deck - EmbankmentMaxDepth - 1, false), "deep drops get a viaduct");
        Check(!TrackProfile.IsBridge(deck, deck - EmbankmentMaxDepth, false), "shallow drops get an embankment");
        Check(TrackProfile.IsBridge(deck, deck - 1, true), "water always gets a viaduct");
        int sleepers = Enumerable.Range(0, 600).Count(s => TrackProfile.IsSleeper(s + 0.5));
        Check(sleepers == 100, "a sleeper every 6 blocks");
        int pillars = Enumerable.Range(0, 640).Count(s => TrackProfile.IsPillar(s + 0.5));
        Check(pillars == 80, "2-block pillars every 16 blocks");
    }

    #endregion
}
