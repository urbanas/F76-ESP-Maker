namespace ItemFinder;

/// <summary>A creature's pose from one frame of a Havok animation (user 2026-12-01: EN06 in the preview stood in the
/// skeleton's default pose; in the fight it is risen with its arms up - the last frame of its ambush.hkx). Reads the
/// FO76 tag files (TAG0, Havok 2014): hkaSkeleton (bone names, parents, reference pose) and hkaSplineCompressedAnimation.
/// Only the first or last frame is needed: there a clamped spline is its first / last control point, so no spline
/// evaluation. Rotations: THREECOMP40 / THREECOMP48 / uncompressed (others: the reference pose is kept). Game units.</summary>
public static class HavokPose
{
    public readonly record struct Bone(float[] T, float[] Q); // translation, quaternion (x, y, z, w)

    // member offsets of the Havok 2014 classes as FO76 stores them (tools: scratch hkanim.py printed them)
    const int AnimTracks = 24, SplBlockOffsets = 88, SplData = 152;
    const int BindTrackToBone = 32;
    const int SkelParents = 24, SkelBones = 40, SkelRefPose = 56;

    /// <summary>Every bone's place in the creature (world, game units) by name, or null when the files can't be read.</summary>
    public static Dictionary<string, Bone>? Pose(byte[] skeletonHkx, byte[]? animHkx, bool lastFrame)
    {
        try
        {
            var (names, parents, reference) = Skeleton(skeletonHkx);
            var local = reference.ToArray();
            if (animHkx != null && Frame(animHkx, lastFrame) is { } frame)
                foreach (var (bone, b) in frame)
                    if (bone >= 0 && bone < local.Length) local[bone] = b;
            var world = new Bone[names.Count];
            var d = new Dictionary<string, Bone>();
            for (int i = 0; i < names.Count; i++)
            {
                var l = local[i];
                world[i] = parents[i] < 0 || parents[i] >= i ? l
                         : new Bone(Add(world[parents[i]].T, Rotate(world[parents[i]].Q, l.T)), Mul(world[parents[i]].Q, l.Q));
                d.TryAdd(names[i], world[i]);
            }
            return d;
        }
        catch (Exception) { return null; }
    }

    static (List<string> Names, List<int> Parents, List<Bone> Reference) Skeleton(byte[] b)
    {
        var (D, items) = Pickup.Read(b);
        int k = D + items.First(i => i.Type == "hkaSkeleton").Off;
        var (pa, pn) = Arr(b, D, items, k + SkelParents);
        var (ba, bn) = Arr(b, D, items, k + SkelBones);
        var (ra, rn) = Arr(b, D, items, k + SkelRefPose);
        var names = new List<string>();
        for (int i = 0; i < bn; i++)
        {
            var (sa, sn) = Arr(b, D, items, ba + 16 * i);
            int z = Array.IndexOf(b, (byte)0, sa, Math.Max(0, sn));
            names.Add(System.Text.Encoding.ASCII.GetString(b, sa, (z < 0 ? sa + sn : z) - sa));
        }
        var parents = Enumerable.Range(0, pn).Select(i => (int)BitConverter.ToInt16(b, pa + 2 * i)).ToList();
        var reference = Enumerable.Range(0, rn).Select(i => new Bone(F(b, ra + 48 * i, 3), F(b, ra + 48 * i + 16, 4))).ToList();
        return (names, parents, reference);
    }

    /// <summary>The first / last frame of each transform track, by bone index.</summary>
    static List<(int Bone, Bone Value)>? Frame(byte[] b, bool last)
    {
        var (D, items) = Pickup.Read(b);
        var anim = items.FirstOrDefault(i => i.Type == "hkaSplineCompressedAnimation");
        if (anim.Type == null) return null;
        int A = D + anim.Off;
        int tracks = BitConverter.ToInt32(b, A + AnimTracks);
        var (bo, bc) = Arr(b, D, items, A + SplBlockOffsets);
        var (da, dn) = Arr(b, D, items, A + SplData);
        int p = da + (int)BitConverter.ToUInt32(b, bo + 4 * (last ? bc - 1 : 0));
        int masks = p;
        p = Align(p + 4 * tracks, 4, da);
        var bindItem = items.FirstOrDefault(i => i.Type == "hkaAnimationBinding");
        List<int> bones = Enumerable.Range(0, tracks).ToList();
        if (bindItem.Type != null)
        {
            var (ta, tn) = Arr(b, D, items, D + bindItem.Off + BindTrackToBone);
            if (tn == tracks) bones = Enumerable.Range(0, tn).Select(i => (int)BitConverter.ToInt16(b, ta + 2 * i)).ToList();
        }
        var list = new List<(int, Bone)>();
        for (int t = 0; t < tracks; t++)
        {
            byte qt = b[masks + 4 * t], pf = b[masks + 4 * t + 1], rf = b[masks + 4 * t + 2], sf = b[masks + 4 * t + 3];
            var pos = Vector(b, ref p, da, qt & 3, pf, 0f, last);
            int rq = (qt >> 2) & 0xF;
            float[]? rot = new float[] { 0, 0, 0, 1 };
            if ((rf & 0xF0) != 0)
            {
                int n = BitConverter.ToUInt16(b, p); int deg = b[p + 2];
                p = Align(p + 3 + n + deg + 2, QAlign(rq), da);
                rot = Quat(b, p + (last ? QSize(rq) * n : 0), rq);
                p = Align(p + QSize(rq) * (n + 1), 4, da);
            }
            else if ((rf & 0x0F) != 0)
            {
                p = Align(p, QAlign(rq), da);
                rot = Quat(b, p, rq);
                p = Align(p + QSize(rq), 4, da);
            }
            Vector(b, ref p, da, (qt >> 6) & 3, sf, 1f, last); // scale: read past (robots keep 1)
            if (rot == null) continue; // a format not read: the reference pose stays for this bone
            list.Add((bones[t], new Bone(pos, rot)));
        }
        return list;
    }

    static float[] Vector(byte[] b, ref int p, int baseAt, int qt, byte f, float dflt, bool last)
    {
        var v = new[] { dflt, dflt, dflt };
        if ((f & 0xF0) != 0)
        {
            int n = BitConverter.ToUInt16(b, p); int deg = b[p + 2];
            p = Align(p + 3 + n + deg + 2, 4, baseAt);
            var range = new (float Min, float Max)?[3];
            for (int c = 0; c < 3; c++)
            {
                if ((f & (0x10 << c)) != 0) { range[c] = (BitConverter.ToSingle(b, p), BitConverter.ToSingle(b, p + 4)); p += 8; }
                else if ((f & (1 << c)) != 0) { v[c] = BitConverter.ToSingle(b, p); p += 4; }
            }
            for (int i = 0; i <= n; i++)
                for (int c = 0; c < 3; c++)
                {
                    if (range[c] is not { } r) continue;
                    float q = qt == 0 ? b[p] / 255f : BitConverter.ToUInt16(b, p) / 65535f;
                    p += qt == 0 ? 1 : 2;
                    if (i == (last ? n : 0)) v[c] = r.Min + (r.Max - r.Min) * q;
                }
            p = Align(p, 4, baseAt);
        }
        else
        {
            for (int c = 0; c < 3; c++)
                if ((f & (1 << c)) != 0) { v[c] = BitConverter.ToSingle(b, p); p += 4; }
            p = Align(p, 4, baseAt);
        }
        return v;
    }

    static int QAlign(int q) => q switch { 0 => 4, 1 => 1, 2 => 2, 3 => 1, 4 => 2, _ => 4 };
    static int QSize(int q) => q switch { 0 => 4, 1 => 5, 2 => 6, 3 => 3, 4 => 2, _ => 16 };

    static float[]? Quat(byte[] b, int p, int q)
    {
        float[] c; int shift; bool invert;
        switch (q)
        {
            case 1: // THREECOMP40: 3 x 12 bits, 2 bits which one is left out, 1 bit its sign
            {
                long v = b[p] | (long)b[p + 1] << 8 | (long)b[p + 2] << 16 | (long)b[p + 3] << 24 | (long)b[p + 4] << 32;
                const long m = (1 << 12) - 1; const float k = 0.000345436f;
                c = new[] { ((v & m) - (m >> 1)) * k, (((v >> 12) & m) - (m >> 1)) * k, (((v >> 24) & m) - (m >> 1)) * k };
                shift = (int)((v >> 36) & 3); invert = ((v >> 38) & 1) != 0;
                break;
            }
            case 2: // THREECOMP48: 3 x 15 bits, the spare bits say which one is left out and its sign
            {
                int x = BitConverter.ToUInt16(b, p), y = BitConverter.ToUInt16(b, p + 2), z = BitConverter.ToUInt16(b, p + 4);
                const float k = 0.000043161f;
                c = new[] { ((x & 0x7FFF) - 16383) * k, ((y & 0x7FFF) - 16383) * k, ((z & 0x7FFF) - 16383) * k };
                shift = ((y >> 14) & 2) | ((x >> 15) & 1); invert = ((z >> 15) & 1) != 0;
                break;
            }
            case 5: return F(b, p, 4);
            default: return null;
        }
        float w = MathF.Sqrt(Math.Max(0, 1 - c[0] * c[0] - c[1] * c[1] - c[2] * c[2]));
        if (invert) w = -w;
        var r = new float[4];
        for (int i = 0, j = 0; i < 4; i++) r[i] = i == shift ? w : c[j++];
        return r;
    }

    /// <summary>Aligned to <paramref name="n"/> bytes counted from the data array's start.</summary>
    static int Align(int p, int n, int baseAt) => baseAt + (p - baseAt + n - 1) / n * n;

    /// <summary>An hkArray / hkStringPtr field: its item's start and count (the field holds the item's index).</summary>
    static (int At, int Count) Arr(byte[] b, int D, List<(string Type, int Off, int Count)> items, int field)
    {
        int idx = BitConverter.ToInt32(b, field);
        return idx > 0 && idx < items.Count ? (D + items[idx].Off, items[idx].Count) : (0, 0);
    }

    static float[] F(byte[] b, int o, int n) => Enumerable.Range(0, n).Select(i => BitConverter.ToSingle(b, o + 4 * i)).ToArray();
    static float[] Add(float[] a, float[] c) => new[] { a[0] + c[0], a[1] + c[1], a[2] + c[2] };
    static float[] Rotate(float[] q, float[] v)
    {
        float x = q[0], y = q[1], z = q[2], w = q[3];
        float cx = y * v[2] - z * v[1], cy = z * v[0] - x * v[2], cz = x * v[1] - y * v[0];
        float dx = y * cz - z * cy, dy = z * cx - x * cz, dz = x * cy - y * cx;
        return new[] { v[0] + 2 * (w * cx + dx), v[1] + 2 * (w * cy + dy), v[2] + 2 * (w * cz + dz) };
    }
    static float[] Mul(float[] a, float[] c) => new[]
    {
        a[3] * c[0] + a[0] * c[3] + a[1] * c[2] - a[2] * c[1],
        a[3] * c[1] - a[0] * c[2] + a[1] * c[3] + a[2] * c[0],
        a[3] * c[2] + a[0] * c[1] - a[1] * c[0] + a[2] * c[3],
        a[3] * c[3] - a[0] * c[0] - a[1] * c[1] - a[2] * c[2],
    };
}
