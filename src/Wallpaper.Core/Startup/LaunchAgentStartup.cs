using System.Xml.Linq;

namespace Wallpaper.Core.Startup;

/// <summary>A macOS per-user LaunchAgent, which launchd reads at the next login.</summary>
public sealed class LaunchAgentStartup(string agentsFolder) : IStartupRegistration
{
    public const string Label = "com.github.two4suited.wallpaper-switcher";

    public string PlistPath { get; } = Path.Combine(agentsFolder, Label + ".plist");

    public bool IsEnabled => File.Exists(PlistPath);

    public void Enable(LaunchCommand command)
    {
        var plist = Plist(command);
        Directory.CreateDirectory(agentsFolder);
        File.WriteAllText(PlistPath, plist);
    }

    public void Disable()
    {
        if (IsEnabled)
        {
            File.Delete(PlistPath);
        }
    }

    /// <summary>The plist text. LINQ to XML escapes the paths.</summary>
    public static string Plist(LaunchCommand command)
    {
        var dictionary = new XElement("dict",
            new XElement("key", "Label"), new XElement("string", Label),
            new XElement("key", "ProgramArguments"), new XElement("array",
                new[] { command.Executable }.Concat(command.Arguments).Select(a => new XElement("string", a))),
            new XElement("key", "RunAtLoad"), new XElement("true"),
            // Lets an updated copy started by this one outlive it.
            new XElement("key", "AbandonProcessGroup"), new XElement("true"),
            new XElement("key", "LimitLoadToSessionType"), new XElement("string", "Aqua"));

        var document = new XDocument(
            new XDocumentType("plist", "-//Apple//DTD PLIST 1.0//EN", "http://www.apple.com/DTDs/PropertyList-1.0.dtd", null),
            new XElement("plist", new XAttribute("version", "1.0"), dictionary));

        return $"<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n{document}\n";
    }
}
