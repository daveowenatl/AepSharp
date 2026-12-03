using System.Buffers.Binary;
using AepSharp.Rifx;

namespace AepSharp;

/// <summary>
/// A point of a path in the path's normalized bounds (0–1 across <see cref="AepPath.Bounds"/>), or,
/// for a tangent, an offset from its vertex in those same normalized units.
/// </summary>
public readonly record struct AepPathPoint(double X, double Y);

/// <summary>The bounds a path's points are normalized to, as the file stores them (four floats after the header flags).</summary>
public readonly record struct AepPathBounds(double Left, double Top, double Right, double Bottom);

/// <summary>
/// A bezier path as a mask shape or a shape layer's Path property stores it: a header
/// (<c>shph</c>: flags and bounds) and a vertex table (<c>ldat</c>: three points per vertex).
/// </summary>
/// <remarks>
/// Layout observed on masks and shape paths written by After Effects 2026: bit 3 of the header's
/// fourth byte is set for an open path; the bounds are four big-endian f32s at offset 4; the point
/// table is (x, y) f32 pairs in the normalized bounds, three per vertex: vertex i, the out handle of
/// vertex i, then the in handle of vertex i + 1, so the last record is vertex 0's in handle (per
/// EffectCraft's aep-format.md §3.8, verified against After Effects' read-back of an ellipse mask).
/// A path with no static vertices (an expression builds it, or it was never drawn) has an empty
/// <see cref="Vertices"/>.
/// </remarks>
public sealed class AepPath
{
    public bool Closed { get; internal set; }
    public AepPathBounds Bounds { get; internal set; }

    /// <summary>The vertices, in the normalized bounds.</summary>
    public IReadOnlyList<AepPathPoint> Vertices { get; internal set; } = Array.Empty<AepPathPoint>();

    /// <summary>
    /// Each vertex's incoming handle as an offset from the vertex (After Effects' <c>inTangents</c>),
    /// in normalized units; zero for a sharp corner.
    /// </summary>
    public IReadOnlyList<AepPathPoint> InTangents { get; internal set; } = Array.Empty<AepPathPoint>();

    /// <summary>
    /// Each vertex's outgoing handle as an offset from the vertex (After Effects' <c>outTangents</c>),
    /// in normalized units; zero for a sharp corner.
    /// </summary>
    public IReadOnlyList<AepPathPoint> OutTangents { get; internal set; } = Array.Empty<AepPathPoint>();

    private const int PointSize = 8;
    private const int PointsPerVertex = 3;

    internal static AepPath? Decode(RifxList shap)
    {
        var header = shap.FindByType("shph")?.GetBytes();
        if (header is null || header.Length < 20)
            return null;
        var path = new AepPath
        {
            Closed = (header[3] & (1 << 3)) == 0,
            Bounds = new AepPathBounds(
                BinaryPrimitives.ReadSingleBigEndian(header.AsSpan(4)),
                BinaryPrimitives.ReadSingleBigEndian(header.AsSpan(8)),
                BinaryPrimitives.ReadSingleBigEndian(header.AsSpan(12)),
                BinaryPrimitives.ReadSingleBigEndian(header.AsSpan(16))),
        };

        var list = shap.SublistFind("list");
        var lhd3 = list?.FindByType("lhd3")?.GetBytes();
        var ldat = list?.FindByType("ldat")?.GetBytes();
        if (lhd3 is null || lhd3.Length < 20 || ldat is null)
            return path;
        var count = BinaryPrimitives.ReadUInt16BigEndian(lhd3.AsSpan(10));
        var itemSize = BinaryPrimitives.ReadUInt16BigEndian(lhd3.AsSpan(18));
        if (count == 0 || itemSize < PointSize)
            return path;

        var points = Math.Min((int)count, ldat.Length / itemSize);
        var n = points / PointsPerVertex;
        if (n == 0)
            return path;

        var vertices = new AepPathPoint[n];
        var outHandles = new AepPathPoint[n];
        var inHandles = new AepPathPoint[n];
        for (var i = 0; i < n; i++)
        {
            var record = i * PointsPerVertex;
            vertices[i] = Point(ldat, record * itemSize);
            outHandles[i] = Point(ldat, (record + 1) * itemSize);
            inHandles[(i + 1) % n] = Point(ldat, (record + 2) * itemSize);
        }
        path.Vertices = vertices;
        path.InTangents = vertices.Select((v, i) => Offset(inHandles[i], v)).ToArray();
        path.OutTangents = vertices.Select((v, i) => Offset(outHandles[i], v)).ToArray();
        return path;
    }

    private static AepPathPoint Offset(AepPathPoint handle, AepPathPoint vertex) => new(handle.X - vertex.X, handle.Y - vertex.Y);

    private static readonly AepPathBounds UnitBounds = new(0, 0, 1, 1);

    /// <summary>
    /// Blends two paths with the same vertex count point by point in their absolute coordinates (each
    /// path's points mapped through its own bounds); null when the vertex counts differ.
    /// </summary>
    internal static AepPath? Blend(AepPath a, AepPath b, double t)
    {
        if (a.Vertices.Count != b.Vertices.Count)
            return null;
        static double Lerp(double x, double y, double t) => x + (y - x) * t;
        AepPathPoint[] Points(Func<AepPath, IReadOnlyList<AepPathPoint>> select, bool offset) =>
            Enumerable.Range(0, a.Vertices.Count).Select(i =>
            {
                var (pa, pb) = (Absolute(a, select(a)[i], offset), Absolute(b, select(b)[i], offset));
                return new AepPathPoint(Lerp(pa.X, pb.X, t), Lerp(pa.Y, pb.Y, t));
            }).ToArray();
        return new AepPath
        {
            Closed = a.Closed,
            Bounds = UnitBounds,
            Vertices = Points(p => p.Vertices, offset: false),
            InTangents = Points(p => p.InTangents, offset: true),
            OutTangents = Points(p => p.OutTangents, offset: true),
        };
    }

    // A point (or, for a tangent, an offset) in the coordinates the bounds are given in.
    private static AepPathPoint Absolute(AepPath path, AepPathPoint point, bool offset)
    {
        var b = path.Bounds;
        var (w, h) = (b.Right - b.Left, b.Bottom - b.Top);
        return offset ? new(point.X * w, point.Y * h) : new(b.Left + point.X * w, b.Top + point.Y * h);
    }

    private static AepPathPoint Point(byte[] ldat, int offset) =>
        new(BinaryPrimitives.ReadSingleBigEndian(ldat.AsSpan(offset)), BinaryPrimitives.ReadSingleBigEndian(ldat.AsSpan(offset + 4)));
}
