using System;
using NUnit.Framework;
using UnityEngine.Profiling;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The "a frame allocates nothing" check of the views: Unity's allocation recorder on this thread (what
    /// <c>Is.Not.AllocatingGCMemory()</c> reads; the editor's Mono counts no allocations per thread), made independent of
    /// when the garbage collector runs. A collection between the warm-up and the measured frames (in a full run, any time)
    /// frees the managed wrappers Unity makes on demand for its own objects (a <c>Transform</c> nobody holds), and the next
    /// frame makes them again: allocations of the collector's timing, not of the frame. So the warm-up runs right before
    /// each measurement, and a measurement during which a collection ran is taken again. The check passes only on a
    /// measurement without a single allocation; frames that allocate fail every time.
    /// </summary>
    internal static class FrameAllocation
    {
        private const int Attempts = 5;

        /// <summary>Fails unless <paramref name="frames"/>, run right after <paramref name="warmUp"/>, allocates nothing.</summary>
        public static void AssertNone(Action warmUp, Action frames, string what)
        {
            var recorder = Recorder.Get("GC.Alloc");
            int allocations = 0, attempt = 0;
            bool collected = true;
            for (; attempt < Attempts && collected; attempt++)
            {
                int before = GC.CollectionCount(0);
                warmUp();
                recorder.enabled = false;   // flushes what it recorded so far
                recorder.FilterToCurrentThread();
                recorder.enabled = true;
                try { frames(); }
                finally
                {
                    recorder.enabled = false;
                    recorder.CollectFromAllThreads();
                }
                allocations = recorder.sampleBlockCount;
                if (allocations == 0) return;
                collected = GC.CollectionCount(0) != before;
            }
            Assert.Fail($"{what}: {allocations} allocation(s) in the measured frames" +
                        (collected ? $", in each of {attempt} measurements (a garbage collection ran during every one)" : ", with no garbage collection during them"));
        }
    }
}
