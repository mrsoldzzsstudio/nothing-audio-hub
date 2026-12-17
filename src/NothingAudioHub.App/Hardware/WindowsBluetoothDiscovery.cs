using System.Runtime.InteropServices;
using NothingAudioHub.Core.Models;
using NothingAudioHub.Core.Protocol;

namespace NothingAudioHub.App.Hardware;

/// <summary>
/// Discovers paired flagship Nothing Bluetooth audio devices via Win32 Bluetooth APIs
/// (bthprops.cpl) and detects USB-C audio-only mode via WinMM output device enumeration.
/// </summary>
public static class WindowsBluetoothDiscovery
{
    public static IReadOnlyList<DiscoveredNothingDevice> EnumerateSupportedDevices() =>
        EnumerateDevicesWithDiagnostics().SupportedDevices;

    /// <summary>
    /// Enumerates paired Bluetooth devices and USB-C audio endpoints, returning both
    /// the full list of detected Bluetooth device names (for MAC-free diagnostic logging)
    /// and the matched flagship Nothing models.
    /// </summary>
    public static BluetoothDiscoverySnapshot EnumerateDevicesWithDiagnostics()
    {
        var allBluetoothNames = new List<string>();
        var results = new List<DiscoveredNothingDevice>();
        var usbAudioModels = DetectUsbAudioModels();
        int? discoveryError = null;

        if (OperatingSystem.IsWindows())
        {
            discoveryError = TryEnumerateBluetoothDevices(allBluetoothNames, results, usbAudioModels);
        }

        // If a supported model is plugged in via USB-C audio without an active BT pairing entry, expose it too.
        foreach (var modelId in usbAudioModels)
        {
            if (results.All(d => d.ModelId != modelId))
            {
                string displayName = modelId switch
                {
                    DeviceModelId.Headphone1Pro => "Nothing Headphone (1) Pro",
                    DeviceModelId.Headphone1 => "Nothing Headphone (1)",
                    DeviceModelId.Ear3 => "Nothing Ear (3)",
                    _ => "Nothing Audio"
                };

                results.Add(new DiscoveredNothingDevice(
                    ModelId: modelId,
                    Name: displayName,
                    Address: "USB-C",
                    BluetoothAddressRaw: 0,
                    IsConnected: false,
                    IsBleCapable: modelId == DeviceModelId.Headphone1Pro,
                    IsUsbCAudioActive: true));
            }
        }

        return new BluetoothDiscoverySnapshot(allBluetoothNames, results, discoveryError);
    }

    private static int? TryEnumerateBluetoothDevices(
        List<string> allBluetoothNames,
        List<DiscoveredNothingDevice> results,
        HashSet<DeviceModelId> usbAudioModels)
    {
        try
        {
            var searchParams = new BLUETOOTH_DEVICE_SEARCH_PARAMS
            {
                dwSize = (uint)Marshal.SizeOf<BLUETOOTH_DEVICE_SEARCH_PARAMS>(),
                fReturnAuthenticated = true,
                fReturnRemembered = true,
                fReturnUnknown = false,
                fReturnConnected = true,
                fIssueInquiry = false,
                cTimeoutMultiplier = 0,
                hRadio = IntPtr.Zero
            };

            var deviceInfo = new BLUETOOTH_DEVICE_INFO
            {
                dwSize = (uint)Marshal.SizeOf<BLUETOOTH_DEVICE_INFO>()
            };

            IntPtr findHandle = BluetoothFindFirstDevice(ref searchParams, ref deviceInfo);
            if (findHandle == IntPtr.Zero)
            {
                return Marshal.GetLastWin32Error();
            }

            try
            {
                do
                {
                    string safeName = string.IsNullOrWhiteSpace(deviceInfo.szName)
                        ? "<unnamed>"
                        : deviceInfo.szName.Trim();
                    allBluetoothNames.Add(safeName);

                    var matchedModel = ConnectionGuard.MatchSupportedModel(safeName);
                    if (matchedModel.HasValue)
                    {
                        var modelId = matchedModel.Value;
                        results.Add(new DiscoveredNothingDevice(
                            ModelId: modelId,
                            Name: safeName,
                            Address: FormatBluetoothAddress(deviceInfo.Address),
                            BluetoothAddressRaw: deviceInfo.Address,
                            IsConnected: deviceInfo.fConnected,
                            IsBleCapable: modelId == DeviceModelId.Headphone1Pro,
                            IsUsbCAudioActive: usbAudioModels.Contains(modelId)));
                    }

                    deviceInfo = new BLUETOOTH_DEVICE_INFO
                    {
                        dwSize = (uint)Marshal.SizeOf<BLUETOOTH_DEVICE_INFO>()
                    };
                }
                while (BluetoothFindNextDevice(findHandle, ref deviceInfo));
            }
            finally
            {
                BluetoothFindDeviceClose(findHandle);
            }

            return null;
        }
        catch (Exception ex)
        {
            return ex.HResult;
        }
    }

    /// <summary>
    /// Inspects Windows audio output endpoints to detect Nothing Headphone (1) or Headphone (1) Pro
    /// operating in wired USB-C DAC/Audio mode.
    /// </summary>
    public static HashSet<DeviceModelId> DetectUsbAudioModels()
    {
        var found = new HashSet<DeviceModelId>();
        if (!OperatingSystem.IsWindows())
            return found;

        try
        {
            uint count = waveOutGetNumDevs();
            int cbCaps = Marshal.SizeOf<WAVEOUTCAPSW>();

            for (uint i = 0; i < count; i++)
            {
                if (waveOutGetDevCapsW(i, out var caps, (uint)cbCaps) != 0)
                    continue;

                string name = caps.szPname ?? string.Empty;
                var model = ConnectionGuard.MatchSupportedModel(name);
                if (!model.HasValue)
                    continue;

                // Bluetooth A2DP/HFP endpoints typically include "Stereo", "Hands-Free", or "BT".
                // Wired USB-C endpoints enumerate as "Headphones (Nothing Headphone (1))" or USB DAC names.
                bool looksBluetooth = name.Contains("Hands-Free", StringComparison.OrdinalIgnoreCase)
                    || name.Contains("Stereo", StringComparison.OrdinalIgnoreCase)
                    || name.Contains("A2DP", StringComparison.OrdinalIgnoreCase);

                bool looksUsb = name.Contains("USB", StringComparison.OrdinalIgnoreCase)
                    || (!looksBluetooth && (model == DeviceModelId.Headphone1 || model == DeviceModelId.Headphone1Pro));

                if (looksUsb)
                {
                    found.Add(model.Value);
                }
            }
        }
        catch
        {
            // Ignore WinMM enumeration issues on headless/no-audio systems.
        }

        return found;
    }

    public static string FormatBluetoothAddress(ulong address)
    {
        return string.Format(
            "{0:X2}:{1:X2}:{2:X2}:{3:X2}:{4:X2}:{5:X2}",
            (address >> 40) & 0xFF,
            (address >> 32) & 0xFF,
            (address >> 24) & 0xFF,
            (address >> 16) & 0xFF,
            (address >> 8) & 0xFF,
            address & 0xFF);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEMTIME
    {
        public ushort wYear, wMonth, wDayOfWeek, wDay, wHour, wMinute, wSecond, wMilliseconds;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct BLUETOOTH_DEVICE_INFO
    {
        public uint dwSize;
        public ulong Address;
        public uint ulClassofDevice;
        [MarshalAs(UnmanagedType.Bool)] public bool fConnected;
        [MarshalAs(UnmanagedType.Bool)] public bool fRemembered;
        [MarshalAs(UnmanagedType.Bool)] public bool fAuthenticated;
        public SYSTEMTIME stLastSeen;
        public SYSTEMTIME stLastUsed;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 248)]
        public string szName;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BLUETOOTH_DEVICE_SEARCH_PARAMS
    {
        public uint dwSize;
        [MarshalAs(UnmanagedType.Bool)] public bool fReturnAuthenticated;
        [MarshalAs(UnmanagedType.Bool)] public bool fReturnRemembered;
        [MarshalAs(UnmanagedType.Bool)] public bool fReturnUnknown;
        [MarshalAs(UnmanagedType.Bool)] public bool fReturnConnected;
        [MarshalAs(UnmanagedType.Bool)] public bool fIssueInquiry;
        public byte cTimeoutMultiplier;
        public IntPtr hRadio;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WAVEOUTCAPSW
    {
        public ushort wMid;
        public ushort wPid;
        public uint vDriverVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szPname;
        public uint dwFormats;
        public ushort wChannels;
        public ushort wReserved1;
        public uint dwSupport;
    }

    [DllImport("bthprops.cpl", SetLastError = true)]
    private static extern IntPtr BluetoothFindFirstDevice(
        ref BLUETOOTH_DEVICE_SEARCH_PARAMS pbtsp,
        ref BLUETOOTH_DEVICE_INFO pbtdi);

    [DllImport("bthprops.cpl", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BluetoothFindNextDevice(
        IntPtr hFind,
        ref BLUETOOTH_DEVICE_INFO pbtdi);

    [DllImport("bthprops.cpl", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BluetoothFindDeviceClose(IntPtr hFind);

    [DllImport("winmm.dll")]
    private static extern uint waveOutGetNumDevs();

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    private static extern uint waveOutGetDevCapsW(uint uDeviceID, out WAVEOUTCAPSW pwoc, uint cbwoc);
}
