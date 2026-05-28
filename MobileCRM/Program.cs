using System.IdentityModel.Tokens.Jwt;
using System.Text;
using FirebaseAdmin;
using Google.Apis.Auth.OAuth2;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Tokens;
using MobileCRM.Data;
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
    options.UseNpgsql(connectionString,
        npgsqlOptions => npgsqlOptions.EnableRetryOnFailure()));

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
builder.Services.AddHttpClient("Anthropic");
builder.Services.AddScoped<IClaudeService, ClaudeService>();

// Gemini + Weekly Reports
builder.Services.AddHttpClient("Gemini");
builder.Services.AddScoped<IGeminiService, GeminiService>();
builder.Services.AddScoped<IWeeklyReportService, WeeklyReportService>();
builder.Services.AddHostedService<WeeklyReportBackgroundService>();

// Auto-reassign overdue prospects to top seller
builder.Services.AddHostedService<ProspectAutoReassignService>();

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

        context.Response.StatusCode = 500;
        context.Response.ContentType = "application/json";
        var body = app.Environment.IsDevelopment()
            ? new { message = exception?.Message, detail = exception?.ToString() }
            : (object)new { message = "An unexpected error occurred." };
        await context.Response.WriteAsync(System.Text.Json.JsonSerializer.Serialize(body));
    });
});

app.UseAuthentication();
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
