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

    // Slová za --shot za sekundami: jazda, vlavo, vpravo, kapota, predok, pomoc, telemetria, ladenie.
    private static readonly string[] ShotWords = ["jazda", "vlavo", "vpravo", "kapota", "predok", "pomoc", "telemetria", "ladenie"];

    private sealed record ShotRequest(
        string Path, int Station, double Seconds, bool Drive, double Steer, ChaseCamera.ViewMode View, bool Help, bool ShowTelemetry, bool ShowTuning);

    private ShotRequest? _shot;
    private bool _runSelfTest;
    private double _shotElapsed;
    private int _shotFrames;
    private bool _shotShiftPulse;
    // Stanica čaká na prenesenie vo fyzikálnom kroku; mimo neho sa teleso v Jolte neprenesie a auto sa vráti na staré miesto.
    private int _pendingStation = -1;
    private int _currentStation;
    private CarVisual _visual = null!;
    // Výška ťažiska a polomer kolesa, s ktorými bol vzhľad postavený; pri zmene sa postaví nanovo.
    private double _visualCg;
    private double _visualRadius;

    public CarBody Car { get; private set; } = null!;

    public TestTrack Track { get; private set; } = null!;

    public GridGround Ground { get; private set; } = null!;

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

    public override void _Ready()
    {
        // Čísla v hre a vo výpise majú desatinnú bodku bez ohľadu na jazyk systému.
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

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
            Tuning = new TuningStore(vehicleParams, driverParams, surfaceParams, SavedFileFor());
            // Uložené ladenie sa načíta iba v normálnej hre; skúška a snímka vždy štartujú z pôvodných hodnôt.
            if (_shot == null && !_runSelfTest)
            {
                Tuning.Load();
            }

            BuildEnvironment();
            Track = new TestTrack(surfaceParams);
            AddChild(Track);
            Ground = Track.Ground;
            BuildCar(Tuning.Controls);

            Keyboard = new KeyboardInput();
            AddChild(Keyboard);
            Car.CommandSource = Keyboard.Read;

            Camera = new ChaseCamera(Car, Ground, driverParams);
            AddChild(Camera);
            Camera.Current = true;
            Camera.Snap();

            Hud = new Hud(Car);
            AddChild(Hud);

            BuildPanels();
            if (DisplayServer.GetName() != "headless")
            {
                Audio = new CarAudio(Car, Ground, driverParams);
                AddChild(Audio);
            }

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
            RebuildVisualIfShapeChanged();
        }

        if (_pendingStation >= 0 && Car != null)
        {
            PlaceAtStation(_pendingStation);
            _pendingStation = -1;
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
    }

    // Klávesy sa čítajú podľa fyzického umiestnenia; opakovanie držaním sa ignoruje.
    public override void _UnhandledInput(InputEvent @event)
    {
        if (Car == null || @event is not InputEventKey { Pressed: true, Echo: false } key)
        {
            return;
        }

        var physical = key.PhysicalKeycode;
        int index = (int)physical - (int)Key.Key1;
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
            case Key.H:
                Hud.ToggleHelp();
                break;
            case Key.F1:
                Telemetry.Visible = !Telemetry.Visible;
                break;
            case Key.F2:
                TuningPanel.Visible = !TuningPanel.Visible;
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
                        GD.PrintErr("Použitie: --shot <súbor.png> <stanica> <sekundy> [jazda] [vlavo|vpravo] [kapota|predok] [pomoc] [telemetria] [ladenie]");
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
                    GD.PrintErr($"Neznámy argument \"{args[i]}\". Platné: --selftest, --shot <súbor.png> <stanica> <sekundy> [jazda] [vlavo|vpravo] [kapota|predok] [pomoc] [telemetria] [ladenie].");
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
            words.Contains("ladenie"));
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
        // Zamračená obloha a jemná hmla podľa referencie: tlmené šedozelené farby, mäkké tiene.
        var sun = new DirectionalLight3D
        {
            RotationDegrees = new Vector3(-50, -30, 0),
            ShadowEnabled = true,
            ShadowBlur = 3,
            LightEnergy = 0.6f,
        };
        AddChild(sun);

        var environment = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = new Color(0.62f, 0.65f, 0.66f),
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = new Color(0.72f, 0.75f, 0.76f),
            AmbientLightEnergy = 0.7f,
            FogEnabled = true,
            FogLightColor = new Color(0.66f, 0.69f, 0.70f),
            FogDensity = 0.004f,
        };
        AddChild(new WorldEnvironment { Environment = environment });
    }

    private void BuildCar(ControlConfig controls)
    {
        Car = new CarBody(Config, Ground, controls);
        AddChild(Car);
        Car.PlaceAt(StartX, StartZ, 0);
        BuildVisual();
    }

    private void BuildVisual()
    {
        _visual = new CarVisual(Car, Config);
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

    private void PlaceAtStation(int index)
    {
        var station = TestTrack.Stations[index];
        Car.PlaceAt(station.X, station.Z, station.Heading);
        _currentStation = index;
        Camera.Snap();
        Hud.ShowStation(station.Name);
    }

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
