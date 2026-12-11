using Microsoft.Extensions.FileProviders;
using OnRecord.Infrastructure.Site;
using OnRecord.ServiceDefaults;

// A dev-only preview of the static site. At startup it builds the site from a knowledge folder into a temporary
// folder, with the chat pointed at Site:ApiBase, then serves it. Restart it to pick up edits to the knowledge folder.
// Real sites don't run this: they publish OnRecord.SiteBuilder's output folder to any static host.
var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();

var configured = builder.Configuration["Knowledge:Path"];
if (string.IsNullOrWhiteSpace(configured))
{
    throw new InvalidOperationException("Set Knowledge:Path (or the Knowledge__Path environment variable) to a knowledge folder.");
}

// Relative paths resolve from the project folder, the same way the chat API and MCP server resolve them.
var root = builder.Environment.ContentRootPath;
var knowledge = Path.GetFullPath(configured, root);
var templatesSetting = builder.Configuration["Site:Templates"];
var templates = string.IsNullOrWhiteSpace(templatesSetting) ? null : Path.GetFullPath(templatesSetting, root);
var settings = builder.Configuration.GetSection("Site").Get<SiteSettings>() ?? new SiteSettings();

var output = Path.Combine(Path.GetTempPath(), "onrecord-site-preview-" + Guid.NewGuid().ToString("N"));
try
{
    await new StaticSiteBuilder(knowledge, output, templates, settings).BuildAsync();
}
catch
{
    if (Directory.Exists(output))
    {
        Directory.Delete(output, recursive: true);
    }

    throw;
}

var app = builder.Build();
app.Logger.LogInformation(
    "Built the site from {Knowledge} with {Templates} and the chat API at {ApiBase}.",
    knowledge,
    templates is null ? "the default templates" : "the templates in " + templates,
    settings.ApiBase.Length > 0 ? settings.ApiBase : "the same site");
var files = new PhysicalFileProvider(output);
app.Lifetime.ApplicationStopped.Register(() =>
{
    // Release the folder before deleting it.
    files.Dispose();
    try
    {
        Directory.Delete(output, recursive: true);
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
    {
        // A temp folder left behind (for example, locked on Windows) is harmless.
    }
});

app.MapDefaultEndpoints();
app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = files });
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = files,
    // Always fresh after a restart.
    OnPrepareResponse = context => context.Context.Response.Headers.CacheControl = "no-store",
});

app.Run();

/// <summary>Visible to the tests' WebApplicationFactory.</summary>
public partial class Program;
