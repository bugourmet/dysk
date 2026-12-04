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
                    using var rw = Open(path, GenericRead | GenericWrite);
                    var smart = rw.IsInvalid ? null : AtaSmart(rw, n);
                    var tb = smart is null ? null : AtaSmartParser.TotalLbasWrittenToTB(smart);
                    list.Add(new DriveWear(id, model, false, tb,
                        smart is null ? "SMART data not available (needs administrator, or USB/RAID controller hides it)."
                        : tb is null ? "This drive does not report total bytes written." : null));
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

    /// <summary>SMART READ ATTRIBUTES via SENDCMDINPARAMS (33 bytes, packed). Data at offset 16 of SENDCMDOUTPARAMS.</summary>
    private static byte[]? AtaSmart(SafeFileHandle h, int driveNumber)
    {
        var input = new byte[33];
        BinaryPrimitives.WriteInt32LittleEndian(input, 512);   // cBufferSize
        input[4] = 0xD0;                                       // bFeaturesReg: READ ATTRIBUTES
        input[5] = 1;                                          // sector count
        input[6] = 1;                                          // sector number
        input[7] = 0x4F;                                       // cyl low
        input[8] = 0xC2;                                       // cyl high
        input[9] = (byte)(0xA0 | ((driveNumber & 1) << 4));    // drive/head
        input[10] = 0xB0;                                      // SMART command
        input[12] = (byte)driveNumber;                         // bDriveNumber
        var output = new byte[16 + 512];
        if (!DeviceIoControl(h, SmartRcvDriveData, input, input.Length, output, output.Length, out _, 0)) return null;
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
