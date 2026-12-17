using System.Buffers.Binary;

namespace ScopeForge.Core;

/// <summary>Outline of the sight's window, used by the preview.</summary>
public enum LensShape
{
    Circle,
    RoundedRectangle,
}

public sealed record ScopeDef(
    string Id,
    string Title,
    string GroupName,
    string ReticleFolder,
    string? MatFolder,
    string? ClearFolder,
    string? NoCasingFolder,
    string[] NoCasingExtra,
    string[] AlwaysInclude,
    // How much of the reticle canvas is actually on screen for this sight, as a
    // fraction of the canvas width. Measured in game with the ring probe:
    // a value of 1.0 means the art canvas roughly fills the lens, 0.56 means the
    // plane is so large that only the middle 56% survives.
    float VisibleFraction = 1f,
    // Window shape for the preview: width/height aspect and corner radius as a
    // fraction of the shorter side.
    LensShape Shape = LensShape.Circle,
    float LensAspect = 1f,
    float LensCorner = 0.2f);

/// <summary>
/// The sights that exist in game, mapped to the template folders that carry
/// their reticle texture / material / casing patches.
/// </summary>
public static class ScopeCatalog
{
    public static IReadOnlyList<ScopeDef> Scopes { get; } = new ScopeDef[]
    {
        new("10x", "10x Sniper Scope", "10X SCOPE",
            "10x/10x tex default", "10x/10x mat default", "10x/10x tex clear",
            "10x/10x scope - no casing - unit", Array.Empty<string>(), Array.Empty<string>(),
            // Measured: 5 probe rings visible, so the plane is ~1.8x the lens.
            0.54f),

        new("4x", "4x Scope", "4X SCOPE",
            "4x/4x tex default", "4x/4x mat default", "4x/4x tex clear",
            "4x/4x scope - no casing - unit", Array.Empty<string>(), Array.Empty<string>(),
            // Measured: 8.5 probe rings visible.
            0.85f),

        new("2x", "2x Scope", "2X SCOPE",
            "2x/2x tex default", "2x/2x mat default", "2x/2x tex clear",
            "2x/2x scope - no casing - unit", Array.Empty<string>(), Array.Empty<string>(),
            // Measured: 6 probe rings visible.
            0.60f),

        new("1point5", "1.5x Tube Sight", "1.5X SCOPE",
            "1point5/1point5 tex default", "1point5/1point5 mat default", "1point5/1point5 tex clear",
            "1point5/1point5 - no casing - unit", Array.Empty<string>(), Array.Empty<string>(),
            // Measured: 6.5 probe rings visible.
            0.65f),

        new("mk2", "MK2 Scope", "MK2 SCOPE",
            "mk2/mk2 tex default", "mk2/mk2 mat default", "mk2/mk2 tex clear",
            "mk2/MK2 scope - no casing - unit", Array.Empty<string>(), Array.Empty<string>(),
            // Measured: 7 probe rings visible.
            0.70f),

        new("reflex", "Reflex Sight", "REFLEX SIGHT",
            "reflex/reflex tex default", "reflex/reflex mat default", "reflex/reflex tex clear",
            "reflex/reflex scope - no casing - unit", Array.Empty<string>(), Array.Empty<string>(),
            // Measured: the window is a tall rectangle, ~9 rings wide by ~12 high,
            // so width is the limit.
            0.88f, LensShape.RoundedRectangle, 9f / 12f, 0.3f),

        new("holo", "Holo Sight", "HOLO SIGHT",
            "holo/holo tex default", "holo/holo mat default", "holo/holo tex clear",
            "holo/holo scope - no casing - unit", Array.Empty<string>(), Array.Empty<string>(),
            // Measured: the 9th ring meets the sides.
            0.90f, LensShape.RoundedRectangle, 1f, 0.22f),

        new("support", "Support Scope", "SUPPORT SCOPE",
            "support scope/support scope tex default", "support scope/support scope mat default",
            "support scope/support scope tex clear",
            "support scope/support scope - no casing - unit", Array.Empty<string>(), Array.Empty<string>(),
            // Measured: the 10th ring is just clipped, so the plane is a hair
            // smaller than the lens.
            0.99f),

        new("railgun", "Railgun Scope", "RAILGUN SCOPE",
            "railgun/railgun tex default", "railgun/railgun mat default", "railgun/railgun tex clear",
            "railgun/railgun scope - no casing - unit",
            new[] { "railgun/railgun tex outer clean" }, Array.Empty<string>(),
            // Measured: only the 5th ring fits at the corners.
            0.50f, LensShape.RoundedRectangle, 1f, 0.22f),

        new("maxigun", "Maxigun Sight", "MAXIGUN SIGHT",
            "M1000/M1000 Holo Sight - Tex - Base",
            "M1000/M1000 Holo Sight - Mat - Clear - Green - Scale 1",
            null,
            "M1000/M1000 Holo Sight - Unit", Array.Empty<string>(),
            new[] { "M1000/M1000 Holo Sight - Tex - Normal flat" }),

        new("ironsight", "Iron Sight", "IRON SIGHT",
            "iron sight/iron sight simple tex destiny",
            "iron sight/iron sight simple mat alphaclip",
            null,
            "iron sight/iron sight simple unit", Array.Empty<string>(), Array.Empty<string>()),
    };

    public static ScopeDef? Find(string id) => Scopes.FirstOrDefault(s => s.Id == id);

    public const ulong MaterialTypeId = 0xeac0b497876adedf;
    public const ulong TextureTypeId = 0xcd4238c6a0c69e32;
    public const uint ReticleTextureSlot = 0xbdc07044;

    /// <summary>Finds the resource id bound to the material's ReticleTexture slot.</summary>
    public static ulong? FindReticleFid(byte[] materialBlob)
    {
        if (materialBlob.Length < 136)
            return null;
        uint typeCount = BinaryPrimitives.ReadUInt32LittleEndian(materialBlob.AsSpan(64));
        long idsStart = 136L + 4L * typeCount;
        if (idsStart + 8L * typeCount > materialBlob.Length)
            return null;

        for (int i = 0; i < typeCount; i++)
        {
            uint key = BinaryPrimitives.ReadUInt32LittleEndian(materialBlob.AsSpan((int)(136 + 4L * i)));
            if (key != ReticleTextureSlot)
                continue;
            return BinaryPrimitives.ReadUInt64LittleEndian(materialBlob.AsSpan((int)(idsStart + 8L * i)));
        }
        return null;
    }
}
