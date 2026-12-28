using System;
using System.Collections.Generic;
using Godot;

namespace Kontraband.Game;

// Rozmazané koleso: pri rýchlom točení splynie ráfik do jedného kruhu. Profil (farba, kovovosť, drsnosť) pre 32 polomerov sa
// raz spočíta z plôch rim a rim_dark siete kolesa: premietnu sa pozdĺž osi kolesa do mriežky (bližšia je vonkajšia strana)
// a pre každý polomer sa spriemeruje obvod. Disk stojí pred vonkajšou stranou, nezatáča sa s kolesom a krytie rastie
// s rýchlosťou otáčania. Stavia ho CarModel, iba s modelom auta.
public partial class WheelBlur : MeshInstance3D
{
    private const string ShaderPath = "res://shaders/wheel_blur.gdshader";
    // Polomer ráfika (m, mierka modelu): najväčší bod plôch rim a rim_dark je asi 0.2108 m, disk je o kúsok väčší, aby nenechal pásik.
    public const float RimRadius = 0.211f;
    // Profil má 32 polomerov (od osi po ráfik), premieta sa do mriežky 256 × 256 texelov.
    private const int ProfileSize = 32;
    private const int GridSize = 256;
    // Diel disku, odsadenie pred vonkajšou stranou (m, mierka modelu).
    private const int DiskSegments = 48;
    private const float DiskOffset = 0.001f;
    // Krytie od 20 rad/s (disk je ešte skrytý) po 45 rad/s (plne rozmazaný); rýchlosť otáčania je v WheelTelemetry.SpinRate.
    private const double FadeFrom = 20;
    private const double FadeTo = 45;
    // Prázdne miesto v ráfiku (medzi lúčmi): takmer čierne a matné.
    private static readonly Vector3 HoleColour = new(0.01f, 0.01f, 0.01f);
    private const float HoleMetallic = 0;
    private const float HoleRoughness = 0.9f;
    private const string ShareParam = "share";
    private const string ZoneParam = "zone";
    private const string ColourParam = "colour_profile";
    private const string MetalRoughParam = "metal_rough_profile";
    private const string RimSurface = "rim";
    private const string RimDarkSurface = "rim_dark";

    private readonly ShaderMaterial _material;

    // Profil ráfika: farba (RGB), kovovosť (R) a drsnosť (G) v 32 polomeroch, a najväčšia vzdialenosť (m) vonkajšej strany
    // kolesa od stredu (mierka modelu), za ktorou sa disk postaví o DiskOffset ďalej.
    public readonly record struct RimProfile(ImageTexture Colour, ImageTexture MetalRough, float Reach);

    // Disk pre koleso s profilom; outward je −1 pre ľavé koleso (vonkajšia strana je −X) a +1 pre pravé.
    public WheelBlur(RimProfile profile, float outward)
    {
        _material = new ShaderMaterial { Shader = LoadShader(ShaderPath) };
        _material.SetShaderParameter(ColourParam, profile.Colour);
        _material.SetShaderParameter(MetalRoughParam, profile.MetalRough);
        _material.SetShaderParameter(ShareParam, 0f);
        Mesh = BuildDisk(profile.Reach + DiskOffset, outward);
        MaterialOverride = _material;
        CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        Visible = false;
    }

    // Disk na polohe kolesa: steer je natočenie volantom bez otáčania kolesa (s mierkou kolesa); spinRate je rýchlosť otáčania (rad/s).
    public void Pose(Basis steer, Vector3 position, double spinRate)
    {
        Transform = new Transform3D(steer, position);
        double speed = Math.Abs(spinRate);
        Visible = speed >= FadeFrom;
        double t = Math.Clamp((speed - FadeFrom) / (FadeTo - FadeFrom), 0, 1);
        _material.SetShaderParameter(ShareParam, (float)(t * t * (3 - 2 * t)));
    }

    // Špina zóny kolesa (0 až 1): mieša farbu, kovovosť a drsnosť k blatu, ako špina kolesa na modeli.
    public void SetZone(float zone) => _material.SetShaderParameter(ZoneParam, zone);

    // Profil z plôch rim a rim_dark siete kolesa. Vonkajšia strana je bližšie, takže pre každý texel mriežky platí najbližšia plocha.
    // Texely bez plochy sú prázdne miesto (HoleColour). Každý polomer sa spriemeruje cez všetky texely v jeho páse.
    public static RimProfile BuildProfile(MeshInstance3D wheel, float outward)
    {
        var mesh = wheel.Mesh;
        float cell = 2 * RimRadius / GridSize;
        var owner = new int[GridSize * GridSize];
        var depth = new float[GridSize * GridSize];
        Array.Fill(owner, -1);
        Array.Fill(depth, float.NegativeInfinity);
        var looks = new List<CarModel.SurfaceLook>();
        float reach = 0;
        for (int surface = 0; surface < mesh.GetSurfaceCount(); surface++)
        {
            var arrays = mesh.SurfaceGetArrays(surface);
            var vertices = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            foreach (var vertex in vertices)
            {
                reach = Math.Max(reach, outward * vertex.X);
            }

            string name = mesh.SurfaceGetMaterial(surface)?.ResourceName ?? "";
            if (name != RimSurface && name != RimDarkSurface)
            {
                continue;
            }

            var indices = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
            int look = looks.Count;
            looks.Add(CarModel.Looks[name]);
            for (int t = 0; t + 2 < indices.Length; t += 3)
            {
                Rasterise(vertices[indices[t]], vertices[indices[t + 1]], vertices[indices[t + 2]], cell, outward, look, owner, depth);
            }
        }

        // Pre každý polomer (bin) súčet farby, kovovosti a drsnosti z texelov, ktorých polomer je najbližšie k jeho polomeru.
        var sum = new double[ProfileSize, 5];
        var count = new int[ProfileSize];
        for (int j = 0; j < GridSize; j++)
        {
            for (int i = 0; i < GridSize; i++)
            {
                float y = (i + 0.5f) * cell - RimRadius;
                float z = (j + 0.5f) * cell - RimRadius;
                float radius = MathF.Sqrt(y * y + z * z);
                if (radius > RimRadius)
                {
                    continue;
                }

                int bin = (int)MathF.Round(radius / RimRadius * (ProfileSize - 1));
                int index = j * GridSize + i;
                var colour = HoleColour;
                float metallic = HoleMetallic;
                float roughness = HoleRoughness;
                if (owner[index] >= 0)
                {
                    var look = looks[owner[index]];
                    colour = look.Colour;
                    metallic = look.Metallic;
                    roughness = look.Roughness;
                }

                sum[bin, 0] += colour.X;
                sum[bin, 1] += colour.Y;
                sum[bin, 2] += colour.Z;
                sum[bin, 3] += metallic;
                sum[bin, 4] += roughness;
                count[bin]++;
            }
        }

        var colourImage = Image.CreateEmpty(ProfileSize, 1, false, Image.Format.Rgbf);
        var metalRoughImage = Image.CreateEmpty(ProfileSize, 1, false, Image.Format.Rgbf);
        for (int k = 0; k < ProfileSize; k++)
        {
            var colour = count[k] > 0
                ? new Color((float)(sum[k, 0] / count[k]), (float)(sum[k, 1] / count[k]), (float)(sum[k, 2] / count[k]))
                : new Color(HoleColour.X, HoleColour.Y, HoleColour.Z);
            float metallic = count[k] > 0 ? (float)(sum[k, 3] / count[k]) : HoleMetallic;
            float roughness = count[k] > 0 ? (float)(sum[k, 4] / count[k]) : HoleRoughness;
            colourImage.SetPixel(k, 0, colour);
            metalRoughImage.SetPixel(k, 0, new Color(metallic, roughness, 0));
        }

        return new RimProfile(ImageTexture.CreateFromImage(colourImage), ImageTexture.CreateFromImage(metalRoughImage), reach);
    }

    // Premietne trojuholník do mriežky (osi y a z, v texeloch); pre každý texel v ňom zapíše plochu, ak je bližšie k vonkajšku.
    private static void Rasterise(Vector3 a, Vector3 b, Vector3 c, float cell, float outward, int look, int[] owner, float[] depth)
    {
        float ax = (a.Y + RimRadius) / cell;
        float ay = (a.Z + RimRadius) / cell;
        float bx = (b.Y + RimRadius) / cell;
        float by = (b.Z + RimRadius) / cell;
        float cx = (c.Y + RimRadius) / cell;
        float cy = (c.Z + RimRadius) / cell;
        float denominator = (by - cy) * (ax - cx) + (cx - bx) * (ay - cy);
        if (MathF.Abs(denominator) < 1e-9f)
        {
            return;
        }

        int minI = Math.Clamp((int)MathF.Floor(MathF.Min(ax, MathF.Min(bx, cx))), 0, GridSize - 1);
        int maxI = Math.Clamp((int)MathF.Floor(MathF.Max(ax, MathF.Max(bx, cx))), 0, GridSize - 1);
        int minJ = Math.Clamp((int)MathF.Floor(MathF.Min(ay, MathF.Min(by, cy))), 0, GridSize - 1);
        int maxJ = Math.Clamp((int)MathF.Floor(MathF.Max(ay, MathF.Max(by, cy))), 0, GridSize - 1);
        for (int j = minJ; j <= maxJ; j++)
        {
            for (int i = minI; i <= maxI; i++)
            {
                float px = i + 0.5f;
                float py = j + 0.5f;
                float wa = ((by - cy) * (px - cx) + (cx - bx) * (py - cy)) / denominator;
                float wb = ((cy - ay) * (px - cx) + (ax - cx) * (py - cy)) / denominator;
                float wc = 1 - wa - wb;
                const float edge = -1e-4f;
                if (wa < edge || wb < edge || wc < edge)
                {
                    continue;
                }

                float key = outward * (wa * a.X + wb * b.X + wc * c.X);
                int index = j * GridSize + i;
                if (key > depth[index])
                {
                    depth[index] = key;
                    owner[index] = look;
                }
            }
        }
    }

    // Disk v rovine kolmej na os kolesa, na strane outward, vo vzdialenosti reach od stredu (mierka modelu). Plocha je vejár od stredu.
    private static ArrayMesh BuildDisk(float reach, float outward)
    {
        var tool = new SurfaceTool();
        tool.Begin(Mesh.PrimitiveType.Triangles);
        var normal = new Vector3(outward, 0, 0);
        var centre = new Vector3(outward * reach, 0, 0);
        for (int k = 0; k < DiskSegments; k++)
        {
            double a0 = 2 * Math.PI * k / DiskSegments;
            double a1 = 2 * Math.PI * (k + 1) / DiskSegments;
            var p0 = new Vector3(outward * reach, RimRadius * (float)Math.Sin(a0), RimRadius * (float)Math.Cos(a0));
            var p1 = new Vector3(outward * reach, RimRadius * (float)Math.Sin(a1), RimRadius * (float)Math.Cos(a1));
            foreach (var point in new[] { centre, p0, p1 })
            {
                tool.SetNormal(normal);
                tool.AddVertex(point);
            }
        }

        return tool.Commit();
    }

    private static Shader LoadShader(string path) =>
        GD.Load<Shader>(path) ?? throw new InvalidOperationException($"Shader {path} sa nedá načítať.");
}
