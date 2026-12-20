using ScopeForge.Core;

namespace ScopeForge;

/// <summary>Headless build mode: ScopeForge.exe --build --template ... --out ...</summary>
internal static class Cli
{
    public static bool IsCliMode(string[] args) =>
        args.Length > 0 && (args[0] == "--build" || args[0] == "--trim" || args[0] == "--help-cli");

    public static int Run(string[] args)
    {
        if (args[0] == "--trim")
        {
            if (args.Length < 2)
            {
                Console.Error.WriteLine("Usage: ScopeForge --trim <dest> [--template <path>] [scope ...]");
                return 2;
            }
            string dest = args[1];
            string? trimTemplate = null;
            var scopes = new List<string>();
            for (int i = 2; i < args.Length; i++)
            {
                if (args[i] == "--template" && i + 1 < args.Length)
                {
                    trimTemplate = args[++i];
                }
                else
                {
                    scopes.Add(args[i]);
                }
            }
            if (trimTemplate is null)
            {
                Console.Error.WriteLine("--template is required for --trim.");
                return 2;
            }
            using (var trimSource = TemplateSourceFactory.Open(trimTemplate))
            {
                int copied = TemplateTrimmer.Trim(trimSource, dest, scopes.Count > 0 ? scopes : null);
                Console.WriteLine($"Trimmed template written to : {dest}");
                Console.WriteLine($"Files copied           : {copied}");
            }
            return 0;
        }

        if (args[0] == "--help-cli")
        {
            Console.WriteLine("""
                ScopeForge headless build
                  --template <path>     Scopes.zip or extracted template folder
                  --out <dir>           output root (a sub folder is created per mod)
                  --image <scope>=<p>   add an image to a sight, repeatable
                                        scopes: 10x 4x 2x 1point5 mk2 reflex holo
                                                support railgun maxigun ironsight
                  --all <path>          add this image to every sight
                  --name <text>         mod name
                  --author <text>       author
                  --no-original         skip the "Original" reticle option
                  --keep-casing         do not offer casing removal
                  --raw                 store raw sRGB bytes instead of linear values
                  --no-zip              do not produce a .zip next to the folder
                  --probe <scope>       add the calibration probe pattern, repeatable
                  --probe-all           add the calibration probe to every sight
                  --size <scope>=<pct>  reticle size as a % of the texture canvas
                  --icon <path>         mod thumbnail image (manifest IconPath)
                  --trim <dest> [scope] create a minimal template copy in <dest>,
                                     keeping only the folders the listed scopes need
                                     (default: all scopes). Requires --template.
                """);
            return 0;
        }

        string? template = null, output = null, name = "My Custom Scopes", author = "", icon = null;
        bool includeOriginal = true, casing = true, rawColour = false, createZip = true;
        var images = new List<(string Scope, string Path)>();
        var probes = new List<string>();
        var sizes = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);

        for (int i = 1; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--template" when i + 1 < args.Length: template = args[++i]; break;
                case "--out" when i + 1 < args.Length: output = args[++i]; break;
                case "--name" when i + 1 < args.Length: name = args[++i]; break;
                case "--author" when i + 1 < args.Length: author = args[++i]; break;
                case "--icon" when i + 1 < args.Length: icon = args[++i]; break;
                case "--image" when i + 1 < args.Length:
                {
                    string imageSpec = args[++i];
                    int eq = imageSpec.IndexOf('=');
                    if (eq <= 0) { Console.Error.WriteLine($"Bad --image '{imageSpec}'"); return 2; }
                    images.Add((imageSpec[..eq], imageSpec[(eq + 1)..]));
                    break;
                }
                case "--all" when i + 1 < args.Length:
                {
                    string allPath = args[++i];
                    foreach (var s in ScopeCatalog.Scopes)
                        images.Add((s.Id, allPath));
                    break;
                }
                case "--no-original": includeOriginal = false; break;
                case "--keep-casing": casing = false; break;
                case "--raw": rawColour = true; break;
                case "--no-zip": createZip = false; break;
                case "--probe" when i + 1 < args.Length: probes.Add(args[++i]); break;
                case "--probe-all": probes.AddRange(ScopeCatalog.Scopes.Select(s => s.Id)); break;
                case "--size" when i + 1 < args.Length:
                {
                    string sizeSpec = args[++i];
                    int eq = sizeSpec.IndexOf('=');
                    if (eq <= 0 || !float.TryParse(sizeSpec[(eq + 1)..], out float pct))
                    { Console.Error.WriteLine($"Bad --size '{sizeSpec}'"); return 2; }
                    sizes[sizeSpec[..eq]] = Math.Clamp(pct / 100f, 0.05f, 2f);
                    break;
                }
            }
        }

        if (template is null || output is null)
        {
            Console.Error.WriteLine("--template and --out are required. Try --help-cli.");
            return 2;
        }

        var spec = new ModSpec
        {
            Name = name,
            Author = author,
            OutputRoot = output,
            ModThumbnailPath = icon,
            IncludeOriginal = includeOriginal,
            ConvertSrgbToLinear = !rawColour,
            CreateZip = createZip,
        };

        foreach (var plan in spec.Scopes)
            plan.RemoveCasing = casing;

        // Probe patterns are rendered once, at 1024x1024, and let the encoder
        // do the resize for whichever texture the sight uses.
        foreach (var probeScope in probes.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var def = ScopeCatalog.Find(probeScope);
            if (def is null)
            {
                Console.Error.WriteLine($"Unknown scope '{probeScope}'.");
                return 2;
            }

            string dir = Path.Combine(Path.GetTempPath(), "ScopeForge", "probe");
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, $"probe_{def.Id}.png");
            using (var bmp = UI.ProbeImage.Create(1024, 1024, def.Id.ToUpperInvariant()))
                bmp.Save(file, System.Drawing.Imaging.ImageFormat.Png);
            images.Add((def.Id, file));
        }

        foreach (var (scopeId, path) in images)
        {
            var plan = spec.Scopes.FirstOrDefault(s => s.Def.Id.Equals(scopeId, StringComparison.OrdinalIgnoreCase));
            if (plan is null)
            {
                Console.Error.WriteLine($"Unknown scope '{scopeId}'.");
                return 2;
            }
            plan.Images.Add(new ReticleImage
            {
                SourcePath = path,
                DisplayName = Path.GetFileNameWithoutExtension(path),
            });

            // The probe is a measuring grid: it has to span the whole canvas.
            if (probes.Contains(scopeId, StringComparer.OrdinalIgnoreCase) &&
                Path.GetFileNameWithoutExtension(path).StartsWith("probe_", StringComparison.OrdinalIgnoreCase))
                plan.SizeFraction = 1f;
            else if (sizes.TryGetValue(scopeId, out float size))
                plan.SizeFraction = size;
        }

        foreach (var (scopeId, size) in sizes)
        {
            var plan = spec.Scopes.FirstOrDefault(s => s.Def.Id.Equals(scopeId, StringComparison.OrdinalIgnoreCase));
            if (plan is not null && plan.Images.Count == 0)
                plan.SizeFraction = size;
        }

        using var source = TemplateSourceFactory.Open(template);
        string folder = Path.Combine(output, Sanitize(name));
        if (Directory.Exists(folder))
            folder = folder + " (" + DateTime.Now.ToString("HHmmss") + ")";

        var builder = new ModBuilder(source);
        var progress = new Progress<BuildProgress>(p => Console.WriteLine($"  [{p.Done}/{p.Total}] {p.Stage}"));
        var result = builder.Build(spec, folder, progress, CancellationToken.None);

        Console.WriteLine();
        Console.WriteLine($"Output : {result.OutputDir}");
        Console.WriteLine($"Files  : {result.FileCount}");
        Console.WriteLine($"Size   : {result.ByteCount / 1024.0 / 1024.0:F2} MB");
        if (result.Warnings.Count > 0)
        {
            Console.WriteLine("Warnings:");
            foreach (var w in result.Warnings)
                Console.WriteLine("  - " + w);
            return 1;
        }
        return 0;
    }

    static string Sanitize(string name)
    {
        foreach (char c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return name.Trim();
    }
}
