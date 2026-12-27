namespace Kontraband.Physics;

// Navijak: lano z predného alebo zadného háku ku kotve. Ťahá iba napnuté lano; keď ťah prekročí pevnosť kotvy, lano pretrhne.
public sealed class Winch
{
    // Najkratšie lano (m), na ktoré navijak navíja. Kotva bližšie než toto sa nepripne.
    public const double MinRopeLength = 0.8;

    // Kotva bližšie než toto (m) nič netiahne.
    private const double MinPullDistance = 0.5;

    private readonly Vehicle _car;
    private bool _attached;
    private bool _atFront;
    private Vec3 _anchor;
    private double _anchorStrength;
    private double _ropeLength;
    private double _tension;
    private bool _broken;

    internal Winch(Vehicle car)
    {
        _car = car;
    }

    // Lano je pripnuté ku kotve.
    public bool Attached => _attached;

    // Kotva v svetových súradniciach; po uvoľnení ostáva posledná.
    public Vec3 Anchor => _anchor;

    // Lano je pripnuté k prednému háku (inak k zadnému).
    public bool AtFront => _atFront;

    // Dĺžka lana (m).
    public double RopeLength => _ropeLength;

    // Ťah lana (N) z posledného kroku jadra (1 ms); 0, keď lano nie je pripnuté alebo nič netiahne.
    public double Tension => _tension;

    // Navíjanie skracuje lano, kým ťah nedosiahne najväčší ťah navijaka.
    public bool Winding { get; set; }

    // Kotva pretrhla lano. Zruší ju ďalšie Attach.
    public bool Broken => _broken;

    // Vzdialenosť háku od kotvy (m); 0, keď lano nie je pripnuté.
    public double Distance => _attached ? (HookPosition(_atFront) - _anchor).Length : 0;

    // Svetová poloha predného alebo zadného háku.
    public Vec3 HookPosition(bool front) => _car.WinchHook(front);

    // Pripne lano k bližšiemu háku. Vráti false a nič nezmení, keď je kotva ďalej než dosah navijaka
    // alebo nie ďalej než MinRopeLength (taká kotva by nič netiahla).
    public bool Attach(Vec3 anchor, double anchorStrength)
    {
        if (!IsFinite(anchor))
        {
            throw new ArgumentException("Súradnice kotvy musia byť konečné čísla.", nameof(anchor));
        }

        // !(…) chytí aj NaN
        if (!(anchorStrength > 0))
        {
            throw new ArgumentException("Pevnosť kotvy musí byť väčšia ako 0.", nameof(anchorStrength));
        }

        bool front = (anchor - HookPosition(true)).Length <= (anchor - HookPosition(false)).Length;
        double distance = (anchor - HookPosition(front)).Length;
        if (distance > _car.Config.WinchRange || distance <= MinRopeLength)
        {
            return false;
        }

        _attached = true;
        _atFront = front;
        _anchor = anchor;
        _anchorStrength = anchorStrength;
        _ropeLength = distance;
        _tension = 0;
        _broken = false;
        Winding = true;
        return true;
    }

    // Uvoľní lano; navijak potom nič netiahne.
    public void Release()
    {
        _attached = false;
        _tension = 0;
    }

    // Jeden krok jadra (1 ms, z Vehicle.Step): vypočíta ťah pre hák v danej polohe a rýchlosti a vráti silu, ktorou lano ťahá auto.
    internal Vec3 Step(double dt, Vec3 hook, Vec3 hookVelocity)
    {
        _tension = 0;
        var toAnchor = _anchor - hook;
        double length = toAnchor.Length;
        if (!_attached || length < MinPullDistance)
        {
            return Vec3.Zero;
        }

        var config = _car.Config;
        var direction = toAnchor / length;
        // Kladné, keď sa hák od kotvy vzďaľuje.
        double separationRate = -hookVelocity.Dot(direction);
        double raw = config.WinchStiffness * (length - _ropeLength) + config.WinchDamping * separationRate;
        Reel(dt, raw, config);

        // Ťah iba ťahá: povolené lano (dlhšie než vzdialenosť) nič netiahne.
        double tension = length > _ropeLength ? Math.Clamp(raw, 0, config.WinchMaxForce) : 0;
        if (tension > _anchorStrength)
        {
            Release();
            _broken = true;
            return Vec3.Zero;
        }

        // Nad najväčší ťah motor prekĺzne: lano sa nenapína ďalej.
        if (raw > config.WinchMaxForce)
        {
            _ropeLength = Math.Max(_ropeLength, length - config.WinchMaxForce / config.WinchStiffness);
        }

        _tension = tension;
        return direction * tension;
    }

    // Navíjanie skráti lano, kým ťah nie je na najväčšom ťahu navijaka; pri MinRopeLength sa zastaví.
    private void Reel(double dt, double raw, VehicleConfig config)
    {
        if (!Winding)
        {
            return;
        }

        if (_ropeLength <= MinRopeLength)
        {
            Winding = false;
        }
        else if (raw < config.WinchMaxForce)
        {
            _ropeLength -= config.WinchSpeed * dt;
        }
    }

    private static bool IsFinite(Vec3 v) => double.IsFinite(v.X) && double.IsFinite(v.Y) && double.IsFinite(v.Z);
}
