using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using Godot;
using Kontraband.Physics;

namespace Kontraband.Game;

public partial class Main : Node3D
{
    // Začiatok je stanica 1 (Rovinka).
    public const double StartX = 0;
    public const double StartZ = 180;

    // Nápoveda sa po štarte skryje sama po tomto počte sekúnd.
    private const double StartHelpSeconds = 12;
    // Radenie v jazde pre snímku: nad týmto počtom ot./min sa radí hore, ako keď hráč klepne na E.
    private const double ShotShiftRpm = 5500;
    // Snímka s navijakom ho pripne k najbližšiemu stromu po tejto dobe (s).
    private const double ShotWinchSeconds = 1;
    // Najmenej (m) od auta, kde sa dá strom kliknutím vybrať; pri väčšom dosahu navijaka sa berie dosah + WinchPickMargin.
    private const double WinchPickDistance = 12;
    private const double WinchPickMargin = 3;
    // Tlak sa mení iba pri pomalej jazde (m/s); rýchlejšie sa zmena odmietne.
    private const double MaxPressureSpeed = 1.5;
    // Padajúce lístie: stred jeho oblasti je tejto výšky (m) nad ťažiskom auta.
    private const float LeafHeightAboveCar = 7;

    // Slová za --shot za sekundami: jazda, vlavo, vpravo, kapota, predok, pomoc, telemetria, ladenie, navijak, svetla
    // a kvalita grafiky (nizka, stredna, vysoka, ultra).
    private static readonly string[] ShotWords =
        ["jazda", "vlavo", "vpravo", "kapota", "predok", "pomoc", "telemetria", "ladenie", "navijak", "svetla", "nizka", "stredna", "vysoka", "ultra"];
    // Kvalita za --shot: slovo a id úrovne z quality.json; bez slova je stredná.
    private static readonly Dictionary<string, string> ShotQualityIds = new()
    {
        ["nizka"] = "low",
        ["stredna"] = "medium",
        ["vysoka"] = "high",
        ["ultra"] = "ultra",
    };

    private sealed record ShotRequest(
        string Path, int Station, double Seconds, bool Drive, double Steer, ChaseCamera.ViewMode View, bool Help, bool ShowTelemetry, bool ShowTuning, bool Winch, bool Lights,
        string Quality);

    private ShotRequest? _shot;
    private bool _runSelfTest;
    private double _shotElapsed;
    private int _shotFrames;
    private bool _shotShiftPulse;
    private bool _shotWinchDone;
    // Ladiace hodnoty načítané zo súborov; ladenie ich mení za jazdy, preto ich čítame pri každom použití.
    private ParamSet _driverParams = null!;
    private ParamSet _surfaceParams = null!;
    // Klik ľavým tlačidlom čaká na fyzikálny krok, kde sa vyberie strom.
    private Vector2? _pendingClick;
    // Stanica čaká na prenesenie vo fyzikálnom kroku; mimo neho sa teleso v Jolte neprenesie a auto sa vráti na staré miesto.
    private int _pendingStation = -1;
    private int _currentStation;
    // Zarovnanie terénu (F5) sa tiež robí vo fyzikálnom kroku, lebo auto sa pritom vracia na stanicu.
    private bool _pendingFlatten;
    // Verzia ladenia, s ktorou sa naposledy kreslila mapa vlhkosti, a posun vlhkosti, ktorý sa pri tom použil.
    private int _moistureVersion;
    private double _moistureOffset;
    // Verzia ladenia, s ktorou sa naposledy prenieslo nastavenie vzhľadu do svetla a prostredia.
    private int _lookVersion;
    // Prekážky pre kolesá: verzia ladenia, s ktorou sa naposledy kontrolovalo trenie dreva a kameňa, trenie v poli, ktoré má auto,
    // a veci navyše (skúška); pole je nemenné, preto sa pri zmene trenia stavia nanovo.
    private int _obstacleVersion;
    private double _obstacleWood = double.NaN;
    private double _obstacleStone = double.NaN;
    private IReadOnlyList<Undergrowth.SolidShape>? _extraSolids;
    private CarVisual _visual = null!;
    // Výška ťažiska a polomer kolesa, s ktorými bol vzhľad postavený; pri zmene sa postaví nanovo.
    private double _visualCg;
    private double _visualRadius;
    // Špina auta: krokuje sa v každom kroku sveta z telemetrie kolies (preklz, zarazenie, vlhkosť pod kolesom).
    private readonly DirtModel _dirt = new();
    private readonly double[] _wheelSlip = new double[DirtModel.Zones];
    private readonly double[] _wheelSinkage = new double[DirtModel.Zones];
    private readonly double[] _wheelMoisture = new double[DirtModel.Zones];

    // Svetlomety sú zapnuté (kláves L); v --headless sa nič nerozsvieti, ale stav sa drží.
    public bool HeadlightsOn { get; private set; }

    public CarBody Car { get; private set; } = null!;

    public TestTrack Track { get; private set; } = null!;

    public DeformableGround Ground { get; private set; } = null!;

    public TerrainView Terrain { get; private set; } = null!;

    public TreeStand Trees { get; private set; } = null!;

    public Undergrowth Undergrowth { get; private set; } = null!;

    // Tráva sa nevytvára v --headless (bez grafiky nemá účinok).
    public GrassField? Grass { get; private set; }

    public WinchControl Winch { get; private set; } = null!;

    // Ladenie drží aktuálne konfigurácie; auto a kamera čerpajú z tých istých súborov.
    public TuningStore Tuning { get; private set; } = null!;

    public VehicleConfig Config => Tuning.Config;

    public ChaseCamera Camera { get; private set; } = null!;

    public KeyboardInput Keyboard { get; private set; } = null!;

    public Hud Hud { get; private set; } = null!;

    public TelemetryPanel Telemetry { get; private set; } = null!;

    public TuningPanel TuningPanel { get; private set; } = null!;

    // Zvuk sa nevytvára v --headless (bez zvukového výstupu).
    public CarAudio? Audio { get; private set; }

    // Svetlo, obloha a hmla sa nevytvárajú v --headless (bez grafiky nemajú účinok).
    public SceneLook? Look { get; private set; }

    // Vietor (look.json): tráva, stromy a lístie ho čítajú cez globálne uniformy, skúška vzhľadu cez posun vzoru.
    public Wind Wind { get; private set; } = null!;

    // Kvalita grafiky (F3); úrovne sa načítajú aj v --headless, aby chyba v quality.json prišla hneď.
    public GraphicsQuality Quality { get; private set; } = null!;

    // Padajúce lístie; vytvára sa iba s grafikou.
    private FallingLeaves? _leaves;
    // Hmla v pásoch okolo auta; vytvára sa iba s grafikou.
    private FogPatches? _fogPatches;

    // Špina auta; skúška vzhľadu z nej číta zóny kolies a karosériu.
    public DirtModel Dirt => _dirt;

    public override void _Ready()
    {
        // Čísla v hre a vo výpise majú desatinnú bodku bez ohľadu na jazyk systému.
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        // Hud a panely sa zväčšujú s oknom: základ 1600 × 900 sa natiahne do okna, 3D obraz ide v rozlíšení okna. Nastavuje sa
        // iba s oknom; skúška v --headless posiela klik priamo v súradniciach obrazu (SelfTest.Soil), ktoré sa pri natiahnutí nesedia.
        if (DisplayServer.GetName() != "headless")
        {
            GetWindow().ContentScaleMode = Window.ContentScaleModeEnum.CanvasItems;
            GetWindow().ContentScaleAspect = Window.ContentScaleAspectEnum.Expand;
        }

        try
        {
            if (!ParseArguments())
            {
                GetTree().Quit(2);
                return;
            }

            var vehicleParams = LoadParams("res://data/vehicles/sedan14.json");
            var driverParams = LoadParams("res://data/driver.json");
            var surfaceParams = LoadParams("res://data/surfaces.json");
            var lookParams = LoadParams("res://data/look.json");
            _driverParams = driverParams;
            _surfaceParams = surfaceParams;
            Tuning = new TuningStore(vehicleParams, driverParams, surfaceParams, lookParams, SavedFileFor());
            // Uložené ladenie sa načíta iba v normálnej hre; skúška a snímka vždy štartujú z pôvodných hodnôt.
            if (_shot == null && !_runSelfTest)
            {
                Tuning.Load();
            }

            // Uloženú voľbu kvality čítame iba v normálnej hre; skúška ide na strednej a snímka na slove z --shot. Neukladajú sa.
            var qualityLevels = GraphicsQuality.LoadLevels(GraphicsQuality.LevelsPath);
            bool normalGame = _shot == null && !_runSelfTest;
            int qualityIndex = _shot != null ? GraphicsQuality.IndexOf(qualityLevels, _shot.Quality)
                : normalGame ? GraphicsQuality.LoadChoice(GraphicsQuality.SavedPath, qualityLevels)
                : GraphicsQuality.IndexOf(qualityLevels, GraphicsQuality.DefaultId);
            Quality = new GraphicsQuality(qualityLevels, qualityIndex, normalGame ? GraphicsQuality.SavedPath : null);

            BuildEnvironment();
            Track = new TestTrack(Tuning.Soil);
            AddChild(Track);
            Ground = Track.Ground;
            Terrain = new TerrainView(Ground, TestTrack.ColourAt, TestTrack.MixAt);
            AddChild(Terrain);
            _moistureVersion = Tuning.Version;
            _moistureOffset = Tuning.Soil.MoistureOffset;
            Trees = new TreeStand(ForestArea.Trees, Ground);
            AddChild(Trees);
            // Podrast má kolízie aj v --headless; tráva je iba obraz a bez grafiky sa nevytvára.
            Undergrowth = new Undergrowth(Ground, ForestArea.Trees);
            AddChild(Undergrowth);
            if (DisplayServer.GetName() != "headless")
            {
                Grass = new GrassField(Ground, TestTrack.GrassAt, Tuning.Look);
                Terrain.ChunkRedrawn += Grass.OnChunkRedrawn;
                AddChild(Grass);
            }

            // Vietor sa vytvára aj v --headless (krok a skúška), uniformy sa posielajú iba s grafikou.
            Wind = new Wind(Tuning.Look, DisplayServer.GetName() != "headless");
            AddChild(Wind);

            BuildCar(Tuning.Controls);
            Winch = new WinchControl(Car, Trees, Ground, _surfaceParams) { WinchRange = Config.WinchRange };
            AddChild(Winch);

            Keyboard = new KeyboardInput();
            AddChild(Keyboard);
            Car.CommandSource = Keyboard.Read;

            Camera = new ChaseCamera(Car, Ground, driverParams);
            AddChild(Camera);
            Camera.Current = true;
            Camera.Snap();

            Hud = new Hud(Car);
            AddChild(Hud);
            Winch.MessageShown += Hud.ShowNotice;

            BuildPanels();
            if (DisplayServer.GetName() != "headless")
            {
                Audio = new CarAudio(Car, Ground, driverParams);
                AddChild(Audio);
                AddChild(new MudSpray(Car, () => Config, Ground));
                _leaves = new FallingLeaves(LeafFocus, Wind);
                AddChild(_leaves);
                _fogPatches = new FogPatches(CarPosition, Tuning.Look);
                AddChild(_fogPatches);
            }

            // Kvalita sa prenesie, až keď existujú všetci odberatelia; potom ju mení už iba F3.
            ApplyQuality(Quality.Current);
            Quality.Changed += ApplyQuality;

            if (_shot != null)
            {
                // Snímka ukáže to, čo by hráč videl: povely idú cez CommandSource, pohľad, pomoc a panely podľa slov.
                _pendingStation = _shot.Station - 1;
                Car.CommandSource = ShotCommands;
                Camera.Mode = _shot.View;
                if (_shot.Help)
                {
                    Hud.ShowHelp(double.PositiveInfinity);
                }

                Telemetry.Visible = _shot.ShowTelemetry;
                TuningPanel.Visible = _shot.ShowTuning;
                SetHeadlights(_shot.Lights);
            }
            else
            {
                Hud.ShowHelp(StartHelpSeconds);
            }

            if (_runSelfTest)
            {
                AddChild(new SelfTest());
            }
        }
        catch (Exception e) when (e is FormatException or ArgumentException or InvalidOperationException or KeyNotFoundException or JsonException)
        {
            GD.PushError($"Hra sa nedá spustiť: {e.Message}");
            // Scéna je napoly postavená (napr. chýba model auta), takže sa nič nesmie spúšťať, kým hra končí.
            SetProcess(false);
            SetPhysicsProcess(false);
            GetTree().Quit(1);
        }
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_shot != null)
        {
            _shotElapsed += delta;
        }

        if (Car != null)
        {
            // Ladenie sa prenáša pred autom v tom istom kroku sveta, aby stanica aj nová výška ťažiska boli už platné.
            Tuning.ApplyPending(Car, Ground);
            if (Tuning.Version != _obstacleVersion)
            {
                _obstacleVersion = Tuning.Version;
                ApplyObstacles();
            }

            RebuildVisualIfShapeChanged();
            if (Tuning.Version != _moistureVersion)
            {
                _moistureVersion = Tuning.Version;
                // Mapa sa prekresľuje iba pri zmene posunu vlhkosti, nie pri každej zmene ladenia.
                if (Tuning.Soil.MoistureOffset != _moistureOffset)
                {
                    _moistureOffset = Tuning.Soil.MoistureOffset;
                    Terrain.RefreshMoisture();
                }
            }

            if (Tuning.Version != _lookVersion)
            {
                _lookVersion = Tuning.Version;
                Look?.Apply();
            }

            Winch.WinchRange = Config.WinchRange;
        }

        bool flattened = false;
        if (_pendingFlatten && Car != null)
        {
            _pendingFlatten = false;
            FlattenTerrain();
            _pendingStation = _currentStation;
            flattened = true;
        }

        if (_pendingStation >= 0 && Car != null)
        {
            PlaceAtStation(_pendingStation);
            _pendingStation = -1;
        }

        if (flattened)
        {
            Hud.ShowNotice("Terén zarovnaný");
        }

        if (Car != null)
        {
            if (_pendingClick is { } click)
            {
                _pendingClick = null;
                TryAttachAt(click);
            }

            int direction = Keyboard.PressureDirection();
            if (direction != 0)
            {
                TryChangePressure(direction, delta);
            }

            StepDirt(delta);
        }

        if (_shot is { Winch: true } && !_shotWinchDone && _shotElapsed >= ShotWinchSeconds)
        {
            _shotWinchDone = true;
            AttachNearestForShot();
        }
    }

    public override void _Process(double delta)
    {
        // Snímka sa berie až pár vykreslených snímok po uplynutí času, aby v nej bol už hotový výsledok.
        if (_shot != null && _shotElapsed >= _shot.Seconds && ++_shotFrames > 2)
        {
            TakeShot(_shot);
            _shot = null;
        }

        // Obruč pod kurzorom sa neukazuje v snímke, aby v nej bolo iba to, čo má hráč vidieť, ani nad ovládacím panelom.
        if (Car != null && _shot == null)
        {
            bool overGui = GetViewport().GuiGetHoveredControl() != null;
            Winch.Hover(overGui ? null : Trees.Pick(Camera, GetViewport().GetMousePosition(), CarPosition(), PickDistance()));
        }
    }

    // Klávesy sa čítajú podľa fyzického umiestnenia; opakovanie držaním sa ignoruje.
    public override void _UnhandledInput(InputEvent @event)
    {
        if (Car == null)
        {
            return;
        }

        // Klik sa iba zapamätá; strom sa vyberie vo fyzikálnom kroku. Pravé tlačidlo ostáva kamere.
        if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } click)
        {
            // Klik mimo políčka ukončí písanie v paneli; text sa potvrdí cez FocusExited a klávesy N, X, V a F fungujú znova.
            if (GetViewport().GuiGetFocusOwner() is LineEdit editor)
            {
                editor.ReleaseFocus();
            }

            _pendingClick = click.Position;
            return;
        }

        if (@event is not InputEventKey { Pressed: true, Echo: false } key)
        {
            return;
        }

        var physical = key.PhysicalKeycode;
        int index = StationIndexFor(physical);
        if (index >= 0 && index < TestTrack.Stations.Count)
        {
            _pendingStation = index;
            return;
        }

        switch (physical)
        {
            case Key.R:
                _pendingStation = _currentStation;
                break;
            case Key.C:
                Camera.Mode = Camera.Mode == ChaseCamera.ViewMode.Chase ? ChaseCamera.ViewMode.Hood : ChaseCamera.ViewMode.Chase;
                break;
            case Key.L when !TypingInPanel:
                SetHeadlights(!HeadlightsOn);
                break;
            case Key.H:
                Hud.ToggleHelp();
                break;
            // Nápoveda a panely sa prekrývajú v 1280 × 720, preto ich otvorenie nápovedu skryje.
            case Key.F1:
                Telemetry.Visible = !Telemetry.Visible;
                if (Telemetry.Visible)
                {
                    Hud.HideHelp();
                }

                break;
            case Key.F2:
                TuningPanel.Visible = !TuningPanel.Visible;
                if (TuningPanel.Visible)
                {
                    Hud.HideHelp();
                }

                break;
            // Kvalita grafiky sa prepína aj pri otvorenom paneli; pri písaní v paneli ladenia F3 nič nerobí.
            case Key.F3 when !TypingInPanel:
                bool saved = Quality.Next();
                Hud.ShowNotice(saved ? $"Grafika: {Quality.Current.Label}" : $"Grafika: {Quality.Current.Label} (voľbu sa nepodarilo uložiť)");
                break;
            case Key.F5:
                _pendingFlatten = true;
                break;
            // Pri písaní v paneli ladenia sa N a X nepoužijú.
            case Key.N when !TypingInPanel:
                Winch.ToggleWinding();
                break;
            case Key.X when !TypingInPanel:
                Winch.Release();
                break;
            case Key.F11:
                bool full = DisplayServer.WindowGetMode() == DisplayServer.WindowMode.Fullscreen;
                DisplayServer.WindowSetMode(full ? DisplayServer.WindowMode.Windowed : DisplayServer.WindowMode.Fullscreen);
                break;
            case Key.Escape:
                GetTree().Quit();
                break;
        }
    }

    // Klávesy 1 až 9 sú stanice 1 až 9, 0 je stanica 10 (Key0 je v enume pred Key1); ostatné klávesy vracajú −1.
    public static int StationIndexFor(Key key)
    {
        if (key >= Key.Key1 && key <= Key.Key9)
        {
            return (int)key - (int)Key.Key1;
        }

        return key == Key.Key0 ? 9 : -1;
    }

    private bool ParseArguments()
    {
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--selftest":
                    _runSelfTest = true;
                    break;
                case "--shot":
                    if (i + 3 >= args.Length)
                    {
                        GD.PrintErr("Použitie: --shot <súbor.png> <stanica> <sekundy> [jazda] [vlavo|vpravo] [kapota|predok] [pomoc] [telemetria] [ladenie] [navijak] [svetla] [nizka|stredna|vysoka|ultra]");
                        return false;
                    }

                    if (!int.TryParse(args[i + 2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int station)
                        || !double.TryParse(args[i + 3], NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds)
                        || seconds < 0)
                    {
                        GD.PrintErr("--shot: stanica musí byť celé číslo a sekundy nezáporné číslo s desatinnou bodkou.");
                        return false;
                    }

                    int next = i + 4;
                    var words = new List<string>();
                    while (next < args.Length && Array.IndexOf(ShotWords, args[next]) >= 0)
                    {
                        words.Add(args[next]);
                        next++;
                    }

                    if (!TryBuildShot(args[i + 1], station, seconds, words, out var shot))
                    {
                        return false;
                    }

                    _shot = shot;
                    i = next - 1;
                    break;
                default:
                    GD.PrintErr($"Neznámy argument \"{args[i]}\". Platné: --selftest, --shot <súbor.png> <stanica> <sekundy> [jazda] [vlavo|vpravo] [kapota|predok] [pomoc] [telemetria] [ladenie] [navijak] [svetla] [nizka|stredna|vysoka|ultra].");
                    return false;
            }
        }

        if (_runSelfTest && _shot != null)
        {
            GD.PrintErr("--selftest a --shot sa nedajú použiť naraz.");
            return false;
        }

        if (_shot != null && DisplayServer.GetName() == "headless")
        {
            GD.PrintErr("--shot potrebuje okno, nespúšťaj ho s --headless.");
            return false;
        }

        if (_shot != null && (_shot.Station < 1 || _shot.Station > TestTrack.Stations.Count))
        {
            GD.PrintErr($"--shot: stanica musí byť od 1 do {TestTrack.Stations.Count}.");
            return false;
        }

        return true;
    }

    private static bool TryBuildShot(string path, int station, double seconds, List<string> words, out ShotRequest? shot)
    {
        bool left = words.Contains("vlavo");
        bool right = words.Contains("vpravo");
        bool hood = words.Contains("kapota");
        bool front = words.Contains("predok");
        if ((left && right) || (hood && front))
        {
            GD.PrintErr("--shot: vlavo a vpravo, ani kapota a predok, sa nedajú použiť naraz.");
            shot = null;
            return false;
        }

        var qualities = words.FindAll(ShotQualityIds.ContainsKey);
        if (qualities.Count > 1)
        {
            GD.PrintErr("--shot: kvalitu grafiky zadaj najviac jedným slovom: nizka, stredna, vysoka alebo ultra.");
            shot = null;
            return false;
        }

        var view = hood ? ChaseCamera.ViewMode.Hood : front ? ChaseCamera.ViewMode.Front : ChaseCamera.ViewMode.Chase;
        double steer = left ? -1 : right ? 1 : 0;
        shot = new ShotRequest(
            path,
            station,
            seconds,
            words.Contains("jazda"),
            steer,
            view,
            words.Contains("pomoc"),
            words.Contains("telemetria"),
            words.Contains("ladenie"),
            words.Contains("navijak"),
            words.Contains("svetla"),
            qualities.Count == 1 ? ShotQualityIds[qualities[0]] : GraphicsQuality.DefaultId);
        return true;
    }

    // Skúška používa vlastný súbor, aby sa jej zmeny nepomiešali s ladením hráča; snímka ukladanie nemá vôbec.
    private string? SavedFileFor()
    {
        if (_shot != null)
        {
            return null;
        }

        return _runSelfTest ? TuningStore.SelfTestFileName : TuningStore.SavedFileName;
    }

    private static ParamSet LoadParams(string path)
    {
        string text = Godot.FileAccess.GetFileAsString(path);
        if (string.IsNullOrEmpty(text))
        {
            throw new InvalidOperationException($"Dátový súbor {path} sa nedá prečítať ({Godot.FileAccess.GetOpenError()}).");
        }

        return ParamSet.Parse(text);
    }

    private void BuildEnvironment()
    {
        if (DisplayServer.GetName() == "headless")
        {
            return;
        }

        Look = new SceneLook(Tuning.Look);
        AddChild(Look);
        _lookVersion = Tuning.Version;
    }

    // Kvalita grafiky: každý odberateľ prenastaví svoje dosahy a počty. Trees a Undergrowth existujú aj v --headless (bez uzlov).
    private void ApplyQuality(GraphicsLevel level)
    {
        Look?.ApplyQuality(level);
        Grass?.ApplyQuality(level);
        Trees.ApplyQuality(level);
        Undergrowth.ApplyQuality(level);
        _leaves?.ApplyQuality(level);
        _fogPatches?.ApplyQuality(level);
    }

    private void BuildCar(ControlConfig controls)
    {
        Car = new CarBody(Config, Ground, controls);
        AddChild(Car);
        Car.PlaceAt(StartX, StartZ, 0);
        _obstacleVersion = Tuning.Version;
        ApplyObstacles();
        BuildVisual();
    }

    // Kolesá chodia po prekážkach z podrastu (Undergrowth.BuildField); trenie dreva a kameňa je z ladenia. Pole je nemenné, takže sa
    // postaví nanovo iba pri zmene trenia alebo vecí navyše; auto (Vehicle) sa nikdy nevytvára znova, ostatné zmeny ladenia,
    // stanice, R aj F5 pole nechávajú.
    private void ApplyObstacles(bool force = false)
    {
        double wood = _surfaceParams["obstacle.wood"];
        double stone = _surfaceParams["obstacle.stone"];
        if (!force && Car.Vehicle.Obstacles is not null && wood == _obstacleWood && stone == _obstacleStone)
        {
            return;
        }

        Car.Vehicle.Obstacles = Undergrowth.BuildField(wood, stone, _extraSolids);
        _obstacleWood = wood;
        _obstacleStone = stone;
    }

    // Skúška: veci navyše sa pridajú do poľa prekážok jadra (ich telesá v Jolte pridáva skúška sama); null ich odstráni.
    internal void SetExtraSolids(IReadOnlyList<Undergrowth.SolidShape>? extra)
    {
        _extraSolids = extra;
        ApplyObstacles(force: true);
    }

    private void BuildVisual()
    {
        _visual = new CarVisual(Car, Config, _dirt, Tuning.Look) { Headlights = HeadlightsOn };
        AddChild(_visual);
        _visualCg = Config.BodyCgHeight;
        _visualRadius = Config.TyreRadius;
    }

    // Telemetria a ladenie sú na vrstve nad ukazovateľom; obe sú na začiatku skryté, otvárajú sa F1 a F2.
    private void BuildPanels()
    {
        var layer = new CanvasLayer { Layer = 2 };
        AddChild(layer);
        Telemetry = new TelemetryPanel(Car) { Visible = false };
        TuningPanel = new TuningPanel(Tuning) { Visible = false };
        layer.AddChild(Telemetry);
        layer.AddChild(TuningPanel);
    }

    // Vzhľad sa skladá podľa výšky ťažiska a polomeru kolesa, takže pri zmene týchto hodnôt sa postaví nanovo.
    private void RebuildVisualIfShapeChanged()
    {
        if (Config.BodyCgHeight == _visualCg && Config.TyreRadius == _visualRadius)
        {
            return;
        }

        RemoveChild(_visual);
        _visual.QueueFree();
        BuildVisual();
    }

    // Zem sa vráti k pôvodnému tvaru (koľaje lesnej cesty sa vyryjú znova), stromy sa postavia, navijak sa odháka a bloky sa prekreslia hneď.
    public void FlattenTerrain()
    {
        Winch.Detach();
        Ground.Reset();
        ForestArea.CarveRuts(Ground);
        Trees.RestoreAll();
        Terrain.Flush();
    }

    private void PlaceAtStation(int index)
    {
        var station = TestTrack.Stations[index];
        Car.PlaceAt(station.X, station.Z, station.Heading);
        // Na stanici sa auto umyje; mokro v zemi ostane, lebo je to vlastnosť zeme.
        _dirt.Clean();
        _currentStation = index;
        Camera.Snap();
        Hud.ShowStation(station.Name);
    }

    // Svetlomety (kláves L, skúška a snímka slovom svetla); model a svetlá v scéne ich zapnú v CarVisual.
    private void SetHeadlights(bool on)
    {
        HeadlightsOn = on;
        if (_visual != null)
        {
            _visual.Headlights = on;
        }
    }

    // Špina auta: jeden krok sveta z telemetrie kolies. Vlhkosť pod každým kolesom je z mapy zeme, prísun z look (dirt.gain).
    private void StepDirt(double delta)
    {
        var vehicle = Car.Vehicle;
        for (int i = 0; i < DirtModel.Zones; i++)
        {
            var telemetry = vehicle.GetWheel(i);
            var contact = vehicle.Position + vehicle.Orientation.Rotate(vehicle.GetWheelPose(i).LocalPosition);
            _wheelSlip[i] = telemetry.SoilSlipSpeed;
            _wheelSinkage[i] = telemetry.Sinkage;
            _wheelMoisture[i] = Ground.MoistureAt(contact.X, contact.Z);
        }

        _dirt.GainRate = Math.Max(0, Tuning.Look["dirt.gain"]);
        _dirt.Step(delta, vehicle.LinearVelocity.Length, _wheelSlip, _wheelSinkage, _wheelMoisture);
    }

    // Stred padajúceho lístia: nad kamerou, vo výške LeafHeightAboveCar nad ťažiskom auta.
    private Vector3 LeafFocus()
    {
        var camera = Camera.GlobalPosition;
        return new Vector3(camera.X, CarPosition().Y + LeafHeightAboveCar, camera.Z);
    }

    // Zmena tlaku držaním V (−1, upúšťa) alebo F (+1, dofukuje). Mení sa iba v stoji; pri rýchlejšej jazde vráti false a ohlási to.
    public bool TryChangePressure(int direction, double dt)
    {
        if (Car.Vehicle.LinearVelocity.Length > MaxPressureSpeed)
        {
            Hud.ShowNotice("Tlak sa mení iba v stoji");
            return false;
        }

        Car.Vehicle.TyrePressure += direction * _driverParams["service.pressureRate"] * dt;
        return true;
    }

    // Dosah výberu stromu (m) od auta: aspoň WinchPickDistance, inak dosah navijaka a WinchPickMargin.
    private double PickDistance() => Math.Max(WinchPickDistance, Config.WinchRange + WinchPickMargin);

    // Strom pod kurzorom sa vyberá až vo fyzikálnom kroku, aby pripnutie išlo spolu so zvyškom auta.
    private void TryAttachAt(Vector2 screen)
    {
        if (Trees.Pick(Camera, screen, CarPosition(), PickDistance()) is { } tree)
        {
            Winch.TryAttach(tree);
        }
    }

    // Snímka s navijakom: pripne sa k najbližšiemu stromu v dosahu, ak nejaký je.
    private void AttachNearestForShot()
    {
        var winch = Car.Vehicle.Winch;
        var front = GodotConvert.ToGodot(winch.HookPosition(true));
        var rear = GodotConvert.ToGodot(winch.HookPosition(false));
        if (Trees.NearestInReach(front, rear, Config.WinchRange) is { } tree)
        {
            Winch.TryAttach(tree);
        }
    }

    private Vector3 CarPosition() => GodotConvert.ToGodot(Car.Vehicle.Position);

    // Pri písaní v paneli ladenia klávesy N, X, V a F nič nerobia.
    private bool TypingInPanel => GetViewport().GuiGetFocusOwner() is LineEdit;

    // Povely pre snímku: jazda je plný plyn v prvom prevode; radenie hore je jeden krok povelu nad 5500 ot./min.
    private DriverCommands ShotCommands()
    {
        if (_shot is not { } shot)
        {
            return default;
        }

        var vehicle = Car.Vehicle;
        bool wantsShift = shot.Drive
            && (vehicle.AcceptedGear == 0 || (vehicle.EngineRpm > ShotShiftRpm && !vehicle.IsShifting && vehicle.AcceptedGear < 5));
        // Povel trvá jeden krok sveta, potom sa uvoľní, aby ďalšie radenie bolo nová hrana.
        bool shiftUp = wantsShift && !_shotShiftPulse;
        _shotShiftPulse = shiftUp;
        return new DriverCommands
        {
            Throttle = shot.Drive ? 1 : 0,
            Steer = shot.Steer,
            ShiftUp = shiftUp,
        };
    }

    private void TakeShot(ShotRequest shot)
    {
        var error = GetViewport().GetTexture().GetImage().SavePng(shot.Path);
        if (error != Error.Ok)
        {
            GD.PushError($"--shot: snímku sa nepodarilo uložiť do {shot.Path} ({error}).");
        }

        GetTree().Quit(error == Error.Ok ? 0 : 1);
    }
}
