using System.Xml.Linq;
using Wallpaper.Core.Startup;

namespace Wallpaper.Core.Tests;

public sealed class StartupTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory().FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData("/apps/Wallpaper.App")]
    [InlineData("/apps/Wallpaper.App.exe")]
    public void An_app_executable_is_launched_directly(string processPath)
    {
        var command = LaunchCommand.For(processPath, "/apps", "Wallpaper.App");

        Assert.Equal(processPath, command.Executable);
        Assert.Empty(command.Arguments);
    }

    [Theory]
    [InlineData("/sdk/dotnet")]
    [InlineData("/sdk/dotnet.exe")]
    public void The_dotnet_host_is_given_the_app_dll(string processPath)
    {
        var command = LaunchCommand.For(processPath, "/apps", "Wallpaper.App");

        Assert.Equal(processPath, command.Executable);
        Assert.Equal(new[] { Path.Combine("/apps", "Wallpaper.App.dll") }, command.Arguments);
    }

    [Fact]
    public void The_Windows_command_line_quotes_every_part()
    {
        var command = new LaunchCommand(@"C:\Program Files\dotnet\dotnet.exe", [@"C:\My Apps & Co\Wallpaper.App.dll"]);

        Assert.Equal("\"C:\\Program Files\\dotnet\\dotnet.exe\" \"C:\\My Apps & Co\\Wallpaper.App.dll\"", command.ToWindowsCommandLine());
    }

    [Theory]
    [InlineData("a\"b")]
    [InlineData("C:\\apps\\")]
    public void The_Windows_command_line_rejects_what_it_cannot_quote(string path) =>
        Assert.Throws<ArgumentException>(() => new LaunchCommand(path, []).ToWindowsCommandLine());

    [Fact]
    public void The_plist_escapes_paths_and_keeps_them_separate()
    {
        const string executable = "/Users/a b/<R&D>/\"q\"/dotnet";
        const string argument = "/Users/a b/</string>/Wallpaper.App.dll";

        var plist = LaunchAgentStartup.Plist(new LaunchCommand(executable, [argument]));

        var document = XDocument.Parse(plist);
        Assert.Equal(new[] { executable, argument }, document.Descendants("array").Single().Elements("string").Select(e => e.Value));
        Assert.Contains("&lt;R&amp;D&gt;", plist);
        Assert.StartsWith("<?xml version=\"1.0\" encoding=\"UTF-8\"?>", plist);
        Assert.Contains("<!DOCTYPE plist PUBLIC", plist);
    }

    [Fact]
    public void The_launch_agent_is_off_until_enabled_and_can_be_removed()
    {
        var startup = new LaunchAgentStartup(Path.Combine(_folder, "LaunchAgents"));
        Assert.False(startup.IsEnabled);
        startup.Disable();

        startup.Enable(new LaunchCommand("/apps/Wallpaper.App", []));
        Assert.True(startup.IsEnabled);
        Assert.Contains("<string>/apps/Wallpaper.App</string>", File.ReadAllText(startup.PlistPath));

        startup.Disable();
        Assert.False(startup.IsEnabled);
    }

    [Fact]
    public void Only_one_instance_holds_the_lock()
    {
        using (var first = SingleInstance.TryAcquire(_folder))
        {
            Assert.NotNull(first);
            Assert.Null(SingleInstance.TryAcquire(_folder));
        }

        using var next = SingleInstance.TryAcquire(_folder);
        Assert.NotNull(next);
    }
}
