using System;
using System.Globalization;
using Godot;

namespace Kontraband.Game;

// Údaje na obrazovke: rýchlosť, prevod, otáčky, hlásenia, názov stanice a nápoveda. Hud len číta stav auta.
// Všetko je ukotvené k okrajom okna, takže sedí v 1600×900 aj v 1920×1080.
public partial class Hud : CanvasLayer
{
    private const double RevScaleRpm = 7000;
    private const double RedlineRpm = 6000;
    private const double RefusedSeconds = 2;
    private const double StationSeconds = 3;
    private const double KmhPerMetrePerSecond = 3.6;
    private const int TextOutline = 6;

    private static readonly Color Pale = new(0.92f, 0.92f, 0.85f);
    private static readonly Color Red = new(0.95f, 0.22f, 0.18f);
    private static readonly Color Amber = new(1f, 0.78f, 0.25f);
    private static readonly Color Alarm = new(1f, 0.45f, 0.35f);

    private readonly CarBody _car;
    private readonly ColorRect _revFill;
    private readonly Label _gear;
    private readonly Label _speed;
    private readonly Label _station;
    private readonly Label _stall;
    private readonly Label _handbrake;
    private readonly Label _refused;
    private readonly PanelContainer _help;
    private double _stationLeft;
    private double _refusedLeft;
    private double _helpLeft;

    public Hud(CarBody car)
    {
        ArgumentNullException.ThrowIfNull(car);
        _car = car;
        car.GearRefused += OnGearRefused;

        var root = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(root);

        // Otáčky: stĺpec zdola nahor, pole nad 6000 ot./min je červené.
        var revBar = new Control { CustomMinimumSize = new Vector2(28, 240) };
        var revBack = new ColorRect { Color = new Color(0, 0, 0, 0.55f) };
        revBack.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        var redZone = new ColorRect { Color = new Color(0.45f, 0.08f, 0.07f, 0.85f) };
        redZone.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        redZone.AnchorBottom = (float)(1 - RedlineRpm / RevScaleRpm);
        _revFill = new ColorRect { Color = Pale };
        _revFill.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _revFill.AnchorTop = 1;
        revBar.AddChild(revBack);
        revBar.AddChild(redZone);
        revBar.AddChild(_revFill);

        _gear = MakeLabel(72, Pale, HorizontalAlignment.Right);
        _speed = MakeLabel(44, Pale, HorizontalAlignment.Right);
        var readout = new VBoxContainer();
        readout.AddChild(_gear);
        readout.AddChild(_speed);
        var gauge = new HBoxContainer();
        gauge.AddThemeConstantOverride("separation", 18);
        gauge.AddChild(revBar);
        gauge.AddChild(readout);
        Place(gauge, Control.LayoutPreset.BottomRight, Control.GrowDirection.Begin, Control.GrowDirection.Begin, new Vector2(-24, -24));
        root.AddChild(gauge);

        _stall = MakeLabel(32, Alarm, HorizontalAlignment.Center, "Motor zhasol, podrž I");
        _handbrake = MakeLabel(32, Amber, HorizontalAlignment.Center, "Ručná brzda");
        _refused = MakeLabel(32, Amber, HorizontalAlignment.Center, "Spiatočka sa dá zaradiť až po zastavení");
        var messages = new VBoxContainer();
        messages.AddChild(_stall);
        messages.AddChild(_handbrake);
        messages.AddChild(_refused);
        Place(messages, Control.LayoutPreset.CenterBottom, Control.GrowDirection.Both, Control.GrowDirection.Begin, new Vector2(0, -24));
        root.AddChild(messages);

        _station = MakeLabel(48, Pale, HorizontalAlignment.Center);
        Place(_station, Control.LayoutPreset.CenterTop, Control.GrowDirection.Both, Control.GrowDirection.End, new Vector2(0, 24));
        root.AddChild(_station);

        _help = new PanelContainer();
        var helpLines = new VBoxContainer();
        helpLines.AddThemeConstantOverride("separation", 6);
        helpLines.AddChild(MakeLabel(34, Amber, HorizontalAlignment.Left, "Ovládanie"));
        foreach (string line in HelpLines)
        {
            helpLines.AddChild(MakeLabel(24, Pale, HorizontalAlignment.Left, line));
        }

        // Vnútorné odsadenie panela: 16 px zľava a sprava, 12 px zhora a zdola.
        var margin = new MarginContainer();
        margin.AddThemeConstantOverride("margin_left", 16);
        margin.AddThemeConstantOverride("margin_right", 16);
        margin.AddThemeConstantOverride("margin_top", 12);
        margin.AddThemeConstantOverride("margin_bottom", 12);
        margin.AddChild(helpLines);
        _help.AddChild(margin);
        Place(_help, Control.LayoutPreset.Center, Control.GrowDirection.Both, Control.GrowDirection.Both, Vector2.Zero);
        _help.Visible = false;
        root.AddChild(_help);
    }

    private static readonly string[] HelpLines =
    [
        "W alebo šípka hore: plyn",
        "S alebo šípka dole: brzda",
        "A a D alebo šípky doľava a doprava: volant",
        "Medzerník: ručná brzda",
        "E hore, Q dole: radenie (R, N, 1 až 5)",
        "I: štartér",
        "1 až 7: prenesie auto na stanicu, R: na poslednú stanicu",
        "C: kamera za autom alebo z kapoty, pravé tlačidlo myši: otáčanie",
        "F1: telemetria (sily a preklz kolies)",
        "F2: ladenie parametrov za jazdy",
        "F11: celá obrazovka, H: nápoveda, Esc: koniec",
    ];

    // Názov stanice sa ukáže na tri sekundy po prenesení.
    public void ShowStation(string name)
    {
        _station.Text = name;
        _stationLeft = StationSeconds;
    }

    // Nápoveda zostane, kým sa neskryje; pri štarte sa skryje sama po 12 sekundách.
    public void ShowHelp(double seconds) => _helpLeft = seconds;

    public void HideHelp() => _helpLeft = 0;

    public void ToggleHelp()
    {
        if (_helpLeft > 0)
        {
            HideHelp();
        }
        else
        {
            ShowHelp(double.PositiveInfinity);
        }
    }

    public override void _Process(double delta)
    {
        var vehicle = _car.Vehicle;
        _speed.Text = ShownNumber.Fixed(vehicle.LinearVelocity.Length * KmhPerMetrePerSecond, "F0") + " km/h";
        _gear.Text = GearText(vehicle.AcceptedGear);
        double ratio = Math.Clamp(vehicle.EngineRpm / RevScaleRpm, 0, 1);
        _revFill.AnchorTop = (float)(1 - ratio);
        _revFill.Color = vehicle.EngineRpm > RedlineRpm ? Red : Pale;

        _stall.Visible = !vehicle.EngineRunning;
        _handbrake.Visible = vehicle.Inputs.Handbrake > 0.5;

        _refusedLeft = Math.Max(0, _refusedLeft - delta);
        _refused.Visible = _refusedLeft > 0;
        _stationLeft = Math.Max(0, _stationLeft - delta);
        _station.Visible = _stationLeft > 0;
        _helpLeft = Math.Max(0, _helpLeft - delta);
        _help.Visible = _helpLeft > 0;
    }

    private void OnGearRefused(int gear)
    {
        if (gear == -1)
        {
            _refusedLeft = RefusedSeconds;
        }
    }

    private static string GearText(int gear) => gear switch
    {
        -1 => "R",
        0 => "N",
        _ => gear.ToString(CultureInfo.InvariantCulture),
    };

    private static Label MakeLabel(int fontSize, Color colour, HorizontalAlignment alignment, string text = "")
    {
        var label = new Label { Text = text, HorizontalAlignment = alignment };
        label.AddThemeFontSizeOverride("font_size", fontSize);
        label.AddThemeColorOverride("font_color", colour);
        label.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.9f));
        label.AddThemeConstantOverride("outline_size", TextOutline);
        return label;
    }

    // Ukotvenie k bodu okna (preset) s odsadením v pixeloch; obsah rastie od kotvy v smere grow, takže zostane v okne.
    private static void Place(Control control, Control.LayoutPreset preset, Control.GrowDirection horizontal, Control.GrowDirection vertical, Vector2 offset)
    {
        control.SetAnchorsPreset(preset);
        control.GrowHorizontal = horizontal;
        control.GrowVertical = vertical;
        control.OffsetLeft = offset.X;
        control.OffsetRight = offset.X;
        control.OffsetTop = offset.Y;
        control.OffsetBottom = offset.Y;
    }
}
