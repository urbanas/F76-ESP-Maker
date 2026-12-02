namespace ItemFinder;

/// <summary>Hit areas of creatures (Gleaming Depths: EN06's shield generator, user 2026-12-01). A creature part's
/// bhkRagdollSystem holds one rounded capsule per bone (hknpCapsuleShape: segment a..b + convexRadius, in the body's
/// own frame; the body has a position and turn in model space, Havok units = metres). A shot counts on the bone whose
/// capsule it touches first. The "Hit area" layer turns a weak spot's capsule into a pole rising from it, up and back,
/// so it can be shot from the front over the creature's head without hiding the rest of the body (in game 2026-12-01:
/// a big ball round the torso worked but took every torso crit; a column as wide as the chest still caught side shots,
/// the chest capsule being narrower than the torso). tools\en06-test has the in-game tests.</summary>
public static class Hitbox
{
    /// <summary>One capsule in model space (game units): the bone it belongs to, its segment and radius.</summary>
    public record Capsule(string Bone, int Body, Vec A, Vec B, float Radius);
    public readonly record struct Vec(float X, float Y, float Z)
    {
        public static Vec operator +(Vec a, Vec b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Vec operator -(Vec a, Vec b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Vec operator *(Vec a, float k) => new(a.X * k, a.Y * k, a.Z * k);
        public float Dot(Vec b) => X * b.X + Y * b.Y + Z * b.Z;
        public Vec Cross(Vec b) => new(Y * b.Z - Z * b.Y, Z * b.X - X * b.Z, X * b.Y - Y * b.X);
        public float Length => MathF.Sqrt(Dot(this));
    }

    /// <summary>The new hit area, in metres (Havok units) before the creature's own scale. Shape 0 pole: from the weak spot's
    /// middle, <see cref="Height"/> up and <see cref="Lean"/> back (towards the creature's back, -Y), <see cref="Radius"/>
    /// thick. 1 ball: a ball of <see cref="Radius"/> round the weak spot. 2 ball above: a ball of <see cref="Radius"/> where
    /// the pole's top would be (the weak spot itself no longer counts there).</summary>
    public sealed record Pole(string Bone, float Height, float Lean, float Radius, int Shape = 0);
    public const int ShapePole = 0, ShapeBall = 1, ShapeBallAbove = 2;

    /// <summary>Weak spots the layer is offered for (rules.json "hitboxes"; this copy when the rules in use have none).</summary>
    static readonly List<HitboxRule> BuiltIn = new()
    {
        new HitboxRule { Model = @"actors\createabot\guardianbot\torsoguardianbot.nif", Bone = "HeatShield", Name = "shield generator" },
    };
    static List<HitboxRule> Recipes => Rules.Current.Hitboxes.Count > 0 ? Rules.Current.Hitboxes : BuiltIn;

    /// <summary>Hit area layer hidden for release (user 2026-12-02: release 2.9 without it, untested in game): no layer
    /// offered, nothing built. Set to false to bring it back.</summary>
    public static bool Hidden = true;

    /// <summary>The weak spot of this model (path under meshes), or null.</summary>
    public static HitboxRule? RecipeFor(string model) => Hidden ? null
        : Recipes.FirstOrDefault(r => r.Model.Equals(model, StringComparison.OrdinalIgnoreCase));

    /// <summary>A bone some weak spot uses (the preview colours its capsule).</summary>
    public static bool IsWeakSpot(string bone) => Recipes.Any(r => r.Bone == bone);

    /// <summary>One of these models has a weak spot the layer can move.</summary>
    public static bool Offered(IEnumerable<string> models) => models.Any(m => RecipeFor(m) != null);

    /// <summary>Where one body's capsule data sits in the ragdoll blob (byte offsets) and its placement.</summary>
    internal record Raw(int Body, int Shape, int Verts, int Planes, Vec Pos, float[] Quat);

    /// <summary>The capsules of the model's ragdoll (empty when it has none or it isn't laid out as expected).</summary>
    public static List<Capsule> Read(byte[] nif)
    {
        try { return Read(NifFile.Parse(nif)); }
        catch (Exception) { return new(); }
    }

    internal static List<Capsule> Read(NifFile f)
    {
        var list = new List<Capsule>();
        try
        {
            var (_, blob, raws) = Bodies(f);
            if (blob == null) return list;
            var names = BoneNames(f);
            foreach (var r in raws)
                list.Add(Placed(names.GetValueOrDefault(r.Body, "body " + r.Body), r, blob));
        }
        catch (Exception) { list.Clear(); }
        return list;
    }

    static Capsule Placed(string bone, Raw r, byte[] blob)
    {
        const float U = Pickup.UnitsPerHavok;
        float rad = BitConverter.ToSingle(blob, r.Shape + 24);
        var a = Local(blob, r.Shape + 96); var b = Local(blob, r.Shape + 112);
        return new Capsule(bone, r.Body, (r.Pos + Turn(r.Quat, a)) * U, (r.Pos + Turn(r.Quat, b)) * U, rad * U);
    }

    /// <summary>Makes <paramref name="p"/>'s bone capsule the pole (in place, same size). Returns the new capsule in model
    /// space (game units), or null when the model has no such bone capsule / the layout isn't the expected one.</summary>
    internal static Capsule? Apply(NifFile f, Pole p)
    {
        var (rb, blob, raws) = Bodies(f);
        if (blob == null) return null;
        var names = BoneNames(f);
        var r = raws.FirstOrDefault(x => names.GetValueOrDefault(x.Body) == p.Bone);
        if (r == null || r.Verts < 0 || r.Planes < 0) return null;
        int sh = r.Shape;
        var a0 = Local(blob, sh + 96); var b0 = Local(blob, sh + 112);
        float r0 = BitConverter.ToSingle(blob, sh + 24), aw = BitConverter.ToSingle(blob, sh + 108);
        var u0 = b0 - a0;
        if (u0.Length < 1e-5f) u0 = new Vec(1, 0, 0); // a ball (no segment): any direction
        // the new segment in model space (Havok units): the pole from the capsule's middle, up and back; a ball has none
        // (start = end); then into the body's frame
        var mid = (a0 + b0) * 0.5f;
        var centre = r.Pos + Turn(r.Quat, mid);
        var top = centre + new Vec(0, -p.Lean, p.Height);
        var (start, end) = p.Shape switch { ShapeBall => (centre, centre), ShapeBallAbove => (top, top), _ => (centre, top) };
        var inv = new[] { -r.Quat[0], -r.Quat[1], -r.Quat[2], r.Quat[3] };
        var a1 = Turn(inv, start - r.Pos);
        var b1 = Turn(inv, end - r.Pos);
        var d = b1 - a1;
        if (d.Length < 1e-3f)
        {
            // a ball: a tiny segment along the old one (no turn), its radius does the rest
            var c = (a1 + b1) * 0.5f;
            var un = u0 * (1 / u0.Length);
            (a1, b1) = (c - un * 0.001f, c + un * 0.001f);
            d = b1 - a1;
        }
        // the core box keeps its corner / face order: turned from the old segment's direction to the pole's
        Func<Vec, Vec> R = Rotation(u0 * (1 / u0.Length), d * (1 / d.Length));
        var verts = new Vec[8];
        for (int k = 0; k < 8; k++)
        {
            var v = Local(blob, r.Verts + 16 * k);
            bool atB = (v - b0).Length < (v - a0).Length;
            verts[k] = (atB ? b1 : a1) + R(v - (atB ? b0 : a0));
            W3(blob, r.Verts + 16 * k, verts[k]);
        }
        for (int k = 0; k < 6; k++)
        {
            var n = R(Local(blob, r.Planes + 16 * k));
            W3(blob, r.Planes + 16 * k, n);
            BitConverter.TryWriteBytes(blob.AsSpan(r.Planes + 16 * k + 12), -verts.Max(v => n.Dot(v)));
        }
        BitConverter.TryWriteBytes(blob.AsSpan(sh + 24), p.Radius);
        W3(blob, sh + 96, a1);
        BitConverter.TryWriteBytes(blob.AsSpan(sh + 108), p.Radius + (aw - r0)); // w: the radius plus the old margin
        W3(blob, sh + 112, b1);
        var data = (byte[])f.Blocks[rb].Data.Clone();
        Array.Copy(blob, 0, data, 4, blob.Length);
        f.Blocks[rb] = (f.Blocks[rb].Type, data);
        return Placed(p.Bone, r, blob);
    }

    /// <summary>The turn taking unit vector <paramref name="from"/> to unit vector <paramref name="to"/> (Rodrigues).</summary>
    static Func<Vec, Vec> Rotation(Vec from, Vec to)
    {
        float c = from.Dot(to);
        if (c > 0.99999f) return x => x;
        if (c < -0.99999f)
        {
            // half a turn round any axis square to it
            var ax = MathF.Abs(from.X) < 0.9f ? new Vec(1, 0, 0) : new Vec(0, 1, 0);
            var k = from.Cross(ax); k *= 1 / k.Length;
            return x => k * (2 * k.Dot(x)) - x;
        }
        var v = from.Cross(to);
        return x => x * c + v.Cross(x) + v * (v.Dot(x) / (1 + c));
    }

    static Vec Local(byte[] b, int o) => new(BitConverter.ToSingle(b, o), BitConverter.ToSingle(b, o + 4), BitConverter.ToSingle(b, o + 8));
    static void W3(byte[] b, int o, Vec v)
    {
        BitConverter.TryWriteBytes(b.AsSpan(o), v.X); BitConverter.TryWriteBytes(b.AsSpan(o + 4), v.Y); BitConverter.TryWriteBytes(b.AsSpan(o + 8), v.Z);
    }

    /// <summary>A Havok quaternion (x, y, z, w) turning a body-frame vector into model space.</summary>
    internal static Vec Turn(float[] q, Vec v)
    {
        float x = q[0], y = q[1], z = q[2], w = q[3];
        // v + 2w(q x v) + 2 q x (q x v)
        float cx = y * v.Z - z * v.Y, cy = z * v.X - x * v.Z, cz = x * v.Y - y * v.X;
        float dx = y * cz - z * cy, dy = z * cx - x * cz, dz = x * cy - y * cx;
        return new(v.X + 2 * (w * cx + dx), v.Y + 2 * (w * cy + dy), v.Z + 2 * (w * cz + dz));
    }

    /// <summary>Body index -> bone name, from the bhkNPCollisionObject blocks (target node, flags, system, body id).</summary>
    static Dictionary<int, string> BoneNames(NifFile f)
    {
        var d = new Dictionary<int, string>();
        for (int i = 0; i < f.Blocks.Count; i++)
        {
            if (f.Blocks[i].Type != "bhkNPCollisionObject") continue;
            var b = f.Blocks[i].Data;
            if (b.Length < 14) continue;
            int node = BitConverter.ToInt32(b, 0), body = BitConverter.ToInt32(b, 10);
            if (node < 0 || node >= f.Blocks.Count) continue;
            int s = BitConverter.ToInt32(f.Blocks[node].Data, 0);
            if (s >= 0 && s < f.Strings.Count) d.TryAdd(body, f.Strings[s]);
        }
        return d;
    }

    /// <summary>The ragdoll block, its Havok data (a copy, offsets are into it) and each capsule body, or (-1, null, empty).</summary>
    internal static (int Block, byte[]? Blob, List<Raw> Bodies) Bodies(NifFile f)
    {
        int rb = f.Blocks.FindIndex(x => x.Type == "bhkRagdollSystem");
        if (rb < 0) return (-1, null, new());
        var data = f.Blocks[rb].Data;
        int n = BitConverter.ToInt32(data, 0);
        if (n <= 0 || n > data.Length - 4) return (-1, null, new());
        var blob = data.AsSpan(4, n).ToArray();
        var (D, items) = Pickup.Read(blob);
        var bodies = items.FindIndex(i => i.Type == "hknpPhysicsSystemData::bodyCinfoWithAttachment");
        if (bodies < 0) return (-1, null, new());
        var raws = new List<Raw>();
        for (int k = 0; k < items[bodies].Count; k++)
        {
            int o = D + items[bodies].Off + 176 * k;
            int shape = BitConverter.ToInt32(blob, o);
            if (shape <= 0 || shape >= items.Count || items[shape].Type != "hknpCapsuleShape") continue;
            int so = D + items[shape].Off;
            // the capsule's 8 corners (hkVector4f right after the 128-byte shape) and 6 planes (the next hkVector4 item)
            int verts = items.FindIndex(i => i.Type == "hkVector4f" && D + i.Off == so + 128 && i.Count == 8);
            int planes = verts < 0 ? -1 : items.FindIndex(verts, i => i.Type == "hkVector4");
            if (planes >= 0 && items[planes].Count != 6) planes = -1;
            raws.Add(new Raw(k, so, verts < 0 ? -1 : D + items[verts].Off, planes < 0 ? -1 : D + items[planes].Off,
                             Local(blob, o + 48),
                             new[] { BitConverter.ToSingle(blob, o + 64), BitConverter.ToSingle(blob, o + 68), BitConverter.ToSingle(blob, o + 72), BitConverter.ToSingle(blob, o + 76) }));
        }
        return (rb, blob, raws);
    }
}

/// <summary>A creature part with a weak spot the "Hit area" layer can move (rules.json "hitboxes").</summary>
public sealed class HitboxRule
{
    /// <summary>The part's model, under meshes.</summary>
    public string Model { get; set; } = "";
    /// <summary>The bone whose capsule is the weak spot (its bhkNPCollisionObject's node).</summary>
    public string Bone { get; set; } = "";
    /// <summary>What it is, for the log ("shield generator").</summary>
    public string Name { get; set; } = "";
}
