using OnRecord.Domain.Knowledge;

namespace OnRecord.LocalAi;

internal sealed record ScaledCase(string Id, string Kind, string ExpectedProjectId, string Question);

/// <summary>
/// Generates deterministic, strictly fictional 18-project and 100-project portfolios (Contoso, Fabrikam, Northwind)
/// with both verbatim-detail questions and paraphrased questions (avoiding rare target words), plus varied
/// distractors covering closely related backend work (other PDF jobs, queues, auth flows, billing, and exports).
/// </summary>
internal static class ScaledPortfolio
{
    /// <summary>
    /// One sentence that names the technology, for the projects whose text leaves it out. Real records mostly do name it,
    /// and then the search finds a few of a skill's projects for a broad question about that skill.
    /// </summary>
    private static readonly Dictionary<string, string> Platforms = new()
    {
        ["invoice-pdf-rendering"] = "The workers ran on Azure Container Apps, with the finished files in Azure Blob Storage.",
        ["order-dead-letter-replay"] = "The messages went through Azure Service Bus topics, and the replay history sat in SQL Server.",
        ["webhook-hmac-signing"] = "A security review with two partners signed off the header format.",
        ["warehouse-barcode-sync"] = "The central stock tables were in SQL Server, updated with set-based T-SQL merges.",
        ["billing-proration-engine"] = "The ledger was a set of SQL Server tables with constraints that blocked updates.",
        ["search-synonym-pipeline"] = "The index lived in Azure AI Search and was rebuilt by an Azure Functions job.",
        ["feature-flag-canary"] = "The flags lived in Azure App Configuration, and Azure Monitor alerts tripped the switch.",
        ["batch-csv-importer"] = "Rows went into SQL Server through bulk copy, in batches.",
        ["oauth-broker-migration"] = "It was a .NET service, and an outside security test found nothing serious.",
        ["email-bounce-suppression"] = "It ran as Azure Functions triggered from an Azure Storage queue.",
        ["rate-limit-token-bucket"] = "It sat behind Azure Front Door, with the counters in a shared cache on Azure.",
        ["schema-blue-green-cutover"] = "The table moved from SQL Server to Azure SQL as part of the same work.",
        ["support-export-redactor"] = "It was part of a wider security push to keep personal data out of tickets.",
    };

    public static (KnowledgeBase Knowledge, ScaledCase[] Cases) Build(int totalProjects, bool namePlatforms = false)
    {
        if (totalProjects < 16)
        {
            throw new ArgumentOutOfRangeException(nameof(totalProjects), "Need at least 16 projects.");
        }

        var profile = new Profile(
            "Jordan Sample",
            "Principal Backend Engineer (.NET, Azure)",
            "Seattle, WA",
            "Backend engineer focused on distributed systems, reliability, and data platforms across enterprise services.",
            new WorkPreferences(["Senior Backend Engineer", "Staff Engineer"], "Hybrid or remote", "Available within two weeks"),
            new ContactInfo("jordan@example.com", null),
            [new ProfileLink("GitHub", new Uri("https://github.com/jordan-sample-example"))],
            new DateOnly(2026, 12, 1));

        var roles = new List<Role>
        {
            new("contoso", "Contoso Commerce", "Principal Backend Engineer", new MonthYear(2022, 1), null, "Seattle, WA",
                "Technical lead for commerce platform services, reliability engineering, and billing infrastructure.", []),
            new("northwind", "Northwind Logistics", "Senior Software Engineer", new MonthYear(2019, 3), new MonthYear(2021, 12), "Seattle, WA",
                "Built warehouse integration pipelines, partner webhooks, and document generation services.", []),
            new("fabrikam", "Fabrikam Finance", "Software Engineer", new MonthYear(2016, 6), new MonthYear(2019, 2), "Bellevue, WA",
                "Developed reporting APIs, batch importers, and compliance audit tooling for internal teams.", []),
        };

        var targets = new (Project Project, string DirectQuestion, string ParaphrasedQuestion)[]
        {
            (
                new Project("invoice-pdf-rendering", "Customer invoice rendering service", "northwind",
                    new MonthYear(2020, 4), new MonthYear(2020, 11), ["C#", "Azure"],
                    "Generates downloadable customer statements and multi-region invoice PDFs at checkout.",
                    """
                    Built a headless PDF pipeline serving twelve regional storefronts with strict layout fidelity.

                    ## Typography and localization
                    - Customers in Athens reported missing glyphs on VAT summaries when non-Latin scripts appeared.
                    - Added a deterministic Greek fallback font chain in the rendering worker and automated glyph-coverage checks in CI so accented Mediterranean characters never render as tofu boxes.
                    - Reduced rendering tail latency from 1.8 seconds to 290 ms by caching embedded font subsets per worker.
                    """),
                "How was the Greek font rendering issue fixed in customer documents?",
                "What fixed unreadable foreign letters appearing as empty squares on European checkout receipts?"
            ),
            (
                new Project("order-dead-letter-replay", "Order fulfillment pipeline hardening", "contoso",
                    new MonthYear(2023, 2), new MonthYear(2023, 8), ["C#", "Azure Service Bus", "SQL Server"],
                    "Improved reliability of asynchronous warehouse fulfillment messages during peak traffic.",
                    """
                    Redesigned message handling for high-volume retail promotions after transient downstream timeouts caused manual backlog triage.

                    ## Recovery workflow
                    - Built an idempotent dead-letter replay utility that inspects poison messages, deduplicates by fulfillment key, and re-enqueues safe batches with rate throttling.
                    - Added structured failure reasons so operations engineers could distinguish bad partner payloads from temporary warehouse outages.
                    """),
                "Has Jordan built an idempotent tool to replay dead-letter poison messages?",
                "How did Jordan safely reprocess failed background jobs without duplicating customer shipments?"
            ),
            (
                new Project("webhook-hmac-signing", "Partner event delivery gateway", "northwind",
                    new MonthYear(2021, 1), new MonthYear(2021, 7), ["C#", "Security"],
                    "Delivers real-time shipment status notifications to external logistics partners.",
                    """
                    Replaced polling feeds with outbound HTTP webhooks carrying verifiable integrity signatures.

                    ## Secret rotation
                    - Implemented dual-window HMAC-SHA256 signing headers so partners could rotate shared secrets with zero downtime over a 24-hour overlap period.
                    - Enforced timestamp skew checks (five minutes) to block captured webhook payloads from being replayed.
                    """),
                "How did Jordan support zero-downtime secret rotation for partner webhooks?",
                "How could external integrators swap out callback verification keys without breaking live notifications?"
            ),
            (
                new Project("warehouse-barcode-sync", "Floor scanner synchronization service", "northwind",
                    new MonthYear(2019, 9), new MonthYear(2020, 3), ["C#", "SQL Server"],
                    "Synchronizes handheld inventory scans from distribution centers with central stock tables.",
                    """
                    Distribution floors frequently experienced Wi-Fi dead zones near refrigerated loading bays.

                    ## Conflict handling
                    - Designed an offline-first delta queue with vector-clock sequence numbers and deterministic last-scan conflict reconciliation when handhelds reconnected.
                    - Prevented duplicate pallet decrements by making every scan event carry a client-generated ULID.
                    """),
                "How did Jordan reconcile offline handheld inventory scans after Wi-Fi drops?",
                "How did mobile stock devices avoid double-counting boxes when wireless connectivity dropped in cold storage?"
            ),
            (
                new Project("tenant-isolation-guard", "Multi-tenant storefront access layer", "contoso",
                    new MonthYear(2022, 3), new MonthYear(2022, 10), ["C#", "OAuth 2.0 / OpenID Connect", "Entity Framework Core"],
                    "Enforces customer separation and enterprise sign-in across shared commerce APIs.",
                    """
                    Consolidated single-customer deployments into a shared multi-tenant backend while preserving strict data boundaries.

                    ## Query safety
                    - Applied mandatory EF Core global query filters bound to the verified tenant claim on every request so a forgotten WHERE clause could never leak cross-tenant rows.
                    - Mapped external OpenID Connect directory groups into fine-grained storefront permissions.
                    """),
                "How did Jordan stop a missing WHERE clause from leaking another tenant's data?",
                "What database safeguard kept one company from accidentally seeing another client's records?"
            ),
            (
                new Project("billing-proration-engine", "Subscription plan upgrade service", "contoso",
                    new MonthYear(2024, 1), new MonthYear(2024, 6), ["C#", "SQL Server"],
                    "Calculates mid-cycle invoice adjustments when enterprise accounts change seat counts.",
                    """
                    Replaced spreadsheet adjustments with an automated ledger engine for mid-month seat changes.

                    ## Calendar edge cases
                    - Handled leap-year February proration and banker's rounding at sub-cent ledger precision so penny drift never accumulated across annual renewals.
                    - Stored immutable credit and debit adjustment entries instead of overwriting prior invoices.
                    """),
                "How did Jordan handle leap-year rounding and penny drift in subscription billing?",
                "How did Jordan prevent tiny fractional-cent discrepancies from piling up when accounts added users mid-month?"
            ),
            (
                new Project("audit-log-tamper-chain", "Compliance activity trail service", "fabrikam",
                    new MonthYear(2018, 4), new MonthYear(2018, 12), ["C#", "Security", "SQL Server"],
                    "Records administrative approvals and financial exports for external auditors.",
                    """
                    Auditors required cryptographic proof that privileged export logs had not been altered after the fact.

                    ## Integrity verification
                    - Linked every log record into an append-only SHA-256 hash chain anchored hourly to immutable blob storage, with an offline verifier tool for auditors.
                    - Separated write-only ingestion credentials from read-only auditor roles.
                    """),
                "Has Jordan implemented a tamper-evident SHA-256 hash chain for audit logs?",
                "How could external reviewers cryptographically verify that administrative records were never edited retroactively?"
            ),
            (
                new Project("search-synonym-pipeline", "Catalog lookup service", "contoso",
                    new MonthYear(2023, 9), new MonthYear(2024, 1), ["C#", "Azure"],
                    "Powers fast SKU and product discovery across storefront search bars.",
                    """
                    Buyers frequently entered regional packaging names that differed from internal supplier catalog codes.

                    ## Query normalization
                    - Built a deterministic tokenization pipeline with compound-word splitting and curated supplier synonyms, cutting zero-result storefront searches by 31%.
                    """),
                "How did Jordan reduce zero-result catalog searches for regional product names?",
                "What helped shoppers find items when they typed local slang instead of official vendor names?"
            ),
            (
                new Project("feature-flag-canary", "Checkout release automation", "contoso",
                    new MonthYear(2024, 7), new MonthYear(2024, 12), ["C#", "Azure", "Technical leadership"],
                    "Standardized progressive rollouts for high-risk checkout changes across three squads.",
                    """
                    Coordinated a safer deployment workflow so checkout updates could ship daily without weekend war rooms.

                    ## Progressive delivery
                    - Introduced percentage-based canary feature flags with an automatic error-budget kill switch that reverted checkout traffic in under ten seconds if payment error rates spiked.
                    """),
                "How did Jordan build an automatic kill switch to roll back risky checkout releases?",
                "How did the team automatically undo a broken payment rollout within seconds when failures jumped?"
            ),
            (
                new Project("report-query-governor", "Executive analytics backend", "fabrikam",
                    new MonthYear(2017, 8), new MonthYear(2018, 3), ["C#", "SQL Server"],
                    "Serves finance summary tables and ad-hoc portfolio breakdowns to analysts.",
                    """
                    Unbounded analyst date ranges occasionally saturated primary transactional SQL Server CPUs during month-end close.

                    ## Workload isolation
                    - Routed heavy analytical queries to a read-only replica behind a query governor enforcing strict cancellation timeouts and row caps, protecting checkout write throughput.
                    """),
                "How did Jordan keep heavy finance queries from starving transactional database CPU?",
                "How did Jordan stop slow executive summaries from slowing down live order writes at month end?"
            ),
            (
                new Project("batch-csv-importer", "Supplier price list ingestion", "fabrikam",
                    new MonthYear(2017, 1), new MonthYear(2017, 7), ["C#", "SQL Server"],
                    "Imports nightly supplier price sheets into procurement tables.",
                    """
                    Suppliers uploaded multi-gigabyte spreadsheets exported from legacy desktop tools in inconsistent encodings.

                    ## Streaming parser
                    - Replaced in-memory DataTable loads with a forward-only streaming parser that stripped stray UTF-8 BOM bytes and normalized CRLF/LF line endings without spiking worker RAM.
                    """),
                "How did Jordan process multi-gigabyte CSV uploads with stray UTF-8 BOM bytes?",
                "How did Jordan ingest huge vendor spreadsheet files without running the server out of memory?"
            ),
            (
                new Project("oauth-broker-migration", "Partner portal sign-in gateway", "contoso",
                    new MonthYear(2025, 1), new MonthYear(2025, 6), ["C#", "OAuth 2.0 / OpenID Connect", "Security"],
                    "Modernized B2B portal authentication from legacy cookies to OpenID Connect.",
                    """
                    Migrated forty enterprise partner accounts to federated login without forcing simultaneous cutovers.

                    ## Token refresh safety
                    - Used PKCE authorization code flow and a per-session single-flight refresh lock so parallel browser tabs did not race and invalidate rotating refresh tokens.
                    """),
                "How did Jordan prevent parallel browser tabs from racing on rotating refresh tokens?",
                "How did Jordan stop users with multiple open windows from accidentally signing themselves out during credential renewal?"
            ),
            (
                new Project("email-bounce-suppression", "Transactional mail dispatcher", "northwind",
                    new MonthYear(2020, 12), new MonthYear(2021, 4), ["C#", "Azure"],
                    "Sends shipping alerts, customs notices, and delivery confirmations.",
                    """
                    Invalid customer addresses were hurting sender domain reputation with major mailbox providers.

                    ## Deliverability protection
                    - Wired provider bounce webhooks into an automatic hard-bounce quarantine list and exponential backoff for soft mailbox-full errors, keeping domain deliverability above 99.4%.
                    """),
                "How did Jordan protect email sender reputation against repeated hard bounces?",
                "How did Jordan stop undeliverable customer addresses from getting shipping notifications flagged as spam?"
            ),
            (
                new Project("rate-limit-token-bucket", "Public API edge protection", "contoso",
                    new MonthYear(2025, 7), new MonthYear(2025, 11), ["C#", "Azure"],
                    "Protects public storefront endpoints against scraper bursts and runaway partner scripts.",
                    """
                    A misconfigured partner integration repeatedly flooded catalog endpoints during flash sales.

                    ## Burst control
                    - Implemented a per-key sliding-window token bucket with a local in-memory fallback when the shared cache was unreachable, returning standard Retry-After headers.
                    """),
                "How did Jordan handle API rate limiting when the shared cache went down?",
                "What kept traffic throttling working during flash sales if the central Redis cluster became unreachable?"
            ),
            (
                new Project("schema-blue-green-cutover", "Orders table partitioning upgrade", "contoso",
                    new MonthYear(2022, 11), new MonthYear(2023, 4), ["C#", "SQL Server", "Azure SQL"],
                    "Split a 900-million-row orders table onto monthly partitions without maintenance downtime.",
                    """
                    Online alter operations on the legacy table were blocking checkout inserts for minutes at a time.

                    ## Zero-downtime migration
                    - Used dual-write shadow tables with background backfill verification and a reversible view swap so cutover completed with zero dropped orders.
                    """),
                "How did Jordan partition a huge orders table with dual-write shadow tables?",
                "How did Jordan restructure a massive live database table without pausing incoming checkout traffic?"
            ),
            (
                new Project("support-export-redactor", "Customer diagnostics bundler", "fabrikam",
                    new MonthYear(2016, 9), new MonthYear(2017, 1), ["C#", "Security"],
                    "Packages support logs and request traces for engineering escalations.",
                    """
                    Support engineers needed production diagnostic bundles without exposing customer personal data in ticket attachments.

                    ## Privacy scrubbing
                    - Built a deterministic redaction filter that masked payment card numbers, phone numbers, and email addresses before zipping diagnostic exports.
                    """),
                "How did Jordan strip payment card numbers and emails from support diagnostic logs?",
                "How did Jordan ensure sensitive customer details stayed out of troubleshooting files attached to helpdesk tickets?"
            ),
        };

        var projects = new List<Project>(totalProjects);
        projects.AddRange(targets.Select(t => namePlatforms && Platforms.TryGetValue(t.Project.Id, out var platform)
            ? t.Project with { Story = t.Project.Story.TrimEnd() + "\n- " + platform + "\n" }
            : t.Project));

        // Varied, realistic near-match distractors covering adjacent work (other PDF jobs, queues, auth, billing, CSVs, etc.).
        var distractorArchetypes = new (string Prefix, string Title, string Summary, string Story)[]
        {
            ("pdf-packing-slip", "Warehouse packing slip generator",
                "Produces printable shipping labels and barcode slips for fulfillment stations.",
                "Rendered thermal-printer packing slips from order manifests. Added barcode sizing checks and paper-tray routing for regional distribution desks."),
            ("queue-metrics-bridge", "Message queue telemetry bridge",
                "Collects queue depth and consumer lag metrics for operations dashboards.",
                "Polled broker partitions every thirty seconds to emit latency histograms and alert on slow consumers during holiday promotions."),
            ("partner-api-keys", "External partner credential portal",
                "Self-service dashboard for logistics partners to view API usage and request new keys.",
                "Provided key expiration emails, IP allowlists, and per-partner request logs without modifying outbound event signing."),
            ("inventory-cycle-count", "Quarterly stock reconciliation job",
                "Compares nightly ERP ledger totals against physical warehouse shelf audits.",
                "Generated variance spreadsheets for operations managers and flagged missing SKU adjustments after scheduled warehouse counts."),
            ("storefront-theme-loader", "Multi-brand storefront branding service",
                "Loads per-customer logos, CSS palettes, and email footers for white-label shops.",
                "Cached brand assets on CDN edge nodes and validated uploaded SVG icons during merchant onboarding."),
            ("invoice-tax-calculator", "Regional sales tax lookup adapter",
                "Integrates third-party tax rate tables into storefront shopping carts.",
                "Cached postal-code tax schedules with daily refreshes and logged tax-exemption certificates for wholesale buyers."),
            ("security-access-review", "Quarterly employee permission export",
                "Compiles active internal staff roles for SOC 2 access recertification.",
                "Exported manager approval sheets from directory groups and tracked revoked accounts in a ticketing workflow."),
            ("catalog-image-resizer", "Product thumbnail processing worker",
                "Generates WebP and JPEG responsive thumbnails when merchants upload product photos.",
                "Resized hero images asynchronously, stripped EXIF metadata, and published cache-busted URLs to the storefront CDN."),
            ("deploy-smoke-runner", "Post-deployment synthetic health checker",
                "Runs read-only endpoint probes after container image rollouts finish.",
                "Verified HTTP 200 responses on landing and health routes across staging rings and posted release summaries to chat."),
            ("finance-ledger-archive", "Historical accounting cold-storage archive",
                "Moves closed fiscal-year journal entries older than seven years to archive storage.",
                "Compressed annual accounting snapshots into Parquet files with checksum manifests for long-term statutory retention."),
            ("vendor-sftp-poller", "Partner SFTP dropbox collector",
                "Monitors external SFTP folders and copies new shipment manifests into blob storage.",
                "Verified file-size stability before transfer and emailed partner contacts when daily drops arrived past cutoff."),
            ("portal-session-cleaner", "Expired login session sweeper",
                "Purges stale server-side cookie sessions and temporary password-reset tokens nightly.",
                "Scheduled a lightweight SQL cleanup job to keep authentication tables compact and prevent index fragmentation."),
            ("campaign-newsletter-sync", "Marketing list preference synchronizer",
                "Synchronizes customer unsubscribe flags between storefront profiles and marketing campaigns.",
                "Reconciled opt-in consent timestamps hourly so promotional mailings respected regional privacy preferences."),
            ("edge-cors-manager", "Storefront domain routing config",
                "Manages custom merchant hostnames, TLS certificates, and CORS allowlists at the ingress.",
                "Automated certificate renewal alerts and validated DNS CNAME records before activating new custom domains."),
            ("order-archival-mover", "Closed order history compression",
                "Compresses fulfilled orders older than three years into read-only lookup tables.",
                "Moved legacy order receipts off hot SSD tiers in nightly batches to lower database storage spend."),
            ("ticket-attachment-scanner", "Helpdesk upload antivirus gateway",
                "Scans customer-uploaded screenshots and PDFs for malware before attaching to support cases.",
                "Quarantined infected attachments automatically and notified support agents with sanitized scan summaries."),
        };

        string[] roleIds = ["contoso", "northwind", "fabrikam"];
        string[] regions = ["North America", "EMEA", "APAC", "LATAM", "Nordic", "DACH"];

        for (var i = targets.Length; i < totalProjects; i++)
        {
            var arch = distractorArchetypes[(i - targets.Length) % distractorArchetypes.Length];
            var cohort = (i - targets.Length) / distractorArchetypes.Length;
            var region = regions[cohort % regions.Length];
            var roleId = roleIds[i % roleIds.Length];
            var year = 2017 + (i % 9);
            var month = 1 + (i % 12);
            var id = $"{arch.Prefix}-{i:D3}";
            projects.Add(new Project(
                id,
                cohort == 0 ? arch.Title : $"{arch.Title} ({region} phase {cohort + 1})",
                roleId,
                new MonthYear(year, month),
                new MonthYear(year, Math.Min(12, month + 2)),
                ["C#", "SQL Server", "Azure"],
                arch.Summary,
                $"""
                {arch.Story}

                ## Regional operations ({region})
                - Maintained monitoring alerts, retry backoff settings, and automated staging verification for {region} traffic.
                """));
        }

        var rolesWithProjects = roles.Select(r => r with
        {
            ProjectIds = projects.Where(p => p.RoleId == r.Id).Select(p => p.Id).ToList(),
        }).ToList();

        var skillDefs = new (string Name, string Category, string[] Aliases)[]
        {
            ("C#", "Languages", ["csharp", ".net", "dotnet"]),
            ("SQL Server", "Data", ["t-sql", "mssql"]),
            ("Azure SQL", "Data", ["sql azure"]),
            ("Azure", "Cloud", ["microsoft azure"]),
            ("Azure Service Bus", "Messaging", ["service bus"]),
            ("Entity Framework Core", "Data", ["ef core"]),
            ("OAuth 2.0 / OpenID Connect", "Security", ["oauth", "oidc", "openid connect"]),
            ("Security", "Engineering", ["application security"]),
            ("Technical leadership", "Leadership", ["mentoring", "team lead"]),
        };

        var skills = skillDefs.Select(s => new Skill(
            s.Name,
            s.Category,
            s.Aliases,
            projects.Where(p => p.Skills.Contains(s.Name, StringComparer.OrdinalIgnoreCase)).Select(p => p.Id).ToList(),
            null)).ToList();

        var policy = new DisclosurePolicy(
            NarrativeVoice.ThirdPerson,
            "That isn't on Jordan Sample's record.",
            []);

        var knowledge = new KnowledgeBase(profile, rolesWithProjects, [], projects, skills, [], policy);

        var cases = new List<ScaledCase>();
        for (var i = 0; i < targets.Length; i++)
        {
            cases.Add(new($"D{i + 1:D2}", "direct-detail", targets[i].Project.Id, targets[i].DirectQuestion));
            cases.Add(new($"P{i + 1:D2}", "paraphrased-detail", targets[i].Project.Id, targets[i].ParaphrasedQuestion));
        }

        string[] negatives =
        [
            "Has Jordan calibrated CNC metal milling machines?",
            "What experience does Jordan have scheduling veterinary clinic surgeries?",
            "Has Jordan authored marine navigation chart software for cargo ships?",
            "Has Jordan managed agricultural irrigation sensors for vineyards?",
            "Does Jordan have experience mixing audio for live stadium concerts?",
            "Has Jordan built embedded airbag controllers for passenger cars?",
            "What experience does Jordan have running clinical oncology trials?",
            "Has Jordan designed HVAC airflow ductwork for skyscrapers?",
            "Has Jordan trained autonomous drone obstacle avoidance models?",
            "Has Jordan audited municipal water treatment chemical dosing?",
        ];

        for (var i = 0; i < negatives.Length; i++)
        {
            cases.Add(new($"N{i + 1:D2}", "unsupported", "", negatives[i]));
        }

        return (knowledge, [.. cases]);
    }
}
