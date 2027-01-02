namespace OnRecord.ChatLog;

/// <summary>The page's own files. Each is an endpoint, so each needs the sign-in like every other address.</summary>
public static class PageFiles
{
    public static void MapPage(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        Map(app, "/", "index.html", "text/html; charset=utf-8");
    }

    private static void Map(WebApplication app, string address, string file, string contentType)
    {
        using var stream = typeof(PageFiles).Assembly.GetManifestResourceStream($"OnRecord.ChatLog.Page.{file}")
            ?? throw new InvalidOperationException($"The page's file {file} is missing from the build.");
        using var reader = new StreamReader(stream);
        var text = reader.ReadToEnd();
        app.MapGet(address, () => Results.Text(text, contentType));
    }
}
