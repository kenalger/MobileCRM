using System.IdentityModel.Tokens.Jwt;
using System.Text;
using FirebaseAdmin;
using Google.Apis.Auth.OAuth2;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Tokens;
using MobileCRM.Data;
using MobileCRM.Middleware;
using MobileCRM.Repositories;
using MobileCRM.Services;

var builder = WebApplication.CreateBuilder(args);

// Prevent default claim type mapping so JWT claims round-trip exactly as written.
// Without this, ClaimTypes.NameIdentifier gets written as "nameid" in the JWT,
// and can fail to map back, causing GetUserId()/GetOrgId() to silently return 0.
JwtSecurityTokenHandler.DefaultInboundClaimTypeMap.Clear();
JwtSecurityTokenHandler.DefaultOutboundClaimTypeMap.Clear();

// Add services to the container.
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// Database — Supabase pooler (PgBouncer/Supavisor) requires Command Timeout
// and no implicit prepared statements to work correctly.
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    + ";Command Timeout=60;Keepalive=60;No Reset On Close=true";

builder.Services.AddDbContext<AppDbContext>(options =>
{
    options.UseNpgsql(connectionString,
        npgsqlOptions => npgsqlOptions.EnableRetryOnFailure());
    if (builder.Environment.IsDevelopment())
    {
        // Dev-only — log every SQL statement EF emits including parameter
        // values, and surface the actual offending value when EF blows up
        // on a save. Both are gated on IsDevelopment so production stays
        // quiet and never leaks PII into logs.
        options.EnableSensitiveDataLogging();
        options.EnableDetailedErrors();
        options.LogTo(Console.WriteLine,
            new[] { Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.CommandExecuted });
    }
});

// Repositories
builder.Services.AddScoped<IPersonRepository, PersonRepository>();
builder.Services.AddScoped<IOpportunityRepository, OpportunityRepository>();
builder.Services.AddScoped<IOrganizationRepository, OrganizationRepository>();
builder.Services.AddScoped<ISourceRepository, SourceRepository>();
builder.Services.AddScoped<IActivityRepository, ActivityRepository>();
builder.Services.AddScoped<IActivityTypeRepository, ActivityTypeRepository>();
builder.Services.AddScoped<ISalesStageRepository, SalesStageRepository>();
builder.Services.AddScoped<ITaskItineraryRepository, TaskItineraryRepository>();
builder.Services.AddScoped<IItineraryRepository, ItineraryRepository>();
builder.Services.AddScoped<ITaskRelationItineraryRepository, TaskRelationItineraryRepository>();
builder.Services.AddScoped<INotificationRepository, NotificationRepository>();
builder.Services.AddScoped<ITermsRepository, TermsRepository>();

// Firebase — initialize FCM
var firebaseKeyPath = builder.Configuration["Firebase:ServiceAccountKeyPath"];
if (!string.IsNullOrWhiteSpace(firebaseKeyPath) && File.Exists(firebaseKeyPath))
{
    FirebaseApp.Create(new AppOptions
    {
        Credential = GoogleCredential.FromJson(File.ReadAllText(firebaseKeyPath)),
        ProjectId = builder.Configuration["Firebase:ProjectId"],
    });
}
builder.Services.AddScoped<IFcmService, FcmService>();

// Services
builder.Services.AddScoped<ICurrentUser, CurrentUser>();
builder.Services.AddScoped<IEmailService, EmailService>();
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<IAccountService, AccountService>();
// Platform-wide Super Admin space (monitoring + account suspension only).
builder.Services.AddScoped<ISuperAdminService, SuperAdminService>();
builder.Services.AddScoped<ISuperAdminRepository, SuperAdminRepository>();
// Singletons: the background workers that report heartbeats are singletons,
// and the maintenance flag is process-wide state consulted on every request.
builder.Services.AddSingleton<IJobHeartbeatService, JobHeartbeatService>();
builder.Services.AddSingleton<IMaintenanceState, MaintenanceStateCache>();
builder.Services.AddScoped<IOpportunityService, OpportunityService>();
builder.Services.AddScoped<IPeopleService, PeopleService>();
builder.Services.AddScoped<IOrganizationService, OrganizationService>();
builder.Services.AddScoped<ISourceService, SourceService>();
builder.Services.AddScoped<IActivityService, ActivityService>();
builder.Services.AddScoped<IActivityTypeService, ActivityTypeService>();
builder.Services.AddScoped<IDashboardService, DashboardService>();
builder.Services.AddScoped<ISalesStageService, SalesStageService>();
builder.Services.AddScoped<ITaskItineraryService, TaskItineraryService>();
builder.Services.AddScoped<IItineraryService, ItineraryService>();
builder.Services.AddScoped<ITaskRelationItineraryService, TaskRelationItineraryService>();
builder.Services.AddScoped<INotificationService, NotificationService>();
builder.Services.AddScoped<IActivityKpiService, ActivityKpiService>();
builder.Services.AddScoped<ITermsService, TermsService>();
builder.Services.AddScoped<ISupabaseStorageService, SupabaseStorageService>();
builder.Services.AddScoped<IOneSignalPushService, OneSignalPushService>();
builder.Services.AddHttpClient(); // used by ExpoPushService
builder.Services.AddScoped<IExpoPushService, ExpoPushService>();
builder.Services.AddScoped<IDevicePushTokenRepository, DevicePushTokenRepository>();

// Cross-project organization connections (CRM ↔ PDMS bridge).
// DataProtection encrypts outbound API keys at rest. Keys persist under the
// default ASP.NET Core DataProtection key ring (per-machine on Windows).
builder.Services.AddDataProtection();
builder.Services.AddScoped<MobileCRM.Repositories.IConnectionRepository, MobileCRM.Repositories.ConnectionRepository>();
builder.Services.AddScoped<MobileCRM.Services.Connections.IConnectionCrypto, MobileCRM.Services.Connections.ConnectionCrypto>();
builder.Services.AddScoped<MobileCRM.Services.Connections.IConnectionService, MobileCRM.Services.Connections.ConnectionService>();
builder.Services.AddScoped<MobileCRM.Services.Connections.IRemoteConnectionClient, MobileCRM.Services.Connections.RemoteConnectionClient>();
// Inventory snapshot (PDMS → CRM via /api/connections/ingest with kind=inventory.snapshot).
builder.Services.AddScoped<MobileCRM.Repositories.IInventoryRepository, MobileCRM.Repositories.InventoryRepository>();
builder.Services.AddScoped<MobileCRM.Services.Inventory.IInventoryService, MobileCRM.Services.Inventory.InventoryService>();

// Realty reservations (deal → reservation conversion, REALTY orgs only).
builder.Services.AddScoped<MobileCRM.Repositories.IReservationRepository, MobileCRM.Repositories.ReservationRepository>();
builder.Services.AddScoped<MobileCRM.Services.Reservations.IReservationService, MobileCRM.Services.Reservations.ReservationService>();

// General Trading ERP sales-order bridge (GENERAL orgs only). Talks to the ERP's
// Supabase project over HTTPS/PostgREST with a stored service_role key (encrypted
// via IConnectionCrypto). No pairing handshake. See Skills/generaltradingsalesorder.md.
builder.Services.AddHttpClient("TradingErp", client =>
{
    client.Timeout = TimeSpan.FromSeconds(30);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("MobileCRM-Trading/1.0");
});
builder.Services.AddScoped<MobileCRM.Services.Trading.ITradingErpService, MobileCRM.Services.Trading.TradingErpService>();
builder.Services.AddScoped<MobileCRM.Services.Trading.ITradingSoStatusService, MobileCRM.Services.Trading.TradingSoStatusService>();
// CRM contact ↔ ERP customer links — the source of truth for the SO customer (Skills/contactcustomerlink.md).
builder.Services.AddScoped<MobileCRM.Repositories.ITradingCustomerLinkRepository, MobileCRM.Repositories.TradingCustomerLinkRepository>();

// Meta (Facebook Page) integration — Messenger lead ingestion (Skills/meta.md).
// Reuses IConnectionCrypto (registered above) for token/app-secret encryption.
builder.Services.AddScoped<MobileCRM.Repositories.IMetaRepository, MobileCRM.Repositories.MetaRepository>();
builder.Services.AddScoped<MobileCRM.Services.Meta.IMetaService, MobileCRM.Services.Meta.MetaService>();
builder.Services.AddScoped<MobileCRM.Services.Meta.IMetaLeadService, MobileCRM.Services.Meta.MetaLeadService>();
// Graph-API conversation reader (pull path) + optional background poller.
// Reuses the idempotent IMetaLeadService pipeline. The poller is opt-in via
// Meta:Sync:Enabled; on-demand sync is always available on the controller.
builder.Services.AddScoped<MobileCRM.Services.Meta.IMetaGraphReader, MobileCRM.Services.Meta.MetaGraphReader>();
// Auto-reply bot (pull-based, opt-in via Meta:AutoReply:Enabled). Sends the
// lead-form prompt / FAQ answers / confirmation from inside the sync poll —
// no webhook. Stops on human takeover. See Skills/metaautoreply.md.
builder.Services.AddScoped<MobileCRM.Services.Meta.IMetaSendService, MobileCRM.Services.Meta.MetaSendService>();
builder.Services.AddScoped<MobileCRM.Services.Meta.IMetaAutoReplyService, MobileCRM.Services.Meta.MetaAutoReplyService>();
builder.Services.AddHttpClient("Meta", client =>
{
    client.Timeout = TimeSpan.FromSeconds(30);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("MobileCRM-Meta/1.0");
});
builder.Services.AddHostedService<MobileCRM.Services.Meta.MetaSyncBackgroundService>();
// Named HttpClient used by RemoteConnectionClient — tuned for short-lived
// cross-project calls (15s ceiling, no retries — we surface failures to the UI).
builder.Services.AddHttpClient("Connections", client =>
{
    client.Timeout = TimeSpan.FromSeconds(15);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("MobileCRM-Connections/1.0");
});

builder.Services.AddHttpClient("Anthropic");
builder.Services.AddScoped<IClaudeService, ClaudeService>();

// Google Chat deal notifications — DMs a deal's owner a link when the deal
// becomes theirs. No-ops until a bot service-account key is present + enabled
// (GoogleChat:* config). Self-service opt-in via /api/google-chat.
// See Skills/googlechatdealnotifications.md.
builder.Services.AddHttpClient("GoogleChat", client =>
{
    client.Timeout = TimeSpan.FromSeconds(15);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("MobileCRM-GoogleChat/1.0");
});
builder.Services.AddScoped<MobileCRM.Services.GoogleChat.IGoogleChatService, MobileCRM.Services.GoogleChat.GoogleChatService>();
// Incoming-webhook notifier (path ①, the chosen path): posts a new-lead card to
// a team space webhook when a Messenger lead is saved — no bot/service account.
// No-ops until GoogleChat:WebhookUrl is set. See Skills/googlechatdealnotifications.md.
builder.Services.AddScoped<MobileCRM.Services.GoogleChat.IGoogleChatWebhookNotifier, MobileCRM.Services.GoogleChat.GoogleChatWebhookNotifier>();

// Daily idle-lead digest: DMs each opted-in rep their stale open deals at
// IdleLeadDigest:HourUtc (default 02:00 UTC = 10:00 PHT) via the bot DM channel.
// No-ops until the Google Chat bot is enabled + IdleLeadDigest:Enabled=true.
builder.Services.AddScoped<IIdleLeadDigestService, IdleLeadDigestService>();
builder.Services.AddHostedService<IdleLeadDigestBackgroundService>();

// Daily new-contacts-&-deals digest: DMs each opted-in rep the leads created in
// the last NewLeadsDigest:LookbackHours at NewLeadsDigest:HourUtc (default 02:00
// UTC = 10:00 PHT) via the bot DM channel. No-ops until the Google Chat bot is
// enabled + NewLeadsDigest:Enabled=true.
builder.Services.AddScoped<INewLeadsDailyDigestService, NewLeadsDailyDigestService>();
builder.Services.AddHostedService<NewLeadsDailyDigestBackgroundService>();

// Gemini + Weekly Reports
builder.Services.AddHttpClient("Gemini");
builder.Services.AddScoped<IGeminiService, GeminiService>();
builder.Services.AddScoped<IWeeklyReportService, WeeklyReportService>();
builder.Services.AddHostedService<WeeklyReportBackgroundService>();

// Janitor for dead cross-project connections: deletes revoked/expired rows
// older than 7 days (configurable via ConnectionCleanup:RetentionDays).
// Pairs with the PDMS-side pg_cron job in migration
// 0016_pdms_connections_cleanup.
builder.Services.AddHostedService<MobileCRM.Services.Connections.ConnectionCleanupService>();

// Reads back the status of sales orders pushed to the General Trading ERP and
// notifies the deal owner when one is approved. NOTIFY ONLY — it never changes a
// deal to Won; a human confirms. OFF by default (TradingSoStatus:Enabled) until
// DataProtection persists its key ring. See TRADING_SO_STATUS_HANDOFF.md.
builder.Services.AddHostedService<MobileCRM.Services.Trading.TradingSoStatusBackgroundService>();

// JWT Authentication — DUAL ISSUER. The API accepts tokens from two
// identity providers simultaneously so production users keep working
// while Paylalo onboarding happens:
//   1. **Legacy MobileCRM**: HS256-signed by `JwtSettings:Key`, minted by
//      AuthController.Login. Claims include NameIdentifier/OrganizationId/
//      Role directly — ICurrentUser reads them without a DB lookup.
//   2. **Paylalo OAuth 2.1 / OIDC**: asymmetric (currently ES256 over P-256),
//      public keys at the JWKS endpoint; ConfigurationManager caches them
//      with on-demand refresh for signing-key rotation. Claims carry
//      `sub` (UUID) + `email`; ICurrentUser resolves OrganizationId/Role
//      from the CRM DB and auto-onboards Paylalo-only users.
// IssuerSigningKeyResolver routes by the incoming token's `iss` claim,
// so each token is validated with the right key material.
// See AUTH_HANDOFF.md.
var jwtSettings = builder.Configuration.GetSection("JwtSettings");
var legacyJwtSecret = jwtSettings["Key"]
    ?? throw new InvalidOperationException("JwtSettings:Key is required (legacy issuer).");
var legacyIssuer = jwtSettings["Issuer"] ?? "MobileCRM";
var legacyAudience = jwtSettings["Audience"] ?? "MobileCRMApp";
var legacySigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(legacyJwtSecret));

var paylaloSettings = builder.Configuration.GetSection("Paylalo");
var paylaloUrl = paylaloSettings["Url"]?.TrimEnd('/')
    ?? throw new InvalidOperationException("Paylalo:Url is required.");
var paylaloJwksPath = (paylaloSettings["JwksPath"] ?? "/auth/v1/.well-known/jwks.json").TrimStart('/');
var paylaloJwksUrl = $"{paylaloUrl}/{paylaloJwksPath}";
var paylaloClientId = paylaloSettings["ClientId"]
    ?? throw new InvalidOperationException("Paylalo:ClientId is required.");
var paylaloIssuer = $"{paylaloUrl}/auth/v1";

var paylaloJwksManager = new ConfigurationManager<JsonWebKeySet>(
    paylaloJwksUrl,
    new JsonWebKeySetRetriever(),
    new HttpDocumentRetriever { RequireHttps = true });

builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
})
.AddJwtBearer(options =>
{
    options.MapInboundClaims = false;
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidIssuers = new[] { legacyIssuer, paylaloIssuer },
        ValidateAudience = true,
        // Legacy AuthController.Login uses JwtSettings:Audience. Paylalo
        // OAuth 2.1 tokens carry aud=client_id; legacy /token endpoint
        // tokens use aud="authenticated". Accept all three.
        ValidAudiences = new[] { legacyAudience, paylaloClientId, "authenticated" },
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        // Pick the right key set based on the token's issuer.
        IssuerSigningKeyResolver = (token, securityToken, kid, parameters) =>
        {
            var iss = (securityToken as JwtSecurityToken)?.Issuer;

            if (iss == legacyIssuer)
            {
                return new[] { legacySigningKey };
            }

            if (iss == paylaloIssuer)
            {
                var jwks = paylaloJwksManager
                    .GetConfigurationAsync(CancellationToken.None)
                    .GetAwaiter().GetResult();
                var keys = jwks.GetSigningKeys();
                return string.IsNullOrEmpty(kid)
                    ? keys
                    : keys.Where(k => k.KeyId == kid);
            }

            return Enumerable.Empty<SecurityKey>();
        }
        // NameClaimType intentionally left default. Legacy tokens carry the
        // user id under ClaimTypes.NameIdentifier; Paylalo tokens carry it
        // under "sub". Controllers/services read whichever claim matches
        // the token's issuer — see CurrentUser.LoadAsync.
    };
});

builder.Services.AddHttpContextAccessor();

// Backs SessionInvalidationMiddleware's per-user disabled/cutoff lookup so the
// kill switch doesn't cost a DB round-trip on every authenticated request.
builder.Services.AddMemoryCache();

// CORS — allow React Native dev access
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAll", policy =>
    {
        policy.AllowAnyOrigin()
              .AllowAnyMethod()
              .AllowAnyHeader();
    });
});

var app = builder.Build();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

if (!app.Environment.IsDevelopment())
{
    app.UseHttpsRedirection();
}

// Auto-apply pending EF Core migrations on startup
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.Database.Migrate();

    // Loud warning if Supabase Storage isn't configured — otherwise every
    // attempt to upload activity attachments will fail with a 400 and the
    // bucket will sit empty.
    var storage = scope.ServiceProvider.GetRequiredService<ISupabaseStorageService>();
    if (!storage.IsConfigured)
    {
        var startupLogger = scope.ServiceProvider
            .GetRequiredService<ILoggerFactory>()
            .CreateLogger("Startup");
        var missing = string.Join(", ", storage.MissingConfigFields());
        startupLogger.LogWarning(
            "Supabase Storage is NOT configured. Missing appsettings.json value(s): {Missing}. Activity image uploads will return 400 until this is set.",
            missing);
    }

    // Seed default ActivityTypes (Message/Call/Meeting) for every org that
    // doesn't have any yet. Safe to run on each boot — SeedDefaultsAsync skips
    // existing rows.
    var activityTypeRepo = scope.ServiceProvider.GetRequiredService<IActivityTypeRepository>();
    var orgIds = db.Organizations.Select(o => o.Id).ToList();
    foreach (var orgId in orgIds)
    {
        // CreatedBy=0 is a sentinel meaning "system-seeded".
        await activityTypeRepo.SeedDefaultsAsync(orgId, createdBy: 0);
    }

    // Backfill: existing Activity rows with legacy Type but no ActivityTypeId
    // get linked to the matching seeded ActivityType (per-org).
    var legacyActivities = await db.Activities
        .Where(a => a.ActivityTypeId == null && a.Type != null && a.Type != "")
        .Join(db.Opportunities, a => a.OpportunityId, o => o.Id, (a, o) => new { Activity = a, o.OrganizationId })
        .ToListAsync();
    if (legacyActivities.Count > 0)
    {
        var typesByOrg = await db.ActivityTypes
            .ToDictionaryAsync(t => (t.OrganizationId, t.Name.ToLower()), t => t.Id);
        foreach (var pair in legacyActivities)
        {
            if (typesByOrg.TryGetValue((pair.OrganizationId, pair.Activity.Type.ToLower()), out var typeId))
            {
                pair.Activity.ActivityTypeId = typeId;
            }
        }
        await db.SaveChangesAsync();
    }

    // Bootstrap platform super admins from configuration. Runs every boot, so
    // it is idempotent and self-healing: if the account is created after this
    // deploy, the next restart promotes it. (Seeding inside the migration
    // instead would be a permanent no-op when the row doesn't exist yet.)
    //
    // GRANT-ONLY BY DESIGN. Removing an email from the list does not demote
    // anyone — revoke with a deliberate UPDATE. This keeps a config typo from
    // silently locking you out of your own admin space.
    var bootstrapEmails = builder.Configuration
        .GetSection("SuperAdmin:BootstrapEmails")
        .Get<string[]>() ?? Array.Empty<string>();
    var normalizedBootstrapEmails = bootstrapEmails
        .Where(e => !string.IsNullOrWhiteSpace(e))
        .Select(e => e.Trim().ToLowerInvariant())
        .ToList();
    if (normalizedBootstrapEmails.Count > 0)
    {
        var startupLogger = scope.ServiceProvider
            .GetRequiredService<ILoggerFactory>()
            .CreateLogger("Startup");

        var toPromote = await db.Users
            .Where(u => !u.IsSuperAdmin && normalizedBootstrapEmails.Contains(u.Email.ToLower()))
            .ToListAsync();

        foreach (var u in toPromote)
        {
            u.IsSuperAdmin = true;
            u.UpdatedAt = DateTime.UtcNow;
            startupLogger.LogInformation("Promoted {Email} to Super Admin (bootstrap).", u.Email);
        }

        if (toPromote.Count > 0)
        {
            await db.SaveChangesAsync();
        }

        // Flag configured emails that have no account yet — otherwise the
        // absence is silent and looks like the gate is broken.
        var existing = await db.Users
            .Where(u => normalizedBootstrapEmails.Contains(u.Email.ToLower()))
            .Select(u => u.Email.ToLower())
            .ToListAsync();
        foreach (var missing in normalizedBootstrapEmails.Except(existing))
        {
            startupLogger.LogWarning(
                "SuperAdmin:BootstrapEmails lists {Email}, but no user account exists with that email yet. " +
                "It will be promoted automatically on the next restart after the account is created.",
                missing);
        }
    }
}

app.UseCors("AllowAll");

// Global exception handler — ensures CORS headers are present even on 500 errors
app.UseExceptionHandler(errorApp =>
{
    errorApp.Run(async context =>
    {
        var exception = context.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>()?.Error;
        var logger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("GlobalExceptionHandler");
        logger.LogError(exception, "Unhandled exception on {Method} {Path}", context.Request.Method, context.Request.Path);

        // Flatten the inner-exception chain so the response message is the
        // bottom-most cause (the actual Postgres / DB error), not just the
        // generic EF "An error occurred while saving the entity changes."
        // wrapper. The full chain still goes to the dev-only `detail` field.
        var leaf = exception;
        while (leaf?.InnerException is not null) leaf = leaf.InnerException;

        // For optimistic-concurrency exceptions, list the offending entity
        // types so we can pinpoint which child table is the source.
        string? offendingEntities = null;
        if (exception is Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException dbcEx)
        {
            offendingEntities = string.Join(", ", dbcEx.Entries
                .Select(e => $"{e.Entity.GetType().Name}[{e.State}]"));
        }

        context.Response.StatusCode = 500;
        context.Response.ContentType = "application/json";
        var body = app.Environment.IsDevelopment()
            ? new
              {
                  message = leaf?.Message ?? exception?.Message,
                  outerMessage = exception?.Message,
                  innerType = leaf?.GetType().FullName,
                  offendingEntities,
                  detail = exception?.ToString(),
              }
            : (object)new { message = "An unexpected error occurred." };
        await context.Response.WriteAsync(System.Text.Json.JsonSerializer.Serialize(body));
    });
});

app.UseAuthentication();

// Kill switch for disabled/suspended accounts. Must sit after
// UseAuthentication (needs the principal) and before UseAuthorization so a
// suspended caller never reaches an authorized endpoint. Closes the gap where
// a legacy-issued JWT stayed valid for its full 7-day lifetime after the
// account was disabled.
app.UseMiddleware<SessionInvalidationMiddleware>();

app.UseAuthorization();

// Resolve the local CRM user (load OrganizationId/Role from DB) once per
// authenticated request. With this, controllers can read ICurrentUser
// synchronously without each one calling LoadAsync. Unauthenticated requests
// (e.g. /api/auth/*) short-circuit immediately.
app.Use(async (context, next) =>
{
    if (context.User.Identity?.IsAuthenticated == true)
    {
        var currentUser = context.RequestServices.GetRequiredService<ICurrentUser>();
        await currentUser.LoadAsync(context.RequestAborted);
    }
    await next();
});

app.MapControllers();

app.Run();
