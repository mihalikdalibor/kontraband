using System;
using System.Collections;
using System.Collections.Generic;
using Godot;
using Kontraband.Physics;
using Quat = Kontraband.Physics.Quat;
using Vec3 = Kontraband.Physics.Vec3;

namespace Kontraband.Game;

// Automatická skúška bez okna: scenáre idú po sebe, povely idú cez CommandSource ako od hráča a polohu mení iba Teleport a PlaceAt.
public partial class SelfTest : Node
{
    private const double TickSeconds = 0.01;
    // Celá skúška je asi 320 s simulácie (s lesom, blatom a vyslobodením); päť ťahov navijaka naplno pridá asi 220 s, poistka 600 s má rezervu.
    private const int MaxTicks = 60000;
    private const double KilometresPerHour = 1 / 3.6;
    private const string SedanSection = TuningStore.VehicleSection;
    private const string DriverSection = TuningStore.DriverSection;
    private const string SurfaceSection = TuningStore.SurfaceSection;
    // Čelo múru je o pol hrúbky (0.3 m) pred jeho stredom; nos auta je 1.93 m pred ťažiskom.
    private const double WallFaceZ = TestTrack.WallZ + 0.3;
    private const double NoseOffset = 1.93;

    private readonly Stack<IEnumerator> _routines = new();
    private Main _main = null!;
    private DriverCommands _command;
    private int _failures;
    private int _checks;
    private int _ticks;
    private int _timingSamples;
    private double _timingSum;
    private bool _finished;

    private CarBody Car => _main.Car;

    public override void _Ready()
    {
        _main = GetParent<Main>();
        Car.CommandSource = CurrentCommand;
        _routines.Push(RunAll());
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_finished)
        {
            return;
        }

        if (Car.PhysicsMilliseconds > 0)
        {
            _timingSum += Car.PhysicsMilliseconds;
            _timingSamples++;
        }

        // Scenáre sú iterátory: každý prostý yield je hranica kroku sveta, vnorený iterátor sa spustí hneď.
        while (_routines.Count > 0)
        {
            var top = _routines.Peek();
            if (!top.MoveNext())
            {
                _routines.Pop();
            }
            else if (top.Current is IEnumerator inner)
            {
                _routines.Push(inner);
            }
            else
            {
                break;
            }
        }

        if (_routines.Count == 0)
        {
            Finish();
        }
        else if (++_ticks > MaxTicks)
        {
            Check(false, "Časový limit", $"skúška sa nedokončila ani za {MaxTicks} krokov sveta");
            Finish();
        }
    }

    private IEnumerator RunAll()
    {
        yield return DropBox();
        yield return StandStill();
        CheckKeyboard();
        CheckKeyMapping();
        CheckStationKeys();
        yield return WheelVisual();
        yield return Launch();
        yield return HitWall();
        yield return ImpactPicture();
        yield return OnRoof();
        yield return LieOnSide();
        yield return Hill();
        yield return CrossSlope();
        yield return Rollover();
        yield return DirtRoad();
        yield return ChaseView();
        yield return CameraAtSpeed();
        yield return VisitStations();
        yield return TuningSpring();
        TuningRejects();
        TuningSaveLoad();
        TuningLoadWhole();
        TuningSavedOutOfRange();
        yield return TuningFriction();
        yield return TuningCentre();
        yield return TuningCargoRejected();
        yield return PanelsUpdate();
        yield return PanelInput();
        yield return PanelSave();
        TuningGroupTitles();
        yield return ForestAndMud();
        WetlandSpread();
        UnchangedMoisture();
        WetlandDry();
        yield return WetlandEscapes();
        LookParams();
        OldLookSave();
        FogTuning();
        yield return FogPatchesTuning();
        QualityLevels();
        yield return HeadlightKey();
        yield return WindMoves();
        yield return DirtOnCar();
        UndergrowthClearance();
        GrassInTracks();
        TreesBesideRoad();
        yield return ObstaclesInGame();
        yield return Totals();
    }

    private IEnumerator DropBox()
    {
        // Rovinka: na svahu kopca by sa kváder naklonil a výška v strede by nebola nameraná na zem.
        const double x = 0;
        const double z = 100;
        double surface = _main.Ground.Sample(x, z).Height;
        var box = new RigidBody3D { Position = new Vector3((float)x, (float)surface + 2.5f, (float)z) };
        box.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = Vector3.One } });
        _main.AddChild(box);

        yield return Wait(3);

        double bottom = box.GlobalPosition.Y - 0.5 - surface;
        Check(Math.Abs(bottom) <= 0.02, "Zem", $"kváder 1 m stojí {bottom * 1000:F1} mm nad Ground.Sample v ({x}; {z}), limit ±20 mm");
        box.QueueFree();
    }

    private IEnumerator StandStill()
    {
        _command = default;
        Car.PlaceAt(Main.StartX, Main.StartZ, 0);
        var start = Car.Vehicle.Position;
        int contacts = Car.ContactTicks;

        yield return Wait(3);

        double moved = (Car.Vehicle.Position - start).Length;
        int hits = Car.ContactTicks - contacts;
        Check(moved < 0.001 && hits == 0, "Pokoj", $"za 3 s posun {moved * 1000:F3} mm (limit 1 mm), nárazy {hits} (limit 0)");
    }

    // Skúška beží bez okna so zameraním a bez stlačených kláves, takže klávesnica musí vrátiť samé nuly.
    private void CheckKeyboard()
    {
        var keys = _main.Keyboard.Read();
        bool none = keys.Throttle == 0 && keys.Brake == 0 && keys.Steer == 0 && keys.Handbrake == 0
            && !keys.ShiftUp && !keys.ShiftDown && !keys.Starter;
        Check(none, "Klávesnica: bez kláves", $"plyn {keys.Throttle}, brzda {keys.Brake}, volant {keys.Steer}, ručná {keys.Handbrake} (všetko 0)");
    }

    // Mapovanie kláves sa overuje čisto, bez okna: každá klávesa sama dá presne svoj povel a obe varianty dávajú to isté.
    private void CheckKeyMapping()
    {
        var single = new (string Name, Key Key, DriverCommands Expected)[]
        {
            ("W", Key.W, new DriverCommands { Throttle = 1 }),
            ("šípka hore", Key.Up, new DriverCommands { Throttle = 1 }),
            ("S", Key.S, new DriverCommands { Brake = 1 }),
            ("šípka dole", Key.Down, new DriverCommands { Brake = 1 }),
            ("D", Key.D, new DriverCommands { Steer = 1 }),
            ("šípka doprava", Key.Right, new DriverCommands { Steer = 1 }),
            ("A", Key.A, new DriverCommands { Steer = -1 }),
            ("šípka doľava", Key.Left, new DriverCommands { Steer = -1 }),
            ("medzerník", Key.Space, new DriverCommands { Handbrake = 1 }),
            ("E", Key.E, new DriverCommands { ShiftUp = true }),
            ("Q", Key.Q, new DriverCommands { ShiftDown = true }),
            ("I", Key.I, new DriverCommands { Starter = true }),
        };
        var wrong = new List<string>();
        foreach (var (name, key, expected) in single)
        {
            var actual = KeyboardInput.Map(pressed => pressed == key);
            if (!SameCommands(actual, expected))
            {
                wrong.Add($"{name}: {Describe(actual)}");
            }
        }

        Check(wrong.Count == 0, "Klávesy: jedna klávesa, jeden povel",
            wrong.Count == 0 ? $"všetkých {single.Length} kláves dáva správny povel" : string.Join("; ", wrong));

        var both = KeyboardInput.Map(pressed => pressed is Key.W or Key.S);
        var sides = KeyboardInput.Map(pressed => pressed is Key.A or Key.D);
        bool pedals = both.Throttle == 1 && both.Brake == 1 && sides.Steer == 0;
        Check(pedals, "Klávesy: W+S a A+D", $"W+S: plyn {both.Throttle}, brzda {both.Brake} (1 a 1); A+D: volant {sides.Steer} (0)");
    }

    // Klávesy 1 až 9 a 0 vyberajú stanice 1 až 10, ostatné klávesy nevyberajú nič.
    private void CheckStationKeys()
    {
        var expected = new (Key Key, int Index)[] { (Key.Key1, 0), (Key.Key9, 8), (Key.Key0, 9), (Key.A, -1) };
        var wrong = new List<string>();
        foreach (var (key, index) in expected)
        {
            int actual = Main.StationIndexFor(key);
            if (actual != index)
            {
                wrong.Add($"{key}: {actual} (má byť {index})");
            }
        }

        bool count = TestTrack.Stations.Count == 10;
        Check(wrong.Count == 0 && count, "Klávesy: stanice 1 až 9 a 0",
            wrong.Count == 0 && count
                ? $"klávesy 1, 9 a 0 vyberajú stanice 0, 8 a 9, A nevyberá nič; staníc je {TestTrack.Stations.Count}"
                : $"{string.Join("; ", wrong)}; staníc {TestTrack.Stations.Count} (má byť 10)");
    }

    private static bool SameCommands(DriverCommands a, DriverCommands b) =>
        a.Throttle == b.Throttle && a.Brake == b.Brake && a.Steer == b.Steer && a.Handbrake == b.Handbrake
        && a.ShiftUp == b.ShiftUp && a.ShiftDown == b.ShiftDown && a.Starter == b.Starter;

    private static string Describe(DriverCommands c) =>
        $"plyn {c.Throttle}, brzda {c.Brake}, volant {c.Steer}, ručná {c.Handbrake}, radenie hore {c.ShiftUp}, radenie dole {c.ShiftDown}, štart {c.Starter}";

    // Predné koleso pri volante 1 rad smeruje k +X (doprava); pri jazde vpred sa horný bod kolesa pohne k −Z.
    private IEnumerator WheelVisual()
    {
        _command = default;
        Car.Teleport(new Vec3(0, _main.Ground.Sample(0, 0).Height + _main.Config.BodyCgHeight, 0), Quat.Identity, 5, 1);

        yield return Wait(0.05);

        var forward = CarVisual.WheelBasis(new WheelPose(new Vec3(-0.7, 0, -1), 1, 0)) * new Vector3(0, 0, -1);
        Check(forward.X > 0.5 && forward.Z < 0, "Koleso: volant doprava", $"predný smer kolesa pri volante 1 rad ({forward.X:F2}; {forward.Y:F2}; {forward.Z:F2}), očakáva sa +X");

        var wheel = Car.GetVisualWheel(0);
        var top = CarVisual.WheelBasis(wheel) * Vector3.Up;
        Check(wheel.SpinAngle > 0 && top.Z < 0, "Koleso: otáčanie vpred", $"otočenie {wheel.SpinAngle:F2} rad, horný bod z = {top.Z:F2} (očakáva sa záporné)");
    }

    private IEnumerator Launch()
    {
        Car.PlaceAt(Main.StartX, Main.StartZ, 0);
        int contacts = Car.ContactTicks;
        var vehicle = Car.Vehicle;
        _command = new DriverCommands { Throttle = 1, ShiftUp = true };

        double time = 0;
        bool reached = false;
        for (int i = Ticks(25); i > 0 && !reached; i--)
        {
            yield return null;
            time += TickSeconds;
            _command.ShiftUp = false;
            if (vehicle.ForwardSpeed >= 100 * KilometresPerHour)
            {
                reached = true;
            }
            else if (vehicle.EngineRpm > 6000 && !vehicle.IsShifting && vehicle.AcceptedGear is >= 1 and < 5)
            {
                _command.ShiftUp = true;
            }
        }

        int hits = Car.ContactTicks - contacts;
        CheckVisual();
        string reachedText = reached ? $"{time:F2} s" : "nedosiahnuté do 25 s";
        Check(reached && time is >= 10 and <= 13, "Rozjazd 0–100 km/h", $"{reachedText} (10 až 13 s), prevod {vehicle.AcceptedGear}");
        Check(Car.MaxDeviation < 0.001 && hits == 0, "Rozjazd bez nárazu", $"MaxDeviation {Car.MaxDeviation * 1000:F3} mm (limit 1 mm), nárazy {hits} (limit 0)");
        _command = default;
    }

    // Vzhľad sa kreslí z potvrdených stavov (po náraze), a interpoluje sa medzi dvoma poslednými. Zaostáva teda
    // za jadrom najviac o dva kroky sveta: stav sa potvrdí až v ďalšom kroku, aby náraz nebol nakreslený vnútri steny.
    private void CheckVisual()
    {
        var vehicle = Car.Vehicle;
        double offset = (GodotConvert.ToCore(Car.VisualTransform.Origin) - vehicle.Position).Length;
        double limit = 2 * Math.Abs(vehicle.ForwardSpeed) * TickSeconds + 0.01;
        bool wheelsValid = true;
        for (int i = 0; i < 4; i++)
        {
            var wheel = Car.GetVisualWheel(i);
            wheelsValid &= double.IsFinite(wheel.LocalPosition.Y) && double.IsFinite(wheel.SteerAngle)
                && wheel.SpinAngle >= 0 && wheel.SpinAngle < 2 * Math.PI;
        }

        Check(offset <= limit && wheelsValid, "Vyhladený vzhľad",
            $"od jadra {offset * 1000:F1} mm (limit {limit * 1000:F1} mm: dva kroky sveta pri rýchlosti, lebo kreslí sa potvrdený stav), kolesá platné: {wheelsValid}");
    }

    private IEnumerator HitWall()
    {
        _command = default;
        double ground = _main.Ground.Sample(0, -178).Height;
        Car.Teleport(new Vec3(0, ground + _main.Config.BodyCgHeight, -178), Quat.Identity, 12, 2);
        var vehicle = Car.Vehicle;

        int seenContacts = Car.ContactTicks;
        double strongestImpact = 0;
        double maxTilt = 0;
        for (int i = Ticks(4); i > 0; i--)
        {
            yield return null;
            if (Car.ContactTicks != seenContacts)
            {
                seenContacts = Car.ContactTicks;
                strongestImpact = Math.Max(strongestImpact, Car.LastContactSpeed);
            }

            maxTilt = Math.Max(maxTilt, vehicle.TiltDegrees);
        }

        double speed = vehicle.LinearVelocity.Length;
        Check(speed < 1, "Múr: auto stojí", $"po 4 s rýchlosť {speed:F2} m/s (limit 1)");
        Check(vehicle.Position.Z > TestTrack.WallZ, "Múr: nepreniklo", $"ťažisko z = {vehicle.Position.Z:F2} (múr v {TestTrack.WallZ})");
        Check(strongestImpact >= 5, "Múr: náraz", $"najväčšia zmena rýchlosti pri nárazu {strongestImpact:F2} m/s (aspoň 5)");
        Check(maxTilt < 45, "Múr: nepreklopilo", $"najväčší náklon {maxTilt:F1}° (limit 45°)");
    }

    // Náraz do múru pri 25 m/s: nakreslený nos nesmie ísť za čelo múru o viac než 0.15 m (vzhľad sa nesmie kresliť vnútri steny).
    private IEnumerator ImpactPicture()
    {
        _command = default;
        double ground = _main.Ground.Sample(0, -178).Height;
        Car.Teleport(new Vec3(0, ground + _main.Config.BodyCgHeight, -178), Quat.Identity, 25, 0);
        int seenContacts = Car.ContactTicks;

        double deepest = double.NegativeInfinity;
        for (int i = Ticks(2); i > 0; i--)
        {
            yield return null;
            var visual = Car.VisualTransform;
            var nose = visual.Origin + visual.Basis * new Vector3(0, 0, (float)-NoseOffset);
            deepest = Math.Max(deepest, WallFaceZ - nose.Z);
        }

        int hits = Car.ContactTicks - seenContacts;
        Check(deepest <= 0.15 && hits > 0, "Náraz: nakreslený nos",
            $"najviac {deepest:F3} m za čelom múru (limit 0.15 m), nárazy {hits} (aspoň 1), rýchlosť na konci {Car.Vehicle.ForwardSpeed:F2} m/s");
    }

    private IEnumerator OnRoof()
    {
        _command = default;
        double ground = _main.Ground.Sample(0, 0).Height;
        Car.Teleport(new Vec3(0, ground + 1.6, 0), Quat.FromAxisAngle(new Vec3(0, 0, 1), 150 * Math.PI / 180), 0, 0);
        var vehicle = Car.Vehicle;

        yield return Wait(5);

        var before = vehicle.Position;
        yield return Wait(1);

        double moved = (vehicle.Position - before).Length;
        double height = vehicle.Position.Y - ground;
        Check(moved < 0.01, "Strecha: leží", $"za poslednú 1 s posun {moved * 1000:F2} mm (limit 10 mm)");
        Check(height is >= 0.3 and <= 1.3, "Strecha: výška", $"ťažisko {height:F3} m nad zemou (0.3 až 1.3)");
    }

    // Auto na boku: pustené z 1 m na rovinke (± 90° okolo pozdĺžnej osi) sa usadí a potom stojí. Keď leží na boku,
    // kolesá nesmú držať len spodok a rozkmitať ho (z prevrátenia na boku sa auto nesmie hojdať).
    private IEnumerator LieOnSide()
    {
        yield return LieOnSideRun(Math.PI / 2, "Na boku +90°");
        yield return LieOnSideRun(-Math.PI / 2, "Na boku −90°");
    }

    private IEnumerator LieOnSideRun(double roll, string name)
    {
        _command = default;
        double ground = _main.Ground.Sample(Main.StartX, Main.StartZ).Height;
        Car.Teleport(new Vec3(Main.StartX, ground + 1.0, Main.StartZ), Quat.FromAxisAngle(new Vec3(0, 0, 1), roll), 0, 0);

        yield return Wait(10);

        var start = Car.Vehicle.Position;
        var startUp = Car.Vehicle.Orientation.Rotate(Vec3.Up);
        double maxMove = 0;
        double maxTurn = 0;
        for (int i = Ticks(1); i > 0; i--)
        {
            yield return null;
            maxMove = Math.Max(maxMove, (Car.Vehicle.Position - start).Length);
            var up = Car.Vehicle.Orientation.Rotate(Vec3.Up);
            maxTurn = Math.Max(maxTurn, Math.Acos(Math.Clamp(up.Dot(startUp), -1, 1)) * 180 / Math.PI);
        }

        Check(maxMove < 0.01, $"{name}: ťažisko stojí", $"za 1 s posun {maxMove * 1000:F2} mm (limit 10 mm), náklon {WorldTilt():F1}°");
        Check(maxTurn < 0.5, $"{name}: náklon stojí", $"za 1 s zmena náklonu {maxTurn:F2}° (limit 0.5°)");
    }

    // Kopec: auto zaparkované na 20 % svahu sa najprv usadí na pružiny a pneumatiky a potom stojí;
    // s prvým prevodom na plný plyn vyjde aspoň o 2 m vyššie.
    private IEnumerator Hill()
    {
        _command = default;
        Car.PlaceAt(-60, 85, 0);
        var placed = Car.Vehicle.Position;

        yield return Wait(3);

        var settled = Car.Vehicle.Position;
        yield return Wait(5);

        CheckHold("Kopec", placed, settled);

        // Povel na radenie je jednorazový, takže ho držíme iba jeden krok a potom čakáme, kým prevodovka prevod prijme.
        _command = new DriverCommands { ShiftUp = true };
        yield return null;
        _command = default;
        for (int i = Ticks(3); i > 0 && (Car.Vehicle.AcceptedGear != 1 || Car.Vehicle.IsShifting); i--)
        {
            yield return null;
        }

        double startHeight = Car.Vehicle.Position.Y;
        _command = new DriverCommands { Throttle = 1 };
        yield return Wait(6);
        _command = default;

        double gain = Car.Vehicle.Position.Y - startHeight;
        Check(gain >= 2, "Kopec: výstup", $"za 6 s na plný plyn výška {gain:F2} m, prevod {Car.Vehicle.AcceptedGear} (aspoň 2 m)");
    }

    // Priečny svah 30 %: auto sa najprv usadí a potom stojí; náklon zodpovedá svahu (arctan 0.3 je 16.7°).
    private IEnumerator CrossSlope()
    {
        _command = default;
        Car.PlaceAt(45, 10, 0);
        var placed = Car.Vehicle.Position;

        yield return Wait(3);

        var settled = Car.Vehicle.Position;
        yield return Wait(5);

        CheckHold("Priečny svah", placed, settled);
        double tilt = WorldTilt();
        Check(tilt is >= 14 and <= 21, "Priečny svah: náklon", $"{tilt:F1}° voči vodorovnej rovine (14 až 21°)");
    }

    // Dve kontroly: celkový posun od postavenia (usadenie na pružiny) a posun po ustálení (prvé 3 s sa nemerajú).
    private void CheckHold(string place, Vec3 placed, Vec3 settled)
    {
        var position = Car.Vehicle.Position;
        double shift = (position - placed).Length;
        double drift = (position - settled).Length;
        Check(shift <= 0.05, $"{place}: sadnutie na pružiny", $"od postavenia do konca {shift * 1000:F1} mm (limit 50 mm)");
        Check(drift < 0.002, $"{place}: posun po ustálení", $"za 5 s po 3 s ustálenia {drift * 1000:F2} mm (limit 2 mm)");
    }

    // Zráz 45°: zaparkované auto na 45° svahu sa musí prevrátiť a skončiť nad terénom.
    private IEnumerator Rollover()
    {
        _command = default;
        Car.PlaceAt(79.5, -20, 0);

        double maxTilt = 0;
        for (int i = Ticks(8); i > 0; i--)
        {
            yield return null;
            maxTilt = Math.Max(maxTilt, WorldTilt());
        }

        var position = Car.Vehicle.Position;
        double above = position.Y - _main.Ground.Sample(position.X, position.Z).Height;
        Check(maxTilt > 80, "Zráz 45°: prevrátenie", $"najväčší náklon {maxTilt:F1}° (aspoň 80°)");
        Check(above > 0.2, "Zráz 45°: ťažisko", $"ťažisko {above:F2} m nad terénom na konci (aspoň 0.2 m)");
    }

    // Poľná cesta: jazda v koľaji bez kľučkovania a bez prevrátenia.
    private IEnumerator DirtRoad()
    {
        _command = default;
        double ground = _main.Ground.Sample(-20, 55).Height;
        Car.Teleport(new Vec3(-20, ground + _main.Config.BodyCgHeight, 55), Quat.Identity, 10, 2);
        var vehicle = Car.Vehicle;
        int nanBefore = Car.NanResets;

        _command = new DriverCommands { Throttle = 0.3 };
        double maxTilt = 0;
        double maxSide = 0;
        for (int i = Ticks(8); i > 0; i--)
        {
            yield return null;
            maxTilt = Math.Max(maxTilt, WorldTilt());
            maxSide = Math.Max(maxSide, Math.Abs(vehicle.Position.X + 20));
        }

        _command = default;
        Check(Car.NanResets == nanBefore, "Poľná cesta: bez NaN", $"obnovení po NaN {Car.NanResets - nanBefore} (limit 0)");
        Check(maxTilt < 20, "Poľná cesta: náklon", $"najväčší náklon {maxTilt:F1}° (limit 20°)");
        Check(maxSide < 3, "Poľná cesta: v koľaji", $"najväčšie odchýlenie od osi {maxSide:F2} m (limit 3 m)");
    }

    // Kamera za autom s hlavou 0: za autom vo vzdialenosti 4.5 až 6 m a nad terénom; na Kopci a na svahu nikdy nebližšie než 0.3 m k zemi.
    private IEnumerator ChaseView()
    {
        _command = default;
        Car.PlaceAt(Main.StartX, Main.StartZ, 0);

        yield return Wait(3);

        var car = Car.VisualTransform.Origin;
        var camera = _main.Camera.GlobalPosition;
        double distance = (camera - car).Length();
        Check(
            camera.Z > car.Z && distance is >= 4.5 and <= 6 && CameraAboveGround() > 0,
            "Kamera: za autom",
            $"vzdialenosť {distance:F2} m (4.5 až 6), z kamery {camera.Z:F2} a auta {car.Z:F2} (kamera má mať väčšie z), nad terénom {CameraAboveGround():F2} m");

        yield return CameraAbove("Kamera: Kopec", -60, 110);
        yield return CameraAbove("Kamera: svah", -60, 85);
    }

    private IEnumerator CameraAbove(string name, double x, double z)
    {
        Car.PlaceAt(x, z, 0);
        double lowest = double.PositiveInfinity;
        for (int i = Ticks(3); i > 0; i--)
        {
            yield return null;
            lowest = Math.Min(lowest, CameraAboveGround());
        }

        Check(lowest >= 0.3, name, $"najmenší odstup kamery od terénu {lowest:F2} m (aspoň 0.3 m)");
    }

    // Kamera pri rýchlej jazde: pohľad ostáva vpred a sklon sa nemení (predtým sa bod pozeral za auto a kamera klesala).
    // Cúvanie pri 15 m/s overuje len to, že kamera zostáva nad terénom.
    private IEnumerator CameraAtSpeed()
    {
        const double x = Main.StartX;
        double ground = _main.Ground.Sample(x, 60).Height;
        _command = new DriverCommands { Throttle = 1 };
        Car.Teleport(new Vec3(x, ground + _main.Config.BodyCgHeight, 60), Quat.Identity, 50, 5);
        _main.Camera.Snap();
        yield return null;

        double worstDot = 1;
        double lowestPitch = double.PositiveInfinity;
        double highestPitch = double.NegativeInfinity;
        for (int i = Ticks(2.5); i > 0; i--)
        {
            yield return null;
            var view = -_main.Camera.GlobalTransform.Basis.Z;
            var travel = GodotConvert.ToGodot(Car.Vehicle.LinearVelocity).Normalized();
            worstDot = Math.Min(worstDot, view.Dot(travel));
            double pitch = Math.Asin(Math.Clamp(view.Y, -1, 1)) * 180 / Math.PI;
            lowestPitch = Math.Min(lowestPitch, pitch);
            highestPitch = Math.Max(highestPitch, pitch);
        }

        Check(worstDot > 0.8 && lowestPitch >= -30 && highestPitch <= -5, "Kamera pri 50 m/s: pohľad vpred",
            $"najmenší súčin so smerom jazdy {worstDot:F3} (aspoň 0.8), sklon od {lowestPitch:F1}° do {highestPitch:F1}° (medzi −30° a −5°), rýchlosť na konci {Car.Vehicle.ForwardSpeed:F1} m/s");

        _command = new DriverCommands { Throttle = 1 };
        Car.Teleport(new Vec3(x, ground + _main.Config.BodyCgHeight, 0), Quat.Identity, -15, -1);
        _main.Camera.Snap();
        yield return null;

        double lowestClearance = double.PositiveInfinity;
        for (int i = Ticks(2.5); i > 0; i--)
        {
            yield return null;
            lowestClearance = Math.Min(lowestClearance, CameraAboveGround());
        }

        _command = default;
        Check(lowestClearance >= 0.3, "Kamera pri cúvaní 15 m/s", $"najmenší odstup kamery od terénu {lowestClearance:F2} m (aspoň 0.3 m), rýchlosť na konci {Car.Vehicle.ForwardSpeed:F1} m/s");
    }

    private double CameraAboveGround()
    {
        var camera = _main.Camera.GlobalPosition;
        return camera.Y - _main.Ground.Sample(camera.X, camera.Z).Height;
    }

    // Každá stanica: po 2 s bez povelov auto stojí rovno a ťažisko je v bežnej výške nad terénom.
    private IEnumerator VisitStations()
    {
        foreach (var station in TestTrack.Stations)
        {
            _command = default;
            Car.PlaceAt(station.X, station.Z, station.Heading);

            yield return Wait(2);

            double tilt = WorldTilt();
            var position = Car.Vehicle.Position;
            double above = position.Y - _main.Ground.Sample(position.X, position.Z).Height;
            Check(
                tilt < 25 && above is >= 0.4 and <= 0.7,
                $"Stanica {station.Name}",
                $"náklon {tilt:F1}° (limit 25°), ťažisko {above:F2} m nad terénom (0.4 až 0.7 m)");
        }
    }

    // Ladenie: na svahu sa pružina prejaví v zaborení predných kolies; ResetAll vráti pôvodné zaborenie.
    private IEnumerator TuningSpring()
    {
        _command = default;
        Car.PlaceAt(-60, 85, 0);
        yield return Wait(4);
        double before = FrontTravel();

        string? error = Tuning.Set(SedanSection, "susp.springFront", 8850);
        yield return Wait(2);
        double changed = FrontTravel();
        Check(error is null && Math.Abs(changed - before) > 0.005, "Ladenie: pružina mení auto",
            $"predné zaborenie {before * 1000:F1} mm pred zmenou, {changed * 1000:F1} mm po 2 s (rozdiel aspoň 5 mm), chyba: {error ?? "žiadna"}");

        Tuning.ResetAll();
        yield return Wait(4);
        double restored = FrontTravel();
        Check(Math.Abs(restored - before) < 0.001, "Ladenie: návrat", $"zaborenie po obnovení {restored * 1000:F2} mm, pred zmenou {before * 1000:F2} mm (limit 1 mm)");
    }

    // Zlá hodnota sa odmietne s hláškou a pôvodná hodnota v ladení aj v aute ostane.
    private void TuningRejects()
    {
        var entry = Tuning.Find(SedanSection, "clutch.maxTorque");
        double configBefore = Tuning.Config.ClutchMaxTorque;
        string? error = Tuning.Set(SedanSection, "clutch.maxTorque", -1);
        Check(error is not null && error.Contains("clutch.maxTorque") && entry.Value == entry.Original && Tuning.Config.ClutchMaxTorque == configBefore,
            "Ladenie: zlá hodnota odmietnutá", $"hláška \"{error}\", hodnota {entry.Value:F0} (má zostať {entry.Original:F0})");

        var fov = Tuning.Find(DriverSection, "camera.fov");
        string? fovError = Tuning.Set(DriverSection, "camera.fov", 150);
        Check(fovError is not null && fovError.Contains("30 až 120") && fov.Value == fov.Original, "Ladenie: rozsah zorného uhla",
            $"hláška \"{fovError}\" (má uviesť 30 až 120), hodnota {fov.Value:F0} (má zostať {fov.Original:F0})");

        var cargo = Tuning.Find(SedanSection, "mass.cargo");
        string? cargoError = Tuning.Set(SedanSection, "mass.cargo", 1e13);
        Check(cargoError is not null && cargoError.Contains("hmotnosť nákladu: povolené je 0 až 1000") && cargo.Value == cargo.Original,
            "Ladenie: náklad mimo rozsahu", $"hláška \"{cargoError}\" (má uviesť 0 až 1000), hodnota {cargo.Value:R} (má zostať {cargo.Original:R})");

        var idle = Tuning.Find(SedanSection, "engine.idleRpm");
        string? idleError = Tuning.Set(SedanSection, "engine.idleRpm", 99999);
        Check(idleError is not null && idleError.Contains("engine.idleRpm") && idle.Value == idle.Original, "Ladenie: otáčky mimo rozsahu",
            $"hláška \"{idleError}\", hodnota {idle.Value:R} (má zostať {idle.Original:R})");

        string? cargoAccepted = Tuning.Set(SedanSection, "mass.cargo", 300);
        Check(cargoAccepted is null && cargo.Value == 300, "Ladenie: náklad 300 kg prijatý",
            $"hláška \"{cargoAccepted}\", hodnota {cargo.Value:R} (má byť 300)");

        Tuning.ResetAll();
        Check(Tuning.ChangedCount == 0, "Ladenie: po obnovení žiadna zmena", $"zmenených {Tuning.ChangedCount} (má byť 0)");
    }

    // Náklad 1e13 kg by auto prepadol cez zem; odmietnutá hodnota ho nechá stáť na mieste.
    private IEnumerator TuningCargoRejected()
    {
        _command = default;
        Car.PlaceAt(Main.StartX, Main.StartZ, 0);
        yield return Wait(3);

        double ground = _main.Ground.Sample(Main.StartX, Main.StartZ).Height;
        string? error = Tuning.Set(SedanSection, "mass.cargo", 1e13);
        yield return Wait(3);

        double above = Car.Vehicle.Position.Y - ground;
        Check(error is not null && above is >= 0.4 and <= 0.7 && Tuning.Config.MassCargo == 0, "Ladenie: náklad 1e13 kg, auto na zemi",
            $"ťažisko {above:F2} m nad terénom (0.4 až 0.7 m), náklad {Tuning.Config.MassCargo:R} kg (má byť 0), chyba: {error ?? "žiadna"}");

        Tuning.ResetAll();
        yield return Wait(1);
    }

    // Uložený náklad 1e13 kg sa pri načítaní preskočí s hlásením; náklad ostane 0.
    private void TuningSavedOutOfRange()
    {
        var store = Tuning;
        var cargo = store.Find(SedanSection, "mass.cargo");
        var file = Godot.FileAccess.Open(store.SavePath!, Godot.FileAccess.ModeFlags.Write);
        file.StoreString("{ \"sedan14\": { \"mass.cargo\": 1e13 } }");
        file.Close();
        bool loaded = store.Load();
        Check(loaded && cargo.Value == 0 && store.StatusIsError && store.Status.EndsWith("preskočené: 1.", StringComparison.Ordinal),
            "Ladenie: uložený náklad mimo rozsahu", $"načítané {loaded}, náklad {cargo.Value:R} kg (má byť 0), stav: {store.Status}");

        store.DeleteSaved();
    }

    // Uloženie zapíše zmenenú hodnotu a načítanie ju vráti; poškodený súbor dá iba varovanie a nechá pôvodné hodnoty.
    private void TuningSaveLoad()
    {
        var store = Tuning;
        var entry = store.Find(SedanSection, "susp.springRear");
        double original = entry.Original;
        double changedValue = original + 400;
        store.Set(SedanSection, "susp.springRear", changedValue);
        bool saved = store.Save();
        store.Set(SedanSection, "susp.springRear", original);
        bool loaded = store.Load();
        Check(saved && loaded && entry.Value == changedValue, "Ladenie: uloženie a načítanie",
            $"uložené {saved}, načítané {loaded}, hodnota {entry.Value:F0} (má byť {changedValue:F0})");

        var file = Godot.FileAccess.Open(store.SavePath!, Godot.FileAccess.ModeFlags.Write);
        file.StoreString("{ toto nie je JSON");
        file.Close();
        store.Set(SedanSection, "susp.springRear", original);
        bool damagedLoaded = store.Load();
        Check(!damagedLoaded && entry.Value == original, "Ladenie: poškodený súbor",
            $"načítané {damagedLoaded} (má byť false), hodnota {entry.Value:F0} (má byť {original:F0}), stav: {store.Status}");

        store.DeleteSaved();
        Check(!Godot.FileAccess.FileExists(store.SavePath!), "Ladenie: testovací súbor zmazaný", store.SavePath!);
    }

    // Celý súbor sa načíta naraz: nezavesená hmotnosť 12 kg platí len s tlmením 1500, takže po jednej hodnote by sa odmietla.
    // Tlmenie dorazu sa pri overovaní počíta × susp.stopReboundRatio (2), preto 1500 zodpovedá pôvodným 3000 × 1.
    private void TuningLoadWhole()
    {
        var store = Tuning;
        var damping = store.Find(SedanSection, "susp.stopDamping");
        var unsprung = store.Find(SedanSection, "wheel.unsprungFront");
        // Predpoklad: 12 kg s pôvodným tlmením sa odmietne a hodnota ostane; inak by test prešiel z iného dôvodu.
        bool premiseHolds = store.Set(SedanSection, "wheel.unsprungFront", 12) is not null && unsprung.Value == unsprung.Original;
        bool set = store.Set(SedanSection, "susp.stopDamping", 1500) is null
            && store.Set(SedanSection, "wheel.unsprungFront", 12) is null;
        bool saved = store.Save();
        // Najprv nezavesená hmotnosť, potom tlmenie, aby ani návrat na pôvodné hodnoty nebol odmietnutý.
        store.Set(SedanSection, "wheel.unsprungFront", unsprung.Original);
        store.Set(SedanSection, "susp.stopDamping", damping.Original);
        bool loaded = store.Load();
        Check(premiseHolds && set && saved && loaded && damping.Value == 1500 && unsprung.Value == 12 && store.Status.EndsWith("preskočené: 0."),
            "Ladenie: načítanie celého súboru",
            $"predpoklad (12 kg s pôvodným tlmením odmietnuté) {premiseHolds}, nastavené {set}, uložené {saved}, načítané {loaded}, tlmenie {damping.Value:F0} (má byť 1500), nezavesená hmotnosť {unsprung.Value:F0} (má byť 12), stav: {store.Status}");
        store.ResetAll();
    }

    // Asfalt s trením 0.3 namiesto 1.0: brzdná dráha z 15 m/s musí byť aspoň 1.8-krát dlhšia.
    private IEnumerator TuningFriction()
    {
        yield return BrakeFromFifteen();
        double normal = _brakeDistance;

        Tuning.Set(SurfaceSection, "asphalt.friction", 0.3);
        yield return Wait(0.05);
        yield return BrakeFromFifteen();
        double slick = _brakeDistance;

        Tuning.ResetAll();
        yield return Wait(0.05);
        Check(normal > 5 && slick >= 1.8 * normal, "Ladenie: trenie asfaltu",
            $"brzdná dráha z 15 m/s {normal:F1} m pri trení 1.0, {slick:F1} m pri 0.3 (aspoň 1.8-násobok)");
    }

    private double _brakeDistance;

    private IEnumerator BrakeFromFifteen()
    {
        double ground = _main.Ground.Sample(0, 150).Height;
        Car.Teleport(new Vec3(0, ground + _main.Config.BodyCgHeight, 150), Quat.Identity, 15, 1);
        var start = Car.Vehicle.Position;
        _command = new DriverCommands { Brake = 1 };
        for (int i = Ticks(30); i > 0 && Car.Vehicle.ForwardSpeed > 0.1; i--)
        {
            yield return null;
        }

        _command = default;
        var stop = Car.Vehicle.Position;
        _brakeDistance = Math.Sqrt((stop.X - start.X) * (stop.X - start.X) + (stop.Z - start.Z) * (stop.Z - start.Z));
    }

    // Ťažisko o 7 cm vyššie pri stojacom aute: nesmie vzniknúť náraz a auto ostane na zemi.
    private IEnumerator TuningCentre()
    {
        _command = default;
        Car.PlaceAt(Main.StartX, Main.StartZ, 0);
        yield return Wait(3);

        double ground = _main.Ground.Sample(Main.StartX, Main.StartZ).Height;
        int contacts = Car.ContactTicks;
        string? error = Tuning.Set(SedanSection, "body.cgHeight", 0.60);
        yield return Wait(2);

        int hits = Car.ContactTicks - contacts;
        double above = Car.Vehicle.Position.Y - ground;
        Check(error is null && hits == 0 && Math.Abs(above - 0.60) < 0.05, "Ladenie: ťažisko",
            $"nárazy {hits} (limit 0), ťažisko {above:F3} m nad terénom (0.55 až 0.65), chyba: {error ?? "žiadna"}");

        Tuning.ResetAll();
        yield return Wait(1);
    }

    // Oba panely sa zobrazia a aktualizujú bez chýb: telemetria aspoň 15-krát za sekundu a riadok ladenia ukáže zmenu z kódu.
    private IEnumerator PanelsUpdate()
    {
        _main.Telemetry.Visible = true;
        _main.TuningPanel.Visible = true;
        int telemetryBefore = _main.Telemetry.Updates;
        int framesBefore = _main.TuningPanel.FrameCount;
        yield return Wait(1);

        int telemetry = _main.Telemetry.Updates - telemetryBefore;
        int frames = _main.TuningPanel.FrameCount - framesBefore;
        int rows = _main.TuningPanel.RowCount;
        Check(telemetry >= 15 && frames >= 15 && rows == Tuning.Entries.Count, "Panely: aktualizácia",
            $"telemetria {telemetry} obnovení za 1 s (aspoň 15), ladenie {frames} snímok (aspoň 15), riadkov {rows} z {Tuning.Entries.Count}");

        Tuning.Set(DriverSection, "camera.distance", 5.5);
        yield return Wait(0.1);
        double? shown = _main.TuningPanel.ShownValue("camera.distance");
        Check(shown is not null && Math.Abs(shown.Value - 5.5) < 1e-9, "Panely: riadok sleduje zmenu",
            $"riadok ukazuje {shown?.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) ?? "nič"}, hodnota v ladení 5.5");

        Tuning.ResetAll();
        yield return Wait(0.1);
        _main.Telemetry.Visible = false;
        _main.TuningPanel.Visible = false;
    }

    // Vstup z riadka ladenia ako od hráča: čiarka sa berie ako desatinná bodka, text, ktorý nie je číslo, sa odmietne
    // s hláškou a pri zameraní bez písania ostane hodnota bit po bite rovnaká ako pôvodná.
    private IEnumerator PanelInput()
    {
        var panel = _main.TuningPanel;
        panel.Visible = true;
        Tuning.ResetAll();
        yield return null;

        var rearBrake = Tuning.Find(SedanSection, "brake.rearRatio");
        var rearBrakeField = panel.EditorFor("brake.rearRatio")!;
        rearBrakeField.GrabFocus();
        yield return null;
        bool focused = rearBrakeField.HasFocus();
        rearBrakeField.Text = "0,3";
        rearBrakeField.EmitSignal(LineEdit.SignalName.TextSubmitted, "0,3");
        yield return null;
        string shownText = rearBrakeField.Text;
        Check(focused && rearBrake.Value == 0.3 && shownText == "0,3", "Panel: čiarka a Enter",
            $"zameranie {focused}, hodnota {rearBrake.Value:F3} po zápise „0,3“ (má byť 0,3), text poľa „{shownText}“ (má byť „0,3“)");

        rearBrakeField.Text = "abc";
        rearBrakeField.EmitSignal(LineEdit.SignalName.TextSubmitted, "abc");
        yield return null;
        Check(rearBrake.Value == 0.3 && Tuning.StatusIsError && Tuning.Status.Contains("„abc“ nie je číslo", StringComparison.Ordinal),
            "Panel: text, ktorý nie je číslo", $"hodnota {rearBrake.Value:F3} (má ostať 0.3), hlásenie: {Tuning.Status}");

        Tuning.ResetAll();
        var ratio = Tuning.Find(SedanSection, "gearbox.ratio1");
        var ratioEditor = panel.EditorFor("gearbox.ratio1")!;
        ratioEditor.GrabFocus();
        yield return null;
        bool ratioFocused = ratioEditor.HasFocus();
        ratioEditor.ReleaseFocus();
        yield return null;
        bool same = BitConverter.DoubleToInt64Bits(ratio.Value) == BitConverter.DoubleToInt64Bits(ratio.Original);
        Check(ratioFocused && same && Tuning.ChangedCount == 0, "Panel: zameranie bez písania",
            $"zameranie {ratioFocused}, hodnota {ratio.Value:R} (pôvodná {ratio.Original:R}, bitovo rovnaká: {same}), zmenených {Tuning.ChangedCount} (má byť 0)");

        Tuning.ResetAll();
        yield return null;
        panel.Visible = false;
    }

    // Uložiť potvrdí rozpísaný text v poli bez Enteru: 120 sa uloží, text, ktorý nie je číslo, uloženie zastaví a súbor ostane.
    private IEnumerator PanelSave()
    {
        var panel = _main.TuningPanel;
        panel.Visible = true;
        Tuning.ResetAll();
        yield return null;

        var cargo = Tuning.Find(SedanSection, "mass.cargo");
        var editor = panel.EditorFor("mass.cargo")!;
        editor.GrabFocus();
        yield return null;
        bool focused = editor.HasFocus();
        editor.Text = "120";
        panel.SaveButton.EmitSignal(BaseButton.SignalName.Pressed);
        yield return null;
        double? saved = SavedValue(SedanSection, "mass.cargo");
        Check(focused && saved == 120 && cargo.Value == 120, "Panel: uložiť potvrdí rozpísaný text",
            $"zameranie {focused}, uložená hodnota {saved?.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) ?? "nič"} (má byť 120), hodnota {cargo.Value:R}");

        string before = Godot.FileAccess.GetFileAsString(Tuning.SavePath!);
        editor.GrabFocus();
        yield return null;
        editor.Text = "abc";
        panel.SaveButton.EmitSignal(BaseButton.SignalName.Pressed);
        yield return null;
        string after = Godot.FileAccess.GetFileAsString(Tuning.SavePath!);
        Check(Tuning.StatusIsError && Tuning.Status.Contains("„abc“ nie je číslo", StringComparison.Ordinal) && after == before && cargo.Value == 120,
            "Panel: uložiť zamietne text, ktorý nie je číslo", $"hlásenie: {Tuning.Status}, súbor {(after == before ? "nezmenený" : "zmenený")}, hodnota {cargo.Value:R} (má byť 120)");

        Tuning.ResetAll();
        yield return null;
        panel.Visible = false;
    }

    // Hodnota z uloženého testovacieho súboru, alebo null, ak súbor nie je alebo taký zápis v ňom nie je.
    private double? SavedValue(string section, string key)
    {
        string path = Tuning.SavePath!;
        if (!Godot.FileAccess.FileExists(path))
        {
            return null;
        }

        using var document = System.Text.Json.JsonDocument.Parse(Godot.FileAccess.GetFileAsString(path));
        return document.RootElement.TryGetProperty(section, out var values) && values.TryGetProperty(key, out var value)
            ? value.GetDouble()
            : null;
    }

    private TuningStore Tuning => _main.Tuning;

    private double FrontTravel() =>
        (Car.Vehicle.GetWheel(0).SuspensionTravel + Car.Vehicle.GetWheel(1).SuspensionTravel) / 2;

    private IEnumerator Totals()
    {
        double mean = _timingSamples > 0 ? _timingSum / _timingSamples : double.NaN;
        Check(Car.NanResets == 0, "NaN", $"obnovení po NaN {Car.NanResets} (limit 0)");
        Check(mean < 1.0, "Čas fyziky", $"priemer {mean:F3} ms na krok sveta (limit 1 ms)");
        yield break;
    }

    // Náklon karosérie voči vodorovnej rovine; Vehicle.TiltDegrees meria voči zemi pod autom.
    private double WorldTilt()
    {
        var up = Car.Vehicle.Orientation.Rotate(Vec3.Up);
        return Math.Acos(Math.Clamp(up.Y, -1, 1)) * 180 / Math.PI;
    }

    private static IEnumerator Wait(double seconds)
    {
        for (int i = Ticks(seconds); i > 0; i--)
        {
            yield return null;
        }
    }

    private void Check(bool passed, string name, string detail)
    {
        _checks++;
        if (!passed)
        {
            _failures++;
        }

        GD.Print($"{(passed ? "PASS" : "FAIL")}  {name}: {detail}");
    }

    private void Finish()
    {
        _finished = true;
        _main.Tuning.DeleteSaved();
        GD.Print(_failures == 0
            ? $"SELFTEST PASS ({_checks} kontrol)"
            : $"SELFTEST FAIL ({_failures} z {_checks} kontrol zlyhalo)");
        GetTree().Quit(_failures == 0 ? 0 : 1);
    }

    private static int Ticks(double seconds) => (int)Math.Round(seconds / TickSeconds);
}
