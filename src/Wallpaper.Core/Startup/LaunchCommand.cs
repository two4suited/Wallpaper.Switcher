namespace Wallpaper.Core.Startup;

/// <summary>The program and arguments that start this app again.</summary>
public sealed record LaunchCommand(string Executable, IReadOnlyList<string> Arguments)
{
    /// <summary>
    /// The running executable, which is the app itself when published or started with <c>dotnet run</c>.
    /// When the app was started as <c>dotnet App.dll</c>, the host needs the DLL to find it again.
    /// </summary>
    public static LaunchCommand For(string processPath, string baseDirectory, string assemblyName) =>
        Path.GetFileNameWithoutExtension(processPath).Equals("dotnet", StringComparison.OrdinalIgnoreCase)
            ? new(processPath, [Path.Combine(baseDirectory, assemblyName + ".dll")])
            : new(processPath, []);

    /// <summary>
    /// A Windows command line with every part quoted. It is only for file paths, which cannot
    /// contain a quote on Windows and, here, never end in a backslash.
    /// </summary>
    public string ToWindowsCommandLine()
    {
        string[] parts = [Executable, .. Arguments];
        if (parts.Any(p => p.Contains('"') || p.EndsWith('\\')))
        {
            throw new ArgumentException("A path cannot contain a quote or end in a backslash.");
        }

        return string.Join(' ', parts.Select(p => $"\"{p}\""));
    }
}
