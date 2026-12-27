using System;
using Godot;
using Kontraband.Physics;

namespace Kontraband.Game;

// Hrudky blata, ktoré pneumatika odhadzuje pri prešmyknutí na mäkkej zemi. Každé koleso má vlastný vysielač priamo vo
// svete, takže hrudky ostanú tam, kde dopadnú, a nejdú s autom. Na pevnej zemi je preklz mäkkej zeme 0, nič nelieta.
// V --headless sa tento uzol nevytvára.
public partial class MudSpray : Node3D
{
    private const int WheelCount = 4;
    // Hrudky sa odhadzujú pri preklze nad 1 m/s na kolese, ktoré nesie aspoň 100 N (rovnako ako zvuk pneumatík).
    private const double EmitSlip = 1;
    private const double LoadedWheelForce = 100;
    // Množstvo rastie s preklzom až do 6 m/s; aspoň 15 % hrudiek sa vysiela, kým koleso odhadzuje.
    private const double FullSlip = 6;
    private const double MinAmount = 0.15;
    // Rýchlosť hrudiek je polovica preklzu, najviac 9 m/s; každá hrudka dostane 70 až 100 % tejto rýchlosti.
    private const double SpeedPerSlip = 0.5;
    private const double MaxSpeed = 9;
    private const double MinSpeedShare = 0.7;
    // Smer: proti pohybu pásu po zemi a nahor; zvislá zložka je 0.8 vodorovnej.
    private const double UpShare = 0.8;
    private const float ClodSpread = 25;
    // Hrudka je hnedá kocka 5 cm; mierka 0.4 až 1 ju robí 2 až 5 cm.
    private const float ClodSize = 0.05f;
    private const float ClodScaleMin = 0.4f;
    private const float ClodScaleMax = 1f;
    private const int ClodsPerWheel = 24;
    private const float ClodLifetime = 0.8f;
    private const float GravityAcceleration = 9.8f;
    // Vysielač je 5 cm nad bodom styku, aby hrudky nevznikali v zemi.
    private const double ContactLift = 0.05;
    // Oblasť viditeľnosti okolo vysielača; hrudky letia najviac asi 7 m, takže ich kamera nesmie orezať.
    private static readonly Aabb VisibleArea = new(new Vector3(-15, -15, -15), new Vector3(30, 30, 30));

    private readonly CarBody _car;
    private readonly Func<VehicleConfig> _config;
    private readonly GpuParticles3D[] _emitters = new GpuParticles3D[WheelCount];
    private readonly ParticleProcessMaterial[] _materials = new ParticleProcessMaterial[WheelCount];

    public MudSpray(CarBody car, Func<VehicleConfig> config)
    {
        ArgumentNullException.ThrowIfNull(car);
        ArgumentNullException.ThrowIfNull(config);
        _car = car;
        _config = config;

        // Hnedá ako blato z ForestArea.ColourAt (0.27, 0.19, 0.12), o trochu svetlejšia, aby sa hrudky na tmavom blate videli.
        var clodMaterial = new StandardMaterial3D { AlbedoColor = new Color(0.33f, 0.24f, 0.15f), Roughness = 0.95f };
        var clod = new BoxMesh { Size = new Vector3(ClodSize, ClodSize, ClodSize), Material = clodMaterial };
        for (int i = 0; i < WheelCount; i++)
        {
            // Každý vysielač má vlastný materiál, lebo smer a rýchlosť sa určujú pre každé koleso zvlášť.
            var material = new ParticleProcessMaterial
            {
                Direction = Vector3.Up,
                Spread = ClodSpread,
                Gravity = new Vector3(0, -GravityAcceleration, 0),
                ScaleMin = ClodScaleMin,
                ScaleMax = ClodScaleMax,
                AngularVelocityMin = -360,
                AngularVelocityMax = 360,
            };
            _materials[i] = material;
            _emitters[i] = new GpuParticles3D
            {
                ProcessMaterial = material,
                DrawPass1 = clod,
                Amount = ClodsPerWheel,
                Lifetime = ClodLifetime,
                LocalCoords = false,
                Emitting = false,
                VisibilityAabb = VisibleArea,
            };
            AddChild(_emitters[i]);
        }
    }

    public override void _Process(double delta)
    {
        var body = _car.VisualTransform;
        double radius = _config().TyreRadius;
        for (int i = 0; i < WheelCount; i++)
        {
            var telemetry = _car.Vehicle.GetWheel(i);
            double slip = telemetry.SoilSlipSpeed;
            double speed = Math.Abs(slip);
            var emitter = _emitters[i];
            // Kladný test, aby NaN padol medzi „neodhadzuje“.
            bool throwing = telemetry.NormalForce > LoadedWheelForce && speed > EmitSlip;
            if (!throwing)
            {
                emitter.Emitting = false;
                continue;
            }

            var pose = _car.GetVisualWheel(i);
            // Vodorovný smer kolesa: volant ho natáča okolo zvislej osi rovnako ako vzhľad auta (CarVisual.WheelBasis).
            var along = body.Basis * new Basis(Vector3.Up, (float)-pose.SteerAngle) * Vector3.Forward;
            along.Y = 0;
            along = along.Normalized();

            // Pri roztočení dopredu sa pás po zemi pohybuje dozadu (preklz > 0) a hrudky letia rovnako.
            float side = slip > 0 ? -1f : 1f;
            var direction = (along * side + Vector3.Up * (float)UpShare).Normalized();
            double launch = Math.Min(SpeedPerSlip * speed, MaxSpeed);
            var material = _materials[i];
            material.Direction = direction;
            material.InitialVelocityMin = (float)(MinSpeedShare * launch);
            material.InitialVelocityMax = (float)launch;

            // Bod styku je spodok pneumatiky: stred kolesa mínus polomer v osiach auta.
            var hub = pose.LocalPosition;
            var contact = body * GodotConvert.ToGodot(new Vec3(hub.X, hub.Y - radius, hub.Z));
            emitter.GlobalPosition = contact + body.Basis.Y * (float)ContactLift;

            emitter.AmountRatio = (float)Math.Clamp((speed - EmitSlip) / (FullSlip - EmitSlip), MinAmount, 1);
            emitter.Emitting = true;
        }
    }
}
