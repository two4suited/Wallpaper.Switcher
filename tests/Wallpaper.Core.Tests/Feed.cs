namespace Wallpaper.Core.Tests;

internal static class Feed
{
    public static string Entry(string date) => $$"""
        {"startdate":"{{date}}","title":"Title {{date}}","copyright":"Someone",
         "urlbase":"/th?id=OHR.{{date}}","url":"/th?id=OHR.{{date}}_1920x1080.jpg",
         "copyrightlink":"https://example.com/info"}
        """;

    public static string Json(params string[] entries) => $$"""{"images":[{{string.Join(",", entries)}}]}""";
}
