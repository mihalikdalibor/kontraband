using System;
using System.Diagnostics;
using Godot;
using Kontraband.Physics;
using Quat = Kontraband.Physics.Quat;
using Vec3 = Kontraband.Physics.Vec3;
using Vehicle = Kontraband.Physics.Vehicle;
using static Kontraband.Game.GodotConvert;

namespace Kontraband.Game;

// Teleso v Jolte nesie iba tvar karosérie na nárazy. Pohyb počíta jadro (1000 Hz): teleso dostane rýchlosť, ktorá ho za
// krok sveta prenesie presne na polohu jadra. Ak ho niečo zastaví, rozdiel rýchlostí sa prenesie späť do jadra.
public partial class CarBody : RigidBody3D
{
    // Profil spodku karosérie (z, výška nad zemou). Zdvihnuté nárazníky dávajú nájazdový uhol, bez nich by auto drelo o svah.
    private static readonly (float Z, float H)[] LowerProfile =
    {
        (-0.90f, 0.155f), (1.30f, 0.155f), (2.20f, 0.32f), (2.20f, 0.75f), (-1.90f, 0.75f), (-1.90f, 0.30f),
    };

    // Prvé dva body profilu sú spodok auta; nesú svetlú výšku z konfigurácie, ostatné sú karoséria.
    private const int UnderbodyProfileCount = 2;
    private const float LowerHalfWidth = 0.80f;
    private static readonly Vector3 CabinSize = new(1.30f, 0.60f, 1.90f);
    private const float CabinCentreHeight = 1.05f;
    private const float CabinCentreZ = 0.30f;

    private const double CoreStep = 0.001;
    // Odchýlky od toho, čo teleso dostalo: nad nimi ho niečo zastavilo alebo odtlačilo.
    private const double ImpactVelocityLimit = 0.005;
    private const double ImpactPositionBase = 0.0005;
    private const double ImpactPositionRelative = 1e-6;
    private const double TimingSmoothing = 0.02;
    private const double TwoPi = 2 * Math.PI;

    private readonly ControlShaper _shaper;
    private readonly CollisionShape3D _lowerShape = new();
    private readonly CollisionShape3D _cabinShape = new();
    private readonly WheelPose[] _previousWheels = new WheelPose[4];
    private readonly WheelPose[] _currentWheels = new WheelPose[4];

    private VehicleConfig _config;
    // Rýchlosti zapísané do telesa v poslednom kroku, už zaokrúhlené na float.
    private Vector3 _setVelocity;
    private Vector3 _setAngularVelocity;
    private bool _skipImpactCheck = true;
    private bool _parking;
    private bool _timingStarted;
    private (double X, double Z, double Heading) _lastStation;
    private Vec3 _previousPosition;
    private Vec3 _currentPosition;
    private Quat _previousOrientation = Quat.Identity;
    private Quat _currentOrientation = Quat.Identity;

    public CarBody(VehicleConfig config, IGround ground, ControlConfig controls)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(ground);
        ArgumentNullException.ThrowIfNull(controls);
        _config = config;
        Vehicle = new Vehicle(config, ground);
        _shaper = new ControlShaper(controls);

        GravityScale = 0;
        // Auto naráža na zem, steny, prekážky (vrstva 1) aj na stromy (vrstva 2).
        CollisionMask = 3;
        // Pri 25 m/s preletí teleso za krok sveta asi 0.25 m, čo je viac než dosah kontaktu Jolt; bez CCD preniklo do múru o 0.16 m.
        ContinuousCd = true;
        CanSleep = false;
        LinearDampMode = DampMode.Replace;
        LinearDamp = 0;
        AngularDampMode = DampMode.Replace;
        AngularDamp = 0;
        CenterOfMassMode = CenterOfMassModeEnum.Custom;
        CenterOfMass = Vector3.Zero;
        PhysicsMaterialOverride = new PhysicsMaterial { Friction = 0.5f, Bounce = 0.05f };

        _lowerShape.Shape = new ConvexPolygonShape3D { Points = BuildLowerPoints(config.BodyClearance) };
        _cabinShape.Shape = new BoxShape3D { Size = CabinSize };
        AddChild(_lowerShape);
        AddChild(_cabinShape);
        ApplyConfig(config);
    }

    public Vehicle Vehicle { get; }

    public ControlShaper Shaper => _shaper;

    public Func<DriverCommands>? CommandSource { get; set; }

    // Požadovaný prevod, ktorý prevodovka v kroku odmietla (napr. spiatočka za jazdy); volá sa z _PhysicsProcess.
    public event Action<int>? GearRefused;

    public int NanResets { get; private set; }

    // Kĺzavý priemer času jedného kroku sveta (všetky kroky jadra) v ms.
    public double PhysicsMilliseconds { get; private set; }

    public int ContactTicks { get; private set; }

    public double LastContactSpeed { get; private set; }

    // Najväčší rozdiel polohy telesa a jadra v krokoch bez nárazu (m).
    public double MaxDeviation { get; private set; }

    // Poloha a otočenie jadra vyhladené medzi dvoma krokmi sveta.
    public Transform3D VisualTransform
    {
        get
        {
            double f = InterpolationFraction();
            var position = _previousPosition + (_currentPosition - _previousPosition) * f;
            var orientation = Nlerp(_previousOrientation, _currentOrientation, f);
            return new Transform3D(new Basis(ToGodot(orientation)), ToGodot(position));
        }
    }

    public WheelPose GetVisualWheel(int i)
    {
        if ((uint)i >= (uint)_currentWheels.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(i), i, "Index kolesa musí byť 0 až 3.");
        }

        double f = InterpolationFraction();
        var a = _previousWheels[i];
        var b = _currentWheels[i];
        double spinStep = b.SpinAngle - a.SpinAngle;
        // Kratšia cesta cez 2π, aby koleso pri pretečení nezakrúžilo naspäť.
        spinStep -= TwoPi * Math.Round(spinStep / TwoPi);
        double spin = (a.SpinAngle + spinStep * f) % TwoPi;
        if (spin < 0)
        {
            spin += TwoPi;
        }

        return new WheelPose(
            a.LocalPosition + (b.LocalPosition - a.LocalPosition) * f,
            a.SteerAngle + (b.SteerAngle - a.SteerAngle) * f,
            spin);
    }

    public override void _Ready()
    {
        SyncBodyToCore();
    }

    // Nastaví hmotnosť, zotrvačnosť a tvary podľa konfigurácie; zmena výšky ťažiska posunie auto tak, aby kolesá ostali na mieste.
    public void ApplyConfig(VehicleConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        double cgShift = config.BodyCgHeight - _config.BodyCgHeight;
        bool clearanceChanged = config.BodyClearance != _config.BodyClearance;
        // Opakované volanie s tou istou konfiguráciou nič nezmení, takže poradie volaní nehrá rolu.
        Vehicle.Configure(config);
        _config = config;

        Mass = (float)config.Mass;
        Inertia = new Vector3((float)config.BodyInertiaPitch, (float)config.BodyInertiaYaw, (float)config.BodyInertiaRoll);
        float cg = (float)config.BodyCgHeight;
        _lowerShape.Position = new Vector3(0, -cg, 0);
        _cabinShape.Position = new Vector3(0, CabinCentreHeight - cg, CabinCentreZ);
        if (clearanceChanged)
        {
            _lowerShape.Shape = new ConvexPolygonShape3D { Points = BuildLowerPoints(config.BodyClearance) };
        }

        if (cgShift != 0 && IsInsideTree())
        {
            GlobalPosition += GlobalTransform.Basis.Y * (float)cgShift;
        }
    }

    // Jediný spôsob, ako zvonka zmeniť stav auta za jazdy.
    public void Teleport(Vec3 position, Quat orientation, double forwardSpeed, int gear)
    {
        if (!IsFinite(position) || !IsFinite(orientation) || !double.IsFinite(forwardSpeed))
        {
            throw new ArgumentException("Poloha, otočenie a rýchlosť musia byť konečné čísla.");
        }

        orientation = orientation.Normalized();
        Vehicle.PlaceOnGround(position.X, position.Z, HeadingOf(orientation));
        Vehicle.Position = position;
        Vehicle.Orientation = orientation;
        // Rýchlosť ide v smere skutočného otočenia, preto až po ňom.
        Vehicle.SetForwardSpeed(forwardSpeed, gear);
        _parking = false;
        SyncBodyToCore();
    }

    // Postaví auto na zem, stojí v neutráli so zatiahnutou ručnou, kým hráč nebrzdí, nedá ručnú alebo plyn so zaradeným prevodom.
    public void PlaceAt(double x, double z, double headingRad)
    {
        _lastStation = (x, z, headingRad);
        Vehicle.PlaceOnGround(x, z, headingRad);
        _parking = true;
        SyncBodyToCore();
    }

    // Automatická ručná brzda po postavení na stanicu (nie medzerník); navijak ju zruší pri pripnutí.
    public bool AutomaticHandbrake => _parking;

    public void ReleaseAutomaticHandbrake() => _parking = false;

    public override void _PhysicsProcess(double delta)
    {
        if (!(delta > 0))
        {
            return;
        }

        if (!_skipImpactCheck)
        {
            if (!IsFinite(GlobalPosition) || !IsFinite(LinearVelocity) || !IsFinite(AngularVelocity))
            {
                ResetAfterNan("teleso");
                return;
            }

            TransferImpact();
            // Kreslí sa až potvrdený stav (po náraze), nie predpoveď jadra, ktorú teleso ešte nemusí dosiahnuť.
            StoreVisualState();
        }

        _skipImpactCheck = false;

        var raw = CommandSource?.Invoke() ?? default;
        ApplyParking(ref raw);
        _shaper.Step(raw, Vehicle.ForwardSpeed, _config.BodyWheelbase, _config.SteerMaxAngle, delta, Vehicle.Inputs);
        if (_parking)
        {
            // Zaberie hneď, nie až po nábehu volanom z klávesnice; inak by auto na svahu najprv odišlo.
            Vehicle.Inputs.Handbrake = 1;
        }

        int steps = Math.Max(1, (int)Math.Round(delta / CoreStep));
        double step = delta / steps;
        long started = Stopwatch.GetTimestamp();
        for (int i = 0; i < steps; i++)
        {
            Vehicle.Step(step);
        }

        // Zem sa mení raz za krok sveta, až po krokoch jadra; jej čas patrí do merania kroku.
        Vehicle.DeformGround(delta);
        double milliseconds = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        PhysicsMilliseconds = _timingStarted
            ? PhysicsMilliseconds + (milliseconds - PhysicsMilliseconds) * TimingSmoothing
            : milliseconds;
        _timingStarted = true;
        // Odmietnutý povel na prevod sa zahodí, nezaradí sa sám neskôr.
        if (Vehicle.Inputs.TargetGear != Vehicle.AcceptedGear)
        {
            GearRefused?.Invoke(Vehicle.Inputs.TargetGear);
        }

        Vehicle.Inputs.TargetGear = Vehicle.AcceptedGear;

        if (!CoreIsFinite())
        {
            ResetAfterNan("jadro");
            return;
        }

        WriteVelocities(delta);
    }

    // Čo teleso dostalo a čo sa s ním stalo. Ak sa líši, narazilo a jadro prevezme zmenu rýchlosti aj polohu telesa.
    private void TransferImpact()
    {
        var bodyPosition = ToCore(GlobalPosition);
        var velocityChange = LinearVelocity - _setVelocity;
        var angularChange = AngularVelocity - _setAngularVelocity;
        double error = (bodyPosition - Vehicle.Position).Length;
        double positionLimit = ImpactPositionBase + ImpactPositionRelative * bodyPosition.Length;

        if (velocityChange.Length() > ImpactVelocityLimit || angularChange.Length() > ImpactVelocityLimit || error > positionLimit)
        {
            Vehicle.LinearVelocity += ToCore(velocityChange);
            Vehicle.AngularVelocity += ToCore(angularChange);
            Vehicle.Position = bodyPosition;
            Vehicle.Orientation = ToCore(GlobalTransform.Basis.GetRotationQuaternion()).Normalized();
            ContactTicks++;
            LastContactSpeed = velocityChange.Length();
        }
        else
        {
            MaxDeviation = Math.Max(MaxDeviation, error);
        }
    }

    // Rýchlosti, s ktorými teleso za krok sveta dôjde presne na polohu a do otočenia jadra.
    private void WriteVelocities(double delta)
    {
        var bodyPosition = ToCore(GlobalPosition);
        var velocity = (Vehicle.Position - bodyPosition) / delta;

        var bodyOrientation = ToCore(GlobalTransform.Basis.GetRotationQuaternion()).Normalized();
        var rotation = (Vehicle.Orientation * bodyOrientation.Conjugate()).Normalized();
        if (rotation.W < 0)
        {
            rotation = new Quat(-rotation.W, -rotation.X, -rotation.Y, -rotation.Z);
        }

        double sine = Math.Sqrt(rotation.X * rotation.X + rotation.Y * rotation.Y + rotation.Z * rotation.Z);
        double angle = 2 * Math.Atan2(sine, rotation.W);
        var angularVelocity = angle < 1e-9
            ? Vec3.Zero
            : new Vec3(rotation.X, rotation.Y, rotation.Z) * (angle / (sine * delta));

        LinearVelocity = ToGodot(velocity);
        AngularVelocity = ToGodot(angularVelocity);
        // Porovnáva sa s tým, čo v telese naozaj je (float), nie s hodnotou v double.
        _setVelocity = LinearVelocity;
        _setAngularVelocity = AngularVelocity;
    }

    private void ApplyParking(ref DriverCommands raw)
    {
        if (!_parking)
        {
            return;
        }

        if (raw.Brake > 0 || raw.Handbrake > 0 || (raw.Throttle > 0 && Vehicle.AcceptedGear != 0))
        {
            _parking = false;
            return;
        }

        raw.Handbrake = 1;
    }

    // Teleso na stav jadra, nulové rýchlosti, preskočí sa kontrola nárazu v ďalšom kroku.
    private void SyncBodyToCore()
    {
        if (IsInsideTree())
        {
            GlobalTransform = new Transform3D(new Basis(ToGodot(Vehicle.Orientation)), ToGodot(Vehicle.Position));
        }

        LinearVelocity = Vector3.Zero;
        AngularVelocity = Vector3.Zero;
        _setVelocity = Vector3.Zero;
        _setAngularVelocity = Vector3.Zero;
        _shaper.Reset();
        _currentPosition = Vehicle.Position;
        _currentOrientation = Vehicle.Orientation;
        for (int i = 0; i < _currentWheels.Length; i++)
        {
            _currentWheels[i] = Vehicle.GetWheelPose(i);
        }

        _previousPosition = _currentPosition;
        _previousOrientation = _currentOrientation;
        Array.Copy(_currentWheels, _previousWheels, _currentWheels.Length);
        _skipImpactCheck = true;
    }

    private void StoreVisualState()
    {
        _previousPosition = _currentPosition;
        _previousOrientation = _currentOrientation;
        Array.Copy(_currentWheels, _previousWheels, _currentWheels.Length);
        _currentPosition = Vehicle.Position;
        _currentOrientation = Vehicle.Orientation;
        for (int i = 0; i < _currentWheels.Length; i++)
        {
            _currentWheels[i] = Vehicle.GetWheelPose(i);
        }
    }

    private void ResetAfterNan(string where)
    {
        GD.PushError($"CarBody: stav ({where}) nie je konečný, auto sa vracia na poslednú stanicu.");
        NanResets++;
        PlaceAt(_lastStation.X, _lastStation.Z, _lastStation.Heading);
    }

    private bool CoreIsFinite() =>
        IsFinite(Vehicle.Position) && IsFinite(Vehicle.Orientation) && IsFinite(Vehicle.LinearVelocity)
        && IsFinite(Vehicle.AngularVelocity) && double.IsFinite(Vehicle.EngineRpm);

    private static Vector3[] BuildLowerPoints(double clearance)
    {
        var points = new Vector3[LowerProfile.Length * 2];
        for (int i = 0; i < LowerProfile.Length; i++)
        {
            // Výška je nad zemou, uzol s tvarom je posunutý o −cgHeight, takže počiatok telesa je ťažisko.
            float height = i < UnderbodyProfileCount ? (float)clearance : LowerProfile[i].H;
            points[2 * i] = new Vector3(-LowerHalfWidth, height, LowerProfile[i].Z);
            points[2 * i + 1] = new Vector3(LowerHalfWidth, height, LowerProfile[i].Z);
        }

        return points;
    }

    private static double HeadingOf(Quat orientation)
    {
        var forward = orientation.Rotate(new Vec3(0, 0, -1));
        return Math.Atan2(forward.X, -forward.Z);
    }

    private static double InterpolationFraction() =>
        Math.Clamp(Godot.Engine.GetPhysicsInterpolationFraction(), 0, 1);

    // Normalizovaná lineárna interpolácia kratšou cestou; pri kroku 10 ms je rozdiel oproti slerp nepatrný.
    private static Quat Nlerp(Quat a, Quat b, double f)
    {
        double dot = a.W * b.W + a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        double sign = dot < 0 ? -1 : 1;
        double g = 1 - f;
        return new Quat(
            a.W * g + sign * b.W * f,
            a.X * g + sign * b.X * f,
            a.Y * g + sign * b.Y * f,
            a.Z * g + sign * b.Z * f).Normalized();
    }

    private static bool IsFinite(Vec3 v) => double.IsFinite(v.X) && double.IsFinite(v.Y) && double.IsFinite(v.Z);

    private static bool IsFinite(Quat q) =>
        double.IsFinite(q.W) && double.IsFinite(q.X) && double.IsFinite(q.Y) && double.IsFinite(q.Z);

    private static bool IsFinite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
}
