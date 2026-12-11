using System.Globalization;
using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using OnRecord.Application.Chat;

namespace OnRecord.ChatApi;

/// <summary>
/// Where the visitor's address comes from behind a proxy (<c>Chat:Proxy</c>). Nothing is trusted by default, so a
/// visitor can't pick their own address by sending a header.
/// </summary>
public sealed class ProxySettings
{
    /// <summary>
    /// Addresses or CIDR ranges of the proxies in front of the API. Only a request whose connection (and each hop,
    /// up to <see cref="ForwardLimit"/>) comes from one of these is allowed to set the visitor's address. On a
    /// container platform whose ingress has no fixed address, and when the API can only be reached through it,
    /// <c>0.0.0.0/0</c> and <c>::/0</c> trust whatever the ingress says.
    /// </summary>
    public string[] TrustedProxies { get; set; } = [];

    /// <summary>
    /// The header that carries the visitor's address. <c>X-Forwarded-For</c> by default; some edge services send
    /// their own single-address header instead.
    /// </summary>
    public string ForwardedForHeader { get; set; } = ForwardedHeadersDefaults.XForwardedForHeaderName;

    /// <summary>How many proxies sit in front of the API, so how many entries to read from the right of the header.</summary>
    public int ForwardLimit { get; set; } = 1;
}

/// <summary>
/// Request rate limits on the chat endpoints (<c>Chat:RateLimits</c>), applied before a request reaches the usage
/// guard or the model. They stop bursts; the hourly question limit and the daily token budget still apply. 0 turns a
/// limit off.
/// </summary>
public sealed class RateLimitSettings
{
    /// <summary>Most requests one visitor may make per minute.</summary>
    public int PerClientPerMinute { get; set; } = 10;

    /// <summary>Most requests from all visitors together per minute.</summary>
    public int AllClientsPerMinute { get; set; } = 300;

    /// <summary>Most requests handled at the same time.</summary>
    public int MaxConcurrent { get; set; } = 32;

    public void Validate()
    {
        if (PerClientPerMinute < 0 || AllClientsPerMinute < 0 || MaxConcurrent < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(RateLimitSettings), "Chat:RateLimits values can't be negative (0 turns a limit off).");
        }
    }
}

/// <summary>Marks an endpoint for <see cref="RateLimitSettings"/>.</summary>
public sealed class ChatRateLimitedAttribute : Attribute;

public static class EdgeProtection
{
    /// <summary>The answer when a rate limit turns a request away.</summary>
    public const string TooManyRequestsAnswer = "Too many questions at once. Please wait a moment and try again.";

    /// <summary>Request headers a browser may send to the chat endpoints, besides Content-Type.</summary>
    public static readonly string[] AllowedRequestHeaders = ["Content-Type", ChatHeaders.SessionToken];

    /// <summary>Wires forwarded headers, rate limits and CORS from settings. Returns what <see cref="UseEdgeProtection"/> needs.</summary>
    public static EdgeOptions AddEdgeProtection(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var chat = builder.Configuration.GetSection("Chat");

        var proxy = chat.GetSection("Proxy").Get<ProxySettings>() ?? new ProxySettings();
        // Chat:TrustedProxies is the older name for Chat:Proxy:TrustedProxies.
        var trusted = proxy.TrustedProxies.Concat(chat.GetSection("TrustedProxies").Get<string[]>() ?? [])
            .Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()).Distinct(StringComparer.Ordinal).ToArray();
        if (proxy.ForwardLimit < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(ProxySettings.ForwardLimit), "Chat:Proxy:ForwardLimit must be at least 1.");
        }

        if (string.IsNullOrWhiteSpace(proxy.ForwardedForHeader))
        {
            throw new ArgumentException("Chat:Proxy:ForwardedForHeader can't be empty.", nameof(ProxySettings.ForwardedForHeader));
        }

        if (trusted.Length > 0)
        {
            var proxies = new List<IPAddress>();
            var networks = new List<System.Net.IPNetwork>();
            foreach (var entry in trusted)
            {
                if (entry.Contains('/'))
                {
                    networks.Add(System.Net.IPNetwork.Parse(entry));
                }
                else
                {
                    proxies.Add(IPAddress.Parse(entry));
                }
            }

            builder.Services.Configure<ForwardedHeadersOptions>(forwarded =>
            {
                forwarded.ForwardedHeaders = ForwardedHeaders.XForwardedFor;
                forwarded.ForwardedForHeaderName = proxy.ForwardedForHeader.Trim();
                forwarded.ForwardLimit = proxy.ForwardLimit;
                forwarded.KnownProxies.Clear();
                forwarded.KnownIPNetworks.Clear();
                proxies.ForEach(forwarded.KnownProxies.Add);
                networks.ForEach(forwarded.KnownIPNetworks.Add);
            });
        }

        var limits = chat.GetSection("RateLimits").Get<RateLimitSettings>() ?? new RateLimitSettings();
        limits.Validate();
        var rateLimited = limits.PerClientPerMinute > 0 || limits.AllClientsPerMinute > 0 || limits.MaxConcurrent > 0;
        if (rateLimited)
        {
            builder.Services.AddRateLimiter(options =>
            {
                options.GlobalLimiter = ChainedLimiter(limits);
                options.OnRejected = async (context, cancellationToken) =>
                {
                    var response = context.HttpContext.Response;
                    response.StatusCode = StatusCodes.Status429TooManyRequests;
                    // The minute windows know when they reopen. The concurrency limit doesn't, and a slot is usually
                    // free within a second, so that rejection says to wait a second.
                    var seconds = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter)
                        ? Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds))
                        : 1;
                    response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);

                    await response.WriteAsJsonAsync(
                        new ChatResponseBody(null, TooManyRequestsAnswer, [], ChatOutcome.LimitReached),
                        cancellationToken).ConfigureAwait(false);
                };
            });
        }

        var origins = chat.GetSection("AllowedOrigins").Get<string[]>() ?? [];
        if (origins.Length > 0)
        {
            builder.Services.AddCors(cors => cors.AddDefaultPolicy(policy => policy
                .WithOrigins(origins)
                .WithMethods("GET", "POST")
                .WithHeaders(AllowedRequestHeaders)
                .WithExposedHeaders("Retry-After")));
        }

        return new EdgeOptions(trusted.Length > 0, rateLimited, origins.Length > 0);
    }

    /// <summary>Adds the middleware in the order it must run: the visitor's address first, then CORS, then limits.</summary>
    public static void UseEdgeProtection(this WebApplication app, EdgeOptions edge)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(edge);
        if (edge.ForwardedHeaders)
        {
            app.UseForwardedHeaders();
        }

        if (edge.Cors)
        {
            app.UseCors();
        }

        if (edge.RateLimits)
        {
            app.UseRateLimiter();
        }
    }

    /// <summary>Applies <see cref="RateLimitSettings"/> to an endpoint.</summary>
    public static TBuilder RequireChatRateLimits<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder.WithMetadata(new ChatRateLimitedAttribute());

    private static PartitionedRateLimiter<HttpContext> ChainedLimiter(RateLimitSettings limits)
    {
        // A chain takes permits in order and, when a later limiter refuses, hands back the earlier leases. Only the
        // concurrency limiter gets its slot back, so it goes first: a busy server doesn't use up a visitor's
        // per-minute allowance. Per-client comes before all-clients, so a client over its own limit doesn't eat
        // into everyone else's.
        var chain = new List<PartitionedRateLimiter<HttpContext>>();
        if (limits.MaxConcurrent > 0)
        {
            chain.Add(PartitionedRateLimiter.Create<HttpContext, string>(http => Limited(http)
                ? RateLimitPartition.GetConcurrencyLimiter("all", _ => new ConcurrencyLimiterOptions { PermitLimit = limits.MaxConcurrent, QueueLimit = 0 })
                : RateLimitPartition.GetNoLimiter("")));
        }

        if (limits.PerClientPerMinute > 0)
        {
            chain.Add(PartitionedRateLimiter.Create<HttpContext, string>(http => Limited(http)
                ? RateLimitPartition.GetFixedWindowLimiter(
                    http.RequestServices.GetRequiredService<ClientKeys>().For(http),
                    _ => Window(limits.PerClientPerMinute))
                : RateLimitPartition.GetNoLimiter("")));
        }

        if (limits.AllClientsPerMinute > 0)
        {
            chain.Add(PartitionedRateLimiter.Create<HttpContext, string>(http => Limited(http)
                ? RateLimitPartition.GetFixedWindowLimiter("all", _ => Window(limits.AllClientsPerMinute))
                : RateLimitPartition.GetNoLimiter("")));
        }

        return PartitionedRateLimiter.CreateChained([.. chain]);
    }

    private static bool Limited(HttpContext http) => http.GetEndpoint()?.Metadata.GetMetadata<ChatRateLimitedAttribute>() is not null;

    private static FixedWindowRateLimiterOptions Window(int permits) => new()
    {
        PermitLimit = permits,
        Window = TimeSpan.FromMinutes(1),
        QueueLimit = 0,
        AutoReplenishment = true,
    };
}

public sealed record EdgeOptions(bool ForwardedHeaders, bool RateLimits, bool Cors);

/// <summary>Request headers the chat API reads.</summary>
public static class ChatHeaders
{
    /// <summary>The signed session token a visitor gets after the human check.</summary>
    public const string SessionToken = "X-OnRecord-Session";
}
