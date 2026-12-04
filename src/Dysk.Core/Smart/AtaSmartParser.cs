namespace Dysk.Core.Smart;

/// <summary>ATA SMART READ DATA (512 bytes): version word, then 30 attribute entries of 12 bytes.</summary>
public static class AtaSmartParser
{
    private const int TotalLbasWritten = 241;
    private const int TotalHostSectorsWritten = 246; // Crucial / Micron

    /// <summary>
    /// Attribute 241 (fallback 246) raw value × sector size, in decimal TB. Null when neither attribute exists.
    /// Vendor units vary (some report 32 MiB units in 241); the UI labels this "approx".
    /// </summary>
    public static double? TotalLbasWrittenToTB(ReadOnlySpan<byte> smart, int sectorSize = 512)
    {
        var raw = Raw(smart, TotalLbasWritten) ?? Raw(smart, TotalHostSectorsWritten);
        return raw is null ? null : raw.Value * (double)sectorSize / 1e12;
    }

    private static ulong? Raw(ReadOnlySpan<byte> smart, int id)
    {
        for (int i = 0; i < 30; i++)
        {
            int o = 2 + i * 12;
            if (o + 12 > smart.Length) break;
            if (smart[o] != id) continue;
            ulong v = 0;
            for (int b = 0; b < 6; b++) v |= (ulong)smart[o + 5 + b] << (8 * b);
            return v;
        }
        return null;
    }
}
