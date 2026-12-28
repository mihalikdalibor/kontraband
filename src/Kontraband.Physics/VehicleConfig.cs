namespace Kontraband.Physics;

public sealed class VehicleConfig
{
    // Najdlhší krok Vehicle.Step.
    private const double MaxStep = 0.002;

    // Rozsah tlaku v pneumatikách v baroch.
    internal const double MinTyrePressure = 0.5;
    internal const double MaxTyrePressure = 3.0;

    public double MassKerb { get; }
    public double MassDriver { get; }
    public double MassCargo { get; }

    public double BodyFrontShare { get; }
    public double BodyCgHeight { get; }
    public double BodyWheelbase { get; }
    public double BodyTrackFront { get; }
    public double BodyTrackRear { get; }
    public double BodyInertiaRoll { get; }
    public double BodyInertiaPitch { get; }
    public double BodyInertiaYaw { get; }
    public double BodyClearance { get; }
    public double BodyGroundFriction { get; }

    public double AeroCd { get; }
    public double AeroArea { get; }
    public double AeroAirDensity { get; }

    public double WheelUnsprungFront { get; }
    public double WheelUnsprungRear { get; }
    public double WheelInertia { get; }

    public double SuspSpringFront { get; }
    public double SuspSpringRear { get; }
    public double SuspBumpFront { get; }
    public double SuspBumpRear { get; }
    public double SuspReboundFront { get; }
    public double SuspReboundRear { get; }
    public double SuspAntiRollFront { get; }
    public double SuspAntiRollRear { get; }
    public double SuspTravelBump { get; }
    public double SuspTravelRebound { get; }
    public double SuspStopStiffness { get; }
    public double SuspStopDamping { get; }
    public double SuspStopDampingRamp { get; }
    public double SuspAntiDiveFront { get; }
    public double SuspAntiLiftRear { get; }
    public double SuspStopReboundRatio { get; }

    public double TyreRadius { get; }
    public double TyreWidth { get; }
    public double TyreVerticalStiffness { get; }
    public double TyreVerticalDamping { get; }
    public double TyreFriction { get; }
    public double TyreFrictionLoadSensitivity { get; }
    public double TyreSlideRatio { get; }
    public double TyreSlideSpeed { get; }
    public double TyreLongitudinalStiffness { get; }
    public double TyreCorneringStiffness { get; }
    public double TyreStiffnessLoadExponent { get; }
    public double TyreReferenceLoad { get; }
    public double TyreRelaxationLongitudinal { get; }
    public double TyreRelaxationLateral { get; }
    public double TyreLowSpeedDamping { get; }
    public double TyreLowSpeedLimit { get; }
    public double TyreRollingResistance { get; }
    public double TyrePressure { get; }
    public double TyrePressureNominal { get; }
    public double TyreCarcassShare { get; }
    public double TyreRollingPressureExponent { get; }

    public double BrakeFrontMax { get; }
    public double BrakeRearRatio { get; }
    public double BrakeRearKnee { get; }
    public double BrakeRearKneeSlope { get; }
    public double BrakeHandbrakeMax { get; }

    public double AbsEnabled { get; }
    public double AbsSlipRelease { get; }
    public double AbsSlipApply { get; }
    public double AbsReleaseRate { get; }
    public double AbsApplyRate { get; }

    public double SteerMaxAngle { get; }

    public double EngineInertia { get; }
    public double EngineFrictionBase { get; }
    public double EngineFrictionPerKrpm { get; }
    public double EngineIdleRpm { get; }
    public double EngineLimiterRpm { get; }
    public double EngineStallRpm { get; }
    public double EngineStarterTorque { get; }
    // Násobok celej krivky momentu z tabuľky engine.torque; už je v EngineTorque.
    public double EngineTorqueScale { get; }

    public double ClutchMaxTorque { get; }
    public double ClutchEngageTime { get; }
    public double ClutchReleaseTime { get; }
    public double ClutchBiteRpm { get; }
    public double ClutchLaunchRpmSpan { get; }

    public double GearboxShiftTime { get; }
    public double GearboxEfficiency { get; }
    public double GearboxRatio1 { get; }
    public double GearboxRatio2 { get; }
    public double GearboxRatio3 { get; }
    public double GearboxRatio4 { get; }
    public double GearboxRatio5 { get; }
    public double GearboxRatioReverse { get; }
    public double GearboxFinalDrive { get; }

    public double DriveShareFL { get; }
    public double DriveShareFR { get; }
    public double DriveShareRL { get; }
    public double DriveShareRR { get; }

    public double WinchRange { get; }
    public double WinchMaxForce { get; }
    public double WinchSpeed { get; }
    public double WinchStiffness { get; }
    public double WinchDamping { get; }

    public IReadOnlyList<(double X, double Y)> EngineTorque { get; }

    public double Mass => MassKerb + MassDriver + MassCargo;

    public double SprungMass => Mass - 2 * (WheelUnsprungFront + WheelUnsprungRear);

    public double A => (1 - BodyFrontShare) * BodyWheelbase;

    public double B => BodyFrontShare * BodyWheelbase;

    private VehicleConfig(ParamSet p)
    {
        MassKerb = p["mass.kerb"];
        MassDriver = p["mass.driver"];
        MassCargo = p["mass.cargo"];

        BodyFrontShare = p["body.frontShare"];
        BodyCgHeight = p["body.cgHeight"];
        BodyWheelbase = p["body.wheelbase"];
        BodyTrackFront = p["body.trackFront"];
        BodyTrackRear = p["body.trackRear"];
        BodyInertiaRoll = p["body.inertiaRoll"];
        BodyInertiaPitch = p["body.inertiaPitch"];
        BodyInertiaYaw = p["body.inertiaYaw"];
        BodyClearance = p["body.clearance"];
        BodyGroundFriction = p["body.groundFriction"];

        AeroCd = p["aero.cd"];
        AeroArea = p["aero.area"];
        AeroAirDensity = p["aero.airDensity"];

        WheelUnsprungFront = p["wheel.unsprungFront"];
        WheelUnsprungRear = p["wheel.unsprungRear"];
        WheelInertia = p["wheel.inertia"];

        SuspSpringFront = p["susp.springFront"];
        SuspSpringRear = p["susp.springRear"];
        SuspBumpFront = p["susp.bumpFront"];
        SuspBumpRear = p["susp.bumpRear"];
        SuspReboundFront = p["susp.reboundFront"];
        SuspReboundRear = p["susp.reboundRear"];
        SuspAntiRollFront = p["susp.antiRollFront"];
        SuspAntiRollRear = p["susp.antiRollRear"];
        SuspTravelBump = p["susp.travelBump"];
        SuspTravelRebound = p["susp.travelRebound"];
        SuspStopStiffness = p["susp.stopStiffness"];
        SuspStopDamping = p["susp.stopDamping"];
        SuspStopDampingRamp = p["susp.stopDampingRamp"];
        SuspAntiDiveFront = p["susp.antiDiveFront"];
        SuspAntiLiftRear = p["susp.antiLiftRear"];
        SuspStopReboundRatio = p["susp.stopReboundRatio"];

        TyreRadius = p["tyre.radius"];
        TyreWidth = p["tyre.width"];
        TyreVerticalStiffness = p["tyre.verticalStiffness"];
        TyreVerticalDamping = p["tyre.verticalDamping"];
        TyreFriction = p["tyre.friction"];
        TyreFrictionLoadSensitivity = p["tyre.frictionLoadSensitivity"];
        TyreSlideRatio = p["tyre.slideRatio"];
        TyreSlideSpeed = p["tyre.slideSpeed"];
        TyreLongitudinalStiffness = p["tyre.longitudinalStiffness"];
        TyreCorneringStiffness = p["tyre.corneringStiffness"];
        TyreStiffnessLoadExponent = p["tyre.stiffnessLoadExponent"];
        TyreReferenceLoad = p["tyre.referenceLoad"];
        TyreRelaxationLongitudinal = p["tyre.relaxationLongitudinal"];
        TyreRelaxationLateral = p["tyre.relaxationLateral"];
        TyreLowSpeedDamping = p["tyre.lowSpeedDamping"];
        TyreLowSpeedLimit = p["tyre.lowSpeedLimit"];
        TyreRollingResistance = p["tyre.rollingResistance"];
        TyrePressure = p["tyre.pressure"];
        TyrePressureNominal = p["tyre.pressureNominal"];
        TyreCarcassShare = p["tyre.carcassShare"];
        TyreRollingPressureExponent = p["tyre.rollingPressureExponent"];

        BrakeFrontMax = p["brake.frontMax"];
        BrakeRearRatio = p["brake.rearRatio"];
        BrakeRearKnee = p["brake.rearKnee"];
        BrakeRearKneeSlope = p["brake.rearKneeSlope"];
        BrakeHandbrakeMax = p["brake.handbrakeMax"];

        AbsEnabled = p["abs.enabled"];
        AbsSlipRelease = p["abs.slipRelease"];
        AbsSlipApply = p["abs.slipApply"];
        AbsReleaseRate = p["abs.releaseRate"];
        AbsApplyRate = p["abs.applyRate"];

        SteerMaxAngle = p["steer.maxAngle"];

        EngineInertia = p["engine.inertia"];
        EngineFrictionBase = p["engine.frictionBase"];
        EngineFrictionPerKrpm = p["engine.frictionPerKrpm"];
        EngineIdleRpm = p["engine.idleRpm"];
        EngineLimiterRpm = p["engine.limiterRpm"];
        EngineStallRpm = p["engine.stallRpm"];
        EngineStarterTorque = p["engine.starterTorque"];
        EngineTorqueScale = p["engine.torqueScale"];

        ClutchMaxTorque = p["clutch.maxTorque"];
        ClutchEngageTime = p["clutch.engageTime"];
        ClutchReleaseTime = p["clutch.releaseTime"];
        ClutchBiteRpm = p["clutch.biteRpm"];
        ClutchLaunchRpmSpan = p["clutch.launchRpmSpan"];

        GearboxShiftTime = p["gearbox.shiftTime"];
        GearboxEfficiency = p["gearbox.efficiency"];
        GearboxRatio1 = p["gearbox.ratio1"];
        GearboxRatio2 = p["gearbox.ratio2"];
        GearboxRatio3 = p["gearbox.ratio3"];
        GearboxRatio4 = p["gearbox.ratio4"];
        GearboxRatio5 = p["gearbox.ratio5"];
        GearboxRatioReverse = p["gearbox.ratioReverse"];
        GearboxFinalDrive = p["gearbox.finalDrive"];

        var shares = NormalizeDriveShares(p);
        DriveShareFL = shares[0];
        DriveShareFR = shares[1];
        DriveShareRL = shares[2];
        DriveShareRR = shares[3];

        WinchRange = p["winch.range"];
        WinchMaxForce = p["winch.maxForce"];
        WinchSpeed = p["winch.speed"];
        WinchStiffness = p["winch.stiffness"];
        WinchDamping = p["winch.damping"];

        double torqueScale = EngineTorqueScale;
        EngineTorque = p.Table("engine.torque").Select(point => (point.X, point.Y * torqueScale)).ToList().AsReadOnly();
    }

    public static VehicleConfig From(ParamSet p)
    {
        var config = new VehicleConfig(p);
        config.Validate();
        return config;
    }

    private void Validate()
    {
        Positive(MassKerb, "mass.kerb");
        Positive(MassDriver, "mass.driver");
        NotNegative(MassCargo, "mass.cargo");
        Positive(WheelUnsprungFront, "wheel.unsprungFront");
        Positive(WheelUnsprungRear, "wheel.unsprungRear");
        Positive(BodyWheelbase, "body.wheelbase");
        Positive(BodyTrackFront, "body.trackFront");
        Positive(BodyTrackRear, "body.trackRear");
        Positive(TyreRadius, "tyre.radius");
        Positive(TyreWidth, "tyre.width");
        Positive(BodyInertiaRoll, "body.inertiaRoll");
        Positive(BodyInertiaPitch, "body.inertiaPitch");
        Positive(BodyInertiaYaw, "body.inertiaYaw");
        Positive(WheelInertia, "wheel.inertia");
        Positive(EngineInertia, "engine.inertia");
        Positive(EngineTorqueScale, "engine.torqueScale");
        Positive(SuspSpringFront, "susp.springFront");
        Positive(SuspSpringRear, "susp.springRear");
        Positive(SuspStopStiffness, "susp.stopStiffness");
        Positive(TyreVerticalStiffness, "tyre.verticalStiffness");
        Positive(TyreLongitudinalStiffness, "tyre.longitudinalStiffness");
        Positive(TyreCorneringStiffness, "tyre.corneringStiffness");
        Positive(TyreRelaxationLongitudinal, "tyre.relaxationLongitudinal");
        Positive(TyreRelaxationLateral, "tyre.relaxationLateral");
        Positive(TyreSlideSpeed, "tyre.slideSpeed");
        Positive(TyreLowSpeedLimit, "tyre.lowSpeedLimit");
        Positive(TyreReferenceLoad, "tyre.referenceLoad");
        Positive(ClutchEngageTime, "clutch.engageTime");
        Positive(ClutchReleaseTime, "clutch.releaseTime");
        Positive(GearboxShiftTime, "gearbox.shiftTime");
        Positive(WinchRange, "winch.range");
        Positive(WinchMaxForce, "winch.maxForce");
        Positive(WinchStiffness, "winch.stiffness");

        if (!(BodyFrontShare > 0 && BodyFrontShare < 1))
        {
            throw Invalid("body.frontShare", "musí byť v intervale (0; 1)");
        }

        if (!(BodyClearance > 0 && BodyClearance <= 0.5))
        {
            throw Invalid("body.clearance", "musí byť v intervale (0; 0.5] m");
        }

        if (!(TyrePressure >= MinTyrePressure && TyrePressure <= MaxTyrePressure))
        {
            throw Invalid("tyre.pressure", "musí byť v intervale <0.5; 3.0> bar");
        }

        if (!(TyrePressureNominal >= MinTyrePressure && TyrePressureNominal <= MaxTyrePressure))
        {
            throw Invalid("tyre.pressureNominal", "musí byť v intervale <0.5; 3.0> bar");
        }

        if (!(TyreCarcassShare >= 0 && TyreCarcassShare < 1))
        {
            throw Invalid("tyre.carcassShare", "musí byť v intervale <0; 1)");
        }

        if (!(GearboxEfficiency > 0 && GearboxEfficiency <= 1))
        {
            throw Invalid("gearbox.efficiency", "musí byť v intervale (0; 1]");
        }

        if (!(TyreWidth < 2 * TyreRadius))
        {
            throw Invalid("tyre.width", "musí byť menšia ako dvojnásobok polomeru pneumatiky");
        }

        if (!(SteerMaxAngle > 0 && SteerMaxAngle <= 1.2))
        {
            throw Invalid("steer.maxAngle", "musí byť v intervale (0; 1.2] rad");
        }

        if (!(EngineStallRpm < EngineIdleRpm && EngineIdleRpm < EngineLimiterRpm))
        {
            throw Invalid("engine.idleRpm", "musí byť väčšie ako otáčky zhasnutia a menšie ako obmedzovač otáčok");
        }

        // Bez tejto rezervy spojka pri zábere neudrží motor nad otáčkami zhasnutia.
        if (!(ClutchBiteRpm > EngineStallRpm + 50))
        {
            throw Invalid("clutch.biteRpm", "musí byť o viac ako 50 ot./min väčšie ako otáčky zhasnutia motora");
        }

        NotNegative(EngineFrictionBase, "engine.frictionBase");
        NotNegative(EngineFrictionPerKrpm, "engine.frictionPerKrpm");
        NotNegative(TyreFriction, "tyre.friction");
        NotNegative(TyreRollingResistance, "tyre.rollingResistance");
        NotNegative(BrakeFrontMax, "brake.frontMax");
        NotNegative(BrakeRearRatio, "brake.rearRatio");
        NotNegative(BrakeRearKnee, "brake.rearKnee");
        NotNegative(BrakeRearKneeSlope, "brake.rearKneeSlope");
        NotNegative(BrakeHandbrakeMax, "brake.handbrakeMax");
        NotNegative(SuspBumpFront, "susp.bumpFront");
        NotNegative(SuspBumpRear, "susp.bumpRear");
        NotNegative(SuspReboundFront, "susp.reboundFront");
        NotNegative(SuspReboundRear, "susp.reboundRear");
        NotNegative(SuspStopDamping, "susp.stopDamping");
        NotNegative(SuspStopDampingRamp, "susp.stopDampingRamp");
        NotNegative(SuspAntiDiveFront, "susp.antiDiveFront");
        NotNegative(SuspAntiLiftRear, "susp.antiLiftRear");
        NotNegative(SuspStopReboundRatio, "susp.stopReboundRatio");
        NotNegative(SuspAntiRollFront, "susp.antiRollFront");
        NotNegative(SuspAntiRollRear, "susp.antiRollRear");
        NotNegative(ClutchMaxTorque, "clutch.maxTorque");
        NotNegative(ClutchLaunchRpmSpan, "clutch.launchRpmSpan");
        NotNegative(TyreVerticalDamping, "tyre.verticalDamping");
        NotNegative(TyreLowSpeedDamping, "tyre.lowSpeedDamping");
        NotNegative(TyreRollingPressureExponent, "tyre.rollingPressureExponent");
        NotNegative(BodyGroundFriction, "body.groundFriction");
        NotNegative(WinchSpeed, "winch.speed");
        NotNegative(WinchDamping, "winch.damping");

        if (EngineTorque.Count < 2)
        {
            throw Invalid("engine.torque", "tabuľka musí mať aspoň 2 body");
        }

        for (int i = 1; i < EngineTorque.Count; i++)
        {
            if (!(EngineTorque[i].X > EngineTorque[i - 1].X))
            {
                throw Invalid("engine.torque", "otáčky musia v tabuľke rásť");
            }
        }

        if (!(SprungMass - MassCargo > 0))
        {
            throw Invalid("mass.kerb", "po odpočítaní neodpružených hmotností a nákladu nezostáva žiadna odpružená hmotnosť");
        }

        ValidateAxleStability("susp.bumpFront", "susp.reboundFront", SuspBumpFront, SuspReboundFront, SuspSpringFront, SuspAntiRollFront, WheelUnsprungFront);
        ValidateAxleStability("susp.bumpRear", "susp.reboundRear", SuspBumpRear, SuspReboundRear, SuspSpringRear, SuspAntiRollRear, WheelUnsprungRear);
    }

    // Tlmenie a tuhosť pri kroku 2 ms nesmú v jednom kroku prekročiť neodpruženú hmotnosť.
    private void ValidateAxleStability(string bumpKey, string reboundKey, double bump, double rebound, double spring, double antiRoll, double unsprung)
    {
        // Tlmenie dorazu pri návrate môže byť násobne väčšie, preto sa kontroluje najväčšia hodnota.
        double axleDamping = Math.Max(bump, rebound) + TyreVerticalDamping;
        double stopDamping = SuspStopDamping * Math.Max(1, SuspStopReboundRatio);
        if ((axleDamping + stopDamping) * MaxStep / unsprung > 1)
        {
            // Keď nápravu prevráti až doraz, chyba je v ňom a nie v tlmiči.
            if (axleDamping * MaxStep / unsprung <= 1)
            {
                throw Invalid("susp.stopDamping", "tlmenie dorazu krát susp.stopReboundRatio je pri kroku 2 ms nestabilné pre neodpruženú hmotnosť tejto nápravy");
            }

            throw Invalid(bump >= rebound ? bumpKey : reboundKey, "tlmenie nápravy je pri kroku 2 ms nestabilné");
        }

        // Tuhosť pneumatiky sa počíta pri 3.0 bar: najtvrdšia pneumatika je najhoršia hranica pre krok 2 ms.
        double tyreStiffness = TyreVerticalStiffness * Math.Max(1, TyreCarcassShare + (1 - TyreCarcassShare) * MaxTyrePressure / TyrePressureNominal);
        double stiffness = tyreStiffness + spring + antiRoll + SuspStopStiffness;
        if (stiffness * MaxStep * MaxStep / unsprung > 1)
        {
            throw Invalid("tyre.verticalStiffness", "tuhosť nápravy je pri kroku 2 ms nestabilná");
        }
    }

    // Podiely pohonu sa ukladajú normované na súčet 1, aby sa dal meniť ktorýkoľvek jeden podiel.
    private static double[] NormalizeDriveShares(ParamSet p)
    {
        string[] keys = ["drive.shareFL", "drive.shareFR", "drive.shareRL", "drive.shareRR"];
        var values = keys.Select(key => p[key]).ToArray();
        for (int i = 0; i < keys.Length; i++)
        {
            NotNegative(values[i], keys[i]);
        }

        double sum = values.Sum();
        if (!(sum > 0))
        {
            throw Invalid("drive.shareFL + drive.shareFR + drive.shareRL + drive.shareRR", "súčet musí byť väčší ako 0");
        }

        return values.Select(value => value / sum).ToArray();
    }

    private static void Positive(double value, string key)
    {
        // !(value > 0) chytí aj NaN
        if (!(value > 0))
        {
            throw Invalid(key, "musí byť väčšie ako 0");
        }
    }

    private static void NotNegative(double value, string key)
    {
        if (!(value >= 0))
        {
            throw Invalid(key, "nesmie byť záporné");
        }
    }

    private static ArgumentException Invalid(string key, string reason) =>
        new($"Neplatná hodnota \"{key}\": {reason}.");
}
