namespace Kontraband.Physics;

// Koleso na mäkkej zemi (DeformableGround) a tlak v pneumatikách.
public sealed partial class Vehicle
{
    // Najdlhší krok DeformGround (s).
    private const double MaxDeformStep = 0.1;

    // Pri styku so zemou sa bod styku kolesa posúva najviac o toto zaboranie (m).
    private const double MaxContactPenetration = 0.1;

    // Bočná stena koľaje: sonda je za hranou pneumatiky, stena sa berie najviac do tejto výšky (m).
    private const double WallProbeOffset = 0.07;
    private const double MaxWallDepth = 0.3;

    // Dráha kolesa medzi dvoma DeformGround nad touto hodnotou (m) je náraz alebo prenesenie: odtlačok iba na konci.
    private const double MaxImprintPath = 1.0;

    // Odtlačok sa robí po krokoch dráhy (m), najviac na toľkých miestach.
    private const double ImprintStep = 0.05;
    private const int MaxImprintPositions = 8;

    // Zem vytlačená a vyhrabaná kolesom: vzdialenosť valu od hrany kolesa, polomery nánosov (m)
    // a podiely vyhrabanej zeme, ktoré skončia vo vale a za kolesom.
    private const double BermOffset = 0.09;
    private const double BermRadius = 0.10;
    private const double BermDigShare = 0.12;
    private const double ThrownShare = 0.5;
    private const double ThrownDistance = 0.55;
    private const double ThrownRadius = 0.25;

    // Okolie (m), v ktorom sa príliš strmé steny po odtlačku zosypú.
    private const double RelaxRadius = 0.4;

    private readonly DeformableGround? _soft;
    private double _tyrePressure;
    private double _tyreStiffness;
    private double _tyreStiffnessScale;
    private double _rollingScale;

    // Stav zeme pod kolesom a dráha kolesa pre odtlačok, v poradí ĽP, PP, ĽZ, PZ.
    private readonly bool[] _onSoft = new bool[WheelCount];
    private readonly SoilState[] _soil = new SoilState[WheelCount];
    private readonly Vec3[] _softPoint = new Vec3[WheelCount];
    private readonly Vec3[] _hubNow = new Vec3[WheelCount];
    private readonly Vec3[] _hubLast = new Vec3[WheelCount];
    private readonly Vec3[] _wheelForward = new Vec3[WheelCount];
    private readonly double[] _support = new double[WheelCount];
    private readonly double[] _lateralTilt = new double[WheelCount];
    private readonly double[] _speedAlong = new double[WheelCount];
    private readonly double[] _speedUp = new double[WheelCount];

    // Telemetria mäkkej zeme z posledného kroku.
    private readonly double[] _sinkage = new double[WheelCount];
    private readonly double[] _groundPressure = new double[WheelCount];
    private readonly double[] _soilResistance = new double[WheelCount];
    private readonly double[] _soilSlipSpeed = new double[WheelCount];

    // Tlak v pneumatikách v baroch, orezaný na 0.5 až 3.0; NaN sa ignoruje.
    public double TyrePressure
    {
        get => _tyrePressure;
        set
        {
            if (double.IsNaN(value))
            {
                return;
            }

            _tyrePressure = Math.Clamp(value, VehicleConfig.MinTyrePressure, VehicleConfig.MaxTyrePressure);
            UpdateTyrePressure();
        }
    }

    // Zvislá tuhosť pneumatiky (N/m) pri aktuálnom tlaku; pri nominálnom tlaku je rovná tyre.verticalStiffness.
    public double TyreStiffness => _tyreStiffness;

    // Zem sa mení raz za krok sveta po krokoch jadra: každé koleso odtlačí dráhu od minulého volania.
    public void DeformGround(double dt)
    {
        // !(…) chytí aj NaN
        if (!(dt > 0 && dt <= MaxDeformStep))
        {
            throw new ArgumentOutOfRangeException(nameof(dt), dt, "dt musí byť v intervale (0; 0.1].");
        }

        if (_soft is null)
        {
            return;
        }

        for (int i = 0; i < WheelCount; i++)
        {
            if (_onSoft[i])
            {
                DeformUnderWheel(i, dt);
            }
        }

        RefreshBodySoil();
    }

    // Prepočíta všetko, čo závisí od tlaku v pneumatikách a configu.
    private void UpdateTyrePressure()
    {
        var c = _config;
        double ratio = _tyrePressure / c.TyrePressureNominal;
        // Guma sama nesie tyre.carcassShare tuhosti, zvyšok dodáva vzduch. Tvar 1 + (1 − podiel)·(pomer − 1) je rovnaký
        // ako podiel + (1 − podiel)·pomer, ale pri nominálnom tlaku vyjde presne 1 bez zaokrúhlenia.
        _tyreStiffness = c.TyreVerticalStiffness * (1 + (1 - c.TyreCarcassShare) * (ratio - 1));
        _tyreStiffnessScale = Math.Sqrt(_tyreStiffness / c.TyreVerticalStiffness);
        _rollingScale = Math.Pow(c.TyrePressureNominal / _tyrePressure, c.TyreRollingPressureExponent);
    }

    // Po PlaceOnGround sa nič nepamätá: prvý dotyk s mäkkou zemou začne novú dráhu.
    private void ClearSoftState()
    {
        Array.Clear(_onSoft);
        Array.Clear(_sinkage);
        Array.Clear(_groundPressure);
        Array.Clear(_soilResistance);
        Array.Clear(_soilSlipSpeed);
    }

    // Koleso je na pevnom povrchu: dráha sa zabudne a telemetria mäkkej zeme je 0.
    private void LeaveSoftGround(int i)
    {
        _onSoft[i] = false;
        _sinkage[i] = 0;
        _groundPressure[i] = 0;
        _soilResistance[i] = 0;
        _soilSlipSpeed[i] = 0;
    }

    // Pevnosť zeme v mäkkom mieste pod kolesom (povrch a vlhkosť sa berú z tohto bodu).
    private SoilState SoilAt(Vec3 point) =>
        _soft!.Config.StateFor(_soft.GetSurface(point.X, point.Z), _soft.MoistureAt(point.X, point.Z), _config.TyreWidth);

    // Nájde mäkký bod pod odtlačkom: najprv stred kolesa, potom štyri rohy (±FootprintHalfLength pozdĺž kolesa
    // a ±polovica šírky do strany). Keď sú všetky pevné, koleso ostáva na pevnom modeli.
    private bool FindSoftPoint(Vec3 hub, double steerAngle, out Vec3 point)
    {
        var soft = _soft!;
        if (soft.IsSoft(hub.X, hub.Z))
        {
            point = hub;
            return true;
        }

        var direction = WheelSoil.Horizontal(_forward * Math.Cos(steerAngle) + _right * Math.Sin(steerAngle));
        var along = direction * WheelSoil.FootprintHalfLength;
        var across = new Vec3(-direction.Z, 0, direction.X) * (_config.TyreWidth / 2);
        for (int corner = 0; corner < 4; corner++)
        {
            point = hub + ((corner & 1) == 0 ? along : -along) + ((corner & 2) == 0 ? across : -across);
            if (soft.IsSoft(point.X, point.Z))
            {
                return true;
            }
        }

        point = default;
        return false;
    }

    private void StepWheelSoft(int i, double steerAngle, double dt, Vec3 r, Vec3 hub, Vec3 softPoint)
    {
        var c = _config;
        _steerAngle[i] = steerAngle;
        var axle = _right * Math.Cos(steerAngle) - _forward * Math.Sin(steerAngle);
        double support = WheelSupport(Math.Abs(axle.Y));
        var travelVelocity = _up * _travelRate[i];
        var hubVelocity = _linearVelocity + _angularVelocity.Cross(r) + travelVelocity;
        var forward = _forward * Math.Cos(steerAngle) + _right * Math.Sin(steerAngle);
        var horizontal = WheelSoil.Horizontal(forward);

        if (!_onSoft[i])
        {
            _onSoft[i] = true;
            _hubLast[i] = hub;
            _soil[i] = SoilAt(softPoint);
        }

        _softPoint[i] = softPoint;

        var shape = new WheelShape(c.TyreRadius, c.TyreWidth, support, _tyreStiffness);
        var touch = WheelSoil.Solve(_soft!, _soil[i], shape, hub, forward, axle, hubVelocity, c.TyreFriction);
        _hubNow[i] = hub;
        _wheelForward[i] = forward;
        _support[i] = support;
        _lateralTilt[i] = axle.Y;

        double fz = touch.Touching ? Math.Max(0, touch.Fz - c.TyreVerticalDamping * hubVelocity.Dot(touch.Normal)) : 0;
        var n = touch.Normal;
        var f = InGroundPlane(forward, n);
        var lateral = f.Cross(n);
        double d = support - Math.Min(touch.PenEff, MaxContactPenetration);
        var contact = r - n * d;
        var contactVelocity = _linearVelocity + _angularVelocity.Cross(contact) + travelVelocity;
        double re = support - Math.Clamp(touch.PenEff, 0, MaxEffectivePenetration) / 3;
        double vx = contactVelocity.Dot(f);
        double vy = contactVelocity.Dot(lateral);
        double surfaceSpeed = _drive.WheelSpeed[i] * re;

        var tyre = touch.Touching && fz > 1
            ? TyreModel.Step(ref _tyres[i], c, fz, vx, vy, surfaceSpeed, 1, dt, _tyreStiffnessScale, SoftShearOf(i, touch, hub, forward))
            : TyreModel.Step(ref _tyres[i], c, 0, vx, vy, surfaceSpeed, 1, dt);
        ApplyTyreForce(i, tyre, fz, n, f, lateral, contact, re, surfaceSpeed, vx);

        _sinkage[i] = touch.Sinkage;
        _groundPressure[i] = touch.MeanPressure;
        _soilResistance[i] = -(n * fz).Dot(horizontal);
        _soilSlipSpeed[i] = touch.Touching ? surfaceSpeed - vx : 0;
        _speedAlong[i] = hubVelocity.Dot(horizontal);
        _speedUp[i] = hubVelocity.Y;
    }

    // Šmykové medze kolesa: súčet šmyku stĺpikov a pasívny odpor steny koľaje v bočnom smere.
    private SoftShear SoftShearOf(int i, in SoilContact touch, Vec3 hub, Vec3 forward) =>
        new(
            Math.Max(1, touch.ShearX),
            Math.Max(1, touch.ShearY + SideWallResistance(i, touch, hub, forward)),
            touch.SoilShare,
            touch.ShearK / touch.Length);

    // Bočná stena koľaje: zem na strane, kam sa koleso tlačí, kladie pasívny odpor (Rankine, súdržnosť a váha zeme).
    private double SideWallResistance(int i, in SoilContact touch, Vec3 hub, Vec3 forward)
    {
        // Sila v +bok ťahá koleso na −bok.
        double side = _tyres[i].DeflectionY > 0 ? -1 : 1;
        var f = WheelSoil.Horizontal(forward);
        var lateral = new Vec3(-f.Z, 0, f.X);
        var probe = hub + lateral * (side * (_config.TyreWidth / 2 + WallProbeOffset));
        double wallTop = _soft!.BaseSample(probe.X, probe.Z).Height + _soft.DeltaAt(probe.X, probe.Z);
        double height = Math.Clamp(wallTop - (hub.Y - _support[i] + touch.PenEff), 0, MaxWallDepth);
        var state = _soil[i];
        double passive = Math.Sqrt(1 + state.TanPhi * state.TanPhi) + state.TanPhi;
        return touch.Length * height * (2 * state.C * passive + 0.5 * SoilConfig.SoilDensity * Gravity * height * passive * passive);
    }

    // Koleso odtlačí dráhu od minulého volania, vyhrabaná a vytlačená zem sa uloží do valov a za koleso.
    private void DeformUnderWheel(int i, double dt)
    {
        var soil = _soil[i];
        var from = _hubLast[i];
        var to = _hubNow[i];
        _hubLast[i] = to;
        if (_normalForce[i] > 0)
        {
            double removed = 0;
            double pushed = 0;
            ImprintAlong(i, soil, from, to, dt, ref removed, ref pushed);
            DepositSpoil(i, soil, to, removed, pushed);
            if (pushed + removed > 0)
            {
                WheelSoil.Relax(_soft!, soil, to, RelaxRadius);
            }
        }

        // Pevnosť zeme sa obnovuje v každom kroku sveta, aby platili zmeny soil.softness a soil.moistureOffset.
        _soil[i] = SoilAt(_softPoint[i]);
    }

    private void ImprintAlong(int i, in SoilState soil, Vec3 from, Vec3 to, double dt, ref double removed, ref double pushed)
    {
        double dx = to.X - from.X;
        double dz = to.Z - from.Z;
        double path = Math.Sqrt(dx * dx + dz * dz);
        bool jumped = path > MaxImprintPath;
        int positions = jumped ? 1 : Math.Clamp((int)Math.Ceiling(path / ImprintStep), 1, MaxImprintPositions);
        // Pri skoku nejde o prejazd, takže bez rozbahnenia dráhou.
        double pathStep = jumped ? 0 : path / positions;
        var shape = new WheelShape(_config.TyreRadius, _config.TyreWidth, _support[i], _tyreStiffness);
        for (int k = 1; k <= positions; k++)
        {
            var at = jumped ? to : from + (to - from) * ((double)k / positions);
            WheelSoil.Imprint(_soft!, soil, shape, at, _wheelForward[i], _lateralTilt[i], _speedAlong[i], _speedUp[i], _soilSlipSpeed[i], dt / positions, pathStep, ref removed, ref pushed);
        }
    }

    // Vytlačená zem tvorí val po oboch stranách kolesa, hrabaním sa časť zeme hodí za koleso.
    private void DepositSpoil(int i, in SoilState soil, Vec3 at, double removed, double pushed)
    {
        var f = WheelSoil.Horizontal(_wheelForward[i]);
        var lateral = new Vec3(-f.Z, 0, f.X);
        double offset = _config.TyreWidth / 2 + BermOffset;
        double sideVolume = pushed / 2 + removed * BermDigShare;
        WheelSoil.Deposit(_soft!, soil, at + lateral * offset, sideVolume, BermRadius);
        WheelSoil.Deposit(_soft!, soil, at - lateral * offset, sideVolume, BermRadius);
        double behind = ThrownDistance * SignOf(_soilSlipSpeed[i]);
        WheelSoil.Deposit(_soft!, soil, at - f * behind, removed * ThrownShare, ThrownRadius);
    }

    // Na rozdiel od Math.Sign neháda na NaN.
    private static double SignOf(double value) => value > 0 ? 1 : value < 0 ? -1 : 0;
}
