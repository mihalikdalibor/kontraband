namespace Kontraband.Physics;

// Karoséria na mäkkej zemi: spodok, boky a strecha tlačia do zeme a navijak ťahá v háku.
public sealed partial class Vehicle
{
    // Svetlá výška, pre ktorú je tabuľka bodov karosérie (m).
    private const double TableClearance = 0.155;

    // Prvých toľko bodov tabuľky je spodok (10 radov po 4 bodoch); len ten sa posúva o svetlú výšku.
    private const int UnderbodyCount = 40;

    // Plocha bodu spodku, boku a strechy (m²).
    private const double UnderbodyArea = 0.15;
    private const double SideArea = 0.1;

    // Tlak zeme rastie s prienikom bodu (Pa na meter). Tlmenie kontaktu (N·s/m) je najviac BodyDampingMax
    // a najviac BodyDampingFactor násobok nosnosti bodu.
    private const double BodyPressureStiffness = 1.5e6;
    private const double BodyDampingMax = 4000;
    private const double BodyDampingFactor = 4;

    // Tlmenie šmyku bodu (N·s/m na newton normálnej sily).
    private const double BodySlideDamping = 0.02;

    // Štetiny: tuhosť (N/m na newton normálnej sily) je BristleGain / BristleScale; nasýtia sa asi po centimetri.
    private const double BristleGain = 40;
    private const double BristleScale = 0.4;

    // Šírka karosérie pre stav zeme (m).
    private const double BodySoilWidth = 0.4;

    // Háky navijaka v osiach auta od ťažiska: výška nad zemou (m) a poloha v z (vpredu záporná, m).
    private const double WinchHookHeight = 0.35;
    private const double WinchFrontHookZ = -1.9;
    private const double WinchRearHookZ = 2.2;

    // Bod karosérie v osiach auta: x, výška nad zemou v kľude (m), z a plocha (m²).
    private readonly record struct BodyPoint(double X, double Height, double Z, double Area);

    private static readonly BodyPoint[] BodyPoints = MakeBodyPoints();

    private readonly Vec3[] _bristle = new Vec3[BodyPoints.Length];

    // Stav zeme pod karosériou pre trávu a hlinu; počíta ich RefreshBodySoil.
    private SoilState _bodyGrass;
    private SoilState _bodyDirt;

    // Sila zeme na karosériu (N) a počet bodov v styku z posledného kroku jadra (1 ms).
    public double BodyGroundLoad { get; private set; }

    public int BodyGroundContacts { get; private set; }

    // Karoséria na mäkkej zemi: body v styku tlačia zem a trú sa o ňu. Na pevnom povrchu sa nerobí nič.
    private void BodyContacts(double dt)
    {
        BodyGroundLoad = 0;
        BodyGroundContacts = 0;
        if (_soft is null)
        {
            return;
        }

        for (int k = 0; k < BodyPoints.Length; k++)
        {
            ApplyBodyPoint(k, dt);
        }
    }

    private void ApplyBodyPoint(int k, double dt)
    {
        var point = BodyPoints[k];
        double height = point.Height + (k < UnderbodyCount ? _config.BodyClearance - TableClearance : 0);
        var r = _orientation.Rotate(new Vec3(point.X, height - _config.BodyCgHeight, point.Z));
        var w = _position + r;
        byte surface = _soft!.GetSurface(w.X, w.Z);
        if (!SoilConfig.IsSoft(surface))
        {
            _bristle[k] = Vec3.Zero;
            return;
        }

        var ground = _soft.BaseSample(w.X, w.Z);
        _soft.SampleCell(w.X, w.Z, out double dh, out double compaction, out double kneading, out _, out _);
        double penetration = (ground.Height + dh - w.Y) * ground.Normal.Y;
        if (penetration <= 0)
        {
            _bristle[k] = Vec3.Zero;
            return;
        }

        var soil = BodySoil(surface);
        double pressure = Math.Min(BodyPressureStiffness * penetration, soil.Yield(compaction + penetration, -dh + penetration, kneading));
        double support = pressure * point.Area;
        var velocity = _linearVelocity + _angularVelocity.Cross(r);
        double normalSpeed = velocity.Dot(ground.Normal);
        double normalForce = Math.Max(0, support - Math.Min(BodyDampingMax, support * BodyDampingFactor) * normalSpeed);
        var tangentSpeed = velocity - ground.Normal * normalSpeed;
        var friction = BodyFriction(k, normalForce, tangentSpeed, dt);

        BodyGroundLoad += normalForce;
        BodyGroundContacts++;
        AddForceAt(r, ground.Normal * normalForce + friction);
    }

    // Trenie bodu: štetina sa natiahne, kým sila neprekročí trenie, potom bod šmýka.
    private Vec3 BodyFriction(int k, double normalForce, Vec3 tangentSpeed, double dt)
    {
        double stiffness = BristleGain * normalForce / BristleScale;
        var bristle = _bristle[k] + tangentSpeed * dt;
        double limit = _config.BodyGroundFriction * normalForce;
        double force = stiffness * bristle.Length;
        if (force > limit && force > 0)
        {
            bristle = bristle * (limit / force);
        }

        _bristle[k] = bristle;
        return bristle * -stiffness - tangentSpeed * (BodySlideDamping * normalForce);
    }

    // Stav zeme pod karosériou sa počíta iba pri zmene zeme, nastavení a na konci DeformGround, nie pre každý bod a krok.
    private void RefreshBodySoil()
    {
        if (_soft is null)
        {
            return;
        }

        double moisture = _soft.MoistureAt(_position.X, _position.Z);
        _bodyGrass = _soft.Config.StateFor(SoilConfig.Grass, moisture, BodySoilWidth);
        _bodyDirt = _soft.Config.StateFor(SoilConfig.Dirt, moisture, BodySoilWidth);
    }

    private SoilState BodySoil(byte surface) => surface == SoilConfig.Grass ? _bodyGrass : _bodyDirt;

    // Po PlaceOnGround karoséria nič netlačí a navijak sa uvoľní.
    private void ClearBodyState()
    {
        Array.Clear(_bristle);
        BodyGroundLoad = 0;
        BodyGroundContacts = 0;
        _winch.Release();
        RefreshBodySoil();
    }

    // Sila v bode r od ťažiska: zložka nahor ide do odpruženej hmotnosti, vodorovná do pohybu a moment do otáčania.
    private void AddForceAt(Vec3 r, Vec3 force)
    {
        double up = force.Dot(_up);
        _bodyForceUp += up;
        _bodyForceSide += force - _up * up;
        _bodyTorque += r.Cross(force);
    }

    // Ťah navijaka pôsobí v háku, ku ktorému je lano pripnuté.
    private void StepWinch(double dt)
    {
        if (!_winch.Attached)
        {
            return;
        }

        var r = _orientation.Rotate(WinchHookOffset(_winch.AtFront));
        var hook = _position + r;
        var hookVelocity = _linearVelocity + _angularVelocity.Cross(r);
        AddForceAt(r, _winch.Step(dt, hook, hookVelocity));
    }

    // Svetová poloha predného alebo zadného háku navijaka.
    internal Vec3 WinchHook(bool front) => _position + _orientation.Rotate(WinchHookOffset(front));

    private Vec3 WinchHookOffset(bool front) =>
        new(0, WinchHookHeight - _config.BodyCgHeight, front ? WinchFrontHookZ : WinchRearHookZ);

    // Tabuľka bodov pre svetlú výšku 0.155 m: najprv spodok (10 radov po 4), potom boky a strecha.
    private static BodyPoint[] MakeBodyPoints()
    {
        var points = new List<BodyPoint>();
        double[] rows = { -1.85, -1.4, -0.9, -0.45, 0, 0.45, 0.9, 1.3, 1.75, 2.18 };
        double[] columns = { -0.5, -0.18, 0.18, 0.5 };
        foreach (double z in rows)
        {
            double height = UnderbodyHeight(z);
            foreach (double x in columns)
            {
                points.Add(new BodyPoint(x, height, z, UnderbodyArea));
            }
        }

        foreach (double x in new[] { -0.8, 0.8 })
        {
            foreach (double z in new[] { -1.8, -0.7, 0.3, 1.3, 2.1 })
            {
                points.Add(new BodyPoint(x, 0.45, z, SideArea));
            }

            foreach (double z in new[] { -1.8, 0, 2.1 })
            {
                points.Add(new BodyPoint(x, 0.75, z, SideArea));
            }
        }

        foreach (double x in new[] { -0.62, 0.62 })
        {
            foreach (double z in new[] { -0.6, 0.3, 1.2 })
            {
                points.Add(new BodyPoint(x, 1.35, z, SideArea));
            }
        }

        return points.ToArray();
    }

    // Výška spodku nad zemou v kľude: vpredu a vzadu sa spodok zdvíha.
    private static double UnderbodyHeight(double z)
    {
        if (z < -0.9)
        {
            return TableClearance + (-0.9 - z) * 0.145;
        }

        return z > 1.3 ? TableClearance + (z - 1.3) * 0.183 : TableClearance;
    }
}
