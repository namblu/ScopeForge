using System.Drawing;

namespace ScopeForge.Core;

public enum ColourPreset
{
    Original,
    Natural,
    Cyan,
    Green,
    Yellow,
    Red,
}

public sealed class ReticleImage
{
    public required string SourcePath { get; init; }
    public required string DisplayName { get; init; }
    /// <summary>
    /// Image centre offset set by dragging in the preview, as a fraction of the
    /// sight window's width/height. Applied when exporting the texture.
    /// </summary>
    public float OffsetX { get; set; }
    public float OffsetY { get; set; }
    /// <summary>Square preview thumbnail, owned by this object.</summary>
    public Bitmap? Thumbnail { get; set; }
    public string? Error { get; set; }

    /// <summary>
    /// Optional per-image size fraction (0.05..2). When null, the image uses
    /// the scope's <see cref="ScopePlan.SizeFraction"/>.
    /// </summary>
    public float? SizeFraction { get; set; }

    /// <summary>
    /// Optional per-image emissive intensity (natural brightness). When null,
    /// the image uses the spec's natural default.
    /// </summary>
    public float? Intensity { get; set; }

    /// <summary>
    /// Optional per-image opacity. When null, the image uses the spec's
    /// natural default.
    /// </summary>
    public float? Opacity { get; set; }
}

public sealed class ScopePlan
{
    public required ScopeDef Def { get; init; }
    public List<ReticleImage> Images { get; } = new();
    public bool RemoveCasing { get; set; } = true;

    /// <summary>
    /// How much of the texture canvas the image should fill, 0..2. Defaults to
    /// the part of the canvas the sight actually shows, so nothing important is
    /// cropped and nothing is blown up. Values above 1 enlarge the image past the
    /// canvas (the lens then shows a cropped, zoomed-in centre).
    /// </summary>
    public float SizeFraction { get; set; } = 1f;

    /// <summary>
    /// Fraction of the canvas the template's own reticle artwork covers, measured
    /// from the loaded template. -1 until it has been resolved.
    /// </summary>
    public float StockSpan { get; set; } = -1f;

    public float EffectiveSize => Math.Clamp(SizeFraction, 0.05f, 2f);

    /// <summary>
    /// The effective size for a given image: its own <see cref="ReticleImage.SizeFraction"/>
    /// when set, otherwise the scope's size.
    /// </summary>
    public float EffectiveSizeFor(ReticleImage? image) =>
        image is not null && image.SizeFraction.HasValue
            ? Math.Clamp(image.SizeFraction.Value, 0.05f, 2f)
            : EffectiveSize;
}

public sealed class ModSpec
{
    public ModSpec()
    {
        foreach (var def in ScopeCatalog.Scopes)
            Scopes.Add(new ScopePlan { Def = def, SizeFraction = def.VisibleFraction });
    }

    public string Name { get; set; } = "My Custom Scopes";
    public string Author { get; set; } = "";
    public string Description { get; set; } = "Custom scope reticles generated with ScopeForge.";
    public string OutputRoot { get; set; } = "";
    public string TemplatePath { get; set; } = "";
    /// <summary>Optional image used as the mod icon (manifest IconPath).</summary>
    public string? ModThumbnailPath { get; set; }
    public List<ScopePlan> Scopes { get; } = new();
    public float NaturalIntensity { get; set; } = 1.0f;
    public float NaturalOpacity { get; set; } = 1.0f;
    public bool IncludeOriginal { get; set; } = true;
    /// <summary>Store linear values (correct for a linear renderer) instead of raw sRGB bytes.</summary>
    public bool ConvertSrgbToLinear { get; set; } = true;
    /// <summary>Also emit a .zip of the mod folder so it can be dropped straight into Arsenal.</summary>
    public bool CreateZip { get; set; } = true;

    public IEnumerable<ScopePlan> WithImages => Scopes.Where(s => s.Images.Count > 0);
    public int ImageCount => Scopes.Sum(s => s.Images.Count);
}
