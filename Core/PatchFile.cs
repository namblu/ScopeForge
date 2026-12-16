using System.Buffers.Binary;
using System.Text;

namespace ScopeForge.Core;

/// <summary>
/// One resource entry inside a Helldivers 2 .patch_N archive.
/// Entry row layout is 7 x uint64 followed by 6 x uint32 (80 bytes).
/// </summary>
public sealed class PatchEntry
{
    public ulong Fid;
    public ulong TypeId;
    public long MainOffset;
    public long StreamOffset;
    public long GpuOffset;
    public ulong X5;
    public ulong X6;
    public uint Size;
    public uint SSize;
    public uint GSize;
    public uint X10;
    public uint X11;
    public uint Index;

    /// <summary>Raw 80 byte row as it appears in the file.</summary>
    public byte[] Row = Array.Empty<byte>();

    /// <summary>The resource payload inside the .patch_N file (no pixels).</summary>
    public byte[] Main = Array.Empty<byte>();

    /// <summary>Offset of the embedded DDS header inside <see cref="Main"/>, or -1.</summary>
    public int DdsOffset = -1;

    public int Width;
    public int Height;
    public int MipCount;
    public uint DxgiFormat;

    public bool IsTexture => DdsOffset >= 0;
}

public static class Dds
{
    public const uint BC1_UNORM = 71;
    public const uint BC1_UNORM_SRGB = 72;
    public const uint BC3_UNORM = 77;
    public const uint BC3_UNORM_SRGB = 78;
    public const uint BC4_UNORM = 80;
    public const uint BC5_UNORM = 83;
    public const uint BC7_UNORM = 98;
    public const uint BC7_UNORM_SRGB = 99;
    public const uint R8G8B8A8_UNORM = 28;
    public const uint R8_UNORM = 61;

    /// <summary>texconv -f name for a DXGI format, or null when unsupported.</summary>
    public static string? TexconvName(uint dxgi) => dxgi switch
    {
        BC1_UNORM => "BC1_UNORM",
        BC1_UNORM_SRGB => "BC1_UNORM_SRGB",
        BC3_UNORM => "BC3_UNORM",
        BC3_UNORM_SRGB => "BC3_UNORM_SRGB",
        BC4_UNORM => "BC4_UNORM",
        BC5_UNORM => "BC5_UNORM",
        BC7_UNORM => "BC7_UNORM",
        BC7_UNORM_SRGB => "BC7_UNORM_SRGB",
        R8G8B8A8_UNORM => "R8G8B8A8_UNORM",
        R8_UNORM => "R8_UNORM",
        _ => null,
    };

    /// <summary>Single channel formats only carry luminance; colour would be lost.</summary>
    public static bool IsSingleChannel(uint dxgi) =>
        dxgi is BC4_UNORM or R8_UNORM;

    public static int BlockBytes(uint dxgi) => dxgi switch
    {
        BC1_UNORM or BC1_UNORM_SRGB or BC4_UNORM or R8_UNORM => 8,
        BC3_UNORM or BC3_UNORM_SRGB or BC5_UNORM or BC7_UNORM or BC7_UNORM_SRGB => 16,
        _ => 4,
    };

    public static bool IsBlockCompressed(uint dxgi) =>
        dxgi is BC1_UNORM or BC1_UNORM_SRGB or BC3_UNORM or BC3_UNORM_SRGB
              or BC4_UNORM or BC5_UNORM or BC7_UNORM or BC7_UNORM_SRGB;

    /// <summary>Total byte size of a mip chain, used to validate texconv output.</summary>
    public static long ChainSize(uint dxgi, int width, int height, int mips)
    {
        long total = 0;
        int w = width, h = height;
        for (int i = 0; i < mips; i++)
        {
            total += MipSize(dxgi, w, h);
            w = Math.Max(1, w >> 1);
            h = Math.Max(1, h >> 1);
        }
        return total;
    }

    public static long MipSize(uint dxgi, int w, int h)
    {
        if (IsBlockCompressed(dxgi))
        {
            int bw = Math.Max(1, (w + 3) / 4);
            int bh = Math.Max(1, (h + 3) / 4);
            return (long)bw * bh * BlockBytes(dxgi);
        }
        return (long)w * h * BlockBytes(dxgi);
    }

    /// <summary>
    /// Measures how much of the top mip is actually lit, as a fraction of the
    /// canvas (longest side). Only the block end points are inspected, which is
    /// enough to find the extent of the artwork without decoding every texel.
    /// Returns null for formats this does not understand.
    /// </summary>
    public static float? MeasureBrightSpan(byte[] gpu, PatchEntry e, float luminanceThreshold = 0.20f)
    {
        if (e.GSize == 0 || e.GpuOffset < 0 || e.Width <= 0 || e.Height <= 0)
            return null;

        int blockBytes;
        int colourOffset;
        switch (e.DxgiFormat)
        {
            case BC1_UNORM:
            case BC1_UNORM_SRGB:
                blockBytes = 8; colourOffset = 0; break;
            case BC3_UNORM:
            case BC3_UNORM_SRGB:
                blockBytes = 16; colourOffset = 8; break;
            case BC4_UNORM:
                blockBytes = 8; colourOffset = -1; break;
            default:
                return null;
        }

        int bw = Math.Max(1, (e.Width + 3) / 4);
        int bh = Math.Max(1, (e.Height + 3) / 4);
        long need = (long)bw * bh * blockBytes;
        if (e.GpuOffset + need > gpu.Length)
            return null;

        int minX = bw, minY = bh, maxX = -1, maxY = -1;
        for (int by = 0; by < bh; by++)
        {
            for (int bx = 0; bx < bw; bx++)
            {
                int p = (int)(e.GpuOffset + ((long)by * bw + bx) * blockBytes);
                float lum;
                if (colourOffset < 0)
                {
                    // BC4: two 8 bit end points.
                    lum = Math.Max(gpu[p], gpu[p + 1]) / 255f;
                }
                else
                {
                    ushort c0 = (ushort)(gpu[p + colourOffset] | (gpu[p + colourOffset + 1] << 8));
                    ushort c1 = (ushort)(gpu[p + colourOffset + 2] | (gpu[p + colourOffset + 3] << 8));
                    lum = Math.Max(Luminance565(c0), Luminance565(c1));
                }

                if (lum < luminanceThreshold)
                    continue;

                if (bx < minX) minX = bx;
                if (bx > maxX) maxX = bx;
                if (by < minY) minY = by;
                if (by > maxY) maxY = by;
            }
        }

        if (maxX < 0)
            return null;

        // Block counts back to a fraction of the longest canvas side, plus one
        // block of padding because a block spans 4 texels.
        int canvas = Math.Max(e.Width, e.Height);
        int spanX = (maxX - minX + 1) * 4;
        int spanY = (maxY - minY + 1) * 4;
        float span = (float)Math.Max(spanX, spanY) / canvas;
        return Math.Clamp(span, 0f, 1f);
    }

    static float Luminance565(ushort c)
    {
        int r = (c >> 11) & 0x1F;
        int g = (c >> 5) & 0x3F;
        int b = c & 0x1F;
        // Replicate bits so 0x1F maps to full scale.
        float rf = (r * 255 + 15) / 31 / 255f;
        float gf = (g * 255 + 31) / 63 / 255f;
        float bf = (b * 255 + 15) / 31 / 255f;
        return 0.299f * rf + 0.587f * gf + 0.114f * bf;
    }
}

public sealed class PatchFile
{
    public const uint Magic = 0xF0000011;
    public const int HeaderSize = 72;
    public const int TypeRowSize = 32;
    public const int EntryRowSize = 80;

    public byte[] Data = Array.Empty<byte>();
    public byte[] Gpu = Array.Empty<byte>();
    public uint TypeCount;
    public uint EntryCount;
    public readonly List<PatchEntry> Entries = new();

    public static PatchFile Parse(byte[] data, byte[]? gpu = null)
    {
        if (data.Length < HeaderSize)
            throw new InvalidDataException($"Patch too small ({data.Length} bytes).");

        uint magic = BinaryPrimitives.ReadUInt32LittleEndian(data);
        if (magic != Magic)
            throw new InvalidDataException($"Bad patch magic 0x{magic:X8}.");

        var pf = new PatchFile
        {
            Data = data,
            Gpu = gpu ?? Array.Empty<byte>(),
            TypeCount = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(4)),
            EntryCount = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(8)),
        };

        long o = HeaderSize + (long)TypeRowSize * pf.TypeCount;
        if (o + (long)EntryRowSize * pf.EntryCount > data.Length)
            throw new InvalidDataException("Entry table runs past end of patch.");

        for (int i = 0; i < pf.EntryCount; i++)
        {
            var row = data.AsSpan((int)o, EntryRowSize);
            var e = new PatchEntry
            {
                Fid = BinaryPrimitives.ReadUInt64LittleEndian(row),
                TypeId = BinaryPrimitives.ReadUInt64LittleEndian(row[8..]),
                MainOffset = (long)BinaryPrimitives.ReadUInt64LittleEndian(row[16..]),
                StreamOffset = (long)BinaryPrimitives.ReadUInt64LittleEndian(row[24..]),
                GpuOffset = (long)BinaryPrimitives.ReadUInt64LittleEndian(row[32..]),
                X5 = BinaryPrimitives.ReadUInt64LittleEndian(row[40..]),
                X6 = BinaryPrimitives.ReadUInt64LittleEndian(row[48..]),
                Size = BinaryPrimitives.ReadUInt32LittleEndian(row[56..]),
                SSize = BinaryPrimitives.ReadUInt32LittleEndian(row[60..]),
                GSize = BinaryPrimitives.ReadUInt32LittleEndian(row[64..]),
                X10 = BinaryPrimitives.ReadUInt32LittleEndian(row[68..]),
                X11 = BinaryPrimitives.ReadUInt32LittleEndian(row[72..]),
                Index = BinaryPrimitives.ReadUInt32LittleEndian(row[76..]),
                Row = row.ToArray(),
            };

            if (e.MainOffset >= 0 && e.MainOffset + e.Size <= data.Length)
            {
                e.Main = data.AsSpan((int)e.MainOffset, (int)e.Size).ToArray();
                PopulateDds(e);
            }
            pf.Entries.Add(e);
            o += EntryRowSize;
        }
        return pf;
    }

    static void PopulateDds(PatchEntry e)
    {
        int d = IndexOf(e.Main, "DDS "u8);
        if (d < 0 || d + 92 > e.Main.Length)
            return;

        e.DdsOffset = d;
        e.Height = (int)BinaryPrimitives.ReadUInt32LittleEndian(e.Main.AsSpan(d + 12));
        e.Width = (int)BinaryPrimitives.ReadUInt32LittleEndian(e.Main.AsSpan(d + 16));
        e.MipCount = (int)BinaryPrimitives.ReadUInt32LittleEndian(e.Main.AsSpan(d + 28));

        // DDS_PIXELFORMAT starts at d + 76; dwFourCC at d + 84.
        bool dx10 = e.Main.Length >= d + 84 + 4 &&
                    e.Main[d + 84] == (byte)'D' && e.Main[d + 85] == (byte)'X' &&
                    e.Main[d + 86] == (byte)'1' && e.Main[d + 87] == (byte)'0';
        if (dx10 && d + 132 <= e.Main.Length)
            e.DxgiFormat = BinaryPrimitives.ReadUInt32LittleEndian(e.Main.AsSpan(d + 128));
        else if (e.Main.Length >= d + 88)
        {
            string fourcc = Encoding.ASCII.GetString(e.Main, d + 84, 4);
            e.DxgiFormat = fourcc switch
            {
                "DXT1" => Dds.BC1_UNORM,
                "DXT5" => Dds.BC3_UNORM,
                "ATI2" => Dds.BC5_UNORM,
                "BC4U" => Dds.BC4_UNORM,
                _ => 0,
            };
        }

        if (e.MipCount <= 0)
            e.MipCount = 1;
    }

    static int IndexOf(byte[] haystack, ReadOnlySpan<byte> needle)
    {
        var span = haystack.AsSpan();
        int i = span.IndexOf(needle);
        return i;
    }

    /// <summary>Length of the DDS header (128, or 148 with the DX10 extension).</summary>
    public static int DdsHeaderLength(byte[] main, int ddsOffset)
    {
        bool dx10 = ddsOffset + 88 <= main.Length &&
                    main[ddsOffset + 84] == (byte)'D' && main[ddsOffset + 85] == (byte)'X' &&
                    main[ddsOffset + 86] == (byte)'1' && main[ddsOffset + 87] == (byte)'0';
        return dx10 ? 148 : 128;
    }

    public IEnumerable<PatchEntry> TextureEntries => Entries.Where(e => e.IsTexture && e.GSize > 0);

    public PatchEntry? FindByFid(ulong fid) => Entries.FirstOrDefault(e => e.Fid == fid);
}
