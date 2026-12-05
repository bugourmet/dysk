using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Dysk.Core.Smart;

/// <param name="TotalWrittenTB">Decimal TB written over the drive's life; null when unavailable.</param>
public sealed record DriveWear(string DriveId, string Model, bool IsNvme, double? TotalWrittenTB, string? Unavailable);

public interface IDriveWearReader
{
    IReadOnlyList<DriveWear> ReadAll();
}

/// <summary>
/// Best-effort drive wear via \\.\PhysicalDriveN: NVMe health log through IOCTL_STORAGE_QUERY_PROPERTY,
/// SATA SMART attributes through SMART_RCV_DRIVE_DATA. Failures become DriveWear.Unavailable, never exceptions.
/// Not unit-tested (hardware); exercised via tools/CollectorProbe --smart.
/// </summary>
public sealed partial class DriveWearReader : IDriveWearReader
{
    private const uint IoctlStorageQueryProperty = 0x002D1400;
    private const uint SmartRcvDriveData = 0x0007C088;
    private const int BusTypeNvme = 17;
    private const uint GenericRead = 0x80000000, GenericWrite = 0x40000000;
    private const uint ShareReadWrite = 3, OpenExisting = 3;

    public IReadOnlyList<DriveWear> ReadAll()
    {
        var list = new List<DriveWear>();
        for (int n = 0; n < 32; n++)
        {
            var path = $@"\\.\PhysicalDrive{n}";
            using var query = Open(path, 0);
            if (query.IsInvalid) continue;

            var (model, bus) = Describe(query);
            var id = $"disk{n}";
            try
            {
                if (bus == BusTypeNvme)
                {
                    var log = NvmeHealthLog(query);
                    list.Add(log is null
                        ? new DriveWear(id, model, true, null, "The drive did not return its health log (try running as administrator).")
                        : new DriveWear(id, model, true, NvmeHealthParser.DataUnitsWrittenToTB(log), null));
                }
                else
                {
                    list.Add(ReadAta(path, n, id, model, IncursSeekPenalty(query)));
                }
            }
            catch (Exception e)
            {
                list.Add(new DriveWear(id, model, bus == BusTypeNvme, null, e.Message));
            }
        }
        return list;
    }

    private static SafeFileHandle Open(string path, uint access) =>
        CreateFileW(path, access, ShareReadWrite, 0, OpenExisting, 0, 0);

    /// <summary>StorageDeviceProperty → STORAGE_DEVICE_DESCRIPTOR (ProductIdOffset @16, BusType @28).</summary>
    private static (string Model, int Bus) Describe(SafeFileHandle h)
    {
        var input = new byte[12]; // PropertyId=0 (StorageDeviceProperty), QueryType=0 (Standard)
        var output = new byte[1024];
        if (!DeviceIoControl(h, IoctlStorageQueryProperty, input, input.Length, output, output.Length, out _, 0))
            return ("Unknown drive", -1);
        int productOffset = BinaryPrimitives.ReadInt32LittleEndian(output.AsSpan(16));
        int bus = BinaryPrimitives.ReadInt32LittleEndian(output.AsSpan(28));
        return (CString(output, productOffset) ?? "Unknown drive", bus);
    }

    /// <summary>StorageDeviceProtocolSpecificProperty (50), NVMe log page 0x02, 512 bytes.</summary>
    private static byte[]? NvmeHealthLog(SafeFileHandle h)
    {
        const int specificSize = 40; // STORAGE_PROTOCOL_SPECIFIC_DATA
        var buf = new byte[8 + specificSize + 512];
        var s = buf.AsSpan();
        BinaryPrimitives.WriteInt32LittleEndian(s[0..], 50);            // PropertyId
        BinaryPrimitives.WriteInt32LittleEndian(s[4..], 0);             // PropertyStandardQuery
        BinaryPrimitives.WriteInt32LittleEndian(s[8..], 3);             // ProtocolTypeNvme
        BinaryPrimitives.WriteInt32LittleEndian(s[12..], 2);            // NVMeDataTypeLogPage
        BinaryPrimitives.WriteInt32LittleEndian(s[16..], 0x02);         // SMART / Health log
        BinaryPrimitives.WriteInt32LittleEndian(s[20..], 0);            // sub value
        BinaryPrimitives.WriteInt32LittleEndian(s[24..], specificSize); // ProtocolDataOffset
        BinaryPrimitives.WriteInt32LittleEndian(s[28..], 512);          // ProtocolDataLength

        if (!DeviceIoControl(h, IoctlStorageQueryProperty, buf, buf.Length, buf, buf.Length, out _, 0)) return null;
        // Output: STORAGE_PROTOCOL_DATA_DESCRIPTOR = Version(4) Size(4) + STORAGE_PROTOCOL_SPECIFIC_DATA(40); data at 8 + ProtocolDataOffset.
        int offset = BinaryPrimitives.ReadInt32LittleEndian(buf.AsSpan(8 + 16));
        int length = BinaryPrimitives.ReadInt32LittleEndian(buf.AsSpan(8 + 20));
        if (length < 64 || 8 + offset + length > buf.Length) return null;
        return buf.AsSpan(8 + offset, length).ToArray();
    }

    /// <summary>
    /// SATA: SMART attributes 241/246 via ATA pass-through, then ATA Device Statistics (sectors written),
    /// then the legacy SMART IOCTL. Errors are kept so the UI can say why a drive is unavailable.
    /// </summary>
    private static DriveWear ReadAta(string path, int n, string id, string model, bool isHdd)
    {
        using var rw = Open(path, GenericRead | GenericWrite);
        if (rw.IsInvalid)
        {
            var err = Marshal.GetLastPInvokeError();
            return new DriveWear(id, model, false, null, isHdd ? NoTotalMessage(true, false, [])
                : err == 5 ? "SMART data not available: Dysk is not running as administrator."
                : $"SMART data not available: cannot open the drive (error {err}).");
        }

        var errors = new List<string>();
        bool gotSmart = false;
        var smart = AtaPassThrough(rw, SmartReadData, errors) ?? AtaSmart(rw, n, errors);
        if (smart is not null)
        {
            gotSmart = true;
            if (AtaSmartParser.TotalLbasWrittenToTB(smart) is { } tb) return new DriveWear(id, model, false, tb, null);
        }

        var stats = AtaPassThrough(rw, ReadDeviceStatistics, errors);
        if (stats is not null && DeviceStatisticsParser.LogicalSectorsWrittenToTB(stats) is { } tb2)
            return new DriveWear(id, model, false, tb2, null);

        return new DriveWear(id, model, false, null, NoTotalMessage(isHdd, gotSmart || stats is not null, errors));
    }

    /// <summary>Why a drive has no lifetime-writes figure. Hard drives have no write-endurance (TBW) limit.</summary>
    public static string NoTotalMessage(bool isHdd, bool readable, IReadOnlyList<string> errors) =>
        isHdd ? "Hard drive: write wear doesn't apply (no TBW limit)."
        : readable ? "This drive does not report total bytes written."
        : $"SMART data not available (the drive controller, e.g. USB or RAID, may hide it; {string.Join(", ", errors.Distinct())}).";

    /// <summary>StorageDeviceSeekPenaltyProperty (7) → DEVICE_SEEK_PENALTY_DESCRIPTOR.IncursSeekPenalty @8. True = spinning disk.</summary>
    private static bool IncursSeekPenalty(SafeFileHandle h)
    {
        var input = new byte[12];
        BinaryPrimitives.WriteInt32LittleEndian(input, 7);
        var output = new byte[12];
        return DeviceIoControl(h, IoctlStorageQueryProperty, input, input.Length, output, output.Length, out var n, 0) && n >= 9 && output[8] != 0;
    }

    // ATA task file: Features, SectorCount, LBA low, LBA mid, LBA high, Device, Command, reserved.
    private static readonly byte[] SmartReadData = [0xD0, 1, 1, 0x4F, 0xC2, 0xA0, 0xB0, 0];
    private static readonly byte[] ReadDeviceStatistics = [0, 1, 0x04, 0x01, 0, 0xA0, 0x2F, 0]; // READ LOG EXT, log 0x04 page 1

    private const uint IoctlAtaPassThrough = 0x0004D02C;
    private const int AtaHeaderSize = 48; // ATA_PASS_THROUGH_EX on x64
    private const ushort AtaFlagsDrdyRequired = 1, AtaFlagsDataIn = 2, AtaFlags48Bit = 8;

    /// <summary>One 512-byte PIO-in command via IOCTL_ATA_PASS_THROUGH. Null on failure (error appended).</summary>
    private static byte[]? AtaPassThrough(SafeFileHandle h, byte[] taskFile, List<string> errors)
    {
        var buf = new byte[AtaHeaderSize + 512];
        var s = buf.AsSpan();
        BinaryPrimitives.WriteUInt16LittleEndian(s[0..], AtaHeaderSize);                      // Length
        var flags = (ushort)(AtaFlagsDrdyRequired | AtaFlagsDataIn | (taskFile[6] == 0x2F ? AtaFlags48Bit : 0));
        BinaryPrimitives.WriteUInt16LittleEndian(s[2..], flags);                              // AtaFlags
        BinaryPrimitives.WriteUInt32LittleEndian(s[8..], 512);                                // DataTransferLength
        BinaryPrimitives.WriteUInt32LittleEndian(s[12..], 10);                                // TimeOutValue (s)
        BinaryPrimitives.WriteUInt64LittleEndian(s[24..], AtaHeaderSize);                     // DataBufferOffset
        taskFile.CopyTo(s[40..]);                                                             // CurrentTaskFile

        if (!DeviceIoControl(h, IoctlAtaPassThrough, buf, buf.Length, buf, buf.Length, out var returned, 0))
        {
            errors.Add($"pass-through error {Marshal.GetLastPInvokeError()}");
            return null;
        }
        if (returned < AtaHeaderSize || (buf[40 + 6] & 0x01) != 0) // ERR bit in status
        {
            errors.Add("drive rejected the command");
            return null;
        }
        return buf.AsSpan(AtaHeaderSize, 512).ToArray();
    }

    /// <summary>SMART READ ATTRIBUTES via SENDCMDINPARAMS (33 bytes, packed). Data at offset 16 of SENDCMDOUTPARAMS.</summary>
    private static byte[]? AtaSmart(SafeFileHandle h, int driveNumber, List<string> errors)
    {
        var input = new byte[33];
        BinaryPrimitives.WriteInt32LittleEndian(input, 512);   // cBufferSize
        input[4] = 0xD0;                                       // bFeaturesReg: READ ATTRIBUTES
        input[5] = 1;                                          // sector count
        input[6] = 1;                                          // sector number
        input[7] = 0x4F;                                       // cyl low
        input[8] = 0xC2;                                       // cyl high
        input[9] = 0xA0;                                       // drive/head (master; AHCI has one device per port)
        input[10] = 0xB0;                                      // SMART command
        input[12] = (byte)driveNumber;                         // bDriveNumber
        var output = new byte[16 + 512];
        if (!DeviceIoControl(h, SmartRcvDriveData, input, input.Length, output, output.Length, out _, 0))
        {
            errors.Add($"SMART error {Marshal.GetLastPInvokeError()}");
            return null;
        }
        return output.AsSpan(16, 512).ToArray();
    }

    private static string? CString(byte[] buf, int offset)
    {
        if (offset <= 0 || offset >= buf.Length) return null;
        int end = Array.IndexOf(buf, (byte)0, offset);
        var s = Encoding.ASCII.GetString(buf, offset, (end < 0 ? buf.Length : end) - offset).Trim();
        return s.Length == 0 ? null : s;
    }

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFileW(string name, uint access, uint share, nint security, uint creation, uint flags, nint template);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeviceIoControl(SafeFileHandle h, uint code, byte[] input, int inputSize, byte[] output, int outputSize, out int returned, nint overlapped);
}
