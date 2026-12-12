using System.Diagnostics;
using static VailITTopUsage.Native.NativeMethods;

namespace VailITTopUsage.Platform;

/// <summary>Things that keep VailITTopUsage itself light.</summary>
internal static unsafe class Footprint
{
    /// <summary>
    /// Efficiency mode: below-normal priority plus Windows' power throttling (EcoQoS), so the app never
    /// competes with your real work and runs on efficient cores where the CPU has them.
    /// (Not "Idle" priority: then a PC at 100 % CPU could stop the app showing you WHAT is at 100 %.)
    /// </summary>
    public static void SetEfficiencyMode(bool on)
    {
        try
        {
            using var self = Process.GetCurrentProcess();
            self.PriorityClass = on ? ProcessPriorityClass.BelowNormal : ProcessPriorityClass.Normal;

            var state = new ProcessPowerThrottlingState
            {
                Version = 1,
                ControlMask = ProcessPowerThrottlingExecutionSpeed,
                StateMask = on ? ProcessPowerThrottlingExecutionSpeed : 0,
            };
            SetProcessInformation(GetCurrentProcess(), ProcessPowerThrottling, &state, sizeof(ProcessPowerThrottlingState));
        }
        catch (Exception ex)
        {
            Log.Warn($"Could not set efficiency mode: {ex.Message}");
        }
    }

    /// <summary>Compacts the managed heap and gives unused pages back to Windows (after the window closes).</summary>
    public static void Trim()
    {
        GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        SetProcessWorkingSetSize(GetCurrentProcess(), -1, -1);
    }
}
