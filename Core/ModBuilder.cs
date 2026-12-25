using System.Drawing;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ScopeForge.Core;

public sealed class BuildProgress
{
    public int Done { get; init; }
    public int Total { get; init; }
    public string Stage { get; init; } = "";
}

public sealed class BuildResult
{
    public required string OutputDir { get; init; }
    public string? ZipPath { get; set; }
    public int FileCount { get; set; }
    public long ByteCount { get; set; }
    public List<string> Warnings { get; } = new();
}

/// <summary>Generates an Arsenal-format mod from the template base plus user images.</summary>
public sealed class ModBuilder
{
    readonly ITemplateSource _src;
    readonly List<string> _warnings = new();

    // One thumbnail per unique source image (content hash -> file name), shared
    // by every scope that uses the same picture.
    readonly Dictionary<string, string> _thumbCache = new(StringComparer.OrdinalIgnoreCase);

    public ModBuilder(ITemplateSource source) => _src = source;

    public sealed record ReticleTarget(string PatchName, byte[] PatchBytes, byte[] GpuBytes,
                                       PatchEntry Entry, float StockSpan);
    sealed record ReticleOption(string Label, string Folder, string? Image = null);

    public BuildResult Build(ModSpec spec, string outputDir,
                             IProgress<BuildProgress>? progress, CancellationToken ct)
    {
        _warnings.Clear();
        _thumbCache.Clear();
        Directory.CreateDirectory(outputDir);

        var active = spec.Scopes.Where(s => s.Images.Count > 0).ToList();
        int total = Math.Max(1, spec.ImageCount + active.Count * 3 + ScopeCatalog.Scopes.Count);
        int done = 0;

        void Report(string stage) =>
            progress?.Report(new BuildProgress { Done = Math.Min(done, total), Total = total, Stage = stage });

        var result = new BuildResult { OutputDir = outputDir };
        var reticleGroups = new List<(ScopeDef Def, List<ReticleOption> Options)>();
        var colourGroups = new List<ScopeDef>();

        // ---- reticles -------------------------------------------------------
        foreach (var plan in active)
        {
            ct.ThrowIfCancellationRequested();
            var def = plan.Def;
            Report($"{def.Title}: reading template");

            ReticleTarget target;
            try
            {
                target = ResolveReticleTarget(def);
            }
            catch (Exception ex)
            {
                _warnings.Add($"{def.Title}: {ex.Message}");
                done++;
                continue;
            }

            var options = new List<ReticleOption>();
            CopyAlwaysInclude(def, outputDir, result);

            if (spec.IncludeOriginal)
            {
                string folder = $"{def.Id}/original";
                CopyFolder(def.ReticleFolder, Path.Combine(outputDir, def.Id, "original"), result);
                string? thumb = WriteStockThumbnail(def, target, outputDir, result);
                options.Add(new ReticleOption("Original", folder, thumb));
            }

            for (int i = 0; i < plan.Images.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var img = plan.Images[i];
                string label = SafeLabel(img.DisplayName, i + 1);
                Report($"{def.Title}: encoding {label}");

                try
                {
                    WriteReticleFolder(plan, target, img, Path.Combine(outputDir, def.Id, $"reticle {i + 1}"),
                        spec.ConvertSrgbToLinear, result);
                    string? thumb = WriteImageThumbnail(img, outputDir, result);
                    options.Add(new ReticleOption(label, $"{def.Id}/reticle {i + 1}", thumb));
                }
                catch (Exception ex)
                {
                    _warnings.Add($"{def.Title} / {label}: {ex.Message}");
                    img.Error = ex.Message;
                }
                done++;
            }

            if (options.Count == 0)
            {
                _warnings.Add($"{def.Title}: no usable images, scope skipped.");
                continue;
            }

            reticleGroups.Add((def, options));

            if (def.MatFolder is not null && _src.FolderExists(def.MatFolder))
            {
                foreach (ColourPreset preset in Enum.GetValues<ColourPreset>())
                {
                    ct.ThrowIfCancellationRequested();
                    Report($"{def.Title}: colour {preset}");
                    WriteColourPreset(plan, preset, spec,
                        Path.Combine(outputDir, def.Id, ColourFolderName(preset)), result);
                }
                colourGroups.Add(def);
                done++;
            }
        }

        // ---- casing ---------------------------------------------------------
        // Only for sights the user actually touched: copying every casing folder
        // would add tens of megabytes and a wall of empty Arsenal groups.
        var casingGroups = new List<ScopeDef>();
        foreach (var plan in active)
        {
            ct.ThrowIfCancellationRequested();
            var def = plan.Def;
            if (def.NoCasingFolder is null || !_src.FolderExists(def.NoCasingFolder))
                continue;
            if (def.ClearFolder is not null && !_src.FolderExists(def.ClearFolder))
                continue;

            Report($"{def.Title}: casing patches");
            try
            {
                CopyFolder(def.NoCasingFolder, Path.Combine(outputDir, def.Id, "nocasing"), result);
                if (def.ClearFolder is not null)
                    CopyFolder(def.ClearFolder, Path.Combine(outputDir, def.Id, "clear lens"), result);
                for (int i = 0; i < def.NoCasingExtra.Length; i++)
                    CopyFolder(def.NoCasingExtra[i], Path.Combine(outputDir, def.Id, $"nocasing extra {i + 1}"), result);
                casingGroups.Add(def);
            }
            catch (Exception ex)
            {
                _warnings.Add($"{def.Title} casing: {ex.Message}");
            }
            done++;
        }

        // ---- manifest -------------------------------------------------------
        Report("Writing manifest");
        string? iconName = WriteModIcon(spec, outputDir, result);
        File.WriteAllText(Path.Combine(outputDir, "manifest.json"),
            BuildManifest(spec, reticleGroups, colourGroups, casingGroups, iconName),
            new UTF8Encoding(false));

        // ---- package --------------------------------------------------------
        // Arsenal's own mods are distributed as zips with manifest.json at the
        // root, so we ship one next to the folder as a guaranteed import path.
        if (spec.CreateZip)
        {
            Report("Packaging zip");
            try
            {
                result.ZipPath = ModZip.Create(outputDir);
            }
            catch (Exception ex)
            {
                _warnings.Add($"could not create the .zip: {ex.Message}");
            }
        }

        WriteSourceFolderAndManifest(spec, outputDir);
        result.Warnings.AddRange(_warnings);
        Report("Done");
        return result;
    }

    // Writes a "source" folder next to the output folder containing the
    // uncompressed image files, and a "scopeforge" JSON file beside the
    // output folder describing each image (scope, name, position, size,
    // intensity, opacity).
    void WriteSourceFolderAndManifest(ModSpec spec, string outputDir)
    {
        try
        {
            string? parentDir = Path.GetDirectoryName(Path.GetFullPath(outputDir));
            if (string.IsNullOrEmpty(parentDir))
                return;
            string sourceDir = Path.Combine(parentDir, "source");

            var images = new List<object>();
            foreach (var plan in spec.Scopes)
            {
                foreach (var img in plan.Images)
                {
                    if (img.SourcePath is null || !File.Exists(img.SourcePath))
                        continue;
                    string scopeDir = Path.Combine(sourceDir, plan.Def.Id);
                    Directory.CreateDirectory(scopeDir);
                    string sourceName = UniqueSourceName(scopeDir, img.SourcePath);
                    string dest = Path.Combine(scopeDir, sourceName);
                    if (!File.Exists(dest))
                        File.Copy(img.SourcePath, dest);
                    images.Add(new
                    {
                        scope = plan.Def.Id,
                        name = string.IsNullOrWhiteSpace(img.DisplayName)
                            ? Path.GetFileNameWithoutExtension(img.SourcePath)
                            : img.DisplayName,
                        source = Path.Combine("source", plan.Def.Id, sourceName),
                        offset = new { x = img.OffsetX, y = img.OffsetY },
                        size = plan.EffectiveSizeFor(img),
                        intensity = spec.NaturalIntensity,
                        opacity = spec.NaturalOpacity,
                    });
                }
            }

            var manifest = new { images };
            File.WriteAllText(
                Path.Combine(parentDir, "scopeforge"),
                JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex)
        {
            _warnings.Add($"source folder: {ex.Message}");
        }
    }

    static string ColourFolderName(ColourPreset preset) => $"colour {preset.ToString().ToLowerInvariant()}";

    // ---------------------------------------------------------------------

    /// <summary>Resolves the patch and entry an image will be written into, or null.</summary>
    public ReticleTarget? TryResolve(ScopeDef def)
    {
        try { return ResolveReticleTarget(def); }
        catch (Exception) { return null; }
    }

    ReticleTarget ResolveReticleTarget(ScopeDef def)
    {
        ulong? reticleFid = null;

        if (def.MatFolder is not null && _src.FolderExists(def.MatFolder))
        {
            foreach (var file in MatPatchFiles(def.MatFolder))
            {
                var pf = PatchFile.Parse(_src.Read(def.MatFolder, file));
                var mat = pf.Entries.FirstOrDefault(e => e.TypeId == ScopeCatalog.MaterialTypeId);
                if (mat is null)
                    continue;
                reticleFid = ScopeCatalog.FindReticleFid(mat.Main);
                if (reticleFid is not null)
                    break;
            }
        }

        if (!_src.FolderExists(def.ReticleFolder))
            throw new DirectoryNotFoundException($"template folder '{def.ReticleFolder}' is missing");

        foreach (var file in _src.ListFiles(def.ReticleFolder)
                                 .Where(f => f.EndsWith(".patch_0", StringComparison.OrdinalIgnoreCase))
                                 .OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            byte[] data = _src.Read(def.ReticleFolder, file);
            byte[]? gpu = ReadSidecar(def.ReticleFolder, file);

            PatchFile pf;
            try { pf = PatchFile.Parse(data, gpu); }
            catch (InvalidDataException) { continue; }

            PatchEntry? entry = null;
            if (reticleFid is { } fid)
                entry = pf.Entries.FirstOrDefault(e => e.Fid == fid && e.IsTexture && e.GSize > 0);

            // Fallback: the biggest texture in the patch is the visible artwork.
            entry ??= pf.TextureEntries.OrderByDescending(e => (long)e.Width * e.Height).FirstOrDefault();
            if (entry is null)
                continue;

            if (gpu is null)
                throw new InvalidDataException($"'{file}' has no .gpu_resources sidecar");

            if (entry.GpuOffset < 0 || entry.GpuOffset + entry.GSize > gpu.Length)
                throw new InvalidDataException($"'{file}' pixel range lies outside its sidecar");

            long expected = Dds.ChainSize(entry.DxgiFormat, entry.Width, entry.Height, entry.MipCount);
            if (expected != entry.GSize)
                throw new InvalidDataException($"'{file}' mip chain is {expected} bytes but entry says {entry.GSize}");

            // How much of the canvas the stock artwork occupies: surfaced on the
            // plan so the UI can offer "Like the original".
            float stockSpan = Dds.MeasureBrightSpan(gpu, entry) ?? 1f;

            return new ReticleTarget(file, data, gpu, entry, stockSpan);
        }

        throw new InvalidDataException("no replaceable texture found in the reticle patch");
    }

    void WriteReticleFolder(ScopePlan plan, ReticleTarget target, ReticleImage img, string dest,
                            bool srgbToLinear, BuildResult result)
    {
        var def = plan.Def;

        // How much of the canvas the image will occupy. The per-sight default
        // (def.VisibleFraction) keeps the art inside the part of the canvas the
        // optic actually shows.
        float fraction = plan.EffectiveSizeFor(img);

        // Dragging in the preview moves the image centre; the preview lens shows
        // def.VisibleFraction of the canvas, so convert the window-relative
        // offset into a canvas-relative one for the exporter.
        float visible = Math.Max(0.05f, def.VisibleFraction);
        float offsetX = img.OffsetX * visible;
        float offsetY = img.OffsetY * visible;

        using var loaded = LoadBitmap(img.SourcePath);
        using var prepared = TextureEncoder.Prepare(
            loaded, target.Entry.Width, target.Entry.Height,
            Dds.IsSingleChannel(target.Entry.DxgiFormat), srgbToLinear, fraction,
            offsetX, offsetY);

        string work = Path.Combine(Path.GetTempPath(), "ScopeForge", "enc");
        byte[] pixels = TextureEncoder.Encode(
            prepared, target.Entry.Width, target.Entry.Height,
            target.Entry.DxgiFormat, target.Entry.MipCount, work);

        if (pixels.Length != target.Entry.GSize)
            throw new InvalidDataException($"encoded {pixels.Length} bytes, expected {target.Entry.GSize}");

        byte[] gpu = (byte[])target.GpuBytes.Clone();
        Buffer.BlockCopy(pixels, 0, gpu, (int)target.Entry.GpuOffset, pixels.Length);

        Directory.CreateDirectory(dest);

        // Carry the rest of the template folder across (stub patches included) so
        // an image option is a drop-in replacement for the stock one.
        foreach (var file in _src.ListFiles(def.ReticleFolder))
        {
            if (string.Equals(file, target.PatchName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(file, target.PatchName + ".gpu_resources", StringComparison.OrdinalIgnoreCase))
                continue;
            CopyFile(def.ReticleFolder, file, dest, result);
        }

        File.WriteAllBytes(Path.Combine(dest, target.PatchName), target.PatchBytes);
        File.WriteAllBytes(Path.Combine(dest, target.PatchName + ".gpu_resources"), gpu);

        result.FileCount += 2;
        result.ByteCount += target.PatchBytes.Length + gpu.Length;
    }

    // Option-card images, written flat next to manifest.json. The original
    // file is copied as-is (no 700x700 resize) so full quality and the file
    // name are preserved. Identical images share one file: the cache key is
    // the picture's content hash, so using the same image in several scopes
    // writes it only once.
    string? WriteImageThumbnail(ReticleImage img, string outputDir, BuildResult result)
    {
        string key;
        try
        {
            key = ThumbnailKey(img.SourcePath);
        }
        catch (Exception ex)
        {
            _warnings.Add($"option image: {ex.Message}");
            return null;
        }

        if (_thumbCache.TryGetValue(key, out var cached))
            return cached;

        string name = UniqueImageName(outputDir, Path.GetFileName(img.SourcePath));
        string dest = Path.Combine(outputDir, name);
        try
        {
            File.Copy(img.SourcePath, dest);
            result.FileCount++;
            result.ByteCount += new FileInfo(dest).Length;
            _thumbCache[key] = name;
            return name;
        }
        catch (Exception ex)
        {
            _warnings.Add($"option image: {ex.Message}");
            return null;
        }
    }

    // Keeps the source file name; adds " (2)", " (3)", ... only when a
    // different image in this mod already uses the same name.
    static string UniqueImageName(string dir, string fileName)
    {
        string stem = Path.GetFileNameWithoutExtension(fileName);
        string ext = Path.GetExtension(fileName);
        string name = fileName;
        for (int n = 2; File.Exists(Path.Combine(dir, name)); n++)
            name = $"{stem} ({n}){ext}";
        return name;
    }

    // Keeps the source image's file name in the "source" folder; adds
    // " (2)", " (3)", ... only when a different image is already stored there
    // under the same name. An identical existing file is reused, so exporting
    // again to the same output root does not pile up copies.
    static string UniqueSourceName(string dir, string sourcePath)
    {
        string fileName = Path.GetFileName(sourcePath);
        string stem = Path.GetFileNameWithoutExtension(fileName);
        string ext = Path.GetExtension(fileName);
        string name = fileName;
        for (int n = 2; File.Exists(Path.Combine(dir, name)); n++)
        {
            if (SameFileContent(Path.Combine(dir, name), sourcePath))
                return name;
            name = $"{stem} ({n}){ext}";
        }
        return name;
    }

    static bool SameFileContent(string a, string b)
    {
        if (new FileInfo(a).Length != new FileInfo(b).Length)
            return false;
        using var sa = File.OpenRead(a);
        using var sb = File.OpenRead(b);
        return SHA256.HashData(sa).AsSpan().SequenceEqual(SHA256.HashData(sb));
    }

    static string ThumbnailKey(string sourcePath)
    {
        using var stream = File.OpenRead(sourcePath);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    string? WriteModIcon(ModSpec spec, string outputDir, BuildResult result)
    {
        if (string.IsNullOrWhiteSpace(spec.ModThumbnailPath) || !File.Exists(spec.ModThumbnailPath))
            return null;
        string name = "mod_icon.png";
        string dest = Path.Combine(outputDir, name);
        try
        {
            Thumbnails.SaveFromImage(spec.ModThumbnailPath, dest);
            result.FileCount++;
            result.ByteCount += new FileInfo(dest).Length;
            return name;
        }
        catch (Exception ex)
        {
            _warnings.Add($"Mod thumbnail: {ex.Message}");
            return null;
        }
    }

    string? WriteStockThumbnail(ScopeDef def, ReticleTarget target, string outputDir, BuildResult result)
    {
        string name = $"thumb_{def.Id}_original.png";
        string dest = Path.Combine(outputDir, name);
        if (!Thumbnails.TrySaveStock(target.GpuBytes, target.Entry, dest))
            return null;
        result.FileCount++;
        result.ByteCount += new FileInfo(dest).Length;
        return name;
    }

    void CopyFile(string folder, string file, string dest, BuildResult result)
    {
        byte[] data = _src.Read(folder, file);
        File.WriteAllBytes(Path.Combine(dest, file), data);
        result.FileCount++;
        result.ByteCount += data.Length;
    }

    void WriteColourPreset(ScopePlan plan, ColourPreset preset, ModSpec spec, string dest, BuildResult result)
    {
        var def = plan.Def;
        if (def.MatFolder is null)
            return;

        float[]? colour = preset switch
        {
            ColourPreset.Cyan => new[] { 0f, 1f, 1f },
            ColourPreset.Green => new[] { 0f, 1f, 0f },
            ColourPreset.Yellow => new[] { 1f, 0.5f, 0f },
            ColourPreset.Red => new[] { 1f, 0f, 0f },
            ColourPreset.Natural => new[] { 1f, 1f, 1f },
            _ => null,
        };

        Directory.CreateDirectory(dest);
        foreach (var file in _src.ListFiles(def.MatFolder))
        {
            byte[] data = _src.Read(def.MatFolder, file);

            bool patchable = preset != ColourPreset.Original &&
                             file.EndsWith(".patch_0", StringComparison.OrdinalIgnoreCase);
            if (patchable)
            {
                PatchFile? pf = TryParse(data);
                if (pf is not null)
                {
                    foreach (var e in pf.Entries.Where(e => e.TypeId == ScopeCatalog.MaterialTypeId))
                    {
                        var main = (byte[])e.Main.Clone();
                        if (colour is not null)
                            MaterialBlob.TrySet(main, MaterialBlob.ReticleColor, colour);
                        if (preset == ColourPreset.Natural)
                        {
                            MaterialBlob.TrySet(main, MaterialBlob.ReticleColorIntensity, new[] { spec.NaturalIntensity });
                            MaterialBlob.TrySet(main, MaterialBlob.ReticleOpacity, new[] { spec.NaturalOpacity });
                        }
                        Buffer.BlockCopy(main, 0, data, (int)e.MainOffset, main.Length);
                    }
                }
            }

            File.WriteAllBytes(Path.Combine(dest, file), data);
            result.FileCount++;
            result.ByteCount += data.Length;
        }

        // Also write the first image's encoded texture into this folder, so
        // Natural (and the tinted presets) use the picture's colours.
        var img = plan.Images.FirstOrDefault();
        if (img is not null)
        {
            ReticleTarget target = ResolveReticleTarget(def);
            WriteReticleFolder(plan, target, img, dest, spec.ConvertSrgbToLinear, result);
        }
    }

    static PatchFile? TryParse(byte[] data)
    {
        try { return PatchFile.Parse(data); }
        catch (InvalidDataException) { return null; }
    }

    void CopyAlwaysInclude(ScopeDef def, string outputDir, BuildResult result)
    {
        for (int i = 0; i < def.AlwaysInclude.Length; i++)
        {
            if (!_src.FolderExists(def.AlwaysInclude[i]))
                continue;
            string dest = Path.Combine(outputDir, def.Id, $"base {i + 1}");
            if (!Directory.Exists(dest))
                CopyFolder(def.AlwaysInclude[i], dest, result);
        }
    }

    void CopyFolder(string folder, string dest, BuildResult result)
    {
        Directory.CreateDirectory(dest);
        foreach (var file in _src.ListFiles(folder))
            CopyFile(folder, file, dest, result);
    }

    IEnumerable<string> MatPatchFiles(string folder) =>
        _src.ListFiles(folder)
            .Where(f => f.EndsWith(".patch_0", StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase);

    byte[]? ReadSidecar(string folder, string file)
    {
        string side = file + ".gpu_resources";
        foreach (var f in _src.ListFiles(folder))
            if (string.Equals(f, side, StringComparison.OrdinalIgnoreCase))
                return _src.Read(folder, f);
        return null;
    }

    static Bitmap LoadBitmap(string path)
    {
        // Copy through memory so the file handle is released immediately.
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var ms = new MemoryStream();
        fs.CopyTo(ms);
        ms.Position = 0;
        using var tmp = Image.FromStream(ms, useEmbeddedColorManagement: false, validateImageData: false);
        return new Bitmap(tmp);
    }

    static string SafeLabel(string name, int index)
    {
        string label = Path.GetFileNameWithoutExtension(name);
        if (string.IsNullOrWhiteSpace(label))
            label = $"Image {index}";
        return label.Length > 40 ? label[..40] : label;
    }

    // ---------------------------------------------------------------------

    static string BuildManifest(ModSpec spec,
                                List<(ScopeDef Def, List<ReticleOption> Options)> reticleGroups,
                                List<ScopeDef> colourGroups,
                                List<ScopeDef> casingGroups,
                                string? iconName)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();
            w.WriteNumber("Version", 1);
            w.WriteString("Guid", Guid.NewGuid().ToString());
            w.WriteString("Name", spec.Name);
            w.WriteString("Description", string.IsNullOrWhiteSpace(spec.Author)
                ? spec.Description
                : $"{spec.Description}\n\nMade by {spec.Author}");
            if (iconName is not null)
                w.WriteString("IconPath", iconName);
            w.WriteStartArray("Options");

            w.WriteStartObject();
            w.WriteString("Name", "------- HOW TO -------");
            w.WriteString("Description",
                "Generated with ScopeForge.\n" +
                "Pick one reticle per scope, then a colour, then optionally remove the scope casing.\n" +
                "Only one sub-option per group is installed at a time.");
            WriteInclude(w, new[] { "" });
            w.WriteEndObject();

            foreach (var (def, options) in reticleGroups)
            {
                string? groupImage = options.Select(o => o.Image).FirstOrDefault(i => i is not null);
                w.WriteStartObject();
                w.WriteString("Name", $"{def.GroupName} RETICLE");
                if (groupImage is not null)
                    w.WriteString("Image", groupImage);
                w.WriteStartArray("SubOptions");
                foreach (var opt in options)
                {
                    w.WriteStartObject();
                    w.WriteString("Name", opt.Label);
                    w.WriteString("Description", "");
                    if (opt.Image is not null)
                        w.WriteString("Image", opt.Image);
                    WriteInclude(w, ReticleInclude(def, opt.Folder));
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteEndObject();
            }

            foreach (var def in colourGroups)
            {
                w.WriteStartObject();
                w.WriteString("Name", $"{def.GroupName} COLOUR");
                w.WriteString("Description", "Natural keeps your image's own colours; tinted presets multiply it.");
                w.WriteStartArray("SubOptions");
                foreach (ColourPreset preset in Enum.GetValues<ColourPreset>())
                {
                    w.WriteStartObject();
                    w.WriteString("Name", preset.ToString());
                    w.WriteString("Description", preset == ColourPreset.Natural
                        ? "True colours from your image, no tint applied." : "");
                    WriteInclude(w, new[] { $"{def.Id}/{ColourFolderName(preset)}" });
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteEndObject();
            }

            foreach (var def in casingGroups)
            {
                w.WriteStartObject();
                w.WriteString("Name", $"{def.GroupName} CASING");
                w.WriteString("Description", "Remove the metal housing around the lens.");
                w.WriteStartArray("SubOptions");

                w.WriteStartObject();
                w.WriteString("Name", "Keep casing");
                w.WriteString("Description", "");
                WriteInclude(w, new[] { "" });
                w.WriteEndObject();

                w.WriteStartObject();
                w.WriteString("Name", "Remove casing");
                w.WriteString("Description", "");
                var inc = new List<string>();
                if (def.ClearFolder is not null) inc.Add($"{def.Id}/clear lens");
                inc.Add($"{def.Id}/nocasing");
                for (int i = 0; i < def.NoCasingExtra.Length; i++)
                    inc.Add($"{def.Id}/nocasing extra {i + 1}");
                WriteInclude(w, inc.ToArray());
                w.WriteEndObject();

                w.WriteEndArray();
                w.WriteEndObject();
            }

            w.WriteEndArray();
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    static string[] ReticleInclude(ScopeDef def, string reticleFolder)
    {
        var list = new List<string> { reticleFolder };
        for (int i = 0; i < def.AlwaysInclude.Length; i++)
            list.Add($"{def.Id}/base {i + 1}");
        return list.ToArray();
    }

    static void WriteInclude(Utf8JsonWriter w, string[] folders)
    {
        w.WriteStartArray("Include");
        foreach (var f in folders)
            w.WriteStringValue(f.Replace('\\', '/'));
        w.WriteEndArray();
    }
}
