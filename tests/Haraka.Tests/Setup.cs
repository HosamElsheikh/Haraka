using System.Runtime.CompilerServices;

// Some tests drive the app's shared clock (Ladders.Clock) and in-memory history: run them one at a time.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Haraka.Tests;

internal static class Setup
{
    /// <summary>Tests never write your real settings or history.</summary>
    [ModuleInitializer]
    internal static void NeverSave() => Settings.DisableSaving = true;
}
