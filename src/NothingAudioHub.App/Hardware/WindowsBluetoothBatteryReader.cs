using System.Runtime.InteropServices;
using NothingAudioHub.Core.Models;
using NothingAudioHub.Core.Protocol;

namespace NothingAudioHub.App.Hardware;

/// <summary>
/// Queries Windows Bluetooth Hands-Free / PnP device battery percentage via SetupAPI
/// DEVPKEY_Bluetooth_Battery ({104EA319-6EE2-4701-BD47-8DDBF425BBE5}, pid 2).
/// Provides a rock-solid live battery fallback for Nothing Headphone (1) and other models
/// when firmware RFCOMM 0x4007 battery frames are delayed or use model-specific extensions.
/// </summary>
public static class WindowsBluetoothBatteryReader
{
    private const uint DIGCF_PRESENT = 0x00000002;
    private const uint DIGCF_ALLCLASSES = 0x00000004;
    private const uint DEVPROP_TYPE_BYTE = 0x00000003;
    private const uint DEVPROP_TYPE_STRING = 0x00000012;
    private static readonly IntPtr INVALID_HANDLE_VALUE = new(-1);

    // DEVPKEY_Bluetooth_Battery: {104EA319-6EE2-4701-BD47-8DDBF425BBE5}, 2
    private static readonly DEVPROPKEY DevPkeyBluetoothBattery = new()
    {
        fmtid = new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5"),
        pid = 2
    };

    // DEVPKEY_Device_FriendlyName: {A45C254E-DF1C-4EFD-8020-67D146A850E0}, 14
    private static readonly DEVPROPKEY DevPkeyDeviceFriendlyName = new()
    {
        fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),
        pid = 14
    };

    // DEVPKEY_Device_DeviceDesc: {A45C254E-DF1C-4EFD-8020-67D146A850E0}, 2
    private static readonly DEVPROPKEY DevPkeyDeviceDesc = new()
    {
        fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),
        pid = 2
    };

    // DEVPKEY_Device_InstanceId: {78C34FC8-104A-4ACA-9EA4-524D52996E57}, 256
    private static readonly DEVPROPKEY DevPkeyDeviceInstanceId = new()
    {
        fmtid = new Guid("78C34FC8-104A-4ACA-9EA4-524D52996E57"),
        pid = 256
    };

    // DEVPKEY_Bluetooth_DeviceAddress: {2BD67D8B-8BEB-48D5-87E0-6CDA3428040A}, 1
    private static readonly DEVPROPKEY DevPkeyBluetoothDeviceAddress = new()
    {
        fmtid = new Guid("2BD67D8B-8BEB-48D5-87E0-6CDA3428040A"),
        pid = 1
    };

    /// <summary>
    /// Attempts to read the live battery percentage (0-100) reported by Windows Bluetooth PnP
    /// for a specific Nothing audio model and/or MAC address.
    /// </summary>
    public static int? TryReadBatteryPercent(DeviceModelId modelId, string? formattedMacAddress = null)
    {
        if (!OperatingSystem.IsWindows())
            return null;

        string compactMac = string.IsNullOrWhiteSpace(formattedMacAddress)
            ? string.Empty
            : formattedMacAddress.Replace(":", "", StringComparison.Ordinal).Replace("-", "", StringComparison.Ordinal).ToUpperInvariant();

        IntPtr devInfoSet = SetupDiGetClassDevsW(IntPtr.Zero, "BTHENUM", IntPtr.Zero, DIGCF_PRESENT | DIGCF_ALLCLASSES);
        if (devInfoSet == INVALID_HANDLE_VALUE || devInfoSet == IntPtr.Zero)
            return null;

        try
        {
            var devInfoData = new SP_DEVINFO_DATA { cbSize = (uint)Marshal.SizeOf<SP_DEVINFO_DATA>() };
            for (uint index = 0; SetupDiEnumDeviceInfo(devInfoSet, index, ref devInfoData); index++)
            {
                if (!TryReadByteProperty(devInfoSet, ref devInfoData, DevPkeyBluetoothBattery, out byte rawLevel))
                    continue;

                if (rawLevel > 100)
                    continue;

                string? btAddr = TryReadStringProperty(devInfoSet, ref devInfoData, DevPkeyBluetoothDeviceAddress);
                string? instanceId = TryReadStringProperty(devInfoSet, ref devInfoData, DevPkeyDeviceInstanceId);
                string? friendlyName = TryReadStringProperty(devInfoSet, ref devInfoData, DevPkeyDeviceFriendlyName)
                    ?? TryReadStringProperty(devInfoSet, ref devInfoData, DevPkeyDeviceDesc);

                bool macMatches = !string.IsNullOrEmpty(compactMac)
                    && ((btAddr is not null && btAddr.Replace(":", "").Equals(compactMac, StringComparison.OrdinalIgnoreCase))
                        || (instanceId is not null && instanceId.Contains(compactMac, StringComparison.OrdinalIgnoreCase)));

                bool nameMatches = ConnectionGuard.MatchSupportedModel(friendlyName) == modelId;

                if (macMatches || nameMatches)
                {
                    return rawLevel;
                }
            }
        }
        catch
        {
            // Ignore PnP enumeration errors on systems without Bluetooth HFP nodes
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(devInfoSet);
        }

        return null;
    }

    private static bool TryReadByteProperty(IntPtr devInfoSet, ref SP_DEVINFO_DATA devInfoData, DEVPROPKEY key, out byte value)
    {
        value = 0;
        var buf = new byte[4];
        bool ok = SetupDiGetDevicePropertyW(devInfoSet, ref devInfoData, ref key, out uint propType, buf, (uint)buf.Length, out uint requiredSize, 0);
        if (!ok || propType != DEVPROP_TYPE_BYTE || requiredSize < 1)
            return false;

        value = buf[0];
        return true;
    }

    private static string? TryReadStringProperty(IntPtr devInfoSet, ref SP_DEVINFO_DATA devInfoData, DEVPROPKEY key)
    {
        SetupDiGetDevicePropertyW(devInfoSet, ref devInfoData, ref key, out uint propType, null, 0, out uint requiredSize, 0);
        if (requiredSize == 0 || propType != DEVPROP_TYPE_STRING)
            return null;

        var buf = new byte[requiredSize];
        if (!SetupDiGetDevicePropertyW(devInfoSet, ref devInfoData, ref key, out propType, buf, requiredSize, out _, 0))
            return null;

        return System.Text.Encoding.Unicode.GetString(buf).TrimEnd('\0');
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DEVPROPKEY
    {
        public Guid fmtid;
        public uint pid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVINFO_DATA
    {
        public uint cbSize;
        public Guid ClassGuid;
        public uint DevInst;
        public IntPtr Reserved;
    }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevsW(IntPtr classGuid, string? enumerator, IntPtr hwndParent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiEnumDeviceInfo(IntPtr deviceInfoSet, uint memberIndex, ref SP_DEVINFO_DATA deviceInfoData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDevicePropertyW(
        IntPtr deviceInfoSet,
        ref SP_DEVINFO_DATA deviceInfoData,
        ref DEVPROPKEY propertyKey,
        out uint propertyType,
        [Out] byte[]? propertyBuffer,
        uint propertyBufferSize,
        out uint requiredSize,
        uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);
}
