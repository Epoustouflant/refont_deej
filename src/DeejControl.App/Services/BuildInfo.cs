using System.Reflection;

namespace DeejControl.Services;

internal static class BuildInfo
{
    /// <summary>True for builds published with <c>-p:DeejAutoUpdate=true</c> (CI releases, install
    /// scripts), i.e. an installed app — false for <c>dotnet run</c> / plain builds from a checkout,
    /// which must neither update themselves nor register themselves to start at login.</summary>
    public static bool IsInstalledBuild =>
        Assembly.GetEntryAssembly()?.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Any(a => a.Key == "DeejAutoUpdate" && a.Value == "true") == true;
}
