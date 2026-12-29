// Standalone tests of road networks: the speed limits of tracks and the fastest way (engine), and the module that reads
// roads and places from map files (Assets/SimuLean.Gis).
// Run: dotnet run  (from StandaloneTests/gistests)
using System;

static partial class Program
{
    static int passed, failed;

    static void Check(bool cond, string what)
    {
        if (cond) passed++;
        else { failed++; Console.WriteLine("  FAIL: " + what); }
    }

    static void Near(double got, double want, string what, double tolerance = 1e-9)
        => Check(Math.Abs(got - want) <= tolerance, $"{what}: {got:R}, expected {want:R}");

    static void Throws<T>(Action act, string part, string what) where T : Exception
    {
        try { act(); Check(false, what + ": no error"); }
        catch (T e) { Check(e.Message.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0, $"{what}: {e.Message}"); }
    }

    static int Main()
    {
        SpeedTests();
        ImportTests();
        SurveyTests();
        Console.WriteLine($"\n{passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }

    static void Run(string name, Action test)
    {
        Console.WriteLine("- " + name);
        try { test(); }
        catch (Exception ex) { failed++; Console.WriteLine("  EXCEPTION: " + ex); }
    }
}
