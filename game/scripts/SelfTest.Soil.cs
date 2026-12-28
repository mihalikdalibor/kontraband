using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Godot;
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

    // Prekážky v hre (časť 3): kolesá chodia po tvaroch z podrastu (jadro), karoséria sa o ne opiera v Jolte (dvojitá podpora).
    // Semeno výberu vecí pre lúče, počet vecí a vzoriek na vec, limit rozdielu vrchu jadra a Joltu (m).
    private const int ObstacleSeed = 20261228;
    private const int RayItems = 10;
    private const int RaySamples = 8;
    private const double RayLimit = 0.02;
    // Vrstva telies pevných vecí v Jolte (maska lúča), dosah prekážok od stredu kolesa (m) a najviac prekážok pri jednom bode.
    private const uint ObstacleLayerMask = 2;
    private const double ObstacleNearReach = 0.35;
    private const int ObstacleNearMax = 8;
    // Rovinka (asfalt, x v ±8 m): auto a veci na skúšky stoja na z = 150, prejazd začína na z = 168.
    private const double ObstacleZ = 150;
    private const double CrossStartZ = 168;
    private const double CrossStumpZ = 140;
    private const double CrossSeconds = 3.6;
    // Prejazd pňa: rýchlosť 35 km/h, výška 20 cm, najmenší zdvih (m) alebo spomalenie (m/s).
    private const double CrossSpeed = 35 * KilometresPerHour;
    private const double CrossHeight = 0.20;
    private const double CrossMinLift = 0.05;
    private const double CrossMinSlowdown = 2 * KilometresPerHour;
    // Prudká zmena rýchlosti: nad 3 m/s za 0,1 s je povolená iba pri náraze karosérie (rastie ContactTicks).
    private const double AbruptChange = 3;
    private const double AbruptWindow = 0.1;
    // Medzera medzi spodkom auta a vrchom veci pri spustení auta na vec (m).
    private const double CarOnObstacleGap = 0.01;
    // Najviac fyziky na krok sveta s prekážkami (ms); v okne sa fyzika súti o procesor s vykresľovaním, tam platí limit 1 ms ako pri ostatných skúškach.
    private const double ObstacleTimingLimit = 0.5;
    private const double ObstacleTimingLimitWindow = 1.0;
    // Nábeh v lese: auto ide 9.3 m/s na západ z 12 m východne od veci; pás 1.4 m + polomer okolia je voľný od stromov a pevných vecí.
    private const double ApproachSpeed = 9.3;
    private const double ApproachStart = 12;
    private const double ApproachCorridor = 1.4;
    private const double ApproachSlope = 0.15;
    private const int ApproachPerKind = 2;
    private const double ApproachSeconds = 3;
    // Trenie na prekážke: nízke a vysoké trenie dreva, skúška trvá 2 s plného plynu v prvom prevode.
    private const double FrictionLow = 0.05;
    private const double FrictionHigh = 1.0;
    private const double FrictionSeconds = 2;

    // Výška ťažiska auta nad rovinou po ustálení a poloha ľavého predného kolesa voči ťažisku; merajú sa v ObstacleRest.
    private double _restHeight;
    private Vec3 _frontLeftWheel;
    // Veci navyše pre skúšky: opis pre jadro a teleso v Jolte (ak ho vec má).
    private readonly List<Undergrowth.SolidShape> _testSolids = new();
    private readonly List<StaticBody3D> _testBodies = new();

    private IEnumerator ObstaclesInGame()
    {
        var mark = TimingMark();
        ObstacleShapesAgree();
        yield return ObstacleTiltedShapes();
        ObstacleOverlap();
        yield return ObstaclesSurvive();
        yield return ObstacleRest();
        yield return WheelOnLowStump();
        yield return CarOnObstacle("pni", TestStump(0, ObstacleZ, 0.20, 0.25));
        yield return CarOnObstacle("kameni", TestStone(0, ObstacleZ, 0.25, 0.30));
        yield return CrossStump();
        yield return ObstacleFriction();
        yield return ForestApproach();
        ClearTestSolids();
        _command = default;
        double mean = _timingSamples > mark.Count ? (_timingSum - mark.Sum) / (_timingSamples - mark.Count) : double.NaN;
        double limit = DisplayServer.GetName() == "headless" ? ObstacleTimingLimit : ObstacleTimingLimitWindow;
        Check(mean < limit, "Prekážky: čas fyziky", $"priemer {mean:F3} ms na krok sveta počas skúšok prekážok (limit {limit} ms)");
    }

    // Tvary jadra a Joltu sú z jedného opisu: každý kameň v lese (všetky sú elipsoidy, v Jolte mnohosten z 162 bodov), z každého ďalšieho druhu
    // prítomného v lese aspoň jedna vec a ďalšie sa vyberú z pevného semena do 10. Zvislý lúč v Jolte (vrstva pevných vecí) a vrch v jadre
    // (ObstacleField.TopAt, zem hlboko dole) sa líšia najviac o 2 cm.
    private void ObstacleShapesAgree()
    {
        var solids = _main.Undergrowth.Solids;
        var field = Car.Vehicle.Obstacles;
        if (field is null || solids.Count == 0)
        {
            Check(false, "Prekážky: tvary jadra a Joltu", $"pole prekážok v aute {(field is null ? "chýba" : "je")}, pevných vecí {solids.Count}");
            return;
        }

        var random = new Random(ObstacleSeed);
        var chosen = new List<int>();
        var present = new List<ObstacleShape>();
        int boulders = 0;
        bool onlyEllipsoids = true;
        for (int i = 0; i < solids.Count; i++)
        {
            if (solids[i].Stone)
            {
                boulders++;
                onlyEllipsoids &= solids[i].Shape == ObstacleShape.Ellipsoid;
                chosen.Add(i);
            }
        }

        foreach (var shape in Enum.GetValues<ObstacleShape>())
        {
            var indices = Enumerable.Range(0, solids.Count).Where(i => solids[i].Shape == shape).ToList();
            if (indices.Count > 0)
            {
                present.Add(shape);
                int index = indices[random.Next(indices.Count)];
                if (!chosen.Contains(index))
                {
                    chosen.Add(index);
                }
            }
        }

        int target = boulders + RayItems;
        while (chosen.Count < target && chosen.Count < solids.Count)
        {
            int index = random.Next(solids.Count);
            if (!chosen.Contains(index))
            {
                chosen.Add(index);
            }
        }

        var result = CompareTops(chosen.Select(i => solids[i]).ToList(), field, random);
        string kinds = string.Join(", ", present.Select(shape => $"{shape} {solids.Count(solid => solid.Shape == shape)}"));
        Check(boulders > 0 && onlyEllipsoids && chosen.Count == Math.Min(target, solids.Count) && result.Enough && result.Disagree == 0 && result.Worst <= RayLimit,
            "Prekážky: tvary jadra a Joltu",
            $"{chosen.Count} vecí z {solids.Count}, z toho všetkých {boulders} kameňov (všetky elipsoidy {onlyEllipsoids}; druhy v lese: {kinds}), {result.Compared} lúčov, "
            + $"najväčší rozdiel vrchu {result.Worst * 1000:F1} mm (limit 20 mm), jeden tvar vidí vec a druhý nie {result.Disagree} (má byť 0), vynechaných pri okraji {result.Skipped}");
    }

    // Silne naklonené tvary všetkých druhov (elipsoid s rôznymi polosami, kváder, peň, ležiaci kmeň) s telesom v Jolte z toho istého opisu: kontrola, že bázu
    // z Godotu jadro prijme s rovnakými osami aj smerom otáčania. Na strmo naklonenom tvare by zlá os alebo opačný smer dali rozdiel v centimetroch.
    private IEnumerator ObstacleTiltedShapes()
    {
        var tilts = new[]
        {
            new Basis(new Vector3(0.6f, 0.3f, -0.74f).Normalized(), 0.50f) * new Basis(Vector3.Up, 0.9f),
            new Basis(new Vector3(-0.2f, 0.5f, 0.84f).Normalized(), 0.45f) * new Basis(Vector3.Up, -1.7f),
            new Basis(new Vector3(0.9f, 0.1f, 0.4f).Normalized(), 0.40f) * new Basis(Vector3.Up, 2.4f),
            new Basis(new Vector3(0.1f, -0.3f, 0.95f).Normalized(), 0.55f) * new Basis(Vector3.Up, 0.2f),
        };
        double ground = _main.Ground.Sample(0, 100).Height;
        var items = new List<Undergrowth.SolidShape>();
        for (int i = 0; i < tilts.Length; i++)
        {
            var centre = new Vector3(-7 + 4.5f * i, (float)ground + 0.8f, 100 + 2 * (i % 2));
            items.Add(new Undergrowth.SolidShape(ObstacleShape.Ellipsoid, true, centre, tilts[i], new Vector3(0.55f, 0.3f, 0.4f)));
            items.Add(new Undergrowth.SolidShape(ObstacleShape.Box, true, centre + new Vector3(0, 0, 4), tilts[i], new Vector3(0.5f, 0.2f, 0.3f)));
            items.Add(new Undergrowth.SolidShape(ObstacleShape.Stump, false, centre + new Vector3(0, 0, 8), tilts[i], new Vector3(0.3f, 0.25f, 0.3f)));
            items.Add(new Undergrowth.SolidShape(ObstacleShape.Log, false, centre + new Vector3(0, 0, 12), tilts[i], new Vector3(1.2f, 0.15f, 0.15f)));
        }

        foreach (var item in items)
        {
            AddTestSolid(item);
        }

        // Teleso v Jolte sa v prvom kroku po pridaní ešte nemusí dať do lúča.
        yield return Wait(0.1);
        var result = CompareTops(items, Car.Vehicle.Obstacles!, new Random(ObstacleSeed + 1));
        ClearTestSolids();
        Check(result.Enough && result.Disagree == 0 && result.Worst <= RayLimit, "Prekážky: naklonené tvary jadra a Joltu",
            $"{items.Count} tvarov (elipsoid s rôznymi polosami, kváder, peň, kmeň, každý v 4 náklonoch do 32°), {result.Compared} lúčov, najväčší rozdiel vrchu {result.Worst * 1000:F1} mm (limit 20 mm), "
            + $"jeden tvar vidí vec a druhý nie {result.Disagree} (má byť 0), vynechaných pri okraji {result.Skipped}");
    }

    // Lúče: z každej veci RaySamples zvislých lúčov v polovici rozmerov od stredu (hlboko vnútri obrysu, nábeh vrchu v jadre je pri okraji 3 cm).
    // Vrch v Jolte je prvý zásah lúča, vrch v jadre ObstacleField.TopAt so zemou hlboko pod vecou; vzorky na okraji nábehu sa vynechajú.
    private (double Worst, int Compared, int Skipped, int Disagree, bool Enough) CompareTops(IReadOnlyList<Undergrowth.SolidShape> items, ObstacleField field, Random random)
    {
        var space = _main.GetWorld3D().DirectSpaceState;
        double worst = 0;
        int compared = 0;
        int skipped = 0;
        int disagree = 0;
        foreach (var solid in items)
        {
            double low = solid.Centre.Y - 8;
            for (int k = 0; k < RaySamples; k++)
            {
                float along = (solid.Shape == ObstacleShape.Log ? 0.6f : 0.5f) * solid.Half.X * (float)(random.NextDouble() * 2 - 1);
                float across = 0.5f * solid.Half.Z * (float)(random.NextDouble() * 2 - 1);
                var plan = solid.Centre + solid.Frame * new Vector3(along, 0, across);
                var hit = space.IntersectRay(PhysicsRayQueryParameters3D.Create(
                    new Vector3(plan.X, solid.Centre.Y + 6, plan.Z), new Vector3(plan.X, solid.Centre.Y - 6, plan.Z), ObstacleLayerMask));
                double top = field.TopAt(plan.X, plan.Z, low);
                bool inCore = top > low + 1e-6;
                if (hit.Count == 0 || !inCore)
                {
                    if (hit.Count > 0 || inCore)
                    {
                        disagree++;
                    }

                    continue;
                }

                // Plná výška bez nábehu: vrch nezávisí od výšky zeme pod ním.
                if (Math.Abs(top - field.TopAt(plan.X, plan.Z, low + 1)) >= 1e-6)
                {
                    skipped++;
                    continue;
                }

                worst = Math.Max(worst, Math.Abs(hit["position"].AsVector3().Y - top));
                compared++;
            }
        }

        return (worst, compared, skipped, disagree, compared >= items.Count * RaySamples * 3 / 4);
    }

    // Na žiadny bod lesa (mriežka 1 m, dosah 0,35 m) nepripadá viac než 8 prekážok: počíta sa rovnako ako ObstacleField.Collect,
    // podľa obdĺžnika obrysu v osiach X a Z (súčet |zložka osi| · polovičný rozmer) rozšíreného o dosah.
    private void ObstacleOverlap()
    {
        var solids = _main.Undergrowth.Solids;
        if (solids.Count == 0)
        {
            Check(false, "Prekážky: najviac 8 pri bode lesa", "žiadne pevné veci");
            return;
        }

        var extents = new (double X, double Z)[solids.Count];
        double minX = double.PositiveInfinity;
        double minZ = double.PositiveInfinity;
        double maxX = double.NegativeInfinity;
        double maxZ = double.NegativeInfinity;
        for (int i = 0; i < solids.Count; i++)
        {
            var s = solids[i];
            double ex = Math.Abs(s.Frame.Column0.X) * s.Half.X + Math.Abs(s.Frame.Column1.X) * s.Half.Y + Math.Abs(s.Frame.Column2.X) * s.Half.Z + ObstacleNearReach;
            double ez = Math.Abs(s.Frame.Column0.Z) * s.Half.X + Math.Abs(s.Frame.Column1.Z) * s.Half.Y + Math.Abs(s.Frame.Column2.Z) * s.Half.Z + ObstacleNearReach;
            extents[i] = (ex, ez);
            minX = Math.Min(minX, s.Centre.X - ex);
            maxX = Math.Max(maxX, s.Centre.X + ex);
            minZ = Math.Min(minZ, s.Centre.Z - ez);
            maxZ = Math.Max(maxZ, s.Centre.Z + ez);
        }

        int columns = (int)Math.Ceiling(maxX - minX) + 1;
        int rows = (int)Math.Ceiling(maxZ - minZ) + 1;
        var counts = new int[columns * rows];
        for (int i = 0; i < solids.Count; i++)
        {
            var s = solids[i];
            int firstColumn = (int)Math.Ceiling(s.Centre.X - extents[i].X - minX);
            int lastColumn = (int)Math.Floor(s.Centre.X + extents[i].X - minX);
            int firstRow = (int)Math.Ceiling(s.Centre.Z - extents[i].Z - minZ);
            int lastRow = (int)Math.Floor(s.Centre.Z + extents[i].Z - minZ);
            for (int row = Math.Max(0, firstRow); row <= Math.Min(rows - 1, lastRow); row++)
            {
                for (int column = Math.Max(0, firstColumn); column <= Math.Min(columns - 1, lastColumn); column++)
                {
                    counts[row * columns + column]++;
                }
            }
        }

        int most = counts.Max();
        Check(most <= ObstacleNearMax, "Prekážky: najviac 8 pri bode lesa",
            $"{solids.Count} pevných vecí, v mriežke 1 m ({columns} × {rows} bodov) pripadá na bod najviac {most} prekážok (dosah {ObstacleNearReach} m, limit {ObstacleNearMax})");
    }

    // Pole prekážok v aute prežije zmenu ladenia auta (F2), zmenu stanice, R aj F5 (je to stále tá istá inštancia) a zmena trenia
    // dreva alebo kameňa v ladení postaví nové pole, lebo trenie je v nemennom poli.
    private IEnumerator ObstaclesSurvive()
    {
        _command = default;
        var first = Car.Vehicle.Obstacles;
        var cargo = Tuning.Find(SedanSection, "mass.cargo");
        string? tuningError = Tuning.Set(SedanSection, "mass.cargo", 50);
        yield return Wait(0.05);
        bool tuned = tuningError is null && ReferenceEquals(Car.Vehicle.Obstacles, first);
        Tuning.Set(SedanSection, "mass.cargo", cargo.Original);
        PressKey(Key.Key2);
        yield return Wait(0.05);
        bool station = ReferenceEquals(Car.Vehicle.Obstacles, first);
        PressKey(Key.R);
        yield return Wait(0.05);
        bool restart = ReferenceEquals(Car.Vehicle.Obstacles, first);
        PressKey(Key.F5);
        yield return Wait(0.05);
        bool flatten = ReferenceEquals(Car.Vehicle.Obstacles, first);
        Check(first is not null && tuned && station && restart && flatten, "Prekážky: pole prežije ladenie, stanicu, R a F5",
            $"pole je {(first is null ? "prázdne" : "nastavené")}; po zmene ladenia auta rovnaké {tuned}, po zmene stanice {station}, po R {restart}, po F5 {flatten}");

        var wood = Tuning.Find(SurfaceSection, "obstacle.wood");
        var stone = Tuning.Find(SurfaceSection, "obstacle.stone");
        bool changed = Tuning.Set(SurfaceSection, "obstacle.wood", wood.Original / 2) is null;
        yield return Wait(0.05);
        var afterWood = Car.Vehicle.Obstacles;
        bool woodRebuilt = changed && afterWood is not null && !ReferenceEquals(afterWood, first);
        changed = Tuning.Set(SurfaceSection, "obstacle.stone", stone.Original / 2) is null;
        yield return Wait(0.05);
        var afterStone = Car.Vehicle.Obstacles;
        bool stoneRebuilt = changed && afterStone is not null && !ReferenceEquals(afterStone, afterWood);
        // Rovnaká hodnota znova pole nestavia, hodnota mimo rozsah sa odmietne a pole ostane.
        Tuning.Set(SurfaceSection, "obstacle.stone", stone.Original / 2);
        string? tooMuch = Tuning.Set(SurfaceSection, "obstacle.wood", 3);
        yield return Wait(0.05);
        bool kept = ReferenceEquals(Car.Vehicle.Obstacles, afterStone) && tooMuch is not null && wood.Value == wood.Original / 2;
        Tuning.Set(SurfaceSection, "obstacle.wood", wood.Original);
        Tuning.Set(SurfaceSection, "obstacle.stone", stone.Original);
        yield return Wait(0.05);
        Check(woodRebuilt && stoneRebuilt && kept && Car.Vehicle.Obstacles is not null, "Prekážky: zmena trenia postaví pole nanovo",
            $"po zmene dreva nové pole {woodRebuilt}, po zmene kameňa nové pole {stoneRebuilt}, nezmenená alebo odmietnutá hodnota pole nemení {kept} (3 sa odmietne: {tooMuch is not null})");
    }

    // Výška ťažiska auta nad rovinou po ustálení a poloha ľavého predného kolesa; základ pre skúšky pňov a kameňov.
    private IEnumerator ObstacleRest()
    {
        ClearTestSolids();
        _command = default;
        Car.PlaceAt(0, ObstacleZ, 0);
        yield return Wait(2);
        _restHeight = Car.Vehicle.Position.Y - _main.Ground.Sample(0, ObstacleZ).Height;
        _frontLeftWheel = Car.Vehicle.GetWheelPose(0).LocalPosition;
    }

    // Peň nižší než svetlá výška (12 cm) pod ľavým predným kolesom: kolesá ho nesú, karoséria sa ho nedotkne (žiadny náraz v Jolte).
    private IEnumerator WheelOnLowStump()
    {
        double clearance = _main.Config.BodyClearance;
        double height = 0.12;
        var stump = TestStump(_frontLeftWheel.X, ObstacleZ + _frontLeftWheel.Z, height, 0.30);
        AddTestSolid(stump);
        int contacts = Car.ContactTicks;
        int nanBefore = Car.NanResets;
        Car.PlaceAt(0, ObstacleZ, 0);
        yield return Wait(4);

        double lift = Car.Vehicle.Position.Y - _main.Ground.Sample(0, ObstacleZ).Height - _restHeight;
        double load = Car.Vehicle.GetWheel(0).NormalForce;
        double speed = Car.Vehicle.LinearVelocity.Length;
        int hits = Car.ContactTicks - contacts;
        ClearTestSolids();
        Check(height < clearance && hits == 0 && lift > 0.01 && load > 1000 && speed < 0.1 && Car.NanResets == nanBefore,
            "Prekážky: koleso na nízkom pni",
            $"peň {height * 100:F0} cm je nižší než svetlá výška {clearance * 100:F1} cm: nárazy karosérie {hits} (má byť 0), zdvih auta {lift * 100:F1} cm (nad 1 cm), "
            + $"zaťaženie predného ľavého kolesa {load:F0} N (nad 1000), rýchlosť {speed:F3} m/s (pod 0.1)");
    }

    // Auto položené stredom na peň alebo kameň: auto sa spustí 1 cm nad vrch veci a sadne si na ňu spodkom, kolesá sú na zemi. Po 3 s sa za ďalšiu
    // sekundu neposunie viac než o 2 cm (rýchlosť jadra sa nemeria, lebo pri oporení o teleso v Jolte ostáva nenulová), nepadlo pod úroveň zeme
    // (neprepadlo cez vec) a nevyletelo. Spustenie z hĺbky vo veci sa nepoužije: Jolt by auto z preniknutia o 15 cm vystrelil o metre vyššie.
    private IEnumerator CarOnObstacle(string what, Undergrowth.SolidShape solid)
    {
        AddTestSolid(solid);
        int contacts = Car.ContactTicks;
        int nanBefore = Car.NanResets;
        double ground = _main.Ground.Sample(0, ObstacleZ).Height;
        double top = solid.Centre.Y + solid.Half.Y - ground;
        Car.PlaceAt(0, ObstacleZ, 0);
        double raise = Math.Max(0, top - _main.Config.BodyClearance + CarOnObstacleGap);
        var start = Car.Vehicle.Position;
        Car.Teleport(new Vec3(start.X, start.Y + raise, start.Z), Car.Vehicle.Orientation, 0, 0);
        yield return Wait(3);
        var settled = Car.Vehicle.Position;
        yield return Wait(1);

        double lift = Car.Vehicle.Position.Y - ground - _restHeight;
        double drift = (Car.Vehicle.Position - settled).Length;
        double tilt = WorldTilt();
        int hits = Car.ContactTicks - contacts;
        ClearTestSolids();
        Check(drift < 0.02 && lift > -0.02 && lift < 0.4 && tilt < 20 && Car.NanResets == nanBefore, $"Prekážky: auto na {what}",
            $"vec {top * 100:F0} cm vysoká pod stredom auta: po 4 s zdvih auta {lift * 100:F1} cm (medzi −2 a 40 cm), za poslednú sekundu posun {drift * 1000:F1} mm (pod 20 mm), "
            + $"náklon {tilt:F1}° (pod 20°), nárazy karosérie {hits}");
    }

    // Prejazd pňa 20 cm ľavým kolesom pri 35 km/h v neutráli: auto sa zdvihne aspoň o 5 cm alebo spomalí aspoň o 2 km/h.
    // Pri tom zmena rýchlosti nad 3 m/s za 0,1 s nastane iba pri náraze karosérie (rastie ContactTicks).
    private IEnumerator CrossStump()
    {
        AddTestSolid(TestStump(_frontLeftWheel.X, CrossStumpZ, CrossHeight, 0.25));
        _command = default;
        Car.PlaceAt(0, CrossStartZ, 0);
        yield return Wait(1);
        Car.Teleport(Car.Vehicle.Position, Car.Vehicle.Orientation, CrossSpeed, 0);
        int contacts = Car.ContactTicks;
        int nanBefore = Car.NanResets;
        var watch = new SpeedWatch();
        double restSum = 0;
        int restCount = 0;
        double maxY = double.NegativeInfinity;
        double before = double.NaN;
        double after = double.PositiveInfinity;
        double axleZ = _frontLeftWheel.Z;
        for (int tick = 0; tick < Ticks(CrossSeconds); tick++)
        {
            yield return null;
            var car = Car.Vehicle;
            double speed = car.LinearVelocity.Length;
            watch.Step(speed, Car.ContactTicks);
            // Základná výška je priemer prvej polovice sekundy, kým je pň ešte ďaleko.
            if (tick >= Ticks(0.3) && tick < Ticks(0.8))
            {
                restSum += car.Position.Y;
                restCount++;
            }

            maxY = Math.Max(maxY, car.Position.Y);
            double toStump = car.Position.Z + axleZ - CrossStumpZ;
            if (double.IsNaN(before) && toStump <= 1.0)
            {
                before = speed;
            }

            if (!double.IsNaN(before))
            {
                after = Math.Min(after, speed);
            }
        }

        double lift = maxY - restSum / restCount;
        double slowdown = before - after;
        int hits = Car.ContactTicks - contacts;
        ClearTestSolids();
        Check(lift >= CrossMinLift || slowdown >= CrossMinSlowdown, "Prekážky: prejazd pňa 20 cm pri 35 km/h",
            $"zdvih auta {lift * 100:F1} cm (aspoň 5 cm) alebo spomalenie {slowdown * 3.6:F1} km/h (aspoň 2 km/h), nárazy karosérie {hits}");
        Check(watch.Violations == 0 && Car.NanResets == nanBefore, "Prekážky: prudká zmena rýchlosti iba pri náraze",
            $"okien 0,1 s s tou zmenou rýchlosti nad 3 m/s bez rastu ContactTicks: {watch.Violations} (má byť 0); najväčšia zmena bez nárazu {watch.WorstFree:F2} m/s, s nárazom {watch.WorstContact:F2} m/s");
    }

    // Trenie dreva v ladení sa dostane ku kolesu: auto stojí na nízkej širokej doske (drevo) a 2 s ide naplno v prvom prevode.
    // Pri nízkom trení dosky je rýchlosť menej než polovica rýchlosti pri vysokom.
    private IEnumerator ObstacleFriction()
    {
        var wood = Tuning.Find(SurfaceSection, "obstacle.wood");
        double ground = _main.Ground.Sample(0, ObstacleZ).Height;
        var board = new Undergrowth.SolidShape(ObstacleShape.Box, false, new Vector3(0, (float)ground, (float)(ObstacleZ - 15)), Basis.Identity, new Vector3(3, 0.03f, 20));
        AddTestSolid(board, false);
        var speeds = new double[2];
        double[] values = [FrictionLow, FrictionHigh];
        for (int run = 0; run < values.Length; run++)
        {
            Tuning.Set(SurfaceSection, "obstacle.wood", values[run]);
            _command = default;
            Car.PlaceAt(0, ObstacleZ, 0);
            yield return Wait(1);
            yield return ShiftToGear(1);
            _command = new DriverCommands { Throttle = 1 };
            yield return Wait(FrictionSeconds);
            speeds[run] = Car.Vehicle.LinearVelocity.Length;
            _command = default;
        }

        Tuning.Set(SurfaceSection, "obstacle.wood", wood.Original);
        ClearTestSolids();
        Check(speeds[1] > 2 && speeds[0] < 0.5 * speeds[1], "Prekážky: trenie z ladenia sa dostane ku kolesu",
            $"po {FrictionSeconds:F0} s plného plynu na doske {speeds[0]:F2} m/s pri trení {FrictionLow} a {speeds[1]:F2} m/s pri {FrictionHigh} (prvá má byť pod polovicou druhej, druhá nad 2 m/s)");
    }

    // Nábeh na pevné veci v lese (kameň, peň, kmeň; po dve z každého druhu s voľným pásom): auto ide 9.3 m/s v neutráli. Prudké
    // zastavenie (zmena rýchlosti nad 3 m/s za 0,1 s) je pri nich len náraz karosérie, takže vždy rastie ContactTicks.
    private IEnumerator ForestApproach()
    {
        var solids = _main.Undergrowth.Solids;
        var trees = ForestArea.Trees;
        var kinds = new[] { (ObstacleShape.Ellipsoid, true), (ObstacleShape.Stump, false), (ObstacleShape.Log, false) };
        int runs = 0;
        int violations = 0;
        int stops = 0;
        double worstFree = 0;
        double worstContact = 0;
        int nanBefore = Car.NanResets;
        var seen = new List<string>();
        foreach (var (shape, stone) in kinds)
        {
            int done = 0;
            for (int i = 0; i < solids.Count && done < ApproachPerKind; i++)
            {
                var solid = solids[i];
                if (solid.Shape != shape || solid.Stone != stone || !ApproachIsClear(i, solids, trees) || ApproachSlopeAt(solid) >= ApproachSlope)
                {
                    continue;
                }

                done++;
                _command = default;
                Car.PlaceAt(solid.Centre.X + ApproachStart, solid.Centre.Z, -Math.PI / 2);
                Car.Teleport(Car.Vehicle.Position, Car.Vehicle.Orientation, ApproachSpeed, 0);
                int contacts = Car.ContactTicks;
                double speedAtEnd = 0;
                var watch = new SpeedWatch();
                for (int tick = 0; tick < Ticks(ApproachSeconds); tick++)
                {
                    yield return null;
                    speedAtEnd = Car.Vehicle.LinearVelocity.Length;
                    watch.Step(speedAtEnd, Car.ContactTicks);
                }

                runs++;
                violations += watch.Violations;
                worstFree = Math.Max(worstFree, watch.WorstFree);
                worstContact = Math.Max(worstContact, watch.WorstContact);
                bool stopped = watch.WorstContact > AbruptChange;
                stops += stopped ? 1 : 0;
                seen.Add($"{shape}#{i} {speedAtEnd:F1} m/s po {Car.ContactTicks - contacts} nárazoch");
            }
        }

        Check(runs > 0 && violations == 0 && Car.NanResets == nanBefore, "Prekážky: nábeh na veci v lese",
            $"{runs} nábehov 9.3 m/s, prudká zmena rýchlosti bez rastu ContactTicks {violations} (má byť 0), najväčšia zmena bez nárazu {worstFree:F2} m/s, "
            + $"s nárazom {worstContact:F2} m/s (nárazom sa auto prudko zastavilo {stops}×); {string.Join("; ", seen)}");
    }

    // Pás pred vecou (od nej 12 m na východ, široký ±1.4 m plus polomer okolia) je bez stromov a iných pevných vecí.
    private static bool ApproachIsClear(int index, IReadOnlyList<Undergrowth.SolidShape> solids, IReadOnlyList<TreeSpot> trees)
    {
        var solid = solids[index];
        double near = solid.Centre.X - 2;
        double far = solid.Centre.X + ApproachStart + 2;
        foreach (var tree in trees)
        {
            if (tree.X + tree.Radius >= near && tree.X - tree.Radius <= far && Math.Abs(tree.Z - solid.Centre.Z) < ApproachCorridor + tree.Radius)
            {
                return false;
            }
        }

        for (int j = 0; j < solids.Count; j++)
        {
            var other = solids[j];
            double reach = Math.Max(other.Half.X, Math.Max(other.Half.Y, other.Half.Z));
            if (j != index && other.Centre.X + reach >= near && other.Centre.X - reach <= far && Math.Abs(other.Centre.Z - solid.Centre.Z) < ApproachCorridor + reach)
            {
                return false;
            }
        }

        return true;
    }

    // Najväčší sklon (tangens) terénu pozdĺž nábehu.
    private double ApproachSlopeAt(Undergrowth.SolidShape solid)
    {
        double steepest = 0;
        for (double x = solid.Centre.X; x <= solid.Centre.X + ApproachStart + 1e-9; x += 0.5)
        {
            var normal = _main.Ground.Sample(x, solid.Centre.Z).Normal;
            steepest = Math.Max(steepest, Math.Sqrt(normal.X * normal.X + normal.Z * normal.Z) / normal.Y);
        }

        return steepest;
    }

    // Peň (zvislý valec) stojí na zemi: spodok je na zemi, vrch o height vyššie.
    private Undergrowth.SolidShape TestStump(double x, double z, double height, double radius)
    {
        double ground = _main.Ground.Sample(x, z).Height;
        return new Undergrowth.SolidShape(ObstacleShape.Stump, false, new Vector3((float)x, (float)(ground + height / 2), (float)z), Basis.Identity,
            new Vector3((float)radius, (float)(height / 2), (float)radius));
    }

    // Kameň (guľa) vyčnieva nad zem o top: stred je o top − radius nad zemou.
    private Undergrowth.SolidShape TestStone(double x, double z, double radius, double top)
    {
        double ground = _main.Ground.Sample(x, z).Height;
        return new Undergrowth.SolidShape(ObstacleShape.Ellipsoid, true, new Vector3((float)x, (float)(ground + top - radius), (float)z), Basis.Identity,
            new Vector3((float)radius, (float)radius, (float)radius));
    }

    // Vec navyše: do poľa prekážok jadra a, ak má teleso, aj do Joltu (tvar z toho istého opisu ako v lese).
    private void AddTestSolid(Undergrowth.SolidShape solid, bool withBody = true)
    {
        _testSolids.Add(solid);
        if (withBody)
        {
            var body = Undergrowth.CreateBody(solid);
            _main.AddChild(body);
            _testBodies.Add(body);
        }

        _main.SetExtraSolids(_testSolids.ToArray());
    }

    private void ClearTestSolids()
    {
        foreach (var body in _testBodies)
        {
            _main.RemoveChild(body);
            body.QueueFree();
        }

        _testBodies.Clear();
        _testSolids.Clear();
        _main.SetExtraSolids(null);
    }

    // Mokrade (AC6): na mriežke 1 m, x od −196 do −98 a |z| ≤ 190, mimo pásu ±8 m od osi cesty a mimo lúky je aspoň 1.2 %
    // plochy nad 0.70, aspoň 50 % pod 0.45 a susedné body sa líšia najviac o 0.17.
    private void WetlandSpread()
    {
        const int x0 = -196;
        const int z0 = -190;
        int nx = -98 - x0 + 1;
        int nz = 190 - z0 + 1;
        var moisture = new double[nx, nz];
        var counted = new bool[nx, nz];
        int area = 0;
        int wet = 0;
        int dry = 0;
        for (int i = 0; i < nx; i++)
        {
            for (int k = 0; k < nz; k++)
            {
                double x = x0 + i;
                double z = z0 + k;
                double u = x - ForestArea.RoadCentre(z);
                if (Math.Abs(u) <= 8 || ForestArea.IsMeadow(u, z))
                {
                    continue;
                }

                counted[i, k] = true;
                moisture[i, k] = ForestArea.MoistureAt(x, z);
                area++;
                wet += moisture[i, k] > 0.70 ? 1 : 0;
                dry += moisture[i, k] < 0.45 ? 1 : 0;
            }
        }

        double step = 0;
        for (int i = 0; i < nx; i++)
        {
            for (int k = 0; k < nz; k++)
            {
                if (!counted[i, k])
                {
                    continue;
                }

                if (i + 1 < nx && counted[i + 1, k])
                {
                    step = Math.Max(step, Math.Abs(moisture[i, k] - moisture[i + 1, k]));
                }

                if (k + 1 < nz && counted[i, k + 1])
                {
                    step = Math.Max(step, Math.Abs(moisture[i, k] - moisture[i, k + 1]));
                }
            }
        }

        double wetShare = (double)wet / area;
        double dryShare = (double)dry / area;
        Check(wetShare >= 0.012 && dryShare >= 0.50 && step <= 0.17, "Mokrade: vlhkosť lesa",
            $"nad 0.70 {wetShare:P1} plochy (aspoň 1.2 %), pod 0.45 {dryShare:P1} (aspoň 50 %), najväčší rozdiel susedov {step:F3} (najviac 0.17)");
    }

    // Vlhkosť pred mokradami a priehlbinami, skopírovaný vzorec ForestArea.MoistureAt: pás cesty, jamy, lúka a okraj oblasti.
    // Nový vzorec sa porovnáva s touto kópiou, nie naopak.
    private static double MoistureBefore(double x, double z)
    {
        double u = x - ForestArea.RoadCentre(z);
        double moisture;
        if (Math.Abs(u) < 1.9)
        {
            moisture = 0.45 + 0.06 * ForestArea.Noise(x, z, 9);
        }
        else if (ForestArea.IsMeadow(u, z))
        {
            moisture = 0.62 - 0.22 * Math.Clamp((-4 - u) / 40, 0, 1);
        }
        else
        {
            moisture = 0.32 + 0.06 * ForestArea.Noise(x, z, 13);
        }

        foreach (var hole in ForestArea.MudHoles)
        {
            moisture += (hole.Moisture - moisture) * ForestArea.HoleWeight(hole, x, z);
        }

        moisture = Math.Clamp(moisture, 0.05, 0.98);
        double edge = (1 - ForestArea.Smoothstep(-98, -93, x)) * (1 - ForestArea.Smoothstep(191, 196, Math.Abs(z)));
        return 0.15 + (moisture - 0.15) * edge;
    }

    // Cesta do 4.9 m od osi (vrátane jám), lúka, stanice a skúšobná dráha: vlhkosť je na 0.001 rovnaká ako pred zmenou.
    private void UnchangedMoisture()
    {
        double worst = 0;
        int points = 0;
        void Compare(double x, double z)
        {
            points++;
            worst = Math.Max(worst, Math.Abs(ForestArea.MoistureAt(x, z) - MoistureBefore(x, z)));
        }

        for (double z = -190; z <= 190; z += 0.5)
        {
            double axis = ForestArea.RoadCentre(z);
            foreach (double u in new[] { -4.9, -4, -3.5, -3.2, -3, -2, -1, 0, 1, 2, 3, 3.5, 4.9 })
            {
                Compare(axis + u, z);
            }
        }

        for (double z = -62; z <= 32; z += 1)
        {
            double axis = ForestArea.RoadCentre(z);
            foreach (double offset in new[] { -4.5, -6, -10, -20, -30, -40 })
            {
                Compare(axis + offset, z);
            }
        }

        foreach (int index in new[] { ForestRoadStation, MeadowStation, MudHoleStation })
        {
            Compare(TestTrack.Stations[index].X, TestTrack.Stations[index].Z);
        }

        double track = Math.Max(Math.Abs(TestTrack.MoistureAt(0, 0) - 0), Math.Abs(TestTrack.MoistureAt(-20, 170) - 0.12));
        worst = Math.Max(worst, track);
        Check(points > 0 && worst <= 0.001, "Mokrade: cesta, jamy, lúka a stanice",
            $"bodov {points} a dve body skúšobnej dráhy, najväčšia odchýlka od vzorca pred zmenou {worst:F6} (najviac 0.001)");
    }

    // Suchý les (AC6): body lesa aspoň 20 m od osi cesty a aspoň 20 m od okraja každej mokrade nemajú blato (MixAt),
    // a stred každej mokrade má vlhkosť aspoň 0.6.
    private void WetlandDry()
    {
        int dry = 0;
        int muddy = 0;
        for (int x = -196; x <= -98; x++)
        {
            for (int z = -190; z <= 190; z++)
            {
                double u = x - ForestArea.RoadCentre(z);
                if (Math.Abs(u) < WetDryRadius || ForestArea.IsMeadow(u, z))
                {
                    continue;
                }

                if (ForestArea.Wetlands.Any(w => Math.Sqrt((x - w.X) * (x - w.X) + (z - w.Z) * (z - w.Z)) < w.Radius + WetDryRadius))
                {
                    continue;
                }

                dry++;
                muddy += ForestArea.MixAt(x, z).Mud > 0 ? 1 : 0;
            }
        }

        double lowest = ForestArea.Wetlands.Min(w => ForestArea.MoistureAt(w.X, w.Z));
        Check(dry > 0 && muddy == 0 && lowest >= 0.6, "Mokrade: suchý les a stredy",
            $"bodov {dry} suchého lesa, z toho s blatom {muddy} (má byť 0), najnižšia vlhkosť v strede mokrade {lowest:F2} (aspoň 0.60)");
    }

    // Mokrade (AC7): vjazd rýchlosťou 10 km/h do mokrade, uviaznutie, spiatočka, navijak a rozbeh vedľa mokrade.
    // Vjazd (x, z, uhol a): smer vjazdu je (sin a, cos a), auto začína polomer mokrade + 3 m pred stredom a ide k nemu.
    private static readonly (double X, double Z, double Degrees)[] DriveIn =
    [
        (-174, -76, 330),
        (-137, 119, 60),
        (-109, -152, 150),
    ];

    // Mokraď, pri ktorej sa skúša rozbeh vedľa.
    private const double LaunchX = -137;
    private const double LaunchZ = 119;
    private const double WetSpeed = 10 * KilometresPerHour;
    private const double DriveStartMargin = 3;
    private const double DriveSeconds = 14;
    private const double DriveFullThrottle = 1;
    private const double DriveCruiseThrottle = 0.2;
    // Uviaznutie: pod 0.3 m/s aspoň 2 s a koleso na vlhkosti aspoň 0.75; spiatočka plynom 0.6 šesť sekúnd posunie auto menej než 1 m.
    private const double WetStuckSpeed = 0.3;
    private const double WetStuckSeconds = 2;
    private const double WetStuckWheel = 0.75;
    private const double WetReverseThrottle = 0.6;
    private const double WetReverseSeconds = 6;
    private const double WetReverseMaxShift = 1;
    private const double WetLowReverseSeconds = 8;
    // Navijak: najviac 4 ťahy; von je, keď sú všetky štyri kolesá pod 0.60.
    private const double WetDryWheel = 0.60;
    private const int WetPulls = 4;
    private const double WetTreeRadius = 0.10;
    private const double WetTreeSpan = 20;
    private const double WetPullBeyond = 3;
    private const double WetPullHeadroom = 0.4;
    private const double WetAssistThrottle = 0.6;
    private const double WetAssistSeconds = 5;
    // Rozbeh: 15 m od okraja mokrade, na suchej zemi, sklon do 8 % v oboch osiach, voľná dráha bez stromov a podrastu.
    private const double WetBeside = 15;
    private const double WetLaunchDry = 0.45;
    private const double WetLaunchSlope = 0.08;
    private const double WetLaunchSeconds = 10;
    private const double WetLaneHalfWidth = 1.2;
    private const double WetLaneLength = 6;
    // Stopa auta: 1.3 m dopredu a dozadu, 0.8 m do strán.
    private const double WetFootAlong = 1.3;
    private const double WetFootSide = 0.8;
    // Suchý les: aspoň 20 m od osi cesty a od okraja každej mokrade.
    private const double WetDryRadius = 20;

    // Vzdialenosť auta od stredu mokrade vo vodorovnej rovine.
    private double DistTo(Wetland wetland)
    {
        var p = Car.Vehicle.Position;
        return Math.Sqrt((p.X - wetland.X) * (p.X - wetland.X) + (p.Z - wetland.Z) * (p.Z - wetland.Z));
    }

    // Vjazd do mokrade (AC7): auto ide 10 km/h z bodu polomer + 3 m pred stredom a plynie, kým neuviazne (pod 0.3 m/s aspoň 2 s).
    // Spiatočka pri 2.2 bar 6 s, potom najprv upustiť kolesá na 0.8 bar a spiatočka 8 s, potom navijak s 0.8 bar; na konci sa vráti
    // nastavený tlak. Ťah sa volí tak, aby lano posunulo auto najďalej od stredu (bez už použitého stromu).
    private IEnumerator WetlandDriveIn((double X, double Z, double Degrees) entry)
    {
        var wetland = ForestArea.Wetlands.First(w => w.X == entry.X && w.Z == entry.Z);
        double angle = entry.Degrees * Math.PI / 180;
        var dir = new Vec3(Math.Sin(angle), 0, Math.Cos(angle));
        string place = $"mokraď ({wetland.X:F0}, {wetland.Z:F0}) vjazd {entry.Degrees:F0}°";
        FlattenForest();
        double startDistance = wetland.Radius + DriveStartMargin;
        Car.PlaceAt(wetland.X - dir.X * startDistance, wetland.Z - dir.Z * startDistance, Math.Atan2(dir.X, -dir.Z));
        Car.Vehicle.TyrePressure = PressureHigh;
        yield return Wait(0.5);
        Car.Teleport(Car.Vehicle.Position, Car.Vehicle.Orientation, WetSpeed, 1);

        bool through = false;
        int slow = 0;
        double finalSpeed = 0;
        for (int i = Ticks(DriveSeconds); i > 0; i--)
        {
            double speed = Car.Vehicle.LinearVelocity.Length;
            _command = new DriverCommands { Throttle = speed < WetSpeed ? DriveFullThrottle : DriveCruiseThrottle };
            yield return null;
            finalSpeed = Car.Vehicle.LinearVelocity.Length;
            var p = Car.Vehicle.Position;
            if ((p.X - wetland.X) * dir.X + (p.Z - wetland.Z) * dir.Z > wetland.Radius)
            {
                through = true;
                break;
            }

            slow = speed < WetStuckSpeed ? slow + 1 : 0;
            if (slow > Ticks(WetStuckSeconds))
            {
                break;
            }
        }

        _command = default;
        bool stuck = !through && slow > Ticks(WetStuckSeconds);
        double wheelAtStuck = WetWheelMax();
        double atStuck = DistTo(wetland);
        double reverseShift = 0;
        if (stuck)
        {
            yield return GearTo(-1);
            yield return DriveAway(WetReverseThrottle, WetReverseSeconds);
            reverseShift = _farthest;
        }

        Check(stuck && wheelAtStuck >= WetStuckWheel && reverseShift < WetReverseMaxShift, $"{place}: uviaznutie a spiatočka pri 2.2 bar",
            through
                ? "auto prešlo mokraďou, neuviazlo"
                : !stuck
                    ? $"neuviazlo do {DriveSeconds:F0} s, posledná rýchlosť {finalSpeed:F1} m/s"
                    : $"pri 2.2 bar uviazlo {atStuck:F1} m od stredu, koleso na vlhkosti {wheelAtStuck:F2} (aspoň 0.75), spiatočka 6 s posunula o {reverseShift:F2} m (menej než 1 m)");
        if (!stuck)
        {
            Car.Vehicle.TyrePressure = _main.Config.TyrePressure;
            Check(false, $"{place}: navijak vytiahne do 4 ťahov pri 0.8 bar", "auto neuviazlo, navijak nebol potrebný");
            yield break;
        }

        // Najprv upustiť kolesá na 0.8 bar a spiatočkou 8 s (bez limitu) auto posunúť, potom navijak s tým istým tlakom.
        Car.Vehicle.TyrePressure = PressureLow;
        yield return DriveAway(WetReverseThrottle, WetLowReverseSeconds);
        double lowShift = _farthest;

        int pulls = 0;
        int last = -1;
        while (WetWheelMax() >= WetDryWheel && pulls < WetPulls)
        {
            yield return GearTo(0);
            int best = -1;
            double bestDistance = DistTo(wetland) + WetPullHeadroom;
            bool bestFront = false;
            for (int i = 0; i < ForestArea.Trees.Count; i++)
            {
                var tree = ForestArea.Trees[i];
                if (i == last || tree.Radius < WetTreeRadius || Math.Abs(tree.Z - wetland.Z) > WetTreeSpan || !PullLine(i, out _, out var pull, out bool front))
                {
                    continue;
                }

                double ex = tree.X - WetPullBeyond * pull.X - wetland.X;
                double ez = tree.Z - WetPullBeyond * pull.Z - wetland.Z;
                double far = Math.Sqrt(ex * ex + ez * ez);
                if (far > bestDistance)
                {
                    bestDistance = far;
                    best = i;
                    bestFront = front;
                }
            }

            if (best < 0)
            {
                Info($"{place}, ťah {pulls + 1}: žiadny ďalší strom s kmeňom aspoň 0.10 m v dosahu lana");
                break;
            }

            pulls++;
            last = best;
            yield return PullOnTree(best, pulls);
            if (WetWheelMax() >= WetDryWheel)
            {
                yield return GearTo(bestFront ? 1 : -1);
                yield return DriveAway(WetAssistThrottle, WetAssistSeconds);
            }
        }

        _main.Winch.Release();
        double after = WetWheelMax();
        Car.Vehicle.TyrePressure = _main.Config.TyrePressure;
        Check(after < WetDryWheel, $"{place}: navijak vytiahne do 4 ťahov pri 0.8 bar",
            $"pri 0.8 bar spiatočka 8 s posunula o {lowShift:F2} m (bez limitu), ťahov {pulls} (najviac 4), najvlhkejšie koleso {after:F2} (pod 0.60)");
    }

    // Sklon pod autom v osi jazdy a kolmo naň (rozdiel výšok v bodoch stôp kolies) je najviac 8 %.
    private static bool GentleSlope(double x, double z, Vec3 dir)
    {
        double along = (ForestArea.HeightAt(x + WetFootAlong * dir.X, z + WetFootAlong * dir.Z, 0)
            - ForestArea.HeightAt(x - WetFootAlong * dir.X, z - WetFootAlong * dir.Z, 0)) / (2 * WetFootAlong);
        double side = (ForestArea.HeightAt(x + WetFootSide * dir.Z, z - WetFootSide * dir.X, 0)
            - ForestArea.HeightAt(x - WetFootSide * dir.Z, z + WetFootSide * dir.X, 0)) / (2 * WetFootSide);
        return Math.Abs(along) <= WetLaunchSlope && Math.Abs(side) <= WetLaunchSlope;
    }

    // Rozbeh (AC7): z kľudu 15 m vedľa mokrade (−137, 119) na suchej zemi, 10 km/h do 10 s.
    private IEnumerator WetlandLaunch()
    {
        var wetland = ForestArea.Wetlands.First(w => w.X == LaunchX && w.Z == LaunchZ);
        string place = $"mokraď ({wetland.X:F0}, {wetland.Z:F0}) rozbeh";
        FlattenForest();
        if (!LaunchSite(wetland, out var start, out var direction))
        {
            Check(false, $"{place}: miesto vedľa", "žiadne miesto 15 m od okraja so suchou stopou, sklonom do 8 % a voľnou dráhou");
            yield break;
        }

        Car.PlaceAt(start.X, start.Z, Math.Atan2(direction.X, -direction.Z));
        yield return Wait(2);
        yield return ShiftToGear(1);
        var from = Car.Vehicle.Position;
        double wheelAtStart = WetWheelMax();
        double launchSeconds = -1;
        double metres = 0;
        _command = new DriverCommands { Throttle = 1 };
        for (int i = Ticks(WetLaunchSeconds); i > 0 && launchSeconds < 0; i--)
        {
            yield return null;
            if (Car.Vehicle.LinearVelocity.Length >= WetSpeed)
            {
                launchSeconds = (Ticks(WetLaunchSeconds) - i + 1) * TickSeconds;
                metres = (Car.Vehicle.Position - from).Length;
            }
        }

        _command = default;
        Check(launchSeconds > 0 && wheelAtStart < WetLaunchDry, $"{place}: 10 km/h do 10 s",
            launchSeconds > 0
                ? $"kolesá na vlhkosti najviac {wheelAtStart:F2} (pod 0.45), sklon do 8 %, na 10 km/h za {launchSeconds:F1} s a {metres:F1} m"
                : $"10 km/h nedosiahnuté do 10 s, kolesá na vlhkosti {wheelAtStart:F2} (pod 0.45)");
    }

    // Miesto 15 m od okraja mokrade: 16 pozícií × 8 smerov; kolesá na vlhkosti pod 0.45, sklon do 8 % a voľná dráha bez stromov a podrastu.
    private bool LaunchSite(Wetland wetland, out Vec3 start, out Vec3 direction)
    {
        for (int k = 0; k < 16; k++)
        {
            double angle = k * Math.PI / 8;
            double outwardX = Math.Sin(angle);
            double outwardZ = Math.Cos(angle);
            double x = wetland.X + (wetland.Radius + WetBeside) * outwardX;
            double z = wetland.Z + (wetland.Radius + WetBeside) * outwardZ;
            double u = x - ForestArea.RoadCentre(z);
            if (!ForestArea.Contains(x, z) || Math.Abs(u) <= 8 || ForestArea.IsMeadow(u, z))
            {
                continue;
            }

            for (int h = 0; h < 8; h++)
            {
                double turn = h * Math.PI / 4;
                var drive = new Vec3(
                    outwardX * Math.Cos(turn) - outwardZ * Math.Sin(turn),
                    0,
                    outwardX * Math.Sin(turn) + outwardZ * Math.Cos(turn));
                if (DryFootprint(x, z, drive) && GentleSlope(x, z, drive) && ClearLane(x, z, drive))
                {
                    start = new Vec3(x, 0, z);
                    direction = drive;
                    return true;
                }
            }
        }

        start = default;
        direction = default;
        return false;
    }

    // Štyri kolesá auta smerujúceho do dir (WetFootSide do strán, WetFootAlong dopredu a dozadu) sú na vlhkosti pod 0.45.
    private bool DryFootprint(double x, double z, Vec3 dir)
    {
        foreach (double side in new[] { -WetFootSide, WetFootSide })
        {
            foreach (double along in new[] { -WetFootAlong, WetFootAlong })
            {
                double px = x + side * dir.Z + along * dir.X;
                double pz = z - side * dir.X + along * dir.Z;
                if (_main.Ground.MoistureAt(px, pz) >= WetLaunchDry)
                {
                    return false;
                }
            }
        }

        return true;
    }

    // Voľná dráha pre auto: žiadny stojaci strom ani podrastová pevná vec v páse WetLaneHalfWidth od osi jazdy
    // (plus polomer), od 3 m za začiatkom po WetLaneLength + 3 m dopredu.
    private bool ClearLane(double x, double z, Vec3 direction)
    {
        for (int i = 0; i < ForestArea.Trees.Count; i++)
        {
            if (!_main.Trees.IsStanding(i))
            {
                continue;
            }

            var tree = ForestArea.Trees[i];
            double dx = tree.X - x;
            double dz = tree.Z - z;
            double along = dx * direction.X + dz * direction.Z;
            double across = Math.Abs(dx * direction.Z - dz * direction.X);
            if (along > -3 && along < WetLaneLength + 3 && across < WetLaneHalfWidth + tree.Radius)
            {
                return false;
            }
        }

        foreach (var solid in _main.Undergrowth.Solids)
        {
            double dx = solid.Centre.X - x;
            double dz = solid.Centre.Z - z;
            double reach = Math.Max(solid.Half.X, solid.Half.Z);
            double along = dx * direction.X + dz * direction.Z;
            double across = Math.Abs(dx * direction.Z - dz * direction.X);
            if (along > -3 && along < WetLaneLength + 3 && across < WetLaneHalfWidth + reach)
            {
                return false;
            }
        }

        return true;
    }

    // Najvyššia vlhkosť pod štyrmi kolesami (zem z mapy, rovnako ako špina auta).
    private double WetWheelMax()
    {
        var car = Car.Vehicle;
        double highest = 0;
        for (int i = 0; i < 4; i++)
        {
            var contact = car.Position + car.Orientation.Rotate(car.GetWheelPose(i).LocalPosition);
            highest = Math.Max(highest, _main.Ground.MoistureAt(contact.X, contact.Z));
        }

        return highest;
    }

    // Mokrade (AC7): tri vjazdy a rozbeh vedľa mokrade (−137, 119).
    private IEnumerator WetlandEscapes()
    {
        foreach (var entry in DriveIn)
        {
            yield return WetlandDriveIn(entry);
        }

        yield return WetlandLaunch();
        FlattenForest();
    }

    // Panel ladenia: každá predpona kľúča vo všetkých dátových súboroch (vozidlo, vodič, povrchy, vzhľad) má slovenský názov skupiny.
    private void TuningGroupTitles()
    {
        var missing = new SortedSet<string>();
        int entries = 0;
        foreach (var entry in _main.Tuning.Entries)
        {
            entries++;
            string prefix = entry.Key.Split('.')[0];
            if (TuningPanel.GroupTitle(entry) == prefix)
            {
                missing.Add(prefix);
            }
        }

        Check(entries > 0 && missing.Count == 0, "Panel ladenia: názvy skupín",
            $"parametrov {entries}, predpony bez slovenského názvu: {(missing.Count == 0 ? "žiadne" : string.Join(", ", missing))} (má byť žiadne)");
    }

    // Sledovanie rýchlosti v okne 0,1 s: zmena nad 3 m/s je v poriadku iba vtedy, keď v okne rástol ContactTicks.
    private sealed class SpeedWatch
    {
        private readonly Queue<(double Speed, int Contacts)> _window = new();

        public int Violations { get; private set; }

        public double WorstFree { get; private set; }

        public double WorstContact { get; private set; }

        public void Step(double speed, int contacts)
        {
            _window.Enqueue((speed, contacts));
            if (_window.Count > Ticks(AbruptWindow) + 1)
            {
                _window.Dequeue();
            }

            if (_window.Count < Ticks(AbruptWindow) + 1)
            {
                return;
            }

            var oldest = _window.Peek();
            double change = Math.Abs(speed - oldest.Speed);
            if (contacts == oldest.Contacts)
            {
                WorstFree = Math.Max(WorstFree, change);
                if (change > AbruptChange)
                {
                    Violations++;
                }
            }
            else
            {
                WorstContact = Math.Max(WorstContact, change);
            }
        }
    }

    // Čas fyziky sa počíta zvlášť pre scenáre v blate: začiatok sa zapamätá a pri konci sa pripočíta rozdiel.
    private (double Sum, int Count) TimingMark() => (_timingSum, _timingSamples);

    private void AddMudTiming((double Sum, int Count) mark)
    {
        _mudSum += _timingSum - mark.Sum;
        _mudCount += _timingSamples - mark.Count;
    }
}
