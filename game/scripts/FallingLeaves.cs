using System;
using Godot;

namespace Kontraband.Game;

// Padajúce lístie v lese: jeden GpuParticles3D okolo kamery, kváder 40 × 12 × 40 m, 60 listov. List padá rovnomerne
// 0.6 m/s a kolíše sa turbulenciou. Lístie zostáva v svete (nejde s kamerou), takže za autom ostane, kým dopadne.
// Vysiela iba v oblasti lesa (ForestArea.Contains). V --headless sa nevytvára.
public partial class FallingLeaves : GpuParticles3D
{
    private const int LeafCount = 60;
    // Polovičné rozmery kvádra (m); stred kvádra je o 7 m nad autom (focus), takže list sa rodí medzi 1 a 13 m nad zemou.
    private static readonly Vector3 Extents = new(20, 6, 20);
    // Pád 0.6 m/s; 12 m výšky je 20 s, takže život listu je na to.
    private const float FallSpeed = 0.6f;
    private const float LeafLifetime = 20;
    // Veľkosť listu (m; list buka je asi 10 cm) a farba (hnedo-okrová, jesenná). Lístia je málo, preto nie je menší.
    private static readonly Vector2 LeafSize = new(0.12f, 0.09f);
    private static readonly Color LeafColour = new(0.55f, 0.36f, 0.14f);
    // Výhľad zo všetkých vysielaných listov: list ostane vo svete, takže oblasť nesmie orezať ani vzdialené listy.
    private static readonly Aabb VisibleArea = new(new Vector3(-300, -50, -300), new Vector3(600, 100, 600));

    private readonly Func<Vector3> _focus;

    // focus: stred kvádra vo svete (kamera vo výške nad autom); berie sa pri každom snímku.
    public FallingLeaves(Func<Vector3> focus)
    {
        ArgumentNullException.ThrowIfNull(focus);
        _focus = focus;
        var process = new ParticleProcessMaterial
        {
            EmissionShape = ParticleProcessMaterial.EmissionShapeEnum.Box,
            EmissionBoxExtents = Extents,
            Direction = Vector3.Down,
            Spread = 10,
            InitialVelocityMin = FallSpeed,
            InitialVelocityMax = FallSpeed,
            Gravity = Vector3.Zero,
            ScaleMin = 0.7f,
            ScaleMax = 1.3f,
            AngularVelocityMin = -120,
            AngularVelocityMax = 120,
            // Kolísanie: turbulencia mení smer pádu pomaly a jemne, aby list nepadal priamo.
            TurbulenceEnabled = true,
            TurbulenceNoiseStrength = 0.6f,
            TurbulenceInfluenceMin = 0.1f,
            TurbulenceInfluenceMax = 0.3f,
        };
        ProcessMaterial = process;
        DrawPass1 = new QuadMesh
        {
            Size = LeafSize,
            Material = new StandardMaterial3D
            {
                AlbedoColor = LeafColour,
                Roughness = 0.8f,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            },
        };
        Amount = LeafCount;
        Lifetime = LeafLifetime;
        // Svet sa začne s lístím už padajúcim, nie s prázdnym lesom.
        Preprocess = LeafLifetime;
        LocalCoords = false;
        Emitting = false;
        VisibilityAabb = VisibleArea;
    }

    public override void _Process(double delta)
    {
        var focus = _focus();
        GlobalPosition = new Vector3(focus.X, focus.Y, focus.Z);
        Emitting = ForestArea.Contains(focus.X, focus.Z);
    }
}
