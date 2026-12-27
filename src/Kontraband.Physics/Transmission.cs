namespace Kontraband.Physics;

internal sealed class Transmission
{
    // Pásmo okolo biteRpm, v ktorom sa spojka zamyká a odomyká.
    private const double LockReleaseMargin = 50;
    private const double LockSyncMargin = 50;
    // Šírka rozbehového pásma spojky pri nulovom plyne.
    private const double BiteSpan = 300;
    // Spojka sa začne otvárať o toľko ot./min nad stallRpm, aby brzdenie motor nezhasilo.
    private const double AntiStallMargin = 50;

    public int Gear;
    public bool IsShifting;
    public double Engagement;

    private VehicleConfig _config;
    private double _timer;
    private bool _locked;

    public Transmission(VehicleConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        _config = config;
    }

    // Stav (prevod, radenie, spojka) ostáva.
    public void SetConfig(VehicleConfig c)
    {
        ArgumentNullException.ThrowIfNull(c);
        _config = c;
    }

    // Nastaví prevod a spojku bez radenia; používa PlaceOnGround a SetForwardSpeed.
    public void Set(int gear, double engagement, bool locked)
    {
        Gear = gear;
        Engagement = engagement;
        _locked = locked;
        _timer = 0;
        IsShifting = false;
    }

    public double TotalRatio
    {
        get
        {
            var c = _config;
            double ratio = Gear switch
            {
                -1 => -c.GearboxRatioReverse,
                1 => c.GearboxRatio1,
                2 => c.GearboxRatio2,
                3 => c.GearboxRatio3,
                4 => c.GearboxRatio4,
                5 => c.GearboxRatio5,
                _ => 0,
            };
            return ratio * c.GearboxFinalDrive;
        }
    }

    // engineOff: zhasnutý motor bez štartéra, spojka ostáva zatvorená a drží auto trením motora.
    public void Step(double dt, double engineRpm, double inputRpm, int targetGear, double throttle, bool engineOff = false)
    {
        var c = _config;
        if (targetGear != Gear && _timer <= 0)
        {
            _timer = c.GearboxShiftTime;
        }

        bool shifting = _timer > 0;
        if (shifting)
        {
            _timer -= dt;
            // V polovici radenia platí posledný cieľ.
            if (_timer <= c.GearboxShiftTime / 2)
            {
                Gear = targetGear;
            }
        }

        IsShifting = shifting;

        double target;
        if (shifting || Gear == 0)
        {
            target = 0;
            _locked = false;
        }
        else if (engineOff)
        {
            target = 1;
            _locked = false;
        }
        else if (_locked && inputRpm >= c.ClutchBiteRpm - LockReleaseMargin)
        {
            target = 1;
        }
        else
        {
            _locked = false;
            target = Math.Clamp((Math.Max(engineRpm, inputRpm) - c.ClutchBiteRpm) / (BiteSpan + c.ClutchLaunchRpmSpan * throttle), 0, 1);
            if (Math.Abs(engineRpm - inputRpm) < LockSyncMargin && inputRpm > c.ClutchBiteRpm + LockSyncMargin)
            {
                _locked = true;
            }
        }

        Engagement += Math.Clamp(target - Engagement, -dt / c.ClutchReleaseTime, dt / c.ClutchEngageTime);

        // Proti zhasnutiu: pri nízkych otáčkach motora spojku otvorí hneď, bez rampy.
        double floor = c.EngineStallRpm + AntiStallMargin;
        if (!engineOff && c.ClutchBiteRpm > floor)
        {
            Engagement = Math.Min(Engagement, Math.Clamp((engineRpm - floor) / (c.ClutchBiteRpm - floor), 0, 1));
        }
    }
}
