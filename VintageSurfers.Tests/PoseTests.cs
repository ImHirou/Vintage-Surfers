using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using VintageSurfers.Entities;
using VintageSurfers.Run;

internal static partial class Tests
{
    private static readonly string[] SeraphBody =
    {
        "LowerTorso", "UpperTorso", "Neck", "Head", "UpperArmR", "LowerArmR", "UpperArmL", "LowerArmL", "UpperFootL", "LowerFootL", "UpperFootR", "LowerFootR"
    };

    /// <summary>
    /// The slide pose (patched into the vanilla Seraph shape) must take the head under an arch beam with room for hair,
    /// keep the body above the deck, and keep the head within the overhead check that holds a slide under a beam. The
    /// shape is posed with the patch's keyframe through the engine's own element transforms. The Seraph faces -X.
    /// </summary>
    private static void SlidePose(string assets)
    {
        string game = Environment.GetEnvironmentVariable("VINTAGE_STORY")!;
        Shape seraph = JsonConvert.DeserializeObject<Shape>(File.ReadAllText(Path.Combine(game, "assets/game/shapes/entity/humanoid/seraph-faceless.json")))!;
        JArray patch = JArray.Parse(File.ReadAllText(Path.Combine(assets, "vintagesurfers/patches/seraph-slide.json")));
        JToken animation = patch.Single(p => (string)p["path"]! == "/animations/-" && ((string)p["file"]!).EndsWith("seraph-faceless.json"))["value"]!;
        Check((string)animation["code"]! == RunnerTuning.SlideAnimationCode, "the patch adds the animation the runner plays");
        var keyframe = (JObject)animation["keyframes"]![0]!["elements"]!;
        Check(keyframe.Properties().All(p => SeraphBody.Contains(p.Name)), "the slide keyframe only names Seraph body elements");

        var standing = Posed(seraph.Elements, Mat4f.Create(), new JObject(), new Dictionary<string, List<Vec3d>>());
        Near(standing["Head"].Max(c => c.Y), 1.89, 0.02, "the unposed Seraph stands 1.89 tall (the posing works)");
        var sliding = Posed(seraph.Elements, Mat4f.Create(), keyframe, new Dictionary<string, List<Vec3d>>());

        JObject arch = JObject.Parse(File.ReadAllText(Path.Combine(assets, "vintagesurfers/entities/obstacle/arch.json")));
        double beam = arch["behaviorConfigs"]![EntityBehaviorTrackCollider.Code]!["boxes"]!.Where(b => (double)b["y1"]! > 0).Min(b => (double)b["y1"]!);
        double head = sliding["Head"].Max(c => c.Y);
        Check(head < beam - 0.15, $"the sliding head ({head:0.00}) passes under the arch beam ({beam}) with room for hair");
        double lowest = SeraphBody.Min(name => sliding[name].Min(c => c.Y));
        Check(lowest > -0.04, $"nothing of the sliding Seraph sinks into the deck ({lowest:0.00})");
        double headBack = sliding["Head"].Max(c => c.X) - 0.5;
        Check(headBack < 0.3 + RunnerTuning.SlideHeadLag, $"the head ({headBack:0.00} behind the feet) stays inside the overhead check");
        double reach = SeraphBody.Max(name => sliding[name].Max(c => Math.Abs(c.Z - 0.5)));
        Check(reach < 1.3, $"the arms stay inside the lane ({reach:0.00} to the side)");
    }

    /// <summary> Element corners (blocks, shape frame) with a keyframe applied, as the animator chains element transforms. </summary>
    private static Dictionary<string, List<Vec3d>> Posed(ShapeElement[] elements, float[] parent, JObject keyframe, Dictionary<string, List<Vec3d>> corners)
    {
        foreach (ShapeElement element in elements)
        {
            var pose = new ElementPose();
            if (keyframe[element.Name] is JObject frame)
            {
                pose.degX = frame.Value<float?>("rotationX") ?? 0;
                pose.degY = frame.Value<float?>("rotationY") ?? 0;
                pose.degZ = frame.Value<float?>("rotationZ") ?? 0;
                pose.translateX = (frame.Value<float?>("offsetX") ?? 0) / 16;
                pose.translateY = (frame.Value<float?>("offsetY") ?? 0) / 16;
                pose.translateZ = (frame.Value<float?>("offsetZ") ?? 0) / 16;
            }

            float[] world = Mat4f.Mul(Mat4f.Create(), parent, element.GetLocalTransformMatrix(0, null, pose));
            var list = new List<Vec3d>();
            for (int corner = 0; corner < 8; corner++)
            {
                float[] p = Mat4f.MulWithVec4(world, new[]
                {
                    (corner & 1) * (float)(element.To[0] - element.From[0]) / 16, (corner >> 1 & 1) * (float)(element.To[1] - element.From[1]) / 16,
                    (corner >> 2 & 1) * (float)(element.To[2] - element.From[2]) / 16, 1f
                });
                list.Add(new Vec3d(p[0], p[1], p[2]));
            }

            corners[element.Name] = list;
            if (element.Children != null)
            {
                Posed(element.Children, world, keyframe, corners);
            }
        }

        return corners;
    }
}
