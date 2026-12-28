using System;
using Godot;
using Kontraband.Physics;

namespace Kontraband.Game;

// Svetlo, obloha, hmla a úprava obrazu podľa referencie styl 3. Hodnoty sú v look.json; Apply ich prenesie do scény,
// takže sa dajú meniť za jazdy. Vytvára sa iba s grafikou, v --headless sa nepoužíva.
public partial class SceneLook : Node3D
{
    private const string SkyPath = "res://assets/sky/overcast_2k.hdr";
    // Pevné hodnoty mimo look.json: dosah tieňov slnka (m) a ich sýtosť, posun tieňov proti jemnému vzoru zo samotieňovania
    // (ShadowBias, ShadowNormalBias), natočenie slnka okolo zvislej osi (°),
    // rozptyl slnka v hmle, výška, pod ktorou hmla pri zemi zhusťuje (m), a dosah tmavých kútov SSAO (m).
    private const float SunShadowDistance = 70;
    private const float SunShadowOpacity = 0.6f;
    private const float SunShadowBias = 0.2f;
    private const float SunShadowNormalBias = 2;
    private const float SunYaw = -30;
    private const float SunScatter = 0.05f;
    private const float FogBaseHeight = 2;
    private const float SsaoReach = 1;
    private static readonly Color FogColour = new(0.66f, 0.69f, 0.71f);
    // Okolité svetlo je z polovice z farby (jas ide cez ambient.energy) a z polovice z oblohy, takže má jej prechod hore a dole.
    private const float AmbientSkyShare = 0.5f;
    private static readonly Color AmbientColour = new(0.72f, 0.75f, 0.76f);

    private readonly ParamSet _look;
    private readonly Sky _sky;
    private readonly DirectionalLight3D _sun;
    private readonly Godot.Environment _environment;

    // Podklad oblohy sa načíta tu, nie v _Ready, aby chyba prišla do Main a Main ju ohlási po slovensky.
    public SceneLook(ParamSet look)
    {
        ArgumentNullException.ThrowIfNull(look);
        _look = look;
        _sky = new Sky { SkyMaterial = new PanoramaSkyMaterial { Panorama = LoadPanorama(), Filter = true } };
        _sun = new DirectionalLight3D
        {
            ShadowEnabled = true,
            DirectionalShadowMode = DirectionalLight3D.ShadowMode.Parallel2Splits,
            DirectionalShadowMaxDistance = SunShadowDistance,
            ShadowOpacity = SunShadowOpacity,
            ShadowBias = SunShadowBias,
            ShadowNormalBias = SunShadowNormalBias,
        };
        _environment = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Sky,
            Sky = _sky,
            AmbientLightSource = Godot.Environment.AmbientSource.Sky,
            AmbientLightSkyContribution = AmbientSkyShare,
            AmbientLightColor = AmbientColour,
            ReflectedLightSource = Godot.Environment.ReflectionSource.Sky,
            FogEnabled = true,
            FogMode = Godot.Environment.FogModeEnum.Exponential,
            FogLightColor = FogColour,
            FogSkyAffect = 1,
            FogAerialPerspective = 0,
            FogSunScatter = SunScatter,
            FogHeight = FogBaseHeight,
            AdjustmentEnabled = true,
            TonemapMode = Godot.Environment.ToneMapper.Agx,
            SsaoEnabled = true,
            SsaoRadius = SsaoReach,
            SsrEnabled = false,
            SdfgiEnabled = false,
            SsilEnabled = false,
            VolumetricFogEnabled = false,
        };
        Apply();
    }

    public override void _Ready()
    {
        AddChild(_sun);
        AddChild(new WorldEnvironment { Environment = _environment });
    }

    // Kľúče z look.json, ktoré Apply číta; Apply sa v --headless nespúšťa, preto skúška vzhľadu overuje, že každý kľúč v súbore je.
    internal static readonly string[] ReadKeys =
    [
        "sun.energy", "sun.elevation", "sun.specular", "sun.softness", "sky.energy", "ambient.energy", "fog.density",
        "fog.brightness", "fog.lowDensity", "exposure", "colour.saturation", "colour.contrast", "ssao.intensity",
    ];

    // Prenesie hodnoty z look.json do svetla a prostredia; Main ho volá po každej zmene ladenia.
    public void Apply()
    {
        _sun.LightEnergy = Value("sun.energy");
        _sun.LightSpecular = Value("sun.specular");
        _sun.RotationDegrees = new Vector3(-Value("sun.elevation"), SunYaw, 0);
        // LightAngularDistance ostáva 0: každá hodnota nad nulou zapína drahé hľadanie polotieňa, ktoré na notebooku
        // stálo asi tretinu snímok (24 proti 35 FPS). Mäkkosť tieňov preto rieši ShadowBlur.
        _sun.ShadowBlur = Value("sun.softness");
        _environment.BackgroundEnergyMultiplier = Value("sky.energy");
        _environment.AmbientLightEnergy = Value("ambient.energy");
        _environment.FogDensity = Value("fog.density");
        _environment.FogLightEnergy = Value("fog.brightness");
        _environment.FogHeightDensity = Value("fog.lowDensity");
        _environment.TonemapExposure = Value("exposure");
        _environment.AdjustmentSaturation = Value("colour.saturation");
        _environment.AdjustmentContrast = Value("colour.contrast");
        _environment.SsaoIntensity = Value("ssao.intensity");
    }

    private float Value(string key) => (float)_look[key];

    private static Texture2D LoadPanorama() =>
        GD.Load<Texture2D>(SkyPath)
        ?? throw new InvalidOperationException($"Podklad {SkyPath} sa nedá načítať; spusti hru cez spusti.sh, ktorý podklady naimportuje.");
}
