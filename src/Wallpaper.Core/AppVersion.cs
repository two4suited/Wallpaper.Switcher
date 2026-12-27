using System.Reflection;

namespace Wallpaper.Core;

public static class AppVersion
{
    /// <summary>The release date of this build, as in its tag, or "0.0.0" for a build from source.</summary>
    public static string Of(Assembly assembly) =>
        Display(assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);

    /// <summary>Drops the commit that the build appends after a plus sign.</summary>
    public static string Display(string? informationalVersion) =>
        informationalVersion?.Split('+')[0] is { Length: > 0 } version ? version : "0.0.0";
}
