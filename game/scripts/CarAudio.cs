using System;
using Godot;
using Kontraband.Physics;

namespace Kontraband.Game;

// Zvuk auta: syntézu motora a pneumatík robí jadro (Audio.cs), tu sa iba čítajú stavy auta a posielajú bloky vzoriek
// do dvoch generátorov. V --headless sa tento uzol nevytvára.
public partial class CarAudio : Node
{
    private const int SampleRate = 44100;
    private const double BufferSeconds = 0.1;
    private const int BufferFrames = (int)(SampleRate * BufferSeconds);
    // Polomer pre rýchlosť povrchu kolesa pri výpočte šmyku (m), ako v pláne zvuku.
    private const double RollingRadius = 0.287;
    // Kolesá pod touto silou (N) sa neberú do šmyku, lebo na zemi takmer nie sú.
    private const double LoadedWheelForce = 100;
    // Pri takmer stojacom aute sa aj malý pomer preklzu počíta z minimálnej rýchlosti.
    private const double SlipSpeedFloor = 0.15;

    private readonly CarBody _car;
    private readonly DeformableGround _ground;
    private readonly ParamSet _driver;
    private readonly EngineSynth _engine = new(SampleRate);
    private readonly TyreSynth _tyres = new(SampleRate);
    // Polia sa používajú opakovane; v každom snímku sa nič nové nealokuje.
    private readonly float[] _engineSamples = new float[BufferFrames];
    private readonly float[] _tyreSamples = new float[BufferFrames];
    private readonly Vector2[] _frames = new Vector2[BufferFrames];
    private AudioStreamGeneratorPlayback? _enginePlayback;
    private AudioStreamGeneratorPlayback? _tyrePlayback;

    public CarAudio(CarBody car, DeformableGround ground, ParamSet driver)
    {
        ArgumentNullException.ThrowIfNull(car);
        ArgumentNullException.ThrowIfNull(ground);
        ArgumentNullException.ThrowIfNull(driver);
        _car = car;
        _ground = ground;
        _driver = driver;
    }

    public override void _Ready()
    {
        // Bez zvukového zariadenia Godot použije tichý ovládač; ak prehrávač nedá generátor, zvuk sa jednoducho nehrá.
        _enginePlayback = StartPlayer();
        _tyrePlayback = StartPlayer();
    }

    public override void _Process(double delta)
    {
        var vehicle = _car.Vehicle;
        if (_enginePlayback is not null)
        {
            int frames = Math.Min(_enginePlayback.GetFramesAvailable(), BufferFrames);
            if (frames > 0)
            {
                bool running = vehicle.EngineRunning;
                double load = running ? vehicle.Inputs.Throttle : 0;
                // Tlmič sa berie z ladenia pri každom naplnení, aby sa dal meniť za jazdy.
                _engine.MufflerCutoff = _driver["audio.muffler"];
                _engine.Fill(_engineSamples.AsSpan(0, frames), vehicle.EngineRpm, load, running);
                FillFrames(_engineSamples, frames, _driver["audio.engineVolume"]);
                _enginePlayback.PushBuffer(_frames.AsSpan(0, frames));
            }
        }

        if (_tyrePlayback is not null)
        {
            int frames = Math.Min(_tyrePlayback.GetFramesAvailable(), BufferFrames);
            if (frames > 0)
            {
                _tyres.Fill(_tyreSamples.AsSpan(0, frames), Math.Abs(vehicle.ForwardSpeed), Skid(vehicle), Hardness(vehicle));
                FillFrames(_tyreSamples, frames, _driver["audio.tyreVolume"]);
                _tyrePlayback.PushBuffer(_frames.AsSpan(0, frames));
            }
        }
    }

    private AudioStreamGeneratorPlayback? StartPlayer()
    {
        var player = new AudioStreamPlayer
        {
            Stream = new AudioStreamGenerator { MixRate = SampleRate, BufferLength = (float)BufferSeconds },
        };
        AddChild(player);
        player.Play();
        return player.GetStreamPlayback() as AudioStreamGeneratorPlayback;
    }

    // Monovzorky z jadra sa zosilnia hlasitosťou z driver.json a zapíšu do oboch kanálov rovnako.
    private void FillFrames(float[] samples, int count, double volume)
    {
        for (int i = 0; i < count; i++)
        {
            float value = Math.Clamp((float)(samples[i] * volume), -1f, 1f);
            _frames[i] = new Vector2(value, value);
        }
    }

    // Šmyk od 0 do 1: najväčšia hodnota cez kolesá s dostatočnou silou, nasýtenie nad 90 % a rýchla strata záberu.
    private static double Skid(Vehicle vehicle)
    {
        double speed = vehicle.ForwardSpeed;
        double skid = 0;
        for (int i = 0; i < 4; i++)
        {
            var wheel = vehicle.GetWheel(i);
            if (wheel.NormalForce <= LoadedWheelForce)
            {
                continue;
            }

            double rolling = Math.Max(Math.Abs(speed), Math.Abs(wheel.SpinRate) * RollingRadius);
            double slipSpeed = Math.Max(Math.Abs(wheel.SlipRatio) * rolling, SlipSpeedFloor * Math.Abs(speed));
            double saturation = Math.Clamp((wheel.Saturation - 0.9) / 0.6, 0, 1);
            double slip = Math.Clamp(slipSpeed / 4, 0, 1);
            skid = Math.Max(skid, saturation * slip);
        }

        return skid;
    }

    // Tvrdosť povrchu pod autom: asfalt 1, klzké 0.6, tráva a hlina 0 (mäkký povrch namiesto pískania dáva šum).
    private double Hardness(Vehicle vehicle)
    {
        byte surface = _ground.GetSurface(vehicle.Position.X, vehicle.Position.Z);
        return surface switch
        {
            TestTrack.Asphalt => 1,
            TestTrack.Slick => 0.6,
            _ => 0,
        };
    }
}
