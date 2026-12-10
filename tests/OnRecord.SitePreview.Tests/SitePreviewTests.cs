using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using OnRecord.Infrastructure.Knowledge;

namespace OnRecord.SitePreview.Tests;

public sealed class SitePreviewTests
{
    private static readonly string Example = Path.Combine(AppContext.BaseDirectory, "examples", "jordan-sample");

    private static WebApplicationFactory<Program> Preview(string knowledge, string apiBase = "http://localhost:5081") =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(host => host
            .UseEnvironment("Production")
            .UseSetting("Knowledge:Path", knowledge)
            .UseSetting("Site:ApiBase", apiBase));

    [Fact]
    public async Task Serves_the_built_site_with_the_chat_pointed_at_the_api()
    {
        await using var preview = Preview(Example, "http://localhost:7001");
        using var client = preview.CreateClient();

        var landing = await client.GetStringAsync("/");
        Assert.Contains("data-api-base=\"http://localhost:7001\"", landing);
        Assert.Contains("<h1>Jordan Sample</h1>", landing);

        Assert.Contains("id=\"project-order-platform-migration\"", await client.GetStringAsync("/resume/"));
        Assert.Contains("OnRecordChat", await client.GetStringAsync("/assets/chat.js"));

        var photo = await client.GetAsync("/images/jordan-placeholder.png");
        Assert.Equal(HttpStatusCode.OK, photo.StatusCode);
        Assert.Equal("no-store", photo.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task Serves_nothing_from_the_knowledge_folder_but_the_photo()
    {
        await using var preview = Preview(Example);
        using var client = preview.CreateClient();

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/profile.yaml")).StatusCode);
    }

    [Fact]
    public async Task Reports_health()
    {
        await using var preview = Preview(Example);
        using var client = preview.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode);
    }

    [Fact]
    public void A_knowledge_folder_that_does_not_load_stops_startup()
    {
        using var preview = Preview(Path.Combine(Path.GetTempPath(), "onrecord-missing-" + Guid.NewGuid().ToString("N")));

        var error = Assert.ThrowsAny<Exception>(() => preview.CreateClient());
        Assert.IsType<KnowledgeLoadException>(error is AggregateException a ? a.InnerException : error);
    }
}
