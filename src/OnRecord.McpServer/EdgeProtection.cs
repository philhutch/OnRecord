using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Primitives;
using OnRecord.Application.Tools;

namespace OnRecord.McpServer;

/// <summary>Host settings for the MCP server (<c>Mcp</c>).</summary>
public sealed class McpOptions
{
    /// <summary>The most requirements a single <c>match_requirements</c> call may take.</summary>
    public int MaxRequirements { get; set; } = RecordToolbox.MaxRequirements;

    public void Validate()
    {
        if (MaxRequirements < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxRequirements), "Mcp:MaxRequirements must be at least 1.");
        }
    }
}

/// <summary>
/// Where the client's address comes from behind a proxy (<c>Mcp:Proxy</c>). Nothing is trusted by default, so a
/// caller can't pick their own address by sending a header.
/// </summary>
public sealed class ProxySettings
{
    /// <summary>
    /// Addresses or CIDR ranges of the proxies in front of the server. Only a request whose connection (and each hop,
    /// up to <see cref="ForwardLimit"/>) comes from one of these is allowed to set the client's address. On a
    /// container platform whose ingress has no fixed address, and when the server can only be reached through it,
    /// <c>0.0.0.0/0</c> and <c>::/0</c> trust whatever the ingress says.
    /// </summary>
    public string[] TrustedProxies { get; set; } = [];

    /// <summary>
    /// The header that carries the client's address. <c>X-Forwarded-For</c> by default; some edge services send their
    /// own single-address header instead.
    /// </summary>
    public string ForwardedForHeader { get; set; } = ForwardedHeadersDefaults.XForwardedForHeaderName;

    /// <summary>How many proxies sit in front of the server, so how many entries to read from the right of the header.</summary>
    public int ForwardLimit { get; set; } = 1;
}

/// <summary>
/// Request rate limits on <c>/mcp</c> (<c>Mcp:RateLimits</c>). 0 turns a limit off.
/// </summary>
public sealed class RateLimitSettings
{
    /// <summary>Most requests one client may make per minute.</summary>
    public int PerClientPerMinute { get; set; } = 120;

    /// <summary>Most requests from all clients together per minute.</summary>
    public int AllClientsPerMinute { get; set; } = 600;

    /// <summary>Most requests handled at the same time.</summary>
    public int MaxConcurrent { get; set; } = 32;

    public void Validate()
    {
        if (PerClientPerMinute < 0 || AllClientsPerMinute < 0 || MaxConcurrent < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(RateLimitSettings), "Mcp:RateLimits values can't be negative (0 turns a limit off).");
        }
    }
}

/// <summary>Marks an MCP endpoint for Origin validation and <see cref="RateLimitSettings"/>.</summary>
public sealed class McpEndpointAttribute : Attribute;

public static class EdgeProtection
{
    /// <summary>The error message when a rate limit turns a request away.</summary>
    public const string TooManyRequestsMessage = "Too many requests. Please wait a moment and try again.";

    /// <summary>The error message when a request carries an Origin header that isn't allowed.</summary>
    public const string ForbiddenOriginMessage = "Origin is not allowed.";

    /// <summary>HTTP methods a browser-based MCP client may send.</summary>
    public static readonly string[] AllowedMethods = ["GET", "POST", "DELETE"];

    /// <summary>Request headers a browser-based MCP client may send over Streamable HTTP.</summary>
    public static readonly string[] AllowedRequestHeaders =
    [
        "Content-Type",
        "Accept",
        "MCP-Protocol-Version",
        "Mcp-Session-Id",
        "Last-Event-ID",
        "Mcp-Method",
        "Mcp-Name",
    ];

    /// <summary>Response headers exposed to browser-based MCP clients.</summary>
    public static readonly string[] ExposedResponseHeaders =
    [
        "Retry-After",
        "Mcp-Session-Id",
        "MCP-Protocol-Version",
    ];

    /// <summary>Wires forwarded headers, Origin validation, rate limits and CORS from settings. Returns what <see cref="UseEdgeProtection"/> needs.</summary>
    public static EdgeOptions AddEdgeProtection(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var mcp = builder.Configuration.GetSection("Mcp");

        var proxy = mcp.GetSection("Proxy").Get<ProxySettings>() ?? new ProxySettings();
        var trusted = proxy.TrustedProxies
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => p.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (proxy.ForwardLimit < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(ProxySettings.ForwardLimit), "Mcp:Proxy:ForwardLimit must be at least 1.");
        }

        if (string.IsNullOrWhiteSpace(proxy.ForwardedForHeader))
        {
            throw new ArgumentException("Mcp:Proxy:ForwardedForHeader can't be empty.", nameof(ProxySettings.ForwardedForHeader));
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

        var limits = mcp.GetSection("RateLimits").Get<RateLimitSettings>() ?? new RateLimitSettings();
        limits.Validate();
        var rateLimited = limits.PerClientPerMinute > 0 || limits.AllClientsPerMinute > 0 || limits.MaxConcurrent > 0;
        if (rateLimited)
        {
            var clientKeySalt = RandomNumberGenerator.GetBytes(32);
            builder.Services.AddRateLimiter(options =>
            {
                options.GlobalLimiter = ChainedLimiter(limits, clientKeySalt);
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
                        new
                        {
                            jsonrpc = "2.0",
                            error = new { code = -32000, message = TooManyRequestsMessage },
                            id = (object?)null,
                        },
                        cancellationToken).ConfigureAwait(false);
                };
            });
        }

        var allowAnyOrigin = false;
        var allowedOrigins = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in mcp.GetSection("AllowedOrigins").Get<string[]>() ?? [])
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            var trimmed = raw.Trim();
            if (trimmed == "*")
            {
                allowAnyOrigin = true;
                continue;
            }

            if (!TryNormalizeOrigin(trimmed, allowTrailingSlash: true, out var normalized))
            {
                throw new ArgumentException($"Mcp:AllowedOrigins contains an invalid origin '{raw}'. Use '*' or an http(s) origin without a path.", "Mcp:AllowedOrigins");
            }

            allowedOrigins.Add(normalized);
        }

        var corsEnabled = allowAnyOrigin || allowedOrigins.Count > 0;
        if (corsEnabled)
        {
            var corsOrigins = allowedOrigins.ToArray();
            builder.Services.AddCors(cors => cors.AddDefaultPolicy(policy =>
            {
                if (allowAnyOrigin)
                {
                    policy.AllowAnyOrigin();
                }
                else
                {
                    policy.WithOrigins(corsOrigins);
                }

                policy
                    .WithMethods(AllowedMethods)
                    .WithHeaders(AllowedRequestHeaders)
                    .WithExposedHeaders(ExposedResponseHeaders);
            }));
        }

        return new EdgeOptions(trusted.Length > 0, rateLimited, corsEnabled, allowedOrigins, allowAnyOrigin);
    }

    /// <summary>Adds the middleware in the order it must run: the client's address, Origin validation, CORS, then limits.</summary>
    public static void UseEdgeProtection(this WebApplication app, EdgeOptions edge)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(edge);
        if (edge.ForwardedHeaders)
        {
            app.UseForwardedHeaders();
        }

        // Per the MCP Streamable HTTP specification, reject requests to /mcp that carry an invalid or unlisted Origin
        // header with 403 Forbidden (DNS rebinding protection). Requests without an Origin header (non-browser MCP
        // clients) are allowed.
        app.Use(async (http, next) =>
        {
            var isMcp = IsMcpEndpoint(http) || http.Request.Path.StartsWithSegments("/mcp");
            if (isMcp && !IsOriginAllowed(http.Request.Headers.Origin, edge.AllowedOrigins, edge.AllowAnyOrigin))
            {
                http.Response.StatusCode = StatusCodes.Status403Forbidden;
                if (!HttpMethods.IsOptions(http.Request.Method))
                {
                    await http.Response.WriteAsJsonAsync(
                        new
                        {
                            jsonrpc = "2.0",
                            error = new { code = -32000, message = ForbiddenOriginMessage },
                            id = (object?)null,
                        },
                        http.RequestAborted).ConfigureAwait(false);
                }

                return;
            }

            await next(http).ConfigureAwait(false);
        });

        if (edge.Cors)
        {
            app.UseCors();
        }

        if (edge.RateLimits)
        {
            app.UseRateLimiter();
        }
    }

    /// <summary>Applies Origin validation and <see cref="RateLimitSettings"/> to an MCP endpoint.</summary>
    public static TBuilder RequireMcpEdgeProtection<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder.WithMetadata(new McpEndpointAttribute());

    internal static bool IsOriginAllowed(StringValues originHeaders, IReadOnlySet<string> allowedOrigins, bool allowAnyOrigin)
    {
        if (originHeaders.Count == 0)
        {
            return true;
        }

        if (originHeaders.Count != 1
            || !TryNormalizeOrigin(originHeaders[0], allowTrailingSlash: false, out var normalized))
        {
            return false;
        }

        return allowAnyOrigin || allowedOrigins.Contains(normalized);
    }

    internal static bool TryNormalizeOrigin(string? raw, bool allowTrailingSlash, out string normalized)
    {
        normalized = "";
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var candidate = allowTrailingSlash ? raw.Trim().TrimEnd('/') : raw;
        if (candidate.Length == 0
            || candidate.EndsWith('/')
            || candidate.IndexOfAny(['?', '#']) >= 0
            || candidate.Any(char.IsWhiteSpace))
        {
            return false;
        }

        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || !string.IsNullOrEmpty(uri.UserInfo)
            || uri.AbsolutePath != "/"
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment))
        {
            return false;
        }

        string host;
        try
        {
            host = uri.HostNameType == UriHostNameType.Dns ? uri.IdnHost : uri.Host;
        }
        catch (Exception ex) when (ex is UriFormatException or ArgumentException)
        {
            return false;
        }

        normalized = uri.IsDefaultPort ? $"{uri.Scheme}://{host}" : $"{uri.Scheme}://{host}:{uri.Port}";
        return true;
    }

    private static PartitionedRateLimiter<HttpContext> ChainedLimiter(RateLimitSettings limits, byte[] clientKeySalt)
    {
        // Concurrency runs first so a busy server doesn't consume a client's per-minute allowance; per-client runs
        // before all-clients so one busy client doesn't eat into everyone else's budget.
        var chain = new List<PartitionedRateLimiter<HttpContext>>();
        if (limits.MaxConcurrent > 0)
        {
            chain.Add(PartitionedRateLimiter.Create<HttpContext, string>(http => IsMcpEndpoint(http)
                ? RateLimitPartition.GetConcurrencyLimiter("all", _ => new ConcurrencyLimiterOptions { PermitLimit = limits.MaxConcurrent, QueueLimit = 0 })
                : RateLimitPartition.GetNoLimiter("")));
        }

        if (limits.PerClientPerMinute > 0)
        {
            chain.Add(PartitionedRateLimiter.Create<HttpContext, string>(http => IsMcpEndpoint(http)
                ? RateLimitPartition.GetFixedWindowLimiter(ClientKey(http, clientKeySalt), _ => Window(limits.PerClientPerMinute))
                : RateLimitPartition.GetNoLimiter("")));
        }

        if (limits.AllClientsPerMinute > 0)
        {
            chain.Add(PartitionedRateLimiter.Create<HttpContext, string>(http => IsMcpEndpoint(http)
                ? RateLimitPartition.GetFixedWindowLimiter("all", _ => Window(limits.AllClientsPerMinute))
                : RateLimitPartition.GetNoLimiter("")));
        }

        return PartitionedRateLimiter.CreateChained([.. chain]);
    }

    private static bool IsMcpEndpoint(HttpContext http) =>
        http.GetEndpoint()?.Metadata.GetMetadata<McpEndpointAttribute>() is not null;

    private static string ClientKey(HttpContext http, byte[] salt)
    {
        var ip = http.Connection.RemoteIpAddress;
        var address = ip is null
            ? "unknown"
            : (ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip).ToString();
        return Convert.ToHexString(HMACSHA256.HashData(salt, Encoding.UTF8.GetBytes(address)));
    }

    private static FixedWindowRateLimiterOptions Window(int permits) => new()
    {
        PermitLimit = permits,
        Window = TimeSpan.FromMinutes(1),
        QueueLimit = 0,
        AutoReplenishment = true,
    };
}

public sealed record EdgeOptions(
    bool ForwardedHeaders,
    bool RateLimits,
    bool Cors,
    IReadOnlySet<string> AllowedOrigins,
    bool AllowAnyOrigin);
