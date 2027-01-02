using Microsoft.AspNetCore.HttpOverrides;
using OnRecord.ChatLog;
using OnRecord.ServiceDefaults;

// A thin host: one private page where the owner of a site reads what visitors asked (docs/chat-log-page.md). It reads the
// log that the chat API keeps, never writes to it, and answers only the accounts in ChatLog:SignIn:AllowedUsers.
var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.WebHost.ConfigureKestrel(kestrel =>
{
    kestrel.AddServerHeader = false;
    kestrel.Limits.MaxRequestBodySize = 64 * 1024; // The provider posts one small form when a sign-in is done.
});

var log = builder.AddLogReader();
builder.AddSignIn(log);

// Behind a proxy that ends HTTPS, the redirect back from the provider has to start with https. Only the scheme is read
// from the proxy, and from any address: a visitor who sends the header only breaks their own sign-in.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

var app = builder.Build();
app.UseForwardedHeaders();
app.UseSecurityHeaders();
app.UseExceptionHandler(new ExceptionHandlerOptions { ExceptionHandler = SmallPages.ErrorAsync });
app.UseAuthentication();
app.UseAuthorization();

// Every address needs a listed account (SignIn.cs), also one added here later. Only the two health checks don't.
app.MapDefaultEndpoints();
await app.MapPageAsync();
app.MapChats(log);
app.MapSignOut();

app.Run();

/// <summary>Visible to the tests' WebApplicationFactory.</summary>
public partial class Program;
