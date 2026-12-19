using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using VintageSurfers.Entities;
using VintageSurfers.Layout;

internal static partial class Tests
{
    private static readonly double[] TestYaws = { 0, 0.17, -1.2, 2.6 };

    /// <summary>
    /// The obstacle models must sit on their colliders. Replays what the game does with an entity shape: the
    /// tesselator turns each element about its rotation origin, then the whole mesh by the shape's rotateX/Y/Z about the
    /// block centre; EntityShapeRenderer then centres the model, turns it by the yaw plus rotateY plus 90 degrees and
    /// moves it to the entity. The colliders turn by the yaw alone. At every yaw, diagonals included, the model seen
    /// from the collider frame must cover the colliders' footprint and stay inside the lane.
    /// </summary>
    private static void ObstacleModels(string assets)
    {
        foreach (ObstacleKind kind in Enum.GetValues<ObstacleKind>())
        {
            string code = kind.ToString().ToLowerInvariant();
            JObject entity = JObject.Parse(File.ReadAllText(Path.Combine(assets, "vintagesurfers/entities/obstacle", code + ".json")));
            JToken shapeRef = entity["client"]!["shape"]!;
            var turn = new Vec3f(shapeRef.Value<float?>("rotateX") ?? 0, shapeRef.Value<float?>("rotateY") ?? 0, shapeRef.Value<float?>("rotateZ") ?? 0);
            JObject shape = JObject.Parse(File.ReadAllText(Path.Combine(assets, "vintagesurfers/shapes/entity/obstacle", code + ".json")));
            JToken collider = entity["behaviorConfigs"]![EntityBehaviorTrackCollider.Code]!;
            // (Children() rather than the JArrays themselves: JArray.CopyTo throws on an empty array.)
            JToken[] parts = ((JArray?)collider["boxes"] ?? new JArray()).Children().Concat(((JArray?)collider["ramps"] ?? new JArray()).Children()).ToArray();
            var footprint = (MinX: parts.Min(p => (double)p["x1"]!), MaxX: parts.Max(p => (double)p["x2"]!),
                MinZ: parts.Min(p => (double)p["z1"]!), MaxZ: parts.Max(p => (double)p["z2"]!));
            float height = (float?)entity["hitboxSize"]?["y"] ?? 1;

            foreach (double yaw in TestYaws)
            {
                var corners = LocalCorners(shape, turn, yaw, height);
                string where = $"{kind} at yaw {yaw}";
                Check(Fits(corners, footprint), $"{where}: the model lies on its colliders (x {corners.Min(p => p.X):0.00}..{corners.Max(p => p.X):0.00}, " +
                    $"z {corners.Min(p => p.Z):0.00}..{corners.Max(p => p.Z):0.00}; colliders x {footprint.MinX}..{footprint.MaxX}, z {footprint.MinZ}..{footprint.MaxZ})");
                Check(corners.All(p => p.Y > -0.15), $"{where}: nothing sinks into the deck");
                double reach = corners.Max(p => Math.Sqrt(p.X * p.X + p.Y * p.Y + p.Z * p.Z));
                Check(reach <= (double)entity["attributes"]!["extent"]!, $"{where}: the culling sphere ({entity["attributes"]!["extent"]}) holds the model ({reach:0.00})");
                if (kind == ObstacleKind.Ramp)
                {
                    var top = corners.MaxBy(p => p.Y);
                    Near(top.Y, ObstacleCatalog.Height(kind), 0.05, $"{where}: the ramp deck rises to the roof height");
                    Check(top.Z > footprint.MaxZ - 0.3, $"{where}: the ramp rises toward its far end ({top.Name} tops out at z {top.Z:0.00})");
                }
            }

            // The check has teeth: the same model drawn a quarter turn off its colliders (the old bug) must fail it.
            // (Not by changing rotateY: the game applies that twice, so -90 there is a half turn.)
            if (kind == ObstacleKind.Wagon)
            {
                var off = LocalCorners(shape, turn, 0.17, height, Math.PI / 2);
                Check(!Fits(off, footprint), "a model a quarter turn off its colliders is caught");
            }
        }
    }

    private static bool Fits(List<(string Name, double X, double Y, double Z)> corners, (double MinX, double MaxX, double MinZ, double MaxZ) footprint) =>
        corners.All(p => p.X > footprint.MinX - 0.12 && p.X < footprint.MaxX + 0.12)
        && Math.Abs(corners.Min(p => p.Z) - footprint.MinZ) < 0.15
        && Math.Abs(corners.Max(p => p.Z) - footprint.MaxZ) < 0.15;

    /// <summary> The model's element corners, drawn at a point with a yaw, in the frame of the colliders placed there. </summary>
    private static List<(string Name, double X, double Y, double Z)> LocalCorners(JObject shape, Vec3f turn, double yaw, float height, double modelOffset = 0)
    {
        var at = new Vec3d(120.5, 113, 87.25);
        ColliderTransform transform = EntityBehaviorTrackCollider.TransformAt(at.X, at.Y, at.Z, yaw);
        var local = new List<(string, double, double, double)>();
        foreach ((string name, double x, double y, double z) in RenderedCorners(shape, turn, at, (float)(yaw + modelOffset), height))
        {
            transform.InverseTransformPoint(x, y, z, out double lx, out double ly, out double lz);
            local.Add((name, lx, ly, lz));
        }

        return local;
    }

    /// <summary> Element corners in world space, as the game draws an entity's shape at a point with a yaw (camera at the origin). </summary>
    private static IEnumerable<(string Name, double X, double Y, double Z)> RenderedCorners(JObject shape, Vec3f turn, Vec3d at, float yaw, float height)
    {
        // EntityShapeRenderer.loadModelMatrix for an entity that is not a player: size 1, no pitch, roll, step pitch or swivel.
        float[] model = Mat4f.Create();
        Mat4f.Translate(model, model, (float)at.X, (float)at.Y, (float)at.Z);
        Mat4f.Translate(model, model, 0, height / 2, 0);
        double[] rotation = Quaterniond.Create();
        Quaterniond.RotateX(rotation, rotation, turn.X * GameMath.DEG2RAD);
        Quaterniond.RotateY(rotation, rotation, yaw + (turn.Y + 90) * GameMath.DEG2RAD);
        Quaterniond.RotateZ(rotation, rotation, turn.Z * GameMath.DEG2RAD);
        Mat4f.MulQuat(model, rotation);
        Mat4f.Translate(model, model, 0, -height / 2, 0);
        Mat4f.Scale(model, model, new float[] { 1, 1, 1 });
        Mat4f.Translate(model, model, -0.5f, 0, -0.5f);

        foreach (JToken element in shape["elements"]!)
        {
            double[] from = element["from"]!.ToObject<double[]>()!;
            double[] to = element["to"]!.ToObject<double[]>()!;
            double[] origin = element["rotationOrigin"]?.ToObject<double[]>() ?? new double[3];
            // ShapeTesselator.TesselateShapeElements: about the rotation origin, X then Y then Z, then out to the element's corner.
            double[] matrix = Mat4d.Create();
            Mat4d.Translate(matrix, matrix, origin[0] / 16, origin[1] / 16, origin[2] / 16);
            foreach ((string axis, double x, double y, double z) in new[] { ("rotationX", 1.0, 0.0, 0.0), ("rotationY", 0.0, 1.0, 0.0), ("rotationZ", 0.0, 0.0, 1.0) })
            {
                double degrees = element[axis]?.Value<double>() ?? 0;
                if (degrees != 0)
                {
                    Mat4d.Rotate(matrix, matrix, degrees * Math.PI / 180, x, y, z);
                }
            }

            Mat4d.Translate(matrix, matrix, (from[0] - origin[0]) / 16, (from[1] - origin[1]) / 16, (from[2] - origin[2]) / 16);
            var mesh = new MeshData(8, 6);
            for (int corner = 0; corner < 8; corner++)
            {
                double[] p = Mat4d.MulWithVec4(matrix, new[]
                {
                    (corner & 1) * (to[0] - from[0]) / 16, (corner >> 1 & 1) * (to[1] - from[1]) / 16, (corner >> 2 & 1) * (to[2] - from[2]) / 16, 1
                });
                mesh.AddVertex((float)p[0], (float)p[1], (float)p[2], 0, 0);
            }

            // The tesselator's whole-mesh turn: the shape's rotateX/Y/Z about the block centre.
            if (turn.X != 0 || turn.Y != 0 || turn.Z != 0)
            {
                mesh.Rotate(new Vec3f(0.5f, 0.5f, 0.5f), turn.X * GameMath.DEG2RAD, turn.Y * GameMath.DEG2RAD, turn.Z * GameMath.DEG2RAD);
            }

            string name = (string)element["name"]!;
            for (int i = 0; i < mesh.VerticesCount; i++)
            {
                float[] world = Mat4f.MulWithVec4(model, new[] { mesh.xyz[i * 3], mesh.xyz[i * 3 + 1], mesh.xyz[i * 3 + 2], 1f });
                yield return (name, world[0], world[1], world[2]);
            }
        }
    }
}
