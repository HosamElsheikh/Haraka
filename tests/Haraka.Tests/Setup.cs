using System.Runtime.CompilerServices;

// Some tests drive the app's shared clock (Clock.Use) and in-memory history: run them one at a time.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Haraka.Tests;

internal static class Setup
{
    /// <summary>Tests never write your real settings or history, and stay quiet.</summary>
    [ModuleInitializer]
    internal static void NeverSave()
    {
        Settings.DisableSaving = true;
        Sounds.Silent = true;   // and never play a sound (the athan included)
    }
}
