using System.Buffers.Binary;
using AepSharp.Rifx;

namespace AepSharp;

/// <summary>
/// A 3D layer's Orientation (<c>ADBE Orientation</c>), which After Effects keeps in a <c>LIST otst</c> rather than a
/// plain value list: the <c>tdbs</c> (its metadata, its expression and, when animated, its key records, which hold no
/// value) and a <c>LIST otky</c> of one <c>otda</c> per value, three big-endian <c>f64</c> degrees (X, Y, Z). A static
/// value is also in the <c>tdbs</c>'s <c>cdat</c>, as the same three doubles little-endian: so in all 9,323 static
/// Orientations of the corpus and a private set of 128 projects. Keyed, there is one <c>otda</c> per key, in key
/// order (5 of 5).
/// </summary>
/// <remarks>
/// The layout is EffectCraft's (<c>aep-format.md</c>, sections 3.4 and 3.12, github.com/storytold/effectcraft, MIT OR
/// Apache-2.0); the little-endian <c>cdat</c> is this library's reading of every sample.
/// </remarks>
internal static class Orientation
{
    internal const string MatchName = "ADBE Orientation";

    private const int Length = 24;

    /// <summary>Puts the values of <paramref name="otst"/>'s <c>otda</c>s over what its <c>tdbs</c> decoded.</summary>
    internal static void Apply(AepProperty property, RifxList otst)
    {
        property.OrientationList = otst;
        property.Dimensions = 3;
        var values = Values(otst);
        if (property.KeyframeCount == 0)
        {
            property.Value = values.Count == 1 ? Read(values[0]) : null;
            return;
        }
        property.Value = null;
        for (var i = 0; i < property.Keyframes.Count; i++)
            property.Keyframes[i].Value = values.Count == property.Keyframes.Count ? Read(values[i]) : null;
    }

    /// <summary>Writes a static value into the <c>otda</c> and the <c>cdat</c>; true when a stored byte changed.</summary>
    internal static bool Write(RifxList otst, double[] value)
    {
        if (Values(otst) is not [var otda] || otst.SublistFind("tdbs")?.FindByType("cdat") is not { } cdat
            || cdat.GetBytes().Length != Length)
            throw new InvalidOperationException($"'{MatchName}' stores no static value of the form this library writes");
        var big = new byte[Length];
        var little = new byte[Length];
        for (var i = 0; i < 3; i++)
        {
            BinaryPrimitives.WriteDoubleBigEndian(big.AsSpan(i * 8), value[i]);
            BinaryPrimitives.WriteDoubleLittleEndian(little.AsSpan(i * 8), value[i]);
        }
        var changed = !otda.GetBytes().AsSpan().SequenceEqual(big) || !cdat.GetBytes().AsSpan().SequenceEqual(little);
        otda.SetBytes(big);
        cdat.SetBytes(little);
        return changed;
    }

    // A side without an ease of its own (linear, or an auto-Bezier key's) takes this influence, as EffectCraft's
    // LINEAR_SIDE_INFLUENCE and an auto-Bezier key's sixth.
    private const double SideInfluence = 1.0 / 6.0;

    /// <summary>
    /// Keyed Orientation at <paramref name="time"/>, as After Effects evaluates it: the temporal ease gives the progress
    /// through a segment, and the rotation moves along the shortest arc between its keys (a slerp of their quaternions),
    /// rather than each angle separately; the angles are written in [0, 360).
    /// </summary>
    /// <remarks>
    /// A port of EffectCraft's <c>evaluate_orientation</c> and <c>orientation_slerp</c> (crates/keyframe,
    /// crates/geom). Its linear segments are checked against values After Effects read back (keys [0, 0, 0] to
    /// [10, 20, 30]: [6.2643, 9.3531, 15.2190] half-way); an eased segment follows EffectCraft's reading of the ease,
    /// with speeds in degrees per second along the arc, which was not measured.
    /// </remarks>
    internal static IReadOnlyList<double>? ValueAtTime(double time, IReadOnlyList<AepKeyframe> keys)
    {
        var first = keys[0];
        if (keys.Count == 1 || time <= first.Time)
            return first.Value;
        var last = keys[^1];
        if (time >= last.Time)
            return last.Value;
        var i = 0;
        while (keys[i + 1].Time <= time)
            i++;
        var (a, b) = (keys[i], keys[i + 1]);
        if (a.Value is not { Count: 3 } from || b.Value is not { Count: 3 } to)
            return null;
        if (a.OutInterpolation == KeyframeInterpolation.Hold)
            return from;
        var duration = Math.Max(b.Time - a.Time, 1e-12);
        var x = Math.Clamp((time - a.Time) / duration, 0, 1);
        if (x <= 0)
            return from;

        var arc = ArcDegrees(from, to);
        var linearOut = a.OutInterpolation == KeyframeInterpolation.Linear;
        var linearIn = b.InInterpolation != KeyframeInterpolation.Bezier;
        var progress = x;
        if (!(linearOut && linearIn) && arc > 1e-9)
        {
            var (outSpeed, outInfluence) = Side(keys, i, outgoing: true, linearOut, arc / duration);
            var (inSpeed, inInfluence) = Side(keys, i + 1, outgoing: false, linearIn, arc / duration);
            var i0 = Math.Clamp(outInfluence, 0, 1);
            var i1 = Math.Clamp(inInfluence, 0, 1);
            var eased = new KeyframeInterpolator.BezierEasing(i0, outSpeed * duration / arc * i0, 1 - i1, 1 - inSpeed * duration / arc * i1).Get(x);
            if (double.IsFinite(eased))
                progress = eased;
        }
        return Slerp(from, to, progress);
    }

    // A side's speed (degrees per second along the arc) and influence (0 to 1).
    private static (double Speed, double Influence) Side(IReadOnlyList<AepKeyframe> keys, int index, bool outgoing, bool linear, double averageSpeed)
    {
        if (linear)
            return (averageSpeed, SideInfluence);
        var key = keys[index];
        if (key.TemporalAutoBezier && index > 0 && index + 1 < keys.Count)
        {
            var span = Math.Max(keys[index + 1].Time - keys[index - 1].Time, 1e-12);
            return keys[index - 1].Value is { Count: 3 } previous && keys[index + 1].Value is { Count: 3 } next
                ? (ArcDegrees(previous, next) / span, SideInfluence)
                : (averageSpeed, SideInfluence);
        }
        var ease = outgoing ? key.OutEase : key.InEase;
        return ease.Count > 0 ? (ease[0].Speed, ease[0].Influence / 100) : (0, 0);
    }

    // Orientation as a quaternion (w, x, y, z): Rx · Ry · Rz.
    private static double[] Quaternion(IReadOnlyList<double> o)
    {
        var (sx, cx) = Math.SinCos(o[0] * Math.PI / 360);
        var (sy, cy) = Math.SinCos(o[1] * Math.PI / 360);
        var (sz, cz) = Math.SinCos(o[2] * Math.PI / 360);
        var (w, x, y, z) = (cx * cy, sx * cy, cx * sy, sx * sy);
        return [w * cz - z * sz, x * cz + y * sz, y * cz - x * sz, z * cz + w * sz];
    }

    private static double Dot(double[] p, double[] q) => p[0] * q[0] + p[1] * q[1] + p[2] * q[2] + p[3] * q[3];

    // The angle, 0 to 180 degrees, of the shortest rotation between two Orientations.
    private static double ArcDegrees(IReadOnlyList<double> a, IReadOnlyList<double> b)
    {
        var arc = 2 * Math.Acos(Math.Clamp(Math.Abs(Dot(Quaternion(a), Quaternion(b))), 0, 1)) * 180 / Math.PI;
        return double.IsFinite(arc) ? arc : 0;
    }

    private static double[] Slerp(IReadOnlyList<double> a, IReadOnlyList<double> b, double t)
    {
        if (!double.IsFinite(t) || Enumerable.Range(0, 3).Any(i => !double.IsFinite(a[i] + (b[i] - a[i]) * t)))
            return a.ToArray();
        var p = Quaternion(a);
        var q = Quaternion(b);
        var d = Dot(p, q);
        if (d < 0)
        {
            q = q.Select(c => -c).ToArray();
            d = -d;
        }
        d = Math.Clamp(d, -1, 1);
        double ka, kb;
        if (d > 1 - 1e-12)
            (ka, kb) = (1 - t, t);
        else
        {
            var omega = Math.Acos(d);
            var s = Math.Sin(omega);
            (ka, kb) = (Math.Sin((1 - t) * omega) / s, Math.Sin(t * omega) / s);
        }
        var r = Enumerable.Range(0, 4).Select(i => ka * p[i] + kb * q[i]).ToArray();
        var n = Math.Sqrt(r.Sum(c => c * c));
        if (!(n > 1e-12 && double.IsFinite(n)))
            return a.ToArray();
        var (w, x, y, z) = (r[0] / n, r[1] / n, r[2] / n, r[3] / n);

        // Back to angles from the rotation matrix (EffectCraft's Mat4::orientation_angles).
        var m00 = 1 - 2 * (y * y + z * z);
        var m01 = 2 * (x * y - z * w);
        var m02 = 2 * (x * z + y * w);
        var m11 = 1 - 2 * (x * x + z * z);
        var m12 = 2 * (y * z - x * w);
        var m21 = 2 * (y * z + x * w);
        var m22 = 1 - 2 * (x * x + y * y);
        var sinY = Math.Clamp(m02, -1, 1);
        var cosY = double.Hypot(m00, m01);
        var angleY = Math.Atan2(sinY, cosY);
        var (angleX, angleZ) = cosY > 1e-9 ? (Math.Atan2(-m12, m22), Math.Atan2(-m01, m00)) : (Math.Atan2(m21, m11), 0.0);
        return [Wrap(angleX), Wrap(angleY), Wrap(angleZ)];

        static double Wrap(double radians)
        {
            var degrees = radians * 180 / Math.PI;
            var wrapped = ((degrees % 360) + 360) % 360;
            return wrapped >= 360 - 1e-9 || Math.Abs(wrapped) < 1e-9 ? 0 : wrapped;
        }
    }

    private static List<RifxBlock> Values(RifxList otst) =>
        otst.SublistFind("otky")?.Blocks.Where(b => b.Type == "otda" && b.Data is byte[] { Length: Length }).ToList() ?? [];

    private static double[] Read(RifxBlock otda)
    {
        var bytes = otda.GetBytes();
        return [BinaryPrimitives.ReadDoubleBigEndian(bytes), BinaryPrimitives.ReadDoubleBigEndian(bytes.AsSpan(8)), BinaryPrimitives.ReadDoubleBigEndian(bytes.AsSpan(16))];
    }
}
