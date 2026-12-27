using Wallpaper.Core.Sources;

namespace Wallpaper.Core;

public static class PhotoSources
{
    /// <summary>A client that identifies the app, as Wikimedia requires.</summary>
    public static HttpClient CreateHttpClient(bool followRedirects = true)
    {
        var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = followRedirects }) { Timeout = TimeSpan.FromSeconds(90), MaxResponseContentBufferSize = 100 * 1024 * 1024 };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Wallpaper.Switcher/1.0 (https://github.com/two4suited/Wallpaper.Switcher)");
        return http;
    }

    /// <summary>Every source; the first is the default.</summary>
    public static IReadOnlyList<IPhotoSource> All(HttpClient http, string defaultFolder) =>
        [new BingSource(http), new CommonsSource(http), new CommonsDailySource(http), new NpsSource(CreateHttpClient(followRedirects: false)), new NasaSource(http), new NasaStationSource(http), new EsoSource(http), new FolderSource(defaultFolder)];
}
