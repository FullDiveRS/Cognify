// Round 32: serial test runs + guaranteed addon registration.
// The addon registry is process-global, so (a) the round-32
// core-standalone tests (which reset it) must not race the tests that
// build minds expecting the addons registered, and (b) the addons
// assembly must be loaded BEFORE any test builds a mind — the module
// initializer below forces that deterministically.
using System.Runtime.CompilerServices;
using Cognify.Extension.Addons;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

internal static class TestAddonRegistration
{
    [ModuleInitializer]
    internal static void RegisterAddons() => AddonCatalog.RegisterAll();
}
