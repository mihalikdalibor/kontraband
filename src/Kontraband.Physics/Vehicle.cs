namespace Kontraband.Physics;

// Sinkage (m), GroundPressure (Pa), SoilResistance (N) a SoilSlipSpeed (m/s) sú na pevnom povrchu 0.
public readonly record struct WheelTelemetry(
    double NormalForce,
    double LongitudinalForce,
    double LateralForce,
    double SlipRatio,
    double Saturation,
    double SuspensionTravel,
    double SpinRate,
    double Sinkage = 0,
    double GroundPressure = 0,
    double SoilResistance = 0,
    double SoilSlipSpeed = 0);

// Stred kolesa voči ťažisku v osiach auta; natočenie kladné doprava; otočenie v rozsahu 0 až 2π.
public readonly record struct WheelPose(Vec3 LocalPosition, double SteerAngle, double SpinAngle);

public sealed class VehicleInputs
{
    public double Throttle, Brake, Handbrake, Steer;
    public int TargetGear;
    public bool Starter;
}

public sealed partial class Vehicle
{
    private const int WheelCount = 4;
    private const double Gravity = 9.81;
    private const double MaxStep = 0.002;
    // Prienik pneumatiky, nad ktorý sa efektívny polomer už nezmenšuje.
    private const double MaxEffectivePenetration = 0.06;
    // Zaťažené koleso má o pár milimetrov menší polomer než nominálny.
    private const double LoadedRadiusDrop = 0.005;
    private const int MinGear = -1;
    private const int MaxGear = 5;
    private const double RadToRpm = 30 / Math.PI;
    private const double TwoPi = 2 * Math.PI;
    // Spiatočka sa nezaradí, keď auto ide vpred rýchlejšie než toto (m/s).
    private const double ReverseGuardSpeed = 1.5;
    // Jazdný prevod sa nezaradí, keď auto ide vzad rýchlejšie než toto (m/s); pri rozjazde vzad do kopca je bežné.
    private const double ForwardGuardSpeed = 5;
    // ABS zasahuje až nad touto rýchlosťou (m/s).
    private const double AbsMinSpeed = 1.5;

    private static readonly Vec3 ForwardAxis = new(0, 0, -1);
    private static readonly Vec3 RightAxis = new(1, 0, 0);

    // Vstupy orezané v jednom kroku; Inputs ostáva nedotknutý.
    private readonly record struct ClampedInputs(double Throttle, double Brake, double Handbrake, double Steer, int TargetGear, bool Starter);

    private readonly IGround _ground;
    private readonly VehicleInputs _inputs = new();
    private readonly Engine _engine;
    private readonly Transmission _transmission;
    private VehicleConfig _config;
    private DriveSolver _drive = new();
    private readonly Winch _winch;

    private Vec3 _position;
    private Quat _orientation = Quat.Identity;
    private Vec3 _linearVelocity;
    private Vec3 _angularVelocity;
    // Posledný prevod, ktorý ochrana smeru pustila; rozbehnuté radenie sa ňou neruší.
    private int _acceptedGear;

    // Stav kolies v poradí ĽP, PP, ĽZ, PZ.
    private readonly double[] _travel = new double[WheelCount];
    private readonly double[] _travelRate = new double[WheelCount];
    private readonly TyreState[] _tyres = new TyreState[WheelCount];
    // Násobič nožnej brzdy na koleso (ABS); 1 = bez zásahu.
    private readonly double[] _footBrakeScale = new double[WheelCount];

    // Odvodené z configu, prepočíta ich ApplyConfig.
    private readonly Vec3[] _wheelRest = new Vec3[WheelCount];
    private readonly double[] _springPreload = new double[WheelCount];
    private readonly double[] _unsprungMass = new double[WheelCount];
    private readonly double[] _driveShare = new double[WheelCount];

    // Medzivýsledky jedného kroku.
    private Vec3 _up;
    private Vec3 _forward;
    private Vec3 _right;
    private double _bodyForceUp;
    private Vec3 _bodyForceSide;
    private Vec3 _bodyTorque;
    private Vec3 _acceleration;
    private Vec3 _angularAcceleration;
    private readonly Vec3[] _hubOffset = new Vec3[WheelCount];
    private readonly double[] _tyreVerticalForce = new double[WheelCount];
    private readonly double[] _springForce = new double[WheelCount];
    private readonly double[] _tyreTorque = new double[WheelCount];
    private readonly double[] _effectiveRadius = new double[WheelCount];
    private readonly double[] _brakeCapacity = new double[WheelCount];
    // Časť kapacity od nožnej a ručnej brzdy (bez valenia a straty prevodu); podiel na celej kapacite nesie protiklopnú silu.
    private readonly double[] _brakeFriction = new double[WheelCount];
    private readonly double[] _gearing = new double[WheelCount];

    // Telemetria posledného kroku.
    private readonly double[] _normalForce = new double[WheelCount];
    private readonly double[] _longitudinalForce = new double[WheelCount];
    private readonly double[] _lateralForce = new double[WheelCount];
    private readonly double[] _slipRatio = new double[WheelCount];
    // Pozdĺžny smer pneumatiky v rovine styku z posledného kroku (pre skúšky).
    private readonly Vec3[] _tyreAxis = new Vec3[WheelCount];
    private readonly double[] _saturation = new double[WheelCount];
    // Sklz pre ABS: pri brzdení záporný aj pri jazde vzad.
    private readonly double[] _brakeSlip = new double[WheelCount];

    // Pre vizuál: natočenie z posledného kroku a otočenie, ktoré sa vynuluje pri PlaceOnGround.
    private readonly double[] _steerAngle = new double[WheelCount];
    private readonly double[] _spinAngle = new double[WheelCount];

    public Vehicle(VehicleConfig config, IGround ground)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(ground);
        _config = config;
        _ground = ground;
        _soft = ground as DeformableGround;
        _winch = new Winch(this);
        _tyrePressure = config.TyrePressure;
        _engine = new Engine(config);
        _transmission = new Transmission(config);
        ApplyConfig();
        PlaceOnGround(0, 0, 0);
    }

    public VehicleInputs Inputs => _inputs;

    public Winch Winch => _winch;

    internal VehicleConfig Config => _config;

    public void Configure(VehicleConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        // Zmena výšky ťažiska posunie polohu, aby kolesá ostali na mieste.
        double cgShift = config.BodyCgHeight - _config.BodyCgHeight;
        // Tlak nastavený cez TyrePressure ostane, kým sa v configu nezmení tyre.pressure.
        if (config.TyrePressure != _config.TyrePressure)
        {
            _tyrePressure = config.TyrePressure;
        }

        _config = config;
        ApplyConfig();
        _engine.SetConfig(config);
        _transmission.SetConfig(config);
        if (cgShift != 0)
        {
            _position += _orientation.Rotate(Vec3.Up) * cgShift;
        }

        RefreshBodySoil();
    }

    public void PlaceOnGround(double x, double z, double headingRad)
    {
        var sample = _ground.Sample(x, z);
        var normal = sample.Normal;
        _position = new Vec3(x, sample.Height, z) + normal * _config.BodyCgHeight;
        _orientation = (TiltTo(normal) * Quat.FromAxisAngle(Vec3.Up, -headingRad)).Normalized();
        _linearVelocity = Vec3.Zero;
        _angularVelocity = Vec3.Zero;

        Array.Clear(_travel);
        Array.Clear(_travelRate);
        Array.Clear(_tyres);
        Array.Clear(_normalForce);
        Array.Clear(_longitudinalForce);
        Array.Clear(_lateralForce);
        Array.Clear(_slipRatio);
        Array.Clear(_saturation);
        Array.Clear(_brakeSlip);
        Array.Clear(_spinAngle);
        ClearSoftState();
        ClearBodyState();
        Array.Fill(_footBrakeScale, 1.0);
        // Nový riešič zahodí pamätané impulzy brzdy a spojky.
        _drive = new DriveSolver { EngineSpeed = IdleSpeed };
        _engine.Running = true;
        _transmission.Set(0, 0, false);
        _inputs.TargetGear = 0;
        _acceptedGear = 0;
    }

    public void SetForwardSpeed(double metresPerSecond, int gear)
    {
        _linearVelocity = _orientation.Rotate(ForwardAxis) * metresPerSecond;
        _angularVelocity = Vec3.Zero;
        double wheelSpeed = metresPerSecond / (_config.TyreRadius - LoadedRadiusDrop);
        // Nový riešič zahodí impulzy z predošlého stavu.
        _drive = new DriveSolver();
        Array.Fill(_footBrakeScale, 1.0);
        double wheelsAtEngine = 0;
        for (int i = 0; i < WheelCount; i++)
        {
            _drive.WheelSpeed[i] = wheelSpeed;
            _tyres[i] = default;
            wheelsAtEngine += _driveShare[i] * wheelSpeed;
        }

        gear = Math.Clamp(gear, MinGear, MaxGear);
        _inputs.TargetGear = gear;
        _acceptedGear = gear;
        _engine.Running = true;
        _transmission.Set(gear, 0, false);

        double inputSpeed = wheelsAtEngine * _transmission.TotalRatio;
        if (gear != 0 && inputSpeed * RadToRpm >= _config.ClutchBiteRpm)
        {
            _drive.EngineSpeed = Math.Max(IdleSpeed, inputSpeed);
            _transmission.Set(gear, 1, true);
        }
        else
        {
            _drive.EngineSpeed = IdleSpeed;
        }
    }

    public void Step(double dt)
    {
        // !(…) chytí aj NaN
        if (!(dt > 0 && dt <= MaxStep))
        {
            throw new ArgumentOutOfRangeException(nameof(dt), dt, "dt musí byť v intervale (0; 0.002].");
        }

        var input = ClampInputs();
        UpdateAxes();
        AddAerodynamicDrag();
        for (int i = 0; i < WheelCount; i++)
        {
            StepWheel(i, input.Steer, dt);
            ApplySpring(i, dt);
        }

        BodyContacts(dt);
        StepWinch(dt);
        ComputeBodyAcceleration();
        IntegrateWheels(dt);
        IntegrateBody(dt);
        StepDrive(input, dt);
        UpdateSpin(dt);
    }

    public Vec3 Position
    {
        get => _position;
        set => _position = value;
    }

    public Quat Orientation
    {
        get => _orientation;
        set => _orientation = value;
    }

    public Vec3 LinearVelocity
    {
        get => _linearVelocity;
        set => _linearVelocity = value;
    }

    public Vec3 AngularVelocity
    {
        get => _angularVelocity;
        set => _angularVelocity = value;
    }

    public double ForwardSpeed => _linearVelocity.Dot(_orientation.Rotate(ForwardAxis));

    public double TiltDegrees
    {
        get
        {
            var normal = _ground.Sample(_position.X, _position.Z).Normal;
            double cosine = _orientation.Rotate(Vec3.Up).Dot(normal);
            return Math.Acos(Math.Clamp(cosine, -1, 1)) * 180 / Math.PI;
        }
    }

    public double EngineRpm => Math.Max(0, _drive.EngineSpeed * RadToRpm);

    public bool EngineRunning => _engine.Running;

    public int Gear => _transmission.Gear;

    // Prevod, ktorý prevodovka naozaj prijala; odmietnutý povel ho nezmení.
    public int AcceptedGear => _acceptedGear;

    public bool IsShifting => _transmission.IsShifting;

    public double ClutchEngagement => _transmission.Engagement;

    public WheelTelemetry GetWheel(int index)
    {
        if ((uint)index >= WheelCount)
        {
            throw new ArgumentOutOfRangeException(nameof(index), index, "Index kolesa musí byť 0 až 3.");
        }

        return new WheelTelemetry(
            _normalForce[index],
            _longitudinalForce[index],
            _lateralForce[index],
            _slipRatio[index],
            _saturation[index],
            _travel[index],
            _drive.WheelSpeed[index],
            _sinkage[index],
            _groundPressure[index],
            _soilResistance[index],
            _soilSlipSpeed[index]);
    }

    // Sila pruženia kolesa z posledného kroku (kladná tlačí karosériu hore); pre skúšky.
    internal double SpringForce(int index) => _springForce[index];

    public WheelPose GetWheelPose(int index)
    {
        if ((uint)index >= WheelCount)
        {
            throw new ArgumentOutOfRangeException(nameof(index), index, "Index kolesa musí byť 0 až 3.");
        }

        var rest = _wheelRest[index];
        return new WheelPose(new Vec3(rest.X, rest.Y + _travel[index], rest.Z), _steerAngle[index], _spinAngle[index]);
    }

    private void ApplyConfig()
    {
        var c = _config;
        double sprungMassUnloaded = c.SprungMass - c.MassCargo;
        for (int i = 0; i < WheelCount; i++)
        {
            bool front = i < 2;
            double share = front ? c.BodyFrontShare : 1 - c.BodyFrontShare;
            double unsprung = front ? c.WheelUnsprungFront : c.WheelUnsprungRear;
            double preload = sprungMassUnloaded * Gravity * share / 2;
            double load = preload + unsprung * Gravity;
            double track = front ? c.BodyTrackFront : c.BodyTrackRear;

            double x = (i & 1) == 0 ? -track / 2 : track / 2;
            double y = c.TyreRadius - load / c.TyreVerticalStiffness - c.BodyCgHeight;
            double z = front ? -c.A : c.B;

            _wheelRest[i] = new Vec3(x, y, z);
            _springPreload[i] = preload;
            _unsprungMass[i] = unsprung;
        }

        _driveShare[0] = c.DriveShareFL;
        _driveShare[1] = c.DriveShareFR;
        _driveShare[2] = c.DriveShareRL;
        _driveShare[3] = c.DriveShareRR;
        UpdateTyrePressure();
    }

    // Otáčky motora na voľnobehu v rad/s.
    private double IdleSpeed => _config.EngineIdleRpm / RadToRpm;

    private ClampedInputs ClampInputs()
    {
        var i = _inputs;
        return new ClampedInputs(
            Clamp(i.Throttle, 0, 1),
            Clamp(i.Brake, 0, 1),
            Clamp(i.Handbrake, 0, 1),
            Clamp(i.Steer, -1, 1),
            Math.Clamp(i.TargetGear, MinGear, MaxGear),
            i.Starter);
    }

    private static double Clamp(double value, double min, double max) =>
        double.IsNaN(value) ? 0 : Math.Clamp(value, min, max);

    private void UpdateAxes()
    {
        _up = _orientation.Rotate(Vec3.Up);
        _forward = _orientation.Rotate(ForwardAxis);
        _right = _orientation.Rotate(RightAxis);
        _bodyForceUp = 0;
        _bodyForceSide = Vec3.Zero;
        _bodyTorque = Vec3.Zero;
    }

    private void AddAerodynamicDrag()
    {
        var c = _config;
        var drag = _linearVelocity * (-0.5 * c.AeroAirDensity * c.AeroCd * c.AeroArea * _linearVelocity.Length);
        double along = drag.Dot(_up);
        _bodyForceUp += along;
        _bodyForceSide += drag - _up * along;
    }

    private void StepWheel(int i, double steer, double dt)
    {
        var c = _config;
        var rest = _wheelRest[i];
        var r = _orientation.Rotate(new Vec3(rest.X, rest.Y + _travel[i], rest.Z));
        _hubOffset[i] = r;

        var hub = _position + r;
        double delta = SteerAngle(i, steer);
        if (_soft is not null)
        {
            CollectObstacles(i, hub);
            // Mäkká zem kdekoľvek pod odtlačkom kolesa znamená model stĺpikov, aby sila na hranici povrchov nepreskočila.
            if (FindSoftPoint(hub, delta, out var softPoint))
            {
                StepWheelSoft(i, delta, dt, r, hub, softPoint);
                return;
            }

            // Prekážka pri kolese na pevnom povrchu: model stĺpikov bez zeme, aby sila pri nábehu na prekážku nepreskočila.
            if (_obstacleCount[i] > 0)
            {
                StepWheelSoft(i, delta, dt, r, hub, hub, false);
                return;
            }
        }

        LeaveSoftGround(i);
        var ground = _ground.Sample(hub.X, hub.Z);
        var n = ground.Normal;
        double d = (hub.Y - ground.Height) * n.Y;

        _steerAngle[i] = delta;
        // Koleso je disk so šírkou, nie guľa: na boku ho drží hrana, nie celý polomer.
        var axle = _right * Math.Cos(delta) - _forward * Math.Sin(delta);
        double support = WheelSupport(Math.Abs(axle.Dot(n)));
        double penetration = support - d;

        var travelVelocity = _up * _travelRate[i];
        var hubVelocity = _linearVelocity + _angularVelocity.Cross(r) + travelVelocity;
        double fz = penetration > 0
            ? Math.Max(0, _tyreStiffness * penetration - c.TyreVerticalDamping * hubVelocity.Dot(n))
            : 0;

        var f = InGroundPlane(_forward * Math.Cos(delta) + _right * Math.Sin(delta), n);
        var lateral = f.Cross(n);
        var contact = r - n * d;
        var contactVelocity = _linearVelocity + _angularVelocity.Cross(contact) + travelVelocity;
        double re = support - Math.Clamp(penetration, 0, MaxEffectivePenetration) / 3;

        double vx = contactVelocity.Dot(f);
        double vy = contactVelocity.Dot(lateral);
        double surfaceSpeed = _drive.WheelSpeed[i] * re;
        var tyre = TyreModel.Step(ref _tyres[i], c, fz, vx, vy, surfaceSpeed, ground.FrictionScale, dt, _tyreStiffnessScale);

        ApplyTyreForce(i, tyre, fz, n, f, lateral, contact, re, surfaceSpeed, vx);
    }

    // Poloha stredu kolesa nad najnižším bodom: koleso je disk so šírkou, na naklonenej osi ho drží hrana.
    private double WheelSupport(double axleTilt)
    {
        double tilt = Math.Clamp(axleTilt, 0, 1);
        double halfWidth = _config.TyreWidth / 2;
        return (_config.TyreRadius - halfWidth) * Math.Sqrt(1 - tilt * tilt) + halfWidth;
    }

    // Silu pneumatiky pripočíta k telesu a zapíše telemetriu kolesa; spoločné pre pevnú aj mäkkú zem.
    private void ApplyTyreForce(int i, in TyreForce tyre, double fz, Vec3 n, Vec3 f, Vec3 lateral, Vec3 contact, double re, double surfaceSpeed, double vx)
    {
        var force = n * fz + f * tyre.Fx + lateral * tyre.Fy;
        double forceUp = force.Dot(_up);
        var forceSide = force - _up * forceUp;
        _bodyForceSide += forceSide;
        _bodyTorque += contact.Cross(forceSide);

        _tyreVerticalForce[i] = forceUp;
        _tyreTorque[i] = -tyre.Fx * re;
        _effectiveRadius[i] = re;

        _tyreAxis[i] = f;
        _normalForce[i] = fz;
        _longitudinalForce[i] = tyre.Fx;
        _lateralForce[i] = tyre.Fy;
        _saturation[i] = tyre.Saturation;
        _slipRatio[i] = (surfaceSpeed - vx) / Math.Max(Math.Max(Math.Abs(vx), Math.Abs(surfaceSpeed)), 0.5);
        _brakeSlip[i] = vx < 0 ? -_slipRatio[i] : _slipRatio[i];
    }

    // Ackermann: vnútorné koleso sa natáča viac. Zadné kolesá sa nenatáčajú.
    private double SteerAngle(int wheel, double steer)
    {
        if (wheel > 1)
        {
            return 0;
        }

        var c = _config;
        double t = Math.Tan(steer * c.SteerMaxAngle);
        double k = c.BodyTrackFront / (2 * c.BodyWheelbase);
        return wheel == 0 ? Math.Atan(t / (1 + t * k)) : Math.Atan(t / (1 - t * k));
    }

    private static Vec3 InGroundPlane(Vec3 direction, Vec3 normal)
    {
        var projected = direction - normal * direction.Dot(normal);
        double length = projected.Length;
        if (length > 1e-6)
        {
            return projected / length;
        }

        // Auto stojí na nose alebo na chvoste: smer kolesa je ľubovoľný v rovine zeme.
        var axis = Math.Abs(normal.X) < 0.9 ? RightAxis : ForwardAxis;
        return normal.Cross(axis).Normalized();
    }

    private void ApplySpring(int i, double dt)
    {
        var c = _config;
        bool front = i < 2;
        double s = _travel[i];
        double rate = _travelRate[i];
        double spring = front ? c.SuspSpringFront : c.SuspSpringRear;
        double damper = rate > 0
            ? (front ? c.SuspBumpFront : c.SuspBumpRear)
            : (front ? c.SuspReboundFront : c.SuspReboundRear);
        double antiRoll = front ? c.SuspAntiRollFront : c.SuspAntiRollRear;

        double force = _springPreload[i] + spring * s + damper * rate + antiRoll * (s - _travel[i ^ 1]);
        // Doraz tlmí, ale nikdy nepotiahne späť: príspevok je na hornom dorazu aspoň 0, na dolnom najviac 0.
        // Tlmenie dorazu nabieha od prvých milimetrov stlačenia, inak by náraz na hrboľ dal ostrú špičku zrýchlenia.
        if (s > c.SuspTravelBump)
        {
            double depth = s - c.SuspTravelBump;
            // Pri návrate z dorazu (rýchlosť nadol) sa tlmenie nenábieha, ale je vyššie: gumový doraz stráca energiu pri uvoľnení.
            double share = rate > 0 ? StopDampingShare(depth, c) : c.SuspStopReboundRatio;
            force += Math.Max(0, c.SuspStopStiffness * depth + c.SuspStopDamping * rate * share);
        }
        else if (s < -c.SuspTravelRebound)
        {
            double depth = -c.SuspTravelRebound - s;
            double share = rate < 0 ? StopDampingShare(depth, c) : c.SuspStopReboundRatio;
            force += Math.Min(0, c.SuspStopStiffness * (s + c.SuspTravelRebound) + c.SuspStopDamping * rate * share);
        }

        // Protiklopná geometria: brzdná sila kolesa sa cez závesy prenesie na karosériu. Pri brzdení vpred ťahá predok hore a zadok dole.
        double brakeForce = BrakeForce(i, dt);
        force += front ? -brakeForce * c.SuspAntiDiveFront : brakeForce * c.SuspAntiLiftRear;

        _springForce[i] = force;
        _bodyForceUp += force;
        _bodyTorque += _hubOffset[i].Cross(_up * force);
    }

    // Nábeh tlmenia dorazu: 0 až 1 podľa hĺbky stlačenia dorazu; nulový nábeh znamená plné tlmenie hneď.
    private static double StopDampingShare(double depth, VehicleConfig c) =>
        c.SuspStopDampingRamp > 0 ? Math.Min(1, depth / c.SuspStopDampingRamp) : 1;

    // Pozdĺžna brzdná sila kolesa, záporná pri brzdení vpred. Impulz brzdy je z predošlého kroku, rovnako aj kapacita, ktorej podiel počítame.
    private double BrakeForce(int i, double dt)
    {
        double capacity = _brakeCapacity[i];
        double radius = _effectiveRadius[i];
        if (capacity <= 0 || radius <= 0)
        {
            return 0;
        }

        // Impulz nesie aj valenie a stratu prevodu; na protiklopnú silu sa zarátava iba podiel trenia brzdy.
        return _brakeFriction[i] / capacity * _drive.BrakeImpulse(i) / dt / radius;
    }

    private void ComputeBodyAcceleration()
    {
        var c = _config;
        var gravity = new Vec3(0, -Gravity, 0);
        double gravityUp = gravity.Dot(_up);

        // Vo vodorovnej rovine sa hýbe celá hmotnosť, zvislo iba odpružená.
        _acceleration = _up * (_bodyForceUp / c.SprungMass + gravityUp)
            + _bodyForceSide / c.Mass
            + (gravity - _up * gravityUp);

        var inverse = _orientation.Conjugate();
        var torque = inverse.Rotate(_bodyTorque);
        var omega = inverse.Rotate(_angularVelocity);
        // Lokálne osi (x, y, z) majú zotrvačnosti (Pitch, Yaw, Roll).
        var inertia = new Vec3(c.BodyInertiaPitch, c.BodyInertiaYaw, c.BodyInertiaRoll);
        var momentum = new Vec3(inertia.X * omega.X, inertia.Y * omega.Y, inertia.Z * omega.Z);
        var net = torque - omega.Cross(momentum);
        _angularAcceleration = _orientation.Rotate(new Vec3(net.X / inertia.X, net.Y / inertia.Y, net.Z / inertia.Z));
    }

    private void IntegrateWheels(double dt)
    {
        double gravityUp = -Gravity * _up.Y;
        for (int i = 0; i < WheelCount; i++)
        {
            var r = _hubOffset[i];
            var atWheel = _acceleration + _angularAcceleration.Cross(r) + _angularVelocity.Cross(_angularVelocity.Cross(r));
            double acceleration = (_tyreVerticalForce[i] - _springForce[i]) / _unsprungMass[i] + gravityUp - atWheel.Dot(_up);
            _travelRate[i] += acceleration * dt;
            _travel[i] += _travelRate[i] * dt;
        }
    }

    private void IntegrateBody(double dt)
    {
        _linearVelocity += _acceleration * dt;
        _position += _linearVelocity * dt;
        _angularVelocity += _angularAcceleration * dt;

        var w = _angularVelocity;
        var rate = new Quat(0, w.X, w.Y, w.Z) * _orientation;
        var q = _orientation;
        _orientation = new Quat(
            q.W + 0.5 * dt * rate.W,
            q.X + 0.5 * dt * rate.X,
            q.Y + 0.5 * dt * rate.Y,
            q.Z + 0.5 * dt * rate.Z).Normalized();
    }

    private void ComputeBrakeCapacity(ClampedInputs input)
    {
        var c = _config;
        double front = input.Brake * c.BrakeFrontMax;
        double rearDemand = front * c.BrakeRearRatio;
        double rearFoot = Math.Min(rearDemand, c.BrakeRearKnee)
            + Math.Max(0, rearDemand - c.BrakeRearKnee) * c.BrakeRearKneeSlope;
        double handbrake = input.Handbrake * c.BrakeHandbrakeMax;

        double speed = Math.Abs(ForwardSpeed) / 50;
        double rolling = c.TyreRollingResistance * (1 + 0.5 * speed * speed) * _rollingScale;
        for (int i = 0; i < WheelCount; i++)
        {
            // ABS mení iba nožnú brzdu; ručná brzda a valenie zostávajú.
            double foot = (i < 2 ? front : rearFoot) * _footBrakeScale[i];
            _brakeFriction[i] = foot + (i < 2 ? 0 : handbrake);
            _brakeCapacity[i] = _brakeFriction[i] + rolling * _normalForce[i] * _effectiveRadius[i];
        }
    }

    // ABS: pri blížiacom sa zablokovaní nožnú brzdu povolí, pri malom sklze ju zase pridá.
    private void UpdateAbs(double dt)
    {
        var c = _config;
        if (c.AbsEnabled >= 0.5 && Math.Abs(ForwardSpeed) > AbsMinSpeed)
        {
            for (int i = 0; i < WheelCount; i++)
            {
                if (_brakeSlip[i] < -c.AbsSlipRelease)
                {
                    _footBrakeScale[i] -= c.AbsReleaseRate * dt;
                }
                else if (_brakeSlip[i] > -c.AbsSlipApply)
                {
                    _footBrakeScale[i] += c.AbsApplyRate * dt;
                }

                _footBrakeScale[i] = Math.Clamp(_footBrakeScale[i], 0, 1);
            }
        }
        else
        {
            Array.Fill(_footBrakeScale, 1.0);
        }
    }

    // Poradie ako v prototype: prevodovka, motor a spojka z aktuálnych otáčok, brzdy so stratou prevodu, riešič.
    private void StepDrive(ClampedInputs input, double dt)
    {
        var c = _config;
        double engineRpm = _drive.EngineSpeed * RadToRpm;

        double wheelsAtEngine = 0;
        for (int i = 0; i < WheelCount; i++)
        {
            wheelsAtEngine += _driveShare[i] * _drive.WheelSpeed[i];
        }

        double inputRpm = wheelsAtEngine * _transmission.TotalRatio * RadToRpm;
        _transmission.Step(dt, engineRpm, inputRpm, GuardedTargetGear(input.TargetGear), input.Throttle, !_engine.Running && !input.Starter);

        double ratio = _transmission.TotalRatio;
        for (int i = 0; i < WheelCount; i++)
        {
            _gearing[i] = _driveShare[i] * ratio;
        }

        double throttle = _transmission.IsShifting ? 0 : input.Throttle;
        double engineTorque = _engine.CombustionTorque(engineRpm, throttle, input.Starter);
        double engineFriction = _engine.Friction(engineRpm);
        double clutchCapacity = _transmission.Gear == 0 ? 0 : _transmission.Engagement * c.ClutchMaxTorque;

        UpdateAbs(dt);
        // Strata prevodu brzdí kolesá úmerne momentu spojky z minulého kroku.
        ComputeBrakeCapacity(input);
        double loss = 1 - c.GearboxEfficiency;
        double clutchTorque = _drive.ClutchTorque;
        for (int i = 0; i < WheelCount; i++)
        {
            _brakeCapacity[i] += loss * Math.Abs(clutchTorque * _gearing[i]);
        }

        _drive.Step(dt, c.EngineInertia, c.WheelInertia, engineTorque, engineFriction, clutchCapacity, _gearing, _tyreTorque, _brakeCapacity);
    }

    private void UpdateSpin(double dt)
    {
        for (int i = 0; i < WheelCount; i++)
        {
            double angle = (_spinAngle[i] + _drive.WheelSpeed[i] * dt) % TwoPi;
            if (angle < 0)
            {
                angle += TwoPi;
            }

            // Malé záporné číslo sa pri pripočítaní 2π môže zaokrúhliť presne na 2π.
            _spinAngle[i] = angle >= TwoPi ? 0 : angle;
        }
    }

    // Spiatočka za jazdy vpred a jazdné prevody za rýchlej jazdy vzad sa nezaradia; neutrál je vždy povolený.
    private int GuardedTargetGear(int target)
    {
        if (target == _acceptedGear)
        {
            return target;
        }

        double speed = ForwardSpeed;
        if ((target < 0 && speed > ReverseGuardSpeed) || (target > 0 && speed < -ForwardGuardSpeed))
        {
            return _acceptedGear;
        }

        _acceptedGear = target;
        return target;
    }

    // Natočí os hore na normálu zeme.
    private static Quat TiltTo(Vec3 normal)
    {
        var axis = Vec3.Up.Cross(normal);
        double sine = axis.Length;
        if (sine < 1e-12)
        {
            return Quat.Identity;
        }

        return Quat.FromAxisAngle(axis, Math.Atan2(sine, Vec3.Up.Dot(normal)));
    }
}
