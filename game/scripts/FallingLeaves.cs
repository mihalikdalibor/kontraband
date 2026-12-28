using System;
using Godot;

namespace Kontraband.Game;

// Padajúce lístie v lese: jeden GpuParticles3D okolo kamery, kváder 40 × 12 × 40 m, počet listov podľa kvality grafiky.
// Pohyb počíta shader leaf_fall.gdshader: list padá a nesie ho vietor (Wind), takže lístie ostáva vo svete a za autom
// ostane, kým dopadne. Uzol je v počiatku a lístie je vo svete. Vysiela iba v oblasti lesa (ForestArea.Contains).
// V --headless sa nevytvára.
public partial class FallingLeaves : GpuParticles3D
{
    private const string ShaderPath = "res://shaders/leaf_fall.gdshader";
    // Polovičné rozmery kvádra (m); stred kvádra je o 7 m nad autom (focus), takže list sa rodí medzi 1 a 13 m nad zemou.
    private static readonly Vector3 Extents = new(20, 6, 20);
    // Pád 0.6 m/s počíta shader; 12 m výšky je 20 s, takže život listu je na to.
    private const float LeafLifetime = 20;
    // Dĺžka listu (m) pred mierkou z shadera (0.7 až 1.3, takže 5 až 9 cm). Preloženie stredu (podiel dĺžky) robí z listu
    // V, aby zblízka nebol kartička. Farbu z kľúča listu dáva shader leaf_fall.gdshader.
    private const float LeafLength = 0.07f;
    private const float LeafFold = 0.08f;
    // Výhľad zo všetkých vysielaných listov: list ostane vo svete, takže oblasť nesmie orezať ani vzdialené listy.
    // Relatívne ku kamere (focus), lebo uzol je v počiatku.
    private static readonly Aabb VisibleArea = new(new Vector3(-300, -50, -300), new Vector3(600, 100, 600));
    // Pomer počtu listov: pri tichu najmenej tretina, od 6 m/s vetra (v strede kvádra) všetky.
    private const double CalmShare = 0.35;
    private const double FullWindSpeed = 6;

    private readonly Func<Vector3> _focus;
    private readonly Wind _wind;
    private readonly ShaderMaterial _motion;

    // focus: stred kvádra vo svete (kamera vo výške nad autom); berie sa pri každom snímku. wind: vietor, ktorý nesie lístie.
    public FallingLeaves(Func<Vector3> focus, Wind wind)
    {
        ArgumentNullException.ThrowIfNull(focus);
        ArgumentNullException.ThrowIfNull(wind);
        _focus = focus;
        _wind = wind;
        _motion = new ShaderMaterial { Shader = LoadShader(ShaderPath) };
        _motion.SetShaderParameter("extents", Extents);
        ProcessMaterial = _motion;
        DrawPass1 = BuildLeafMesh();
        Lifetime = LeafLifetime;
        // Svet sa začne s lístím už padajúcim, nie s prázdnym lesom. Stred sa nastaví pred prvým simulovaním.
        Preprocess = LeafLifetime;
        LocalCoords = false;
        Emitting = false;
        VisibilityAabb = VisibleArea;
        Follow(_focus());
    }

    // Kvalita (F3): počet listov; počet nastaví ApplyQuality hneď po vytvorení, preto ho konštruktor nezadáva.
    public void ApplyQuality(GraphicsLevel level)
    {
        ArgumentNullException.ThrowIfNull(level);
        Amount = level.Leaves;
    }

    public override void _Process(double delta)
    {
        var focus = _focus();
        Emitting = ForestArea.Contains(focus.X, focus.Z);
        Follow(focus);
        double speed = _wind.Field.SpeedAt(focus.X, focus.Z);
        AmountRatio = (float)Math.Clamp(CalmShare + (1 - CalmShare) * speed / FullWindSpeed, CalmShare, 1);
    }

    // Kváder sa drží kamery: shader rodí a balí lístie okolo stredu, a výhľad sa posúva s ním.
    private void Follow(Vector3 focus)
    {
        _motion.SetShaderParameter("centre", focus);
        VisibilityAabb = new Aabb(focus + VisibleArea.Position, VisibleArea.Size);
    }

    // Sieť listu: osem trojuholníkov okolo stredu. Báza a špička sú na osi, ktorá je preložená o LeafFold, a okraje sú v rovine,
    // takže list má hrebeň. Farba je z vrcholov (biela) a odtieň dáva COLOR v shaderi; materiál ju berie ako albedo.
    private static ArrayMesh BuildLeafMesh()
    {
        // Obrys v dĺžkach listu, oválny so špičkou: báza, horný okraj, špička, dolný okraj; o osi (báza a špička) platí preloženie.
        (float X, float Y, bool OnAxis)[] outline =
        [
            (-0.5f, 0, true), (-0.38f, 0.22f, false), (-0.05f, 0.36f, false), (0.3f, 0.2f, false),
            (0.5f, 0, true), (0.3f, -0.2f, false), (-0.05f, -0.36f, false), (-0.38f, -0.22f, false),
        ];
        var centre = new Vector3(0, 0, LeafFold * LeafLength);
        Vector3 Vertex(int i) => new(outline[i].X * LeafLength, outline[i].Y * LeafLength, outline[i].OnAxis ? centre.Z : 0);
        var tool = new SurfaceTool();
        tool.Begin(Mesh.PrimitiveType.Triangles);
        tool.SetMaterial(new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            Roughness = 0.8f,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        });
        for (int i = 0; i < outline.Length; i++)
        {
            foreach (var point in new[] { centre, Vertex(i), Vertex((i + 1) % outline.Length) })
            {
                tool.SetColor(Colors.White);
                tool.AddVertex(point);
            }
        }

        tool.GenerateNormals();
        return tool.Commit();
    }

    private static Shader LoadShader(string path) =>
        GD.Load<Shader>(path) ?? throw new InvalidOperationException($"Shader {path} sa nedá načítať.");
}
