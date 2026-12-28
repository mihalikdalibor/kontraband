using System;
using Godot;
using Kontraband.Physics;

namespace Kontraband.Game;

// Svetlo, obloha, hmla a úprava obrazu podľa referencie styl 3. Hodnoty sú v look.json; Apply ich prenesie do scény,
// takže sa dajú meniť za jazdy. Vytvára sa iba s grafikou, v --headless sa nepoužíva.
public partial class SceneLook : Node3D
{
    private const string SkyPath = "res://assets/sky/overcast_2k.hdr";
    // Pevné hodnoty mimo look.json: sýtosť tieňov slnka, posun tieňov proti jemnému vzoru zo samotieňovania
    // (ShadowBias, ShadowNormalBias), natočenie slnka okolo zvislej osi (°),
    // rozptyl slnka v hmle a dosah tmavých kútov SSAO (m). Dosah tieňov (m) a veľkosť ich mapy sú v quality.json.
    private const float SunShadowOpacity = 0.6f;
    private const float SunShadowBias = 0.2f;
    private const float SunShadowNormalBias = 2;
    private const float SunYaw = -30;
    private const float SunScatter = 0.05f;
    private const float SsaoReach = 1;
    // Horizont SSAO: vyšší horizont, aby sa blízke kmene netienili samy.
    private const float SsaoHorizonLimit = 0.3f;
    // Objemová hmla (iba úrovne s fogVolume nad 0): hustota, dĺžka (m), farba rozptylu, anizotropia, svetlo z okolia,
    // hĺbka mriežky (vrstvy; predvolená hodnota Godotu) a energia slnka v hmle.
    private const float VolumetricDensity = 0.012f;
    private const float VolumetricLength = 70;
    private static readonly Color VolumetricAlbedo = new(0.9f, 0.93f, 0.95f);
    private const float VolumetricAnisotropy = 0.5f;
    private const float VolumetricAmbient = 0.6f;
    private const float VolumetricDepth = 64;
    private const float SunFogEnergy = 4;
    // Žiara: intenzita a prah HDR, od ktorého svieti (zapína ju úroveň glow).
    private const float GlowIntensity = 0.4f;
    private const float GlowThreshold = 1;
    // SSAO a SSIL s hodnotami, ktoré Godot predvolene berie z project.godot: polovičné rozlíšenie, adaptívny cieľ,
    // počet rozmazaní a vzdialenosti (m), od ktorých doznieva. SSIL je strednej kvality.
    private const bool AoHalfSize = true;
    private const float AoAdaptiveTarget = 0.5f;
    private const int SsaoBlurPasses = 2;
    private const int SsilBlurPasses = 4;
    private const float AoFadeFrom = 50;
    private const float AoFadeTo = 300;
    // Najmenší rozdiel bielej od čiernej v krivke obrazu a najmenšia dĺžka hmly (m) od začiatku ku koncu; hodnoty z ladenia
    // menšie než toto sa zdvihnú, aby krivka nebola prázdna a hmla nemala nulovú hrúbku.
    private const float MinGradeSpan = 0.05f;
    private const float MinFogSpan = 1;
    // Krivka obrazu má 256 úrovní; nad hodnotou ShoulderStart sa jas mäkko blíži k 1 (rameno o šírke ShoulderRange).
    private const int GradeLevels = 256;
    private const float ShoulderStart = 0.6f;
    private const float ShoulderRange = 0.4f;
    private static readonly Color FogColour = new(0.66f, 0.69f, 0.71f);
    // Okolité svetlo je z polovice z farby (jas ide cez ambient.energy) a z polovice z oblohy, takže má jej prechod hore a dole.
    private const float AmbientSkyShare = 0.5f;
    private static readonly Color AmbientColour = new(0.72f, 0.75f, 0.76f);

    private readonly ParamSet _look;
    private readonly Sky _sky;
    private readonly DirectionalLight3D _sun;
    private readonly Godot.Environment _environment;
    // Hodnoty, z ktorých je postavená naposledy použitá krivka obrazu; pri zhode sa textúra nepočíta znova.
    private float _gradeBlack = float.NaN;
    private float _gradeWhite = float.NaN;
    private float _gradeGamma = float.NaN;
    // Úroveň kvality z ApplyQuality; nastavená až po prvom volaní, preto je null.
    private GraphicsLevel? _level;
    // Okno, z ktorého sa berie SizeChanged; odber sa zruší v _ExitTree.
    private Window? _window;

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
            ShadowOpacity = SunShadowOpacity,
            ShadowBias = SunShadowBias,
            ShadowNormalBias = SunShadowNormalBias,
            LightVolumetricFogEnergy = SunFogEnergy,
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
            // Hmla podľa vzdialenosti od kamery; výšková hmla je vypnutá, lebo pri kamere robila mlieko.
            FogMode = Godot.Environment.FogModeEnum.Depth,
            FogHeightDensity = 0,
            FogLightColor = FogColour,
            FogSkyAffect = 1,
            FogAerialPerspective = 0,
            FogSunScatter = SunScatter,
            AdjustmentEnabled = true,
            TonemapMode = Godot.Environment.ToneMapper.Agx,
            SsaoEnabled = true,
            SsaoRadius = SsaoReach,
            SsaoHorizon = SsaoHorizonLimit,
            SsrEnabled = false,
            SdfgiEnabled = false,
            SsilEnabled = false,
            VolumetricFogEnabled = false,
            VolumetricFogDensity = VolumetricDensity,
            VolumetricFogLength = VolumetricLength,
            VolumetricFogAlbedo = VolumetricAlbedo,
            VolumetricFogAnisotropy = VolumetricAnisotropy,
            VolumetricFogAmbientInject = VolumetricAmbient,
            GlowEnabled = false,
        };
        Apply();
    }

    public override void _Ready()
    {
        AddChild(_sun);
        AddChild(new WorldEnvironment { Environment = _environment });
        // Okno sa môže zmeniť (celá obrazovka, iné rozlíšenie), a mierka 3D obrazu závisí od jeho výšky.
        _window = GetWindow();
        _window.SizeChanged += ApplyRenderScale;
    }

    public override void _ExitTree()
    {
        if (_window is not null)
        {
            _window.SizeChanged -= ApplyRenderScale;
            _window = null;
        }
    }

    // Kľúče z look.json, ktoré Apply číta; Apply sa v --headless nespúšťa, preto skúška vzhľadu overuje, že každý kľúč v súbore je.
    internal static readonly string[] ReadKeys =
    [
        "sun.energy", "sun.elevation", "sun.specular", "sun.softness", "sky.energy", "ambient.energy", "fog.opacity",
        "fog.begin", "fog.end", "fog.curve", "fog.brightness", "exposure", "colour.saturation", "colour.contrast",
        "grade.black", "grade.white", "grade.gamma", "ssao.intensity",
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
        // Koniec hmly je aspoň o MinFogSpan za začiatkom, aj keď ho užívateľ v ladení nastaví bližšie.
        float fogBegin = Value("fog.begin");
        _environment.FogDepthBegin = fogBegin;
        _environment.FogDepthEnd = Math.Max(Value("fog.end"), fogBegin + MinFogSpan);
        _environment.FogDepthCurve = Value("fog.curve");
        _environment.FogDensity = Value("fog.opacity");
        _environment.FogLightEnergy = Value("fog.brightness");
        _environment.TonemapExposure = Value("exposure");
        _environment.AdjustmentSaturation = Value("colour.saturation");
        _environment.AdjustmentContrast = Value("colour.contrast");
        ApplyGrade(Value("grade.black"), Value("grade.white"), Value("grade.gamma") * GammaScale);
        _environment.SsaoIntensity = Value("ssao.intensity");
    }

    // Kvalita (F3): tiene, objemová hmla, žiara, SSAO a SSIL, MSAA a mierka 3D obrazu. Na konci sa prenesie look.json znova,
    // lebo úroveň mení gama krivky obrazu. Ostatné hodnoty z look.json idú cez Apply tak ako doteraz.
    public void ApplyQuality(GraphicsLevel level)
    {
        ArgumentNullException.ThrowIfNull(level);
        _level = level;
        _sun.DirectionalShadowMaxDistance = (float)level.ShadowDistance;
        RenderingServer.DirectionalShadowAtlasSetSize(level.ShadowSize, false);
        _environment.SsaoEnabled = level.Ssao > 0;
        if (level.Ssao > 0)
        {
            // Čísla úrovní 1 až 3 sú rovnaké ako hodnoty výčtu nízka, stredná a vysoká.
            RenderingServer.EnvironmentSetSsaoQuality((RenderingServer.EnvironmentSsaoQuality)level.Ssao, AoHalfSize,
                AoAdaptiveTarget, SsaoBlurPasses, AoFadeFrom, AoFadeTo);
        }

        _environment.SsilEnabled = level.Ssil;
        if (level.Ssil)
        {
            RenderingServer.EnvironmentSetSsilQuality(RenderingServer.EnvironmentSsilQuality.Medium, AoHalfSize,
                AoAdaptiveTarget, SsilBlurPasses, AoFadeFrom, AoFadeTo);
        }

        _environment.VolumetricFogEnabled = level.FogVolume > 0;
        if (level.FogVolume > 0)
        {
            RenderingServer.EnvironmentSetVolumetricFogVolumeSize(level.FogVolume, (int)VolumetricDepth);
        }

        _environment.GlowEnabled = level.Glow;
        _environment.GlowIntensity = GlowIntensity;
        _environment.GlowHdrThreshold = GlowThreshold;
        GetViewport().Msaa3D = level.Msaa switch
        {
            2 => Viewport.Msaa.Msaa2X,
            4 => Viewport.Msaa.Msaa4X,
            _ => Viewport.Msaa.Disabled,
        };
        ApplyRenderScale();
        Apply();
    }

    // Mierka 3D obrazu sa počíta z výšky okna. Pod 1 je FSR 2, pri zapnutom MSAA FSR 1, lebo FSR 2 má vlastné vyhladzovanie.
    // Pri mierke 1 nič nemení (Bilinear).
    private void ApplyRenderScale()
    {
        if (_level is not { } level)
        {
            return;
        }

        var viewport = GetViewport();
        float scale = GraphicsQuality.RenderScaleFor(level, GetWindow().Size.Y);
        viewport.Scaling3DScale = scale;
        viewport.Scaling3DMode = scale >= 1 ? Viewport.Scaling3DModeEnum.Bilinear
            : level.Msaa > 0 ? Viewport.Scaling3DModeEnum.Fsr
            : Viewport.Scaling3DModeEnum.Fsr2;
    }

    // Úroveň gama násobí grade.gamma z look.json; bez úrovne je násobok 1.
    private float GammaScale => _level is { } level ? (float)level.Gamma : 1;

    // Krivka obrazu: y = ((x − čierna) / (biela − čierna))^gamma, nad ramenom sa jas blíži k 1, farby sa mierne posunú
    // (tiene do modra a do menej červenej, svetlá opačne). Textúra 256 × 1 ide do AdjustmentColorCorrection; počíta sa
    // iba pri zmene čiernej, bielej alebo gama, lebo pri každom Apply by to zbytočne stálo.
    private void ApplyGrade(float black, float white, float gamma)
    {
        white = Math.Max(white, black + MinGradeSpan);
        if (black == _gradeBlack && white == _gradeWhite && gamma == _gradeGamma)
        {
            return;
        }

        _gradeBlack = black;
        _gradeWhite = white;
        _gradeGamma = gamma;
        var image = Image.CreateEmpty(GradeLevels, 1, false, Image.Format.Rgbf);
        for (int i = 0; i < GradeLevels; i++)
        {
            float x = i / (float)(GradeLevels - 1);
            float y = Mathf.Pow(Mathf.Max((x - black) / (white - black), 0), gamma);
            y = y <= ShoulderStart ? y : ShoulderStart + ShoulderRange * (1 - Mathf.Exp(-(y - ShoulderStart) / ShoulderRange));
            image.SetPixel(i, 0, new Color(
                Mathf.Clamp(y - 0.004f * (1 - y) + 0.008f * y * y, 0, 1),
                Mathf.Clamp(y, 0, 1),
                Mathf.Clamp(y + 0.006f * (1 - y) - 0.006f * y * y, 0, 1)));
        }

        _environment.AdjustmentColorCorrection = ImageTexture.CreateFromImage(image);
    }

    private float Value(string key) => (float)_look[key];

    private static Texture2D LoadPanorama() =>
        GD.Load<Texture2D>(SkyPath)
        ?? throw new InvalidOperationException($"Podklad {SkyPath} sa nedá načítať; spusti hru cez spusti.sh, ktorý podklady naimportuje.");
}
