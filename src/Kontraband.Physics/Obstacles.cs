namespace Kontraband.Physics;

public enum ObstacleShape
{
    Log,
    Ellipsoid,
    Box,
    Stump,
}

// Prekážka v svete. Centre je stred, HalfSize polovičné rozmery v miestnych osiach, Orientation natočenie (normuje sa).
// Log: valec s osou pozdĺž miestnej X, HalfSize = (polovica dĺžky, polomer, polomer).
// Stump: zvislý valec, os je miestna Y, HalfSize = (polomer, polovica výšky, polomer).
public readonly record struct Obstacle(ObstacleShape Shape, Vec3 Centre, Vec3 HalfSize, Quat Orientation, double Friction);

// Prekážky ako pevné tvary nad zemou. Tvary sa pripravia v konštruktore; Collect a TopAt nealokujú.
public sealed class ObstacleField
{
    // Najviac toľko prekážok vráti Collect pre jeden bod.
    private const int MaxFound = 8;

    // Veľkosť bunky mriežky (m).
    private const double CellSize = 2;

    // Šírka nábehu (m): vrch stúpa od zeme na plnú výšku, keď je bod aspoň toľko vnútri obrysu.
    private const double RampWidth = 0.03;

    // Najviac buniek mriežky; väčšia oblasť by zabrala príliš veľa pamäte.
    private const double MaxCells = 4_000_000;

    private readonly Prepared[] _shapes;
    private readonly double _originX;
    private readonly double _originZ;
    private readonly int _columns;
    private readonly int _rows;

    // Prekážky bunky b sú v _cellItems od _cellStart[b] do _cellStart[b + 1] (vzostupne podľa indexu).
    private readonly int[] _cellStart;
    private readonly int[] _cellItems;

    public ObstacleField(IReadOnlyList<Obstacle> obstacles)
    {
        ArgumentNullException.ThrowIfNull(obstacles);

        _shapes = new Prepared[obstacles.Count];
        for (int i = 0; i < _shapes.Length; i++)
        {
            _shapes[i] = Prepare(i, obstacles[i]);
        }

        double minX = double.PositiveInfinity;
        double minZ = double.PositiveInfinity;
        double maxX = double.NegativeInfinity;
        double maxZ = double.NegativeInfinity;
        foreach (Prepared s in _shapes)
        {
            minX = Math.Min(minX, s.Centre.X - s.ExtentX);
            maxX = Math.Max(maxX, s.Centre.X + s.ExtentX);
            minZ = Math.Min(minZ, s.Centre.Z - s.ExtentZ);
            maxZ = Math.Max(maxZ, s.Centre.Z + s.ExtentZ);
        }

        if (_shapes.Length == 0)
        {
            minX = 0;
            minZ = 0;
            maxX = 0;
            maxZ = 0;
        }

        double columns = Math.Floor((maxX - minX) / CellSize) + 1;
        double rows = Math.Floor((maxZ - minZ) / CellSize) + 1;
        if (columns * rows > MaxCells)
        {
            throw new ArgumentException("Prekážky sú príliš ďaleko od seba na mriežku 2 m.", nameof(obstacles));
        }

        _originX = minX;
        _originZ = minZ;
        _columns = (int)columns;
        _rows = (int)rows;

        // Dva prechody: najprv počty na bunku, potom zápis indexov (CSR, bez poľa zoznamov).
        int cellCount = _columns * _rows;
        var start = new int[cellCount + 1];
        for (int i = 0; i < _shapes.Length; i++)
        {
            CellRange(_shapes[i], out int firstColumn, out int lastColumn, out int firstRow, out int lastRow);
            for (int row = firstRow; row <= lastRow; row++)
            {
                for (int column = firstColumn; column <= lastColumn; column++)
                {
                    start[row * _columns + column + 1]++;
                }
            }
        }

        for (int cell = 0; cell < cellCount; cell++)
        {
            start[cell + 1] += start[cell];
        }

        var fill = new int[cellCount];
        Array.Copy(start, fill, cellCount);
        var items = new int[start[cellCount]];
        for (int i = 0; i < _shapes.Length; i++)
        {
            CellRange(_shapes[i], out int firstColumn, out int lastColumn, out int firstRow, out int lastRow);
            for (int row = firstRow; row <= lastRow; row++)
            {
                for (int column = firstColumn; column <= lastColumn; column++)
                {
                    items[fill[row * _columns + column]++] = i;
                }
            }
        }

        _cellStart = start;
        _cellItems = items;
    }

    // Najvyššia prekážka nad bodom (x, z); ground, ak žiadna nie je vyššia ako zem.
    public double TopAt(double x, double z, double ground)
    {
        Span<int> found = stackalloc int[MaxFound];
        int count = Collect(x, z, 0, found);
        double highest = ground;
        for (int k = 0; k < count; k++)
        {
            if (TopAt(found[k], x, z, ground, out double top, out _) && top > highest)
            {
                highest = top;
            }
        }

        return highest;
    }

    // Indexy prekážok, ktorých obrys rozšírený o reach obsahuje bod (x, z), vzostupne bez opakovania.
    // Vráti počet zapísaných indexov, najviac min(found.Length, 8).
    internal int Collect(double x, double z, double reach, Span<int> found)
    {
        if (!(reach >= 0 && double.IsFinite(reach)))
        {
            throw new ArgumentOutOfRangeException(nameof(reach), reach, "Dosah musí byť konečné číslo 0 alebo väčšie.");
        }

        int capacity = Math.Min(found.Length, MaxFound);
        int count = 0;
        int firstColumn = Column(x - reach);
        int lastColumn = Column(x + reach);
        int firstRow = Row(z - reach);
        int lastRow = Row(z + reach);
        for (int row = firstRow; row <= lastRow; row++)
        {
            for (int column = firstColumn; column <= lastColumn; column++)
            {
                int cell = row * _columns + column;
                for (int k = _cellStart[cell]; k < _cellStart[cell + 1]; k++)
                {
                    int index = _cellItems[k];
                    Prepared s = _shapes[index];
                    if (Math.Abs(x - s.Centre.X) <= s.ExtentX + reach && Math.Abs(z - s.Centre.Z) <= s.ExtentZ + reach)
                    {
                        count = Insert(found, count, capacity, index);
                    }
                }
            }
        }

        return count;
    }

    // Vrch prekážky index nad bodom. Vracia true, ak bod je vnútri tvaru a vrch je nad zemou;
    // top je potom vrch s nábehom, friction trenie prekážky. Inak top = ground, friction = 0.
    internal bool TopAt(int index, double x, double z, double ground, out double top, out double friction)
    {
        Prepared s = _shapes[index];
        double qx = x - s.Centre.X;
        double qz = z - s.Centre.Z;
        if (Interval(s, qx, qz, out _, out double high))
        {
            double peak = s.Centre.Y + high;
            if (peak > ground)
            {
                double e = Inset(s, qx, qz);
                if (e > 0)
                {
                    double w = 0.5 * (1 - Math.Cos(Math.PI * Math.Min(1, e / RampWidth)));
                    top = ground + (peak - ground) * w;
                    friction = s.Friction;
                    return true;
                }
            }
        }

        top = ground;
        friction = 0;
        return false;
    }

    private int Column(double x) => Math.Clamp((int)Math.Floor((x - _originX) / CellSize), 0, _columns - 1);

    private int Row(double z) => Math.Clamp((int)Math.Floor((z - _originZ) / CellSize), 0, _rows - 1);

    private void CellRange(Prepared s, out int firstColumn, out int lastColumn, out int firstRow, out int lastRow)
    {
        firstColumn = Column(s.Centre.X - s.ExtentX);
        lastColumn = Column(s.Centre.X + s.ExtentX);
        firstRow = Row(s.Centre.Z - s.ExtentZ);
        lastRow = Row(s.Centre.Z + s.ExtentZ);
    }

    // Vloží index do vzostupne zoradeného found[0..count) bez opakovania; ak je plný, zahodí najväčší.
    private static int Insert(Span<int> found, int count, int capacity, int value)
    {
        int position = count;
        while (position > 0 && found[position - 1] > value)
        {
            position--;
        }

        if (position > 0 && found[position - 1] == value)
        {
            return count;
        }

        if (position >= capacity)
        {
            return count;
        }

        int newCount = Math.Min(count + 1, capacity);
        for (int k = newCount - 1; k > position; k--)
        {
            found[k] = found[k - 1];
        }

        found[position] = value;
        return newCount;
    }

    // Zvislica (qx, t, qz) v miestnych súradniciach (t = posun od stredu). Vráti interval [lo, hi] hodnôt t vnútri tvaru;
    // false, ak je prienik prázdny.
    private static bool Interval(Prepared s, double qx, double qz, out double lo, out double hi)
    {
        lo = double.NegativeInfinity;
        hi = double.PositiveInfinity;

        // o = Rᵀ·(qx, 0, qz) je začiatok zvislice v miestnych osiach, d = Rᵀ·(0, 1, 0) jej smer.
        Vec3 o = qx * s.RowX + qz * s.RowZ;
        Vec3 d = s.RowY;
        switch (s.Shape)
        {
            case ObstacleShape.Ellipsoid:
                return Quadratic(s.EllipsoidA, o.Dot(s.DirOverHalfSq), o.X * o.X * s.InvHalfSq.X + o.Y * o.Y * s.InvHalfSq.Y + o.Z * o.Z * s.InvHalfSq.Z - 1, ref lo, ref hi)
                    && lo <= hi;
            case ObstacleShape.Box:
                return Slab(o.X, d.X, s.Half.X, ref lo, ref hi)
                    && Slab(o.Y, d.Y, s.Half.Y, ref lo, ref hi)
                    && Slab(o.Z, d.Z, s.Half.Z, ref lo, ref hi)
                    && lo <= hi;
            case ObstacleShape.Log:
                return Slab(o.X, d.X, s.HalfLength, ref lo, ref hi)
                    && Quadratic(d.Y * d.Y + d.Z * d.Z, o.Y * d.Y + o.Z * d.Z, o.Y * o.Y + o.Z * o.Z - s.Radius * s.Radius, ref lo, ref hi)
                    && lo <= hi;
            default:
                // Stump: zvislý valec, os je miestna Y.
                return Slab(o.Y, d.Y, s.HalfLength, ref lo, ref hi)
                    && Quadratic(d.X * d.X + d.Z * d.Z, o.X * d.X + o.Z * d.Z, o.X * o.X + o.Z * o.Z - s.Radius * s.Radius, ref lo, ref hi)
                    && lo <= hi;
        }
    }

    // Vodorovná vzdialenosť bodu od obrysu dovnútra: kladná vnútri, záporná mimo.
    private static double Inset(Prepared s, double qx, double qz)
    {
        switch (s.Shape)
        {
            case ObstacleShape.Ellipsoid:
            {
                double rho2 = s.ShadowXX * qx * qx + s.ShadowXZ * qx * qz + s.ShadowZZ * qz * qz;
                if (rho2 < 1e-18)
                {
                    return s.ShadowMinRadius;
                }

                return Math.Sqrt(qx * qx + qz * qz) * (1 / Math.Sqrt(rho2) - 1);
            }

            case ObstacleShape.Box:
            {
                double best = double.PositiveInfinity;
                foreach (BoxEdge edge in s.Edges)
                {
                    best = Math.Min(best, edge.Support - Math.Abs(qx * edge.Nx + qz * edge.Nz));
                }

                return best;
            }

            default:
            {
                // Log a Stump: valec s polomerom r, os s horizontálnym priemetom dĺžky AxisC.
                double r = s.Radius;
                if (s.AxisC < 1e-6)
                {
                    return r - Math.Sqrt(qx * qx + qz * qz);
                }

                double u = Math.Abs(qx * s.AxisNx + qz * s.AxisNz);
                double v = Math.Abs(-qx * s.AxisNz + qz * s.AxisNx);
                if (v >= r)
                {
                    return r - v;
                }

                double root = Math.Sqrt(r * r - v * v);
                if (!(root > 0))
                {
                    return r - v;
                }

                double bulge = s.HalfLength * s.AxisC + s.AxisS * root;
                double slope = s.AxisS * v / root;
                return Math.Min(r - v, (bulge - u) / Math.Sqrt(1 + slope * slope));
            }
        }
    }

    // Interval t, v ktorom a·t² + 2·b·t + c ≤ 0, zúžený na [lo, hi]; false, ak je prázdny.
    private static bool Quadratic(double a, double b, double c, ref double lo, ref double hi)
    {
        if (Math.Abs(a) < 1e-12)
        {
            return c <= 0;
        }

        double disc = b * b - a * c;
        if (disc < 0)
        {
            return false;
        }

        double root = Math.Sqrt(disc);
        lo = Math.Max(lo, (-b - root) / a);
        hi = Math.Min(hi, (-b + root) / a);
        return true;
    }

    // Pás |o + t·d| ≤ h pre jednu os; rovnobežná zvislica (d ≈ 0) je celá, alebo nič.
    private static bool Slab(double o, double d, double h, ref double lo, ref double hi)
    {
        if (Math.Abs(d) < 1e-12)
        {
            return Math.Abs(o) <= h;
        }

        double first = (-h - o) / d;
        double second = (h - o) / d;
        lo = Math.Max(lo, Math.Min(first, second));
        hi = Math.Min(hi, Math.Max(first, second));
        return true;
    }

    private static Prepared Prepare(int index, Obstacle obstacle)
    {
        if (!Enum.IsDefined(obstacle.Shape))
        {
            throw Invalid(index, "tvar nie je známy.");
        }

        if (!IsFinite(obstacle.Centre))
        {
            throw Invalid(index, "poloha musí byť konečné čísla.");
        }

        Vec3 half = obstacle.HalfSize;
        if (!(IsFinite(half) && half.X > 0 && half.Y > 0 && half.Z > 0))
        {
            throw Invalid(index, "polrozmery musia byť konečné čísla väčšie ako 0.");
        }

        if (obstacle.Shape == ObstacleShape.Log && half.Y != half.Z)
        {
            throw Invalid(index, "valec musí mať polomer rovnaký v oboch osiach.");
        }

        if (obstacle.Shape == ObstacleShape.Stump && half.X != half.Z)
        {
            throw Invalid(index, "valec musí mať polomer rovnaký v oboch osiach.");
        }

        double friction = obstacle.Friction;
        if (!(double.IsFinite(friction) && friction >= 0))
        {
            throw Invalid(index, "trenie musí byť konečné číslo, nie záporné.");
        }

        Quat orientation = obstacle.Orientation;
        double norm = Math.Sqrt(orientation.W * orientation.W + orientation.X * orientation.X + orientation.Y * orientation.Y + orientation.Z * orientation.Z);
        if (!(double.IsFinite(norm) && norm > 0))
        {
            throw Invalid(index, "natočenie musí byť konečné a nenulové.");
        }

        orientation = orientation.Normalized();

        // Stĺpce matice natočenia = svetové smery miestnych osí; riadky z nich dostaneme transpozíciou.
        Vec3 axisX = orientation.Rotate(new Vec3(1, 0, 0));
        Vec3 axisY = orientation.Rotate(Vec3.Up);
        Vec3 axisZ = orientation.Rotate(new Vec3(0, 0, 1));
        var s = new Prepared
        {
            Shape = obstacle.Shape,
            Centre = obstacle.Centre,
            Half = half,
            RowX = new Vec3(axisX.X, axisY.X, axisZ.X),
            RowY = new Vec3(axisX.Y, axisY.Y, axisZ.Y),
            RowZ = new Vec3(axisX.Z, axisY.Z, axisZ.Z),
            Friction = friction,
        };

        s.ExtentX = Math.Abs(s.RowX.X) * half.X + Math.Abs(s.RowX.Y) * half.Y + Math.Abs(s.RowX.Z) * half.Z;
        s.ExtentZ = Math.Abs(s.RowZ.X) * half.X + Math.Abs(s.RowZ.Y) * half.Y + Math.Abs(s.RowZ.Z) * half.Z;

        // Vodorovné priemety polosí a_i = (RowX_i·h_i, RowZ_i·h_i); i-ta zložka Vec3 ax (az) patrí osi i.
        Vec3 ax = new(s.RowX.X * half.X, s.RowX.Y * half.Y, s.RowX.Z * half.Z);
        Vec3 az = new(s.RowZ.X * half.X, s.RowZ.Y * half.Y, s.RowZ.Z * half.Z);
        switch (obstacle.Shape)
        {
            case ObstacleShape.Ellipsoid:
            {
                Vec3 invHalfSq = new(1 / (half.X * half.X), 1 / (half.Y * half.Y), 1 / (half.Z * half.Z));
                s.InvHalfSq = invHalfSq;
                s.DirOverHalfSq = new Vec3(s.RowY.X * invHalfSq.X, s.RowY.Y * invHalfSq.Y, s.RowY.Z * invHalfSq.Z);
                s.EllipsoidA = s.RowY.X * s.RowY.X * invHalfSq.X + s.RowY.Y * s.RowY.Y * invHalfSq.Y + s.RowY.Z * s.RowY.Z * invHalfSq.Z;

                // M = Σ a_i·a_iᵀ je tieň elipsoidu na zem. det = Σ h_i²·h_j²·(zložka Y tretej osi)² > 0, lebo jednotkový vektor Y má nenulovú zložku aspoň na jednej osi.
                double m00 = ax.Dot(ax);
                double m01 = ax.Dot(az);
                double m11 = az.Dot(az);
                double det = m00 * m11 - m01 * m01;
                s.ShadowXX = m11 / det;
                s.ShadowXZ = -2 * m01 / det;
                s.ShadowZZ = m00 / det;
                double mid = (m00 + m11) / 2;
                double spread = Math.Sqrt((m00 - m11) * (m00 - m11) / 4 + m01 * m01);
                s.ShadowMinRadius = Math.Sqrt(Math.Max(0, mid - spread));
                break;
            }

            case ObstacleShape.Box:
            {
                var edges = new BoxEdge[3];
                int count = 0;
                for (int i = 0; i < 3; i++)
                {
                    double wx = Component(ax, i);
                    double wz = Component(az, i);
                    double length = Math.Sqrt(wx * wx + wz * wz);
                    if (length < 1e-9)
                    {
                        continue;
                    }

                    double nx = -wz / length;
                    double nz = wx / length;
                    double support = 0;
                    for (int j = 0; j < 3; j++)
                    {
                        support += Math.Abs(Component(ax, j) * nx + Component(az, j) * nz);
                    }

                    edges[count++] = new BoxEdge(nx, nz, support);
                }

                Array.Resize(ref edges, count);
                s.Edges = edges;
                break;
            }

            default:
            {
                // Log: os 0 (X), polomer h.Y; Stump: os 1 (Y), polomer h.X.
                int axis = obstacle.Shape == ObstacleShape.Log ? 0 : 1;
                double wx = Component(s.RowX, axis);
                double wz = Component(s.RowZ, axis);
                double c = Math.Sqrt(wx * wx + wz * wz);
                s.AxisC = c;
                s.AxisS = Math.Sqrt(Math.Max(0, 1 - c * c));
                s.Radius = obstacle.Shape == ObstacleShape.Log ? half.Y : half.X;
                s.HalfLength = Component(half, axis);
                if (c >= 1e-6)
                {
                    s.AxisNx = wx / c;
                    s.AxisNz = wz / c;
                }

                break;
            }
        }

        return s;
    }

    private static double Component(Vec3 v, int axis) => axis switch
    {
        0 => v.X,
        1 => v.Y,
        _ => v.Z,
    };

    private static bool IsFinite(Vec3 v) => double.IsFinite(v.X) && double.IsFinite(v.Y) && double.IsFinite(v.Z);

    private static ArgumentException Invalid(int index, string reason) =>
        new($"Prekážka s indexom {index}: {reason}", "obstacles");

    // Hrana obrysu boxu: jednotková normála (nx, nz) a opora obrysu v tom smere.
    private readonly record struct BoxEdge(double Nx, double Nz, double Support);

    // Tvar pripravený na dotazy: všetko, čo nezávisí od bodu, je vypočítané vopred.
    private sealed class Prepared
    {
        public ObstacleShape Shape;
        public Vec3 Centre;
        public Vec3 Half;

        // Riadky matice natočenia: RowX[i] je x-zložka i-tej miestnej osi vo svete (podobne RowY, RowZ).
        public Vec3 RowX;
        public Vec3 RowY;
        public Vec3 RowZ;

        // Polovica obdĺžnika obrysu v X a Z; Collect podľa nich vyberá kandidátov.
        public double ExtentX;
        public double ExtentZ;
        public double Friction;

        // Elipsoid: a = Σ (d_i/h_i)², zvislica sa rieši nad DirOverHalfSq a InvHalfSq.
        public Vec3 InvHalfSq;
        public Vec3 DirOverHalfSq;
        public double EllipsoidA;

        // Elipsoid: qᵀ·M⁻¹·q = ShadowXX·qx² + ShadowXZ·qx·qz + ShadowZZ·qz²; ShadowMinRadius = √λmin matice M.
        public double ShadowXX;
        public double ShadowXZ;
        public double ShadowZZ;
        public double ShadowMinRadius;

        // Box: hrany obrysu.
        public BoxEdge[] Edges = Array.Empty<BoxEdge>();

        // Log a Stump: polomer, polovica dĺžky (pozdĺž osi), horizontálny priemet osi (dĺžka AxisC, jednotkový smer AxisNx, AxisNz), zvislá zložka AxisS.
        public double Radius;
        public double HalfLength;
        public double AxisC;
        public double AxisS;
        public double AxisNx;
        public double AxisNz;
    }
}
