using System.Text;

namespace ItemFinder;

/// <summary>Headless developer modes; results go to selftest\ next to the exe.</summary>
public static class SelfTest
{
    static string Dir => Directory.CreateDirectory(AppPaths.File("selftest")).FullName;

    static (GameData Game, GameIndex Index, List<Category> Cats) Load(Action<string> log)
    {
        var folder = GameData.FindGameFolder(Settings.Load().GameFolder) ?? throw new DirectoryNotFoundException("game not found");
        var game = GameData.Load(folder, new List<string>(), _ => { });
        var idx = GameIndex.Load(game, log);
        Loc.LoadNames(game, idx, Settings.Load().Language);
        bool Exists(string m) => game.Find(@"meshes\" + m) != null;
        return (game, idx, EventCatalog.BuildAll(idx, Exists, game.AllPaths));
    }

    /// <summary>--preview: pictures of entries (ids separated by |) as the Item look preview draws them, with the
    /// look from a setup file (or the category's), from three sides.</summary>
    static Dictionary<string, PreviewScene>? propModels;

    public static int Preview(string ids, string outDir, string? projectFile)
    {
        var sb = new StringBuilder();
        try
        {
            var (game, _, cats) = Load(s => { });
            var project = projectFile != null ? Json.Read<Project>(projectFile) ?? new Project() : new Project();
            project.Upgrade();
            Directory.CreateDirectory(outDir);
            foreach (var id in ids.Split('|'))
            {
                // "model:<path under meshes>" = a bare model with no look (dev: hit capsules, ESPM_HITBOX=1)
                bool raw = id.StartsWith("model:");
                var c = raw ? null : cats.First(c => c.Entries.Any(e => e.Id == id));
                var e = c?.Entries.First(e => e.Id == id);
                var st = e == null ? new Style() : project.StyleOf(e, c!);
                // dev: the hit-area layer on (ESPM_HIT=height,lean,radius in cm)
                if (Environment.GetEnvironmentVariable("ESPM_HIT")?.Split(',') is [var hh, var hl, var hr])
                    (st.HitHeight, st.HitLean, st.HitRadius) = (int.Parse(hh), int.Parse(hl), int.Parse(hr));
                if (int.TryParse(Environment.GetEnvironmentVariable("ESPM_HITSHAPE"), out var hs)) st.HitShape = hs;
                var model = e == null ? id[6..] : e.BeamModels?.FirstOrDefault() ?? e.Models[0];
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var scene = e == null ? ModelPreview.Load(game, model, st, true, false, true, false)
                    : e.Assembled ? ModelPreview.LoadAll(game, e.PreviewModels?.Where(m => project.ModelsOf(e).Contains(m.Split('#')[0])).ToList() ?? project.ModelsOf(e), st, e.NoIcon, e.Harvestable, true, project.KeepOtherMods, e.Skeleton, e.MaterialSwap, project.PartLooks.GetValueOrDefault(e.Id))
                    : ModelPreview.Load(game, model, st, e.NoIcon, e.Harvestable, true, project.KeepOtherMods, e.Name);
                if (Environment.GetEnvironmentVariable("ESPM_HITBOXFILE") is { Length: > 0 } hf) scene.Hitboxes = Hitbox.Read(File.ReadAllBytes(hf));
                foreach (var cap in scene.Hitboxes)
                    sb.AppendLine($"   hitbox {cap.Bone} (body {cap.Body}): a ({cap.A.X:0},{cap.A.Y:0},{cap.A.Z:0}) b ({cap.B.X:0},{cap.B.Y:0},{cap.B.Z:0}) r {cap.Radius:0}");
                sb.AppendLine($"{id}: {model} parts={scene.Parts.Count} ({string.Join(", ", scene.Parts.GroupBy(p => p.Kind).Select(g => $"{g.Key} {g.Count()}"))}) " +
                              $"textured={scene.Parts.Count(p => p.Tex != null)} box={scene.Min}..{scene.Max} load={sw.ElapsedMilliseconds}ms {scene.Note}");
                foreach (var p in scene.Parts.Where(p => p.Kind != PartKind.Glow))
                    sb.AppendLine($"   {p.Kind} {p.Name}: x {p.P.Where((_, i) => i % 3 == 0).DefaultIfEmpty().Min():0}..{p.P.Where((_, i) => i % 3 == 0).DefaultIfEmpty().Max():0}" +
                                  $" y {p.P.Where((_, i) => i % 3 == 1).DefaultIfEmpty().Min():0}..{p.P.Where((_, i) => i % 3 == 1).DefaultIfEmpty().Max():0}" +
                                  $" z {p.P.Where((_, i) => i % 3 == 2).DefaultIfEmpty().Min():0}..{p.P.Where((_, i) => i % 3 == 2).DefaultIfEmpty().Max():0}");
                var safe = string.Concat(id.Select(ch => char.IsLetterOrDigit(ch) ? ch : '_'));
                int k = 0;
                // dev: own camera turns (ESPM_YAWS=0,1.57,... radians, whole picture)
                var yaws = Environment.GetEnvironmentVariable("ESPM_YAWS") is { Length: > 0 } ys
                    ? ys.Split(',').Select(v => (float.Parse(v, System.Globalization.CultureInfo.InvariantCulture), true)).ToArray()
                    : new[] { (-0.9f, false), (1.6f, false), (-0.9f, true) };
                foreach (var (yaw, whole) in yaws)
                {
                    var (min, max) = whole ? (scene.AllMin, scene.AllMax) : (scene.Min, scene.Max);
                    float r = Math.Max(1f, 0.5f * MathF.Sqrt((max.X - min.X) * (max.X - min.X) + (max.Y - min.Y) * (max.Y - min.Y) + (max.Z - min.Z) * (max.Z - min.Z)));
                    sw.Restart();
                    float pitch = float.TryParse(Environment.GetEnvironmentVariable("ESPM_PITCH"), System.Globalization.NumberStyles.Float,
                                                 System.Globalization.CultureInfo.InvariantCulture, out var pv) ? pv : 0.35f; // dev: camera height
                    using var bmp = PreviewRenderer.Render(scene, st, 480, 480, yaw, pitch, ((min.X + max.X) / 2, (min.Y + max.Y) / 2, (min.Z + max.Z) / 2), r / MathF.Sin(18 * MathF.PI / 180));
                    sb.AppendLine($"   view {k}: {sw.ElapsedMilliseconds}ms");
                    bmp.Save(Path.Combine(outDir, $"{safe}_{k++}.png"));
                }
                // dev: animation frames for the mod page's GIFs (ESPM_FRAMES=n over ESPM_SECONDS, ESPM_WHOLE=1 frames beam + icons too)
                if (int.TryParse(Environment.GetEnvironmentVariable("ESPM_FRAMES"), out var frames) && frames > 0)
                {
                    float secs = float.TryParse(Environment.GetEnvironmentVariable("ESPM_SECONDS"), System.Globalization.NumberStyles.Float,
                                                System.Globalization.CultureInfo.InvariantCulture, out var s) ? s : 2f;
                    var (min, max) = Environment.GetEnvironmentVariable("ESPM_WHOLE") == "1" ? (scene.AllMin, scene.AllMax) : (scene.Min, scene.Max);
                    float r = Math.Max(1f, 0.5f * MathF.Sqrt((max.X - min.X) * (max.X - min.X) + (max.Y - min.Y) * (max.Y - min.Y) + (max.Z - min.Z) * (max.Z - min.Z)));
                    float Env(string n, float d) => float.TryParse(Environment.GetEnvironmentVariable(n), System.Globalization.NumberStyles.Float,
                                                                  System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : d;
                    float dist = r / MathF.Sin(18 * MathF.PI / 180) * Env("ESPM_ZOOM", 1); // ESPM_ZOOM > 1 = further away, ESPM_PITCH = camera angle
                    var (eye, look) = PreviewRenderer.Orbit(-0.9f, Env("ESPM_PITCH", 0.2f), ((min.X + max.X) / 2, (min.Y + max.Y) / 2, (min.Z + max.Z) / 2), dist);
                    for (int f = 0; f < frames; f++)
                    {
                        using var fb = PreviewRenderer.Render(scene, st, 480, 480, eye, look, 40, Math.Max(0.5f, dist * 0.005f), null, null, secs * f / frames);
                        fb.Save(Path.Combine(outDir, $"{safe}_a{f:000}.png"));
                    }
                }
                { // the size guide: grid + 1.8 m person, framed like the preview's
                    var (min, max) = (scene.Min, scene.Max);
                    float cx = (min.X + max.X) / 2, cy = (min.Y + max.Y) / 2, size = Math.Max(max.X - min.X, Math.Max(max.Y - min.Y, max.Z - min.Z));
                    float d = 0.5f * MathF.Sqrt((max.X - min.X) * (max.X - min.X) + (max.Y - min.Y) * (max.Y - min.Y)) + 35;
                    // the Add menu's game models, placed as the big view places them
                    var pm = propModels ??= ModelView.LoadPropModels(game);
                    var person = pm.GetValueOrDefault(ModelView.PropPerson) is { } pp ? ModelView.Stand(pp, cx + 0.78f * d, cy + 0.62f * d, min.Z, MathF.PI).ToArray()
                               : new[] { SizeGuide.PersonAt(cx + 0.78f * d, cy + 0.62f * d, min.Z) };
                    var g = new SizeGuide(min.Z, cx, cy, size < 42 ? 7 : 70, Math.Max(d + 60, size * 1.5f), true, person);
                    float z1 = Math.Max(max.Z, min.Z + 126), r = 0.5f * MathF.Sqrt(4 * (d + 25) * (d + 25) + (z1 - min.Z) * (z1 - min.Z));
                    using var bmp = PreviewRenderer.Render(scene, st, 480, 480, -0.9f, 0.35f, (cx + 0.39f * d, cy + 0.31f * d, (min.Z + z1) / 2), r / MathF.Sin(18 * MathF.PI / 180), g);
                    bmp.Save(Path.Combine(outDir, $"{safe}_guide.png"));
                    // a house beside it and walls around it (the person outside), seen from 30 m at eye height and from above
                    var walls = ModelView.WallsAround(pm, min, max);
                    float wd = walls == null ? d : Math.Max(d, (Math.Max(walls.Value.HalfX, walls.Value.HalfY) + 45) / 0.78f);
                    var house = pm.GetValueOrDefault(ModelView.PropHouse);
                    float hd = wd + (house == null ? 322 : MathF.Sqrt(MathF.Pow(Math.Max(-house.Min.X, house.Max.X), 2) + MathF.Pow(Math.Max(-house.Min.Y, house.Max.Y), 2))) + 10;
                    var all = new List<PreviewPart>();
                    if (house != null) all.AddRange(ModelView.Stand(house, cx - 0.78f * hd, cy - 0.62f * hd, min.Z)); else all.Add(SizeGuide.HouseAt(cx - 0.78f * hd, cy - 0.62f * hd, min.Z));
                    if (walls != null) all.AddRange(walls.Value.Parts); else all.Add(SizeGuide.ShedAround(min, max));
                    if (pm.GetValueOrDefault(ModelView.PropPerson) is { } pp2) all.AddRange(ModelView.Stand(pp2, cx + 0.78f * wd, cy + 0.62f * wd, min.Z, MathF.PI));
                    var props = new SizeGuide(min.Z, cx, cy, 70, 2800, true, all.ToArray());
                    var day = new RenderExtras { Sky = Sky.Day };
                    var eye = (cx + 2100 * MathF.Cos(-0.9f), cy + 2100 * MathF.Sin(-0.9f), min.Z + 112);
                    using var far = PreviewRenderer.Render(scene, st, 640, 400, eye, (cx - eye.Item1, cy - eye.Item2, 0), 50, 2, props, day);
                    far.Save(Path.Combine(outDir, $"{safe}_far.png"));
                    var mid = (cx - 0.39f * hd, cy - 0.31f * hd, min.Z + 150);
                    using var near = PreviewRenderer.Render(scene, st, 640, 400, -1.2f, 0.45f, mid, hd * 1.6f + 400, props, day);
                    near.Save(Path.Combine(outDir, $"{safe}_props.png"));
                    using var close = PreviewRenderer.Render(scene, st, 640, 400, -0.5f, 0.3f, (cx + 0.39f * wd, cy + 0.31f * wd, min.Z + 120), wd * 2.2f + 300, props, day);
                    close.Save(Path.Combine(outDir, $"{safe}_walls.png"));
                }
            }
        }
        catch (Exception ex) { sb.AppendLine("ERROR " + ex); }
        File.WriteAllText(Path.Combine(outDir, "preview.log"), sb.ToString());
        return 0;
    }

    /// <summary>--lookshot: opens the Item look window for an entry and saves a picture of it once the preview is drawn.</summary>
    /// <summary>Dev (raid stage 3 generator test): draws a see-through box (model units "x0,y0,z0,x1,y1,z1") into a nif
    /// and writes its material (look "#rrggbb,strength,grey 0-255[,parent node]") to bgemOut; prints the model's own shape boxes.</summary>
    public static int DrawBox(string inNif, string outNif, string bgemOut, string box, string look)
    {
        var b = box.Split(',').Select(x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        var l = look.Split(',');
        var folder = GameData.FindGameFolder(Settings.Load().GameFolder) ?? throw new DirectoryNotFoundException("game not found");
        var game = GameData.Load(folder, new List<string>(), _ => { });
        var tpl = game.Find(Materials.Template) ?? throw new FileNotFoundException(Materials.Template);
        var template = tpl.Archive.ReadFile(tpl);
        File.WriteAllBytes(bgemOut, Materials.Icon3D(template, Materials.Parse(l[0]), false,
            float.Parse(l[1], System.Globalization.CultureInfo.InvariantCulture)));
        var src = File.ReadAllBytes(inNif);
        var f = NifFile.Parse(src);
        var log = new StringBuilder();
        for (int i = 0; i < f.Blocks.Count; i++)
            if (f.IsShape(i)) log.AppendLine($"shape {i} box {NifFile.Box(f.Blocks[i].Data)}");
        File.WriteAllBytes(outNif, NifPatch.DrawBox(src, (b[0], b[1], b[2]), (b[3], b[4], b[5]),
            @"materials\itemfinder\gen3box.bgem", byte.Parse(l[2]), l.Length > 3 ? l[3] : null));
        log.AppendLine($"box {box} -> {outNif}");
        File.WriteAllText(outNif + ".log", log.ToString());
        return 0;
    }

    /// <summary>Dev: game files ('|' separated paths) copied out of the archives as they are (the winning copy).</summary>
    public static int Extract(string paths, string outDir)
    {
        var (game, _, _) = Load(s => { });
        Directory.CreateDirectory(outDir);
        foreach (var path in paths.Split('|'))
            if (game.Find(path) is { } e) File.WriteAllBytes(Path.Combine(outDir, Path.GetFileName(path)), e.Archive.ReadFile(e));
        return 0;
    }

    /// <summary>Dev: game textures to PNG (each pixel x 4 if small) with their size and alpha range in tex.log.</summary>
    public static int Tex(string paths, string outDir)
    {
        var sb = new StringBuilder();
        var (game, _, _) = Load(s => { });
        Directory.CreateDirectory(outDir);
        foreach (var path in paths.Split('|'))
        {
            var t = ModelPreview.LoadTexture(game, path);
            if (t == null) { sb.AppendLine($"{path}: not found"); continue; }
            var a = Enumerable.Range(0, t.Width * t.Height).Select(i => t.Pixels[i * 4 + 3]).ToList();
            sb.AppendLine($"{path}: {t.Width}x{t.Height} alpha {a.Min()}..{a.Max()} first {string.Join(" ", Enumerable.Range(0, Math.Min(8, t.Width)).Select(x => $"{t.Pixels[x * 4]:X2}{t.Pixels[x * 4 + 1]:X2}{t.Pixels[x * 4 + 2]:X2}/{t.Pixels[x * 4 + 3]:X2}"))}");
            using var bmp = Bitmaps.FromRgba(t, opaque: true);
            int k = t.Width < 128 || t.Height < 32 ? 4 : 1;
            using var big = new Bitmap(t.Width * k, Math.Max(t.Height * k, 16));
            using (var g = Graphics.FromImage(big)) { g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor; g.DrawImage(bmp, 0, 0, big.Width, big.Height); }
            big.Save(Path.Combine(outDir, Path.GetFileNameWithoutExtension(path) + ".png"));
        }
        File.WriteAllText(Path.Combine(outDir, "tex.log"), sb.ToString());
        return 0;
    }

    /// <summary>Dev: every game model whose collision can be a pick-up donor (compound of 8-corner boxes), most pieces first.</summary>
    public static int PickDonors(string file)
    {
        var (game, _, _) = Load(s => { });
        var found = new List<(int N, int Size, string Name)>();
        var marker = Encoding.ASCII.GetBytes("bhkPhysicsSystem");
        foreach (var a in Directory.GetFiles(game.DataFolder, "SeventySix - *Meshes*.ba2"))
        {
            var arch = Ba2Archive.Open(a);
            foreach (var e in arch.Entries.Where(e => e.Name.EndsWith(".nif", StringComparison.OrdinalIgnoreCase)))
            {
                try
                {
                    var d = arch.ReadFile(e);
                    if (d.AsSpan(0, Math.Min(d.Length, 4096)).IndexOf(marker) < 0) continue;
                    var blob = Pickup.DonorBlob(d);
                    if (blob != null) found.Add((Pickup.Pieces(blob), blob.Length, e.Name));
                }
                catch { }
            }
        }
        File.WriteAllLines(file, found.OrderByDescending(f => f.N).ThenBy(f => f.Size).Select(f => $"{f.N}\t{f.Size}\t{f.Name}"));
        Console.WriteLine($"{found.Count} donors -> {file}");
        return 0;
    }

    /// <summary>Dev: game models holding a block type (e.g. a controller) - how often each value of the block's last
    /// uint (a controller's "controlled variable") is used, with example files.</summary>
    public static int FindBlock(string type, string file)
    {
        var (game, _, _) = Load(s => { });
        var sb = new StringBuilder();
        var vars = new Dictionary<uint, List<string>>();
        var matKinds = new Dictionary<string, int>();
        var matEx = new List<string>();
        var marker = Encoding.ASCII.GetBytes(type);
        var scan = Environment.GetEnvironmentVariable("ESPM_SCAN"); // one archive (e.g. our own build) instead of the game's
        foreach (var a in scan is { Length: > 0 } ? new[] { scan } : Directory.GetFiles(game.DataFolder, "SeventySix - *Meshes*.ba2"))
        {
            var arch = Ba2Archive.Open(a);
            foreach (var e in arch.Entries.Where(e => e.Name.EndsWith(".nif", StringComparison.OrdinalIgnoreCase)))
            {
                byte[] d;
                try { d = arch.ReadFile(e); } catch { continue; }
                if (d.AsSpan(0, Math.Min(d.Length, 4096)).IndexOf(marker) < 0) continue;
                try
                {
                    var nif = NifFile.Parse(d);
                    foreach (var b in nif.Blocks.Where(b => b.Type == type))
                    {
                        uint v = BitConverter.ToUInt32(b.Data, b.Data.Length - 4);
                        // the target shader's name: a material file (.bgem / .bgsm) or not
                        int tg = BitConverter.ToInt32(b.Data, 22);
                        if (tg >= 0 && tg < nif.Blocks.Count && nif.Blocks[tg].Data.Length >= 4)
                        {
                            int si = BitConverter.ToInt32(nif.Blocks[tg].Data, 0);
                            var nm = si >= 0 && si < nif.Strings.Count ? nif.Strings[si] : "";
                            string kind = nm.EndsWith(".bgem", StringComparison.OrdinalIgnoreCase) || nm.EndsWith(".bgsm", StringComparison.OrdinalIgnoreCase) ? "material" : "inline";
                            matKinds[kind] = matKinds.GetValueOrDefault(kind) + 1;
                            if (kind == "material" && matEx.Count < 8)
                            {
                                int ip2 = BitConverter.ToInt32(b.Data, 26);
                                string ipd = ip2 >= 0 && ip2 < nif.Blocks.Count ? $"{nif.Blocks[ip2].Type} {Convert.ToHexString(nif.Blocks[ip2].Data.AsSpan(0, Math.Min(40, nif.Blocks[ip2].Data.Length)))}" : "none";
                                string dd = "";
                                if (ip2 >= 0 && ip2 < nif.Blocks.Count && nif.Blocks[ip2].Type == "NiPoint3Interpolator")
                                {
                                    int d2 = BitConverter.ToInt32(nif.Blocks[ip2].Data, 12);
                                    if (d2 >= 0 && d2 < nif.Blocks.Count) dd = $" data {nif.Blocks[d2].Type} {Convert.ToHexString(nif.Blocks[d2].Data.AsSpan(0, Math.Min(64, nif.Blocks[d2].Data.Length)))}";
                                }
                                matEx.Add($"{e.Name} ({nm}) ctl {Convert.ToHexString(b.Data)} interp {ipd}{dd} shader {Convert.ToHexString(nif.Blocks[tg].Data)}");
                            }
                        }
                        if (!vars.ContainsKey(v)) // the first one: its bytes and the blocks it points at
                        {
                            sb.AppendLine($"{e.Name}: {type} {Convert.ToHexString(b.Data)}");
                            int ip = BitConverter.ToInt32(b.Data, 26);
                            if (ip >= 0 && ip < nif.Blocks.Count)
                            {
                                sb.AppendLine($"  -> {nif.Blocks[ip].Type} {Convert.ToHexString(nif.Blocks[ip].Data)}");
                                int dp = BitConverter.ToInt32(nif.Blocks[ip].Data, nif.Blocks[ip].Data.Length - 4);
                                if (dp >= 0 && dp < nif.Blocks.Count) sb.AppendLine($"  -> {nif.Blocks[dp].Type} {Convert.ToHexString(nif.Blocks[dp].Data.AsSpan(0, Math.Min(80, nif.Blocks[dp].Data.Length)))}");
                            }
                            int tgt = BitConverter.ToInt32(b.Data, 22);
                            if (tgt >= 0 && tgt < nif.Blocks.Count) sb.AppendLine($"  target {nif.Blocks[tgt].Type} {Convert.ToHexString(nif.Blocks[tgt].Data.AsSpan(0, Math.Min(120, nif.Blocks[tgt].Data.Length)))}");
                        }
                        var list = vars.TryGetValue(v, out var l) ? l : vars[v] = new();
                        if (list.Count < 6) list.Add(e.Name);
                        else list.Add("");
                    }
                }
                catch (Exception ex) { sb.AppendLine($"{e.Name}: {ex.Message}"); }
            }
        }
        sb.AppendLine("target shaders: " + string.Join(", ", matKinds.Select(kv => $"{kv.Key} {kv.Value}")));
        foreach (var m in matEx) sb.AppendLine("  material: " + m);
        foreach (var (v, l) in vars.OrderBy(kv => kv.Key))
            sb.AppendLine($"variable {v}: {l.Count} blocks, e.g. {string.Join(", ", l.Where(n => n.Length > 0))}");
        File.WriteAllText(file, sb.ToString());
        return 0;
    }

    /// <summary>Dev: every multi-part entry's part names (parts list labels).</summary>
    public static int PartNamesDump(string file)
    {
        var (_, _, cats) = Load(s => { });
        var sb = new StringBuilder();
        foreach (var e in cats.SelectMany(c => c.Entries).Where(e => e.Models.Count > 1))
        {
            sb.AppendLine($"== {e.Category} / {e.Name}");
            foreach (var m in e.Models) sb.AppendLine($"   {e.PartNames?.GetValueOrDefault(m) ?? "(none)",-60} {m}");
        }
        File.WriteAllText(file, sb.ToString());
        return 0;
    }

    /// <summary>Dev: every shape of every enemy model (name, material), shapes the preview hides marked "-".</summary>
    public static int EnemyShapes(string file)
    {
        var (game, _, cats) = Load(s => { });
        var sb = new StringBuilder();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in cats.Where(c => c.Section == "ENEMIES").SelectMany(c => c.Entries))
            foreach (var m in e.Models)
            {
                if (!seen.Add(m) || game.Find(@"meshes\" + m) is not { } src) continue;
                sb.AppendLine($"== {e.Name}  {m}");
                try
                {
                    var f = NifFile.Parse(src.Archive.ReadFile(src));
                    for (int n = 0; n < f.Blocks.Count; n++)
                    {
                        if (!f.IsShape(n)) continue;
                        var b = f.Blocks[n].Data;
                        int r = NifFile.ShapeRefs(b), sh = BitConverter.ToInt32(b, r + 4);
                        var name = f.Strings.ElementAtOrDefault(BitConverter.ToInt32(b, 0)) ?? "";
                        var mat = sh >= 0 && sh < f.Blocks.Count ? f.Strings.ElementAtOrDefault(BitConverter.ToInt32(f.Blocks[sh].Data, 0)) ?? "" : "";
                        sb.AppendLine($"   {(ModelPreview.IsGore(name, mat) ? "-" : " ")} {f.TypeOf(n),-20} {name,-36} {mat}");
                    }
                }
                catch (Exception x) { sb.AppendLine("   ! " + x.Message); }
            }
        File.WriteAllText(file, sb.ToString());
        return 0;
    }

    /// <summary>Dev: every part of one model as the preview builds it (kind, name, vertex box), glow on.</summary>
    public static int Scene(string model, string file)
    {
        var (game, _, _) = Load(s => { });
        var st = new Style { Glow = true, GlowColor = "#FF0000" };
        var scene = ModelPreview.Load(game, model, st, false, false, true, false);
        var sb = new StringBuilder();
        foreach (var p in scene.Parts)
        {
            float x0 = float.MaxValue, x1 = float.MinValue, z0 = float.MaxValue, z1 = float.MinValue;
            for (int i = 0; i + 2 < p.P.Length; i += 3) { x0 = Math.Min(x0, p.P[i]); x1 = Math.Max(x1, p.P[i]); z0 = Math.Min(z0, p.P[i + 2]); z1 = Math.Max(z1, p.P[i + 2]); }
            sb.AppendLine($"{p.Kind,-7} {p.Name,-28} verts {p.P.Length / 3,5}  x {x0,8:F1}..{x1,8:F1}  z {z0,8:F1}..{z1,8:F1}");
        }
        File.WriteAllText(file, sb.ToString());
        // and a plain picture of it, from the front-left and from behind (file.png, file-back.png)
        var plain = new Style { Glow = false, Beam = false, Brighten = false, Icon = "" };
        var bare = ModelPreview.Load(game, model, plain, true, false, false, false);
        var (mn, mx) = (bare.Min, bare.Max);
        float r = Math.Max(1f, 0.5f * MathF.Sqrt((mx.X - mn.X) * (mx.X - mn.X) + (mx.Y - mn.Y) * (mx.Y - mn.Y) + (mx.Z - mn.Z) * (mx.Z - mn.Z)));
        foreach (var (yaw, name) in new[] { (-2.0f, ".png"), (1.1f, "-back.png") })
        {
            using var bmp = PreviewRenderer.Render(bare, plain, 640, 480, yaw, 0.3f, ((mn.X + mx.X) / 2, (mn.Y + mx.Y) / 2, (mn.Z + mx.Z) / 2), r / MathF.Sin(20 * MathF.PI / 180),
                                                   x: new RenderExtras { Sky = Sky.Day });
            bmp.Save(Path.ChangeExtension(file, null) + name);
        }
        // with a name label, from the front (as the 3D view starts): -label.png
        var lab = new Style { Glow = false, Beam = false, Brighten = false, Icon = "", Label = true };
        var withLabel = ModelPreview.Load(game, model, lab, true, false, true, false, "Test: Label");
        var (lmn, lmx) = (withLabel.AllMin, withLabel.AllMax);
        float lr = Math.Max(1f, 0.5f * MathF.Sqrt((lmx.X - lmn.X) * (lmx.X - lmn.X) + (lmx.Y - lmn.Y) * (lmx.Y - lmn.Y) + (lmx.Z - lmn.Z) * (lmx.Z - lmn.Z)));
        using (var lb = PreviewRenderer.Render(withLabel, lab, 640, 480, MathF.PI / 2, 0.2f, ((lmn.X + lmx.X) / 2, (lmn.Y + lmx.Y) / 2, (lmn.Z + lmx.Z) / 2), lr / MathF.Sin(20 * MathF.PI / 180),
                                               x: new RenderExtras { Sky = Sky.Day }))
            lb.Save(Path.ChangeExtension(file, null) + "-label.png");
        return 0;
    }

    public static int LookShot(string id, string png, string? projectFile)
    {
        var (game, _, cats) = Load(_ => { });
        var project = projectFile != null ? Json.Read<Project>(projectFile) ?? new Project() : new Project();
        ApplicationConfiguration.Initialize();
        if (id.StartsWith("cat:")) // a category's look window
        {
            var cat = cats.First(x => x.Name == id[4..]);
            using var cd = MainForm.CategoryLookDialog(game, "Look for: " + cat.Name, cat.Entries, project.CategoryStyles.GetValueOrDefault(cat.Name) ?? cat.DefaultStyle,
                                                      false, project.KeepOtherMods, new Font("Segoe UI", 9f), out _);
            Shoot(cd, png);
            return 0;
        }
        var c = cats.First(c => c.Entries.Any(e => e.Id == id));
        var e = c.Entries.First(e => e.Id == id);
        using var dlg = MainForm.LookDialog(game, new List<Entry> { e }, project.StyleOf(e, c), project.KeepOtherMods, new Font("Segoe UI", 9f), out _, out _,
                                            project.OffParts.GetValueOrDefault(e.Id), null,
                                            project.Selected.Contains(e.Id) ? CheckState.Checked : CheckState.Unchecked, out _,
                                            partLooks: project.PartLooks.GetValueOrDefault(e.Id),
                                            focusPart: project.PartLooks.GetValueOrDefault(e.Id)?.Keys.FirstOrDefault());
        Shoot(dlg, png);
        return 0;
    }

    static void Shoot(Form dlg, string png)
    {
        dlg.StartPosition = FormStartPosition.CenterScreen;
        var timer = new System.Windows.Forms.Timer { Interval = 2500 };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            using var bmp = new Bitmap(dlg.Width, dlg.Height);
            dlg.DrawToBitmap(bmp, new Rectangle(Point.Empty, dlg.Size));
            bmp.Save(png);
            dlg.Close();
        };
        dlg.Shown += (_, _) => timer.Start();
        dlg.ShowDialog();
    }

    /// <summary>--mapspots &lt;entry name&gt;: the map pins of an entry (dev check against the F76 Spawn Map).</summary>
    public static int MapSpots(string name)
    {
        var (game, idx, cats) = Load(_ => { });
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var ws = WorldSpots.Load(game, idx, Console.WriteLine);
        Console.WriteLine($"world spots: {ws.ByBase.Count} bases, {ws.Markers.Count} markers, {ws.Insides.Count} interiors, {ws.Events.Count} boss events ({sw.ElapsedMilliseconds} ms)");
        if (name == "*bossquests") { BossProbe.Run(game, idx, cats); return 0; }
        if (name == "*lvlmain") { MainFactionProbe.Run(game, idx); return 0; }
        if (name.StartsWith("*around:"))
        {
            // "*around:<map marker>": every placed base within ~40 px of the marker (creatures, spawn lists...) and how often
            var mk = ws.Markers.First(m => m.Name.Equals(name[8..], StringComparison.OrdinalIgnoreCase));
            var (mu, mv) = WorldSpots.ToMap(mk.X, mk.Y);
            foreach (var (b, spots) in ws.ByBase)
            {
                int n = spots.Count(p => { var (u, v) = WorldSpots.ToMap(p.X, p.Y); return Math.Abs(u - mu) * 4096 < 40 && Math.Abs(v - mv) * 4096 < 40; });
                if (n == 0 || !idx.ById.TryGetValue(b, out var r) || r.Type is not ("NPC_" or "LVLN")) continue;
                Console.WriteLine($"  {r.Type} {b:X8} {r.EditorId}: {n} here, {spots.Count} total");
            }
            return 0;
        }
        if (name.StartsWith("*near:"))
        {
            // "*near:<map marker>|<entry name>": the marker's and that entry's nearby spots in map pixels + world units,
            // and selftest/near.png (the painted map around the marker, 3x)
            var parts = name[6..].Split('|');
            var mk = ws.Markers.First(m => m.Name.Contains(parts[0], StringComparison.OrdinalIgnoreCase));
            foreach (var m in ws.Markers.Where(m => m.Name.Contains(parts[0], StringComparison.OrdinalIgnoreCase))) Console.WriteLine($"  marker match: {m.Name}");
            var (mu, mv) = WorldSpots.ToMap(mk.X, mk.Y);
            Console.WriteLine($"marker {mk.Name}: world {mk.X:F0},{mk.Y:F0} -> px {mu * 4096:F0},{mv * 4096:F0}");
            var es = cats.SelectMany(c => c.Entries).Where(e => e.Shown == parts[1]).Take(1).ToList();
            var items = MapItem.Make(es, _ => Color.HotPink, e => ws.For(e, idx));
            foreach (var p in items.SelectMany(i => i.Pins))
            {
                var (u, v) = WorldSpots.ToMap(p.X, p.Y);
                if (Math.Abs(u - mu) * 4096 < 250 && Math.Abs(v - mv) * 4096 < 250)
                    Console.WriteLine($"  spot world {p.X:F0},{p.Y:F0} inside {p.Inside} -> px {u * 4096:F0},{v * 4096:F0}");
            }
            using var paper = MapView.LoadPaperMap(game)!;
            using var bmp = PipBoyMap.Paint(paper, items);
            int cx = (int)(mu * bmp.Width), cy = (int)(mv * bmp.Height);
            using var crop = bmp.Clone(new Rectangle(cx - 150, cy - 150, 300, 300), bmp.PixelFormat);
            using var big = new Bitmap(crop, 900, 900);
            using (var g = Graphics.FromImage(big)) g.DrawEllipse(Pens.Red, 450 - 6, 450 - 6, 12, 12); // the marker
            big.Save(Path.Combine(Dir, "near.png"));
            return 0;
        }
        if (name == "*pins")
        {
            // every pin kind (dot / square / diamond, sure / ring, plain / icon) at the Map page's sizes, 4x: selftest/pins.png
            var kinds = new[] { "", "bobble", "book", "leaf" };
            var colours = new[] { Color.FromArgb(255, 200, 60), Color.FromArgb(90, 200, 255), Color.White };
            using var bmp = new Bitmap(40 * 6 * 4, 40 * kinds.Length * colours.Length * 4);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.FromArgb(120, 110, 90));
                g.ScaleTransform(4, 4);
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                int row = 0;
                foreach (var c in colours)
                    foreach (var k in kinds)
                    {
                        for (int s = 0; s < 6; s++)
                        {
                            int shape = (s % 3) | (s >= 3 ? WorldSpots.RandomShape : 0);
                            using var fill = new SolidBrush(c);
                            using var dark = new Pen(Color.FromArgb(20, 20, 20), 1.2f);
                            MapView.Pin(g, fill, dark, 20 + s * 40, 20 + row * 40, k.Length > 0 ? 8.5f : 4.5f, shape, k);
                        }
                        row++;
                    }
            }
            Directory.CreateDirectory("selftest");
            bmp.Save(Path.Combine("selftest", "pins.png"));
            Console.WriteLine(Path.GetFullPath(Path.Combine("selftest", "pins.png")));
            return 0;
        }
        if (name.StartsWith("*legend:"))
        {
            // the built map's legend for every item of these categories (|-separated), each category one colour:
            // selftest/legend.png (the bottom-left quarter of the map)
            var names = name[8..].Split('|');
            var colours = new[] { Color.White, Color.LimeGreen, Color.DeepSkyBlue, Color.Orange, Color.HotPink, Color.Gold };
            var es = cats.Where(c => names.Contains(c.Name)).SelectMany(c => c.Entries).Where(e => e.Group == null).ToList();
            var items = MapItem.Make(es, e => colours[Array.IndexOf(names, e.Category) % colours.Length], e => ws.For(e, idx),
                                     e => CatIcons.KindOf(cats.First(c => c.Name == e.Category)), rowPins: g => ws.For(g, idx)).Where(i => i.Pins.Count > 0).ToList();
            using var paper = MapView.LoadPaperMap(game)!;
            using var bmp = PipBoyMap.Paint(paper, items);
            using var crop = bmp.Clone(new Rectangle(0, bmp.Height * 3 / 4, bmp.Width / 2, bmp.Height / 4), bmp.PixelFormat);
            crop.Save(Path.Combine(Dir, "legend.png"));
            // the pins at the Pip-Boy's closest zoom (a piece of the middle, 1:1): selftest/pins.png
            using (var mid = bmp.Clone(new Rectangle(bmp.Width * 2 / 5, bmp.Height * 2 / 5, bmp.Width / 5, bmp.Height / 6), bmp.PixelFormat)) mid.Save(Path.Combine(Dir, "pins.png"));
            Console.WriteLine($"{items.Count} rows from {es.Count} entries: " + string.Join(" | ", items.Take(30).Select(i => i.Name)));
            // how long the Map page takes to draw them (zoomed out, then in)
            using var view = new MapView { Width = 1100, Height = 800 };
            view.SetMap(MapView.LoadPaperMap(game));
            foreach (var it in items)
            {
                var layer = new MapView.Layer { Name = it.Name, Colour = it.Colour };
                foreach (var p in it.Pins) { var (u, v) = WorldSpots.ToMap(p.X, p.Y); layer.Pins.Add((new PointF(u * 4096, v * 4096), "", 0)); }
                view.Layers.Add(layer);
            }
            using var frame = new Bitmap(1100, 800);
            foreach (var zoomIn in new[] { false, true, false })
            {
                if (zoomIn) view.FitTo(new[] { new PointF(2000, 2000), new PointF(2400, 2300) });
                else if (view.Layers[0].Visible && frame.Tag != null) { foreach (var l in view.Layers) l.Visible = false; view.FitTo(null); Console.Write("no pins - "); }
                frame.Tag = "";
                view.DrawToBitmap(frame, new Rectangle(0, 0, 1100, 800)); // first paint fits
                var t = System.Diagnostics.Stopwatch.StartNew();
                for (int i = 0; i < 10; i++) view.DrawToBitmap(frame, new Rectangle(0, 0, 1100, 800));
                Console.WriteLine($"paint {(zoomIn ? "zoomed in" : "whole map")}: {t.ElapsedMilliseconds / 10} ms ({view.Layers.Sum(l => l.Pins.Count):N0} pins)");
            }
            return 0;
        }
        if (name.StartsWith("*cat:"))
        {
            // per entry of a category: its models, the records using them and how often each is placed
            var byModel = new Dictionary<string, List<EsmRecord>>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in idx.Records)
                if (r.Model.Length > 0) (byModel.TryGetValue(Catalog.NormalizeModel(r.Model), out var l) ? l : byModel[Catalog.NormalizeModel(r.Model)] = new()).Add(r);
            foreach (var e in cats.Where(c => c.Name == name[5..]).SelectMany(c => c.Entries).Take(40))
            {
                Console.WriteLine($"{e.Name}: {ws.For(e, idx).Count} pins; models {string.Join(", ", e.Models.Take(3))}");
                foreach (var r in e.Models.SelectMany(m => byModel.GetValueOrDefault(m) ?? new()).Distinct().Take(6))
                    Console.WriteLine($"   {r.Type} {r.FormId:X8} {r.EditorId}: placed {(ws.ByBase.GetValueOrDefault(r.FormId)?.Count ?? 0)} (index says {idx.Placed.GetValueOrDefault(r.FormId)})");
            }
            return 0;
        }
        if (name == "*zero")
        {
            // enemies / bosses with no map spot, and the races NPCs of that name have (+ how many spots each race
            // has): a race with spots = a missed link (Assaultron, 2026-12-07); none = events / scripts bring it
            var npcs = idx.Records.Where(r => r.Type == "NPC_" && r.Name.Length > 0).ToLookup(r => r.Name, StringComparer.OrdinalIgnoreCase);
            var all = cats.SelectMany(c => c.Entries).Where(e => e.Group == null && (e.Id.StartsWith("enemy:") || e.Id.StartsWith("boss:"))).GroupBy(e => e.Id).Select(g => g.First()).ToList();
            Console.WriteLine($"{all.Count} enemies / bosses, {all.Count(e => ws.For(e, idx).Count == 0)} without spots");
            foreach (var e in all.Where(e => ws.For(e, idx).Count == 0).OrderBy(e => e.Category))
            {
                var races = npcs[e.Name].Select(n => n.Link).Where(l => l != 0).Distinct()
                                .Select(l => $"{(idx.ById.TryGetValue(l, out var rr) ? rr.EditorId : l.ToString("X8"))}={ws.ByRace.GetValueOrDefault(l)?.Count ?? 0} (generic {ws.GenericByRace.GetValueOrDefault(l)})");
                Console.WriteLine($"  {e.Category} / {e.Name}: {npcs[e.Name].Count()} NPCs; races {string.Join(", ", races)}");
            }
            // items the index counts in the world (Spots > 0) without a single pin: a missed link too
            var items = cats.SelectMany(c => c.Entries).Where(e => e.Group == null && e.Spots > 0 && !e.Id.StartsWith("enemy:") && !e.Id.StartsWith("boss:"))
                            .GroupBy(e => e.Id).Select(g => g.First()).ToList();
            var none = items.Where(e => ws.For(e, idx).Count == 0).ToList();
            Console.WriteLine($"{items.Count} items placed in the world (index), {none.Count} without pins");
            // why: the drop reasons of the records using their models (other worlds, interiors with no way in...)
            var basesOf = idx.Records.Where(r => r.Model.Length > 0).ToLookup(r => Catalog.NormalizeModel(r.Model), r => r.FormId, StringComparer.OrdinalIgnoreCase);
            var reasons = new Dictionary<string, int>();
            var unexplained = new List<Entry>();
            foreach (var e in none)
            {
                var why = e.Models.SelectMany(m => basesOf[Catalog.NormalizeModel(m)]).Distinct()
                                  .SelectMany(b => ws.Dropped.GetValueOrDefault(b) ?? new()).Select(kv => kv.Key)
                                  .Select(k => k.StartsWith("world ") && idx.ById.TryGetValue(Convert.ToUInt32(k[6..], 16), out var w) ? "world " + w.EditorId : k).Distinct().ToList();
                if (why.Count == 0) unexplained.Add(e);
                foreach (var k in why) reasons[k] = reasons.GetValueOrDefault(k) + 1;
            }
            Console.WriteLine("why (items per reason):");
            foreach (var (k, n) in reasons.OrderByDescending(kv => kv.Value).Take(40)) Console.WriteLine($"  {n,4}  {k}");
            Console.WriteLine($"interiors with no door path placed by name: {ws.ByName.Count}");
            foreach (var (k, v) in ws.ByName.OrderBy(kv => kv.Key)) Console.WriteLine($"  {k} -> {v}");
            Console.WriteLine($"no reason found: {unexplained.Count}");
            foreach (var e in unexplained.Take(40)) Console.WriteLine($"  {e.Category} / {e.Name}: index says {e.Spots}; {string.Join(", ", e.Models.Take(2))}");
            return 0;
        }
        if (name.StartsWith("*project:"))
        {
            // what the Map page's list would hold for a saved setup
            var pr = Json.Read<Project>(name[9..])!;
            var all = cats.SelectMany(c => c.Entries).ToList();
            var picked = all.Where(e => pr.Selected.Contains(e.Id)).ToList();
            var leaves = picked.SelectMany<Entry, Entry>(e => e.Group == null ? new[] { e } : e.Group).Distinct().ToList();
            var items = MapItem.Make(leaves, _ => Color.White, e => ws.For(e, idx));
            Console.WriteLine($"selected ids {pr.Selected.Count}, entries {picked.Count}, leaves {leaves.Count}, rows {items.Count}, rows with spots {items.Count(i => i.Pins.Count > 0)}, mapShown {pr.MapShown.Count}");
            foreach (var g in leaves.GroupBy(e => e.Category).OrderByDescending(g => g.Count()))
                Console.WriteLine($"  {g.Key}: {g.Count()} picked, {g.Count(e => ws.For(e, idx).Count > 0)} with spots");
            return 0;
        }
        if (name == "*shared")
        {
            // items whose spots are exactly the same (one random-spawn list feeds them all, e.g. every bobblehead)
            var byKey = new Dictionary<string, List<(Entry E, int N)>>();
            foreach (var e in cats.SelectMany(c => c.Entries).Where(e => e.Group == null).GroupBy(e => e.Id).Select(g => g.First()))
            {
                var pins = ws.For(e, idx);
                if (pins.Count < 3) continue;
                string key = string.Join(";", pins.Select(p => $"{p.X:0},{p.Y:0}").Order());
                (byKey.TryGetValue(key, out var l) ? l : byKey[key] = new()).Add((e, pins.Count));
            }
            foreach (var g in byKey.Values.Where(l => l.Count > 1).OrderByDescending(l => l.Count))
                Console.WriteLine($"{g.Count} items x {g[0].N} spots ({ws.For(g.Select(x => x.E).ToList(), idx).Count(p => p.Maybe)} random for the row): " + string.Join(" | ", g.Take(12).Select(x => $"{x.E.Category}/{x.E.Name}")) + (g.Count > 12 ? " ..." : ""));
            Console.WriteLine($"({sw.ElapsedMilliseconds} ms)");
            return 0;
        }
        if (name == "*randomkinds")
        {
            // per category: entries with random pins, and whether their random spawns give only that category's items
            var ents = cats.SelectMany(c => c.Entries).Where(e => e.Group == null).GroupBy(e => e.Id).Select(g => g.First()).ToList();
            var catOf = new Dictionary<uint, HashSet<string>>();
            foreach (var e in ents) foreach (var f in ws.FormIds(e, idx)) (catOf.TryGetValue(f, out var s) ? s : catOf[f] = new()).Add(e.Category);
            foreach (var g in ents.Where(e => ws.For(e, idx).Any(p => p.Maybe)).GroupBy(e => e.Category).OrderBy(g => g.Key))
            {
                var otherCats = new Dictionary<string, int>();
                int only = 0;
                foreach (var e in g)
                {
                    var oc = ws.RandomOthers(new[] { e }, idx).Select(f => catOf.TryGetValue(f, out var s) ? (s.Contains(e.Category) ? e.Category : string.Join("/", s.Order())) : "(not listed)").ToHashSet();
                    if (oc.All(c => c == e.Category)) only++;
                    foreach (var c in oc) otherCats[c] = otherCats.GetValueOrDefault(c) + 1;
                }
                Console.WriteLine($"{g.Key}: {g.Count()} with random pins, {only} give only {g.Key}; others: {string.Join(", ", otherCats.OrderByDescending(kv => kv.Value).Take(6).Select(kv => $"{kv.Key} {kv.Value}"))}");
            }
            return 0;
        }
        foreach (var e in cats.SelectMany(c => c.Entries).Where(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            var pins = ws.For(e, idx);
            Console.WriteLine($"{e.Category} / {e.Name} <{e.Id}>: {pins.Count} pins ({pins.Count(p => p.Inside >= 0)} inside, {pins.Count(p => p.Maybe)} random), list says {e.Spots} spots");
            foreach (var p in pins.OrderBy(p => p.Maybe).Take(8)) Console.WriteLine($"   {p.X:0}, {p.Y:0}  {(p.Inside >= 0 ? "inside " + ws.Insides[p.Inside] : "")}{(p.Maybe ? " (random)" : "")}");
        }
        return 0;
    }

    /// <summary>--enemynames &lt;file&gt;: every species / boss entry against the names of the game's characters of its races (what
    /// the player sees over the health bar). "DIFFERS" = no character carries the entry's name (RadTurkey is a Thrasher in game).</summary>
    public static int EnemyNames(string path)
    {
        var (_, idx, cats) = Load(_ => { });
        static string Key(string s) => new(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
        var npcs = idx.Records.Where(r => r.Type == "NPC_" && r.Name.Trim().Length > 0).ToList();
        var races = idx.Records.Where(r => r.Type == "RACE").ToList();
        var sb = new StringBuilder();
        int differs = 0, all = 0;
        foreach (var e in cats.SelectMany(c => c.Entries).Where(e => e.Group == null && (e.Id.StartsWith("enemy:") || e.Id.StartsWith("boss:")) && !e.Id.EndsWith(" clothes")).DistinctBy(e => e.Id))
        {
            all++;
            string race = e.Id[(e.Id.LastIndexOf(':') + 1)..];
            var mine = races.Where(r => r.Name.Trim().Equals(race, StringComparison.OrdinalIgnoreCase)).Select(r => r.FormId).ToHashSet();
            var names = npcs.Where(n => mine.Contains(n.Link)).GroupBy(n => n.Name.Trim()).OrderByDescending(g => g.Count()).ToList();
            var words = Key((e.InGame ?? e.Name).Split(" (")[0]);
            bool same = names.Count > 0 ? names.Any(g => Key(g.Key).Contains(words)) : npcs.Any(n => Key(n.Name).Contains(words));
            if (!same) differs++;
            sb.AppendLine($"{(same ? "ok     " : "DIFFERS")} {e.Category} / {e.Name}  <{e.Id}>  races {mine.Count}: {string.Join(" | ", names.Take(12).Select(g => $"{g.Key} x{g.Count()} [{g.First().EditorId}]"))}");
        }
        sb.Insert(0, $"{all} enemies / bosses, {differs} named unlike any character of theirs{Environment.NewLine}");
        File.WriteAllText(path, sb.ToString());
        return 0;
    }

    /// <summary>--names &lt;lang|all&gt;: how well entry names translate (per category: untranslated count + samples) and
    /// broken characters; exit code = languages that failed to load or have broken text.</summary>
    public static int Names(string which)
    {
        var (game, idx, cats) = Load(_ => { });
        var sb = new StringBuilder();
        var en = Loc.ReadStrings(game, "en");
        sb.AppendLine($"en: {en.Count:N0} strings, {en.Values.Count(s => s.Any(ch => ch > 127)):N0} with non-ASCII characters: "
            + string.Join(" | ", en.Values.Where(s => s.Any(ch => ch > 127) && s.Length < 40).Take(15)));
        var codes = which == "all" ? Loc.Languages.Select(l => l.Code).Where(c => c != "en").ToArray() : new[] { which };
        int fail = 0;
        foreach (var code in codes)
        {
            Loc.LoadNames(game, idx, code);
            var all = cats.SelectMany(c => c.Entries).ToList();
            bool Miss(Entry e) => Loc.Name(e.Name) == e.Name && !Loc.Has(e.Name);
            int miss = all.Count(Miss), bad = all.Count(e => Loc.Name(e.Name).Contains('�'));
            string line = $"{code}: loaded={Loc.Lang} entries={all.Count} untranslated={miss} ({100.0 * miss / all.Count:F1}%) broken={bad}";
            Console.WriteLine(line);
            sb.AppendLine("== " + line);
            if (Loc.Lang != code || bad > 0) fail++;
            var sample = all.FirstOrDefault(e => e.Name.StartsWith("Bobblehead: ")) ?? all[0];
            using (var lb = Icons.DrawLabel(Icons.LabelText(sample.Name))) lb.Save(Path.Combine(Dir, $"label-{code}.png"));
            foreach (var c in cats)
            {
                var m = c.Entries.Where(Miss).ToList();
                sb.AppendLine($"  {c.Name} -> {Loc.Name(c.Name)}: {c.Entries.Count - m.Count}/{c.Entries.Count}  e.g. "
                    + string.Join(" | ", c.Entries.Take(3).Select(e => $"{e.Name} = {Loc.Name(e.Name)}"))
                    + (m.Count > 0 ? "   MISSING: " + string.Join(" | ", m.Take(8).Select(e => e.Name)) : ""));
            }
        }
        Loc.LoadNames(game, idx, "en");
        File.WriteAllText(Path.Combine(Dir, $"names-{which}.txt"), sb.ToString());
        return fail;
    }

#if DEVTOOLS
    /// <summary>--stringstest &lt;log&gt;: a translation mod with an outdated strings file (no RadHog, no Kaleidopore, tagged
    /// names) hides nothing, with the mod on or taken off again (user report, 2.14).</summary>
    public static int StringsTest(string logFile)
    {
        var sb = new StringBuilder();
        int fail = 0;
        void Check(bool ok, string what) { sb.AppendLine((ok ? "  ok   " : "  FAIL ") + what); if (!ok) fail++; }
        var dir = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(logFile))!, "stringstest")).FullName;
        try
        {
            var folder = GameData.FindGameFolder(Settings.Load().GameFolder) ?? throw new DirectoryNotFoundException("game not found");
            string mod = Path.Combine(dir, "OldTranslation.ba2"), cache = Path.Combine(dir, "game-index.json");
            File.Delete(cache);
            GameData.TestNoSync = true; // the real game folder: its UniMap book stays as it is
            var ini = GameData.TestIni = Path.Combine(dir, "Fallout76Custom.ini");
            void Mods(string list) => File.WriteAllLines(ini, new[] { "[Archive]", "sResourceArchive2List=" + list });
            GameData Game() => GameData.Load(folder, new List<string>(), _ => { });

            Mods("");
            var plain = Game();
            var files = new List<(string, byte[])>();
            foreach (var lang in new[] { "en", "zhhans" })
            {
                var missing = Loc.ReadStrings(plain, "en").Where(kv => kv.Value is "RadHog" or "Kaleidopore").Select(kv => kv.Key).ToHashSet();
                var old = Loc.ReadStrings(plain, lang).Where(kv => !missing.Contains(kv.Key))
                             .Select(kv => (kv.Key, Text: kv.Value is "Floater" or "漂浮者" ? "[Tag] " + kv.Value : kv.Value)).ToList();
                var heads = new MemoryStream(); var texts = new MemoryStream();
                var w = new BinaryWriter(heads);
                foreach (var (id, text) in old) { w.Write(id); w.Write((int)texts.Position); texts.Write(Encoding.UTF8.GetBytes(text + "\0")); }
                files.Add(($@"strings\seventysix_{lang}.strings",
                    BitConverter.GetBytes(old.Count).Concat(BitConverter.GetBytes((int)texts.Length)).Concat(heads.ToArray()).Concat(texts.ToArray()).ToArray()));
            }
            Ba2Writer.WriteGeneral(mod, files);

            void Look(string when, bool modOn)
            {
                var game = Game();
                var idx = GameIndex.Load(game, _ => { }, cache);
                var cats = EventCatalog.BuildAll(idx, m => game.Find(@"meshes\" + m) != null, game.AllPaths);
                var creatures = cats.FirstOrDefault(c => c.Name == "Other creatures")?.Entries.Select(e => e.Name).ToList() ?? new();
                Check(creatures.Contains("RadHog") && creatures.Contains("Floater"), $"{when}: Other creatures = {string.Join(", ", creatures)}");
                Check(cats.Any(c => c.Name == Catalog.PlantsAll && c.Entries.Any(e => e.Name == "Kaleidopore")), $"{when}: Kaleidopore in {Catalog.PlantsAll}");
                Loc.LoadNames(game, idx, "zhhans");
                Check(Loc.GameName("RadHog") == "辐射猪", $"{when}: RadHog in Chinese = {Loc.GameName("RadHog")}");
                Check(Loc.GameName("Floater") == (modOn ? "[Tag] 漂浮者" : "漂浮者"), $"{when}: Floater in Chinese = {Loc.GameName("Floater")}");
                Loc.LoadNames(game, idx, "en");
            }
            Mods(mod); // a full path works: Path.Combine keeps it
            Look("mod on", true);
            Mods("");
            Look("mod taken off", false);

            // a mod that replaces the game's own Localization file (Nexus mod 1919): the same old file in its place
            (HashSet<string> Creatures, bool Kaleidopore, int Entries) Lists()
            {
                var game = Game();
                var idx = GameIndex.Load(game, _ => { }, cache);
                var cats = EventCatalog.BuildAll(idx, m => game.Find(@"meshes\" + m) != null, game.AllPaths);
                return (cats.First(c => c.Name == "Other creatures").Entries.Select(e => e.Name).ToHashSet(),
                    cats.Any(c => c.Name == Catalog.PlantsAll && c.Entries.Any(e => e.Name == "Kaleidopore")), cats.Sum(c => c.Entries.Count));
            }
            var app = Loc.Bundled;
            var clean = Lists();
            Check(app.Names.Count > 0, $"the app's name list: {app.Names.Count} names");
            sb.AppendLine(app.EsmSize == new FileInfo(Path.Combine(folder, "Data", "SeventySix.esm")).Length
                ? "  note the app's name list is from this game version" : "  note the app's name list is from another game version: run --makenames");

            GameData.TestLocalization = mod;
            Loc.Bundled = (0, new());
            var x = Lists();
            Check(!x.Creatures.Contains("RadHog") && !x.Kaleidopore, "replaced file, no name list: the bug shows (RadHog, Kaleidopore missing)");
            Loc.Bundled = app;
            x = Lists();
            Check(x.Creatures.Contains("RadHog") && x.Kaleidopore, "replaced file: the list fills in RadHog and Kaleidopore");
            Check(Loc.ReadStrings(Game(), "en").ContainsValue("[Tag] Floater"), "replaced file: the names it has are used as they are");
            GameData.TestLocalization = null;
            x = Lists();
            Check(x.Creatures.SetEquals(clean.Creatures) && x.Kaleidopore && x.Entries == clean.Entries, $"the game's file back: names read again ({x.Entries} entries, {clean.Entries} before)");
            // the game's names always win: a list with other names changes nothing
            var own = Loc.ReadStrings(plain, "en", bundled: false);
            Loc.Bundled = (app.EsmSize, app.Names.ToDictionary(kv => kv.Key, kv => "old " + kv.Value));
            var both = Loc.ReadStrings(plain, "en");
            Check(own.All(kv => kv.Value.Trim().Length == 0 || both[kv.Key] == kv.Value), "the game's own file: none of its names changed by the list");
            Loc.Bundled = app;
            both = Loc.ReadStrings(plain, "en");
            sb.AppendLine($"  note names the list adds to the game's own file: {both.Count(kv => own.GetValueOrDefault(kv.Key) != kv.Value)}");
        }
        catch (Exception ex) { sb.AppendLine("ERROR " + ex); fail++; }
        finally { GameData.TestIni = GameData.TestLocalization = null; GameData.TestNoSync = false; }
        sb.AppendLine(fail == 0 ? "ALL PASSED" : $"{fail} FAILED");
        File.WriteAllText(logFile, sb.ToString());
        return fail;
    }
#endif

    /// <summary>--makenames &lt;file&gt;: the app's own list of English names (src\Names\names-en.gz, <see cref="Loc.Bundled"/>)
    /// from the installed game: every record name (FULL) in SeventySix.esm. Only with the game's original Localization
    /// file in place (Steam: verify the game files first).</summary>
    public static int MakeNames(string file)
    {
        var folder = GameData.FindGameFolder(Settings.Load().GameFolder) ?? throw new DirectoryNotFoundException("game not found");
        var game = GameData.Load(folder, new List<string>(), _ => { });
        var en = Loc.ReadStrings(game, "en", bundled: false);
        var names = new Dictionary<uint, string>();
        using var fs = new FileStream(Path.Combine(game.DataFolder, "SeventySix.esm"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 20);
        var head = new byte[24];
        while (fs.Position + 24 <= fs.Length)
        {
            fs.ReadExactly(head);
            if (Encoding.ASCII.GetString(head, 0, 4) == "GRUP") continue;
            var body = new byte[BitConverter.ToUInt32(head, 4)];
            fs.ReadExactly(body);
            try { if ((BitConverter.ToUInt32(head, 8) & 0x40000) != 0) body = Zlib.Decompress(body[4..], BitConverter.ToInt32(body, 0)); }
            catch { continue; }
            foreach (var (tag, val) in GameIndex.Subrecords(body))
                if (tag == "FULL" && val.Length == 4 && en.TryGetValue(BitConverter.ToUInt32(val), out var t) && t.Trim().Length > 0)
                    names[BitConverter.ToUInt32(val)] = t;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        Loc.WriteBundled(file, fs.Length, names);
        Console.WriteLine($"{names.Count} names, {new FileInfo(file).Length / 1024} KB");
        return 0;
    }

    /// <summary>--uikeys &lt;file&gt;: the catalog's own texts (names, groups, sections, details, part names) that the game's
    /// strings don't translate - the keys the Lang tables need besides the Tr/Tf texts in the code.</summary>
    public static int UiKeys(string file)
    {
        var (game, idx, cats) = Load(_ => { });
        Loc.LoadNames(game, idx, "de");
        Loc.Missing = new();
        foreach (var c in cats)
        {
            _ = c.Shown; _ = Loc.Name(c.Group); _ = Loc.Name(c.Section[..1] + c.Section[1..].ToLowerInvariant());
            Loc.Missing.Add(c.Description);
            // "Everything else" lists things by their editor ids - those stay as the game files name them
            if (c.Section == Catalog.AllSection) continue;
            foreach (var e in c.Entries.Concat(c.Entries.SelectMany(x => x.Group ?? new())))
            {
                _ = e.Shown; _ = Loc.Name(e.Detail);
            }
        }
        foreach (var ic in Icons.All) Loc.Missing.Add(ic.Name);
        foreach (var m in Models3D.All) Loc.Missing.Add(m.Name);
        static bool EditorId(string k) => !k.Contains(' ') && k.Skip(1).Any(char.IsUpper);
        var keys = Loc.Missing.Where(k => k.Length > 1 && k.Any(char.IsLetter) && !k.Any(char.IsDigit) && !k.Contains('_') && !EditorId(k))
                              .OrderBy(k => k).ToList();
        Loc.Missing = null;
        File.WriteAllLines(file, keys);
        Console.WriteLine($"{keys.Count} keys");
        return 0;
    }

    /// <summary>--gameterms &lt;en.txt&gt; &lt;out dir&gt;: for each language, the keys (one per line, \n escaped) the game's own
    /// strings translate exactly, as "line&lt;tab&gt;translation" - the Lang tables reuse the game's wording.</summary>
    public static int GameTerms(string keysFile, string outDir)
    {
        var (game, idx, _) = Load(_ => { });
        var keys = File.ReadAllLines(keysFile);
        Directory.CreateDirectory(outDir);
        foreach (var (code, _) in Loc.Languages.Where(l => l.Code != "en"))
        {
            Loc.LoadNames(game, idx, code);
            var lines = new List<string>();
            for (int i = 0; i < keys.Length; i++)
                if (Loc.GameName(keys[i].Trim()) is string t && t.Trim().Length > 0 && !t.Contains('\n'))
                    lines.Add($"{i + 1}\t{t}");
            File.WriteAllLines(Path.Combine(outDir, code + ".txt"), lines);
        }
        Loc.LoadNames(game, idx, "en");
        return 0;
    }

    /// <summary>--indexdiff &lt;old game-index.json&gt; &lt;game folder&gt;: a game update before it goes live (PTS) or after
    /// it - reads the folder's ESM (own cache selftest\indexdiff-cache.json, the app's cache is left alone), builds the
    /// catalog from both and writes selftest\indexdiff.txt: categories that gain/lose entries, new and re-modelled world
    /// records, picks whose model is gone, files in more than one patch archive.</summary>
    public static int IndexDiff(string oldFile, string gameFolder)
    {
        var sb = new StringBuilder();
        try
        {
            var game = GameData.Load(GameData.GameFolderIn(gameFolder) ?? throw new DirectoryNotFoundException(gameFolder), new List<string>(), _ => { });
            bool Exists(string m) => game.Find(@"meshes\" + m) != null;
            var oldIdx = GameIndex.FromFile(oldFile);
            var oldCats = EventCatalog.BuildAll(oldIdx, Exists, game.AllPaths);
            var oldNoCheck = EventCatalog.BuildAll(oldIdx, _ => true, game.AllPaths);
            var idx = GameIndex.Load(game, Console.WriteLine, Path.Combine(Dir, "indexdiff-cache.json"));
            var cats = EventCatalog.BuildAll(idx, Exists, game.AllPaths);
            int changes = 0;

            // patch archives: a file in two of them (the newest must win)
            var patches = Directory.GetFiles(game.DataFolder, "SeventySix - *Update*.ba2").OrderBy(f => f).ToList();
            var seen = new Dictionary<string, string>();
            var overlap = new List<string>();
            foreach (var p in patches)
                foreach (var e in Ba2Archive.Open(p).Entries)
                    if (seen.TryGetValue(e.Name, out var first)) overlap.Add($"{e.Name}  ({first} + {Path.GetFileName(p)})");
                    else seen[e.Name] = Path.GetFileName(p);
            sb.AppendLine($"== Patch archives: {string.Join(", ", patches.Select(Path.GetFileName))}; files in two: {overlap.Count}");
            foreach (var o in overlap.Take(40)) sb.AppendLine("  " + o);

            // picks whose model is gone in the new game files (but is in the live game the app is set to)
            var live = GameData.Load(GameData.FindGameFolder(Settings.Load().GameFolder) ?? throw new DirectoryNotFoundException("live game"), new List<string>(), _ => { });
            var gone = oldNoCheck.SelectMany(c => c.Entries.SelectMany(e => e.Models.Where(m => !Exists(m) && live.Find(@"meshes\" + m) != null)
                .Select(m => $"{c.Name}: {e.Name}: {m}"))).Distinct().ToList();
            sb.AppendLine($"== Pick models missing in the new game files: {gone.Count}");
            foreach (var g in gone.Take(60)) sb.AppendLine("  " + g);

            // categories: entries gained / lost / model count changed
            sb.AppendLine("== Catalog changes (old snapshot -> new game)");
            var oldBy = oldCats.ToDictionary(c => c.Section + "/" + c.Name);
            foreach (var c in cats)
            {
                var key = c.Section + "/" + c.Name;
                var o = oldBy.GetValueOrDefault(key)?.Entries.ToDictionary(e => e.Id, e => e) ?? new();
                var n = c.Entries.GroupBy(e => e.Id).ToDictionary(g => g.Key, g => g.First());
                var lines = new List<string>();
                foreach (var e in n.Values.Where(e => !o.ContainsKey(e.Id))) lines.Add($"  + {e.Name}  [{string.Join(", ", e.Models.Take(3))}]");
                foreach (var e in o.Values.Where(e => !n.ContainsKey(e.Id))) lines.Add($"  - {e.Name}");
                foreach (var e in n.Values.Where(e => o.TryGetValue(e.Id, out var x) && x.Models.Count != e.Models.Count))
                    lines.Add($"  ~ {e.Name}: {o[e.Id].Models.Count} -> {e.Models.Count} models");
                if (lines.Count == 0) continue;
                changes += lines.Count;
                sb.AppendLine($"{key}{(oldBy.ContainsKey(key) ? "" : " (NEW CATEGORY)")}");
                foreach (var l in lines) sb.AppendLine(l);
            }
            foreach (var k in oldBy.Keys.Where(k => !cats.Any(c => c.Section + "/" + c.Name == k))) { sb.AppendLine($"{k} (GONE)"); changes++; }

            // world records: new, or with another model / name
            var picked = cats.SelectMany(c => c.Entries.SelectMany(e => e.Models.Select(m => (m: m.ToLowerInvariant(), c: c.Name)))).ToLookup(x => x.m, x => x.c);
            string Where(EsmRecord r) => picked[r.Model.ToLowerInvariant()].Distinct().ToList() is { Count: > 0 } l ? "in " + string.Join(", ", l) : "NOT LISTED";
            var types = GameIndex.WorldTypes.Concat(new[] { "ARMO", "NPC_", "FURN", "DOOR", "MSTT" }).ToHashSet();
            var added = idx.Records.Where(r => types.Contains(r.Type) && !oldIdx.ById.ContainsKey(r.FormId)).ToList();
            sb.AppendLine($"== New records: {added.Count} (placed in the world: {added.Count(r => idx.Placed.GetValueOrDefault(r.FormId) > 0)})");
            foreach (var r in added.OrderByDescending(r => idx.Placed.GetValueOrDefault(r.FormId)).ThenBy(r => r.Type).ThenBy(r => r.EditorId))
                sb.AppendLine($"  {r.Type} {r.FormId:X8} {r.EditorId} \"{r.Name}\" placed={idx.Placed.GetValueOrDefault(r.FormId)} model={r.Model} -> {Where(r)}");
            var remodel = idx.Records.Where(r => types.Contains(r.Type) && oldIdx.ById.TryGetValue(r.FormId, out var x)
                && (!string.Equals(x.Model, r.Model, StringComparison.OrdinalIgnoreCase) || x.Name != r.Name)).ToList();
            sb.AppendLine($"== Changed model or name: {remodel.Count}");
            foreach (var r in remodel)
            {
                var x = oldIdx.ById[r.FormId];
                sb.AppendLine($"  {r.Type} {r.FormId:X8} {r.EditorId} \"{x.Name}\" -> \"{r.Name}\"  {x.Model} -> {r.Model}");
            }
            var moved = idx.Records.Where(r => types.Contains(r.Type) && oldIdx.Placed.GetValueOrDefault(r.FormId) > 0 && idx.Placed.GetValueOrDefault(r.FormId) == 0).ToList();
            sb.AppendLine($"== Placed before, not placed now: {moved.Count}");
            foreach (var r in moved.Take(80)) sb.AppendLine($"  {r.Type} {r.FormId:X8} {r.EditorId} \"{r.Name}\" was {oldIdx.Placed[r.FormId]}");
            sb.AppendLine($"records: {oldIdx.Records.Count} -> {idx.Records.Count}; categories {oldCats.Count} -> {cats.Count}; catalog changes: {changes}");
            File.WriteAllText(Path.Combine(Dir, "indexdiff.txt"), sb.ToString());
            Console.WriteLine($"overlap={overlap.Count} gone={gone.Count} new={added.Count} changed={remodel.Count} unplaced={moved.Count} catalog={changes}");
            return 0;
        }
        catch (Exception ex)
        {
            File.WriteAllText(Path.Combine(Dir, "indexdiff.txt"), sb + "ERROR " + ex);
            Console.WriteLine("ERROR " + ex.Message);
            return 1;
        }
    }

    /// <summary>--list: every category and entry with its models.</summary>
    /// <summary>--rules-test &lt;rules.json&gt;: builds the catalog with the rules in use and with the file's, and writes what
    /// changes to selftest\rules-test.txt ("~ Bosses: Brahmin: 7 -> 2 models"). Last line "changes: N", or "ERROR ...".</summary>
    public static int RulesTest(string file, string? oldFile = null)
    {
        var report = Path.Combine(Dir, "rules-test.txt");
        var (rules, error) = Rules.Parse(File.ReadAllText(file));
        if (rules == null) { File.WriteAllText(report, "ERROR " + error + Environment.NewLine); return 1; }
        // the rules to compare with: a given file (what is online now), else the ones in use
        if (oldFile != null)
        {
            var (old0, error0) = Rules.Parse(File.ReadAllText(oldFile));
            if (old0 == null) { File.WriteAllText(report, "ERROR in the old file: " + error0 + Environment.NewLine); return 1; }
            Rules.Use(old0, oldFile);
        }
        var (game, idx, before) = Load(_ => { });
        bool Exists(string m) => game.Find(@"meshes\" + m) != null;
        var (old, oldSource) = (Rules.Current, Rules.Source);
        Rules.Use(rules, "file");
        var after = EventCatalog.BuildAll(idx, Exists, game.AllPaths);
        Rules.Use(old, oldSource);
        var sb = new StringBuilder($"rules v{old.Version} ({oldSource}) -> v{rules.Version} ({file}){Environment.NewLine}");
        int changes = 0;
        void Say(string s) { sb.AppendLine(s); changes++; }
        static Dictionary<string, Entry> Entries(List<Category> cats) =>
            cats.SelectMany(c => c.Entries).GroupBy(e => e.Id).ToDictionary(g => g.Key, g => g.First());
        var (a, b) = (Entries(before), Entries(after));
        foreach (var c in after.Where(c => before.All(o => o.Name != c.Name))) Say($"+ category {c.Name} ({c.Entries.Count})");
        foreach (var c in before.Where(c => after.All(o => o.Name != c.Name))) Say($"- category {c.Name}");
        foreach (var c in after)
            if (before.FirstOrDefault(o => o.Name == c.Name) is Category o &&
                (o.Group != c.Group || o.Description != c.Description || o.DefaultStyle.GlowColor != c.DefaultStyle.GlowColor))
                Say($"~ category {c.Name}: group, colour or description");
        foreach (var (id, e) in b.Where(x => !a.ContainsKey(x.Key))) Say($"+ {e.Category}: {e.Name} ({e.Models.Count} models)");
        foreach (var (id, e) in a.Where(x => !b.ContainsKey(x.Key))) Say($"- {e.Category}: {e.Name}");
        foreach (var (id, e) in b.Where(x => a.ContainsKey(x.Key)))
        {
            var o = a[id];
            var added = e.Models.Except(o.Models).ToList();
            var gone = o.Models.Except(e.Models).ToList();
            if (added.Count + gone.Count > 0)
                Say($"~ {e.Category}: {e.Name}: {o.Models.Count} -> {e.Models.Count} models" +
                    string.Concat(added.Take(5).Select(m => $"{Environment.NewLine}      + {m}")) + string.Concat(gone.Take(5).Select(m => $"{Environment.NewLine}      - {m}")));
            else if (o.Name != e.Name || o.InGame != e.InGame || o.Detail != e.Detail || !(o.BeamModels ?? new()).SetEquals(e.BeamModels ?? new())
                     || string.Join("|", (o.PartNames ?? new()).OrderBy(p => p.Key)) != string.Join("|", (e.PartNames ?? new()).OrderBy(p => p.Key)))
                Say($"~ {e.Category}: {e.Name}: name, detail, beam or part names");
        }
        sb.AppendLine($"changes: {changes}");
        File.WriteAllText(report, sb.ToString());
        return 0;
    }

    public static int List()
    {
        var sb = new StringBuilder();
        var (_, _, cats) = Load(s => sb.AppendLine(s));
        foreach (var c in cats)
        {
            sb.AppendLine($"== {c.Name} ({c.Entries.Count})  section={c.Section} group={c.Group} colour={c.DefaultStyle.GlowColor}  {c.Description}");

            foreach (var e in c.Entries)
            {
                sb.AppendLine($"   {e.Name}  <{e.Id}>  [{e.Detail}] spots={e.Spots}  models: {string.Join(", ", e.Models)}  names: {string.Join(" · ", e.ItemNames)}");
                if (e.PreviewModel != null && e.PreviewModel != e.Models[0]) sb.AppendLine($"      preview: {e.PreviewModel}");
                if (e.BeamModels is { Count: > 0 }) sb.AppendLine($"      beam: {string.Join(", ", e.BeamModels.Order())}");
                if (e.PartNames is { Count: > 0 }) sb.AppendLine($"      parts: {string.Join(" | ", e.PartNames.OrderBy(p => p.Key).Select(p => p.Key + "=" + p.Value))}");
                if (e.Group is { Count: > 0 }) sb.AppendLine($"      group: {string.Join(", ", e.Group.Select(g => g.Id))}");
            }
        }
        File.WriteAllText(Path.Combine(Dir, "list.txt"), sb.ToString());
        return 0;
    }

    /// <summary>--selftest &lt;tested beacons folder&gt; &lt;entry ids, comma separated&gt;: compares materials and the beam
    /// with the in-game-tested Spooky Scorched Beacons files, then builds the given entries.</summary>
    public static int Run(string testedFolder, string ids)
    {
        var sb = new StringBuilder();
        void Log(string s) { sb.AppendLine(s); }
        int fails = 0;
        try
        {
            var (game, _, cats) = Load(Log);
            var tpl = game.Find(Materials.Template)!;
            var template = tpl.Archive.ReadFile(tpl);

            // 1. materials: same bytes as the tested through-walls beam / body glow, apart from the colour floats
            var purple = System.Drawing.Color.FromArgb(148, 32, 255);
            fails += Compare(Log, "beam.bgem", Materials.Beam(template, purple, true), Path.Combine(testedFolder, @"materials\spookybeacons\beam.bgem"));
            fails += Compare(Log, "bodyglow.bgem", Materials.Glow(template, purple, 40, true, additive: false), Path.Combine(testedFolder, @"materials\spookybeacons\bodyglow.bgem"));

            // 2. beam geometry: same as the tested head beam (z 150..1000, half width 12)
            var head = Directory.GetFiles(Path.Combine(testedFolder, "meshes"), "*.nif", SearchOption.AllDirectories)
                                .Select(p => (p, NifFile.Parse(File.ReadAllBytes(p))))
                                .FirstOrDefault(x => x.Item2.Blocks.Any(b => b.Type == "BSTriShape" && x.Item2.Strings[BitConverter.ToInt32(b.Data, 0)] == "SpookyBeam:0"));
            if (head.Item2 != null)
            {
                var tested = head.Item2.Blocks.First(b => b.Type == "BSTriShape" && head.Item2.Strings[BitConverter.ToInt32(b.Data, 0)] == "SpookyBeam:0").Data;
                var mine = NifPatch.BeamShape(BitConverter.ToInt32(tested, 0), BitConverter.ToInt32(tested, 116), BitConverter.ToInt32(tested, 120), 1000, 12, z0: 150);
                bool same = tested.AsSpan().SequenceEqual(mine);
                Log($"beam shape vs {Path.GetFileName(head.p)}: {(same ? "IDENTICAL" : "DIFFERENT")} ({mine.Length} / {tested.Length} bytes)");
                if (!same)
                {
                    fails++;
                    for (int i = 0; i < Math.Min(mine.Length, tested.Length); i++)
                        if (mine[i] != tested[i]) { Log($"   first difference at byte {i}"); break; }
                }
            }
            else { Log("no tested beam nif found"); fails++; }

            // 3. build the requested entries and check every output model reads back
            var project = new Project { ModName = "ItemFinderTest" };
            foreach (var id in ids.Split(',', StringSplitOptions.RemoveEmptyEntries)) project.Selected.Add(id.Trim());
            var outFile = Path.Combine(Dir, "ItemFinderTest.ba2");
            var res = Builder.Build(project, cats, game, outFile, Log);
            Log($"built {res.Models} models, {res.Failed} failed");
            foreach (var c in res.Conflicts) Log("  conflict: " + c);
            var arch = Ba2Archive.Open(outFile);
            foreach (var e in arch.Entries.Where(e => e.Name.EndsWith(".nif")))
            {
                var nif = NifFile.Parse(arch.ReadFile(e));
                Log($"  ok {e.Name}: {nif.Blocks.Count} blocks, children of root: {nif.Children(0).Count}");
                var outPath = Path.Combine(Dir, "out", e.Name);
                Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
                File.WriteAllBytes(outPath, arch.ReadFile(e));
            }
            Log($"materials: {string.Join(", ", arch.Entries.Where(e => e.Name.EndsWith(".bgem")).Select(e => e.Name))}");
        }
        catch (Exception ex) { Log("ERROR " + ex); fails++; }
        Log(fails == 0 ? "ALL OK" : $"{fails} problem(s)");
        File.WriteAllText(Path.Combine(Dir, "selftest.log"), sb.ToString());
        return fails == 0 ? 0 : 1;
    }

    /// <summary>--build &lt;project.json&gt; &lt;out.ba2&gt; [map]: builds a saved setup exactly like the app (map: only the
    /// Pip-Boy map, like Build & save with the ESP mod off), log in build.log.</summary>
    public static int Build(string projectFile, string outFile, bool mapOnly = false)
    {
        var sb = new StringBuilder();
        try
        {
            var (game, _, cats) = Load(s => sb.AppendLine(s));
            var project = Json.Read<Project>(projectFile) ?? throw new InvalidDataException("can't read " + projectFile);
            project.Upgrade();
            var (em, eb) = Builder.Estimate(project, cats, game);
            sb.AppendLine($"estimate: {em} models, {eb / 1_000_000} MB");
            if (mapOnly)
            {
                var m = Builder.BuildMap(project, cats, game, Builder.MapArchiveFor(outFile, project), s => sb.AppendLine(s));
                sb.AppendLine($"map only: {m.MapArchive ?? "(none)"}, mod written: {File.Exists(outFile)}");
                File.WriteAllText(Path.Combine(Dir, "build.log"), sb.ToString());
                return 0;
            }
            var r = Builder.Build(project, cats, game, outFile, s => sb.AppendLine(s));
            sb.AppendLine($"built {r.Models} models, {r.Failed} failed");
            foreach (var c in r.Conflicts) sb.AppendLine("conflict: " + c);
        }
        catch (Exception ex) { sb.AppendLine("ERROR " + ex); }
        File.WriteAllText(Path.Combine(Dir, "build.log"), sb.ToString());
        return 0;
    }

    /// <summary>--stress: ticks every entry of every category, builds, and checks every output model:
    /// re-parses it and verifies all node children / shape refs point inside the file. Log: stress.log.</summary>
    /// <param name="projectFile">Looks to use (e.g. every feature on); every entry gets ticked either way.</param>
    /// <summary>--layertest &lt;log&gt;: each layer and effect built on a few typical items (a bobblehead, a carrot plant, a
    /// Scorched), and the built models read back: the layer's own blocks must be there (stress only checks that the files
    /// aren't broken). Last line "ALL PASSED".</summary>
    public static int LayerTest(string logPath)
    {
        var lines = new List<string>();
        int failed = 0;
        void Check(bool ok, string what) { lines.Add((ok ? "  ok   " : "  FAIL ") + what); if (!ok) failed++; }
        try
        {
            var (game, _, cats) = Load(_ => { });
            Entry? Find(string cat, string? id = null) => cats.FirstOrDefault(c => c.Name == cat)?.Entries.FirstOrDefault(e => id == null || e.Id == id);
            var bob = Find("Bobbleheads");
            var carrot = Find("Plants (all)", "name:Plants (all):carrot");
            var scorched = Find("Scorched");
            Check(bob != null && carrot != null && scorched != null, "test items found (a bobblehead, Carrot, a Scorched)");
            if (bob == null || carrot == null || scorched == null) throw new Exception("test items missing");
            var outFile = Path.Combine(Dir, "layertest.ba2");

            // builds the entry with this look; what the entry's built models hold: block names and block types, and the archive's files
            (HashSet<string> Names, HashSet<string> Types, List<(string Name, string Type)> Named, HashSet<string> Files) Build(Entry e, Action<Style> look, bool everyAngle = false, bool everyAngleEnemies = false)
            {
                var style = new Style { Glow = true, Beam = false, Icon = "" };
                look(style);
                var p = new Project();
                p.Upgrade();
                p.Selected.Add(e.Id);
                p.CategoryStyles[e.Category] = style;
                var r = Builder.Build(p, cats, game, outFile, _ => { }, everyAngle: everyAngle, everyAngleEnemies: everyAngleEnemies);
                if (r.Failed > 0 || r.Models == 0) throw new Exception($"{e.Name}: built {r.Models}, {r.Failed} failed");
                var arch = Ba2Archive.Open(outFile);
                var names = new HashSet<string>(StringComparer.Ordinal);
                var types = new HashSet<string>(StringComparer.Ordinal);
                var named = new List<(string, string)>();
                foreach (var f in arch.Entries.Where(f => f.Name.EndsWith(".nif")))
                {
                    var nif = NifFile.Parse(arch.ReadFile(f));
                    for (int i = 0; i < nif.Blocks.Count; i++)
                    {
                        var ty = nif.TypeOf(i);
                        types.Add(ty);
                        if (nif.Blocks[i].Data.Length >= 4 && (nif.IsNode(i) || nif.IsShape(i))
                            && nif.Strings.ElementAtOrDefault(BitConverter.ToInt32(nif.Blocks[i].Data, 0)) is string s)
                        { names.Add(s); named.Add((s, ty)); }
                    }
                }
                return (names, types, named, arch.Entries.Select(f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase));
            }
            static bool Ours(HashSet<string> names) => names.Any(n => n.StartsWith("ESPMaker") || n.StartsWith("ItemFinder"));

            lines.Add("layers (bobblehead)");
            var plain = Build(bob, _ => { });
            Check(!Ours(plain.Names), "glow only: no layer blocks (the check below would notice a missing one)");
            Check(Build(bob, s => s.Beam = true).Names.Contains("ItemFinderBeam"), "Beam");
            Check(Build(bob, s => s.Arrow = true).Names.Contains("ESPMakerArrow"), "Arrow");
            Check(Build(bob, s => s.Icon = "star").Names.Contains("ItemFinderIcon"), "Icon (picture)");
            Check(Build(bob, s => { s.Icon = "star"; s.Icon3D = true; }).Names.Contains("ItemFinderIcon3D"), "Icon (3D)");
            Check(Build(bob, s => s.Icon = "model:pumpkin").Names.Contains("ItemFinderModel"), "3D model");
            Check(Build(bob, s => s.Copy = true).Names.Contains("ESPMakerCopy"), "Item copy");
            Check(Build(bob, s => { s.Label = true; s.LabelText = "Test"; }).Names.Contains("ESPMakerLabel"), "Text (name label)");
            var ping = Build(bob, s => s.PingRange = 15);
            Check(ping.Names.Contains("ESPMakerPing") && ping.Files.Contains(@"textures\itemfinder\ping.dds"), "Ping: the ring and its texture");
            var ball = Build(bob, s => { s.PickRange = 10; s.PickShow = true; });
            Check(ball.Names.Contains("ESPMakerPickZone"), "Pick-up zone Ball");

            lines.Add("effects (bobblehead)");
            Check(Build(bob, s => s.GlowFx.Pulse = true).Types.Contains("BSEffectShaderPropertyFloatController"), "Pulse: a strength controller");
            Check(Build(bob, s => s.GlowFx.Rainbow = true).Types.Contains("BSEffectShaderPropertyColorController"), "Rainbow: a colour controller");
            Check(Build(bob, s => { s.Icon = "model:pumpkin"; s.IconFx.Spin = true; }).Types.Contains("NiTransformController"), "Spin: a turning controller");
            var bobModel = Build(bob, s => { s.Icon = "model:pumpkin"; s.IconFx.Bob = true; });
            Check(bobModel.Names.Any(n => n.StartsWith("ESPMakerMove")) && bobModel.Types.Contains("NiTransformController"), "Bob on a 3D model: a moving node with its controller");
            Check(Build(bob, s => { s.Icon = "star"; s.IconFx.Bob = true; }).Names.Any(n => n.StartsWith("ESPMakerBob")), "Bob on a picture icon: its own bobbing node");
            Check(Build(bob, s => { s.Icon = "star"; s.IconFx.HideAfter = 30; }).Names.Contains("ESPMakerTimedIcon"), "Hide after: the timed icon");

            lines.Add("plant and creature");
            var mat = Build(carrot, s => { s.PickRange = 10; s.PickMat = true; s.PickShow = true; });
            Check(mat.Names.Contains("ESPMakerPickZone"), "Pick-up zone Mat on a plant");
            Check(Build(carrot, s => s.PingRange = 15).Names.Contains("ESPMakerPing"), "Ping on a plant");
            var label = Build(scorched, s => { s.Label = true; s.LabelText = "Test"; });
            Check(label.Named.Any(x => x.Name == "ESPMakerLabel" && x.Type == "BSTriShape") && !label.Named.Any(x => x.Name == "ESPMakerLabel" && x.Type == "NiBillboardNode"),
                "Text on a creature: an upright sign, not a billboard (the game can't turn those on creatures)");
            var spin = Build(scorched, s => { s.Icon = "model:pumpkin"; s.IconFx.Spin = true; });
            Check(!spin.Types.Contains("NiTransformController") || !spin.Names.Any(n => n.StartsWith("ESPMakerMove")), "Spin on a creature: left out (greyed out in the editor)");

            lines.Add("reveal (rules revealModels)");
            if (Find("Gleaming Depths (raid)", "event:gleaming depths (raid):fuel canister") is { } fuel)
            {
                var rv = Build(fuel, s => { s.PickRange = 15; s.PickMat = true; s.PickShow = true; });
                Check(rv.Names.Contains("ESPMakerReveal0") && rv.Names.Contains("ESPMakerPickZone") && rv.Types.Contains("BSBehaviorGraphExtraData"),
                    "Fuel Canister: glow and zone hidden until the autoplay timer shows them (raid deposit dummies stay dark)");
            }
            else Check(false, "Fuel Canister entry found");
            Check(!Ours(Build(bob, _ => { }).Names), "other models: no reveal");
            lines.Add("bounds of glow copies (every angle on: 30 m, or the game drops them behind a roof; off: the item's)");
            foreach (var fungus in cats.First(c => c.Name == "Plants (all)").Entries.Where(e => e.Name.StartsWith("Brain Fungus", StringComparison.OrdinalIgnoreCase)).Append(bob))
            {
                List<(float Sphere, float Half, bool Skinned)> Bounds(Action<Style> look, bool everyAngle = true)
                {
                    Build(fungus, look, everyAngle, !everyAngle); // the enemy switch the other way: it must not matter
                    var arch = Ba2Archive.Open(outFile);
                    var found = new List<(float, float, bool)>();
                    foreach (var f in arch.Entries.Where(f => f.Name.EndsWith(".nif")))
                    {
                        var nif = NifFile.Parse(arch.ReadFile(f));
                        for (int i = 0; i < nif.Blocks.Count; i++)
                            if (nif.IsShape(i) && nif.Blocks[i].Data is var d && nif.Strings.ElementAtOrDefault(BitConverter.ToInt32(d, 0))?.EndsWith("_IFGlow") == true)
                            {
                                var bx = NifFile.Box(d);
                                found.Add((BitConverter.ToSingle(d, NifFile.AvObjectEnd(d) + 12), Math.Min(bx.HX, Math.Min(bx.HY, bx.HZ)), BitConverter.ToInt32(d, NifFile.ShapeRefs(d)) >= 0));
                            }
                    }
                    return found;
                }
                bool Big((float Sphere, float Half, bool Skinned) x) => !x.Skinned && x.Sphere >= NifPatch.XrayBounds && x.Half >= NifPatch.XrayBounds;
                foreach (var (what, look) in new (string, Action<Style>)[] { ("outline", _ => { }), ("fill", s => s.GlowFill = true),
                    ("Bright + X-ray", s => { s.Glow = false; s.Brighten = true; }), ("Off + X-ray", s => { s.Glow = false; s.OwnXray = true; }) })
                {
                    var on = Bounds(look);
                    Check(on.Count > 0 && on.All(Big), $"{fungus.Name}, {what}: {on.Count(Big)} of {on.Count} copies big");
                }
                var normal = Bounds(_ => { }, false);
                Check(normal.Count > 0 && !normal.Any(Big), $"{fungus.Name}, every angle off: bounds as the item's");
                var off = Bounds(s => s.GlowFx.Walls = false);
                Check(off.Count > 0 && !off.Any(Big), $"{fungus.Name}, X-ray off: bounds as the item's");
            }
            lines.Add("bone bounds of animated glow copies (creatures: every angle on: 30 m; the body itself and off: as the game's)");
            foreach (var creature in new[] { scorched }.Concat(cats.Where(c => c.Section == "ENEMIES").SelectMany(c => c.Entries).Where(e => e.Name is "Super Mutant" or "Mole Rat" or "Protectron").Take(3)))
            {
                // smallest and biggest bone radius of every animated part: the glow copies, and the game's own parts
                (List<(float Min, float Max)> Glow, List<(float Min, float Max)> Body) Bones(Action<Style> look, bool everyAngle)
                {
                    Build(creature, look, !everyAngle, everyAngle); // the item switch the other way: it must not matter
                    var arch = Ba2Archive.Open(outFile);
                    var glow = new List<(float, float)>(); var body = new List<(float, float)>();
                    foreach (var f in arch.Entries.Where(f => f.Name.EndsWith(".nif")))
                    {
                        var nif = NifFile.Parse(arch.ReadFile(f));
                        for (int i = 0; i < nif.Blocks.Count; i++)
                        {
                            if (!nif.IsShape(i)) continue;
                            var d = nif.Blocks[i].Data;
                            int skin = BitConverter.ToInt32(d, NifFile.ShapeRefs(d));
                            if (nif.TypeOf(skin) != "BSSkin::Instance") continue;
                            var bd = nif.Blocks[BitConverter.ToInt32(nif.Blocks[skin].Data, 4)].Data;
                            var radii = Enumerable.Range(0, BitConverter.ToInt32(bd, 0)).Select(k => BitConverter.ToSingle(bd, 4 + 68 * k + 12)).ToList();
                            if (radii.Count == 0) continue;
                            bool ours = nif.Strings.ElementAtOrDefault(BitConverter.ToInt32(d, 0))?.EndsWith("_IFGlow") == true;
                            (ours ? glow : body).Add((radii.Min(), radii.Max()));
                        }
                    }
                    return (glow, body);
                }
                var on = Bones(_ => { }, true);
                var no = Bones(_ => { }, false);
                var walls = Bones(s => s.GlowFx.Walls = false, true);
                Check(on.Glow.Count > 0 && on.Glow.All(x => x.Min >= NifPatch.XrayBounds), $"{creature.Name}: {on.Glow.Count(x => x.Min >= NifPatch.XrayBounds)} of {on.Glow.Count} glow copies big");
                Check(on.Body.Count > 0 && on.Body.SequenceEqual(no.Body), $"{creature.Name}: {on.Body.Count} body parts keep their bounds");
                Check(no.Glow.Count == on.Glow.Count && no.Glow.All(x => x.Min < NifPatch.XrayBounds), $"{creature.Name}, every angle off: bounds as the game's");
                Check(walls.Glow.Count > 0 && walls.Glow.All(x => x.Min < NifPatch.XrayBounds), $"{creature.Name}, X-ray off: bounds as the game's");
            }
            File.Delete(outFile);
        }
        catch (Exception ex) { lines.Add("  FAIL " + ex.Message); failed++; }
        lines.Add(failed == 0 ? "ALL PASSED" : $"{failed} FAILED");
        File.WriteAllLines(logPath, lines);
        return failed == 0 ? 0 : 1;
    }

    public static int Stress(string? projectFile = null)
    {
        var sb = new StringBuilder();
        int bad = 0;
        try
        {
            var (game, _, cats) = Load(s => sb.AppendLine(s));
            var project = projectFile != null ? Json.Read<Project>(projectFile) ?? new Project() : new Project();
            project.Upgrade();
            foreach (var e in cats.SelectMany(c => c.Entries)) project.Selected.Add(e.Id);
            var outFile = Path.Combine(Dir, "stress.ba2");
            var log = new List<string>();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var r = Builder.Build(project, cats, game, outFile, log.Add);
            File.WriteAllLines(Path.Combine(Dir, "stress-build.log"), log);
            sb.AppendLine($"built {r.Models} models, {r.Failed} failed in {sw.Elapsed.TotalSeconds:F1} s, archive {new FileInfo(outFile).Length / 1048576.0:F1} MB");
            foreach (var g in log.Where(l => l.Contains("could not be changed") || l.Contains("not found")).GroupBy(l => System.Text.RegularExpressions.Regex.Replace(l, @"^.*?(could not be changed|not found)", "$1")).OrderByDescending(g => g.Count()))
                sb.AppendLine($"  {g.Count(),5} x {g.Key}   e.g. {g.First().Trim()}");
            foreach (var g in log.Where(l => l.Contains(" - ") && !l.Contains("could not")).Select(l => l[(l.LastIndexOf(" - ") + 3)..])
                                 .SelectMany(l => l.Split(", ")).Where(p => !p.StartsWith("glow on") && p != "beam")
                                 .GroupBy(p => System.Text.RegularExpressions.Regex.Replace(p, @"\d+", "N")).OrderByDescending(g => g.Count()))
                sb.AppendLine($"  note {g.Count(),5} x {g.Key}");
            var arch = Ba2Archive.Open(outFile);
            int checkedModels = 0;
            foreach (var e in arch.Entries.Where(e => e.Name.EndsWith(".nif")))
            {
                string? problem = null;
                try
                {
                    var nif = NifFile.Parse(arch.ReadFile(e));
                    int n = nif.Blocks.Count;
                    for (int i = 0; i < n && problem == null; i++)
                    {
                        if (nif.IsNode(i))
                            foreach (var k in nif.Children(i))
                            {
                                if (k < -1 || k >= n) problem = $"node {i} child {k} out of range";
                                else if (k >= 0 && nif.IsShape(k) && NifPatch.IsEditorOnly(nif.Strings.ElementAtOrDefault(BitConverter.ToInt32(nif.Blocks[k].Data, 0)) ?? ""))
                                    problem = $"node {i} still holds editor marker {k}";
                            }
                        if (nif.IsShape(i))
                        {
                            var b = nif.Blocks[i].Data;
                            int rr = NifFile.ShapeRefs(b);
                            for (int j = 0; j < 3; j++) { int v = BitConverter.ToInt32(b, rr + 4 * j); if (v < -1 || v >= n) problem = $"shape {i} ref {j} = {v} out of range"; }
                        }
                        // motion controllers: next / target / interpolator in range, interpolator -> its data, each block before what it points at
                        string ty = nif.TypeOf(i);
                        // only ours: the game's own controllers follow other rules (target earlier or later, no data)
                        bool ours = ty is "BSEffectShaderPropertyFloatController" or "BSEffectShaderPropertyColorController" or "NiTransformController" && problem == null
                                    && nif.Blocks[i].Data.Length >= 26 && BitConverter.ToInt32(nif.Blocks[i].Data, 22) is int tg && tg >= 0 && tg < n
                                    && (nif.TypeOf(tg) == "BSEffectShaderProperty" && nif.Strings.ElementAtOrDefault(BitConverter.ToInt32(nif.Blocks[tg].Data, 0))?.StartsWith(@"materials\itemfinder\", StringComparison.OrdinalIgnoreCase) == true
                                        || nif.Strings.ElementAtOrDefault(BitConverter.ToInt32(nif.Blocks[tg].Data, 0))?.StartsWith("ESPMakerMove") == true);
                        if (ours)
                        {
                            var b = nif.Blocks[i].Data;
                            int next = BitConverter.ToInt32(b, 0), target = BitConverter.ToInt32(b, 22), interp = BitConverter.ToInt32(b, 26);
                            string want = ty == "NiTransformController" ? "NiTransformInterpolator" : ty.Contains("Color") ? "NiPoint3Interpolator" : "NiFloatInterpolator";
                            string data = want switch { "NiTransformInterpolator" => "NiTransformData", "NiPoint3Interpolator" => "NiPosData", _ => "NiFloatData" };
                            if (next != -1 && (next <= i || next >= n)) problem = $"controller {i} next {next}";
                            else if (target < 0 || target >= i) problem = $"controller {i} target {target}";
                            else if (b.Length < 30 || nif.TypeOf(interp) != want || interp <= i) problem = $"controller {i} interpolator {interp} ({nif.TypeOf(interp)})";
                            else if (nif.TypeOf(BitConverter.ToInt32(nif.Blocks[interp].Data, nif.Blocks[interp].Data.Length - 4)) != data) problem = $"interpolator {interp} has no {data}";
                        }
                    }
                    int beams = nif.Strings.Count(s => s == "ItemFinderBeam");
                    if (beams > 1) problem ??= $"{beams} beams"; // creature parts other than the body get none
                }
                catch (Exception ex) { problem = ex.Message; }
                checkedModels++;
                if (problem != null) { bad++; sb.AppendLine($"  BAD {e.Name}: {problem}"); }
            }
            sb.AppendLine($"checked {checkedModels} output models, {bad} bad");
        }
        catch (Exception ex) { sb.AppendLine("ERROR " + ex); bad++; }
        File.WriteAllText(Path.Combine(Dir, "stress.log"), sb.ToString());
        return bad == 0 ? 0 : 1;
    }

    /// <summary>--previewall: every model of every entry through the Item look preview (load, patch, draw one small view).
    /// Counts crashes, the "can't change" note, empty pictures and the slowest. Log: previewall.log.</summary>
    public static int PreviewAll(string? projectFile = null)
    {
        var sb = new StringBuilder();
        var errors = new Dictionary<string, List<string>>();
        var notes = new Dictionary<string, List<string>>();
        var mods = new Dictionary<string, List<string>>(); // caused by other installed mods (e.g. a mod that empties doors): not counted
        var blank = new List<string>();
        var slow = new List<(long Ms, string Name)>();
        int done = 0;
        void Add(Dictionary<string, List<string>> d, string key, string what) { if (!d.TryGetValue(key, out var l)) d[key] = l = new(); l.Add(what); }
        try
        {
            var (game, _, cats) = Load(s => { });
            var project = projectFile != null ? Json.Read<Project>(projectFile) ?? new Project() : new Project();
            project.Upgrade();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in cats)
                foreach (var e in c.Entries.Where(e => e.Group == null))
                {
                    var st = project.StyleOf(e, c);
                    foreach (var model in e.Models.Where(seen.Add))
                    {
                        var sw = System.Diagnostics.Stopwatch.StartNew();
                        try
                        {
                            var scene = ModelPreview.Load(game, model, st, e.NoIcon, e.Harvestable, true, project.KeepOtherMods, e.Name);
                            var (min, max) = (scene.Min, scene.Max);
                            float r = Math.Max(1f, 0.5f * MathF.Sqrt((max.X - min.X) * (max.X - min.X) + (max.Y - min.Y) * (max.Y - min.Y) + (max.Z - min.Z) * (max.Z - min.Z)));
                            using var bmp = PreviewRenderer.Render(scene, st, 96, 96, -0.9f, 0.35f, ((min.X + max.X) / 2, (min.Y + max.Y) / 2, (min.Z + max.Z) / 2), r / MathF.Sin(18 * MathF.PI / 180));
                            var corner = bmp.GetPixel(0, 0);
                            bool empty = true;
                            for (int y = 0; y < 96 && empty; y++) for (int x = 0; x < 96 && empty; x++) empty = bmp.GetPixel(x, y) == corner;
                            if (empty) blank.Add($"{e.Name}: {model}");
                            if (scene.Note.Contains(".ba2")) Add(mods, "NOTE " + scene.Note, $"{e.Name}: {model}");
                            else if (scene.Note != "") Add(notes, System.Text.RegularExpressions.Regex.Replace(scene.Note, @"[^ ]+\.ba2", "<mod>.ba2"), $"{e.Name}: {model}");
                        }
                        catch (Exception ex) when (ex.Message.Contains(".ba2")) { Add(mods, "ERROR " + ex.Message, $"{e.Name}: {model}"); }
                        catch (Exception ex) { Add(errors, ex.GetType().Name + ": " + ex.Message, $"{e.Name}: {model}"); }
                        slow.Add((sw.ElapsedMilliseconds, model));
                        done++;
                    }
                }
        }
        catch (Exception ex) { sb.AppendLine("ERROR " + ex); }
        sb.AppendLine($"{done} models, {errors.Values.Sum(l => l.Count)} failed to show, {notes.Values.Sum(l => l.Count)} with a note, {blank.Count} empty pictures, {mods.Values.Sum(l => l.Count)} from other mods (not counted)");
        foreach (var (k, l) in errors.OrderByDescending(kv => kv.Value.Count)) { sb.AppendLine($"  ERROR {l.Count} x {k}"); foreach (var w in l.Take(40)) sb.AppendLine("     " + w); }
        foreach (var (k, l) in notes.OrderByDescending(kv => kv.Value.Count)) { sb.AppendLine($"  NOTE {l.Count} x {k}"); foreach (var w in l.Take(40)) sb.AppendLine("     " + w); }
        foreach (var w in blank.Take(40)) sb.AppendLine("  EMPTY " + w);
        foreach (var (k, l) in mods) { sb.AppendLine($"  MOD {l.Count} x {k}"); foreach (var w in l.Take(40)) sb.AppendLine("     " + w); }
        foreach (var (ms, m) in slow.OrderByDescending(x => x.Ms).Take(5)) sb.AppendLine($"  slow {ms} ms {m}");
        File.WriteAllText(Path.Combine(Dir, "previewall.log"), sb.ToString());
        return 0;
    }

#if DEVTOOLS
    /// <summary>--installtest &lt;empty sandbox folder&gt;: Install / Uninstall on a made-up game folder and ini (never the real
    /// ones). Log: installtest.log.</summary>
    public static int InstallTest(string sandbox)
    {
        var log = new List<string>();
        int failed = 0;
        void Check(bool ok, string what) { log.Add((ok ? "  ok   " : "  FAIL ") + what); if (!ok) failed++; }
        var quiet = new Action<string>(_ => { });
        try
        {
            var folder = Path.Combine(sandbox, "game");
            var data = Directory.CreateDirectory(Path.Combine(folder, "Data")).FullName;
            File.WriteAllBytes(Path.Combine(folder, "Fallout76.exe"), Array.Empty<byte>());
            var built = Directory.CreateDirectory(Path.Combine(sandbox, "built")).FullName;
            string a = Path.Combine(built, "Mine.ba2"), t = Path.Combine(built, "Mine - Textures.ba2");
            File.WriteAllText(a, "new"); File.WriteAllText(t, "tex");
            var ini = GameData.TestIni = Path.Combine(sandbox, "ini", "Fallout76Custom.ini");
            var g = GameData.Load(folder, new List<string>(), quiet);
            string List() => File.ReadAllLines(ini).First(l => l.StartsWith("sResourceArchive2List", StringComparison.OrdinalIgnoreCase));
            void Reset(string? text = null)
            {
                foreach (var f in Directory.GetFiles(data)) File.Delete(f);
                Directory.CreateDirectory(Path.GetDirectoryName(ini)!);
                foreach (var f in Directory.GetFiles(Path.GetDirectoryName(ini)!)) File.Delete(f);
                if (text != null) File.WriteAllText(ini, text);
            }

            log.Add("no ini yet");
            g.Install(new[] { a, t }, Array.Empty<string>(), quiet);
            Check(File.Exists(Path.Combine(data, "Mine.ba2")) && File.Exists(Path.Combine(data, "Mine - Textures.ba2")), "both archives copied to Data");
            Check(List() == "sResourceArchive2List=Mine.ba2,Mine - Textures.ba2", "ini made, both listed: " + List());
            Check(File.ReadAllLines(ini).Contains("[Archive]") && File.ReadAllLines(ini).Contains("bInvalidateOlderFiles=1"), "ini has the usual mod setup");

            log.Add("ini with other mods");
            const string text = "[General]\r\nsStartingConsoleCommand=x\r\n\r\n[Archive]\r\n; my mods\r\nsResourceArchive2List= Other.ba2 , Another.ba2\r\nbInvalidateOlderFiles=1\r\n\r\n[Display]\r\nfoo=1\r\n";
            Reset(text);
            File.WriteAllText(Path.Combine(data, "Other.ba2"), "other");
            g.Install(new[] { a }, Array.Empty<string>(), quiet);
            Check(List() == "sResourceArchive2List=Other.ba2,Another.ba2,Mine.ba2", "ours last, others kept: " + List());
            Check(File.ReadAllText(ini + ".before-espmaker") == text, "backup is the file as it was");
            Check(File.ReadAllLines(ini).Length == text.Split("\r\n").Length - 1 && File.ReadAllLines(ini).Contains("; my mods") && File.ReadAllLines(ini).Contains("foo=1"), "every other line kept");
            g.Install(new[] { a }, Array.Empty<string>(), quiet);
            Check(List() == "sResourceArchive2List=Other.ba2,Another.ba2,Mine.ba2", "installed again: not listed twice");
            Check(File.ReadAllText(ini + ".before-espmaker") == text, "second install keeps the first backup");
            Reset("[Archive]\r\nsResourceArchive2List=Other.ba2,Mine.ba2,Another.ba2\r\n");
            g.Install(new[] { a, t }, Array.Empty<string>(), quiet);
            Check(List() == "sResourceArchive2List=Other.ba2,Mine.ba2,Mine - Textures.ba2,Another.ba2", "moved by the player: keeps its place, new texture archive right after it: " + List());
            Reset(text);
            File.WriteAllText(Path.Combine(data, "Other.ba2"), "other");
            g.Install(new[] { a, t }, Array.Empty<string>(), quiet);
            g.Install(new[] { a }, new[] { "Mine - Textures.ba2" }, quiet);
            Check(!File.Exists(Path.Combine(data, "Mine - Textures.ba2")) && !List().Contains("Textures"), "texture archive no longer needed: gone from Data and ini");
            g.Uninstall(new[] { "mine.BA2" }, quiet);
            Check(!File.Exists(Path.Combine(data, "Mine.ba2")) && List() == "sResourceArchive2List=Other.ba2,Another.ba2", "uninstall (any case): ours gone, others kept: " + List());
            Check(File.Exists(Path.Combine(data, "Other.ba2")), "other mod's file untouched");
            Check(File.ReadAllLines(ini).Contains("; my mods") && File.ReadAllLines(ini).Contains("foo=1"), "other lines still there");

            log.Add("odd inis");
            Reset("[Archive]\r\nbInvalidateOlderFiles=1\r\n");
            g.Install(new[] { a }, Array.Empty<string>(), quiet);
            Check(File.ReadAllLines(ini)[1] == "sResourceArchive2List=Mine.ba2", "no list line: added under [Archive]");
            Reset("[General]\r\nfoo=1\r\n");
            g.Install(new[] { a }, Array.Empty<string>(), quiet);
            var noArch = File.ReadAllLines(ini);
            Check(Array.IndexOf(noArch, "[Archive]") >= 0 && Array.IndexOf(noArch, "sResourceArchive2List=Mine.ba2") == Array.IndexOf(noArch, "[Archive]") + 1, "no [Archive] section: added");
            Reset("[archive]\r\nSRESOURCEARCHIVE2LIST=Other.ba2\r\n");
            g.Install(new[] { a }, Array.Empty<string>(), quiet);
            Check(List() == "sResourceArchive2List=Other.ba2,Mine.ba2", "other letter case: same line used");
            Reset("[Archive]\r\nsResourceArchive2List=\r\n");
            g.Install(new[] { a }, Array.Empty<string>(), quiet);
            Check(List() == "sResourceArchive2List=Mine.ba2", "empty list: no stray comma");
            g.Uninstall(new[] { "Mine.ba2" }, quiet);
            Check(List() == "sResourceArchive2List=", "last mod out: empty list");
            Reset("﻿[Archive]\r\nsResourceArchive2List=Other.ba2\r\n");
            g.Install(new[] { a }, Array.Empty<string>(), quiet);
            Check(List() == "sResourceArchive2List=Other.ba2,Mine.ba2", "ini with a byte order mark");
            Reset();
            File.WriteAllBytes(ini, Encoding.Latin1.GetBytes("[Archive]\r\n; café\r\nsResourceArchive2List=Other.ba2\r\n"));
            g.Install(new[] { a }, Array.Empty<string>(), quiet);
            Check(File.ReadAllBytes(ini).AsSpan().IndexOf(Encoding.Latin1.GetBytes("café")) >= 0, "non-UTF-8 comment survives");
            g.Uninstall(new[] { "Mine.ba2" }, quiet);
            Check(File.ReadAllBytes(ini).AsSpan().IndexOf(Encoding.Latin1.GetBytes("café")) >= 0, "...and an uninstall");
            Reset("[Archive]\r\nsResourceArchive2List=Other.ba2\r\nsResourceArchive2List=Second.ba2\r\n");
            g.Install(new[] { a }, Array.Empty<string>(), quiet);
            Check(File.ReadAllLines(ini).Where(l => l.StartsWith("sResourceArchive2List")).All(l => l.EndsWith(",Mine.ba2")), "two list lines: ours on both");
            g.Uninstall(new[] { "Mine.ba2" }, quiet);
            Check(!File.ReadAllText(ini).Contains("Mine.ba2") && File.ReadAllText(ini).Contains("Other.ba2") && File.ReadAllText(ini).Contains("Second.ba2"), "two list lines: uninstall clears both");
            Reset();
            g.Uninstall(new[] { "Mine.ba2" }, quiet);
            Check(!File.Exists(ini), "uninstall with no ini: nothing made, no error");

            log.Add("mod manager");
            Reset("[General]\r\nsStartingConsoleCommand=x\r\n[Archive]\r\nsResourceArchive2List=A.ba2,B.ba2\r\nbInvalidateOlderFiles=1\r\n");
            g.WriteArchiveList(new[] { "B.ba2", "C.ba2" }, quiet);
            Check(List() == "sResourceArchive2List=B.ba2,C.ba2" && File.ReadAllText(ini).Contains("sStartingConsoleCommand=x") && File.ReadAllText(ini).Contains("bInvalidateOlderFiles=1"), "new order written, other lines kept");
            Check(File.ReadAllText(ini + ".modmanager-backup").Contains("A.ba2,B.ba2"), "backup holds the old list");
            g.WriteArchiveList(Array.Empty<string>(), quiet);
            Check(List() == "sResourceArchive2List=", "all off: empty list");
            Reset();
            g.WriteArchiveList(new[] { "A.ba2" }, quiet);
            Check(List() == "sResourceArchive2List=A.ba2", "no ini: made with the list");
            Check(g.ModArchivesInData().All(n => !n.StartsWith("SeventySix - ")), "Data scan skips the game's own archives");

            log.Add("install from a download: loose files");
            {
                string Zip(string name, params (string Path, string Text)[] files)
                {
                    var z = Path.Combine(sandbox, "dl", name);
                    Directory.CreateDirectory(Path.GetDirectoryName(z)!);
                    if (File.Exists(z)) File.Delete(z);
                    using var arc = System.IO.Compression.ZipFile.Open(z, System.IO.Compression.ZipArchiveMode.Create);
                    foreach (var (p, t) in files) using (var w = new StreamWriter(arc.CreateEntry(p).Open())) w.Write(t);
                    return z;
                }
                string D(string rel) => Path.Combine(data, rel);
                string Dirs() => File.ReadAllLines(ini).FirstOrDefault(l => l.StartsWith("sResourceDataDirsFinal", StringComparison.OrdinalIgnoreCase)) ?? "(none)";
                int Asked() => ModInstall.TestTold.Count(t => t.Contains("sResourceDataDirsFinal"));
                ModInstall.TestAnswer = _ => true;
                try
                {
                    Reset("[Archive]\r\nsResourceDataDirsFinal=STRINGS\\\r\nsResourceArchive2List=Other.ba2\r\n");
                    var hud = Zip("Cool HUD 990001 1.0 2026-12-01T10-00Z abcDEF123.zip", ("Cool HUD/Data/CoolHud.ba2", "ba2 v1"), ("Cool HUD/Data/Interface/coolhud.swf", "swf v1"),
                        ("Cool HUD/Data/coolhud.ini", "defaults"), ("Cool HUD/readme.txt", "read me"), ("Cool HUD/dxgi.dll", "dll"));
                    var got = ModInstall.Install(null!, g, hud, quiet);
                    Check(got.SequenceEqual(new[] { "CoolHud.ba2" }) && File.ReadAllText(D("CoolHud.ba2")) == "ba2 v1", ".ba2 from the Data folder installed");
                    Check(File.ReadAllText(D(@"Interface\coolhud.swf")) == "swf v1" && File.ReadAllText(D("coolhud.ini")) == "defaults", "loose files keep their folders in Data");
                    Check(!File.Exists(D("readme.txt")) && !File.Exists(D("dxgi.dll")) && !File.Exists(Path.Combine(folder, "dxgi.dll")), "readme and .dll not copied anywhere");
                    Check(ModInstall.TestTold.Any(t => t.Contains("dxgi.dll") && t.Contains("Fallout76.exe")), "the .dll is named as not installed, with the game-folder hint");
                    Check(Dirs() == @"sResourceDataDirsFinal=STRINGS\, INTERFACE\", "Yes: INTERFACE added to the ini: " + Dirs());
                    Check(ModUpdates.LooseOf("CoolHud.ba2", Array.Empty<string>()).Count == 2, "loose files remembered with the mod");

                    log.Add("same mod again, own settings in Data");
                    File.WriteAllText(D("coolhud.ini"), "my settings");
                    int asked = Asked();
                    var hud2 = Zip("Cool HUD 990001 1.1 2026-12-02T10-00Z abcDEF124.zip", ("Cool HUD/Data/CoolHud.ba2", "ba2 v2"), ("Cool HUD/Data/Interface/coolhud.swf", "swf v2"), ("Cool HUD/Data/coolhud.ini", "defaults 2"));
                    ModInstall.Install(null!, g, hud2, quiet);
                    Check(File.ReadAllText(D("CoolHud.ba2")) == "ba2 v2" && File.ReadAllText(D(@"Interface\coolhud.swf")) == "swf v2", "update: archive and swf replaced");
                    Check(File.ReadAllText(D("coolhud.ini")) == "my settings", "update: the user's settings file kept (starts unticked)");
                    Check(Asked() == asked, "folder already listed: not asked again");
                    var gone = ModInstall.LooseOf(new[] { "CoolHud.ba2" }, Array.Empty<string>());
                    Check(gone.Count == 2, "kept settings file still counts as the mod's");
                    ModInstall.RemoveLoose(g, new[] { "CoolHud.ba2" }, gone, quiet);
                    Check(!File.Exists(D("coolhud.ini")) && !Directory.Exists(D("Interface")), "delete: loose files and the emptied folder gone");
                    Check(ModUpdates.LooseOf("CoolHud.ba2", Array.Empty<string>()).Count == 0, "delete: record forgotten");

                    log.Add("loose-only mod (no .ba2)");
                    Reset("[Archive]\r\nsResourceArchive2List=Other.ba2\r\n");
                    var loader = Zip("HUD Loader.zip", ("HUD Loader/Interface/hudmenu.swf", "swf"), ("HUD Loader/hudloader.ini", "cfg"), ("HUD Loader/README.txt", "r"));
                    got = ModInstall.Install(null!, g, loader, quiet);
                    Check(got.Count == 0 && File.Exists(D(@"Interface\hudmenu.swf")) && File.Exists(D("hudloader.ini")) && !File.Exists(D("README.txt")), "found by its Interface folder, installed");
                    Check(ModInstall.TestTold.Any(t => t.StartsWith("Installed 2 file") && t.Contains("hudmenu.swf")), "tells what it installed (nothing shows in the list)");
                    var lines = File.ReadAllLines(ini);
                    Check(lines[1] == @"sResourceDataDirsFinal=INTERFACE\" && lines[0] == "[Archive]", "no dirs line: added under [Archive]");
                    Directory.Delete(D("Interface"), true);

                    log.Add("answers No / Cancel");
                    Reset("[Archive]\r\nsResourceDataDirsFinal=STRINGS\\\r\n");
                    ModInstall.TestAnswer = t => !t.Contains("sResourceDataDirsFinal");
                    ModInstall.Install(null!, g, loader, quiet);
                    Check(File.Exists(D(@"Interface\hudmenu.swf")) && Dirs() == @"sResourceDataDirsFinal=STRINGS\", "No to the ini question: files in, ini unchanged");
                    Directory.Delete(D("Interface"), true);
                    Reset();
                    ModInstall.TestAnswer = t => !t.Contains("Tick the ones to copy");
                    got = ModInstall.Install(null!, g, hud, quiet);
                    Check(got.Count == 0 && Directory.GetFiles(data, "*", SearchOption.AllDirectories).Length == 0, "Cancel on the tick list: nothing installed");

                    log.Add("xScal: install over another tool's dxgi.dll, update, plugins, delete");
                    Xscal.TestFiles = true;
                    ModInstall.TestAnswer = _ => true;
                    Reset("[Archive]\r\nsResourceArchive2List=Other.ba2\r\n");
                    string G(string f) => Path.Combine(folder, f);
                    File.WriteAllText(G("dxgi.dll"), "reshade");
                    var xs1 = Zip("XScal 4183 0.6.40 2026-12-01T10-00Z abcDEF130.zip", ("dxgi.dll", "xScal 0.6.40"), ("xscal.ini", "defaults"), ("readme.txt", "r"));
                    int told = ModInstall.TestTold.Count;
                    got = ModInstall.Install(null!, g, xs1, quiet);
                    Check(got.Count == 0 && File.ReadAllText(G("dxgi.dll")) == "xScal 0.6.40" && File.ReadAllText(G("xscal.ini")) == "defaults", "xScal's dxgi.dll + xscal.ini go next to Fallout76.exe");
                    Check(File.ReadAllText(G(Xscal.Backup)) == "reshade" && ModInstall.TestTold.Skip(told).Any(t => t.Contains("ReShade")), "another tool's dxgi.dll: asked, kept as " + Xscal.Backup);
                    Check(!File.Exists(D("dxgi.dll")) && !File.Exists(D("readme.txt")), "nothing of it in Data");
                    Check(ModUpdates.SourceOf(Xscal.Key) is { ModId: Xscal.NexusId, Version: "0.6.40" } && Xscal.UpdateKeys(g).Contains(Xscal.Key), "xScal tracked as Nexus 4183, version 0.6.40");
                    Check(ModInstall.TestTold.Skip(told).Any(t => t.Contains("Installed xScal 0.6.40")), "tells it installed xScal");

                    File.WriteAllText(G("xscal.ini"), "my settings");
                    File.WriteAllText(G("dxgi.dll"), "xScal 0.6.44"); // xScal updated itself
                    Xscal.Sync(g);
                    Check(ModUpdates.SourceOf(Xscal.Key) is { Version: "0.6.44", Via: "file" }, "self-update: the version follows the dll");
                    var xs2 = Zip("XScal 4183 0.6.50 2026-12-20T10-00Z abcDEF131.zip", ("XScal/dxgi.dll", "xScal 0.6.50"), ("XScal/xscal.ini", "defaults 2"));
                    told = ModInstall.TestTold.Count;
                    ModInstall.Install(null!, g, xs2, quiet);
                    Check(File.ReadAllText(G("dxgi.dll")) == "xScal 0.6.50" && File.ReadAllText(G("xscal.ini")) == "my settings", "newer xScal: dll replaced, the user's xscal.ini kept");
                    Check(!ModInstall.TestTold.Skip(told).Any(t => t.Contains("?")) && File.ReadAllText(G(Xscal.Backup)) == "reshade", "newer: not asked; the old backup untouched");
                    told = ModInstall.TestTold.Count;
                    ModInstall.TestAnswer = _ => false;
                    ModInstall.Install(null!, g, xs1, quiet);
                    Check(File.ReadAllText(G("dxgi.dll")) == "xScal 0.6.50" && ModInstall.TestTold.Skip(told).Any(t => t.Contains("OLDER")), "older xScal: asked, No keeps the newer one");
                    ModInstall.TestAnswer = _ => true;

                    var wheel = Zip("Wheel Menu 990002 1.2 2026-12-05T10-00Z abcDEF132.zip", ("Fallout76_WheelMenu.dll", "plugin"), ("Fallout76_WheelMenu.dll.sig", "sig"), ("WheelMenu.ini", "cfg"), ("README.md", "r"));
                    got = ModInstall.Install(null!, g, wheel, quiet);
                    string wm = Xscal.PluginDir + @"\Fallout76_WheelMenu.dll";
                    Check(got.Count == 0 && File.Exists(D(wm)) && File.Exists(D(wm + ".sig")) && File.Exists(D(Xscal.PluginDir + @"\WheelMenu.ini")) && !File.Exists(D("README.md")),
                          "plugin download without folders: .dll, .sig and its ini go to Data\\XSCAL\\Plugins");
                    Check(ModUpdates.SourceOf(wm) is { ModId: 990002, Version: "1.2" } && Xscal.UpdateKeys(g).Contains(wm), "plugin tracked by its Nexus download");
                    Check(!File.ReadAllText(ini).Contains("XSCAL"), "XSCAL not added to the ini's loose folders");
                    bool Replaced(string name) => Xscal.Plugins(g).First(p => p.Name == name).Replaced;
                    Check(!Replaced("Fallout76_WheelMenu.dll") && ModUpdates.StampOf(wm) != null, "installed plugin: its size + time noted, not 'replaced'");
                    File.WriteAllText(D(wm), "plugin, a newer build put there by hand");
                    Check(Replaced("Fallout76_WheelMenu.dll") && !Xscal.UpdateKeys(g).Contains(wm), "plugin replaced by hand: shown as replaced (version unknown), left out of the update check");
                    ModInstall.Install(null!, g, wheel, quiet);
                    Check(!Replaced("Fallout76_WheelMenu.dll") && Xscal.UpdateKeys(g).Contains(wm), "installed again: its version known again");
                    var bc = Zip("BetterBox 990003 0.2 2026-12-06T10-00Z abcDEF133.zip", ("BetterBox.ba2", "ba2"), ("XSCAL/Plugins/BetterBox.dll", "p"), ("XSCAL/Plugins/BetterBox.dll.sig", "s"));
                    got = ModInstall.Install(null!, g, bc, quiet);
                    var pl = Xscal.Plugins(g);
                    Check(got.SequenceEqual(new[] { "BetterBox.ba2" }) && pl.Any(p => p.Name == "BetterBox.dll" && p.Owner == "BetterBox.ba2") && !Xscal.UpdateKeys(g).Contains(Xscal.PluginDir + @"\BetterBox.dll"),
                          "a plugin that came with a .ba2 belongs to it (one Nexus record)");
                    File.WriteAllText(D(Xscal.PluginDir + @"\BetterBox.dll"), "p2 by hand");
                    Check(Replaced("BetterBox.dll"), "a .ba2's plugin replaced by hand: shown as replaced");
                    ModUpdates.SetStamp(Xscal.PluginDir + @"\BetterBox.dll", null);
                    Xscal.Sync(g);
                    Check(!Replaced("BetterBox.dll") && ModUpdates.StampOf(Xscal.PluginDir + @"\BetterBox.dll") != null, "a plugin from before sizes were noted: the file there counts as its version");

                    Xscal.RemovePlugin(g, pl.First(p => p.Name == "Fallout76_WheelMenu.dll"), new[] { "BetterBox.ba2" }, quiet);
                    Check(!File.Exists(D(wm)) && !File.Exists(D(wm + ".sig")) && !File.Exists(D(Xscal.PluginDir + @"\WheelMenu.ini")) && File.Exists(D(Xscal.PluginDir + @"\BetterBox.dll")),
                          "plugin delete: its .dll, .sig and ini go, the other plugin stays");
                    Check(ModUpdates.SourceOf(wm) == null, "plugin delete: record forgotten");
                    Xscal.RemoveCore(g, quiet);
                    Check(File.ReadAllText(G("dxgi.dll")) == "reshade" && !File.Exists(G(Xscal.Backup)) && File.Exists(G("xscal.ini")) && ModUpdates.SourceOf(Xscal.Key) == null,
                          "xScal delete: the old dxgi.dll is back, xscal.ini stays, record forgotten");
                    var notXscal = Zip("Some Tool 990004 1.0 2026-12-07T10-00Z abcDEF134.zip", ("Tool/dxgi.dll", "other"), ("Tool/Data/Tool.ba2", "t"));
                    ModInstall.Install(null!, g, notXscal, quiet);
                    Check(File.ReadAllText(G("dxgi.dll")) == "reshade", "another mod's dxgi.dll (no xscal.ini, not Nexus 4183) isn't put in the game folder");
                }
                finally
                {
                    Xscal.TestFiles = false;
                    ModUpdates.Forget(new[] { Xscal.Key, Xscal.PluginDir + @"\Fallout76_WheelMenu.dll", "BetterBox.ba2" });
                    if (Directory.Exists(D("XSCAL"))) Directory.Delete(D("XSCAL"), true);
                    foreach (var f in new[] { "dxgi.dll", "xscal.ini", Xscal.Backup }) if (File.Exists(Path.Combine(folder, f))) File.Delete(Path.Combine(folder, f));
                    ModInstall.TestAnswer = null;
                    ModUpdates.ForgetLoose(new[] { "CoolHud.ba2" });
                    ModUpdates.Link(new[] { "CoolHud.ba2" }, 0);
                    if (Directory.Exists(D("Interface"))) Directory.Delete(D("Interface"), true);
                }
            }

            log.Add("hudmodloader.ini (shared by every HUD mod)");
            {
                string D(string rel) => Path.Combine(data, rel);
                string hudIni = D(HudModLoader.IniName);
                string Ba2(string name, params string[] swfs)
                {
                    var p = Path.Combine(built, name);
                    Ba2Writer.WriteGeneral(p, swfs.Select(s => ("interface\\" + s + ".swf", Encoding.ASCII.GetBytes(s))).ToList());
                    return p;
                }
                string Zip(string name, params (string Path, byte[] Data)[] files)
                {
                    var z = Path.Combine(sandbox, "dl", name);
                    Directory.CreateDirectory(Path.GetDirectoryName(z)!);
                    if (File.Exists(z)) File.Delete(z);
                    using var arc = System.IO.Compression.ZipFile.Open(z, System.IO.Compression.ZipArchiveMode.Create);
                    foreach (var (p, b) in files) using (var w = arc.CreateEntry(p).Open()) w.Write(b);
                    return z;
                }
                byte[] B(string s) => Encoding.ASCII.GetBytes(s);
                const string theirs = "BuffsMeter\r\nCoolBars\r\nOtherWidget\r\n";
                var bars = Zip("Cool Bars 990002 1.0 2026-12-01T10-00Z abcDEF125.zip", ("CoolBars.ba2", File.ReadAllBytes(Ba2("CoolBars.ba2", "CoolBars"))),
                    ("hudmodloader.ini", B(theirs)), ("modsdata/coolbars_lang.json", B("{}")));
                var told = new List<string>();
                ModInstall.TestAnswer = t => { told.Add(t); return true; };
                try
                {
                    Reset("[Archive]\r\nsResourceArchive2List=Other.ba2\r\n");
                    const string mine = "BuffsMeter\r\nLoadoutName\r\n";
                    File.WriteAllText(hudIni, mine);
                    ModInstall.Install(null!, g, bars, quiet);
                    Check(File.ReadAllText(hudIni) == mine + "CoolBars\r\n", "user's list kept, only the mod's own line added (not OtherWidget):\r\n" + File.ReadAllText(hudIni));
                    Check(File.ReadAllText(hudIni + ".before-espmaker") == mine, "backed up as it was");
                    Check(!ModUpdates.LooseOf("CoolBars.ba2", Array.Empty<string>()).Any(HudModLoader.IsIni), "not recorded as the mod's loose file");
                    Check(ModUpdates.LooseOf("CoolBars.ba2", Array.Empty<string>()).Count == 1, "the mod's own loose file still recorded");
                    ModInstall.Install(null!, g, bars, quiet);
                    Check(File.ReadAllText(hudIni) == mine + "CoolBars\r\n", "installed again: not listed twice");

                    log.Add("hudmodloader.ini: delete");
                    File.Copy(Ba2("LoadoutName.ba2", "LoadoutName"), D("LoadoutName.ba2"), true);
                    File.Copy(Ba2("Copy.ba2", "coolbars"), D("Copy.ba2"), true);
                    ModUpdates.RecordLoose(new[] { "CoolBars.ba2" }, new[] { "hudmodloader.ini", @"modsdata\coolbars_lang.json" }); // what older versions recorded
                    var loose = ModInstall.LooseOf(new[] { "CoolBars.ba2" }, new[] { "LoadoutName.ba2" });
                    Check(!loose.Any(HudModLoader.IsIni) && loose.Count == 1, "an older record's hudmodloader.ini is never deleted with the mod: " + string.Join(", ", loose));
                    Check(HudModLoader.LinesOf(g, new[] { "CoolBars.ba2" }, new[] { "LoadoutName.ba2", "Copy.ba2" }, loose).Count == 0, "another kept mod has the swf (other letter case): line stays");
                    var lines = HudModLoader.LinesOf(g, new[] { "CoolBars.ba2" }, new[] { "LoadoutName.ba2" }, loose);
                    Check(lines.SequenceEqual(new[] { "CoolBars" }), "only the deleted mod's line is taken out: " + string.Join(", ", lines));
                    Check(HudModLoader.Note(lines).Contains("CoolBars"), "the delete question names it");
                    Check(HudModLoader.Note(new() { "A" }).EndsWith("has it.") && HudModLoader.Note(new() { "A", "B" }).EndsWith("has them."), "the delete question: 'it' for one line, 'them' for several");
                    g.Uninstall(new[] { "CoolBars.ba2" }, quiet);
                    ModInstall.RemoveLoose(g, new[] { "CoolBars.ba2" }, loose, quiet);
                    HudModLoader.RemoveLines(g, lines, quiet);
                    Check(File.ReadAllText(hudIni) == mine, "after the delete: the user's list as it was:\r\n" + File.ReadAllText(hudIni));

                    log.Add("hudmodloader.ini: none yet, or the user's own layout");
                    File.Delete(hudIni);
                    ModInstall.Install(null!, g, bars, quiet);
                    Check(File.ReadAllText(hudIni) == theirs, "no file in Data: the download's copied as it is");
                    File.WriteAllBytes(hudIni, new byte[] { 0xEF, 0xBB, 0xBF }.Concat(B("; my HUD\r\nBuffsMeter")).ToArray());
                    ModInstall.Install(null!, g, bars, quiet);
                    Check(File.ReadAllBytes(hudIni).SequenceEqual(new byte[] { 0xEF, 0xBB, 0xBF }.Concat(B("; my HUD\r\nBuffsMeter\r\nCoolBars\r\n"))), "byte order mark, comment, no last line break: all kept");
                    File.WriteAllText(hudIni, "BuffsMeter\nCoolBars\nLoadoutName\n");
                    HudModLoader.RemoveLines(g, new() { "coolbars" }, quiet);
                    Check(File.ReadAllText(hudIni) == "BuffsMeter\nLoadoutName\n", "\\n line breaks, other letter case: removed cleanly");
                    Check(!told.Any(t => t.Contains(HudModLoader.IniName)), "never offered in the tick list or asked about");
                }
                finally
                {
                    ModInstall.TestAnswer = null;
                    ModUpdates.ForgetLoose(new[] { "CoolBars.ba2" });
                    ModUpdates.Link(new[] { "CoolBars.ba2" }, 0);
                    if (Directory.Exists(D("modsdata"))) Directory.Delete(D("modsdata"), true);
                    Reset("[Archive]\r\nsResourceArchive2List=Other.ba2\r\n");
                }
            }

            log.Add("UniMap map book");
            {
                // UniMap 1.3.13's own config, cut down (book 1 = its sample)
                const string cfg = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\r\n<UniMap Creator=\"Unikko\" Ver=\"1\">\r\n\r\n <MapBooks>\r\n  <MapBook Book=\"1\">UniMap_MapBooks\\MapBookSample.xml</MapBook><MapPages Book=\"1\">2</MapPages>\r\n </MapBooks>\r\n\r\n <MapBooksPitt>\r\n  <MapBookPitt Book=\"1\">UniMap_MapBooks\\MapBookPittSample.xml</MapBookPitt><MapPagesPitt Book=\"1\">1</MapPagesPitt>\r\n </MapBooksPitt>\r\n <Settings><Find Type =\"1\">6</Find></Settings>\r\n</UniMap>\r\n";
                string config = Path.Combine(data, UniMap.ConfigName), book = Path.Combine(data, UniMap.BookPath);
                string Cfg() => File.ReadAllText(config);
                string MapBa2(string stem, string texture)
                {
                    var p = Path.Combine(built, stem + " - Map.ba2");
                    Ba2Writer.WriteTextures(p, new List<TextureOut> { new(texture, 4, 4, 71, new() { new byte[8] }), new(@"textures\itemfinder\pipboymap.dds", 4, 4, 71, new() { new byte[8] }) });
                    return p;
                }
                string mine = MapBa2("Mine", UniMap.TexturePath("Mine")), two = MapBa2("Two Words", UniMap.TexturePath("Two Words")),
                       old = MapBa2("Old", WorldSpots.MapTexture);
                Reset("[Archive]\r\nsResourceArchive2List=Other.ba2\r\n");
                if (Directory.Exists(Path.Combine(data, "UniMap_MapBooks"))) Directory.Delete(Path.Combine(data, "UniMap_MapBooks"), true);
                g.Install(new[] { mine }, Array.Empty<string>(), quiet);
                Check(!File.Exists(book), "no UniMap in the game: no book made");
                File.WriteAllText(config, cfg);
                g.Install(new[] { mine }, Array.Empty<string>(), quiet);
                Check(Cfg() == cfg.Replace(" </MapBooks>", "  <MapBook Book=\"2\">UniMap_MapBooks\\ESPMaker.xml</MapBook><MapPages Book=\"2\">1</MapPages>\r\n </MapBooks>"),
                      "installed: our book is 2, its own line, the rest byte for byte:\r\n" + Cfg());
                Check(File.Exists(config + ".before-espmaker") && File.ReadAllText(config + ".before-espmaker") == cfg, "config backed up as it was");
                Check(File.Exists(book) && File.ReadAllText(book).Contains("<Texture>Mine.dds</Texture>") && File.ReadAllText(book).Contains(@"<Directory>textures\itemfinder\unimap\</Directory>")
                      && System.Xml.Linq.XDocument.Parse(File.ReadAllText(book)) != null, "book written, page 1 = Mine.dds");
                g.Install(new[] { two, old }, Array.Empty<string>(), quiet);
                Check(Cfg().Contains("<MapPages Book=\"2\">2</MapPages>") && System.Text.RegularExpressions.Regex.Matches(Cfg(), "ESPMaker.xml").Count == 1, "second map: same book, 2 pages");
                var bk = File.ReadAllText(book);
                Check(bk.Contains("<MapName>Two Words</MapName>") && System.Text.RegularExpressions.Regex.IsMatch(bk, @"<Texture>Two_Words_[0-9a-f]{6}\.dds</Texture>") && !bk.Contains("Old"),
                      "page 2 = Two Words (safe texture name); a map that replaces the paper map is no page");
                g.WriteArchiveList(new[] { "Other.ba2", "Two Words - Map.ba2" }, quiet);
                Check(Cfg().Contains("<MapPages Book=\"2\">1</MapPages>") && !File.ReadAllText(book).Contains("Mine.dds"), "Mine turned off in the mod manager: its page gone");
                File.WriteAllText(config, cfg); // UniMap updated: its config overwritten
                UniMap.Sync(g, quiet);
                Check(Cfg().Contains("<MapBook Book=\"2\">UniMap_MapBooks\\ESPMaker.xml</MapBook>"), "config overwritten by a UniMap update: our line comes back");
                g.Uninstall(new[] { "Two Words - Map.ba2", "Mine - Map.ba2", "Old - Map.ba2" }, quiet);
                Check(Cfg() == cfg && !File.Exists(book), "all maps gone: config exactly as UniMap made it, book deleted");
                var mid = cfg.Replace(" </MapBooks>", "  <MapBook Book=\"2\">UniMap_MapBooks\\ESPMaker.xml</MapBook><MapPages Book=\"2\">1</MapPages>\r\n  <MapBook Book=\"3\">UniMap_MapBooks\\TZM.xml</MapBook><MapPages Book=\"3\">10</MapPages>\r\n </MapBooks>");
                File.WriteAllText(config, mid);
                UniMap.Sync(g, quiet);
                Check(Cfg() == cfg.Replace(" </MapBooks>", "  <MapBook Book=\"2\">UniMap_MapBooks\\TZM.xml</MapBook><MapPages Book=\"2\">10</MapPages>\r\n </MapBooks>"),
                      "ours between two books taken out: the next one moves up (1..n):\r\n" + Cfg());
                UniMap.Sync(g, quiet, new[] { "Mine - Map.ba2" });
                Check(Cfg().Contains("<MapBook Book=\"3\">UniMap_MapBooks\\ESPMaker.xml</MapBook><MapPages Book=\"3\">1</MapPages>"), "handed to Vortex (not in Data yet): page added, after the other books");
                File.WriteAllBytes(config, Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(cfg)).ToArray());
                UniMap.Sync(g, quiet);
                Check(File.ReadAllBytes(config).SequenceEqual(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(cfg))), "config with a byte order mark: nothing of ours, left untouched");
                UniMap.Sync(g, quiet, new[] { "Mine - Map.ba2" });
                var withBom = File.ReadAllBytes(config);
                Check(withBom.Take(3).SequenceEqual(Encoding.UTF8.GetPreamble()) && Encoding.UTF8.GetString(withBom, 3, withBom.Length - 3).Contains("ESPMaker.xml</MapBook>"), "...and with ours added: still one byte order mark");
                Check(UniMap.TexturePath("Šviesa & co").All(c => c < 128) && UniMap.TexturePath("Šviesa & co") != UniMap.TexturePath("Sviesa & co"), "texture name: plain letters, different names stay apart");
                Check(UniMap.Book(new() { "A & <B>" }).Contains("<MapName>A &amp; &lt;B&gt;</MapName>"), "mod name escaped in the book");
                File.Delete(config);
                foreach (var f in Directory.GetFiles(data)) File.Delete(f);
            }

            log.Add("failures");
            Reset("[Archive]\r\nsResourceArchive2List=Other.ba2\r\n");
            File.WriteAllText(Path.Combine(data, "Mine.ba2"), "old");
            string before = File.ReadAllText(ini);
            using (new FileStream(Path.Combine(data, "Mine.ba2"), FileMode.Open, FileAccess.Read, FileShare.None))
            {
                bool threw = false;
                try { g.Install(new[] { a }, Array.Empty<string>(), quiet); } catch (IOException) { threw = true; }
                Check(threw && File.ReadAllText(ini) == before, "archive locked: reports it, ini unchanged");
            }
            Reset("[Archive]\r\nsResourceArchive2List=Other.ba2\r\n");
            File.SetAttributes(ini, FileAttributes.ReadOnly);
            bool failedIni = false;
            try { g.Install(new[] { a }, Array.Empty<string>(), quiet); } catch (UnauthorizedAccessException) { failedIni = true; }
            File.SetAttributes(ini, FileAttributes.Normal);
            foreach (var f in Directory.GetFiles(Path.GetDirectoryName(ini)!)) File.SetAttributes(f, FileAttributes.Normal);
            Check(failedIni, "read-only ini: reports it (not silently left uninstalled)");

            log.Add("Microsoft version");
            var ms = Directory.CreateDirectory(Path.Combine(sandbox, "ms")).FullName;
            Directory.CreateDirectory(Path.Combine(ms, "Data"));
            File.WriteAllBytes(Path.Combine(ms, "Project76_GamePass.exe"), Array.Empty<byte>());
            var mg = GameData.Load(ms, new List<string>(), quiet);
            Check(mg.Microsoft && mg.IniName == "Project76Custom.ini", "its own ini name");
        }
        catch (Exception ex) { log.Add("ERROR " + ex); failed++; }
        log.Add(failed == 0 ? "ALL PASSED" : $"{failed} FAILED");
        File.WriteAllLines(Path.Combine(Dir, "installtest.log"), log);
        return failed == 0 ? 0 : 1;
    }
#endif

    /// <summary>--links: entries in different categories that share a model (what linked ticking would join).</summary>
    /// <summary>--brightentest: every game material through Materials.Brighten: the result must read back with its
    /// emissive on, a glow map, the other textures and everything behind the emissive block untouched.</summary>
    public static int BrightenTest(string logFile)
    {
        var sb = new StringBuilder();
        int bad = 0, done = 0, unread = 0, noColour = 0;
        void Check(bool ok, string what) { if (ok) sb.AppendLine("  ok " + what); else { sb.AppendLine("  FAIL " + what); bad++; } }
        var (game, _, _) = Load(_ => { });
        // the layout against known game files: Rad Mothman eggs glow by a map, carrots don't. The patched carrot's bytes
        // are counted from the file's end, so a wrong offset in Materials can't agree with itself
        byte[] Original(string path) => game.FindOriginal(path) is Ba2Entry f ? f.Archive.ReadFile(f) : Array.Empty<byte>();
        var eggs = Original(@"materials\actors\mothman\floraradeggs.bgsm");
        var carrot = Original(@"materials\landscape\plants\carrot01.bgsm");
        Check(Materials.ReadEmissive(eggs) is { } ge && eggs[ge.Flag] == 1 && eggs[ge.GlowMap] == 1 && ge.GlowMap == eggs.Length - 24, "glow map flag where the game's eggs have it");
        Check(Materials.ReadEmissive(carrot) is { } gc && carrot[gc.Flag] == 0 && carrot[gc.GlowMap] == 0 && gc.GlowMap == carrot.Length - 24, "carrots have no glow");
        var bright = Materials.Brighten(carrot, 1.5f) ?? Array.Empty<byte>();
        Check(bright.Length == carrot.Length + 31 + 12 && bright[^24] == 1 && Encoding.ASCII.GetString(bright).Split("Carrot01_d.dds").Length == 3, "brightened carrot: colour texture as glow map, flag set");
        var grain = Original(@"materials\landscape\plants\razorgrain01.bgsm");
        Check(grain.Length > 0 && Rules.Bundled().BreaksBright(@"materials\landscape\plants\razorgrain01.bgsm")
              && !Rules.Bundled().BreaksBright(@"materials\landscape\plants\carrot01.bgsm"), "razorgrain gets a fill glow for Bright (rules brightGlow), carrots don't");
        foreach (var path in game.AllPaths.Where(p => p.EndsWith(".bgsm", StringComparison.OrdinalIgnoreCase)))
        {
            if (game.FindOriginal(path) is not Ba2Entry entry) continue;
            var src = entry.Archive.ReadFile(entry);
            var from = Materials.ReadEmissive(src);
            if (from == null) { unread++; continue; }
            var m = Materials.Brighten(src, 1.5f);
            if (m == null) { noColour++; continue; }
            done++;
            var to = Materials.ReadEmissive(m);
            bool good = to != null && m[to.Flag] == 1 && m[to.GlowMap] == 1 && to.GlowLength > 1 && BitConverter.ToSingle(m, to.Strength) > 0
                        && m[..from.GlowAt].SequenceEqual(src[..from.GlowAt])
                        && m[(to.Strength + 4)..to.GlowMap].SequenceEqual(src[(from.Strength + 4)..from.GlowMap])
                        && m[(to.GlowMap + 1)..].SequenceEqual(src[(from.GlowMap + 1)..]);
            if (!good) { if (bad < 5) Check(false, path); else bad++; }
        }
        Check(done > 20000, $"{done} materials brightened");
        Check(unread < 50, $"{unread} unreadable");
        sb.AppendLine($"  ok {noColour} without a colour texture");
        sb.AppendLine(bad == 0 ? "ALL PASSED" : $"{bad} FAILED");
        File.WriteAllText(logFile, sb.ToString());
        return bad == 0 ? 0 : 1;
    }

    public static int Links()
    {
        var sb = new StringBuilder();
        var (_, _, cats) = Load(_ => { });
        var all = cats.SelectMany(c => c.Entries).ToList();
        var byModel = all.SelectMany(e => e.Models.Select(m => (m, e))).GroupBy(x => x.m).ToDictionary(g => g.Key, g => g.Select(x => x.e).ToList());
        foreach (var e in all)
        {
            var twins = e.Models.SelectMany(m => byModel[m]).Where(o => o != e).Distinct().ToList();
            if (twins.Count > 0) sb.AppendLine($"{e.Category} / {e.Name}  ->  {string.Join("; ", twins.Select(t => t.Category + " / " + t.Name))}");
        }
        File.WriteAllText(Path.Combine(Dir, "links.txt"), sb.ToString());
        return 0;
    }

    /// <summary>--icons &lt;out.png&gt;: every icon as it looks in game (coloured, dark background), for checking.</summary>
    public static int IconSheet(string outFile)
    {
        const int cell = 96, cols = 8;
        int rows = (Icons.All.Length + cols - 1) / cols;
        using var sheet = new System.Drawing.Bitmap(cols * cell, rows * (cell + 18));
        using var g = System.Drawing.Graphics.FromImage(sheet);
        g.Clear(System.Drawing.Color.FromArgb(24, 28, 34));
        using var font = new System.Drawing.Font("Segoe UI", 8f);
        for (int i = 0; i < Icons.All.Length; i++)
        {
            int x = i % cols * cell, y = i / cols * (cell + 18);
            using var tile = IconPicker.Tile(Icons.All[i], System.Drawing.Color.FromArgb(255, 216, 74), cell);
            g.DrawImage(tile, x, y);
            g.DrawString(Icons.All[i].Name, font, System.Drawing.Brushes.Gray, x + 4, y + cell);
        }
        sheet.Save(outFile);
        return 0;
    }

    static int Compare(Action<string> log, string name, byte[] mine, string testedPath)
    {
        var tested = File.ReadAllBytes(testedPath);
        if (mine.Length != tested.Length) { log($"{name}: length {mine.Length} vs tested {tested.Length}"); return 1; }
        var diffs = Enumerable.Range(0, mine.Length).Where(i => mine[i] != tested[i]).ToList();
        // the colour floats sit at 0x94 in the stock file, shifted by the texture string length change
        int texLen = BitConverter.ToInt32(mine, 0x3C), at = 0x94 + texLen - 27;
        var unexpected = diffs.Where(i => i < at || i >= at + 12).ToList();
        log($"{name}: {(unexpected.Count == 0 ? "same as tested" : "DIFFERENT at " + string.Join(",", unexpected.Select(i => "0x" + i.ToString("x"))))} (colour bytes differ: {diffs.Count - unexpected.Count})");
        return unexpected.Count == 0 ? 0 : 1;
    }
}

#if DEVTOOLS
/// <summary>--modupdatestest &lt;log&gt; [online]: ModUpdates' download-name parsing and update rule on made-up Nexus data;
/// with "online" also one real check of a few public mods. Last line "ALL PASSED".</summary>
static class ModUpdatesTest
{
    public static int Run(string logPath, bool online)
    {
        var lines = new List<string>();
        int fail = 0;
        void Ok(bool ok, string what) { lines.Add((ok ? "  ok   " : "  FAIL ") + what); if (!ok) fail++; }

        // download names (Nexus' newer and older patterns, a browser's "(1)" copy, not-Nexus names)
        var a = ModUpdates.ParseDownloadName(@"C:\dl\BetterContainers 4485 0.1.5 2026-11-10T20-16Z b326pf2RF.zip");
        Ok(a is { ModId: 4485, Version: "0.1.5" } && a.Uploaded == new DateTimeOffset(2026, 11, 10, 20, 16, 0, TimeSpan.Zero).ToUnixTimeSeconds(), "new name");
        var b = ModUpdates.ParseDownloadName("AdressLibrary 1 7 27 11 4298 6 2026-11-07T22-23Z QemLENmFW (1).zip");
        Ok(b is { ModId: 4298, Version: "6" }, "new name with numbers in the mod name, browser copy");
        var c = ModUpdates.ParseDownloadName("Clean player body (with tan line)-811-1-1-1605559612.zip");
        Ok(c is { ModId: 811, Version: "1.1", Uploaded: 1605559612 }, "old name");
        Ok(ModUpdates.ParseDownloadName("MyMod.zip") == null && ModUpdates.ParseDownloadName("MyMod v2.7z") == null, "not a Nexus name");
        // a download over an installed file: newer / same / older (user 2026-12-04: a newer version was asked about like any file)
        var v16 = new ModUpdates.Source { ModId = 3177, FileId = 24272, Version = "1.0.16", Uploaded = 1792517246, Via = "vortex" };
        var dl17 = ModUpdates.ParseDownloadName("EasyHackingLockpicking 3177 1.0.17 2026-12-01T17-26Z GKtjPmtGK.zip");
        var dl16 = ModUpdates.ParseDownloadName("EasyHackingLockpicking 3177 1.0.16 2026-10-20T17-27Z QemLENmFW.zip");
        var dl15 = ModUpdates.ParseDownloadName("EasyHackingLockpicking 3177 1.0.15 2026-09-15T17-58Z 2jWPCOWab.zip");
        Ok(ModUpdates.Compare(v16, dl17) == 1 && ModUpdates.Compare(v16, dl16) == 0 && ModUpdates.Compare(v16, dl15) == -1, "download newer / same / older than the installed file");
        Ok(ModUpdates.Compare(new() { ModId = 3177, Version = "1.0.9" }, dl17) == 1 && ModUpdates.Compare(new() { ModId = 3177, Version = "1.0.17" }, dl17) == 0
           && ModUpdates.Compare(null, dl17) == null && ModUpdates.Compare(v16, null) == null && ModUpdates.Compare(new() { ModId = 1, Uploaded = 5 }, dl17) == null, "versions when upload times are unknown; can't tell otherwise");
        // Vortex's record doesn't overwrite a file copied in over its mod
        ModUpdates.RecordDownload("EasyHackingLockpicking 3177 1.0.17 2026-12-01T17-26Z GKtjPmtGK.zip", new[] { "t-eh.ba2" }, _ => { });
        var vm = new Vortex.Mod("eh", new() { "t-eh.ba2", "t-ehv.ba2" }, true) { Nexus = new Vortex.NexusSource(3177, 24272, "1.0.16", 1792517246) };
        ModUpdates.RecordVortex(new[] { vm }, a => a != "t-eh.ba2");
        Ok(ModUpdates.SourceOf("t-eh.ba2") is { Version: "1.0.17", Via: "download" } && ModUpdates.SourceOf("t-ehv.ba2") is { Version: "1.0.16", Via: "vortex" },
           "Vortex record only for Vortex's own files");
        ModUpdates.Link(new[] { "t-eh.ba2", "t-ehv.ba2" }, 0);

        // install from a download: where the loose files go (Data folder, .ba2 folder, game folder like Interface)
        string Rels(ModInstall.Plan p) => string.Join("|", p.Data.Select(l => l.Rel).OrderBy(s => s, StringComparer.Ordinal));
        var p1 = ModInstall.Sort(new[] { "Mod/Data/Interface/hud.swf", "Mod/Data/MyMod.ini", "Mod/dxgi.dll", "Mod/readme.txt" }, new[] { "Mod/Data/MyMod.ba2" }, new[] { "Mod/Data/MyMod.ba2" }, null);
        Ok(Rels(p1) == @"Interface\hud.swf|MyMod.ini" && p1.Elsewhere.SequenceEqual(new[] { @"Mod\dxgi.dll" }) && p1.Docs == 1, "Data folder in the download; .dll for the game folder; readme left out");
        var p1b = ModInstall.Sort(new[] { "Data/XSCAL/Plugins/Mod.dll", "Data/XSCAL/Plugins/Mod.dll.sig", "Data/top.dll" }, new[] { "Data/Mod.ba2" }, new[] { "Data/Mod.ba2" }, null);
        Ok(Rels(p1b) == @"XSCAL\Plugins\Mod.dll|XSCAL\Plugins\Mod.dll.sig" && p1b.Elsewhere.SequenceEqual(new[] { @"Data\top.dll" }), "plugin .dll in a Data subfolder (XSCAL) installs; one at Data's top doesn't");
        var p1c = ModInstall.Sort(new[] { "WheelMenu/XSCAL/Plugins/Fallout76_WheelMenu.dll", "WheelMenu/XSCAL/Plugins/Fallout76_WheelMenu.dll.sig", "WheelMenu/readme.txt" }, new string[0], new string[0], null);
        Ok(Rels(p1c) == @"XSCAL\Plugins\Fallout76_WheelMenu.dll|XSCAL\Plugins\Fallout76_WheelMenu.dll.sig" && p1c.Docs == 1, "plugin-only download found by its XSCAL folder");
        var p1d = ModInstall.Sort(new[] { "Foo.dll", "Foo.dll.sig", "Foo.ini", "readme.md" }, new string[0], new string[0], null);
        Ok(Rels(p1d) == @"XSCAL\Plugins\Foo.dll|XSCAL\Plugins\Foo.dll.sig|XSCAL\Plugins\Foo.ini" && p1d.Docs == 1, "bare plugin (.dll + .sig): all its files to XSCAL\\Plugins");
        var p1e = ModInstall.Sort(new[] { "Mod.dll", "Mod.dll.sig", "Mod.ini", "other.dll" }, new[] { "Mod.ba2" }, new[] { "Mod.ba2" }, null);
        Ok(Rels(p1e) == @"Mod.ini|XSCAL\Plugins\Mod.dll|XSCAL\Plugins\Mod.dll.sig" && p1e.Elsewhere.SequenceEqual(new[] { "other.dll" }), "plugin next to its .ba2: .dll + .sig to XSCAL\\Plugins; a .dll without .sig isn't one");
        Ok(ModInstall.FindXscal(new[] { "XScal/dxgi.dll", "XScal/xscal.ini", "XScal/readme.txt" }, "x.zip") == ("XScal/dxgi.dll", "XScal/xscal.ini")
           && ModInstall.FindXscal(new[] { "dxgi.dll" }, "XScal 4183 0.6.44 2026-12-20T10-00Z abcDEF125.zip") == ("dxgi.dll", null)
           && ModInstall.FindXscal(new[] { "Cool HUD/dxgi.dll" }, "Cool HUD 990001 1.0 2026-12-01T10-00Z abcDEF123.zip") == null
           && ModInstall.FindXscal(new[] { "Data/dxgi.dll", "Data/xscal.ini" }, "x.zip") == null, "xScal's own download: by its xscal.ini or Nexus id; not another mod's dxgi.dll");
        var p2 = ModInstall.Sort(new[] { "A/conf.ini", "B/conf.ini", "Readme.md", "A/shot.png" }, new[] { "A/m.ba2", "B/m.ba2" }, new[] { "A/m.ba2" }, null);
        Ok(Rels(p2) == "conf.ini" && p2.Elsewhere.SequenceEqual(new[] { @"B\conf.ini" }) && p2.Docs == 2, "option folders: only the picked .ba2's folder");
        var p3 = ModInstall.Sort(new[] { "HUDModLoader/Interface/hudmenu.swf", "HUDModLoader/HUDModLoader.ini", "HUDModLoader/README.txt" }, new string[0], new string[0], null);
        Ok(Rels(p3) == @"HUDModLoader.ini|Interface\hudmenu.swf" && p3.Docs == 1, "loose-only mod found by its Interface folder");
        var p4 = ModInstall.Sort(new[] { "../evil.ini", "fomod/ModuleConfig.xml", "x.ini" }, new[] { "x.ba2" }, new[] { "x.ba2" }, null);
        Ok(Rels(p4) == "x.ini" && p4.Elsewhere.Count == 2, "unsafe paths and fomod left out");
        Ok(ModUpdates.ParseModId("https://www.nexusmods.com/fallout76/mods/4445?tab=files") == 4445 && ModUpdates.ParseModId(" 811 ") == 811
           && ModUpdates.ParseModId("https://www.nexusmods.com/skyrim/mods/12") == 0, "mod page address");

        // the update rule, on a made-up mod 990001: 1.0 (old), 1.1 (old, same name), 2.0 (main), Patch (optional)
        const int id = 990001;
        long t0 = 1790000000;
        ModUpdates.PutForTest(new ModUpdates.NexusMod
        {
            ModId = id, Name = "Test Mod", Version = "2.0",
            Files =
            {
                new() { FileId = 1, Name = "Test Mod", Version = "1.0", Category = "OLD_VERSION", Date = t0 },
                new() { FileId = 2, Name = "Test Mod", Version = "1.1", Category = "OLD_VERSION", Date = t0 + 1000 },
                new() { FileId = 3, Name = "Test Mod", Version = "2.0", Category = "MAIN", Date = t0 + 2000, Changelog = new() { "New stuff" } },
                new() { FileId = 4, Name = "Patch", Version = "1.0", Category = "OPTIONAL", Date = t0 + 3000 },
            },
        });
        string Dl(string ver, long ts) => $"Test Mod {id} {ver} {DateTimeOffset.FromUnixTimeSeconds(ts).UtcDateTime:yyyy-MM-dd'T'HH-mm'Z'} abcDEF123.zip";
        ModUpdates.RecordDownload(Dl("1.1", t0 + 1000), new[] { "t-old.ba2" }, _ => { });
        var s = ModUpdates.For("t-old.ba2");
        Ok(s is { State: ModUpdates.State.Update, Installed.FileId: 2, New.FileId: 3 } && s.NewVersion == "2.0", "installed file moved to old versions -> update to the main file of that name");
        ModUpdates.RecordDownload(Dl("2.0", t0 + 2000), new[] { "t-new.ba2" }, _ => { });
        Ok(ModUpdates.For("t-new.ba2") is { State: ModUpdates.State.Current, Installed.FileId: 3 }, "installed main file -> up to date (a newer optional file isn't an update)");
        ModUpdates.RecordDownload($"Test Mod {id} 0.9 2020-01-01T00-00Z abcDEF123.zip", new[] { "t-gone.ba2" }, _ => { });
        Ok(ModUpdates.For("t-gone.ba2") is { State: ModUpdates.State.Update, Installed: null, New.FileId: 3 }, "installed file not listed -> versions compared");
        ModUpdates.Link(new[] { "t-link.ba2" }, id);
        Ok(ModUpdates.For("t-link.ba2") is { State: ModUpdates.State.Current, Installed.FileId: 3 }, "linked by hand -> newest main file counts as installed");
        ModUpdates.RecordDownload(@"C:\x\t-old.ba2", new[] { "t-old.ba2" }, _ => { });
        Ok(ModUpdates.For("t-old.ba2") == null, "replaced by a non-Nexus file -> record dropped");
        var ups = ModUpdates.Updates(new[] { "t-gone.ba2", "t-new.ba2", "t-link.ba2" });
        Ok(ups.Count == 1 && ups[0].Ba2 == "t-gone.ba2", "updates list");
        ModUpdates.Link(new[] { "t-new.ba2", "t-gone.ba2", "t-link.ba2" }, 0);

        if (online)
        {
            // real mods: Challenge Navigator 1.3-beta (now an old version) and ESP Maker itself
            ModUpdates.RecordDownload("Challenge Navigator 4487 1.3-beta 2026-11-04T08-36Z mD6rTM6JN.zip", new[] { "t-cn.ba2" }, _ => { });
            ModUpdates.Link(new[] { "t-esp.ba2" }, 4445);
            var error = ModUpdates.Check(new[] { 4487, 4445 }, true).GetAwaiter().GetResult();
            Ok(error == null, "Nexus answered" + (error != null ? ": " + error : ""));
            var cn = ModUpdates.For("t-cn.ba2");
            lines.Add($"     4487: {cn?.State} {cn?.InstalledVersion} -> {cn?.NewVersion} ({cn?.Mod?.Name}); changelog: {string.Join(" | ", cn?.New?.Changelog ?? new())}");
            Ok(cn is { State: ModUpdates.State.Update, Installed.Version: "1.3-beta" }, "Challenge Navigator 1.3-beta has an update");
            var esp = ModUpdates.For("t-esp.ba2");
            lines.Add($"     4445: {esp?.State} {esp?.InstalledVersion} ({esp?.Mod?.Name})");
            Ok(esp is { State: ModUpdates.State.Current } && esp.Mod?.Name == "ESP Maker", "ESP Maker linked by hand is up to date");
            ModUpdates.Link(new[] { "t-cn.ba2", "t-esp.ba2" }, 0);
        }
        lines.Add(fail == 0 ? "ALL PASSED" : $"{fail} FAILED");
        File.WriteAllLines(logPath, lines);
        return fail;
    }
}
#endif
