using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace SimuLean.Planning
{
    /// <summary>
    /// A process with everything it starts (a planner starts its solver): ended together, also when the process itself is
    /// already gone, and by Windows when this program ends in any way. Elsewhere, what the runtime can do: the process, and
    /// its children where it knows how.
    /// </summary>
    internal sealed class ProcessTree
    {
        private static readonly System.Reflection.MethodInfo KillTree = typeof(Process).GetMethod("Kill", new[] { typeof(bool) });

        private readonly Process process;
        private readonly object gate = new object();
        private IntPtr job;   // closed by its last handle, this one: Windows then ends what is in it

        public ProcessTree(Process process)
        {
            this.process = process;
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return;
            try
            {
                job = CreateJobObjectW(IntPtr.Zero, null);
                if (job == IntPtr.Zero) return;
                var limits = new ExtendedLimits { Basic = { LimitFlags = KillOnJobClose } };
                if (!SetInformationJobObject(job, ExtendedLimitInformation, ref limits, (uint)Marshal.SizeOf(typeof(ExtendedLimits)))
                    || !AssignProcessToJobObject(job, process.Handle)) Close();
            }
            catch (Exception e) when (e is DllNotFoundException || e is EntryPointNotFoundException || e is InvalidOperationException) { Close(); }
        }

        ~ProcessTree() { Close(); }

        /// <summary>Ends them all at once.</summary>
        public void End()
        {
            try
            {
                if (!process.HasExited)
                {
                    if (KillTree != null) KillTree.Invoke(process, new object[] { true });
                    else process.Kill();
                }
            }
            catch (Exception) { /* ended meanwhile */ }
            Close();
        }

        // ends what is left in the job
        private void Close()
        {
            lock (gate)
            {
                if (job == IntPtr.Zero) return;
                CloseHandle(job);
                job = IntPtr.Zero;
            }
        }

        // ── Windows ──────────────────────────────────────────────────────────

        private const uint KillOnJobClose = 0x2000;
        private const int ExtendedLimitInformation = 9;

        [StructLayout(LayoutKind.Sequential)]
        private struct BasicLimits
        {
            public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass, SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ExtendedLimits
        {
            public BasicLimits Basic;
            public ulong ReadOperations, WriteOperations, OtherOperations, ReadBytes, WriteBytes, OtherBytes;
            public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateJobObjectW(IntPtr attributes, string name);
        [DllImport("kernel32.dll")] private static extern bool SetInformationJobObject(IntPtr job, int kind, ref ExtendedLimits limits, uint length);
        [DllImport("kernel32.dll")] private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    }
}
