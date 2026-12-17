using System.Diagnostics;
using System.Runtime;
using System.Runtime.InteropServices;

namespace NothingAudioHub.Core.Diagnostics;

public sealed record MemoryTrimReport(
    long WorkingSetBeforeBytes,
    long WorkingSetAfterBytes,
    long ManagedBeforeBytes,
    long ManagedAfterBytes,
    bool OsTrimSucceeded);

/// <summary>
/// Compacts the managed heap and trims the Windows process working set via
/// SetProcessWorkingSetSizeEx when NOTHING AUDIO HUB is minimized to the system tray.
/// </summary>
public static class WorkingSetTrimmer
{
    public static MemoryTrimReport TrimWorkingSet(DiagnosticLogger? logger = null, string reason = "minimized to tray")
    {
        using var proc = Process.GetCurrentProcess();
        proc.Refresh();
        long wsBefore = proc.WorkingSet64;
        long managedBefore = GC.GetTotalMemory(forceFullCollection: false);

        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);

        bool osTrimOk = false;
        if (OperatingSystem.IsWindows())
        {
            try
            {
                IntPtr currentProcess = GetCurrentProcess();
                osTrimOk = SetProcessWorkingSetSizeEx(currentProcess, new IntPtr(-1), new IntPtr(-1), 0);
                if (!osTrimOk)
                {
                    osTrimOk = SetProcessWorkingSetSize(currentProcess, new IntPtr(-1), new IntPtr(-1));
                }
            }
            catch
            {
                osTrimOk = false;
            }
        }

        proc.Refresh();
        long wsAfter = proc.WorkingSet64;
        long managedAfter = GC.GetTotalMemory(forceFullCollection: false);

        logger?.LogMemoryTrim(reason, wsBefore, wsAfter, managedBefore, managedAfter, osTrimOk);

        return new MemoryTrimReport(
            WorkingSetBeforeBytes: wsBefore,
            WorkingSetAfterBytes: wsAfter,
            ManagedBeforeBytes: managedBefore,
            ManagedAfterBytes: managedAfter,
            OsTrimSucceeded: osTrimOk);
    }

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessWorkingSetSizeEx(
        IntPtr hProcess,
        IntPtr dwMinimumWorkingSetSize,
        IntPtr dwMaximumWorkingSetSize,
        uint flags);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessWorkingSetSize(
        IntPtr hProcess,
        IntPtr dwMinimumWorkingSetSize,
        IntPtr dwMaximumWorkingSetSize);
}
