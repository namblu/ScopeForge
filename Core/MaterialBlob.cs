using System.Buffers.Binary;

namespace ScopeForge.Core;

/// <summary>
/// Minimal reader/writer for Helldivers 2 Stingray material blobs.
/// Layout (all little endian):
///   u32 @ 64   type count
///   u32 @ 104  variable count
///   @ 136       type table:      count x u32 keys, then count x u64 ids
///   @ 136+12n   variable records: count x (u32 klass, u32 element, u32 vid, u32 offset, u32 state)
///   then        value pool; a value lives at pool + offset
/// </summary>
public static class MaterialBlob
{
    public const uint ReticleColor = 0xfa2ceef2;          // vector3
    public const uint ReticleColorIntensity = 0xd177ec1f;  // float
    public const uint ReticleOpacity = 0x21ae1ffc;         // float
    public const uint LensOpacityMul = 0x9c94aff8;         // float
    public const uint ReticuleScale = 0x8915dbd3;          // vector2
    public const uint LensColor = 0xa08c4aac;              // vector3
    public const uint LensEmissiveColor = 0xc92c1af4;      // vector3
    public const uint LensEmissiveIntensity = 0xf4ed50e6;  // float

    struct VarRef
    {
        public uint Vid;
        public int ValueOffset;
        public int Count;
    }

    static List<VarRef>? ReadTable(byte[] blob)
    {
        if (blob.Length < 136)
            return null;

        uint typeCount = BinaryPrimitives.ReadUInt32LittleEndian(blob.AsSpan(64));
        uint varCount = BinaryPrimitives.ReadUInt32LittleEndian(blob.AsSpan(104));

        long recordsStart = 136L + 12L * typeCount;
        if (recordsStart + 20L * varCount > blob.Length)
            return null;

        var list = new List<VarRef>((int)varCount);
        for (int i = 0; i < varCount; i++)
        {
            int o = (int)(recordsStart + 20L * i);
            uint klass = BinaryPrimitives.ReadUInt32LittleEndian(blob.AsSpan(o));
            uint vid = BinaryPrimitives.ReadUInt32LittleEndian(blob.AsSpan(o + 8));
            uint valueOffset = BinaryPrimitives.ReadUInt32LittleEndian(blob.AsSpan(o + 12));

            int count = klass switch { 0 => 1, 1 => 2, 2 => 3, 3 => 4, _ => 0 };
            if (count == 0)
                continue;

            long abs = recordsStart + 20L * varCount + valueOffset;
            if (abs + 4L * count > blob.Length)
                continue;

            list.Add(new VarRef { Vid = vid, ValueOffset = (int)abs, Count = count });
        }
        return list;
    }

    public static bool TryGet(byte[] blob, uint vid, out float[] values)
    {
        values = Array.Empty<float>();
        var table = ReadTable(blob);
        if (table is null)
            return false;

        foreach (var v in table)
        {
            if (v.Vid != vid)
                continue;
            values = new float[v.Count];
            for (int i = 0; i < v.Count; i++)
                values[i] = BinaryPrimitives.ReadSingleLittleEndian(blob.AsSpan(v.ValueOffset + 4 * i));
            return true;
        }
        return false;
    }

    /// <summary>Overwrites a shader variable's floats in place. Returns false if absent.</summary>
    public static bool TrySet(byte[] blob, uint vid, ReadOnlySpan<float> values)
    {
        var table = ReadTable(blob);
        if (table is null)
            return false;

        foreach (var v in table)
        {
            if (v.Vid != vid)
                continue;
            for (int i = 0; i < v.Count && i < values.Length; i++)
                BinaryPrimitives.WriteSingleLittleEndian(blob.AsSpan(v.ValueOffset + 4 * i), values[i]);
            return true;
        }
        return false;
    }

    public static bool Has(byte[] blob, uint vid) => TryGet(blob, vid, out _);
}
