using System;

namespace VintageSurfers.Track;

/// <summary>
/// A point on the centre line with its local axes. <see cref="Phi"/> is the heading measured from world +X towards +Z.
/// </summary>
public readonly struct TrackFrame
{
    public readonly double S;
    public readonly double X;
    public readonly double Z;
    public readonly double Phi;

    public TrackFrame(double s, double x, double z, double phi)
    {
        S = s;
        X = x;
        Z = z;
        Phi = phi;
    }

    /// <summary> Forward, horizontal unit vector. </summary>
    public double Fx => Math.Cos(Phi);
    public double Fz => Math.Sin(Phi);

    /// <summary> Right of the runner, horizontal unit vector. </summary>
    public double Rx => -Math.Sin(Phi);
    public double Rz => Math.Cos(Phi);

    /// <summary>
    /// The game's yaw for facing forward. The game's forward for a yaw is (sin yaw, cos yaw), and a collider rotated by
    /// this yaw about +Y maps its local +Z onto the track forward.
    /// </summary>
    public float Yaw => (float)(Math.PI / 2 - Phi);

    public double PointX(double lateral) => X + Rx * lateral;
    public double PointZ(double lateral) => Z + Rz * lateral;
}
