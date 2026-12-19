using System;
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using VintageSurfers.Layout;

namespace VintageSurfers.Pickups;

/// <summary>
/// Draws the pickups with the vanilla item models (the rusty gear, the temporal gear, the glider, ...), lit by the world,
/// spinning and bobbing. The ×2 booster is a pair of gilded gears. Item models come in all sizes (and their ground
/// transforms are tuned for items lying in the world), so each model is measured once and drawn at a set size in
/// blocks, centred, and stood up if it lies flat.
/// </summary>
public sealed class PickupRenderer : IRenderer
{
    private const float Spin = 2.2f;

    private readonly ICoreClientAPI capi;
    private readonly PickupField field;
    private readonly Dictionary<string, PickupModel?> models = new();
    private readonly float[] model = Mat4f.Create();
    private float time;

    /// <summary> An item's mesh with its centre and largest extent (blocks); Flat when it lies in the XZ plane. </summary>
    private sealed record PickupModel(MultiTextureMeshRef Mesh, Vec3f Centre, float Size, bool Flat);

    public PickupRenderer(ICoreClientAPI capi, PickupField field)
    {
        this.capi = capi;
        this.field = field;
    }

    public double RenderOrder => 0.5;

    public int RenderRange => 128;

    public void OnRenderFrame(float deltaTime, EnumRenderStage stage)
    {
        if (field.Visible.Count == 0)
        {
            return;
        }

        time += deltaTime;
        IRenderAPI render = capi.Render;
        Vec3d camera = capi.World.Player.Entity.CameraPos;
        IStandardShaderProgram shader = render.StandardShader;
        shader.Use();
        shader.RgbaAmbientIn = render.AmbientColor;
        shader.RgbaFogIn = render.FogColor;
        shader.FogMinIn = render.FogMin;
        shader.FogDensityIn = render.FogDensity;
        shader.ExtraGodray = 0;
        shader.DontWarpVertices = 0;
        shader.AddRenderFlags = 0;
        shader.ProjectionMatrix = render.CurrentProjectionMatrix;
        shader.ViewMatrix = render.CameraMatrixOriginf;

        foreach (PickupField.Pickup pickup in field.Visible)
        {
            LayoutItem item = pickup.Item;
            Vec3d at = pickup.Position;
            if (at.SquareDistanceTo(camera) > RenderRange * RenderRange)
            {
                continue;
            }

            (string code, float size, Vec4f tint, int glow) = Look(item);
            float angle = time * Spin + item.Id * 0.7f;
            float bob = (float)Math.Sin(time * 3 + item.Id) * 0.08f;
            Vec4f light = capi.World.BlockAccessor.GetLightRGBs((int)Math.Floor(at.X), (int)Math.Floor(at.Y), (int)Math.Floor(at.Z));
            shader.RgbaLightIn = light;
            shader.RgbaTint = tint;
            shader.ExtraGlow = glow;
            shader.RgbaGlowIn = new Vec4f(1, 0.8f, 0.4f, glow / 255f);

            if (item.Type == LayoutItemType.Booster && item.Booster == BoosterKind.Multiplier)
            {
                // Two gilded gears circling each other.
                Draw(code, at, 0.22f, bob, angle, size, shader);
                Draw(code, at, -0.22f, bob, angle, size, shader);
            }
            else
            {
                Draw(code, at, 0, bob, angle, size, shader);
            }
        }

        shader.Stop();
    }

    private void Draw(string code, Vec3d at, float sideways, float bob, float angle, float size, IStandardShaderProgram shader)
    {
        PickupModel? item = Model(code);
        if (item == null)
        {
            return;
        }

        Vec3d camera = capi.World.Player.Entity.CameraPos;
        float scale = size / item.Size;
        Mat4f.Identity(model);
        Mat4f.Translate(model, model, (float)(at.X - camera.X), (float)(at.Y - camera.Y + bob), (float)(at.Z - camera.Z));
        Mat4f.RotateY(model, model, angle);
        Mat4f.Translate(model, model, sideways, 0, 0);
        Mat4f.Scale(model, model, scale, scale, scale);
        if (item.Flat)
        {
            // Stand it up like a coin, so it shows its face while it spins.
            Mat4f.RotateX(model, model, (float)Math.PI / 2);
        }

        Mat4f.Translate(model, model, -item.Centre.X, -item.Centre.Y, -item.Centre.Z);
        shader.NormalShaded = 1;
        shader.ModelMatrix = model;
        capi.Render.RenderMultiTextureMesh(item.Mesh, "tex");
    }

    /// <summary> Sizes are the model's largest extent in blocks; the Seraph is about 1.85 tall. </summary>
    private static (string Code, float Scale, Vec4f Tint, int Glow) Look(LayoutItem item) => item.Type switch
    {
        LayoutItemType.Gear => ("game:gear-rusty", 0.5f, ColorUtil.WhiteArgbVec, 0),
        LayoutItemType.TemporalGear => ("game:gear-temporal", 0.62f, ColorUtil.WhiteArgbVec, 90),
        _ => item.Booster switch
        {
            BoosterKind.Glider => ("game:glider", 1.0f, ColorUtil.WhiteArgbVec, 30),
            BoosterKind.Magnet => ("game:clothes-neck-gear-amulet-rusty", 0.55f, new Vec4f(1f, 0.55f, 0.5f, 1), 40),
            BoosterKind.Boots => ("game:clothes-foot-acrobat", 0.55f, new Vec4f(0.6f, 1f, 0.6f, 1), 40),
            BoosterKind.Multiplier => ("game:gear-rusty", 0.42f, new Vec4f(1.2f, 1.0f, 0.35f, 1), 70),
            _ => ("game:gear-temporal", 0.55f, new Vec4f(0.9f, 0.7f, 1.2f, 1), 50)
        }
    };

    /// <summary> Tesselates an item once and measures it. Null (and not retried) when the item is missing or has no mesh. </summary>
    private PickupModel? Model(string code)
    {
        if (models.TryGetValue(code, out PickupModel? known))
        {
            return known;
        }

        PickupModel? made = null;
        if (capi.World.GetItem(new AssetLocation(code)) is { } item)
        {
            capi.Tesselator.TesselateItem(item, out MeshData mesh);
            if (mesh is { VerticesCount: > 0 })
            {
                var min = new Vec3f(float.MaxValue, float.MaxValue, float.MaxValue);
                var max = new Vec3f(float.MinValue, float.MinValue, float.MinValue);
                for (int i = 0; i < mesh.VerticesCount; i++)
                {
                    float x = mesh.xyz[i * 3], y = mesh.xyz[i * 3 + 1], z = mesh.xyz[i * 3 + 2];
                    min.Set(Math.Min(min.X, x), Math.Min(min.Y, y), Math.Min(min.Z, z));
                    max.Set(Math.Max(max.X, x), Math.Max(max.Y, y), Math.Max(max.Z, z));
                }

                Vec3f extent = max - min;
                float size = Math.Max(extent.X, Math.Max(extent.Y, extent.Z));
                bool flat = extent.Y < 0.5f * Math.Min(extent.X, extent.Z);
                made = new PickupModel(capi.Render.UploadMultiTextureMesh(mesh), (min + max) * 0.5f, Math.Max(size, 1e-3f), flat);
            }
        }

        if (made == null)
        {
            capi.Logger.Warning("[vintagesurfers] pickup model {0} is missing or empty; that pickup is not drawn", code);
        }

        models[code] = made;
        return made;
    }

    public void Dispose()
    {
        foreach (PickupModel? item in models.Values)
        {
            item?.Mesh.Dispose();
        }

        models.Clear();
    }
}
