using System.Numerics;
using System.Text;

namespace ItemFinder;

/// <summary>Block-level view of a Fallout 76 .nif (Gamebryo 20.2.0.7, Bethesda stream 155). Original
/// blocks are kept byte for byte; new blocks are appended and linked in as extra node children.</summary>
public sealed class NifFile
{
    public int BsVersion;
    public List<(string Type, byte[] Data)> Blocks = new();
    public List<string> Strings = new();

    static readonly HashSet<string> NodeTypes = new()
    {
        "NiNode", "BSFadeNode", "BSLeafAnimNode", "NiSwitchNode", "BSMultiBoundNode", "BSOrderedNode", "BSValueNode",
        "NiBillboardNode", "BSBlastNode", "BSDamageStage", "BSDebrisNode", "NiLODNode", "BSRangeNode", "BSTreeNode", "BSMasterParticleSystem",
    };
    public static readonly HashSet<string> ShapeTypes = new() { "BSTriShape", "BSSubIndexTriShape", "BSMeshLODTriShape" };

    public static NifFile Parse(byte[] d)
    {
        int p = Array.IndexOf(d, (byte)'\n') + 1;
        if (p <= 0 || !Encoding.ASCII.GetString(d, 0, p).StartsWith("Gamebryo File Format, Version 20.2.0.7"))
            throw new InvalidDataException("not a Fallout 76 model");
        p += 4 + 1 + 4;
        int blocks = BitConverter.ToInt32(d, p); p += 4;
        var f = new NifFile { BsVersion = BitConverter.ToInt32(d, p) }; p += 4;
        if (f.BsVersion != 155) throw new InvalidDataException($"model version {f.BsVersion} (expected 155)");
        p += 1 + d[p];          // author
        p += 4;                 // Fallout 76: extra value after the author
        p += 1 + d[p];          // process script
        p += 1 + d[p];          // export script
        int typeCount = BitConverter.ToUInt16(d, p); p += 2;
        var types = new string[typeCount];
        for (int i = 0; i < typeCount; i++)
        {
            int len = BitConverter.ToInt32(d, p);
            types[i] = Encoding.ASCII.GetString(d, p + 4, len);
            p += 4 + len;
        }
        var blockType = new int[blocks];
        for (int i = 0; i < blocks; i++) { blockType[i] = BitConverter.ToUInt16(d, p) & 0x7FFF; p += 2; }
        var blockSize = new int[blocks];
        for (int i = 0; i < blocks; i++) { blockSize[i] = BitConverter.ToInt32(d, p); p += 4; }
        int stringCount = BitConverter.ToInt32(d, p); p += 8;
        for (int i = 0; i < stringCount; i++)
        {
            int len = BitConverter.ToInt32(d, p);
            f.Strings.Add(Encoding.Latin1.GetString(d, p + 4, len));
            p += 4 + len;
        }
        int groups = BitConverter.ToInt32(d, p); p += 4;
        if (groups != 0) throw new InvalidDataException("model uses block groups");
        for (int i = 0; i < blocks; i++)
        {
            if (p + blockSize[i] > d.Length) throw new InvalidDataException("block sizes don't add up");
            f.Blocks.Add((types[blockType[i]], d[p..(p + blockSize[i])]));
            p += blockSize[i];
        }
        // footer: one root, block 0
        if (p + 8 != d.Length || BitConverter.ToInt32(d, p) != 1 || BitConverter.ToInt32(d, p + 4) != 0)
            throw new InvalidDataException("block sizes / footer not consistent");
        if (!NodeTypes.Contains(f.Blocks[0].Type)) throw new InvalidDataException($"root is {f.Blocks[0].Type}");
        return f;
    }

    public byte[] Write()
    {
        var types = new List<string>();
        foreach (var (t, _) in Blocks) if (!types.Contains(t)) types.Add(t);
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write(Encoding.ASCII.GetBytes("Gamebryo File Format, Version 20.2.0.7\n"));
        w.Write(0x14020007u); w.Write((byte)1); w.Write(12u); w.Write((uint)Blocks.Count); w.Write((uint)BsVersion);
        Short(w, "ItemFinder"); w.Write(0u); Short(w, "merged"); Short(w, "");
        w.Write((ushort)types.Count);
        foreach (var t in types) { w.Write(t.Length); w.Write(Encoding.ASCII.GetBytes(t)); }
        foreach (var (t, _) in Blocks) w.Write((ushort)types.IndexOf(t));
        foreach (var (_, b) in Blocks) w.Write(b.Length);
        w.Write(Strings.Count); w.Write(Strings.Count == 0 ? 0 : Strings.Max(s => s.Length));
        foreach (var s in Strings) { w.Write(s.Length); w.Write(Encoding.Latin1.GetBytes(s)); }
        w.Write(0);
        foreach (var (_, b) in Blocks) w.Write(b);
        w.Write(1); w.Write(0);
        return ms.ToArray();
    }

    static void Short(BinaryWriter w, string s)
    {
        var b = Encoding.ASCII.GetBytes(s + "\0");
        w.Write((byte)b.Length); w.Write(b);
    }

    public int AddString(string s)
    {
        int i = Strings.IndexOf(s);
        if (i >= 0) return i;
        Strings.Add(s);
        return Strings.Count - 1;
    }

    public int Add(string type, byte[] data) { Blocks.Add((type, data)); return Blocks.Count - 1; }

    public bool IsNode(int i) => i >= 0 && i < Blocks.Count && NodeTypes.Contains(Blocks[i].Type);
    public bool IsShape(int i) => i >= 0 && i < Blocks.Count && ShapeTypes.Contains(Blocks[i].Type);
    public string TypeOf(int i) => i >= 0 && i < Blocks.Count ? Blocks[i].Type : "";

    /// <summary>NiAVObject: name, extra data list, controller, flags, transform (52), collision.</summary>
    public static int AvObjectEnd(byte[] b) => 8 + 4 * BitConverter.ToInt32(b, 4) + 4 + 4 + 52 + 4;

    public List<int> Children(int node)
    {
        var b = Blocks[node].Data;
        int c = AvObjectEnd(b), n = BitConverter.ToInt32(b, c);
        return Enumerable.Range(0, n).Select(k => BitConverter.ToInt32(b, c + 4 + 4 * k)).ToList();
    }

    /// <summary>Takes a block out of a node's children: its slot becomes empty (-1), the block stays in the file unused.</summary>
    public void DropChild(int node, int kid)
    {
        var b = (byte[])Blocks[node].Data.Clone();
        int c = AvObjectEnd(b), n = BitConverter.ToInt32(b, c);
        for (int k = 0; k < n; k++)
            if (BitConverter.ToInt32(b, c + 4 + 4 * k) == kid) BitConverter.TryWriteBytes(b.AsSpan(c + 4 + 4 * k), -1);
        Blocks[node] = (Blocks[node].Type, b);
    }

    public void AddChildren(int node, IReadOnlyList<int> kids)
    {
        if (kids.Count == 0) return;
        var (t, b) = Blocks[node];
        int c = AvObjectEnd(b), n = BitConverter.ToInt32(b, c), end = c + 4 + 4 * n;
        var nb = new List<byte>(b[..c]);
        nb.AddRange(BitConverter.GetBytes(n + kids.Count));
        nb.AddRange(b[(c + 4)..end]);
        foreach (var k in kids) nb.AddRange(BitConverter.GetBytes(k));
        nb.AddRange(b[end..]);
        Blocks[node] = (t, nb.ToArray());
    }

    /// <summary>Shape refs (skin, shader, alpha) follow the bound sphere (16) and, in stream 155, a 24-byte box.</summary>
    public static int ShapeRefs(byte[] b) => AvObjectEnd(b) + 16 + 24;

    /// <summary>NiAVObject translation (x, y, z).</summary>
    public static (float X, float Y, float Z) Translation(byte[] b)
    {
        int t = 8 + 4 * BitConverter.ToInt32(b, 4) + 8;
        return (BitConverter.ToSingle(b, t), BitConverter.ToSingle(b, t + 4), BitConverter.ToSingle(b, t + 8));
    }

    /// <summary>Shape bounding box in its own space: centre and half extents (stream 155).</summary>
    public static (float CX, float CY, float CZ, float HX, float HY, float HZ) Box(byte[] b)
    {
        int o = AvObjectEnd(b) + 16;
        return (BitConverter.ToSingle(b, o), BitConverter.ToSingle(b, o + 4), BitConverter.ToSingle(b, o + 8),
                BitConverter.ToSingle(b, o + 12), BitConverter.ToSingle(b, o + 16), BitConverter.ToSingle(b, o + 20));
    }

    /// <summary>NiAlphaProperty (NiObjectNET + flags + threshold): offset of the flags.</summary>
    public static int AlphaFlags(byte[] b) => 8 + 4 * BitConverter.ToInt32(b, 4) + 4;

    /// <summary>First texture (the colour map) of a BSShaderTextureSet, or "".</summary>
    public static string FirstTexture(byte[] b)
    {
        if (b.Length < 8 || BitConverter.ToInt32(b, 0) < 1) return "";
        int len = BitConverter.ToInt32(b, 4);
        return len > 0 && 8 + len <= b.Length ? Encoding.Latin1.GetString(b, 8, len).TrimEnd('\0') : "";
    }
}

/// <summary>Glow material for one part; TestRef >= 0 = cut-out part (alpha test with that threshold).</summary>
/// <param name="AlphaMode">0 = its own additive blending block, 1 = none (the material blends), 2 = the part's own block.</param>
/// <param name="Outline">The material fades by view angle (falloff): the copy must not keep vertex colours - with them
/// the game drew no outline at all on the mole miner body (in-game test 2026-11-16), filled glow was fine.</param>
/// <param name="NoVertexColors">The copy drops its vertex colours anyway (a wind-sway plant keeps wind data in the vertex
/// alpha, which made its glow see-through).</param>
/// <param name="Lift">Depth-tested glow (visible through walls off): the copy's vertices move out along their normals,
/// or it sits at the item's own depth and flickers with it (salt / pepper, in-game test 2026-11-18).</param>
/// <param name="Scan">Scanlines: the copy's UVs are remade from its height (HeightUvs).</param>
/// <param name="ScanMoves">With Scan: its V offset runs (the lines move up).</param>
public sealed record GlowMat(string Material, int TestRef = -1, int AlphaMode = 0, bool Outline = false, bool NoVertexColors = false,
                             bool Lift = false, bool Scan = false, bool ScanMoves = false,
                             GlowMat? Also = null, Func<float, float, bool>? Opaque = null);
// Also: a second glow copy of the same part (a cut-out's outline: the rim mask + this one, the angle outline on the
// fully opaque triangles only - the carrot's root, user 2026-11-26). Opaque: keep only triangles opaque at their UVs.

/// <summary>What the patcher knows about a part that should glow.</summary>
/// <param name="Material">The part's material file path from the model ("" if none).</param>
/// <param name="Cutout">Its alpha property cuts it out (alpha test).</param>
/// <param name="InlineTexture">Colour texture written in the model (texture set), used when the material file is missing.</param>
/// <param name="Threshold">Alpha-test threshold of its alpha property.</param>
/// <param name="Skinned">An animated part (creature body, worn outfit).</param>
public sealed record GlowPart(string Material, bool Cutout, string InlineTexture, byte Threshold, bool Skinned = false);

/// <param name="GlowFor">Glow for a part; returns null for no glow on that part. A null function = no glow at all.</param>
/// <param name="Model">A 3D model icon (Models3D) with its textured material, instead of an icon.</param>
/// <param name="Stack">The layers' order above the item, lowest first (Style.Kinds: beam, arrow, icon, copy, text); null = that order.</param>
/// <param name="ArrowMaterial">A solid arrow pointing down at what is under it.</param>
/// <param name="Copy">A small copy of the item (Models3D.FromItem) with its material, CopySize = half its size.</param>
public sealed record PatchOptions(Func<GlowPart, GlowMat?>? GlowFor, string? BeamMaterial, float BeamLength, float BeamWidth, bool Harvestable,
                                  string? IconMaterial = null, float IconSize = 40, bool[,]? Icon3D = null, string? Icon3DMaterial = null,
                                  Mesh? Model = null, string? ModelMaterial = null,
                                  string? LabelMaterial = null, float LabelHalfWidth = 0, float LabelHalfHeight = 0,
                                  bool Invisible = false, Motion? Motion = null, Func<string, float>? ScaleOf = null,
                                  string[]? Stack = null, string? ArrowMaterial = null, float ArrowWidth = 3.5f,
                                  Mesh? Copy = null, string? CopyMaterial = null, float CopySize = 35,
                                  float IconScale = 0, float CopyScale = 0, float PickRange = 0, byte[]? PickDonor = null,
                                  bool PickMat = false, string? PickShowMaterial = null, bool PickCycle = false, bool PickRimOnly = false, float PickHeight = Pickup.MatTop,
                                  int PingRange = 0, string? PingMaterial = null,
                                  Hitbox.Pole? HitPole = null, string? HitShowMaterial = null, Func<string, string?>? MaterialFor = null,
                                  bool Reveal = false, Hitbox.Box? HitBox = null, string? HitBoxNode = null, bool EveryAngle = false);
// EveryAngle: X-ray copies get big bounds (GrowBounds), so the game never skips them as hidden (Settings.XrayAngles, XrayEnemies)
// Reveal (dev test 2026-12-09): glow + pick-up zone start hidden and the autoplay graph shows them after 1 s - the game
// runs behaviour graphs on activators / items, not on statics (raid deposit dummy canisters share the real ones' nif)
// HitPole: the model's weak spot (a bone's hit capsule) becomes this pole (Hitbox); HitShowMaterial: draw it in game
// HitBox: a static's collision body becomes this big box (raid helper, Hitbox.Grow); drawn with HitShowMaterial under the
// node HitBoxNode (its frame = the body's: the Gleaming Depths generator's Generator_low)
// MaterialFor: the model's own (lit) parts' material path -> the one to use instead (Bright's private copies), null = keep
// PingRange: > 0 = sonar ping, a ring at the item's foot growing to that many metres and fading (PingMaterial)
// PickMat: the zone is a flat mat at the item's foot instead of a ball; PickShowMaterial: draw the zone (testing) with it
// PickRange: > 0 = "pick up from afar", the radius in metres of the invisible pick-up sphere (Pickup); PickDonor = the
// donor's Havok data (Pickup.DonorBlob)
// IconScale / CopyScale: > 0 = the icon / copy is that part of the item's size (1 = as big as the item), IconSize /
// CopySize only when the item's size can't be measured

/// <summary>One section's animations (standalone looping controllers - no behaviour graph needed) and hide timer.</summary>
/// <param name="HideAfter">Shrinks away this many seconds after loading; 0 = never.</param>
/// <param name="BlinkOff">With HideAfter: hidden this long, then back (repeats); 0 = hides for good.</param>
public sealed record PartMotion(bool Pulse, bool Cycle, bool Spin, bool Bob, bool Flow, float HideAfter = 0, float BlinkOff = 0)
{
    public bool Any => Pulse || Cycle || Spin || Bob || Flow || HideAfter > 0;
}

/// <summary>Per section of the look: 0 the glow copies, 1 the beam, 2 the icon (flat, 3D or model), 3 the name, 4 the arrow,
/// 5 the item copy (Style.AllFx order).</summary>
public sealed record Motion(params PartMotion?[] Parts)
{
    public PartMotion? this[int part] => part < Parts.Length ? Parts[part] : null;
}

public sealed record PatchResult(byte[] Data, int GlowShapes, bool Beam, string Note);

/// <summary>Adds the highlight to a model: a see-through copy of every shape (glow) and/or a beam of light.</summary>
public static class NifPatch
{
    /// <summary>Flat effect cards (sparks, billboards, particles): never glowed - a glow would show the whole card.</summary>
    static readonly System.Text.RegularExpressions.Regex EffectCard = new("(billboard|particle|electric|spark|fx|flare|beam|cone)",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    /// <summary>Glass effect parts named after the item, not their material (the Arktos chem tank's "Container01"; the
    /// word in a material path would also catch the light cards of the stash boxes in atx_stashboxcontainers).</summary>
    static readonly System.Text.RegularExpressions.Regex GlassPart = new("^container", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    /// <summary>Effect parts that are glass (bottles, jars, crystals): part of the item, they glow with it.</summary>
    static readonly System.Text.RegularExpressions.Regex GlassLike = new("(glass|bottle|jar|beaker|flask|vial|crystal|jug|carafe|decanter)",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    /// <summary>Heat-haze shapes (a minigun's or railway rifle's BaseRefractionMesh): invisible in the game, so never
    /// glowed (a glow would show a blob around the barrel) and not drawn in the preview.</summary>
    public static bool IsRefraction(string part, string material) =>
        part.Contains("refraction", StringComparison.OrdinalIgnoreCase) || material.Contains("refraction", StringComparison.OrdinalIgnoreCase);
    /// <summary>Chain-link fence parts (the junk pile resource node has a fence in its model): their fine see-through
    /// mesh turns into a glowing chessboard at a distance (cut-out on the low mips), and the fence isn't the thing to
    /// find - never glowed / x-rayed (user report 2026-11-17).</summary>
    public static bool IsFenceMesh(string material) => material.Contains("chainlink", StringComparison.OrdinalIgnoreCase);
    /// <summary>The level designers' placement guides (EditorMarker: a whole resource collector on the wood piles, blocks
    /// on crop plants and dig mounds). Not in the game normally, but one showed on a patched wood pile.</summary>
    public static bool IsEditorOnly(string part) => part.StartsWith("EditorMarker", StringComparison.OrdinalIgnoreCase);

    /// <summary>Bounds of a glow copy seen through walls: 30 m, in game units. The game skips a part whose bounds are hidden
    /// behind a roof or wall, whatever its material says (Brain Fungus under a roof, 2026-12-26: the glow vanished with a
    /// small camera turn, a 30 m beam on the same model stayed).</summary>
    public const float XrayBounds = 2100;

    /// <summary>Grows a shape's bound sphere and box to at least this radius round their centres (in place); the mesh stays.</summary>
    static void GrowBounds(byte[] b, float radius)
    {
        int o = NifFile.AvObjectEnd(b);
        foreach (int at in new[] { o + 12, o + 28, o + 32, o + 36 }) // sphere radius, box half extents
            BitConverter.TryWriteBytes(b.AsSpan(at), Math.Max(radius, BitConverter.ToSingle(b, at)));
    }

    /// <summary>The same for an animated part (creatures): its own bounds are unset (sphere 0, box FLT_MAX), the game has only
    /// the bound sphere of each bone (68 bytes a bone: sphere centre + radius, rotation, translation, scale). In place, so
    /// only on the glow's own copy of the bone data.</summary>
    static void GrowBoneBounds(byte[] bd, float radius)
    {
        int count = BitConverter.ToInt32(bd, 0);
        if (count <= 0 || 4 + 68L * count > bd.Length) return;
        for (int at = 4 + 12; at < 4 + 68 * count; at += 68)
            BitConverter.TryWriteBytes(bd.AsSpan(at), Math.Max(radius, BitConverter.ToSingle(bd, at)));
    }

    /// <summary>Moves every vertex out along its normal (in place): a depth-tested glow copy lying exactly on the item
    /// z-fights with it. 0.6 % of the shape's size, at least 0.1 units (1.4 mm): enough at distance, invisible up close.
    /// Positions are 3 halfs or 3 floats at the vertex start, normals 3 unsigned bytes at nibble 4 (flag 0x8).</summary>
    static void LiftAlongNormals(byte[] b, int r)
    {
        int vdAt = r + 12;
        if (b.Length < vdAt + 18) return;
        ulong vd = BitConverter.ToUInt64(b, vdAt);
        int attrs = (int)((vd >> 44) & 0xFFF);
        int size = (int)(vd & 0xF) * 4, nOff = (int)((vd >> 16) & 0xF) * 4;
        if ((attrs & 0x1) == 0 || (attrs & 0x8) == 0 || size == 0 || nOff == 0) return;
        bool full = (attrs & 0x400) != 0;
        int verts = BitConverter.ToUInt16(b, vdAt + 12), data = vdAt + 18;
        if (data + verts * size > b.Length) return;
        float Get(int p, int k) => full ? BitConverter.ToSingle(b, p + 4 * k) : (float)BitConverter.UInt16BitsToHalf(BitConverter.ToUInt16(b, p + 2 * k));
        void Set(int p, int k, float v)
        {
            if (full) BitConverter.TryWriteBytes(b.AsSpan(p + 4 * k), v);
            else BitConverter.TryWriteBytes(b.AsSpan(p + 2 * k), BitConverter.HalfToUInt16Bits((Half)v));
        }
        float lo = float.MaxValue, hi = float.MinValue;
        for (int v = 0; v < verts; v++)
            for (int k = 0; k < 3; k++) { float x = Get(data + v * size, k); lo = Math.Min(lo, x); hi = Math.Max(hi, x); }
        float dist = Math.Max(0.1f, (hi - lo) * 0.006f);
        for (int v = 0; v < verts; v++)
        {
            int p = data + v * size;
            for (int k = 0; k < 3; k++)
                Set(p, k, Get(p, k) + (b[p + nOff + k] / 255f * 2 - 1) * dist);
        }
    }

    /// <summary>Scanlines: every vertex's UV from its position (in place) - V = -height / tile, U = (x + y) / tile - so the
    /// banded texture lies in level lines whatever the model's own UV layout. UVs are 2 halfs at nibble 2 (flag 0x2);
    /// positions 3 halfs or 3 floats (flag 0x400) at the vertex start. False when the layout has no UVs.</summary>
    static bool HeightUvs(byte[] b, int r, float tile)
    {
        int vdAt = r + 12;
        if (b.Length < vdAt + 18) return false;
        ulong vd = BitConverter.ToUInt64(b, vdAt);
        int attrs = (int)((vd >> 44) & 0xFFF);
        int size = (int)(vd & 0xF) * 4, uvOff = (int)((vd >> 8) & 0xF) * 4;
        if ((attrs & 0x1) == 0 || (attrs & 0x2) == 0 || size == 0 || uvOff == 0) return false;
        bool full = (attrs & 0x400) != 0;
        int verts = BitConverter.ToUInt16(b, vdAt + 12), data = vdAt + 18;
        if (data + verts * size > b.Length) return false;
        float Get(int p, int k) => full ? BitConverter.ToSingle(b, p + 4 * k) : (float)BitConverter.UInt16BitsToHalf(BitConverter.ToUInt16(b, p + 2 * k));
        // halfs lose precision far from 0: start at the shape's top / smallest x + y (one shift for the whole shape, whole
        // repeats, so the lines stay level with the other parts)
        float top = float.MinValue, side = float.MaxValue;
        for (int v = 0; v < verts; v++) { int p = data + v * size; top = Math.Max(top, Get(p, 2)); side = Math.Min(side, Get(p, 0) + Get(p, 1)); }
        top = MathF.Ceiling(top / tile) * tile; side = MathF.Floor(side / tile) * tile;
        for (int v = 0; v < verts; v++)
        {
            int p = data + v * size;
            float x = Get(p, 0), y = Get(p, 1), z = Get(p, 2);
            float vv = (top - z) / tile, uu = (x + y - side) / tile;
            BitConverter.TryWriteBytes(b.AsSpan(p + uvOff), BitConverter.HalfToUInt16Bits((Half)uu));
            BitConverter.TryWriteBytes(b.AsSpan(p + uvOff + 2), BitConverter.HalfToUInt16Bits((Half)vv));
        }
        return true;
    }

    /// <summary>A shape's data with only the triangles whose corners and middle are opaque in the cut-out (by their UVs);
    /// null when none are left or the layout isn't vertices + triangles + the rest.</summary>
    static byte[]? KeepOpaque(byte[] b, int r, Func<float, float, bool> opaque)
    {
        int vdAt = r + 12;
        if (b.Length < vdAt + 18) return null;
        ulong vd = BitConverter.ToUInt64(b, vdAt);
        int attrs = (int)((vd >> 44) & 0xFFF);
        int size = (int)(vd & 0xF) * 4, uvOff = (int)((vd >> 8) & 0xF) * 4;
        if ((attrs & 0x2) == 0 || size == 0 || uvOff == 0) return null;
        uint tris = BitConverter.ToUInt32(b, vdAt + 8);
        int verts = BitConverter.ToUInt16(b, vdAt + 12), data = vdAt + 18;
        uint dataSize = BitConverter.ToUInt32(b, vdAt + 14);
        if (dataSize != (ulong)verts * (ulong)size + tris * 6UL || data + dataSize > b.Length) return null;
        var uv = new (float U, float V)[verts];
        for (int v = 0; v < verts; v++)
        {
            int p = data + v * size + uvOff;
            uv[v] = ((float)BitConverter.UInt16BitsToHalf(BitConverter.ToUInt16(b, p)), (float)BitConverter.UInt16BitsToHalf(BitConverter.ToUInt16(b, p + 2)));
        }
        int triAt = data + verts * size;
        var kept = new List<byte>();
        for (int t = 0; t < tris; t++)
        {
            int i0 = BitConverter.ToUInt16(b, triAt + t * 6), i1 = BitConverter.ToUInt16(b, triAt + t * 6 + 2), i2 = BitConverter.ToUInt16(b, triAt + t * 6 + 4);
            if (i0 >= verts || i1 >= verts || i2 >= verts) return null;
            var (a, c, d) = (uv[i0], uv[i1], uv[i2]);
            if (opaque(a.U, a.V) && opaque(c.U, c.V) && opaque(d.U, d.V) && opaque((a.U + c.U + d.U) / 3, (a.V + c.V + d.V) / 3))
                kept.AddRange(b.AsSpan(triAt + t * 6, 6).ToArray());
        }
        if (kept.Count == 0) return null;
        int end = triAt + (int)tris * 6;
        var o = new byte[b.Length - (int)tris * 6 + kept.Count];
        Array.Copy(b, o, triAt);
        kept.CopyTo(o, triAt);
        Array.Copy(b, end, o, triAt + kept.Count, b.Length - end);
        BitConverter.TryWriteBytes(o.AsSpan(vdAt + 8), (uint)(kept.Count / 6));
        BitConverter.TryWriteBytes(o.AsSpan(vdAt + 14), (uint)(verts * size + kept.Count));
        return o;
    }

    /// <summary>A shape's data without its vertex colours (4 bytes per vertex): vertex description at refs + 12
    /// (size / offsets in 4-byte nibbles, flags from bit 44, colours = 0x20), then triangles, vertices, data size.
    /// Unchanged when there are none or the layout isn't the expected one (vertices + triangles, then the rest).</summary>
    static byte[] WithoutVertexColors(byte[] b, int r)
    {
        int vdAt = r + 12;
        if (b.Length < vdAt + 18) return b;
        ulong vd = BitConverter.ToUInt64(b, vdAt);
        if (((vd >> 44) & 0x20) == 0) return b;
        int size = (int)(vd & 0xF) * 4, colorOff = (int)((vd >> 24) & 0xF) * 4;
        uint tris = BitConverter.ToUInt32(b, vdAt + 8);
        int verts = BitConverter.ToUInt16(b, vdAt + 12);
        uint dataSize = BitConverter.ToUInt32(b, vdAt + 14);
        int data = vdAt + 18;
        if (size < 8 || colorOff == 0 || dataSize != (ulong)verts * (ulong)size + tris * 6UL || data + dataSize > b.Length) return b;
        // offsets after the colours move 4 bytes down; the colour offset goes, the size shrinks
        ulong nd = vd & ~(0x20UL << 44);
        for (int n = 2; n < 11; n++) // nibble 1 is the dynamic vertex size, not an offset
        {
            int sh = 4 * n;
            ulong o = (vd >> sh) & 0xF;
            if (n == 6) o = 0;
            else if (o * 4 > (ulong)colorOff) o--;
            nd = (nd & ~(0xFUL << sh)) | (o << sh);
        }
        nd = (nd & ~0xFUL) | (ulong)(size / 4 - 1);
        int newSize = size - 4;
        var o2 = new byte[b.Length - 4 * verts];
        Array.Copy(b, o2, data);
        BitConverter.TryWriteBytes(o2.AsSpan(vdAt), nd);
        BitConverter.TryWriteBytes(o2.AsSpan(vdAt + 14), (uint)(verts * newSize + tris * 6));
        for (int v = 0; v < verts; v++)
        {
            int src = data + v * size, dst = data + v * newSize;
            Array.Copy(b, src, o2, dst, colorOff);
            Array.Copy(b, src + colorOff + 4, o2, dst + colorOff, size - colorOff - 4);
        }
        int rest = data + verts * size;
        Array.Copy(b, rest, o2, data + verts * newSize, b.Length - rest);
        return o2;
    }

    const ulong BeamVertexDesc = 0x0003B00005430206;

    public static PatchResult Apply(byte[] src, PatchOptions o)
    {
        var f = NifFile.Parse(src);
        int originalBlocks = f.Blocks.Count;

        // Walk the tree from the root. For a harvestable plant the first switch node holds the
        // states (child 0 = unharvested, 1 = harvested): glow and beam go into child 0 only.
        var parent = new Dictionary<int, int>();
        var skip = new HashSet<int>();
        int beamParent = 0, switchNode = -1;
        // placement guides out of the tree, in every harvest state: they showed in game on a patched wood pile
        for (int n = 0; n < f.Blocks.Count; n++)
            if (f.IsNode(n))
                foreach (var k in f.Children(n).Where(k => f.IsShape(k) && IsEditorOnly(f.Strings.ElementAtOrDefault(BitConverter.ToInt32(f.Blocks[k].Data, 0)) ?? "")))
                    f.DropChild(n, k);
        var stack = new Stack<int>();
        stack.Push(0);
        var seen = new HashSet<int>();
        var shapes = new List<int>();
        // position of each node's origin in root space (translations only - rotated sub-nodes are rare in items)
        var origin = new Dictionary<int, (float X, float Y, float Z)> { [0] = (0, 0, 0) };
        while (stack.Count > 0)
        {
            int n = stack.Pop();
            if (!seen.Add(n)) continue;
            if (f.IsShape(n)) { shapes.Add(n); continue; }
            if (!f.IsNode(n)) continue;
            var kids = f.Children(n);
            var here = origin.GetValueOrDefault(n);
            foreach (var k in kids)
                if (f.IsNode(k) && !origin.ContainsKey(k))
                {
                    var t = NifFile.Translation(f.Blocks[k].Data);
                    origin[k] = (here.X + t.X, here.Y + t.Y, here.Z + t.Z);
                }
            if (o.Harvestable && switchNode < 0 && f.TypeOf(n) == "NiSwitchNode" && kids.Count >= 2)
            {
                switchNode = n;
                if (f.IsNode(kids[0])) beamParent = kids[0];
                for (int k = 1; k < kids.Count; k++) MarkSubtree(f, kids[k], skip);
            }
            foreach (var k in kids)
                if (k >= 0 && k < f.Blocks.Count && !skip.Contains(k)) { parent[k] = n; stack.Push(k); }
        }

        int pickZone = -1;
        string? pickNote = o.PickRange > 0 && o.PickDonor != null
            ? AddPickup(f, shapes, parent, origin, o.PickRange, o.PickDonor, o.PickMat, o.PickShowMaterial, o.PickCycle, o.PickRimOnly, o.PickHeight, out pickZone) : null;

        var glowAdded = new Dictionary<int, List<int>>();
        int glowCount = 0, skippedCutouts = 0;
        // the sections (0 glow, 1 beam, 2 icon, 3 name, 4 arrow, 5 item copy): their added shaders (pulse, rainbow) and top blocks (timer)
        const int GlowPart = 0, BeamPart = 1, IconPart = 2, LabelPart = 3, ArrowPart = 4, CopyPart = 5, Parts = 6;
        var partShaders = Enumerable.Range(0, Parts).Select(_ => new List<(int Shader, string Mat)>()).ToArray();
        var partOf = new Dictionary<int, int>();
        PartMotion? Mo(int part) => o.Motion?[part];
        int beamShader = -1;
        var scanShaders = new List<int>(); // scanline glow copies: their V offset runs
        // markers that can turn / bob: (shape, its centre, its height, its section)
        var movers = new List<(int Shape, (float X, float Y, float Z) At, float Height, int Part)>();
        // Glow copies get their own additive blending (light added on top, the item stays visible underneath).
        // Keeping the part's own alpha property drew leaf glows opaque (blending off) and hid the plant.
        var glowAlpha = new Dictionary<int, int>();
        int GlowAlpha(int testRef)
        {
            if (!glowAlpha.TryGetValue(testRef, out int i))
                glowAlpha[testRef] = i = f.Add("NiAlphaProperty", testRef < 0 ? AlphaAdditive() : AlphaAdditive(true, (byte)testRef));
            return i;
        }
        if (o.GlowFor != null)
        {
            // effect parts (already glowing: lights, sparks) are left alone - unless the model is nothing but effects
            // (glassware, flux crystals, kaleidopore pods): then its solid effect parts glow too
            int ShaderOf(int s) { var sb = f.Blocks[s].Data; return BitConverter.ToInt32(sb, NifFile.ShapeRefs(sb) + 4); }
            bool effectsOnly = shapes.Where(s => s < originalBlocks).All(s => f.TypeOf(ShaderOf(s)) != "BSLightingShaderProperty");
            foreach (int s in shapes.Where(s => s < originalBlocks).OrderBy(s => s))
            {
                var b = f.Blocks[s].Data;
                int r = NifFile.ShapeRefs(b);
                int skin = BitConverter.ToInt32(b, r), shader = BitConverter.ToInt32(b, r + 4);
                if (f.TypeOf(shader) == "") continue; // a part with no shader at all draws nothing
                bool effectPart = f.TypeOf(shader) == "BSEffectShaderProperty";
                string partName = f.Strings.ElementAtOrDefault(BitConverter.ToInt32(b, 0)) ?? "";
                string effectMat = effectPart ? f.Strings.ElementAtOrDefault(BitConverter.ToInt32(f.Blocks[shader].Data, 0)) ?? "" : "";
                string shaderMat = f.Strings.ElementAtOrDefault(BitConverter.ToInt32(f.Blocks[shader].Data, 0)) ?? "";
                if (IsRefraction(partName, shaderMat) || IsFenceMesh(shaderMat)) continue;
                // effect parts glow when they are the item itself: all of it is effects, or the part is glass (a Nuka-Cola
                // bottle: labels + glass)
                if (!(f.TypeOf(shader) == "BSLightingShaderProperty" ||
                      effectPart && skin < 0 && !EffectCard.IsMatch(partName) && (effectsOnly || GlassLike.IsMatch(partName + " " + effectMat) || GlassPart.IsMatch(partName))))
                    continue;
                int alphaProp = BitConverter.ToInt32(b, r + 8);
                bool cutout = false;
                byte threshold = 128;
                if (f.TypeOf(alphaProp) == "NiAlphaProperty")
                {
                    var ab = f.Blocks[alphaProp].Data;
                    int af = NifFile.AlphaFlags(ab);
                    cutout = !effectPart && (BitConverter.ToUInt16(ab, af) & 0x200) != 0; // an effect's own alpha isn't a cut-out
                    threshold = ab[af + 2];
                }
                // the texture set written after the shader is what the game uses when the material file is missing
                string inline = f.TypeOf(shader + 1) == "BSShaderTextureSet" ? NifFile.FirstTexture(f.Blocks[shader + 1].Data) : "";
                var firstMat = o.GlowFor(new GlowPart(f.Strings.ElementAtOrDefault(BitConverter.ToInt32(f.Blocks[shader].Data, 0)) ?? "", cutout, inline, threshold, skin >= 0));
                if (firstMat == null) { skippedCutouts++; continue; }
                foreach (var glowMat in firstMat.Also != null && f.TypeOf(s) == "BSTriShape" ? new[] { firstMat, firstMat.Also } : new[] { firstMat })
                {
                var copy = (byte[])b.Clone();
                if (glowMat.Opaque != null)
                {
                    if (KeepOpaque(copy, r, glowMat.Opaque) is not { } solidOnly) continue; // no fully opaque triangles: rims only
                    copy = solidOnly;
                }
                int mat = f.AddString(glowMat.Material);
                Put(copy, 0, f.AddString(f.Strings.ElementAtOrDefault(BitConverter.ToInt32(b, 0)) + "_IFGlow"));
                int av = NifFile.AvObjectEnd(copy);
                Put(copy, av - 4, -1);                               // no collision
                Put(copy, 8 + 4 * BitConverter.ToInt32(copy, 4), -1); // no controller
                int attachTo = parent.GetValueOrDefault(s, 0);
                if (skin >= 0)
                {
                    if (f.TypeOf(skin) != "BSSkin::Instance") continue;
                    var sk = (byte[])f.Blocks[skin].Data.Clone();
                    int bone = BitConverter.ToInt32(sk, 4);
                    if (f.TypeOf(bone) != "BSSkin::BoneData") continue;
                    var boneData = (byte[])f.Blocks[bone].Data.Clone();
                    if (o.EveryAngle && !firstMat.Lift) GrowBoneBounds(boneData, XrayBounds);
                    int newBone = f.Add("BSSkin::BoneData", boneData);
                    Put(sk, 4, newBone);
                    Put(copy, r, f.Add("BSSkin::Instance", sk));
                    attachTo = 0; // skinned shapes follow their bones wherever they hang (as tested on bodies)
                }
                int glowShader = f.Add("BSEffectShaderProperty", EffectShader(mat));
                partShaders[GlowPart].Add((glowShader, glowMat.Material));
                Put(copy, r + 4, glowShader);
                Put(copy, r + 8, glowMat.AlphaMode switch { 1 => -1, 2 => alphaProp, _ => GlowAlpha(glowMat.TestRef) });
                if (glowMat.Outline || glowMat.NoVertexColors || glowMat.Scan) copy = WithoutVertexColors(copy, r);
                if (glowMat.Scan && HeightUvs(copy, r, Materials.ScanTile) && glowMat.ScanMoves) scanShaders.Add(glowShader);
                if (glowMat.Lift && skin < 0) LiftAlongNormals(copy, r);
                if (o.EveryAngle && !firstMat.Lift && skin < 0) GrowBounds(copy, XrayBounds);
                int shape = f.Add(f.TypeOf(s), copy);
                if (!glowAdded.TryGetValue(attachTo, out var list)) glowAdded[attachTo] = list = new();
                list.Add(shape);
                partOf[shape] = GlowPart;
                glowCount++;
                }
            }
        }

        bool skinned = shapes.Any(s => BitConverter.ToInt32(f.Blocks[s].Data, NifFile.ShapeRefs(f.Blocks[s].Data)) >= 0);
        // the layers above the item (look stack): each starts where the one below ends. A beam / arrow first starts at the
        // item's top (the arrow has its own gap), anything else a little above it (creatures: clear of separate heads);
        // small fixed gaps between layers, none on top of a beam or arrow
        float itemSize = 0;
        var (bx, by, bz) = o.BeamMaterial != null || o.ArrowMaterial != null || o.IconMaterial != null || o.Icon3DMaterial != null || o.ModelMaterial != null
                           || o.LabelMaterial != null || o.CopyMaterial != null ? BeamBase(f, shapes, parent, origin, beamParent, out itemSize) : (0f, 0f, 0f);
        // icon / model / item copy sized by the item (user, 2026-11-15: 100 % on a bobblehead isn't 100 % on a brahmin):
        // half the item's biggest side x the scale, 10 cm .. 5 m; the fixed size when the item's size is unknown.
        // Small items count as at least 75 cm (52.5 units; user 2026-11-15: bobblehead copies were too small)
        float Scaled(float scale, float fixedHalf) => scale > 0 && itemSize > 1 ? Math.Clamp(Math.Max(itemSize, 52.5f) / 2 * scale, 3.5f, 1000f) /* <= 20 m wide (2000 % cap) */ : fixedHalf;
        o = o with { IconSize = Scaled(o.IconScale, o.IconSize), CopySize = Scaled(o.CopyScale, o.CopySize) };
        bool iconHere = (o.IconMaterial != null && !skinned) || (o.Icon3D != null && o.Icon3DMaterial != null) || (o.Model != null && o.ModelMaterial != null);
        bool Drawn(string k) => k switch
        {
            "beam" => o.BeamMaterial != null, "arrow" => o.ArrowMaterial != null, "icon" => iconHere,
            "copy" => o.Copy != null && o.CopyMaterial != null, "text" => o.LabelMaterial != null, _ => false,
        };
        float LayerHeight(string k) => k switch
        {
            "beam" => o.BeamLength, "arrow" => ArrowSize(o.ArrowWidth) is var a ? a.Gap + a.Height : 0,
            "icon" => 2 * o.IconSize, "copy" => 2 * o.CopySize, _ => 2 * o.LabelHalfHeight,
        };
        var bottomOf = new Dictionary<string, float>();
        {
            float z = bz;
            string? below = null;
            foreach (var k in (o.Stack ?? new[] { "beam", "arrow", "icon", "copy", "text" }).Where(Drawn))
            {
                if (below == null) z += k is "beam" or "arrow" ? 0 : skinned ? 70 : 20;
                else if (below is not ("beam" or "arrow") && k != "arrow") z += 4;
                bottomOf[k] = z;
                z += LayerHeight(k);
                below = k;
            }
        }
        bool beam = false;
        if (o.BeamMaterial != null)
        {
            int mat = f.AddString(o.BeamMaterial);
            int shader = f.Add("BSEffectShaderProperty", EffectShader(mat));
            int alpha = f.Add("NiAlphaProperty", AlphaAdditive());
            int shape = f.Add("BSTriShape", TubeShape(f.AddString("ItemFinderBeam"), shader, alpha, o.BeamLength, o.BeamWidth, (bx, by, bottomOf["beam"])));
            if (!glowAdded.TryGetValue(beamParent, out var list)) glowAdded[beamParent] = list = new();
            list.Add(shape);
            partOf[shape] = BeamPart;
            partShaders[BeamPart].Add((shader, o.BeamMaterial));
            beamShader = shader;
            beam = true;
        }
        if (o.ArrowMaterial != null)
        {
            int mat = f.AddString(o.ArrowMaterial);
            int shader = f.Add("BSEffectShaderProperty", EffectShader(mat));
            int alpha = f.Add("NiAlphaProperty", AlphaAdditive());
            float az = bottomOf["arrow"];
            int shape = f.Add("BSTriShape", ArrowShape(f.AddString("ESPMakerArrow"), shader, alpha, o.ArrowWidth, (bx, by, az)));
            if (!glowAdded.TryGetValue(beamParent, out var list)) glowAdded[beamParent] = list = new();
            list.Add(shape);
            partOf[shape] = ArrowPart;
            partShaders[ArrowPart].Add((shader, o.ArrowMaterial));
            movers.Add((shape, (bx, by, az), LayerHeight("arrow"), ArrowPart));
            beam = true;
        }
        var notes = new List<string>();
        // icon: a square in a camera-facing node at the top of the beam (or just above the item). Works on
        // ordinary models (tested on the cookie jar with BSX Animated|NeedsTransformUpdates); animated (skinned)
        // models drop the node, so creatures get none.
        bool icon = false;
        // a camera-facing node sets its own world transform and ignores a shrinking parent (in game, 2026-11-06: the name
        // card stayed after the timer) - with a timer, its card goes into a node of its own that the timer shrinks too
        var inner = new List<(int Node, string Name, int Part)>();
        int Inner(int kid, string name, int part)
        {
            if (Mo(part) is not { HideAfter: > 0 }) return kid;
            int n = f.Add("NiNode", PlainNode(f.AddString(name), new float[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0 }, new[] { kid }));
            inner.Add((n, name, part));
            return n;
        }
        // bob of a camera-facing card: a node under the card's own node moves it along the card's up (its Y), so it
        // stays up on screen; separate from the timer's node (each node takes one transform animation)
        int bobs = 0;
        int Bobbing(int kid, int part, float h)
        {
            if (Mo(part) is not { Bob: true }) return kid;
            int n = f.Add("NiNode", PlainNode(f.AddString("ESPMakerBob" + bobs++), new float[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0 }, new[] { kid }));
            AddMoveController(f, n, false, Math.Max(4f, h * 0.2f), alongY: true);
            return n;
        }
        if (o.IconMaterial != null && !skinned)
        {
            float S = o.IconSize;
            float z = bottomOf["icon"] + S;
            int mat = f.AddString(o.IconMaterial);
            int shader = f.Add("BSEffectShaderProperty", EffectShader(mat));
            int alpha = f.Add("NiAlphaProperty", AlphaAdditive());
            int quad = f.Add("BSTriShape", IconShape(f.AddString("ItemFinderIcon:0"), shader, alpha, S));
            int bill = f.Add("NiBillboardNode", BillboardNode(f.AddString("ItemFinderIcon"), (bx, by, z), Bobbing(Inner(quad, "ESPMakerTimedIcon", IconPart), IconPart, 2 * S)));
            if (!glowAdded.TryGetValue(beamParent, out var list)) glowAdded[beamParent] = list = new();
            list.Add(bill);
            partOf[bill] = IconPart;
            partShaders[IconPart].Add((shader, o.IconMaterial));
            OrBsx(f, 0x101); // Animated | NeedsTransformUpdates: billboards turn on statics
            icon = true;
        }
        // name label: a camera-facing card with the item's name, above the icon (or where the icon would go). Like the
        // flat icon, camera-facing only on models the game doesn't animate; animated (skinned) models drop that node, so
        // there the card stands upright in a plain node, facing the creature's front (+y) - user, 2026-11-15
        bool label = false;
        if (o.LabelMaterial != null)
        {
            float z = bottomOf["text"] + o.LabelHalfHeight;
            int mat = f.AddString(o.LabelMaterial);
            int shader = f.Add("BSEffectShaderProperty", EffectShader(mat));
            int alpha = f.Add("NiAlphaProperty", AlphaAdditive());
            // animated: the card itself stands upright under the root, no node (an upright node showed nothing in game,
            // 2026-11-15); it faces +y, where creatures and people face (items face -y)
            // items with only some parts animated (Brain in a Jar: the brain) try the camera-facing card (user 2026-12-02:
            // the upright one didn't face them; untested in game - the "dropped" lesson came from creatures)
            bool still = shapes.Any(s => BitConverter.ToInt32(f.Blocks[s].Data, NifFile.ShapeRefs(f.Blocks[s].Data)) < 0);
            int bill = skinned && !still ? f.Add("BSTriShape", UprightShape(f.AddString("ESPMakerLabel"), shader, alpha, o.LabelHalfWidth, o.LabelHalfHeight, (bx, by, z)))
                               : f.Add("NiBillboardNode", BillboardNode(f.AddString("ESPMakerLabel"), (bx, by, z),
                                       Bobbing(Inner(f.Add("BSTriShape", IconShape(f.AddString("ESPMakerLabel:0"), shader, alpha, o.LabelHalfWidth, o.LabelHalfHeight)),
                                                     "ESPMakerTimedLabel", LabelPart), LabelPart, 2 * o.LabelHalfHeight)));
            if (!glowAdded.TryGetValue(beamParent, out var list)) glowAdded[beamParent] = list = new();
            list.Add(bill);
            partOf[bill] = LabelPart;
            partShaders[LabelPart].Add((shader, o.LabelMaterial));
            if (!skinned || still) OrBsx(f, 0x101);
            label = true;
        }
        // 3D icon: a solid shape needs no camera-facing node, so it also works on animated (skinned) models like the
        // Spooky pumpkin did; it turns with the creature or item
        bool icon3d = false;
        if (o.Icon3D != null && o.Icon3DMaterial != null && (o.IconMaterial == null || skinned)) // the flat icon wins where it works
        {
            float S = o.IconSize;
            float z = bottomOf["icon"] + S;
            int mat = f.AddString(o.Icon3DMaterial);
            int shader = f.Add("BSEffectShaderProperty", EffectShader(mat));
            int alpha = f.Add("NiAlphaProperty", AlphaAdditive());
            int shape = f.Add("BSTriShape", Icon3DShape(f.AddString("ItemFinderIcon3D"), shader, alpha, o.Icon3D, S, (bx, by, z)));
            if (!glowAdded.TryGetValue(beamParent, out var list)) glowAdded[beamParent] = list = new();
            list.Add(shape);
            partOf[shape] = IconPart;
            partShaders[IconPart].Add((shader, o.Icon3DMaterial));
            movers.Add((shape, (bx, by, z), S, IconPart));
            icon3d = true;
        }
        // 3D model icon (pumpkin, skull...): real geometry with its own texture, placed like the 3D icon
        bool model = false;
        if (o.Model != null && o.ModelMaterial != null)
        {
            float S = o.IconSize;
            float z = bottomOf["icon"];
            int mat = f.AddString(o.ModelMaterial);
            int shader = f.Add("BSEffectShaderProperty", EffectShader(mat));
            int alpha = f.Add("NiAlphaProperty", AlphaAdditive());
            int shape = f.Add("BSTriShape", ModelShape(f.AddString("ItemFinderModel"), shader, alpha, o.Model, S, (bx, by, z)));
            if (!glowAdded.TryGetValue(beamParent, out var list)) glowAdded[beamParent] = list = new();
            list.Add(shape);
            partOf[shape] = IconPart;
            partShaders[IconPart].Add((shader, o.ModelMaterial));
            movers.Add((shape, (bx, by, z), 2 * S, IconPart));
            model = true;
        }
        // item copy: a small copy of the item's own shape in its own colours, placed like a model icon
        bool copied = false;
        if (o.Copy != null && o.CopyMaterial != null)
        {
            float S = o.CopySize;
            float z = bottomOf["copy"];
            int mat = f.AddString(o.CopyMaterial);
            int shader = f.Add("BSEffectShaderProperty", EffectShader(mat));
            int alpha = f.Add("NiAlphaProperty", AlphaAdditive());
            int shape = f.Add("BSTriShape", ModelShape(f.AddString("ESPMakerCopy"), shader, alpha, o.Copy, S, (bx, by, z)));
            if (!glowAdded.TryGetValue(beamParent, out var list)) glowAdded[beamParent] = list = new();
            list.Add(shape);
            partOf[shape] = CopyPart;
            partShaders[CopyPart].Add((shader, o.CopyMaterial));
            movers.Add((shape, (bx, by, z), 2 * S, CopyPart));
            copied = true;
        }
        // sonar ping: a flat disc at the item's foot, its ring texture running from the middle out by the V offset (float
        // controller var 13, as the flowing beam - in game a scale animation on a node showed nothing, 2026-11-18)
        bool pinged = false;
        if (o.PingRange > 0 && o.PingMaterial != null)
        {
            // animated (skinned) models too: the disc is a plain shape under the root like the beam and label, and its
            // animation is a shader controller, not a node one (Brain in a Jar, 2026-12-02 - untested in game)
            {
                var (px, py, _) = BeamBase(f, shapes, parent, origin, beamParent, out float ps, out var pbox);
                float R = o.PingRange * 70f, footZ = (pbox.X1 >= pbox.X0 ? pbox.Z0 : 0) - origin.GetValueOrDefault(beamParent).Z + 2;
                float r0 = Math.Min(Math.Max(ps, 30f) / 2, R * 0.5f);
                int mat = f.AddString(o.PingMaterial);
                int shader = f.Add("BSEffectShaderProperty", EffectShader(mat));
                int alpha = f.Add("NiAlphaProperty", AlphaAdditive());
                int at = f.Add("BSTriShape", PingDisc(f.AddString("ESPMakerPing"), shader, alpha, r0, R, (px, py, footZ)));
                AddFloatController(f, shader, 13, new[] { (0f, 0f), (PingPeriod, 1f) });
                if (!glowAdded.TryGetValue(beamParent, out var list)) glowAdded[beamParent] = list = new();
                list.Add(at);
                partOf[at] = GlowPart;
                pinged = true;
                notes.Add($"ping {o.PingRange} m");
            }
        }
        // hit area: the weak spot's capsule becomes a pole; drawn (optional) as a see-through tube bound to that bone
        if (o.HitPole != null)
        {
            if (Hitbox.Apply(f, o.HitPole) is not { } cap) notes.Add("no hit area (" + o.HitPole.Bone + " not found)");
            else
            {
                notes.Add($"hit area {o.HitPole.Bone}");
                int hitBody = o.HitShowMaterial == null ? -1
                         : shapes.FirstOrDefault(sh => sh < originalBlocks && SkinHasBone(f, sh, o.HitPole.Bone), -1);
                if (hitBody >= 0)
                {
                    int mat = f.AddString(o.HitShowMaterial!);
                    int shader = f.Add("BSEffectShaderProperty", EffectShader(mat));
                    int alpha = f.Add("NiAlphaProperty", AlphaAdditive());
                    int at = f.Add("BSTriShape", PoleShape(f.AddString("ESPMakerHitArea"), shader, alpha, cap));
                    if (SkinMarker(f, at, hitBody, o.HitPole.Bone))
                    {
                        if (!glowAdded.TryGetValue(beamParent, out var list)) glowAdded[beamParent] = list = new();
                        list.Add(at);
                        partOf[at] = GlowPart;
                        notes.Add("hit area drawn");
                    }
                }
                else if (o.HitShowMaterial != null) notes.Add("hit area not drawn (no part bound to " + o.HitPole.Bone + ")");
            }
        }
        // raid helper: a static's collision body becomes a big box (bullets hit it, players walk through); drawn optionally
        if (o.HitBox != null)
        {
            if (Hitbox.Grow(f, o.HitBox) is not { } hb) notes.Add($"no hit box (body {o.HitBox.Body} not found)");
            else
            {
                notes.Add("hit box");
                int node = o.HitBoxNode is { Length: > 0 } hn ? NodeNamed(f, hn) : 0;
                if (o.HitShowMaterial != null && node >= 0)
                {
                    const float U = Pickup.UnitsPerHavok;
                    int shader = f.Add("BSEffectShaderProperty", EffectShader(f.AddString(o.HitShowMaterial)));
                    int alpha = f.Add("NiAlphaProperty", AlphaAdditive());
                    f.AddChildren(node, new[] { f.Add("BSTriShape", BoxShape(f.AddString("ESPMakerHitArea"), shader, alpha,
                        (hb.Lo.X * U, hb.Lo.Y * U, hb.Lo.Z * U), (hb.Hi.X * U, hb.Hi.Y * U, hb.Hi.Z * U), BoxGrey)) });
                    notes.Add("hit box drawn");
                }
                else if (o.HitShowMaterial != null) notes.Add($"hit box not drawn (no node {o.HitBoxNode})");
            }
        }
        // a part that hangs on a connection point (robot parts: "connect at C-BotCore") is not placed like a worn piece:
        // markers on its root showed at the hip, then 3 m away (in game). Its skinned parts are placed right (the glow), so
        // the markers become skinned too - bound to its highest bone, the game places them with the same bones
        if (skinned && glowAdded.TryGetValue(beamParent, out var rootKids) && ConnectFrame(f, originalBlocks) != null &&
            shapes.FirstOrDefault(sh => sh < originalBlocks && f.TypeOf(BitConverter.ToInt32(f.Blocks[sh].Data, NifFile.ShapeRefs(f.Blocks[sh].Data))) == "BSSkin::Instance") is int body && body > 0)
        {
            int made = 0;
            foreach (var k in rootKids.Where(k => IsMarker(f, k) && f.TypeOf(k) == "BSTriShape").ToList())
                if (SkinMarker(f, k, body)) made++;
            if (made > 0) notes.Add("markers bound to the bones");
        }
        // spin / bob: each solid marker goes into a node turning round its own centre line (outer node moves the origin there)
        int moved = bobs;
        bool spun = false, bobbed = bobs > 0;
        bool Moving(int part) => Mo(part) is { } m && (m.Spin && part is IconPart or CopyPart || m.Bob);
        if (!skinned && glowAdded.TryGetValue(beamParent, out var moveKids))
            foreach (var (shape, at, h, part) in movers.Where(m => Moving(m.Part)))
            {
                int i = moveKids.IndexOf(shape);
                if (i < 0) continue;
                var m = Mo(part)!;
                bool spin = m.Spin && part is IconPart or CopyPart; // a round arrow shows no turn
                int back = f.Add("NiNode", PlainNode(f.AddString("ESPMakerMoveIn"), Moved(-at.X, -at.Y), new[] { shape }));
                int turn = f.Add("NiNode", PlainNode(f.AddString("ESPMakerMove" + moved), Moved(0, 0), new[] { back }));
                moveKids[i] = f.Add("NiNode", PlainNode(f.AddString("ESPMakerMoveAt"), Moved(at.X, at.Y), new[] { turn }));
                partOf[moveKids[i]] = part;
                AddMoveController(f, turn, spin, m.Bob ? Math.Max(4f, h * 0.2f) : 0);
                spun |= spin; bobbed |= m.Bob;
                moved++;
            }
        else if (skinned && movers.Any(m => Moving(m.Part))) notes.Add("no spin / bob (animated model)");
        // hide after N seconds: everything added goes into its own node(s), and an animation that starts when the model
        // loads (the game's autoplay behaviour, as the BobbleBanner mod does it) shrinks them to nothing
        bool timed = false;
        bool hideTimed = Enumerable.Range(0, Parts).Any(p => Mo(p) is { HideAfter: > 0 }) && glowAdded.Count > 0;
        if (hideTimed || pickZone >= 0 || o.Reveal && glowAdded.Count > 0)
        {
            var rb = f.Blocks[0].Data;
            int rootCtl = BitConverter.ToInt32(rb, 8 + 4 * BitConverter.ToInt32(rb, 4));
            if (skinned) notes.Add("no timer (animated model)");
            else if (rootCtl >= 0 || f.Blocks.Any(b => b.Type == "BSBehaviorGraphExtraData")) notes.Add("no timer (model has its own animation)");
            else
            {
                // each timed section's blocks go into a node of their own that the timer shrinks (its own time)
                var wrapped = new Dictionary<int, List<int>>();
                var reveals = new HashSet<int>();
                var targets = new List<(int Node, string Name, float T, float Off)>();
                foreach (var (node, kids) in glowAdded)
                {
                    var keep = new List<int>();
                    if (o.Reveal)
                    {
                        string rn = "ESPMakerReveal" + targets.Count;
                        int rw = f.Add("NiNode", PlainNode(f.AddString(rn), Hidden, kids.ToList()));
                        targets.Add((rw, rn, RevealAt, 0));
                        reveals.Add(rw);
                        wrapped[node] = new List<int> { rw };
                        continue;
                    }
                    foreach (var g in kids.GroupBy(k => partOf.GetValueOrDefault(k, GlowPart)))
                    {
                        if (Mo(g.Key) is not { HideAfter: > 0 } m) { keep.AddRange(g); continue; }
                        string nm = "ESPMakerTimed" + targets.Count;
                        int w = f.Add("NiNode", PlainNode(f.AddString(nm), new float[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0 }, g.ToList()));
                        targets.Add((w, nm, m.HideAfter, m.BlinkOff));
                        keep.Add(w);
                    }
                    wrapped[node] = keep;
                }
                if (hideTimed || o.Reveal) glowAdded = wrapped;
                foreach (var (n, nm, p) in inner) if (Mo(p) is { HideAfter: > 0 } im) targets.Add((n, nm, im.HideAfter, im.BlinkOff));
                var moves = new HashSet<int>();
                if (pickZone >= 0)
                {
                    targets.Add((pickZone, "ESPMakerPickZone", o.Reveal ? RevealAt : Pickup.CycleOn, o.Reveal ? 0 : Pickup.CycleOff));
                    moves.Add(pickZone);
                    if (o.Reveal)
                    {
                        // the node itself sits far below: where it stays on a model nothing animates
                        reveals.Add(pickZone);
                        var zb = (byte[])f.Blocks[pickZone].Data.Clone();
                        BitConverter.TryWriteBytes(zb.AsSpan(16 + 8), -Pickup.CycleDrop); // translation z (PlainNode: no extra data)
                        f.Blocks[pickZone] = (f.Blocks[pickZone].Type, zb);
                    }
                }
                if (targets.Count > 0) { AddHideTimer(f, targets, moves, reveals); timed = true; }
            }
        }
        foreach (var (node, kids) in glowAdded) f.AddChildren(node, kids);
        if (label) notes.Add("label");
        if (timed && Enumerable.Range(0, Parts).Any(p => Mo(p) is { HideAfter: > 0 }))
            notes.Add(string.Join(", ", Enumerable.Range(0, Parts).Where(p => Mo(p) is { HideAfter: > 0 }).Select(p => (p switch { 0 => "glow", 1 => "beam", 2 => "icon", 3 => "name", 4 => "arrow", _ => "item copy" }) +
                (Mo(p)!.BlinkOff > 0 ? $" blinks ({Mo(p)!.HideAfter:0} s on, {Mo(p)!.BlinkOff:0} s off)" : $" hides after {Mo(p)!.HideAfter:0} s"))));
        if (timed && o.Reveal) notes.Add("decoration copies left out");
        // shader animations per section: pulse (brightness), rainbow (colour), flowing beam (texture runs up)
        {
            int shaderCtls = 0;
            var did = new List<string>();
            for (int p = 0; p < Parts; p++)
            {
                if (Mo(p) is not { } m || partShaders[p].Count == 0) continue;
                if (m.Pulse)
                {
                    foreach (var (sh, mat) in partShaders[p])
                    {
                        float s = o.ScaleOf?.Invoke(mat) ?? 1f;
                        // a breath every 2 s: full -> a quarter -> full (sine, sampled)
                        var keys = Enumerable.Range(0, 13).Select(k => (k / 12f * 2f, s * (0.625f + 0.375f * MathF.Cos(k / 12f * 2 * MathF.PI)))).ToArray();
                        AddFloatController(f, sh, 0, keys); shaderCtls++;
                    }
                    did.Add("pulse");
                }
                if (m.Cycle)
                {
                    foreach (var (sh, _) in partShaders[p]) { AddColorController(f, sh, Rainbow); shaderCtls++; }
                    did.Add("colours");
                }
                if (p == BeamPart && m.Flow && beamShader >= 0) { AddFloatController(f, beamShader, 13, new[] { (0f, 0f), (1.5f, 1f) }); shaderCtls++; did.Add("flow"); }
            }
            foreach (var sh in scanShaders) { AddFloatController(f, sh, 13, new[] { (0f, 0f), (Materials.ScanPeriod, 1f) }); shaderCtls++; }
            if (scanShaders.Count > 0) did.Add("scanlines");
            if (spun) did.Add("spin");
            if (bobbed) did.Add("bob");
            if (pinged) did.Add("ping");
            if (shaderCtls > 0 || moved > 0 || pinged)
            {
                MarkAnimated(f, moved > 0);
                notes.Add("moves: " + string.Join(" + ", did.Distinct()));
            }
        }


        if (o.Harvestable && switchNode < 0) notes.Add("no harvest states found - beam stays after harvesting");
        if (o.Harvestable && switchNode >= 0 && beamParent == 0) notes.Add("harvest state is not a node - beam stays after harvesting");
        if (skippedCutouts > 0) notes.Add($"{skippedCutouts} cut-out part(s) without a readable material not glowed");
        if (icon) notes.Add("icon");
        else if (o.IconMaterial != null && skinned && !icon3d) notes.Add("no icon (animated model)");
        if (icon3d) notes.Add("3D icon");
        if (model) notes.Add("3D model");
        if (copied) notes.Add("item copy");
        if (o.Invisible)
        {
            // the item's own parts get the hidden flag (bit 0 of the NiAVObject flags); glow copies were made from them
            // before this, and beam / icon / label are new blocks, so those stay visible
            int hidden = 0;
            for (int s = 0; s < originalBlocks; s++)
                if (f.IsShape(s))
                {
                    var b = (byte[])f.Blocks[s].Data.Clone();
                    int at = 8 + 4 * BitConverter.ToInt32(b, 4) + 4;
                    Put(b, at, BitConverter.ToInt32(b, at) | 1);
                    f.Blocks[s] = (f.Blocks[s].Type, b);
                    hidden++;
                }
            notes.Add($"item hidden ({hidden} part(s))");
        }
        if (pickNote != null) notes.Add(pickNote);
        // Bright: the model's own parts use their private brighter material copies (done last: the glow / X-ray above
        // look up the game's material by its real path)
        if (o.MaterialFor != null)
            for (int s = 0; s < originalBlocks; s++)
            {
                if (f.TypeOf(s) != "BSLightingShaderProperty") continue;
                var b = f.Blocks[s].Data;
                if (f.Strings.ElementAtOrDefault(BitConverter.ToInt32(b, 0)) is not { Length: > 0 } m || o.MaterialFor(m) is not string to) continue;
                b = (byte[])b.Clone();
                Put(b, 0, f.AddString(to));
                f.Blocks[s] = (f.Blocks[s].Type, b);
            }
        string note = string.Join(", ", notes);
        return new PatchResult(f.Write(), glowCount, beam, note);
    }

    /// <summary>"Pick up from afar": the model's root collision becomes a static, non-colliding body of the item's own box +
    /// a sphere of <paramref name="metres"/> round it (Pickup); added on the root when the model has none.</summary>
    static string AddPickup(NifFile f, List<int> shapes, Dictionary<int, int> parent, Dictionary<int, (float X, float Y, float Z)> origin,
                            float metres, byte[] donor, bool mat, string? showMaterial, bool cycle, bool rimOnly, float height, out int zoneNode)
    {
        zoneNode = -1;
        // only fully skinned models (bodies) are left out: an item with one animated part keeps its root collision
        // (Brain in a Jar: skinned brain + static jar, 2026-12-02 - untested in game)
        if (shapes.All(s => BitConverter.ToInt32(f.Blocks[s].Data, NifFile.ShapeRefs(f.Blocks[s].Data)) >= 0))
            return "no pick-up area (animated model)";
        bool capped = !mat && metres > Pickup.BallMax;
        if (capped) metres = Pickup.BallMax;
        BeamBase(f, shapes, parent, origin, 0, out _, out var box);
        const float U = Pickup.UnitsPerHavok;
        var (lo, hi) = box is var (x0, y0, z0, x1, y1, z1) && x1 >= x0
            ? ((x0 / U, y0 / U, z0 / U), (x1 / U, y1 / U, z1 / U)) : ((-0.1f, -0.1f, 0f), (0.1f, 0.1f, 0.2f));
        byte[] blob;
        try { blob = Pickup.Make(donor, lo, hi, metres * 70f / U, mat, height); }
        catch (Exception ex) { return "no pick-up area (" + ex.Message + ")"; }
        var phys = new byte[4 + blob.Length];
        BitConverter.TryWriteBytes(phys.AsSpan(0), blob.Length);
        blob.CopyTo(phys, 4);
        var root = (byte[])f.Blocks[0].Data.Clone();
        int at = NifFile.AvObjectEnd(root) - 4, col = BitConverter.ToInt32(root, at);
        zoneNode = -1;
        if (cycle)
        {
            // "comes and goes" test: the zone on a node of its own (the timer moves it away and back, as game doors move
            // their parts' static collision); the item's own collision stays as it is (close pick-up while it's away)
            int node = f.Blocks.Count;
            var nb = PlainNode(f.AddString("ESPMakerPickZone"), new float[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0 }, new List<int>());
            Put(nb, NifFile.AvObjectEnd(nb) - 4, node + 1);
            f.Add("NiNode", nb);
            var cd = new byte[14];
            Put(cd, 0, node);
            BitConverter.TryWriteBytes(cd.AsSpan(4), (ushort)0x80);
            Put(cd, 6, node + 2);
            f.Add("bhkNPCollisionObject", cd);
            f.Add("bhkPhysicsSystem", phys);
            f.AddChildren(0, new[] { node });
            OrBsx(f, 0xA); // Havok + Complex, as the game's animated doors (0xB with Animated, which the timer adds)
            zoneNode = node;
        }
        else if (f.TypeOf(col) == "bhkNPCollisionObject")
        {
            var cd = (byte[])f.Blocks[col].Data.Clone();
            int data = BitConverter.ToInt32(cd, 6);
            if (f.TypeOf(data) != "bhkPhysicsSystem") return "no pick-up area (unknown collision)";
            f.Blocks[data] = ("bhkPhysicsSystem", phys);
            BitConverter.TryWriteBytes(cd.AsSpan(10), 0); // body 0
            f.Blocks[col] = (f.Blocks[col].Type, cd);
        }
        else if (col >= 0) return "no pick-up area (unknown collision)";
        else
        {
            // none on the root: a new one (collision object before its data, like the game's own models). Plants keep it
            // after harvest - tested 2026-11-16: putting it in the switch's growing branch didn't help (the game doesn't
            // drop a hidden branch's collision); user: expected, noted in the description.
            var cd = new byte[14];
            int newCol = f.Add("bhkNPCollisionObject", cd);
            int newPhys = f.Add("bhkPhysicsSystem", phys);
            Put(cd, 0, 0);                                     // target: the root
            BitConverter.TryWriteBytes(cd.AsSpan(4), (ushort)0x80);
            Put(cd, 6, newPhys);
            Put(root, at, newCol);
            f.Blocks[0] = (f.Blocks[0].Type, root);
        }
        // a static body: BSX without the Havok bit (as the game's static food)
        for (int k = 0; k < f.Blocks.Count; k++)
            if (f.Blocks[k].Type == "BSXFlags")
            {
                var b = (byte[])f.Blocks[k].Data.Clone();
                Put(b, 4, BitConverter.ToInt32(b, 4) & ~0x40);
                f.Blocks[k] = ("BSXFlags", b);
            }
        // testing aid: the zone drawn as a faint see-through shape on the root (stays after harvest, like the collision)
        if (showMaterial != null)
        {
            float r = metres * 70f;
            var c = ((lo.Item1 + hi.Item1) / 2 * U, (lo.Item2 + hi.Item2) / 2 * U, (lo.Item3 + hi.Item3) / 2 * U);
            int shader = f.Add("BSEffectShaderProperty", EffectShader(f.AddString(showMaterial)));
            int alpha = f.Add("NiAlphaProperty", AlphaAdditive());
            byte[] shape = mat ? ZoneMat(f.AddString("ESPMakerPickZone"), shader, alpha, r, (c.Item1, c.Item2, Pickup.MatTopZ(lo.Item3, hi.Item3, height) * U + 1), rimOnly, height * U)
                               : ZoneBall(f.AddString("ESPMakerPickZone"), shader, alpha, r, c, rimOnly);
            f.AddChildren(zoneNode >= 0 ? zoneNode : 0, new[] { f.Add("BSTriShape", shape) });
        }
        return $"pick-up {(mat ? "mat" : "ball")} {metres:0.#} m{(capped ? $" (ball capped at {Pickup.BallMax} m - use Mat for more)" : "")}{(showMaterial != null ? ", zone shown" : "")}{(cycle ? ", own node" : "")}";
    }

    /// <summary>A vertex of a pick-up zone drawing: grey level <paramref name="k"/> (additive: brighter = more visible).</summary>
    static Vert ZoneVert(float x, float y, float z, (double, double, double) n, byte k) =>
        new((x, y, z), (0.5f, 0.5f), n, (1, 0, 0), (0, 1, 0), new[] { k, k, k, (byte)255 });

    /// <summary>Both sides of every triangle (the zone is seen from inside too).</summary>
    static List<(int, int, int)> TwoSided(List<(int, int, int)> t) => t.Concat(t.Select(x => (x.Item1, x.Item3, x.Item2))).ToList();

    /// <summary>The pick-up ball drawn: a faint shell with brighter rings every 30 degrees of latitude and a bright equator.</summary>
    static byte[] ZoneBall(int name, int shader, int alpha, float r, (float X, float Y, float Z) at, bool rimOnly = false)
    {
        // rim only: just the bright equator (additive: black = not drawn)
        const int lon = 48, lat = 24;
        var v = new List<Vert>();
        var t = new List<(int, int, int)>();
        for (int i = 0; i <= lat; i++)
        {
            float a = -MathF.PI / 2 + i * MathF.PI / lat;
            byte k = i == lat / 2 ? (byte)200 : i % 4 == 0 ? (byte)110 : (byte)35;
            for (int j = 0; j <= lon; j++)
            {
                float b = j * 2 * MathF.PI / lon;
                float x = MathF.Cos(a) * MathF.Cos(b), y = MathF.Cos(a) * MathF.Sin(b), z = MathF.Sin(a);
                v.Add(ZoneVert(r * x, r * y, r * z, (x, y, z), rimOnly ? (i == lat / 2 ? (byte)230 : (byte)0) : j % 6 == 0 ? Math.Max(k, (byte)110) : k));
            }
        }
        for (int i = 0; i < lat; i++)
            for (int j = 0; j < lon; j++)
            {
                int p = i * (lon + 1) + j, q = p + lon + 1;
                t.Add((p, p + 1, q + 1)); t.Add((p, q + 1, q));
            }
        return Pack(name, shader, alpha, v, TwoSided(t), -r, r, r, at);
    }

    /// <summary>The pick-up mat drawn: a circle of the range (the built mat's corners touch it) - faint fill, bright rim,
    /// and rings every 5 m.</summary>
    /// <param name="wall">The mat's thickness above the ground (game units): over 20 cm the drawing gets a see-through wall
    /// down to the ground with a bright rim there (user 2026-11-25: a thick mat showed as a flat disc).</param>
    static byte[] ZoneMat(int name, int shader, int alpha, float r, (float X, float Y, float Z) at, bool rimOnly = false, float wall = 0)
    {
        // rim only: no fill, no 5 m rings - just the bright edge
        static float Edge(float b) => 1;
        const int seg = 128;
        const float W = 12; // half width of a drawn line (game units)
        // colour stops from the middle out: faint fill, a thin line every 5 m, a bright rim
        byte fill = rimOnly ? (byte)0 : (byte)25;
        var rings = new List<(float At, byte K)> { (0, fill) };
        if (!rimOnly)
            for (float m = 350; m < r - 3 * W; m += 350) { rings.Add(((m - W) / r, fill)); rings.Add((m / r, 110)); rings.Add(((m + W) / r, fill)); }
        rings.Add(((r - 2 * W) / r, fill)); rings.Add(((r - W) / r, 230)); rings.Add((1, 230));
        var v = new List<Vert>();
        var t = new List<(int, int, int)>();
        foreach (var (at0, k) in rings)
            for (int j = 0; j <= seg; j++)
            {
                float b = j * 2 * MathF.PI / seg, e = Edge(b) * r * at0;
                v.Add(ZoneVert(e * MathF.Cos(b), e * MathF.Sin(b), 0, (0, 0, 1), k));
            }
        for (int i = 0; i + 1 < rings.Count; i++)
            for (int j = 0; j < seg; j++)
            {
                int p = i * (seg + 1) + j, q = p + seg + 1;
                t.Add((p, q, q + 1)); t.Add((p, q + 1, p + 1));
            }
        float down = 0;
        if (wall > 14)
        {
            // the side: from the top rim down to the ground - faint (none when rim only), a bright rim on the ground
            down = wall;
            var rows = wall > 4 * W ? new List<(float Z, byte K)> { (0, 230), (-W, fill), (-wall + 2 * W, fill), (-wall + W, 230), (-wall, 230) }
                                    : new List<(float Z, byte K)> { (0, 230), (-wall, 230) }; // thin: one bright band
            int first = v.Count;
            foreach (var (z, k) in rows)
                for (int j = 0; j <= seg; j++)
                {
                    float b = j * 2 * MathF.PI / seg;
                    v.Add(ZoneVert(r * MathF.Cos(b), r * MathF.Sin(b), z, (MathF.Cos(b), MathF.Sin(b), 0), k));
                }
            for (int i = 0; i + 1 < rows.Count; i++)
                for (int j = 0; j < seg; j++)
                {
                    int p = first + i * (seg + 1) + j, q = p + seg + 1;
                    t.Add((p, q, q + 1)); t.Add((p, q + 1, p + 1));
                }
        }
        return Pack(name, shader, alpha, v, TwoSided(t), -down, 1, r, at);
    }

    /// <summary>Where the beam starts, in the space of the node it hangs from: centred over the item's visible
    /// parts (lit shapes, so editor markers don't count), at the top of them - so it rises out of the item
    /// instead of running through it. (0,0,0) if nothing sensible is found.</summary>
    /// <param name="size">The item's biggest side (width, depth or height) in game units; 0 when unknown.</param>
    static (float X, float Y, float Z) BeamBase(NifFile f, List<int> shapes, Dictionary<int, int> parent,
                                                Dictionary<int, (float X, float Y, float Z)> origin, int beamParent, out float size)
        => BeamBase(f, shapes, parent, origin, beamParent, out size, out _);

    /// <param name="box">The visible parts' box in model space (min x, y, z, max x, y, z); max below min when unknown.</param>
    static (float X, float Y, float Z) BeamBase(NifFile f, List<int> shapes, Dictionary<int, int> parent,
                                                Dictionary<int, (float X, float Y, float Z)> origin, int beamParent, out float size,
                                                out (float X0, float Y0, float Z0, float X1, float Y1, float Z1) box)
    {
        size = 0;
        box = (0, 0, 0, -1, -1, -1);
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue, top = float.MinValue, bottom = float.MaxValue;
        foreach (int s in shapes)
        {
            var b = f.Blocks[s].Data;
            int r = NifFile.ShapeRefs(b);
            if (f.TypeOf(BitConverter.ToInt32(b, r + 4)) != "BSLightingShaderProperty") continue;
            var o = origin.GetValueOrDefault(parent.GetValueOrDefault(s, 0));
            var t = NifFile.Translation(b);
            var (cx, cy, cz, hx, hy, hz) = NifFile.Box(b);
            bool posed = false;
            if (BitConverter.ToInt32(b, r) >= 0 && SkinnedBox(f, b) is { } sb)
            {
                // an animated part: placed by its bones (a mask sits at the head, not where its raw vertices are)
                (cx, cy, cz, hx, hy, hz) = sb;
                posed = true;
            }
            else if (hx == 0 && hy == 0 && hz == 0 || !(Math.Abs(cz) + hz < 1e6f)) // skinned parts: empty or "infinite" box
            {
                // skinned parts leave the box empty: measure the vertices (stored in the resting pose)
                if (VertexBox(b) is { } vb) (cx, cy, cz, hx, hy, hz) = vb;
                else
                {
                    int sp = NifFile.AvObjectEnd(b);
                    (cx, cy, cz) = (BitConverter.ToSingle(b, sp), BitConverter.ToSingle(b, sp + 4), BitConverter.ToSingle(b, sp + 8));
                    hx = hy = hz = BitConverter.ToSingle(b, sp + 12);
                    if (hz <= 0) continue;
                }
            }
            if (!float.IsFinite(cz + hz + cx + cy + hx + hy) || hx < 0 || hy < 0 || hz < 0 || Math.Abs(cz) + hz > 5000) continue;
            float x = posed ? cx : o.X + t.X + cx, y = posed ? cy : o.Y + t.Y + cy, z = posed ? cz : o.Z + t.Z + cz;
            minX = Math.Min(minX, x - hx); maxX = Math.Max(maxX, x + hx);
            minY = Math.Min(minY, y - hy); maxY = Math.Max(maxY, y + hy);
            top = Math.Max(top, z + hz);
            bottom = Math.Min(bottom, z - hz);
        }
        if (top == float.MinValue || top > 2000 || maxX - minX > 4000 || maxY - minY > 4000) return (0, 0, 0); // nothing sensible (effects etc.)
        size = Math.Max(maxX - minX, Math.Max(maxY - minY, top - Math.Max(bottom, top - 4000)));
        box = (minX, minY, Math.Max(bottom, top - 4000), maxX, maxY, top);
        var p = origin.GetValueOrDefault(beamParent);
        return ((minX + maxX) / 2 - p.X, (minY + maxY) / 2 - p.Y, Math.Max(0, top) - p.Z);
    }

    /// <summary>Box (centre, half extents) of an animated part in the model's standing pose: each vertex placed by its
    /// bones (node rest transforms x BSSkin::BoneData), as the game does. Null when the skin data can't be read.</summary>
    static (float, float, float, float, float, float)? SkinnedBox(NifFile f, byte[] b)
    {
        try
        {
            int r = NifFile.ShapeRefs(b), skin = BitConverter.ToInt32(b, r);
            if (f.TypeOf(skin) != "BSSkin::Instance") return null;
            var si = f.Blocks[skin].Data;
            int data = BitConverter.ToInt32(si, 4), count = BitConverter.ToInt32(si, 8);
            if (f.TypeOf(data) != "BSSkin::BoneData") return null;
            var bd = f.Blocks[data].Data;
            if (BitConverter.ToInt32(bd, 0) != count || 4 + 68 * count > bd.Length || 12 + 4 * count > si.Length) return null;
            // every node's rest place in the model
            var world = new Dictionary<int, float[]>();
            void Walk(int n, float[] parent)
            {
                if (!f.IsNode(n) || world.ContainsKey(n)) return;
                var m = Mul(parent, Local(f.Blocks[n].Data));
                world[n] = m;
                foreach (var k in f.Children(n)) Walk(k, m);
            }
            Walk(0, Identity);
            var bones = new float[count][];
            for (int i = 0; i < count; i++)
            {
                int o = 4 + 68 * i + 16;
                var bind = Matrix(bd, o, o + 36, BitConverter.ToSingle(bd, o + 48));
                bones[i] = Mul(world.GetValueOrDefault(BitConverter.ToInt32(si, 12 + 4 * i), Identity), bind);
            }
            ulong desc = BitConverter.ToUInt64(b, r + 12);
            int vc = BitConverter.ToUInt16(b, r + 24), q = r + 30, stride = (int)(desc & 0xF) * 4, sOff = (int)((desc >> 28) & 0xF) * 4;
            int attrs = (int)((desc >> 44) & 0xFFF);
            if ((attrs & 0x40) == 0 || stride == 0 || q + vc * stride > b.Length) return null;
            bool full = (attrs & 0x400) != 0;
            float x0 = float.MaxValue, y0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue, z1 = float.MinValue;
            for (int v = 0; v < vc; v++)
            {
                int p = q + v * stride;
                float x = full ? BitConverter.ToSingle(b, p) : (float)BitConverter.UInt16BitsToHalf(BitConverter.ToUInt16(b, p));
                float y = full ? BitConverter.ToSingle(b, p + 4) : (float)BitConverter.UInt16BitsToHalf(BitConverter.ToUInt16(b, p + 2));
                float z = full ? BitConverter.ToSingle(b, p + 8) : (float)BitConverter.UInt16BitsToHalf(BitConverter.ToUInt16(b, p + 4));
                float px = 0, py = 0, pz = 0, ws = 0;
                for (int k = 0; k < 4; k++)
                {
                    float w = (float)BitConverter.UInt16BitsToHalf(BitConverter.ToUInt16(b, p + sOff + 2 * k));
                    int bi = b[p + sOff + 8 + k];
                    if (!(w > 0) || bi >= count) continue;
                    var m = bones[bi];
                    px += w * (m[0] * x + m[1] * y + m[2] * z + m[3]);
                    py += w * (m[4] * x + m[5] * y + m[6] * z + m[7]);
                    pz += w * (m[8] * x + m[9] * y + m[10] * z + m[11]);
                    ws += w;
                }
                if (ws <= 0 || !float.IsFinite(px + py + pz)) continue;
                px /= ws; py /= ws; pz /= ws;
                x0 = Math.Min(x0, px); x1 = Math.Max(x1, px); y0 = Math.Min(y0, py); y1 = Math.Max(y1, py); z0 = Math.Min(z0, pz); z1 = Math.Max(z1, pz);
            }
            if (x0 > x1) return null;
            return ((x0 + x1) / 2, (y0 + y1) / 2, (z0 + z1) / 2, (x1 - x0) / 2, (y1 - y0) / 2, (z1 - z0) / 2);
        }
        catch { return null; }
    }

    // 3x4 transforms (rotation rows with the translation in the 4th column, scale folded in)
    static readonly float[] Identity = { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0 };

    static float[] Matrix(byte[] d, int rot, int trans, float scale)
    {
        if (!float.IsFinite(scale) || scale == 0) scale = 1;
        var m = new float[12];
        for (int i = 0; i < 3; i++)
        {
            for (int j = 0; j < 3; j++) m[i * 4 + j] = BitConverter.ToSingle(d, rot + 4 * (i * 3 + j)) * scale;
            m[i * 4 + 3] = BitConverter.ToSingle(d, trans + 4 * i);
        }
        return m;
    }

    /// <summary>A node's own transform (NiAVObject: translation, rotation, scale).</summary>
    static float[] Local(byte[] b)
    {
        int o = 8 + 4 * BitConverter.ToInt32(b, 4) + 4 + 4;
        return Matrix(b, o + 12, o, BitConverter.ToSingle(b, o + 48));
    }

    static float[] Mul(float[] a, float[] c)
    {
        var m = new float[12];
        for (int i = 0; i < 3; i++)
        {
            for (int j = 0; j < 3; j++) m[i * 4 + j] = a[i * 4] * c[j] + a[i * 4 + 1] * c[4 + j] + a[i * 4 + 2] * c[8 + j];
            m[i * 4 + 3] = a[i * 4] * c[3] + a[i * 4 + 1] * c[7] + a[i * 4 + 2] * c[11] + a[i * 4 + 3];
        }
        return m;
    }

    /// <summary>A marker shape this patch added (beam, arrow, icons, 3D model) - not a glow copy.</summary>
    static bool IsMarker(NifFile f, int k) =>
        f.Strings.ElementAtOrDefault(BitConverter.ToInt32(f.Blocks[k].Data, 0)) is "ItemFinderBeam" or "ItemFinderIcon3D" or "ItemFinderModel" or "ItemFinderIcon" or "ESPMakerLabel" or "ESPMakerPing";

    /// <summary>Where the game puts this model's root when it hangs it on a connection point: the transform of the node
    /// named in its BSConnectPoint::Children (in the model's own rest pose). Null when it has none.</summary>
    static float[]? ConnectFrame(NifFile f, int originalBlocks)
    {
        for (int i = 0; i < originalBlocks; i++)
        {
            if (f.TypeOf(i) != "BSConnectPoint::Children") continue;
            var b = f.Blocks[i].Data;
            // NiExtraData name, skinned flag, count, then sized strings
            if (b.Length < 13 || BitConverter.ToInt32(b, 5) < 1) return null;
            int len = BitConverter.ToInt32(b, 9);
            if (len <= 0 || 13 + len > b.Length) return null;
            string target = System.Text.Encoding.ASCII.GetString(b, 13, len).TrimEnd('\0');
            float[]? found = null;
            void Walk(int n, float[] world, HashSet<int> seen)
            {
                if (found != null || n < 0 || n >= originalBlocks || !f.IsNode(n) || !seen.Add(n)) return;
                var w = n == 0 ? Identity : Mul(world, Local(f.Blocks[n].Data));
                if (f.Strings.ElementAtOrDefault(BitConverter.ToInt32(f.Blocks[n].Data, 0)) == target) { found = w; return; }
                foreach (var k in f.Children(n)) Walk(k, w, seen);
            }
            Walk(0, Identity, new HashSet<int>());
            return found;
        }
        return null;
    }

    /// <summary>Turns a marker shape (made in the creature's space, under the root) into a skinned one bound fully to the
    /// highest bone of <paramref name="body"/>'s skin: its points go back through that bone's rest transform, so the game,
    /// moving the bone, puts them where they were meant to be. Own copies of the skin blocks, as the glow copies have.</summary>
    static string? NodeName(NifFile f, int node) =>
        node >= 0 && node < f.Blocks.Count && f.Blocks[node].Data.Length >= 4 ? f.Strings.ElementAtOrDefault(BitConverter.ToInt32(f.Blocks[node].Data, 0)) : null;

    /// <summary>The shape is skinned and <paramref name="bone"/> is one of its bones.</summary>
    static bool SkinHasBone(NifFile f, int shape, string bone)
    {
        var b = f.Blocks[shape].Data;
        int skin = BitConverter.ToInt32(b, NifFile.ShapeRefs(b));
        if (f.TypeOf(skin) != "BSSkin::Instance") return false;
        var si = f.Blocks[skin].Data;
        int count = BitConverter.ToInt32(si, 8);
        for (int i = 0; i < count && 12 + 4 * i + 4 <= si.Length; i++)
            if (NodeName(f, BitConverter.ToInt32(si, 12 + 4 * i)) == bone) return true;
        return false;
    }

    /// <summary>The hit-area pole drawn: the capsule as it is in the game's hit test - a see-through tube round the segment
    /// (model space) with half-ball ends (user 2026-12-01: the open tube looked cut off at the top), brighter rings every
    /// few steps and at the tube's ends, grey levels for the additive pick-up-zone material.</summary>
    static byte[] PoleShape(int name, int shader, int alpha, Hitbox.Capsule cap)
    {
        var (a, b, r) = (cap.A, cap.B, cap.Radius);
        var u = b - a;
        float len = u.Length;
        u = len > 1e-3f ? u * (1 / len) : new Hitbox.Vec(0, 0, 1);
        var p = MathF.Abs(u.Z) < 0.9f ? new Hitbox.Vec(-u.Y, u.X, 0) : new Hitbox.Vec(0, -u.Z, u.Y);
        p *= 1 / p.Length;
        var q = u.Cross(p);
        const int sides = 16, rings = 12, ends = 6;
        var v = new List<Vert>();
        var t = new List<(int, int, int)>();
        // the profile from the bottom pole to the top one: (along the segment, radius factor, along-axis normal, brightness)
        var profile = new List<(float H, float R, float Nu, byte K)>();
        for (int i = 0; i < ends; i++) // bottom half ball, from its tip
        {
            float e = MathF.PI / 2 * (1 - (float)i / ends);
            profile.Add((-r * MathF.Sin(e), MathF.Cos(e), -MathF.Sin(e), i % 3 == 0 ? (byte)90 : (byte)40));
        }
        for (int i = 0; i <= rings; i++)
            profile.Add((len * i / rings, 1, 0, i == 0 || i == rings ? (byte)220 : i % 3 == 0 ? (byte)120 : (byte)40));
        for (int i = ends - 1; i >= 0; i--) // top half ball, to its tip
        {
            float e = MathF.PI / 2 * (1 - (float)i / ends);
            profile.Add((len + r * MathF.Sin(e), MathF.Cos(e), MathF.Sin(e), i % 3 == 0 ? (byte)90 : (byte)40));
        }
        int rows = profile.Count - 1;
        foreach (var (h, rf, nu, k) in profile)
        {
            var c = a + u * h;
            for (int j = 0; j <= sides; j++)
            {
                float s = 2 * MathF.PI * j / sides;
                var side = p * MathF.Cos(s) + q * MathF.Sin(s);
                var n = side * rf + u * nu;
                var at = c + side * (r * rf);
                v.Add(ZoneVert(at.X, at.Y, at.Z, (n.X, n.Y, n.Z), j % 4 == 0 ? Math.Max(k, (byte)120) : k));
            }
        }
        for (int i = 0; i < rows; i++)
            for (int j = 0; j < sides; j++)
            {
                int i0 = i * (sides + 1) + j, i1 = i0 + sides + 1;
                t.Add((i0, i0 + 1, i1 + 1)); t.Add((i0, i1 + 1, i1));
            }
        float lo = MathF.Min(a.Z, b.Z) - r, hi = MathF.Max(a.Z, b.Z) + r;
        float wide = MathF.Max(MathF.Max(MathF.Abs(a.X), MathF.Abs(b.X)), MathF.Max(MathF.Abs(a.Y), MathF.Abs(b.Y))) + r;
        return Pack(name, shader, alpha, v, TwoSided(t), lo, hi, wide);
    }

    /// <param name="boneName">Bind to this bone instead of the highest one (the hit-area pole: its weak spot's bone).</param>
    static bool SkinMarker(NifFile f, int shape, int body, string? boneName = null)
    {
        var bb = f.Blocks[body].Data;
        int skin = BitConverter.ToInt32(bb, NifFile.ShapeRefs(bb));
        var si = (byte[])f.Blocks[skin].Data.Clone();
        int data = BitConverter.ToInt32(si, 4), count = BitConverter.ToInt32(si, 8);
        if (f.TypeOf(data) != "BSSkin::BoneData" || count <= 0 || 12 + 4 * count > si.Length) return false;
        var bd = f.Blocks[data].Data;
        if (BitConverter.ToInt32(bd, 0) != count || 4 + 68 * count > bd.Length) return false;
        var world = new Dictionary<int, float[]>();
        void Walk(int n, float[] parent)
        {
            if (!f.IsNode(n) || world.ContainsKey(n)) return;
            var m = Mul(parent, Local(f.Blocks[n].Data));
            world[n] = m;
            foreach (var k in f.Children(n)) Walk(k, m);
        }
        Walk(0, Identity);
        // the highest bone (in rest pose) carries it
        int pick = -1; float top = float.MinValue; float[]? bone = null;
        for (int i = 0; i < count; i++)
        {
            int node = BitConverter.ToInt32(si, 12 + 4 * i);
            if (!world.TryGetValue(node, out var w)) continue;
            if (boneName != null ? NodeName(f, node) != boneName || pick >= 0 : w[11] <= top) continue;
            int o = 4 + 68 * i + 16;
            top = w[11]; pick = i;
            bone = Mul(w, Matrix(bd, o, o + 36, BitConverter.ToSingle(bd, o + 48)));
        }
        if (bone == null || pick > 255) return false;
        var inv = Inverse(bone);

        var b = f.Blocks[shape].Data;
        int r = NifFile.ShapeRefs(b);
        ulong desc = BitConverter.ToUInt64(b, r + 12);
        int tris = BitConverter.ToInt32(b, r + 20), vc = BitConverter.ToUInt16(b, r + 24), q = r + 30;
        int stride = (int)(desc & 0xF) * 4;
        if (stride != 24 || ((desc >> 44) & 0x400) != 0 || q + vc * stride + tris * 6 > b.Length) return false; // only the markers' own format
        int t = 8 + 4 * BitConverter.ToInt32(b, 4) + 4 + 4;
        float ax = BitConverter.ToSingle(b, t), ay = BitConverter.ToSingle(b, t + 4), az = BitConverter.ToSingle(b, t + 8);
        static float H(byte[] d, int o) => (float)BitConverter.UInt16BitsToHalf(BitConverter.ToUInt16(d, o));
        static float Unpack(byte v) => v / 127.5f - 1;
        var ms = new MemoryStream();
        var w2 = new BinaryWriter(ms);
        for (int v = 0; v < vc; v++)
        {
            int o = q + v * stride;
            float x = H(b, o) + ax, y = H(b, o + 2) + ay, z = H(b, o + 4) + az;
            float sx = inv[0] * x + inv[1] * y + inv[2] * z + inv[3], sy = inv[4] * x + inv[5] * y + inv[6] * z + inv[7], sz = inv[8] * x + inv[9] * y + inv[10] * z + inv[11];
            w2.Write((Half)sx); w2.Write((Half)sy); w2.Write((Half)sz); w2.Write(BitConverter.ToUInt16(b, o + 6));
            w2.Write(b, o + 8, 4); // uv
            foreach (int at in new[] { o + 12, o + 16 }) // normal, tangent: turned the same way
            {
                float nx = Unpack(b[at]), ny = Unpack(b[at + 1]), nz = Unpack(b[at + 2]);
                float rx = inv[0] * nx + inv[1] * ny + inv[2] * nz, ry = inv[4] * nx + inv[5] * ny + inv[6] * nz, rz = inv[8] * nx + inv[9] * ny + inv[10] * nz;
                float len = MathF.Sqrt(rx * rx + ry * ry + rz * rz);
                if (len > 1e-6f) { rx /= len; ry /= len; rz /= len; }
                w2.Write(NormalByte(rx)); w2.Write(NormalByte(ry)); w2.Write(NormalByte(rz)); w2.Write(b[at + 3]);
            }
            w2.Write(b, o + 20, 4); // colour
            w2.Write((Half)1f); w2.Write((Half)0f); w2.Write((Half)0f); w2.Write((Half)0f); // all on one bone
            w2.Write((byte)pick); w2.Write((byte)0); w2.Write((byte)0); w2.Write((byte)0);
        }
        w2.Write(b, q + vc * stride, tris * 6);
        var vdata = ms.ToArray();
        // new layout: 36 bytes a vertex, skin data at byte 24, "skinned" flag
        ulong nd = (desc & ~0xFUL) | 9UL;
        nd = (nd & ~(0xFUL << 28)) | (6UL << 28);
        nd |= 0x40UL << 44;
        var nb = new byte[q + vdata.Length];
        Array.Copy(b, nb, q);
        Put(nb, t, 0); Put(nb, t + 4, 0); Put(nb, t + 8, 0); // the place is in the points now
        int newData = f.Add("BSSkin::BoneData", bd);
        Put(si, 4, newData);
        Put(nb, r, f.Add("BSSkin::Instance", si));
        BitConverter.TryWriteBytes(nb.AsSpan(r + 12), nd);
        Put(nb, r + 26, vdata.Length);
        Array.Copy(vdata, 0, nb, q, vdata.Length);
        f.Blocks[shape] = (f.TypeOf(shape), nb);
        return true;
    }

    /// <summary>The inverse of a 3x4 transform made of a rotation, a uniform scale and a translation.</summary>
    static float[] Inverse(float[] m)
    {
        float s2 = m[0] * m[0] + m[4] * m[4] + m[8] * m[8];
        if (s2 < 1e-12f) return Identity;
        var r = new float[12];
        for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++) r[i * 4 + j] = m[j * 4 + i] / s2; // transpose / scale^2
        for (int i = 0; i < 3; i++) r[i * 4 + 3] = -(r[i * 4] * m[3] + r[i * 4 + 1] * m[7] + r[i * 4 + 2] * m[11]);
        return r;
    }

    /// <summary>A plain NiNode with a transform (3x4, uniform scale) and children.</summary>
    static byte[] PlainNode(int name, float[] m, IReadOnlyList<int> children)
    {
        float scale = MathF.Sqrt(m[0] * m[0] + m[4] * m[4] + m[8] * m[8]);
        if (scale < 1e-6f) scale = 1;
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write(name); w.Write(0u); w.Write(-1); w.Write(0x0Eu);
        w.Write(m[3]); w.Write(m[7]); w.Write(m[11]);
        for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) w.Write(m[i * 4 + j] / scale);
        w.Write(scale); w.Write(-1);
        w.Write(children.Count);
        foreach (var c in children) w.Write(c);
        return ms.ToArray();
    }

    /// <summary>NiBillboardNode (mode 2, as tested): NiAVObject + one child + mode.</summary>
    static byte[] BillboardNode(int name, (float X, float Y, float Z) at, int child)
    {
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write(name); w.Write(0u); w.Write(-1); w.Write(0x0Eu);
        w.Write(at.X); w.Write(at.Y); w.Write(at.Z);
        foreach (var v in new float[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 }) w.Write(v);
        w.Write(1f); w.Write(-1);
        w.Write(1); w.Write(child);
        w.Write((ushort)2);
        return ms.ToArray();
    }

    /// <summary>A square of half size <paramref name="s"/> in the node's XY plane, both sides (as tested).</summary>
    static byte[] IconShape(int name, int shader, int alpha, float s) => IconShape(name, shader, alpha, s, s);

    /// <summary>A rectangle (half width sx, half height sy) in the node's XY plane, both sides.</summary>
    static byte[] IconShape(int name, int shader, int alpha, float sx, float sy)
    {
        var verts = new List<Vert>();
        var corners = new[] { (-sx, -sy, 0f), (sx, -sy, 0f), (sx, sy, 0f), (-sx, sy, 0f) };
        var uvs = new[] { (0f, 1f), (1f, 1f), (1f, 0f), (0f, 0f) };
        for (int c = 0; c < 4; c++) verts.Add(new Vert(corners[c], uvs[c], (0.0, 0.0, 1.0), (1.0, 0.0, 0.0), (0.0, 1.0, 0.0), new byte[] { 255, 255, 255, 255 }));
        var tris = new List<(int, int, int)> { (0, 1, 2), (0, 2, 3), (0, 2, 1), (0, 3, 2) };
        return Pack(name, shader, alpha, verts, tris, -sy, sy, Math.Max(sx, sy));
    }

    /// <summary>The label card standing upright at <paramref name="at"/> without a node of its own (animated models drop
    /// added nodes; shapes right under the root show, as the 3D icons do): its face looks to +y, where creatures face,
    /// the text reading from there; both sides.</summary>
    static byte[] UprightShape(int name, int shader, int alpha, float sx, float sy, (float X, float Y, float Z) at)
    {
        var verts = new List<Vert>();
        var corners = new[] { (sx, 0f, -sy), (-sx, 0f, -sy), (-sx, 0f, sy), (sx, 0f, sy) };
        var uvs = new[] { (0f, 1f), (1f, 1f), (1f, 0f), (0f, 0f) };
        for (int c = 0; c < 4; c++) verts.Add(new Vert(corners[c], uvs[c], (0.0, 1.0, 0.0), (-1.0, 0.0, 0.0), (0.0, 0.0, 1.0), new byte[] { 255, 255, 255, 255 }));
        var tris = new List<(int, int, int)> { (0, 1, 2), (0, 2, 3), (0, 2, 1), (0, 3, 2) };
        return Pack(name, shader, alpha, verts, tris, -sy, sy, Math.Max(sx, sy), at);
    }

    static void OrBsx(NifFile f, int bits)
    {
        for (int k = 0; k < f.Blocks.Count; k++)
            if (f.TypeOf(k) == "BSXFlags")
            {
                var b = (byte[])f.Blocks[k].Data.Clone();
                Put(b, 4, BitConverter.ToInt32(b, 4) | bits);
                f.Blocks[k] = ("BSXFlags", b);
            }
    }

    /// <summary>The BobbleBanner mod's timer (Nexus 4494, decoded 2026-11-06): the root gets a behaviour graph extra data
    /// pointing at the game's Autoplay.hkx, which plays the sequence "AutoPlay" of the root's controller manager as soon
    /// as the model loads. The sequence scales each target node 1 -> 0 over the last 4 seconds and holds (clamp).</summary>
    /// <param name="blinkOff">Blink: after hiding, back after this many seconds, looping (sequence cycle LOOP).</param>
    /// <param name="moves">Target nodes that are moved away (Pickup.CycleDrop down) instead of shrunk - collision follows a
    /// move (game doors), not a scale.</param>
    static void AddHideTimer(NifFile f, List<(int Node, string Name, float T, float Off)> targets, HashSet<int>? moves = null, HashSet<int>? reveals = null)
    {
        // As in BobbleBanner (works in game), the root stays bare: the original parts and their collision go into a child
        // node. Done here before the markers are attached, so the root's children are the originals.
        var root = (byte[])f.Blocks[0].Data.Clone();
        int colAt = NifFile.AvObjectEnd(root) - 4, col = BitConverter.ToInt32(root, colAt);
        if (col >= 0 && col < f.Blocks.Count)
        {
            var kids = f.Children(0);
            int flags = BitConverter.ToInt32(root, 8 + 4 * BitConverter.ToInt32(root, 4) + 4);
            var nb = PlainNode(f.AddString("ESPMakerItem"), new float[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0 }, kids);
            Put(nb, 12, flags);
            Put(nb, NifFile.AvObjectEnd(nb) - 4, col);
            int item = f.Add("NiNode", nb);
            // the collision's owner pointer stays on the root, as in BobbleBanner's (working) models
            Put(root, colAt, -1);
            int c = NifFile.AvObjectEnd(root), n = BitConverter.ToInt32(root, c);
            var rebuilt = new List<byte>(root[..c]);
            rebuilt.AddRange(BitConverter.GetBytes(1));
            rebuilt.AddRange(BitConverter.GetBytes(item));
            rebuilt.AddRange(root[(c + 4 + 4 * n)..]);
            f.Blocks[0] = (f.Blocks[0].Type, rebuilt.ToArray());
        }
        BinaryWriter W(out MemoryStream ms) { ms = new MemoryStream(); return new BinaryWriter(ms); }
        const float gone = 0.001f; // not 0: a zero scale can't be inverted (suspected in a stash-view crash, 2026-11-06)
        // one sequence for all: blinking needs it to loop, so its length fits every blinking section's cycle (common
        // multiple, at most an hour); sections that stay hidden then come back once per loop - made at least 30 min
        bool blink = targets.Any(x => x.Off > 0);
        float end = targets.Max(x => x.T) + 1; // sequence length
        if (blink)
        {
            static long Gcd(long a, long b) => b == 0 ? a : Gcd(b, a % b);
            var periods = targets.Where(x => x.Off > 0).Select(x => (long)Math.Round(x.T + Math.Max(1, x.Off))).Distinct().ToList();
            long l = 1;
            foreach (var per in periods) { l = l / Gcd(l, per) * per; if (l > 3600) break; }
            if (l > 3600) l = periods.Max();
            if (targets.Any(x => x.Off <= 0)) l *= (long)Math.Ceiling(Math.Max(1800, targets.Max(x => x.T) + 1) / (double)l);
            end = l;
        }
        // scale keys per section (quadratic, flat tangents, as in the BobbleBanner mod)
        var dataList = new List<byte[]>();
        foreach (var (node, _, t, blinkOff) in targets)
        {
            if (reveals?.Contains(node) == true)
            {
                // reveal: hidden (as the node itself is) until t, then there for good (clamp)
                var rw = W(out var rms);
                rw.Write(0u);
                if (moves?.Contains(node) == true)
                {
                    rw.Write(3u); rw.Write(1u);
                    foreach (var (time, z) in new[] { (0f, -Pickup.CycleDrop), (t, -Pickup.CycleDrop), (t + 0.01f, 0f) }) { rw.Write(time); rw.Write(0f); rw.Write(0f); rw.Write(z); }
                    rw.Write(0u);
                }
                else
                {
                    rw.Write(0u);
                    rw.Write(3u); rw.Write(1u);
                    foreach (var (time, v) in new[] { (0f, gone), (t, gone), (t + 0.01f, 1f) }) { rw.Write(time); rw.Write(v); }
                }
                dataList.Add(rms.ToArray());
                continue;
            }
            if (moves?.Contains(node) == true)
            {
                // there for t, then (a hundredth of a second later) far below for the off time, back; linear position keys
                float off = Math.Max(1, blinkOff), per = (float)Math.Round(t + off), down = -Pickup.CycleDrop;
                var pk = new List<(float T, float Z)> { (0, 0) };
                for (float b0 = 0; b0 + per <= end + 0.01f; b0 += per)
                    pk.AddRange(new[] { (b0 + t, 0f), (b0 + t + 0.01f, down), (b0 + per - 0.01f, down), (b0 + per, 0f) });
                var mw = W(out var mms);
                mw.Write(0u);                                   // no rotation keys
                mw.Write((uint)pk.Count); mw.Write(1u);         // translation keys, linear
                foreach (var (time, z) in pk) { mw.Write(time); mw.Write(0f); mw.Write(0f); mw.Write(z); }
                mw.Write(0u);                                   // no scale keys
                dataList.Add(mms.ToArray());
                continue;
            }
            var keys = new List<(float, float)> { (0f, 1f) };
            if (blinkOff > 0)
            {
                // on for t, half a second to shrink, off, half a second to grow back; again until the loop starts over
                float off = Math.Max(1, blinkOff), q = Math.Min(0.5f, t / 2), per = (float)Math.Round(t + off);
                for (float b0 = 0; b0 + per <= end + 0.01f; b0 += per)
                    keys.AddRange(new[] { (b0 + t - q, 1f), (b0 + t, gone), (b0 + per - q, gone), (b0 + per, 1f) });
            }
            else
            {
                float fade = Math.Min(4, t);
                if (fade < t) keys.Add((t - fade, 1f));
                keys.Add((t, gone));
            }
            var dw = W(out var dms);
            dw.Write(0u); // no rotation keys
            dw.Write(0u); // no translation keys
            dw.Write((uint)keys.Count); dw.Write(2u);
            foreach (var (time, v) in keys) { dw.Write(time); dw.Write(v); dw.Write(0f); dw.Write(0f); }
            dataList.Add(dms.ToArray());
        }
        // Block order matters: the stash view crashed when the data came before the blocks using it (manager last).
        // BobbleBanner's order, each block before the ones it points at (in-game round 6, 2026-11-06):
        // BGED, manager, controller, sequence, interpolators, data, text keys, palette.
        int bged = f.Blocks.Count, manager = bged + 1, mtc = bged + 2, seq = bged + 3;
        var interps = Enumerable.Range(seq + 1, targets.Count).ToList();
        int data = seq + 1 + targets.Count, textKeys = data + targets.Count, palette = textKeys + 1;
        MemoryStream ms; BinaryWriter w;
        var interpBytes = new List<byte[]>();
        foreach (var _ in targets)
        {
            w = W(out ms);
            w.Write(0f); w.Write(0f); w.Write(0f); w.Write(1f); w.Write(0f); w.Write(0f); w.Write(0f); w.Write(1f); w.Write(data + interpBytes.Count);
            interpBytes.Add(ms.ToArray());
        }
        w = W(out ms);
        w.Write(-1); w.Write(2u); w.Write(0f); w.Write(f.AddString("start")); w.Write(end); w.Write(f.AddString("end"));
        var textKeyBytes = ms.ToArray();
        w = W(out ms);
        w.Write(f.AddString("AutoPlay")); w.Write((uint)targets.Count); w.Write(1u);
        int ctlType = f.AddString("NiTransformController");
        for (int i = 0; i < targets.Count; i++)
        {
            w.Write(interps[i]); w.Write(-1); w.Write((byte)0);
            w.Write(f.AddString(targets[i].Name)); w.Write(-1); w.Write(ctlType); w.Write(-1); w.Write(-1);
        }
        w.Write(1f); w.Write(textKeys); w.Write(blink ? 0u : 2u); w.Write(1f); w.Write(0f); w.Write(end); w.Write(manager); // cycle LOOP / CLAMP
        w.Write(BitConverter.ToInt32(f.Blocks[0].Data, 0)); w.Write((ushort)0);
        var seqBytes = ms.ToArray();
        w = W(out ms);
        w.Write(-1); w.Write((ushort)(blink ? 0x68 : 0x6C)); w.Write(1f); w.Write(0f); w.Write(float.MaxValue); w.Write(-float.MaxValue); w.Write(0);
        w.Write((ushort)targets.Count); foreach (var tg in targets) w.Write(tg.Node);
        var mtcBytes = ms.ToArray();
        w = W(out ms);
        w.Write(mtc); w.Write((ushort)0x4C); w.Write(1f); w.Write(0f); w.Write(float.MaxValue); w.Write(-float.MaxValue); w.Write(0);
        w.Write((byte)0); w.Write(1u); w.Write(seq); w.Write(palette);
        var managerBytes = ms.ToArray();
        w = W(out ms);
        w.Write(0); w.Write((uint)targets.Count);
        foreach (var tg in targets) { w.Write(tg.Name.Length); w.Write(Encoding.ASCII.GetBytes(tg.Name)); w.Write(tg.Node); }
        var paletteBytes = ms.ToArray();
        w = W(out ms);
        w.Write(f.AddString("BGED")); w.Write(f.AddString(@"GenericBehaviors\Autoplay\Autoplay.hkx")); w.Write((byte)0);
        if (f.Blocks.Count != bged) throw new InvalidOperationException("hide timer: block indices shifted");
        f.Add("BSBehaviorGraphExtraData", ms.ToArray());
        f.Add("NiControllerManager", managerBytes);
        f.Add("NiMultiTargetTransformController", mtcBytes);
        f.Add("NiControllerSequence", seqBytes);
        foreach (var ib in interpBytes) f.Add("NiTransformInterpolator", ib);
        foreach (var db in dataList) f.Add("NiTransformData", db);
        f.Add("NiTextKeyExtraData", textKeyBytes);
        f.Add("NiDefaultAVObjectPalette", paletteBytes);
        if (!f.Blocks.Any(b => b.Type == "BSXFlags"))
        {
            w = W(out ms); w.Write(f.AddString("BSX")); w.Write(0);
            AddRootExtra(f, f.Add("BSXFlags", ms.ToArray()));
        }
        AddRootExtra(f, bged);
        OrBsx(f, 0x1); // Animated
        // Animated + Articulated (bobbleheads: 0xC2) crashed the game the moment the item was shown in the stash
        // (2026-11-06). BobbleBanner turns the same bobbleheads into 0x0B: Dynamic and Articulated off, Complex on.
        for (int k = 0; k < f.Blocks.Count; k++)
            if (f.TypeOf(k) == "BSXFlags" && (BitConverter.ToInt32(f.Blocks[k].Data, 4) & 0x80) != 0)
            {
                var b = (byte[])f.Blocks[k].Data.Clone();
                Put(b, 4, BitConverter.ToInt32(b, 4) & ~0xC0 | 0x8);
                f.Blocks[k] = ("BSXFlags", b);
            }
        var rb =(byte[])f.Blocks[0].Data.Clone();
        Put(rb, 8 + 4 * BitConverter.ToInt32(rb, 4), manager);
        f.Blocks[0] = (f.Blocks[0].Type, rb);
    }

    /// <summary>Reveal test: shown this many seconds after the model loads.</summary>
    const float RevealAt = 1;
    /// <summary>A node transform for something hidden until a timer shows it (scale 0.001).</summary>
    static readonly float[] Hidden = { 0.001f, 0, 0, 0, 0, 0.001f, 0, 0, 0, 0, 0.001f, 0 };

    static float[] Moved(float x, float y) => new float[] { 1, 0, 0, x, 0, 1, 0, y, 0, 0, 1, 0 };

    /// <summary>Red, yellow, green, cyan, blue, magenta and back, 1 s each (linear).</summary>
    static readonly (float T, (float R, float G, float B) C)[] Rainbow =
    {
        (0, (1, 0, 0)), (1, (1, 1, 0)), (2, (0, 1, 0)), (3, (0, 1, 1)), (4, (0, 0, 1)), (5, (1, 0, 1)), (6, (1, 0, 0)),
    };

    /// <summary>Time controller head: next, flags (active + compute scaled time, loop), frequency, phase, start, stop, target.</summary>
    static void TimeController(BinaryWriter w, int target, float stop)
    {
        w.Write(-1); w.Write((ushort)0x48); w.Write(1f); w.Write(0f); w.Write(0f); w.Write(stop); w.Write(target);
    }

    /// <summary>Hooks a new controller onto a block: its controller slot when empty, else the end of its chain (the new
    /// controller is always the later block, so each block still comes before the ones it points at).</summary>
    static void Chain(NifFile f, int target, int ctl)
    {
        var tb = (byte[])f.Blocks[target].Data.Clone();
        int at = 8 + 4 * BitConverter.ToInt32(tb, 4);
        int cur = BitConverter.ToInt32(tb, at);
        if (cur < 0) { Put(tb, at, ctl); f.Blocks[target] = (f.Blocks[target].Type, tb); return; }
        while (BitConverter.ToInt32(f.Blocks[cur].Data, 0) is int next && next >= 0) cur = next;
        var cb = (byte[])f.Blocks[cur].Data.Clone();
        Put(cb, 0, ctl);
        f.Blocks[cur] = (f.Blocks[cur].Type, cb);
    }

    /// <summary>A looping BSEffectShaderPropertyFloatController (0 = emissive multiple / colour strength, 5 = alpha,
    /// 13 = V offset in FO76 - 11 U offset, 14 V scale; the old 6-9 numbering is ignored), linear keys.</summary>
    static void AddFloatController(NifFile f, int shader, uint variable, (float T, float V)[] keys)
    {
        int ctl = f.Blocks.Count;
        var ms = new MemoryStream(); var w = new BinaryWriter(ms);
        TimeController(w, shader, keys[^1].T); w.Write(ctl + 1); w.Write(variable);
        f.Add("BSEffectShaderPropertyFloatController", ms.ToArray());
        ms = new MemoryStream(); w = new BinaryWriter(ms);
        w.Write(keys[0].V); w.Write(ctl + 2);
        f.Add("NiFloatInterpolator", ms.ToArray());
        ms = new MemoryStream(); w = new BinaryWriter(ms);
        w.Write((uint)keys.Length); w.Write(1u);
        foreach (var (t, v) in keys) { w.Write(t); w.Write(v); }
        f.Add("NiFloatData", ms.ToArray());
        Chain(f, shader, ctl);
    }

    /// <summary>A looping BSEffectShaderPropertyColorController on the emissive (base) colour, linear keys.</summary>
    static void AddColorController(NifFile f, int shader, (float T, (float R, float G, float B) C)[] keys)
    {
        int ctl = f.Blocks.Count;
        var ms = new MemoryStream(); var w = new BinaryWriter(ms);
        TimeController(w, shader, keys[^1].T); w.Write(ctl + 1); w.Write(0u);
        f.Add("BSEffectShaderPropertyColorController", ms.ToArray());
        ms = new MemoryStream(); w = new BinaryWriter(ms);
        // value left unset (FLT_MAX, as the game's own standalone colour controllers - the armor workbench flames):
        // a set value showed a fixed colour in game - the paper bag stayed white (user, 2026-11-10)
        w.Write(float.MaxValue); w.Write(float.MaxValue); w.Write(float.MaxValue); w.Write(ctl + 2);
        f.Add("NiPoint3Interpolator", ms.ToArray());
        ms = new MemoryStream(); w = new BinaryWriter(ms);
        w.Write((uint)keys.Length); w.Write(1u);
        foreach (var (t, c) in keys) { w.Write(t); w.Write(c.R); w.Write(c.G); w.Write(c.B); }
        f.Add("NiPosData", ms.ToArray());
        Chain(f, shader, ctl);
    }

    /// <summary>A looping NiTransformController on a node: one turn round z every 4 s, and / or up and down by
    /// <paramref name="bob"/> units twice in that time.</summary>
    static void AddMoveController(NifFile f, int node, bool spin, float bob, bool alongY = false)
    {
        const float P = 4f;
        int ctl = f.Blocks.Count;
        var ms = new MemoryStream(); var w = new BinaryWriter(ms);
        TimeController(w, node, P); w.Write(ctl + 1);
        f.Add("NiTransformController", ms.ToArray());
        ms = new MemoryStream(); w = new BinaryWriter(ms);
        w.Write(0f); w.Write(0f); w.Write(0f); w.Write(1f); w.Write(0f); w.Write(0f); w.Write(0f); w.Write(1f); w.Write(ctl + 2);
        f.Add("NiTransformInterpolator", ms.ToArray());
        ms = new MemoryStream(); w = new BinaryWriter(ms);
        if (spin)
        {
            // quarter turns (slerp between keys less than half a turn apart is exact)
            w.Write(5u); w.Write(1u);
            for (int k = 0; k <= 4; k++) { float a = k * MathF.PI / 4; w.Write(k * P / 4); w.Write(MathF.Cos(a)); w.Write(0f); w.Write(0f); w.Write(MathF.Sin(a)); }
        }
        else w.Write(0u);
        if (bob > 0)
        {
            const int n = 17;
            w.Write((uint)n); w.Write(1u);
            for (int k = 0; k < n; k++) { float t = k * P / (n - 1); float d = bob * MathF.Sin(t / P * 4 * MathF.PI); w.Write(t); w.Write(0f); w.Write(alongY ? d : 0f); w.Write(alongY ? 0f : d); }
        }
        else w.Write(0u);
        w.Write(0u); // no scale keys
        f.Add("NiTransformData", ms.ToArray());
        Chain(f, node, ctl);
    }

    /// <summary>Sonar ping: one ring runs from the item out to the range every PingPeriod s.</summary>
    public const float PingPeriod = 3.5f;

    /// <summary>The ping disc from <paramref name="r0"/> (the item's edge) to <paramref name="r1"/>, flat, both sides. V runs
    /// 1 at the inside to 0 at the rim, as the beam's V runs bottom to top, so the texture flows out the way the beam's flows
    /// up; brighter inside (vertex grey), fading towards the rim.</summary>
    static byte[] PingDisc(int name, int shader, int alpha, float r0, float r1, (float X, float Y, float Z) at)
    {
        const int seg = 72, rings = 16;
        var v = new List<Vert>();
        var t = new List<(int, int, int)>();
        for (int i = 0; i <= rings; i++)
        {
            float f = (float)i / rings, r = r0 + (r1 - r0) * f;
            byte k = (byte)Math.Round(255 * (1 - 0.8f * f));
            for (int j = 0; j <= seg; j++)
            {
                float b = j * 2 * MathF.PI / seg;
                v.Add(new Vert((r * MathF.Cos(b), r * MathF.Sin(b), 0), ((float)j / seg, 1 - f), (0, 0, 1), (1, 0, 0), (0, 1, 0), new[] { k, k, k, (byte)255 }));
            }
        }
        for (int i = 0; i < rings; i++)
            for (int j = 0; j < seg; j++)
            {
                int p = i * (seg + 1) + j, q = p + seg + 1;
                t.Add((p, q, q + 1)); t.Add((p, q + 1, p + 1));
            }
        return Pack(name, shader, alpha, v, TwoSided(t), 0, 1, r1, at);
    }

    /// <summary>BSXFlags Animated (+ NeedsTransformUpdates for moving nodes), added when missing; Articulated models get
    /// the timer's stash-safe flags (Animated + Articulated crashed the stash view).</summary>
    static void MarkAnimated(NifFile f, bool moving)
    {
        if (!f.Blocks.Any(b => b.Type == "BSXFlags"))
        {
            var ms = new MemoryStream(); var w = new BinaryWriter(ms);
            w.Write(f.AddString("BSX")); w.Write(0);
            AddRootExtra(f, f.Add("BSXFlags", ms.ToArray()));
        }
        OrBsx(f, moving ? 0x101 : 0x1);
        for (int k = 0; k < f.Blocks.Count; k++)
            if (f.TypeOf(k) == "BSXFlags" && (BitConverter.ToInt32(f.Blocks[k].Data, 4) & 0x80) != 0)
            {
                var b = (byte[])f.Blocks[k].Data.Clone();
                Put(b, 4, BitConverter.ToInt32(b, 4) & ~0xC0 | 0x8);
                f.Blocks[k] = ("BSXFlags", b);
            }
    }

    static void AddRootExtra(NifFile f, int extra)
    {
        var (t, b) = f.Blocks[0];
        int n = BitConverter.ToInt32(b, 4), end = 8 + 4 * n;
        var nb = new List<byte>(b[..4]);
        nb.AddRange(BitConverter.GetBytes(n + 1));
        nb.AddRange(b[8..end]);
        nb.AddRange(BitConverter.GetBytes(extra));
        nb.AddRange(b[end..]);
        f.Blocks[0] = (t, nb.ToArray());
    }

    /// <summary>The icon pushed out into a slab (like a cookie cutter): front and back faces from the filled cells of
    /// the mask (merged per row), walls where filled meets empty (merged runs). Upright in the XZ plane, half a
    /// side thick. Walls get darker vertex colours so the shape reads as 3D. Both windings (seen from any side).</summary>
    static byte[] Icon3DShape(int name, int shader, int alpha, bool[,] m, float s, (float X, float Y, float Z) at)
    {
        int n = m.GetLength(0);
        float cell = 2 * s / n, t = s * 0.25f;
        float X(int c) => -s + c * cell;
        float Z(int r) => s - r * cell;
        bool F(int r, int c) => r >= 0 && c >= 0 && r < n && c < n && m[r, c];
        var verts = new List<Vert>();
        var tris = new List<(int, int, int)>();
        void Quad((float, float, float) a, (float, float, float) b, (float, float, float) c, (float, float, float) d, (double, double, double) nrm, byte shade)
        {
            int i = verts.Count;
            var tan = Math.Abs(nrm.Item3) > 0.5 ? (1.0, 0.0, 0.0) : (0.0, 0.0, 1.0);
            var bit = (nrm.Item2 * tan.Item3 - nrm.Item3 * tan.Item2, nrm.Item3 * tan.Item1 - nrm.Item1 * tan.Item3, nrm.Item1 * tan.Item2 - nrm.Item2 * tan.Item1);
            foreach (var p in new[] { a, b, c, d }) verts.Add(new Vert(p, (0f, 0f), nrm, tan, bit, new byte[] { shade, shade, shade, 255 }));
            tris.AddRange(new[] { (i, i + 1, i + 2), (i, i + 2, i + 3), (i, i + 2, i + 1), (i, i + 3, i + 2) });
        }
        // front and back: one quad per run of filled cells in a row
        for (int r = 0; r < n; r++)
            for (int c = 0; c < n; c++)
            {
                if (!F(r, c) || F(r, c - 1)) continue;
                int e = c; while (F(r, e + 1)) e++;
                float x0 = X(c), x1 = X(e + 1), z0 = Z(r + 1), z1 = Z(r);
                Quad((x0, -t, z0), (x1, -t, z0), (x1, -t, z1), (x0, -t, z1), (0, -1, 0), 255);
                Quad((x0, t, z0), (x1, t, z0), (x1, t, z1), (x0, t, z1), (0, 1, 0), 255);
            }
        // top / bottom walls: runs along a row where the row above / below is empty
        for (int r = 0; r < n; r++)
            foreach (var (dr, z, shade, nz) in new[] { (-1, Z(r), (byte)200, 1.0), (1, Z(r + 1), (byte)110, -1.0) })
                for (int c = 0; c < n; c++)
                {
                    bool edge(int cc) => F(r, cc) && !F(r + dr, cc);
                    if (!edge(c) || edge(c - 1)) continue;
                    int e = c; while (edge(e + 1)) e++;
                    Quad((X(c), -t, z), (X(e + 1), -t, z), (X(e + 1), t, z), (X(c), t, z), (0, 0, nz), shade);
                }
        // left / right walls: runs down a column where the cell beside is empty
        for (int c = 0; c < n; c++)
            foreach (var (dc, x, nx) in new[] { (-1, X(c), -1.0), (1, X(c + 1), 1.0) })
                for (int r = 0; r < n; r++)
                {
                    bool edge(int rr) => F(rr, c) && !F(rr, c + dc);
                    if (!edge(r) || edge(r - 1)) continue;
                    int e = r; while (edge(e + 1)) e++;
                    Quad((x, -t, Z(e + 1)), (x, t, Z(e + 1)), (x, t, Z(r)), (x, -t, Z(r)), (nx, 0, 0), 150);
                }
        if (verts.Count > 65000) throw new InvalidDataException("3D icon too detailed");
        return Pack(name, shader, alpha, verts, tris, -s, s, s, at);
    }

    /// <summary>A 3D model icon scaled so it is 2 x size tall (like the 3D icon), standing at <paramref name="at"/>.</summary>
    static byte[] ModelShape(int name, int shader, int alpha, Mesh m, float size, (float X, float Y, float Z) at)
    {
        if (m.V.Count > 65000) throw new InvalidDataException("3D model too detailed");
        var verts = new List<Vert>(m.V.Count);
        float half = 0, top = 0;
        foreach (var v in m.V)
        {
            var n = Vector3.Normalize(v.N);
            var t = Vector3.Normalize(Vector3.Cross(Math.Abs(n.Z) < 0.9f ? Vector3.UnitZ : Vector3.UnitX, n));
            var b = Vector3.Cross(n, t);
            var p = v.P * size;
            half = Math.Max(half, Math.Max(Math.Abs(p.X), Math.Abs(p.Y)));
            top = Math.Max(top, p.Z);
            verts.Add(new Vert((p.X, p.Y, p.Z), (v.U, v.V), (n.X, n.Y, n.Z), (t.X, t.Y, t.Z), (b.X, b.Y, b.Z),
                               new[] { v.C.R, v.C.G, v.C.B, (byte)255 }));
        }
        return Pack(name, shader, alpha, verts, m.T, 0, top, half, at);
    }

    /// <summary>Box (centre, half extents) of a shape's vertices; null if it has none stored in the shape.</summary>
    static (float, float, float, float, float, float)? VertexBox(byte[] b)
    {
        int q = NifFile.ShapeRefs(b) + 12;
        ulong desc = BitConverter.ToUInt64(b, q); q += 8;
        q += 4; // triangles
        int count = BitConverter.ToUInt16(b, q); q += 2;
        int size = BitConverter.ToInt32(b, q); q += 4;
        int stride = (int)(desc & 0xF) * 4;
        if (size == 0 || stride == 0 || count == 0 || q + count * stride > b.Length) return null;
        bool full = ((desc >> 44) & 0x400) != 0;
        float x0 = float.MaxValue, y0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue, z1 = float.MinValue;
        for (int v = 0; v < count; v++)
        {
            int p = q + v * stride;
            float x, y, z;
            if (full) { x = BitConverter.ToSingle(b, p); y = BitConverter.ToSingle(b, p + 4); z = BitConverter.ToSingle(b, p + 8); }
            else { x = (float)BitConverter.UInt16BitsToHalf(BitConverter.ToUInt16(b, p)); y = (float)BitConverter.UInt16BitsToHalf(BitConverter.ToUInt16(b, p + 2)); z = (float)BitConverter.UInt16BitsToHalf(BitConverter.ToUInt16(b, p + 4)); }
            if (!float.IsFinite(x + y + z)) continue;
            x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y); z0 = Math.Min(z0, z); z1 = Math.Max(z1, z);
        }
        if (x0 > x1) return null;
        return ((x0 + x1) / 2, (y0 + y1) / 2, (z0 + z1) / 2, (x1 - x0) / 2, (y1 - y0) / 2, (z1 - z0) / 2);
    }

    static void MarkSubtree(NifFile f, int n, HashSet<int> set)
    {
        if (n < 0 || n >= f.Blocks.Count || !set.Add(n)) return;
        if (f.IsNode(n)) foreach (var k in f.Children(n)) MarkSubtree(f, k, set);
    }

    static void Put(byte[] b, int offset, int value) => BitConverter.TryWriteBytes(b.AsSpan(offset), value);

    /// <summary>FO76 BSEffectShaderProperty with a material file: name (= material path), no extra data, no controller.</summary>
    static byte[] EffectShader(int materialString)
    {
        var b = new byte[12];
        Put(b, 0, materialString); Put(b, 4, 0); Put(b, 8, -1);
        return b;
    }

    /// <summary>Additive blending (src alpha, one), threshold 128 - as in the tested beacons. With
    /// <paramref name="test"/>, also alpha test (bit 0x200, pass when greater than the threshold).</summary>
    static byte[] AlphaAdditive(bool test = false, byte threshold = 0x80)
    {
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write(-1); w.Write(0u); w.Write(-1); w.Write((ushort)(test ? 0x120D : 0x100D)); w.Write(threshold);
        return ms.ToArray();
    }

    static byte NormalByte(double x) => (byte)Math.Clamp((int)Math.Round((x + 1.0) * 127.5), 0, 255);

    record struct Vert((float X, float Y, float Z) P, (float U, float V) Uv, (double, double, double) N, (double, double, double) T, (double, double, double) B, byte[] Col);

    /// <summary>Three crossed vertical quads (both sides), bottom at 0, top at <paramref name="height"/>,
    /// fading to 35% at the top. Same geometry as the Spooky Scorched Beacons beam (kept for the self-test).</summary>
    public static byte[] BeamShape(int name, int shader, int alpha, float height, float halfWidth, float z0 = 0, int planes = 3, float topAlpha = 0.35f)
    {
        var verts = new List<Vert>();
        var tris = new List<(int, int, int)>();
        byte ta = (byte)Math.Round(255 * topAlpha);
        for (int k = 0; k < planes; k++)
        {
            double ang = Math.PI * k / planes, ux = Math.Cos(ang), uy = Math.Sin(ang);
            float W = halfWidth;
            var corners = new[] { ((float)(-ux * W), (float)(-uy * W), z0), ((float)(ux * W), (float)(uy * W), z0), ((float)(ux * W), (float)(uy * W), height), ((float)(-ux * W), (float)(-uy * W), height) };
            var uvs = new[] { (0f, 1f), (1f, 1f), (1f, 0f), (0f, 0f) };
            var alphas = new byte[] { 255, 255, ta, ta };
            int b0 = verts.Count;
            for (int c = 0; c < 4; c++)
                verts.Add(new Vert(corners[c], uvs[c], (-uy, ux, 0.0), (ux, uy, 0.0), (0.0, 0.0, 1.0), new byte[] { 255, 255, 255, alphas[c] }));
            tris.AddRange(new[] { (b0, b0 + 1, b0 + 2), (b0, b0 + 2, b0 + 3), (b0, b0 + 2, b0 + 1), (b0, b0 + 3, b0 + 2) });
        }
        return Pack(name, shader, alpha, verts, tris, z0, height, halfWidth);
    }

    /// <summary>A round beam: a soft outer tube plus a thinner inner core (both two-sided, radial normals).
    /// The beam material's falloff fades surfaces seen edge-on, so the tube reads as a soft glowing column from
    /// every angle - no visible planes/X like the crossed quads. Fades to <paramref name="topAlpha"/> at the top.</summary>
    public static byte[] TubeShape(int name, int shader, int alpha, float height, float radius, (float X, float Y, float Z) at = default,
                                   float z0 = 0, int sides = 16, float topAlpha = 0.25f)
    {
        var verts = new List<Vert>();
        var tris = new List<(int, int, int)>();
        byte ta = (byte)Math.Round(255 * topAlpha);
        void Tube(float r, byte bottomAlpha)
        {
            int b0 = verts.Count;
            for (int j = 0; j <= sides; j++)
            {
                double a = 2 * Math.PI * j / sides, cx = Math.Cos(a), cy = Math.Sin(a);
                float u = (float)j / sides;
                var n = (cx, cy, 0.0);
                var t = (-cy, cx, 0.0);
                var up = (0.0, 0.0, 1.0);
                verts.Add(new Vert(((float)(cx * r), (float)(cy * r), z0), (u, 1f), n, t, up, new byte[] { 255, 255, 255, bottomAlpha }));
                verts.Add(new Vert(((float)(cx * r), (float)(cy * r), height), (u, 0f), n, t, up, new byte[] { 255, 255, 255, (byte)(bottomAlpha * ta / 255) }));
            }
            for (int j = 0; j < sides; j++)
            {
                int v0 = b0 + 2 * j, v1 = v0 + 1, v2 = v0 + 2, v3 = v0 + 3;
                // both windings: the far side of the tube shows through the near side
                tris.AddRange(new[] { (v0, v2, v3), (v0, v3, v1), (v0, v3, v2), (v0, v1, v3) });
            }
        }
        Tube(radius, 200);
        Tube(radius * 0.35f, 255);
        return Pack(name, shader, alpha, verts, tris, z0, height, radius, at);
    }

    /// <summary>Gap between the item's top and the arrow's tip, and the arrow's height, for a given width (radius).</summary>
    public static (float Gap, float Height) ArrowSize(float width) { float r = ArrowRadius(width); return (8, 5 * r); }
    static float ArrowRadius(float width) => Math.Max(6f, width * 2.5f);

    /// <summary>A solid arrow pointing down: a cone (tip at the bottom, just above the item) under a round shaft. Shaded
    /// through vertex colours (lit from above) for the 3D-icon material, so it reads as a solid shape.</summary>
    static byte[] ArrowShape(int name, int shader, int alpha, float width, (float X, float Y, float Z) at, int sides = 20)
    {
        float r = ArrowRadius(width), shaft = r * 0.4f;
        var (gap, height) = ArrowSize(width);
        float tip = gap, headTop = gap + 2 * r, top = gap + height;
        var verts = new List<Vert>();
        var tris = new List<(int, int, int)>();
        byte Shade(double nx, double ny, double nz)
        {
            double l = Math.Max(0, nx * -0.4 + ny * -0.3 + nz * 0.87); // light from above, a little from the side
            return (byte)Math.Clamp(110 + 145 * l, 0, 255);
        }
        void V((float, float, float) p, (double, double, double) n)
        {
            var t = Math.Abs(n.Item3) > 0.9 ? (1.0, 0.0, 0.0) : (-n.Item2, n.Item1, 0.0);
            var b = (n.Item2 * t.Item3 - n.Item3 * t.Item2, n.Item3 * t.Item1 - n.Item1 * t.Item3, n.Item1 * t.Item2 - n.Item2 * t.Item1);
            byte s = Shade(n.Item1, n.Item2, n.Item3);
            verts.Add(new Vert(p, (0f, 0f), n, t, b, new byte[] { s, s, s, 255 }));
        }
        double slope = r / (2.0 * r); // the cone's side normal tilts by its radius / length
        for (int j = 0; j < sides; j++)
        {
            double a0 = 2 * Math.PI * j / sides, a1 = 2 * Math.PI * (j + 1) / sides, am = (a0 + a1) / 2;
            float c0 = (float)Math.Cos(a0), s0 = (float)Math.Sin(a0), c1 = (float)Math.Cos(a1), s1 = (float)Math.Sin(a1);
            int i = verts.Count;
            // cone side: tip, two base corners
            var cn = (Math.Cos(am), Math.Sin(am), -slope);
            double cl = Math.Sqrt(cn.Item1 * cn.Item1 + cn.Item2 * cn.Item2 + cn.Item3 * cn.Item3);
            cn = (cn.Item1 / cl, cn.Item2 / cl, cn.Item3 / cl);
            V((0, 0, tip), cn); V((c0 * r, s0 * r, headTop), cn); V((c1 * r, s1 * r, headTop), cn);
            tris.Add((i, i + 2, i + 1));
            // the head's flat top (ring around the shaft) and the shaft's side and top cap
            i = verts.Count;
            V((c0 * r, s0 * r, headTop), (0, 0, 1)); V((c1 * r, s1 * r, headTop), (0, 0, 1)); V((c1 * shaft, s1 * shaft, headTop), (0, 0, 1)); V((c0 * shaft, s0 * shaft, headTop), (0, 0, 1));
            tris.AddRange(new[] { (i, i + 1, i + 2), (i, i + 2, i + 3) });
            i = verts.Count;
            var sn = (Math.Cos(am), Math.Sin(am), 0.0);
            V((c0 * shaft, s0 * shaft, headTop), sn); V((c1 * shaft, s1 * shaft, headTop), sn); V((c1 * shaft, s1 * shaft, top), sn); V((c0 * shaft, s0 * shaft, top), sn);
            tris.AddRange(new[] { (i, i + 1, i + 2), (i, i + 2, i + 3) });
            i = verts.Count;
            V((0, 0, top), (0, 0, 1)); V((c0 * shaft, s0 * shaft, top), (0, 0, 1)); V((c1 * shaft, s1 * shaft, top), (0, 0, 1));
            tris.Add((i, i + 1, i + 2));
        }
        // both windings: seen from any side even where the material culls back faces
        int n = tris.Count;
        for (int k = 0; k < n; k++) tris.Add((tris[k].Item1, tris[k].Item3, tris[k].Item2));
        return Pack(name, shader, alpha, verts, tris, tip, top, r, at);
    }

    /// <summary>Dev (--drawbox, raid stage 3 generator test): a see-through box lo..hi (units, in the parent node's frame)
    /// under <paramref name="parentNode"/> (null = the root),
    /// both sides of each face, grey level <paramref name="k"/> (additive: brighter = more visible).</summary>
    /// <summary>Grey level of a drawn hit box (additive: brighter = more visible; 90 was "too bright" in game, 30 right).</summary>
    const byte BoxGrey = 30;

    /// <summary>The first node named <paramref name="name"/>, or -1.</summary>
    static int NodeNamed(NifFile f, string name) => Enumerable.Range(0, f.Blocks.Count).FirstOrDefault(i => f.IsNode(i) &&
        BitConverter.ToInt32(f.Blocks[i].Data, 0) is int s && s >= 0 && s < f.Strings.Count && f.Strings[s] == name, -1);

    /// <summary>A see-through box lo..hi (units, in its parent node's frame), both sides of each face, grey level k.</summary>
    static byte[] BoxShape(int name, int shader, int alpha, (float X, float Y, float Z) lo, (float X, float Y, float Z) hi, byte k)
    {
        var v = new List<Vert>();
        var t = new List<(int, int, int)>();
        float[] L = { lo.X, lo.Y, lo.Z }, H = { hi.X, hi.Y, hi.Z };
        for (int a = 0; a < 3; a++)
            for (int side = 0; side < 2; side++)
            {
                int b = (a + 1) % 3, c = (a + 2) % 3, i0 = v.Count;
                var n = new double[3]; n[a] = side == 0 ? -1 : 1;
                foreach (var (sb, sc) in new[] { (0, 0), (1, 0), (1, 1), (0, 1) })
                {
                    var p = new float[3];
                    p[a] = side == 0 ? L[a] : H[a]; p[b] = sb == 0 ? L[b] : H[b]; p[c] = sc == 0 ? L[c] : H[c];
                    v.Add(ZoneVert(p[0], p[1], p[2], (n[0], n[1], n[2]), k));
                }
                t.Add((i0, i0 + 1, i0 + 2)); t.Add((i0, i0 + 2, i0 + 3));
            }
        float wide = new[] { lo.X, lo.Y, hi.X, hi.Y }.Max(MathF.Abs);
        return Pack(name, shader, alpha, v, TwoSided(t), lo.Z, hi.Z, wide);
    }

    /// <summary>Dev (--drawbox, raid stage 3 generator test): a see-through box lo..hi (units, in the parent node's frame)
    /// under <paramref name="parentNode"/> (null = the root), grey level <paramref name="k"/>.</summary>
    public static byte[] DrawBox(byte[] src, (float X, float Y, float Z) lo, (float X, float Y, float Z) hi, string material, byte k,
                                 string? parentNode = null)
    {
        var f = NifFile.Parse(src);
        int parent = parentNode == null ? 0 : NodeNamed(f, parentNode);
        if (parent < 0) throw new ArgumentException("no node " + parentNode);
        int shader = f.Add("BSEffectShaderProperty", EffectShader(f.AddString(material)));
        int alpha = f.Add("NiAlphaProperty", AlphaAdditive());
        f.AddChildren(parent, new[] { f.Add("BSTriShape", BoxShape(f.AddString("ESPMakerHitArea"), shader, alpha, lo, hi, k)) });
        return f.Write();
    }

    static byte[] Pack(int name, int shader, int alpha, List<Vert> verts, List<(int, int, int)> tris, float z0, float height, float halfWidth,
                       (float X, float Y, float Z) at = default)
    {
        var data = new MemoryStream();
        var dw = new BinaryWriter(data);
        foreach (var (p, uv, n, t, bt, col) in verts)
        {
            dw.Write((Half)p.X); dw.Write((Half)p.Y); dw.Write((Half)p.Z); dw.Write((Half)bt.Item1);
            dw.Write((Half)uv.U); dw.Write((Half)uv.V);
            dw.Write(new[] { NormalByte(n.Item1), NormalByte(n.Item2), NormalByte(n.Item3), NormalByte(bt.Item2) });
            dw.Write(new[] { NormalByte(t.Item1), NormalByte(t.Item2), NormalByte(t.Item3), NormalByte(bt.Item3) });
            dw.Write(col);
        }
        foreach (var (a, b, c) in tris) { dw.Write((ushort)a); dw.Write((ushort)b); dw.Write((ushort)c); }
        var vdata = data.ToArray();

        float hb = (height - z0) / 2;
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        // NiAVObject: name, 0 extra, no controller, flags 0x0E, transform (translation only), no collision
        w.Write(name); w.Write(0u); w.Write(-1); w.Write(0x0Eu);
        w.Write(at.X); w.Write(at.Y); w.Write(at.Z);
        foreach (var v in new float[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 }) w.Write(v);
        w.Write(1f); w.Write(-1);
        // bound sphere + box (centre, half extents)
        w.Write(0f); w.Write(0f); w.Write(z0 + hb); w.Write((float)Math.Sqrt(hb * hb + halfWidth * halfWidth));
        w.Write(0f); w.Write(0f); w.Write(z0 + hb); w.Write(halfWidth); w.Write(halfWidth); w.Write(hb);
        w.Write(-1); w.Write(shader); w.Write(alpha);
        w.Write(BeamVertexDesc);
        w.Write((uint)tris.Count); w.Write((ushort)verts.Count); w.Write((uint)vdata.Length);
        w.Write(vdata);
        return ms.ToArray();
    }
}
