using OnRecord.Infrastructure.Site;

namespace OnRecord.ChatLog;

/// <summary>The page's own files. Each is an endpoint, so each needs the sign-in like every other address.</summary>
public static class PageFiles
{
    public static async Task MapPageAsync(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        Map(app, "/", await ReadAsync("index.html"), "text/html");
        Map(app, "/chat-log.css", await ReadAsync("chat-log.css"), "text/css");
        Map(app, "/chat-log.js", await ReadAsync("chat-log.js"), "text/javascript");

        // The same stylesheet as the site, so the page looks like it belongs.
        Map(app, "/onrecord.css", await StaticSiteBuilder.ReadDefaultTemplateAsync("onrecord.css"), "text/css");
    }

    private static void Map(WebApplication app, string address, string text, string contentType) =>
        app.MapGet(address, () => Results.Text(text, contentType + "; charset=utf-8"));

    private static async Task<string> ReadAsync(string file)
    {
        await using var stream = typeof(PageFiles).Assembly.GetManifestResourceStream($"OnRecord.ChatLog.Page.{file}")
            ?? throw new InvalidOperationException($"The page's file {file} is missing from the build.");
        using var reader = new StreamReader(stream);
        return await reader.ReadToEndAsync();
    }
}
