using System;
using System.Collections;
using System.Linq;
using Kontraband.Physics;

namespace Kontraband.Game;

// Skúšky lesa a blata: státie v lese, koľaje, zapadnutie, navijak, tenký strom, tlak, náraz do stromu, lúka a vyslobodenie.
public partial class SelfTest
{
    // Stanice v poradí TestTrack.Stations (stanica 8, 9 a 10).
    private const int ForestRoadStation = 7;
    private const int MeadowStation = 8;
    private const int MudHoleStation = 9;
    // Koľaj sa hľadá 4 m pred stanicou a 0.7 m doľava od osi; najhlbšie miesto sa hľadá v štvorci ±0.15 m po 5 cm.
    private const double RutAhead = 4;
    private const double RutOffset = 0.7;
    private const double RutDeepening = 0.01;
    private const double RutSearch = 0.15;
    private const double RutSearchStep = 0.05;
    // Prekreslenie terénu po jazde a časy scenárov (s).
    private const double RedrawSeconds = 1;
    private const double WinchSeconds = 20;
    private const double ThinTreeSeconds = 10;
    private const double ThinTreeStrength = 300;
    // Kliknutie na strom pripne navijak najviac do tohto počtu krokov sveta.
    private const int ClickTicks = 5;
    // Náraz: auto začína 6 m východne od stromu, pás na východ je 8 m dlhý a 1.5 m široký.
    private const double ImpactStart = 6;
    private const double ImpactRunway = 8;
    private const double ImpactCorridor = 0.75;
    private const double ImpactMinRadius = 0.12;
    private const double ImpactMaxSlope = 0.15;
    private const double ImpactSpeed = 10;
    private const int ImpactGear = 2;
    // Tlak v pneumatikách (bar) a rýchlosť (m/s), pri ktorej sa zmena odmietne.
    private const double PressureHigh = 2.2;
    private const double PressureLow = 0.8;
    private const double PressureSpeed = 5;
    // Strom na ťah je v pásme od MinRopeLength + 0.5 m až po dosah navijaka.
    private const double PullMargin = 0.5;
    // Vyslobodenie nižším tlakom: uviaznutie je rýchlosť pod 0.3 m/s celú 1 s (najviac 20 s); spiatočka trvá 12 s na plyn 0.6.
    private const double RoadStartZ = 161;
    private const double ReverseThrottle = 0.6;
    private const double ReverseSeconds = 12;
    private const double StuckSpeed = 0.3;
    private const double StuckSeconds = 1;
    private const double StuckMaxSeconds = 20;
    private const double StuckMaxShift = 2;
    private const double EscapeMinShift = 4;
    // Vyslobodenie navijakom: najviac 5 ťahov; lano sa navíja v neutráli, kým je dlhšie než 1 m, a skracuje sa aspoň 2 cm za 3 s
    // (najviac 45 s). Strom je 1.6 až 4.98 m od predného háku a aspoň 0.8 m vpredu; volant vedie k osi cesty z bodu 3 m vpredu.
    private const int EscapeTrees = 5;
    private const double RopeEnd = 1;
    private const double PullMinDistance = RopeEnd + 0.6;
    private const double PullMaxDistance = 4.98;
    private const double PullMinAhead = 0.8;
    private const double PullSideCost = 1;
    private const double TreeReach = 35;
    private const double StallSeconds = 3;
    private const double StallRope = 0.02;
    private const double WindMaxSeconds = 45;
    private const double SteerLookAhead = 3;
    // Koniec jamy je 2 m pred koncom úseku. Keď je ťažisko najviac 1 m pred koncom, ide 6 s vpred na plyn 0.4;
    // von z jamy je 1 m za koncom.
    private const double HoleExitMargin = 2;
    private const double NearExit = 1;
    private const double DriveOutSeconds = 6;
    private const double DriveOutThrottle = 0.4;

    // Čas fyziky v blate: súčet a počet vzoriek scenárov 2 a 3.
    private double _mudSum;
    private int _mudCount;
    // Čakanie na prekreslenie: počet krokov (výstup z WaitForRedraw).
    private int _redrawTicks;
    // Výstup z DriveUntilStuck: auto uviazlo a čas jazdy do uviaznutia (s).
    private bool _stuck;
    private double _stuckSeconds;
    // Najväčšia vzdialenosť od miesta začiatku jazdy (DriveAway) a či sa volant vedie k osi cesty (RoadSteer).
    private double _farthest;
    private bool _steerToRoad;

    private IEnumerator ForestAndMud()
    {
        FlattenForest();
        yield return ForestStanding();
        yield return MudRut();
        yield return MudSinking();
        yield return WinchPull();
        yield return ThinTree();
        yield return WinchClick();
        yield return TyreSinkage();
        yield return TreeImpact();
        yield return MeadowDrive();
        yield return EscapeLowPressure();
        yield return EscapeWinch();
        double mean = _mudCount > 0 ? _mudSum / _mudCount : double.NaN;
        Check(mean < 1.0, "Čas fyziky v blate", $"priemer {mean:F3} ms na krok sveta počas scenárov 2 a 3 (limit 1 ms)");
        FlattenForest();
        _command = default;
    }

    // Zem sa vráti k pôvodnému tvaru ako pri F5: odháka navijak, zvalené stromy sa postavia a koľaje lesnej cesty sa vyryjú znova.
    private void FlattenForest() => _main.FlattenTerrain();

    // Les: auto na staniciach 8, 9 a 10 po 3 s ustálenia za ďalšie 3 s neposunie viac než 5 mm.
    private IEnumerator ForestStanding()
    {
        foreach (int index in new[] { ForestRoadStation, MeadowStation, MudHoleStation })
        {
            var station = TestTrack.Stations[index];
            _command = default;
            Car.PlaceAt(station.X, station.Z, station.Heading);
            yield return Wait(3);

            var settled = Car.Vehicle.Position;
            yield return Wait(3);

            double moved = (Car.Vehicle.Position - settled).Length;
            Check(moved < 0.005, $"Les: státie {station.Name}", $"za 3 s po ustálení posun {moved * 1000:F2} mm (limit 5 mm)");
        }
    }

    // Koľaje: stanica 8, plyn 0.6 v prvom prevode 8 s. Auto prejde aspoň 8 m, ľavá koľaj 4 m pred stanicou sa prehĺbi
    // aspoň o 1 cm a terén sa prekreslí do 1 s.
    private IEnumerator MudRut()
    {
        var station = TestTrack.Stations[ForestRoadStation];
        double heading = station.Heading;
        var timing = TimingMark();
        int redrawnBefore = _main.Terrain.RedrawnChunks;
        Car.PlaceAt(station.X, station.Z, heading);
        yield return ShiftToGear(1);

        double zAhead = station.Z - RutAhead * Math.Cos(heading);
        var rut = LeftRutAt(zAhead);
        double rutBefore = DeepestAround(rut.X, rut.Z);

        var last = Car.Vehicle.Position;
        double path = 0;
        int maxPending = 0;
        _command = new DriverCommands { Throttle = 0.6 };
        for (int i = Ticks(8); i > 0; i--)
        {
            yield return null;
            path += (Car.Vehicle.Position - last).Length;
            last = Car.Vehicle.Position;
            maxPending = Math.Max(maxPending, _main.Terrain.PendingChunks);
        }

        _command = default;
        double rutAfter = DeepestAround(rut.X, rut.Z);
        yield return WaitForRedraw();

        AddMudTiming(timing);
        int pending = _main.Terrain.PendingChunks;
        int redrawn = _main.Terrain.RedrawnChunks - redrawnBefore;
        Check(path >= 8, "Koľaj: prejazd", $"prejdených {path:F2} m (aspoň 8 m)");
        Check(rutAfter <= rutBefore - RutDeepening, "Koľaj: hlbšia stopa",
            $"najhlbšie pod ľavou koľajou 4 m pred stanicou {rutBefore * 1000:F1} mm pred jazdou, {rutAfter * 1000:F1} mm po nej (aspoň 10 mm hlbšie)");
        Check(redrawn > 0 && pending == 0, "Koľaj: prekreslenie do 1 s",
            $"prekreslených blokov od začiatku jazdy {redrawn} (aspoň 1), najviac čakajúcich počas jazdy {maxPending}; čakajúcich {pending} po {_redrawTicks * TickSeconds:F2} s (0 do 1 s)");
    }

    // Zapadnutie: stanica 10, plný plyn 12 s v prvom prevode. Auto sa zastaví pod 0.3 m/s, predné koleso sa zaboří
    // nad 12 cm a Jolt ho nezasiahne.
    private IEnumerator MudSinking()
    {
        var station = TestTrack.Stations[MudHoleStation];
        var timing = TimingMark();
        Car.PlaceAt(station.X, station.Z, station.Heading);
        yield return ShiftToGear(1);

        int contacts = Car.ContactTicks;
        _command = new DriverCommands { Throttle = 1 };
        yield return Wait(12);
        _command = default;
        AddMudTiming(timing);

        double speed = Car.Vehicle.LinearVelocity.Length;
        double sinkage = Math.Max(Car.Vehicle.GetWheel(0).Sinkage, Car.Vehicle.GetWheel(1).Sinkage);
        int hits = Car.ContactTicks - contacts;
        Check(speed < 0.3, "Zapadnutie: zastavenie", $"rýchlosť {speed:F2} m/s po 12 s na plný plyn (limit 0.3 m/s)");
        Check(sinkage > 0.12, "Zapadnutie: zaborenie predného kolesa", $"zaborenie {sinkage * 100:F1} cm (aspoň 12 cm)");
        Check(hits == 0, "Zapadnutie: bez nárazu", $"nárazy {hits} (limit 0)");
    }

    // Navijak: hneď po zapadnutí, v neutráli a bez prenesenia auta. Lano sa pripne k stromu v dosahu a 20 s navíja;
    // ťah ostane pod najväčším ťahom navijaka. Strom nad dosahom hra odmietne a ohlási to.
    private IEnumerator WinchPull()
    {
        _command = default;
        yield return ShiftToGear(0);
        Check(Car.Vehicle.AcceptedGear == 0, "Navijak: neutrál", $"prevod {Car.Vehicle.AcceptedGear} (má byť 0)");

        int? tree = BestPullTree(out double angle);
        Check(tree is not null, "Navijak: strom v dosahu", tree is { } found
            ? $"strom {found}, lano {angle:F0}° od osi auta, vzdialenosť {PullDistance(found):F2} m"
            : $"žiadny stojaci strom v pásme {Winch.MinRopeLength + PullMargin:F1} až {_main.Config.WinchRange:F0} m od hákov");
        if (tree is not { } index)
        {
            yield break;
        }

        bool attached = _main.Winch.TryAttach(index);
        Check(attached, "Navijak: pripnutie", $"pripnutie na strom {index} {attached} (má byť true)");

        var pulledFrom = Car.Vehicle.Position;
        var hookFrom = Car.Vehicle.Winch.HookPosition(Car.Vehicle.Winch.AtFront);
        var forwardFrom = Car.Vehicle.Orientation.Rotate(new Vec3(0, 0, -1));
        double ropeFrom = Car.Vehicle.Winch.RopeLength;
        double maxTension = 0;
        for (int i = Ticks(WinchSeconds); i > 0; i--)
        {
            yield return null;
            maxTension = Math.Max(maxTension, Car.Vehicle.Winch.Tension);
        }

        double moved = (Car.Vehicle.Position - pulledFrom).Length;
        double hookMoved = (Car.Vehicle.Winch.HookPosition(Car.Vehicle.Winch.AtFront) - hookFrom).Length;
        var forwardTo = Car.Vehicle.Orientation.Rotate(new Vec3(0, 0, -1));
        double turned = Math.Acos(Math.Clamp(forwardFrom.Dot(forwardTo), -1, 1)) * 180 / Math.PI;
        double maxForce = _main.Config.WinchMaxForce;
        Check(moved >= 1, "Navijak: ťah",
            $"za 20 s posun ťažiska {moved:F2} m (aspoň 1 m), posun háku {hookMoved:F2} m, natočenie {turned:F0}°, lano {ropeFrom:F2} → {Car.Vehicle.Winch.RopeLength:F2} m");
        Check(maxTension <= maxForce + 1e-9, "Navijak: ťah v limite", $"najväčší ťah {maxTension:F0} N (najviac {maxForce:F0} N)");

        _main.Winch.Release();
        Check(!Car.Vehicle.Winch.Attached, "Navijak: odhákanie", $"lano pripnuté {Car.Vehicle.Winch.Attached} (má byť false)");

        if (TreeBeyondReach() is { } far)
        {
            bool farAttached = _main.Winch.TryAttach(far);
            string message = _main.Winch.Message;
            Check(!farAttached && message.StartsWith("Strom je ďaleko", StringComparison.Ordinal), "Navijak: strom ďaleko",
                $"pripnutie {farAttached} (má byť false), hlásenie „{message}“");
        }
        else
        {
            Check(false, "Navijak: strom ďaleko", "žiadny stojaci strom mimo dosahu");
        }
    }

    // Tenký strom: auto na stanici 10 stojí na ručnej brzde, lano sa pripne na strom v dosahu so silou 300 N. Do 10 s lano
    // pretrhne, strom padne a RestoreAll ho vráti.
    private IEnumerator ThinTree()
    {
        var station = TestTrack.Stations[MudHoleStation];
        _command = default;
        Car.PlaceAt(station.X, station.Z, station.Heading);
        yield return Wait(2);

        int? tree = TreeInReach();
        if (tree is not { } index)
        {
            Check(false, "Tenký strom: strom v dosahu", $"žiadny stojaci strom do {_main.Config.WinchRange:F0} m od hákov");
            yield break;
        }

        bool parkedBefore = Car.AutomaticHandbrake;
        bool attached = _main.Winch.TryAttach(index, ThinTreeStrength);
        bool parkedAfter = Car.AutomaticHandbrake;
        Check(attached, "Tenký strom: pripnutie", $"pripnutie na strom {index} so silou 300 N {attached} (má byť true)");
        Check(parkedBefore && !parkedAfter, "Navijak: ručná po stanici",
            $"automatická ručná pred pripnutím {parkedBefore}, po pripnutí {parkedAfter} (má byť true a false)");
        for (int i = Ticks(ThinTreeSeconds); i > 0 && !Car.Vehicle.Winch.Broken; i--)
        {
            yield return null;
        }

        bool broken = Car.Vehicle.Winch.Broken;
        Check(broken, "Tenký strom: pretrhnutie", $"lano pretrhnuté {broken} do 10 s (má byť true), ťah {Car.Vehicle.Winch.Tension:F0} N, pevnosť 300 N");
        bool standing = _main.Trees.IsStanding(index);
        bool collision = _main.Trees.HasCollision(index);
        Check(!standing && !collision, "Tenký strom: pád", $"strom {index} stojí {standing}, kolízia {collision} (má byť false a false)");
        _main.Trees.RestoreAll();
        Check(_main.Trees.IsStanding(index) && _main.Trees.HasCollision(index), "Tenký strom: obnovenie",
            $"strom {index} stojí po RestoreAll {_main.Trees.IsStanding(index)}, kolízia {_main.Trees.HasCollision(index)} (má byť true a true)");
        _main.Winch.Detach();
    }

    // Tlak: pri 5 m/s sa zmena tlaku odmietne a tlak ostane. V stoji sa na 0.8 bar auto zaboří menej než na 2.2 bar;
    // medzi meraniami sa zem vráti k pôvodnej, aby obe merania boli na rovnakom pevnom teréne.
    private IEnumerator TyreSinkage()
    {
        var station = TestTrack.Stations[ForestRoadStation];
        Car.PlaceAt(station.X, station.Z, station.Heading);
        double restPressure = Car.Vehicle.TyrePressure;
        double rate = _main.Tuning.Find(DriverSection, "service.pressureRate").Value;
        bool atRest = _main.TryChangePressure(-1, 0.1);
        double expected = restPressure - rate * 0.1;
        Check(atRest && Math.Abs(Car.Vehicle.TyrePressure - expected) < 1e-9, "Tlak: zmena v stoji",
            $"zmena prijatá {atRest} (má byť true), tlak {Car.Vehicle.TyrePressure:F4} bar (má byť {expected:F4})");
        Car.Vehicle.TyrePressure = restPressure;
        Car.Teleport(Car.Vehicle.Position, Car.Vehicle.Orientation, PressureSpeed, 1);
        double before = Car.Vehicle.TyrePressure;
        bool changed = _main.TryChangePressure(-1, 0.1);
        Check(!changed && Car.Vehicle.TyrePressure == before, "Tlak: pri 5 m/s odmietnutý",
            $"zmena prijatá {changed} (má byť false), tlak {Car.Vehicle.TyrePressure:F2} bar (má zostať {before:F2})");

        _command = default;
        Car.Vehicle.TyrePressure = PressureHigh;
        Car.PlaceAt(station.X, station.Z, station.Heading);
        yield return Wait(3);
        double high = MaxSinkage();

        FlattenForest();
        Car.Vehicle.TyrePressure = PressureLow;
        Car.PlaceAt(station.X, station.Z, station.Heading);
        yield return Wait(3);
        double low = MaxSinkage();

        Check(low < high, "Tlak: menšie zaborenie", $"zaborenie na 0.8 bar {low * 1000:F1} mm, na 2.2 bar {high * 1000:F1} mm (má byť menšie)");
        Car.Vehicle.TyrePressure = _main.Config.TyrePressure;
    }

    // Navijak klikom: kliknutie na strom v dosahu, presne tam, kde ho kamera ukazuje, ho pripne do ClickTicks krokov sveta.
    private IEnumerator WinchClick()
    {
        var station = TestTrack.Stations[MudHoleStation];
        _command = default;
        Car.PlaceAt(station.X, station.Z, station.Heading);
        yield return Wait(2);

        if (TreeOnScreen() is not { } index)
        {
            Check(false, "Navijak: klik na strom", "žiadny stojaci strom v dosahu nie je na obrazovke");
            yield break;
        }

        // Kamera dá polohu vo viewporte, ale udalosť myši ide v súradniciach okna; preto sa prepočíta cez GetFinalTransform.
        var screen = _main.GetViewport().GetFinalTransform() * _main.Camera.UnprojectPosition(_main.Trees.AnchorOf(index));
        _main.GetViewport().PushInput(new Godot.InputEventMouseButton
        {
            ButtonIndex = Godot.MouseButton.Left,
            Pressed = true,
            Position = screen,
            GlobalPosition = screen,
        });
        int ticks = 0;
        while (!Car.Vehicle.Winch.Attached && ticks < ClickTicks)
        {
            yield return null;
            ticks++;
        }

        bool attached = _main.Winch.AttachedTree == index;
        Check(attached, "Navijak: klik na strom",
            $"strom {index} na obrazovke ({screen.X:F0}, {screen.Y:F0}) px pripnutý klikom {attached} do {ticks} krokov (najviac {ClickTicks})");
        _main.Winch.Detach();
    }

    // Stojaci strom v dosahu navijaka, ktorého kotva je pred kamerou a vo výreze obrazovky, najbližší k hákom; inak null.
    private int? TreeOnScreen()
    {
        var front = GodotConvert.ToGodot(Car.Vehicle.Winch.HookPosition(true));
        var rear = GodotConvert.ToGodot(Car.Vehicle.Winch.HookPosition(false));
        var view = _main.GetViewport().GetVisibleRect();
        int? best = null;
        double bestDistance = double.MaxValue;
        for (int i = 0; i < ForestArea.Trees.Count; i++)
        {
            if (!_main.Trees.IsStanding(i))
            {
                continue;
            }

            var anchor = _main.Trees.AnchorOf(i);
            double distance = Math.Min(anchor.DistanceTo(front), anchor.DistanceTo(rear));
            if (distance > _main.Config.WinchRange || distance <= Winch.MinRopeLength || _main.Camera.IsPositionBehind(anchor))
            {
                continue;
            }

            if (view.HasPoint(_main.Camera.UnprojectPosition(anchor)) && distance < bestDistance)
            {
                best = i;
                bestDistance = distance;
            }
        }

        return best;
    }

    // Náraz do stromu: auto 6 m východne od stromu ide na západ 10 m/s. Narazí, do 2 s stojí a nič sa nerozpadne na NaN.
    private IEnumerator TreeImpact()
    {
        int? found = FindImpactTree();
        Check(found is not null, "Náraz do stromu: strom nájdený", found is { } index
            ? $"strom {index}, polomer {ForestArea.Trees[index].Radius:F2} m"
            : "žiadny strom nevyhovel");
        if (found is not { } treeIndex)
        {
            yield break;
        }

        var tree = ForestArea.Trees[treeIndex];
        _command = default;
        Car.PlaceAt(tree.X + ImpactStart, tree.Z, -Math.PI / 2);
        Car.Teleport(Car.Vehicle.Position, Car.Vehicle.Orientation, ImpactSpeed, ImpactGear);
        int contacts = Car.ContactTicks;
        int nanBefore = Car.NanResets;

        yield return Wait(2);

        double speed = Car.Vehicle.LinearVelocity.Length;
        int hits = Car.ContactTicks - contacts;
        Check(hits > 0, "Náraz do stromu: náraz", $"nárazy {hits} (aspoň 1)");
        Check(speed < 1, "Náraz do stromu: auto stojí", $"za 2 s rýchlosť {speed:F2} m/s (limit 1 m/s)");
        Check(Car.NanResets == nanBefore, "Náraz do stromu: bez NaN", $"obnovení po NaN {Car.NanResets - nanBefore} (limit 0)");
    }

    // Lúka: stanica 9, plyn 0.7 šesť sekúnd v prvom prevode. Bez NaN a náklon pod 40°.
    private IEnumerator MeadowDrive()
    {
        var station = TestTrack.Stations[MeadowStation];
        _command = default;
        Car.PlaceAt(station.X, station.Z, station.Heading);
        yield return ShiftToGear(1);

        int nanBefore = Car.NanResets;
        int visibleBefore = _main.Terrain.VisibleChunks;
        double maxTilt = 0;
        _command = new DriverCommands { Throttle = 0.7 };
        for (int i = Ticks(6); i > 0; i--)
        {
            yield return null;
            maxTilt = Math.Max(maxTilt, WorldTilt());
        }

        _command = default;
        yield return WaitForRedraw();
        int visibleAfter = _main.Terrain.VisibleChunks;
        int pending = _main.Terrain.PendingChunks;
        Check(Car.NanResets == nanBefore, "Lúka: bez NaN", $"obnovení po NaN {Car.NanResets - nanBefore} (limit 0)");
        Check(maxTilt < 40, "Lúka: náklon", $"najväčší náklon {maxTilt:F1}° (limit 40°)");
        Check(visibleAfter > visibleBefore && pending == 0, "Lúka: terén sa prekreslí",
            $"jemných blokov {visibleBefore} pred jazdou, {visibleAfter} po nej (má narásť); čakajúcich {pending} po {_redrawTicks * TickSeconds:F2} s (0 do 1 s)");
    }

    // Vyslobodenie nižším tlakom: na lesnej ceste pri z = 161 auto na plný plyn uviazne v jame. Spiatočka na plyn 0.6 12 s
    // posunie auto pri 2.2 bar najviac o 2 m; od začiatku, ale po uviaznutí na 0.8 bar, sa posunie aspoň o 4 m.
    private IEnumerator EscapeLowPressure()
    {
        yield return DriveIntoHole(PressureHigh);
        bool stuckHigh = _stuck;
        double secondsHigh = _stuckSeconds;
        yield return GearTo(-1);
        yield return DriveAway(ReverseThrottle, ReverseSeconds);
        double shiftHigh = _farthest;

        yield return DriveIntoHole(PressureHigh);
        bool stuckLow = _stuck;
        double secondsLow = _stuckSeconds;
        Car.Vehicle.TyrePressure = PressureLow;
        yield return GearTo(-1);
        yield return DriveAway(ReverseThrottle, ReverseSeconds);
        double shiftLow = _farthest;

        Check(stuckHigh && stuckLow, "Vyslobodenie: uviaznutie",
            $"pri 2.2 bar uviazlo {stuckHigh} po {secondsHigh:F1} s, znova {stuckLow} po {secondsLow:F1} s (má uviaznúť, najviac 20 s)");
        Check(shiftHigh < StuckMaxShift, "Vyslobodenie: 2.2 bar nestačí",
            $"najväčší posun pri 2.2 bar počas 12 s spiatočky {shiftHigh:F2} m (najviac 2 m)");
        Check(shiftLow >= EscapeMinShift, "Vyslobodenie: 0.8 bar vytiahne",
            $"najväčší posun po uviaznutí na 0.8 bar počas 12 s spiatočky {shiftLow:F2} m (aspoň 4 m)");
        Car.Vehicle.TyrePressure = _main.Config.TyrePressure;
    }

    // Vyslobodenie navijakom: stanica 10, plný plyn 12 s (ako MudSinking), potom najviac 5 ťahov vpred. Volant vedie k osi cesty
    // po celý čas. Auto je mimo jamy, keď ťažisko prejde 1 m za koniec jamy.
    private IEnumerator EscapeWinch()
    {
        var station = TestTrack.Stations[MudHoleStation];
        var hole = NearestHole(station.Z);
        double edge = hole.Z - hole.Length / 2 - HoleExitMargin;
        FlattenForest();
        Car.Vehicle.TyrePressure = _main.Config.TyrePressure;
        Car.PlaceAt(station.X, station.Z, station.Heading);
        _steerToRoad = true;
        yield return GearTo(1);
        _command = new DriverCommands { Throttle = 1 };
        yield return Wait(12);
        _command = default;

        int startTicks = _ticks;
        int pulls = 0;
        int lastSide = 0;
        while (pulls < EscapeTrees && Car.Vehicle.Position.Z >= edge - NearExit)
        {
            yield return GearTo(0);
            if (NextEscapeTree(hole.Z, lastSide) is not { } index)
            {
                Info($"ťah {pulls + 1}: žiadny strom v páse");
                break;
            }

            pulls++;
            lastSide = SideOfTree(index);
            yield return PullOnTree(index, pulls);
            if (Car.Vehicle.Position.Z < edge + NearExit)
            {
                yield return GearTo(1);
                yield return DriveAway(DriveOutThrottle, DriveOutSeconds);
                Info($"jazda {DriveOutSeconds:F0} s vpred na plyn {DriveOutThrottle:F1}: z {Car.Vehicle.Position.Z:F1} m");
            }
        }

        _steerToRoad = false;
        double seconds = (_ticks - startTicks) * TickSeconds;
        double z = Car.Vehicle.Position.Z;
        bool outside = z < edge - NearExit;
        Check(outside, "Vyslobodenie: navijak",
            $"ťahov {pulls} (najviac {EscapeTrees}), čas {seconds:F0} s, ťažisko z = {z:F1} m (von pod {edge - NearExit:F1} m, koniec jamy {edge:F1} m)");
        FlattenForest();
    }

    // Od lesnej cesty pri z = 161: prvý prevod, daný tlak a plný plyn, kým auto neuviazne (výsledok v _stuck).
    private IEnumerator DriveIntoHole(double pressure)
    {
        FlattenForest();
        Car.PlaceAt(ForestArea.RoadCentre(RoadStartZ), RoadStartZ, ForestArea.RoadHeading(RoadStartZ));
        Car.Vehicle.TyrePressure = pressure;
        yield return GearTo(1);
        yield return DriveUntilStuck(1);
    }

    // Plyn na daný čas; _farthest je najväčšia vzdialenosť od miesta, kde sa jazda začala.
    private IEnumerator DriveAway(double throttle, double seconds)
    {
        var start = Car.Vehicle.Position;
        _farthest = 0;
        _command = new DriverCommands { Throttle = throttle };
        for (int i = Ticks(seconds); i > 0; i--)
        {
            yield return null;
            _farthest = Math.Max(_farthest, (Car.Vehicle.Position - start).Length);
        }

        _command = default;
    }

    // Plyn, kým auto stojí: rýchlosť pod 0.3 m/s celú 1 s po tom, čo sa rozbehlo; najviac 20 s. Výsledok v _stuck a _stuckSeconds.
    private IEnumerator DriveUntilStuck(double throttle)
    {
        _command = new DriverCommands { Throttle = throttle };
        _stuck = false;
        _stuckSeconds = StuckMaxSeconds;
        bool moving = false;
        int slow = 0;
        int elapsed = 0;
        for (int i = Ticks(StuckMaxSeconds); i > 0; i--)
        {
            yield return null;
            elapsed++;
            double speed = Car.Vehicle.LinearVelocity.Length;
            moving |= speed >= StuckSpeed;
            slow = moving && speed < StuckSpeed ? slow + 1 : 0;
            if (slow >= Ticks(StuckSeconds))
            {
                _stuck = true;
                _stuckSeconds = elapsed * TickSeconds;
                break;
            }
        }

        _command = default;
    }

    // Prevod na daný stupeň; zo vpred do vzad alebo naopak sa prejde cez neutrál.
    private IEnumerator GearTo(int gear)
    {
        int current = Car.Vehicle.AcceptedGear;
        if (current != 0 && gear != 0 && Math.Sign(current) != Math.Sign(gear))
        {
            yield return ShiftToGear(0);
        }

        yield return ShiftToGear(gear);
    }

    // Pripnutie a navíjanie v neutráli, kým je lano dlhšie než 1 m: skracuje sa aspoň 2 cm za 3 s, auto sa nedotkne kmeňa
    // a najviac 45 s. Vypíše stranu stromu, dôvod konca, ťah, polohu a natočenie.
    private IEnumerator PullOnTree(int index, int number)
    {
        var winch = Car.Vehicle.Winch;
        int contacts = Car.ContactTicks;
        if (!_main.Winch.TryAttach(index))
        {
            Info($"ťah {number}: strom {index} sa nepripne");
            yield break;
        }

        double distance = winch.Distance;
        string side = SideOfTree(index) > 0 ? "vpravo" : "vľavo";
        int window = Ticks(StallSeconds);
        double mark = winch.RopeLength;
        double maxTension = 0;
        string reason = "čas";
        int ticks = 0;
        while (ticks < Ticks(WindMaxSeconds))
        {
            yield return null;
            ticks++;
            maxTension = Math.Max(maxTension, winch.Tension);
            if (ticks % window == 0)
            {
                if (mark - winch.RopeLength < StallRope)
                {
                    reason = "lano stojí";
                    break;
                }

                mark = winch.RopeLength;
            }

            if (winch.RopeLength < RopeEnd)
            {
                reason = "lano 1 m";
                break;
            }

            if (Car.ContactTicks > contacts)
            {
                reason = "náraz do kmeňa";
                break;
            }
        }

        _main.Winch.Release();
        var car = Car.Vehicle;
        var forward = car.Orientation.Rotate(new Vec3(0, 0, -1));
        double yaw = (Math.Atan2(forward.X, -forward.Z) - ForestArea.RoadHeading(car.Position.Z)) * 180 / Math.PI;
        double u = car.Position.X - ForestArea.RoadCentre(car.Position.Z);
        Info($"ťah {number}: strom {index} {side}, {distance:F2} m, koniec: {reason} po {ticks * TickSeconds:F1} s, " +
            $"ťah najviac {maxTension / 1000:F1} kN, z {car.Position.Z:F1} m, u {u:F2} m, natočenie {yaw:F0}°");
    }

    // Strom pre ďalší ťah vpred: 1.6 až 4.98 m od predného háku, predný hák bližšie než zadný, aspoň 0.8 m vpredu.
    // Skóre sú metre vpredu, mínus 1 ak je strom na tej istej strane ako predošlý strom, mínus |u háku| ak je na tej istej strane ako hák.
    private int? NextEscapeTree(double centre, int lastSide)
    {
        var car = Car.Vehicle;
        var front = car.Winch.HookPosition(true);
        var rear = car.Winch.HookPosition(false);
        double hookU = front.X - ForestArea.RoadCentre(front.Z);
        int? best = null;
        double bestScore = double.NegativeInfinity;
        for (int i = 0; i < ForestArea.Trees.Count; i++)
        {
            var tree = ForestArea.Trees[i];
            if (Math.Abs(tree.Z - centre) >= TreeReach || !_main.Trees.IsStanding(i))
            {
                continue;
            }

            var anchor = GodotConvert.ToCore(_main.Trees.AnchorOf(i));
            double distance = (anchor - front).Length;
            if (distance < PullMinDistance || distance > PullMaxDistance || (anchor - rear).Length < distance)
            {
                continue;
            }

            double ahead = front.Z - anchor.Z;
            if (ahead < PullMinAhead)
            {
                continue;
            }

            int side = Math.Sign(anchor.X - ForestArea.RoadCentre(anchor.Z));
            double score = ahead - (side == lastSide ? PullSideCost : 0) - (side == Math.Sign(hookU) ? Math.Abs(hookU) : 0);
            if (score > bestScore)
            {
                best = i;
                bestScore = score;
            }
        }

        return best;
    }

    // Strana stromu voči osi cesty: kladná vpravo (+X), záporná vľavo.
    private static int SideOfTree(int index)
    {
        var tree = ForestArea.Trees[index];
        return Math.Sign(tree.X - ForestArea.RoadCentre(tree.Z));
    }

    // Volant k osi cesty: uhol k smeru cesty 3 m vpred a bočná odchýlka, v smere jazdy vpred aj vzad (vzorec z výpočtu).
    private double RoadSteer()
    {
        var car = Car.Vehicle;
        double z = car.Position.Z;
        double dir = car.Inputs.TargetGear < 0 ? -1 : 1;
        var forward = car.Orientation.Rotate(new Vec3(0, 0, -1));
        double error = ForestArea.RoadHeading(z - SteerLookAhead * dir) - Math.Atan2(forward.X, -forward.Z);
        error = Math.Atan2(Math.Sin(error), Math.Cos(error));
        double lateral = car.Position.X - ForestArea.RoadCentre(z);
        return Math.Clamp((error * 2 - lateral * 0.5 * dir) * dir, -1, 1);
    }

    // Povel pre auto pri každom kroku sveta; pri zapnutom vedení k osi cesty sa volant doplní z polohy auta.
    private DriverCommands CurrentCommand()
    {
        var command = _command;
        if (_steerToRoad)
        {
            command.Steer = RoadSteer();
        }

        return command;
    }

    // Priebeh vyslobodenia, jeden riadok na ťah.
    private static void Info(string text) => Godot.GD.Print($"  {text}");

    // Blatová jama, ktorej stred je najbližšie k z.
    private static MudHole NearestHole(double z) => ForestArea.MudHoles.MinBy(hole => Math.Abs(z - hole.Z));

    // Čakanie, kým sa všetky zmenené bloky prekreslia, najviac 1 s; počet krokov ostane v _redrawTicks.
    private IEnumerator WaitForRedraw()
    {
        _redrawTicks = 0;
        while (_main.Terrain.PendingChunks > 0 && _redrawTicks < Ticks(RedrawSeconds))
        {
            yield return null;
            _redrawTicks++;
        }
    }

    // Lano z bližšieho háku ku kotve stojaceho stromu: vzdialenosť (m), smer od háku a či je hák predný.
    // Vráti false, ak strom nestojí alebo je vzdialenosť mimo pásma od MinRopeLength + 0.5 m po dosah navijaka.
    private bool PullLine(int index, out double distance, out Vec3 direction, out bool front)
    {
        direction = default;
        var car = Car.Vehicle;
        var anchor = GodotConvert.ToCore(_main.Trees.AnchorOf(index));
        var hookFront = car.Winch.HookPosition(true);
        var hookRear = car.Winch.HookPosition(false);
        double frontDistance = (anchor - hookFront).Length;
        double rearDistance = (anchor - hookRear).Length;
        front = frontDistance <= rearDistance;
        distance = front ? frontDistance : rearDistance;
        if (!_main.Trees.IsStanding(index) || distance < Winch.MinRopeLength + PullMargin || distance > _main.Config.WinchRange)
        {
            return false;
        }

        direction = (anchor - (front ? hookFront : hookRear)) / distance;
        return true;
    }

    // Strom, ktorého lano ide najbližšie v smere osi auta na strane bližšieho háku (dopredu pri prednom, dozadu pri zadnom).
    // Uhol (°) je medzi lanom a osou; null, keď žiadny strom nie je v pásme.
    private int? BestPullTree(out double angle)
    {
        var forward = Car.Vehicle.Orientation.Rotate(new Vec3(0, 0, -1));
        int? best = null;
        double bestCos = -2;
        for (int i = 0; i < ForestArea.Trees.Count; i++)
        {
            if (!PullLine(i, out _, out var direction, out bool front))
            {
                continue;
            }

            double cos = direction.Dot(front ? forward : -forward);
            if (cos > bestCos)
            {
                best = i;
                bestCos = cos;
            }
        }

        angle = best is null ? 0 : Math.Acos(Math.Clamp(bestCos, -1, 1)) * 180 / Math.PI;
        return best;
    }

    private double PullDistance(int index)
    {
        PullLine(index, out double distance, out _, out _);
        return distance;
    }

    // Prevod sa mení jedným povelom (hrana), potom sa čaká, kým ho prevodovka prijme.
    private IEnumerator ShiftToGear(int gear)
    {
        int current = Car.Vehicle.AcceptedGear;
        _command = new DriverCommands { ShiftUp = gear > current, ShiftDown = gear < current };
        yield return null;
        _command = default;
        for (int i = Ticks(3); i > 0 && (Car.Vehicle.AcceptedGear != gear || Car.Vehicle.IsShifting); i--)
        {
            yield return null;
        }
    }

    // Ľavá koľaj v riadku z: os cesty posunutá o 0.7 m kolmo na smer cesty, ako ju kladie ForestArea.CarveRuts.
    private static (double X, double Z) LeftRutAt(double z)
    {
        double heading = ForestArea.RoadHeading(z);
        return (ForestArea.RoadCentre(z) - RutOffset * Math.Cos(heading), z - RutOffset * Math.Sin(heading));
    }

    // Najhlbšie miesto v štvorci ±0.15 m okolo bodu (záporné je pod pôvodnou zemou).
    private double DeepestAround(double x, double z)
    {
        double deepest = double.PositiveInfinity;
        for (double dx = -RutSearch; dx <= RutSearch + 1e-9; dx += RutSearchStep)
        {
            for (double dz = -RutSearch; dz <= RutSearch + 1e-9; dz += RutSearchStep)
            {
                deepest = Math.Min(deepest, _main.Ground.DeltaAt(x + dx, z + dz));
            }
        }

        return deepest;
    }

    private double MaxSinkage()
    {
        double deepest = 0;
        for (int i = 0; i < 4; i++)
        {
            deepest = Math.Max(deepest, Car.Vehicle.GetWheel(i).Sinkage);
        }

        return deepest;
    }

    // Stojaci strom najbližšie k niektorému háku v dosahu navijaka, alebo null.
    private int? TreeInReach()
    {
        var front = GodotConvert.ToGodot(Car.Vehicle.Winch.HookPosition(true));
        var rear = GodotConvert.ToGodot(Car.Vehicle.Winch.HookPosition(false));
        return _main.Trees.NearestInReach(front, rear, _main.Config.WinchRange);
    }

    // Stojaci strom najbližšie za dosahom navijaka od oboch hákov, alebo null.
    private int? TreeBeyondReach()
    {
        var front = GodotConvert.ToGodot(Car.Vehicle.Winch.HookPosition(true));
        var rear = GodotConvert.ToGodot(Car.Vehicle.Winch.HookPosition(false));
        double range = _main.Config.WinchRange;
        int? best = null;
        double bestDistance = double.MaxValue;
        for (int i = 0; i < ForestArea.Trees.Count; i++)
        {
            if (!_main.Trees.IsStanding(i))
            {
                continue;
            }

            var anchor = _main.Trees.AnchorOf(i);
            double distance = Math.Min(anchor.DistanceTo(front), anchor.DistanceTo(rear));
            if (distance > range && distance < bestDistance)
            {
                best = i;
                bestDistance = distance;
            }
        }

        return best;
    }

    // Prvý strom s polomerom aspoň 0.12 m, za ktorým na východ do 8 m nie je iný strom v páse 1.5 m a sklon terénu je pod 0.15.
    private int? FindImpactTree()
    {
        var trees = ForestArea.Trees;
        for (int i = 0; i < trees.Count; i++)
        {
            var tree = trees[i];
            if (tree.Radius < ImpactMinRadius || !IsClearEast(i, tree))
            {
                continue;
            }

            if (SlopeEast(tree) < ImpactMaxSlope)
            {
                return i;
            }
        }

        return null;
    }

    private static bool IsClearEast(int index, TreeSpot tree)
    {
        var trees = ForestArea.Trees;
        for (int j = 0; j < trees.Count; j++)
        {
            if (j == index)
            {
                continue;
            }

            var other = trees[j];
            bool inRunway = other.X + other.Radius >= tree.X && other.X - other.Radius <= tree.X + ImpactRunway;
            bool inStrip = Math.Abs(other.Z - tree.Z) < ImpactCorridor + other.Radius;
            if (inRunway && inStrip)
            {
                return false;
            }
        }

        return true;
    }

    // Najväčší sklon (tangens) terénu pozdĺž 8 m na východ od stromu.
    private double SlopeEast(TreeSpot tree)
    {
        double steepest = 0;
        for (double x = tree.X; x <= tree.X + ImpactRunway + 1e-9; x += 0.5)
        {
            var normal = _main.Ground.Sample(x, tree.Z).Normal;
            steepest = Math.Max(steepest, Math.Sqrt(normal.X * normal.X + normal.Z * normal.Z) / normal.Y);
        }

        return steepest;
    }

    // Čas fyziky sa počíta zvlášť pre scenáre v blate: začiatok sa zapamätá a pri konci sa pripočíta rozdiel.
    private (double Sum, int Count) TimingMark() => (_timingSum, _timingSamples);

    private void AddMudTiming((double Sum, int Count) mark)
    {
        _mudSum += _timingSum - mark.Sum;
        _mudCount += _timingSamples - mark.Count;
    }
}
