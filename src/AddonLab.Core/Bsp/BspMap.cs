using System.Buffers.Binary;
using System.Text;
using AddonLab.Core.Py;
using AddonLab.Core.Watch;

namespace AddonLab.Core.Bsp;

/// <summary>3D vector of doubles (BSP float32 values converted exactly).</summary>
public readonly record struct Vec3(double X, double Y, double Z)
{
    public double this[int i] => i switch
    {
        0 => X,
        1 => Y,
        2 => Z,
        _ => throw new ArgumentOutOfRangeException(nameof(i)),
    };
}

/// <summary>Map face: plane normal (towards the front side), plane distance, polygon points, base material.</summary>
public sealed record BspFace(Vec3 Normal, double Dist, IReadOnlyList<Vec3> Points, string Material);

/// <summary>Ray hit: distance rounded to 0.1, material, normal rounded to 0.01 (Python <c>round</c>).</summary>
public readonly record struct RayHit(double Distance, string Material, Vec3 Normal);

/// <summary>
/// Ports of <c>povrch.lump</c>, <c>map_faces</c>, <c>face_ray</c>, <c>overlays_at</c>, <c>view_dir</c>, <c>cone</c>
/// (spec bsp.md). The floating point operations keep the oracle's order exactly – do not refactor into vector helpers.
/// </summary>
public sealed class BspMap
{
    public const double Eye = 64.0;

    private const int SkipFlags = 0x80 | 0x100 | 0x200; // nodraw, hint, skip
    private const int FaceSize = 56;
    private const int TexInfoSize = 72;
    private const int TexDataSize = 32;
    private const int OverlaySize = 352;

    private readonly byte[] _raw;
    private readonly bool _oracle;
    private IReadOnlyList<BspFace>? _faces;

    /// <param name="raw">The BSP file.</param>
    /// <param name="oracle">
    /// true = the oracle's face orientation (<c>povrch.py</c> flips the plane when <c>side</c> is set). App deviation (25 Nov):
    /// <c>side</c> is only <c>planenum &amp; 1</c> (verified on d1_trainstation_01: 5319 faces (0,0), 3714 faces (1,1), nothing
    /// else), the referenced plane already faces the front – flipping it turned 41 % of the faces (ceilings, walls facing
    /// -x/-y) away from the player and the ray never hit them.
    /// </param>
    public BspMap(byte[] raw, bool oracle = false)
    {
        _raw = raw ?? throw new ArgumentNullException(nameof(raw));
        _oracle = oracle;
    }

    /// <summary><c>lump(raw, i)</c>.</summary>
    public ReadOnlySpan<byte> Lump(int i)
    {
        var o = BinaryPrimitives.ReadInt32LittleEndian(_raw.AsSpan(8 + (i * 16)));
        var l = BinaryPrimitives.ReadInt32LittleEndian(_raw.AsSpan(12 + (i * 16)));
        // Python slicing clips silently.
        var start = Math.Clamp(o, 0, _raw.Length);
        var end = Math.Clamp(o + l, start, _raw.Length);
        return _raw.AsSpan(start, end - start);
    }

    /// <summary><c>map_faces(raw)</c>: faces without nodraw/hint/skip, in lump order (HDR lump 58 when larger).</summary>
    public IReadOnlyList<BspFace> Faces => _faces ??= LoadFaces();

    private List<BspFace> LoadFaces()
    {
        var verts = Lump(3);
        var edges = Lump(12);
        var se = Lump(13);
        var ti = Lump(6);
        var td = Lump(2);
        var sd = Lump(43);
        var st = Lump(44);
        var pl = Lump(1);
        var fc = Lump(7);
        if (Lump(58).Length > fc.Length)
        {
            fc = Lump(58);
        }

        var res = new List<BspFace>(fc.Length / FaceSize);
        for (var f = 0; f < fc.Length / FaceSize; f++)
        {
            var rec = fc.Slice(f * FaceSize, FaceSize);
            int pn = BinaryPrimitives.ReadUInt16LittleEndian(rec);
            var side = (sbyte)rec[2];
            var fe = BinaryPrimitives.ReadInt32LittleEndian(rec[4..]);
            int ne = BinaryPrimitives.ReadUInt16LittleEndian(rec[8..]);
            int tinf = BinaryPrimitives.ReadInt16LittleEndian(rec[10..]);
            if (tinf < 0)
            {
                continue;
            }

            var flags = BinaryPrimitives.ReadInt32LittleEndian(ti[((tinf * TexInfoSize) + 64)..]);
            var tdi = BinaryPrimitives.ReadInt32LittleEndian(ti[((tinf * TexInfoSize) + 68)..]);
            if ((flags & SkipFlags) != 0)
            {
                continue;
            }

            var plane = pl[(pn * 20)..];
            double nx = F(plane, 0), ny = F(plane, 4), nz = F(plane, 8), dist = F(plane, 12);
            if (_oracle && side != 0)
            {
                (nx, ny, nz, dist) = (-nx, -ny, -nz, -dist);
            }

            var pts = new Vec3[ne];
            for (var k = 0; k < ne; k++)
            {
                var e = BinaryPrimitives.ReadInt32LittleEndian(se[((fe + k) * 4)..]);
                var edge = edges[(Math.Abs(e) * 4)..];
                int vi = BinaryPrimitives.ReadUInt16LittleEndian(e >= 0 ? edge : edge[2..]);
                var v = verts[(vi * 12)..];
                pts[k] = new Vec3(F(v, 0), F(v, 4), F(v, 8));
            }

            var nameId = BinaryPrimitives.ReadInt32LittleEndian(td[((tdi * TexDataSize) + 12)..]);
            var so = BinaryPrimitives.ReadInt32LittleEndian(st[(nameId * 4)..]);
            var mat = ConsoleLogParser.BaseMaterial(CString(sd, so)).Material;
            res.Add(new BspFace(new Vec3(nx, ny, nz), dist, pts, mat));
        }

        return res;
    }

    /// <summary><c>face_ray(raw, eye, d, maxd)</c>: faces hit by the ray, sorted like Python tuples (stable).</summary>
    public List<RayHit> FaceRay(Vec3 eye, Vec3 d, double maxd = 3000.0)
    {
        var hits = new List<RayHit>();
        foreach (var face in Faces)
        {
            double nx = face.Normal.X, ny = face.Normal.Y, nz = face.Normal.Z;
            var den = (nx * d.X) + (ny * d.Y) + (nz * d.Z);
            if (den >= -1e-6)
            {
                continue; // only faces turned towards the player
            }

            var t = (face.Dist - ((nx * eye.X) + (ny * eye.Y) + (nz * eye.Z))) / den;
            if (t < 0 || t > maxd)
            {
                continue;
            }

            double px = eye.X + (d.X * t), py = eye.Y + (d.Y * t), pz = eye.Z + (d.Z * t);
            var pts = face.Points;
            var ne = pts.Count;
            var inside = true;
            var sgn = 0;
            for (var k = 0; k < ne; k++)
            {
                Vec3 a = pts[k], b = pts[(k + 1) % ne];
                double u0 = b.X - a.X, u1 = b.Y - a.Y, u2 = b.Z - a.Z;
                double v0 = px - a.X, v1 = py - a.Y, v2 = pz - a.Z;
                var s = ((((u1 * v2) - (u2 * v1)) * nx) + (((u2 * v0) - (u0 * v2)) * ny)) + (((u0 * v1) - (u1 * v0)) * nz);
                if (Math.Abs(s) < 1e-3)
                {
                    continue;
                }

                if (sgn == 0)
                {
                    sgn = s > 0 ? 1 : -1;
                }
                else if (s > 0 != sgn > 0)
                {
                    inside = false;
                    break;
                }
            }

            if (inside)
            {
                hits.Add(new RayHit(
                    PyFormat.Round(t, 1),
                    face.Material,
                    new Vec3(PyFormat.Round(nx, 2), PyFormat.Round(ny, 2), PyFormat.Round(nz, 2))));
            }
        }

        return hits.OrderBy(h => h, HitComparer.Instance).ToList();
    }

    /// <summary>
    /// <c>overlays_at(raw, p, tol)</c>: materials of info_overlays whose quad contains <paramref name="p"/>
    /// (within <paramref name="tol"/> of their plane); unique, in lump order, lower-cased.
    /// </summary>
    public List<string> OverlaysAt(Vec3 p, double tol = 16.0)
    {
        var ov = Lump(45);
        var ti = Lump(6);
        var td = Lump(2);
        var sd = Lump(43);
        var st = Lump(44);
        var res = new List<string>();
        Span<double> uv = stackalloc double[12];
        for (var i = 0; i < ov.Length / OverlaySize; i++)
        {
            var o = ov.Slice(i * OverlaySize, OverlaySize);
            int tinf = BinaryPrimitives.ReadInt16LittleEndian(o[4..]);
            for (var k = 0; k < 4; k++)
            {
                uv[k * 3] = F(o, 280 + (k * 12));
                uv[(k * 3) + 1] = F(o, 284 + (k * 12));
                uv[(k * 3) + 2] = F(o, 288 + (k * 12));
            }

            double ox = F(o, 328), oy = F(o, 332), oz = F(o, 336);
            double n0 = F(o, 340), n1 = F(o, 344), n2 = F(o, 348);
            double bu0 = uv[2], bu1 = uv[5], bu2 = uv[8];
            double bv0 = (n1 * bu2) - (n2 * bu1), bv1 = (n2 * bu0) - (n0 * bu2), bv2 = (n0 * bu1) - (n1 * bu0);
            double r0 = p.X - ox, r1 = p.Y - oy, r2 = p.Z - oz;

            // Python sum() starts with int 0: 0 + a + b + c.
            if (Math.Abs(0.0 + (r0 * n0) + (r1 * n1) + (r2 * n2)) > tol)
            {
                continue;
            }

            var x = 0.0 + (r0 * bu0) + (r1 * bu1) + (r2 * bu2);
            var y = 0.0 + (r0 * bv0) + (r1 * bv1) + (r2 * bv2);
            var sg = 0;
            var inside = true;
            for (var k = 0; k < 4; k++)
            {
                var k2 = (k + 1) % 4;
                double ax = uv[k * 3], ay = uv[(k * 3) + 1], bx = uv[k2 * 3], by = uv[(k2 * 3) + 1];
                var c = ((bx - ax) * (y - ay)) - ((by - ay) * (x - ax));
                if (Math.Abs(c) < 1e-6)
                {
                    continue;
                }

                if (sg == 0)
                {
                    sg = c > 0 ? 1 : -1;
                }
                else if (c > 0 != sg > 0)
                {
                    inside = false;
                    break;
                }
            }

            if (inside)
            {
                var tdi = BinaryPrimitives.ReadInt32LittleEndian(ti[((tinf * TexInfoSize) + 68)..]);
                var nameId = BinaryPrimitives.ReadInt32LittleEndian(td[((tdi * TexDataSize) + 12)..]);
                var so = BinaryPrimitives.ReadInt32LittleEndian(st[(nameId * 4)..]);
                var m = CString(sd, so).ToLowerInvariant();
                if (!res.Contains(m))
                {
                    res.Add(m);
                }
            }
        }

        return res;
    }

    /// <summary><c>view_dir(ang)</c>: pitch and yaw in degrees → unit direction; roll ignored.</summary>
    public static Vec3 ViewDir(double pitch, double yaw)
    {
        double p = Radians(pitch), y = Radians(yaw);
        return new Vec3(Math.Cos(p) * Math.Cos(y), Math.Cos(p) * Math.Sin(y), -Math.Sin(p));
    }

    /// <summary>
    /// <c>cone(raw, eye, ang)</c>: hits of the centre ray (without <c>tools/</c>) and the first hit of rays at ±3, 6, 10°
    /// in 8 directions, first occurrence per material (insertion order).
    /// </summary>
    public (List<RayHit> Center, List<KeyValuePair<string, RayHit>> Near) Cone(Vec3 eye, IReadOnlyList<double> ang)
    {
        ArgumentNullException.ThrowIfNull(ang);
        var center = FaceRay(eye, ViewDir(ang[0], ang[1])).Where(h => !IsTool(h.Material)).ToList();
        var near = new List<KeyValuePair<string, RayHit>>();
        foreach (var st in new[] { 3, 6, 10 })
        {
            for (var k = 0; k < 8; k++)
            {
                var a = Radians(45 * k);
                var h = FaceRay(eye, ViewDir(ang[0] + (st * Math.Sin(a)), ang[1] + (st * Math.Cos(a))))
                    .Where(x => !IsTool(x.Material)).ToList();
                if (h.Count > 0 && !near.Any(n => n.Key == h[0].Material))
                {
                    near.Add(new(h[0].Material, h[0]));
                }
            }
        }

        return (center, near);
    }

    /// <summary>Python <c>math.radians</c>: <c>x * (pi / 180)</c>.</summary>
    public static double Radians(double x) => x * DegToRad;

    private const double DegToRad = Math.PI / 180.0;

    private static bool IsTool(string m) => m.StartsWith("tools/", StringComparison.Ordinal);

    private static double F(ReadOnlySpan<byte> b, int offset) => BinaryPrimitives.ReadSingleLittleEndian(b[offset..]);

    /// <summary><c>sd[so:sd.index(b"\0", so)].decode("latin-1")</c>.</summary>
    private static string CString(ReadOnlySpan<byte> sd, int so)
    {
        var rest = sd[so..];
        var end = rest.IndexOf((byte)0);
        if (end < 0)
        {
            throw new InvalidDataException("Unterminated BSP string."); // ValueError in the oracle
        }

        return Encoding.Latin1.GetString(rest[..end]);
    }

    /// <summary>Python tuple order: distance, material (code points), normal x, y, z.</summary>
    private sealed class HitComparer : IComparer<RayHit>
    {
        public static readonly HitComparer Instance = new();

        public int Compare(RayHit a, RayHit b)
        {
            var c = Cmp(a.Distance, b.Distance);
            if (c != 0)
            {
                return c;
            }

            c = string.CompareOrdinal(a.Material, b.Material);
            if (c != 0)
            {
                return c;
            }

            c = Cmp(a.Normal.X, b.Normal.X);
            return c != 0 ? c : (c = Cmp(a.Normal.Y, b.Normal.Y)) != 0 ? c : Cmp(a.Normal.Z, b.Normal.Z);
        }

        // -0.0 == 0.0 like Python (the stable sort then keeps the original order).
        private static int Cmp(double x, double y) => x < y ? -1 : x > y ? 1 : 0;
    }
}
