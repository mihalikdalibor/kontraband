using System;
using System.Globalization;
using Godot;
using Kontraband.Physics;

namespace Kontraband.Game;

// Telemetria (F1, vľavo hore): otáčky, pohon a štyri kolesá. Ovládacie prvky sa vytvoria pri stavbe, pri zobrazení sa
// menia len texty a najviac 20-krát za sekundu.
public partial class TelemetryPanel : PanelContainer
{
    private const double UpdateInterval = 0.05;
    private const int WheelCount = 4;

    private static readonly string[] EngineNames =
        ["Otáčky", "Prevod", "Spojka", "Rýchlosť", "Náklon", "Tlak v pneumatikách", "Váha na spodku", "Fyzika", "FPS"];
    private static readonly string[] WheelNames = ["PĽ", "PP", "ZĽ", "ZP"];
    private static readonly string[] WheelRowNames =
    [
        "Zvislá sila (N)", "Pozdĺžna sila (N)", "Bočná sila (N)", "Preklz (%)", "Nasýtenie (%)", "Stlačenie (mm)", "Zaborenie (cm)",
        "Tlak na zem (kPa)",
    ];

    private static readonly Color Amber = new(1f, 0.78f, 0.25f);
    private static readonly Color Pale = new(0.92f, 0.92f, 0.85f);
    private static readonly Color Muted = new(0.68f, 0.70f, 0.68f);
    private static readonly Color Calm = new(0.45f, 0.85f, 0.45f);
    private static readonly Color Busy = new(1f, 0.85f, 0.30f);
    private static readonly Color Alarm = new(1f, 0.35f, 0.30f);

    private readonly CarBody _car;
    private readonly Label[] _engineValues = new Label[EngineNames.Length];
    private readonly Label[,] _wheelCells = new Label[WheelRowNames.Length, WheelCount];
    private double _timer;

    public TelemetryPanel(CarBody car)
    {
        ArgumentNullException.ThrowIfNull(car);
        _car = car;

        MouseFilter = MouseFilterEnum.Ignore;
        AddThemeFontSizeOverride("font_size", 16);
        AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color(0, 0, 0, 0.55f),
            ContentMarginLeft = 12,
            ContentMarginRight = 12,
            ContentMarginTop = 8,
            ContentMarginBottom = 8,
        });
        Position = new Vector2(16, 16);

        var column = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        column.AddThemeConstantOverride("separation", 6);
        AddChild(column);

        column.AddChild(MakeLabel("Telemetria", 20, Amber, HorizontalAlignment.Left));

        var engine = new GridContainer { Columns = 2 };
        engine.AddThemeConstantOverride("h_separation", 18);
        engine.AddThemeConstantOverride("v_separation", 2);
        column.AddChild(engine);
        for (int i = 0; i < EngineNames.Length; i++)
        {
            engine.AddChild(MakeLabel(EngineNames[i], 16, Muted, HorizontalAlignment.Left));
            _engineValues[i] = MakeLabel("", 16, Pale, HorizontalAlignment.Right);
            engine.AddChild(_engineValues[i]);
        }

        var wheels = new GridContainer { Columns = WheelCount + 1 };
        wheels.AddThemeConstantOverride("h_separation", 14);
        wheels.AddThemeConstantOverride("v_separation", 2);
        column.AddChild(wheels);
        wheels.AddChild(MakeLabel("kolesá", 14, Muted, HorizontalAlignment.Left));
        foreach (var name in WheelNames)
        {
            wheels.AddChild(MakeLabel(name, 14, Amber, HorizontalAlignment.Right));
        }

        for (int row = 0; row < WheelRowNames.Length; row++)
        {
            wheels.AddChild(MakeLabel(WheelRowNames[row], 14, Muted, HorizontalAlignment.Left));
            for (int wheel = 0; wheel < WheelCount; wheel++)
            {
                _wheelCells[row, wheel] = MakeLabel("", 14, Pale, HorizontalAlignment.Right);
                wheels.AddChild(_wheelCells[row, wheel]);
            }
        }

        Refresh();
    }

    // Počet obnovení textov; pri 20 Hz za sekundu viditeľnosti je to asi 20.
    public int Updates { get; private set; }

    public override void _Process(double delta)
    {
        if (!Visible)
        {
            return;
        }

        _timer -= delta;
        if (_timer > 0)
        {
            return;
        }

        _timer = UpdateInterval;
        Refresh();
    }

    private void Refresh()
    {
        var vehicle = _car.Vehicle;
        _engineValues[0].Text = $"{ShownNumber.Fixed(vehicle.EngineRpm, "F0")} ot./min";
        _engineValues[1].Text = GearText(vehicle.Gear) + (vehicle.IsShifting ? " (radí)" : "");
        _engineValues[2].Text = $"{ShownNumber.Fixed(vehicle.ClutchEngagement * 100, "F0")} %";
        _engineValues[3].Text = $"{ShownNumber.Fixed(vehicle.ForwardSpeed * 3.6, "F1")} km/h";
        _engineValues[4].Text = $"{ShownNumber.Fixed(vehicle.TiltDegrees, "F1")}°";
        _engineValues[5].Text = $"{ShownNumber.Fixed(vehicle.TyrePressure, "F2")} bar";
        _engineValues[6].Text = $"{ShownNumber.Fixed(vehicle.BodyGroundLoad, "F0")} N";
        _engineValues[7].Text = $"{ShownNumber.Fixed(_car.PhysicsMilliseconds, "F3")} ms";
        _engineValues[8].Text = ShownNumber.Fixed(Godot.Engine.GetFramesPerSecond(), "F0");

        for (int wheel = 0; wheel < WheelCount; wheel++)
        {
            var telemetry = vehicle.GetWheel(wheel);
            _wheelCells[0, wheel].Text = ShownNumber.Fixed(telemetry.NormalForce, "F0");
            _wheelCells[1, wheel].Text = ShownNumber.Fixed(telemetry.LongitudinalForce, "F0");
            _wheelCells[2, wheel].Text = ShownNumber.Fixed(telemetry.LateralForce, "F0");
            _wheelCells[3, wheel].Text = ShownNumber.Fixed(telemetry.SlipRatio * 100, "F1");
            SetSaturation(_wheelCells[4, wheel], telemetry.Saturation);
            _wheelCells[5, wheel].Text = ShownNumber.Fixed(telemetry.SuspensionTravel * 1000, "F1");
            _wheelCells[6, wheel].Text = ShownNumber.Fixed(telemetry.Sinkage * 100, "F1");
            _wheelCells[7, wheel].Text = ShownNumber.Fixed(telemetry.GroundPressure / 1000, "F0");
        }

        Updates++;
    }

    // Nasýtenie pneumatiky: zelená do 70 %, žltá do 100 %, nad to červená (šmyk).
    private static void SetSaturation(Label cell, double saturation)
    {
        cell.Text = ShownNumber.Fixed(saturation * 100, "F0");
        Color colour = saturation <= 0.7 ? Calm : saturation <= 1.0 ? Busy : Alarm;
        cell.AddThemeColorOverride("font_color", colour);
    }

    private static string GearText(int gear) => gear switch
    {
        < 0 => "R",
        0 => "N",
        _ => gear.ToString(),
    };

    private static Label MakeLabel(string text, int fontSize, Color colour, HorizontalAlignment alignment)
    {
        var label = new Label { Text = text, HorizontalAlignment = alignment, MouseFilter = MouseFilterEnum.Ignore };
        label.AddThemeFontSizeOverride("font_size", fontSize);
        label.AddThemeColorOverride("font_color", colour);
        return label;
    }
}
