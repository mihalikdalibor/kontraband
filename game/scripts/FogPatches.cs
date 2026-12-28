using System;
using Godot;
using Kontraband.Physics;

namespace Kontraband.Game;

// Hmla v pásoch: objemová hmla v kváderi okolo auta, ktorej hustotu dá 3D šum (fog_patches.gdshader). Kváder sa drží auta,
// ale šum je vo svete a posúva ho vietor, takže pásy stoja na mieste a poryvy ich odnášajú. Zem do 8 m od kamery zostáva
// čistá. Zapína ju úroveň kvality (fogPatches) a iba spolu s objemovou hmlou (fogVolume). Hustotu pásov posiela shaderu
// z look.json (fog.patches) a mení sa za jazdy. V --headless sa nevytvára.
public partial class FogPatches : FogVolume
{
    // Kľúč z look.json, ktorý číta táto trieda; skúška vzhľadu overuje, že je v súbore.
    public static readonly string[] ReadKeys = ["fog.patches"];
    private const string ShaderPath = "res://shaders/fog_patches.gdshader";
    // Rozmery kvádra (m) a stred nad autom (m): kváder siaha asi 3 m pod zem a 11 m nad ňu, takže nad 9 m je hustota už nulová.
    private static readonly Vector3 BoxSize = new(120, 14, 120);
    private static readonly Vector3 CentreAboveCar = new(0, 4, 0);
    // Mriežka šumu (texely) a frekvencia šumu; šum je bezšvový, takže sa okraj kvádra nezvýrazní.
    private static readonly Vector3I NoiseSize = new(64, 32, 64);
    private const float NoiseFrequency = 0.08f;

    private readonly Func<Vector3> _focus;
    private readonly ParamSet _look;
    private readonly ShaderMaterial _material;

    // focus: poloha auta vo svete; berie sa pri každom snímku, keď je hmla v pásoch zapnutá. look: hodnoty z look.json.
    public FogPatches(Func<Vector3> focus, ParamSet look)
    {
        ArgumentNullException.ThrowIfNull(focus);
        ArgumentNullException.ThrowIfNull(look);
        _focus = focus;
        _look = look;
        Shape = RenderingServer.FogVolumeShape.Box;
        Size = BoxSize;
        _material = new ShaderMaterial { Shader = LoadShader(ShaderPath) };
        _material.SetShaderParameter("patch_noise", new NoiseTexture3D
        {
            Width = NoiseSize.X,
            Height = NoiseSize.Y,
            Depth = NoiseSize.Z,
            Seamless = true,
            Noise = new FastNoiseLite { Frequency = NoiseFrequency },
        });
        Material = _material;
        Visible = false;
    }

    // Kvalita (F3): hmla v pásoch je iba na úrovniach s fogPatches a s objemovou hmlou (fogVolume nad 0).
    public void ApplyQuality(GraphicsLevel level)
    {
        ArgumentNullException.ThrowIfNull(level);
        Visible = level.FogPatches && level.FogVolume > 0;
    }

    public override void _Process(double delta)
    {
        // Hustota ide do shadera aj vtedy, keď je hmla v pásoch skrytá, aby ladenie ukázalo hodnotu hneď po zmene.
        _material.SetShaderParameter("patch_density", (float)_look["fog.patches"]);
        if (!Visible)
        {
            return;
        }

        var car = _focus();
        GlobalPosition = car + CentreAboveCar;
        // Výška zeme pod autom (bez deformácie blata, tá je pod pásmom hmly) a kamera, od ktorej sa hustota odstupňuje.
        _material.SetShaderParameter("ground", (float)TestTrack.HeightAt(car.X, car.Z));
        if (GetViewport().GetCamera3D() is { } camera)
        {
            _material.SetShaderParameter("viewer", camera.GlobalPosition);
        }
    }

    private static Shader LoadShader(string path) =>
        GD.Load<Shader>(path) ?? throw new InvalidOperationException($"Shader {path} sa nedá načítať.");
}
