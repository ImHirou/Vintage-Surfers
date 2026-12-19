using ProtoBuf;

namespace VintageSurfers.Network;

/// <summary> Client → server: the runner left the lobby. </summary>
[ProtoContract]
public sealed class RunStartRequest
{
}

/// <summary> Server → client: a run began. The seed drives the obstacle, gear and booster layout on both sides. </summary>
[ProtoContract]
public sealed class RunStarted
{
    [ProtoMember(1)] public int RunId;
    [ProtoMember(2)] public long Seed;
    [ProtoMember(3)] public double StartS;
    /// <summary> Temporal gears a revive costs right now (doubles with every revive in the run). </summary>
    [ProtoMember(4)] public int ReviveCost;
    /// <summary> Whether the run continues after a revive rather than starting fresh. </summary>
    [ProtoMember(5)] public bool Revived;
}

public enum RunEventKind
{
    /// <summary> Periodic progress: S and the gears collected so far. </summary>
    Progress = 0,
    /// <summary> Hit an obstacle head on. The run waits for a revive decision. </summary>
    Crash = 1,
    /// <summary> Clipped an obstacle sideways; Value = 1 when the chaser caught up (second stumble). </summary>
    Stumble = 2,
    /// <summary> Picked up a booster; Value = booster type, S = where. </summary>
    Booster = 3,
    /// <summary> Started gliding; S = where the landing zone begins. </summary>
    FlightStart = 4,
    /// <summary> Spends temporal gears to continue after a crash. </summary>
    ReviveAccept = 5,
    /// <summary> Declined (or let the revive time out): the run ends. </summary>
    Finish = 6,
    /// <summary> Picked up a temporal gear; it goes straight to the bank (revives use the bank). </summary>
    Temporal = 7,
    /// <summary> The glider landed; the server takes it back. </summary>
    FlightEnd = 8
}

/// <summary> Client → server: something happened during the run. </summary>
[ProtoContract]
public sealed class RunEvent
{
    [ProtoMember(1)] public int RunId;
    [ProtoMember(2)] public RunEventKind Kind;
    [ProtoMember(3)] public double S;
    [ProtoMember(4)] public int Gears;
    [ProtoMember(5)] public int Value;
    [ProtoMember(6)] public long Score;
    /// <summary> A point ahead the event is about (FlightStart: the landing point); S stays the runner's position. </summary>
    [ProtoMember(7)] public double Target;
}

/// <summary> Server → client: the run is over and its rewards are banked. </summary>
[ProtoContract]
public sealed class RunEnded
{
    [ProtoMember(1)] public int RunId;
    [ProtoMember(2)] public long Score;
    [ProtoMember(3)] public int Gears;
    [ProtoMember(4)] public double Distance;
    [ProtoMember(5)] public long BestScore;
    [ProtoMember(6)] public bool NewRecord;
    [ProtoMember(7)] public int TemporalGears;
}

/// <summary> Server → client: how far the track is generated ahead of the lobby. </summary>
[ProtoContract]
public sealed class TrackStatus
{
    [ProtoMember(1)] public double ReadyUpTo;
    [ProtoMember(2)] public double Target;
}

/// <summary> Client → server: buy a shop item (it is equipped right away when it can be worn). </summary>
[ProtoContract]
public sealed class ShopBuy
{
    [ProtoMember(1)] public string ItemId = "";
}

/// <summary> Client → server: wear an owned item, or take a worn piece of clothing off. </summary>
[ProtoContract]
public sealed class ShopEquip
{
    [ProtoMember(1)] public string ItemId = "";
    [ProtoMember(2)] public bool Remove;
}

/// <summary> Server → client: what became of a shop request. </summary>
[ProtoContract]
public sealed class ShopResult
{
    [ProtoMember(1)] public bool Ok;
    [ProtoMember(2)] public string Message = "";
}
