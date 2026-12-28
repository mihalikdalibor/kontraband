using System;
using Godot;
using Kontraband.Physics;

namespace Kontraband.Game;

// Hrudky blata a striekance, ktoré pneumatika odhadzuje pri prešmyknutí na mäkkej zemi. Každé koleso má vlastné vysielače
// priamo vo svete, takže hrudky ostanú tam, kde dopadnú, a nejdú s autom. Hrudka je nepravidelný mnohosten 1 až 5 cm;
// striekance sú drobné kvapky 0.5 až 1.2 cm, ktoré lietajú rýchlejšie a odhadzujú sa iba z vlhkej zeme. Na pevnej zemi je
// preklz mäkkej zeme 0, nič nelieta. V --headless sa tento uzol nevytvára.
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
    // Hrudka je mnohosten s polomerom 2.5 cm; mierka 0.2 až 1 ju robí 1 až 5 cm.
    private const float ClodRadius = 0.025f;
    private const float ClodScaleMin = 0.2f;
    private const float ClodScaleMax = 1f;
    private const int ClodsPerWheel = 24;
    private const float ClodLifetime = 0.8f;
    private const int ClodSeed = 7;
    private const int ClodSegments = 6;
    private const int ClodRings = 4;
    // Striekance: 40 kvapiek na koleso, 0.5 až 1.2 cm (polomer základnej gule 5 mm), rýchlejšie a rozptýlenejšie.
    private const int DropletsPerWheel = 40;
    private const float DropletRadius = 0.005f;
    private const float DropletScaleMin = 0.5f;
    private const float DropletScaleMax = 1.2f;
    private const float DropletLifetime = 0.6f;
    private const double DropletSpeedFactor = 1.5;
    private const double DropletMaxSpeed = 12;
    private const float DropletSpread = 40;
    // Striekance sa odhadzujú iba z zeme s vlhkosťou nad túto hodnotu (mapa vlhkosti 0 až 1).
    private const double DropletMinMoisture = 0.5;
    private const float GravityAcceleration = 9.8f;
    // Vysielač je 5 cm nad bodom styku, aby hrudky nevznikali v zemi.
    private const double ContactLift = 0.05;
    // Oblasť viditeľnosti okolo vysielača; hrudky letia najviac asi 7 m, takže ich kamera nesmie orezať.
    private static readonly Aabb VisibleArea = new(new Vector3(-15, -15, -15), new Vector3(30, 30, 30));

    private readonly CarBody _car;
    private readonly Func<VehicleConfig> _config;
    private readonly DeformableGround _ground;
    private readonly GpuParticles3D[] _emitters = new GpuParticles3D[WheelCount];
    private readonly ParticleProcessMaterial[] _materials = new ParticleProcessMaterial[WheelCount];
    private readonly GpuParticles3D[] _droplets = new GpuParticles3D[WheelCount];
    private readonly ParticleProcessMaterial[] _dropletMaterials = new ParticleProcessMaterial[WheelCount];

    public MudSpray(CarBody car, Func<VehicleConfig> config, DeformableGround ground)
    {
        ArgumentNullException.ThrowIfNull(car);
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(ground);
        _car = car;
        _config = config;
        _ground = ground;

        // Hnedá ako blato z ForestArea.ColourAt (0.27, 0.19, 0.12), o trochu svetlejšia, aby sa hrudky na tmavom blate videli.
        var clodMaterial = new StandardMaterial3D { AlbedoColor = new Color(0.33f, 0.24f, 0.15f), Roughness = 0.95f };
        var clod = BuildClod(clodMaterial);
        // Striekance sú mokré a tmavšie, a preto lesklejšie.
        var dropletMaterial = new StandardMaterial3D { AlbedoColor = new Color(0.16f, 0.12f, 0.08f), Roughness = 0.25f };
        var droplet = new SphereMesh { Radius = DropletRadius, Height = 2 * DropletRadius, RadialSegments = 6, Rings = 3, Material = dropletMaterial };
        for (int i = 0; i < WheelCount; i++)
        {
            // Každý vysielač má vlastný materiál, lebo smer a rýchlosť sa určujú pre každé koleso zvlášť.
            _materials[i] = NewProcess(ClodScaleMin, ClodScaleMax, ClodSpread);
            _emitters[i] = Emitter(_materials[i], clod, ClodsPerWheel, ClodLifetime);
            _dropletMaterials[i] = NewProcess(DropletScaleMin, DropletScaleMax, DropletSpread);
            _droplets[i] = Emitter(_dropletMaterials[i], droplet, DropletsPerWheel, DropletLifetime);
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
            // Kladný test, aby NaN padol medzi „neodhadzuje“.
            bool throwing = telemetry.NormalForce > LoadedWheelForce && speed > EmitSlip;
            if (!throwing)
            {
                _emitters[i].Emitting = false;
                _droplets[i].Emitting = false;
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

            // Bod styku je spodok pneumatiky: stred kolesa mínus polomer v osiach auta.
            var hub = pose.LocalPosition;
            var contact = body * GodotConvert.ToGodot(new Vec3(hub.X, hub.Y - radius, hub.Z));
            var origin = contact + body.Basis.Y * (float)ContactLift;
            float amount = (float)Math.Clamp((speed - EmitSlip) / (FullSlip - EmitSlip), MinAmount, 1);

            double launch = Math.Min(SpeedPerSlip * speed, MaxSpeed);
            Throw(_emitters[i], _materials[i], origin, direction, launch, amount);

            // Striekance len z vlhkej zeme; na suchom alebo pevnom povrchu ostanú iba hrudky.
            if (_ground.MoistureAt(contact.X, contact.Z) > DropletMinMoisture)
            {
                double dropletLaunch = Math.Min(DropletSpeedFactor * SpeedPerSlip * speed, DropletMaxSpeed);
                Throw(_droplets[i], _dropletMaterials[i], origin, direction, dropletLaunch, amount);
            }
            else
            {
                _droplets[i].Emitting = false;
            }
        }
    }

    // Vysielač na zapnutie: smer a rýchlosť z launch (m/s), podiel vysielania z amount, miesto v svete.
    private static void Throw(GpuParticles3D emitter, ParticleProcessMaterial material, Vector3 origin, Vector3 direction, double launch, float amount)
    {
        material.Direction = direction;
        material.InitialVelocityMin = (float)(MinSpeedShare * launch);
        material.InitialVelocityMax = (float)launch;
        emitter.GlobalPosition = origin;
        emitter.AmountRatio = amount;
        emitter.Emitting = true;
    }

    private static ParticleProcessMaterial NewProcess(float scaleMin, float scaleMax, float spread) => new()
    {
        Direction = Vector3.Up,
        Spread = spread,
        Gravity = new Vector3(0, -GravityAcceleration, 0),
        ScaleMin = scaleMin,
        ScaleMax = scaleMax,
        AngularVelocityMin = -360,
        AngularVelocityMax = 360,
    };

    private GpuParticles3D Emitter(ParticleProcessMaterial material, Mesh mesh, int amount, float lifetime)
    {
        var emitter = new GpuParticles3D
        {
            ProcessMaterial = material,
            DrawPass1 = mesh,
            Amount = amount,
            Lifetime = lifetime,
            LocalCoords = false,
            Emitting = false,
            VisibilityAabb = VisibleArea,
        };
        AddChild(emitter);
        return emitter;
    }

    // Hrudka: mnohosten z mriežky s dvoma pólmi a štyrmi kruhmi po šiestich vrcholoch; polomer aj smer každého vrcholu
    // sú rozhádzané pevným semenom, takže hrudky nie sú gule a scéna sa stavia vždy rovnako.
    private static ArrayMesh BuildClod(Material material)
    {
        var random = new Random(ClodSeed);
        var rows = new Vector3[ClodRings + 2][];
        for (int r = 0; r < rows.Length; r++)
        {
            double polar = Math.PI * r / (ClodRings + 1);
            int count = r == 0 || r == rows.Length - 1 ? 1 : ClodSegments;
            rows[r] = new Vector3[count];
            for (int s = 0; s < count; s++)
            {
                double azimuth = 2 * Math.PI * s / ClodSegments + 0.25 * (random.NextDouble() - 0.5);
                double radius = ClodRadius * (0.7 + 0.6 * random.NextDouble());
                rows[r][s] = new Vector3(
                    (float)(radius * Math.Sin(polar) * Math.Cos(azimuth)),
                    (float)(radius * Math.Cos(polar)),
                    (float)(radius * Math.Sin(polar) * Math.Sin(azimuth)));
            }
        }

        var tool = new SurfaceTool();
        tool.Begin(Mesh.PrimitiveType.Triangles);
        tool.SetMaterial(material);
        for (int s = 0; s < ClodSegments; s++)
        {
            int n = (s + 1) % ClodSegments;
            AddClodTriangle(tool, rows[0][0], rows[1][s], rows[1][n]);
            AddClodTriangle(tool, rows[ClodRings][s], rows[ClodRings + 1][0], rows[ClodRings][n]);
        }

        for (int r = 1; r < ClodRings; r++)
        {
            for (int s = 0; s < ClodSegments; s++)
            {
                int n = (s + 1) % ClodSegments;
                AddClodTriangle(tool, rows[r][s], rows[r + 1][s], rows[r + 1][n]);
                AddClodTriangle(tool, rows[r][s], rows[r + 1][n], rows[r][n]);
            }
        }

        return tool.Commit();
    }

    // Godot má prednú stranu v smere hodinových ručičiek: (b − a) × (c − a) má smerovať dovnútra, takže sa trojuholník
    // otočí, ak smeruje von (od stredu hrudky); normála je vonkajšia.
    private static void AddClodTriangle(SurfaceTool tool, Vector3 a, Vector3 b, Vector3 c)
    {
        var outward = ((a + b + c) / 3).Normalized();
        if ((b - a).Cross(c - a).Dot(outward) > 0)
        {
            (b, c) = (c, b);
        }

        tool.SetNormal(outward);
        tool.AddVertex(a);
        tool.AddVertex(b);
        tool.AddVertex(c);
    }
}
