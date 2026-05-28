# MobileCRM API

A multi-tenant, AI-powered CRM (Customer Relationship Management) REST API built for mobile sales teams. It enables organizations to manage contacts, track sales opportunities through customizable pipelines, log activities, plan itineraries, and leverage AI-driven insights — all scoped per organization with role-based access control.

---

## Table of Contents

- [Tech Stack](#tech-stack)
- [Architecture Overview](#architecture-overview)
- [Project Structure](#project-structure)
- [Entity Framework Core Deep Dive](#entity-framework-core-deep-dive)
- [LINQ Query Patterns](#linq-query-patterns)
- [Authentication & Authorization Deep Dive](#authentication--authorization-deep-dive)
- [Database Schema & Relationships](#database-schema--relationships)
- [API Endpoints](#api-endpoints)
- [Key Design Patterns](#key-design-patterns)
- [AI Integration (Claude API)](#ai-integration-claude-api)
- [Email Service](#email-service)
- [Error Handling Strategy](#error-handling-strategy)
- [How to Run](#how-to-run)
- [Interview Quick Reference](#interview-quick-reference)

---

## Tech Stack

| Layer              | Technology                                      |
|--------------------|------------------------------------------------|
| **Framework**      | ASP.NET Core Web API (.NET 6.0)                |
| **Language**       | C# (with nullable reference types)             |
| **Database**       | Microsoft SQL Server (SQL Express)             |
| **ORM**            | Entity Framework Core 6.0 (Code-First)         |
| **Authentication** | JWT Bearer Tokens (HS256)                      |
| **Password Hashing** | BCrypt (via BCrypt.Net-Next v4.0.3)         |
| **Email**          | MailKit v4.15.1 (Gmail SMTP with TLS)          |
| **AI**             | Anthropic Claude API (claude-sonnet-4-6)   |
| **API Docs**       | Swagger / Swashbuckle v6.5.0                   |
| **Architecture**   | Layered (Controller → Service → Repository → Data) |

---

## Architecture Overview

```
┌─────────────────────────────────────────────────────────┐
│                     Client (React Native)               │
└──────────────────────────┬──────────────────────────────┘
                           │ HTTP + JWT Bearer Token
┌──────────────────────────▼──────────────────────────────┐
│                    ASP.NET Core Pipeline                 │
│  CORS → Authentication → Authorization → Routing        │
└──────────────────────────┬──────────────────────────────┘
                           │
┌──────────────────────────▼──────────────────────────────┐
│                     Controllers (13)                    │
│  Validate input, extract claims, return HTTP responses  │
└──────────────────────────┬──────────────────────────────┘
                           │
┌──────────────────────────▼──────────────────────────────┐
│                     Services (11)                       │
│  Business logic, validation, orchestration              │
│  (AuthService, ClaudeService, DashboardService, etc.)   │
└──────────────────────────┬──────────────────────────────┘
                           │
┌──────────────────────────▼──────────────────────────────┐
│                    Repositories (9)                     │
│  Data access, EF Core queries, pagination               │
└──────────────────────────┬──────────────────────────────┘
                           │
┌──────────────────────────▼──────────────────────────────┐
│               AppDbContext (EF Core)                    │
│  Entity configuration, relationships, indexes           │
└──────────────────────────┬──────────────────────────────┘
                           │
┌──────────────────────────▼──────────────────────────────┐
│               SQL Server Database                       │
│  MobileCRM_Dev (12 tables, 40+ migrations)              │
└─────────────────────────────────────────────────────────┘
```

**Data Flow:**
1. Client sends HTTP request with JWT token in `Authorization: Bearer <token>` header.
2. ASP.NET middleware validates the token and extracts claims (UserId, OrganizationId, Role).
3. Custom filters (`[RequireOrganization]`, `[RequireAdmin]`) enforce access rules.
4. Controller delegates to a service, passing user context (userId, orgId).
5. Service applies business logic and calls the repository.
6. Repository executes EF Core queries filtered by OrganizationId (multi-tenancy).
7. Response DTO is returned to the client.

---

## Project Structure

```
MobileCRM/
├── Controllers/          # 13 API controllers (HTTP routing & response)
│   ├── AuthController.cs
│   ├── OrganizationsController.cs
│   ├── PeopleController.cs
│   ├── OpportunitiesController.cs
│   ├── ActivitiesController.cs
│   ├── SourcesController.cs
│   ├── SalesStagesController.cs
│   ├── ItinerariesController.cs
│   ├── TaskItinerariesController.cs
│   ├── TaskRelationItinerariesController.cs
│   ├── DashboardController.cs
│   ├── ClaudeInsightsController.cs
│   └── AdminController.cs
│
├── Services/             # Business logic layer (interfaces + implementations)
│   ├── IAuthService.cs / AuthService.cs
│   ├── IEmailService.cs / EmailService.cs
│   ├── IClaudeService.cs / ClaudeService.cs
│   ├── IDashboardService.cs / DashboardService.cs
│   ├── IPersonService.cs / PersonService.cs
│   ├── IOpportunityService.cs / OpportunityService.cs
│   └── ... (Sources, SalesStages, Itineraries, Tasks, etc.)
│
├── Repositories/         # Data access layer (interfaces + implementations)
│   ├── IPersonRepository.cs / PersonRepository.cs
│   ├── IOpportunityRepository.cs / OpportunityRepository.cs
│   └── ... (Activities, Sources, SalesStages, etc.)
│
├── Models/               # Domain entities (EF Core models)
│   ├── User.cs
│   ├── Organization.cs
│   ├── OrganizationMember.cs
│   ├── Person.cs
│   ├── Opportunity.cs
│   ├── Activity.cs
│   ├── Source.cs
│   ├── SalesStage.cs
│   ├── Itinerary.cs
│   ├── Task_Itinerary.cs
│   ├── TaskRelationItinerary.cs
│   └── ProspectReassignmentHistory.cs
│
├── DTOs/                 # Data Transfer Objects (request/response models)
│   ├── Auth/             # RegisterRequest, LoginRequest, AuthResponse
│   ├── People/           # CreatePersonRequest, PersonResponse
│   ├── Opportunities/    # CreateOpportunityRequest, ChangeStatusRequest
│   ├── Dashboard/        # DashboardSummaryResponse, MyDataResponse
│   └── ...
│
├── Data/
│   └── AppDbContext.cs   # EF Core DbContext with Fluent API configuration
│
├── Filters/              # Custom authorization attributes
│   ├── RequireOrganizationAttribute.cs
│   └── RequireAdminAttribute.cs
│
├── Migrations/           # 40+ EF Core migration files (code-first)
├── Program.cs            # Application entry point, DI, middleware pipeline
├── appsettings.json      # Configuration (DB, JWT, SMTP, Anthropic)
└── MobileCRM.csproj      # Project file & NuGet dependencies
```

---

## Entity Framework Core Deep Dive

Entity Framework Core (EF Core) is an **ORM (Object-Relational Mapper)** — it lets you work with your SQL Server database using C# classes and LINQ instead of writing raw SQL. This project uses EF Core 6.0 with the **Code-First** approach, meaning the C# models define the database structure, and EF Core generates the SQL tables and migrations automatically.

### What Is Code-First?

Instead of designing tables in SQL Server Management Studio and then writing C# classes to match, Code-First works the other way around:

1. You write a C# class (called an **entity**):
```csharp
public class Person
{
    public Guid Id { get; set; }
    public string FirstName { get; set; }
    public string Email { get; set; }
    public int OrganizationId { get; set; }
    public Organization Organization { get; set; }  // Navigation property
}
```
2. EF Core reads this class and creates a `Persons` table in SQL Server with matching columns.
3. When you change the class (add a property, rename something), you run `dotnet ef migrations add <name>` and EF Core generates a **migration** — a C# file that describes the database change. This project has **40+ migrations**, meaning the database schema has evolved over 40 incremental changes.

### The DbContext — Your Gateway to the Database

`AppDbContext` (in `Data/AppDbContext.cs`) is the central class that connects your C# code to the database. It inherits from `DbContext` and defines **DbSets** — each DbSet represents a table:

```csharp
public class AppDbContext : DbContext
{
    public DbSet<User> Users { get; set; }
    public DbSet<Organization> Organizations { get; set; }
    public DbSet<Person> Persons { get; set; }
    public DbSet<Opportunity> Opportunities { get; set; }
    public DbSet<Activity> Activities { get; set; }
    // ... 12 DbSets total, one per table
}
```

When you write `_context.Persons`, you're talking to the `Persons` table. EF Core translates your C# code into SQL queries behind the scenes.

### Fluent API Configuration

EF Core needs to know how tables relate to each other, what constraints to enforce, and how to index data. This project uses the **Fluent API** inside `OnModelCreating()` to configure all of this:

**1. Relationships (Foreign Keys):**
```csharp
// A Person belongs to an Organization (many-to-one)
modelBuilder.Entity<Person>()
    .HasOne(p => p.Organization)
    .WithMany()
    .HasForeignKey(p => p.OrganizationId)
    .OnDelete(DeleteBehavior.Restrict);  // Don't delete a person if the org is deleted

// An Opportunity has many Activities (one-to-many, cascade delete)
modelBuilder.Entity<Activity>()
    .HasOne(a => a.Opportunity)
    .WithMany(o => o.Activities)
    .HasForeignKey(a => a.OpportunityId)
    .OnDelete(DeleteBehavior.Cascade);  // Delete activities when opportunity is deleted
```

**Delete Behaviors Explained:**
| Behavior | What Happens | Used For |
|----------|-------------|----------|
| `Cascade` | Deleting the parent automatically deletes all children | Activities when an Opportunity is deleted |
| `Restrict` | Prevents deleting the parent if children exist | Persons/Opportunities tied to an Organization |
| `SetNull` | Sets the foreign key to NULL when parent is deleted | Opportunity's SalesStage or Person reference |

**2. Indexes (For Query Performance):**
```csharp
// Composite index — speeds up queries that filter by org + status + date
modelBuilder.Entity<Opportunity>()
    .HasIndex(o => new { o.OrganizationId, o.Status, o.CreatedAtUtc });

// Unique index — prevents duplicate emails
modelBuilder.Entity<User>()
    .HasIndex(u => u.Email)
    .IsUnique();

// Composite unique — one membership per user per org
modelBuilder.Entity<OrganizationMember>()
    .HasIndex(m => new { m.UserId, m.OrganizationId })
    .IsUnique();
```

**Why Indexes Matter:** Without the composite index on `(OrganizationId, Status, CreatedAtUtc)`, the dashboard query that filters opportunities by org and status would scan every row in the table. With the index, SQL Server jumps directly to the relevant rows — turning a slow query into a fast one.

**3. Precision for Money:**
```csharp
modelBuilder.Entity<Opportunity>()
    .Property(o => o.Amount)
    .HasPrecision(18, 2);  // 18 digits total, 2 after decimal → $1,234,567,890,123,456.78
```

### How EF Core Connects to SQL Server

In `Program.cs`, the DbContext is registered with the connection string and retry logic:
```csharp
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlServer(connectionString,
        sqlOptions => sqlOptions.EnableRetryOnFailure()));
```

`EnableRetryOnFailure()` means if the database connection drops momentarily (network blip, SQL Server restarting), EF Core automatically retries instead of crashing.

### Scoped Lifetime

`AddDbContext` registers the context as **Scoped** — one instance per HTTP request. This means every repository and service in the same request shares the same database connection and transaction context. When the request ends, the context is disposed and the connection is returned to the pool.

---

## LINQ Query Patterns

LINQ (Language-Integrated Query) lets you write database queries using C# syntax instead of SQL. EF Core translates LINQ into optimized SQL at runtime. Here are all the LINQ patterns used in this project, explained simply.

### Filtering with `.Where()`

Every query in this project starts by filtering to the current organization — this is how multi-tenancy works:

```csharp
// SQL equivalent: SELECT * FROM Persons WHERE OrganizationId = @orgId
var contacts = _context.Persons
    .Where(p => p.OrganizationId == organizationId);
```

Filters can be chained and built conditionally:
```csharp
var query = _context.Persons
    .Where(p => p.OrganizationId == organizationId);

// Only add this filter if an owner was specified
if (ownerUserId.HasValue)
    query = query.Where(p => p.OwnerUserId == ownerUserId.Value);

// Only add search if a search term was provided
if (!string.IsNullOrWhiteSpace(search))
{
    var term = search.ToLower();
    query = query.Where(p =>
        p.FirstName.ToLower().Contains(term) ||
        p.LastName.ToLower().Contains(term) ||
        p.Email.ToLower().Contains(term));
}
```

**Key Concept — Deferred Execution:** The query doesn't hit the database until you call `.ToListAsync()`, `.CountAsync()`, or `.FirstOrDefaultAsync()`. This means you can build up the query piece by piece, and EF Core combines it all into a single SQL statement.

### Pagination with `.Skip()` and `.Take()`

Every list endpoint supports pagination. Here's the pattern used throughout the repositories:

```csharp
// Step 1: Count total matching records (for "Page X of Y" UI)
var totalCount = await query.CountAsync();

// Step 2: Get just the current page of results
var items = await query
    .OrderByDescending(p => p.CreatedAtUtc)   // Newest first
    .Skip((page - 1) * pageSize)               // Skip previous pages
    .Take(pageSize)                             // Take only this page
    .ToListAsync();

// Example: page=3, pageSize=10 → Skip(20).Take(10) → rows 21-30
```

### Eager Loading with `.Include()` and `.ThenInclude()`

By default, EF Core only loads the entity you ask for — not its related entities. `.Include()` tells EF Core to JOIN related tables:

```csharp
// Load a person AND their Source in one query (SQL JOIN)
var person = await _context.Persons
    .Include(p => p.Source)        // JOIN Sources table
    .FirstOrDefaultAsync(p => p.Id == id);

// Two levels deep: User → OrganizationMemberships → Organization
var user = await _context.Users
    .Include(u => u.OrganizationMemberships)       // JOIN OrganizationMembers
        .ThenInclude(m => m.Organization)           // THEN JOIN Organizations
    .FirstOrDefaultAsync(u => u.Id == userId);

// Multiple includes on same entity
var opportunity = await _context.Opportunities
    .Include(o => o.Person)           // JOIN Persons
    .Include(o => o.SalesStageNav)    // JOIN SalesStages
    .Include(o => o.Activities)       // JOIN Activities
    .FirstOrDefaultAsync(o => o.Id == id);
```

**Without `.Include()`**, accessing `person.Source` would be `null` even if the person has a source in the database. This is a common EF Core gotcha.

### Aggregations: `.Count()`, `.Sum()`, `.Max()`

Used heavily in the Dashboard for KPI calculations:

```csharp
// Count open opportunities for a user
var openDeals = await _context.Opportunities
    .CountAsync(o => o.OrganizationId == orgId && o.OwnerUserId == userId && o.Status == "Open");

// Sum the dollar value of all open deals
var pipelineValue = await _context.Opportunities
    .Where(o => o.OrganizationId == orgId && o.Status == "Open")
    .SumAsync(o => o.Amount);

// Get the highest display order in sales stages
var maxOrder = await _context.SalesStages
    .Where(s => s.OrganizationId == orgId)
    .MaxAsync(s => s.DisplayOrder);
```

### Grouping with `.GroupBy()`

Used in the Dashboard to break down data by status or by user:

```csharp
// "How many opportunities in each status, and what's their total value?"
var byStatus = await _context.Opportunities
    .Where(o => o.OrganizationId == orgId)
    .GroupBy(o => o.Status)                    // Group by Open/Won/Lost
    .Select(g => new StatusBreakdown
    {
        Status = g.Key,                        // "Open", "Won", or "Lost"
        Count = g.Count(),                     // How many in this group
        TotalAmount = g.Sum(o => o.Amount)     // Total dollar value
    })
    .ToListAsync();

// "For each sales rep, how many deals do they have and what's the value?"
var prospectsByUser = await _context.Opportunities
    .Where(o => o.OrganizationId == orgId)
    .GroupBy(o => o.OwnerUserId)
    .Select(g => new
    {
        UserId = g.Key,
        Count = g.Count(),
        PipelineValue = g.Sum(o => o.Amount),
        WonValue = g.Where(o => o.Status == "Won").Sum(o => o.Amount)
    })
    .ToListAsync();
```

### Existence Checks with `.AnyAsync()`

Used to check if something exists without loading the entire record:

```csharp
// Does this email already exist? (registration check)
if (await _context.Users.AnyAsync(u => u.Email == request.Email))
    throw new InvalidOperationException("User already exists");

// Is this user a member of the organization?
var isMember = await _context.OrganizationMembers
    .AnyAsync(m => m.UserId == userId && m.OrganizationId == orgId);

// Check for duplicate source name (excluding current record during update)
var exists = await _context.Sources
    .Where(s => s.OrganizationId == orgId && s.Name.ToLower() == name.ToLower())
    .Where(s => s.Id != excludeId)   // Exclude the record being updated
    .AnyAsync();
```

### Projection with `.Select()`

Instead of loading entire entities, `.Select()` loads only the columns you need:

```csharp
// Only fetch Id and Name — not the entire User row
var userNames = await _context.Users
    .Where(u => ids.Contains(u.Id))
    .Select(u => new { u.Id, Name = u.FirstName + " " + u.LastName })
    .ToListAsync();

// Transform into a dictionary for fast lookup
var nameMap = userNames.ToDictionary(u => u.Id, u => u.Name);
```

### Single Record Lookups

```csharp
// FindAsync — fastest way to look up by primary key (uses identity cache)
var user = await _context.Users.FindAsync(userId);

// FirstOrDefaultAsync — when you need to filter by non-PK columns
var org = await _context.Organizations
    .FirstOrDefaultAsync(o => o.InviteCode == inviteCode);

// With multiple conditions
var itinerary = await _context.Itineraries
    .FirstOrDefaultAsync(i => i.Id == id
        && i.OrganizationId == orgId
        && i.OwnerUserId == userId);
```

### Sorting with `.OrderBy()` / `.OrderByDescending()`

```csharp
// Single sort — newest first
.OrderByDescending(p => p.CreatedAtUtc)

// Multi-level sort — by display order, then alphabetically
.OrderBy(s => s.DisplayOrder).ThenBy(s => s.Name)
```

### LINQ Method Summary

| Method | SQL Equivalent | Used For |
|--------|---------------|----------|
| `.Where()` | `WHERE` | Filtering rows |
| `.Select()` | `SELECT col1, col2` | Choosing specific columns |
| `.Include()` | `JOIN` | Loading related entities |
| `.OrderBy()` / `.OrderByDescending()` | `ORDER BY` | Sorting results |
| `.Skip(n).Take(m)` | `OFFSET n ROWS FETCH NEXT m` | Pagination |
| `.CountAsync()` | `COUNT(*)` | Counting rows |
| `.SumAsync()` | `SUM(column)` | Totaling values |
| `.MaxAsync()` | `MAX(column)` | Finding highest value |
| `.AnyAsync()` | `EXISTS(...)` | Checking if rows exist |
| `.GroupBy()` | `GROUP BY` | Aggregating by category |
| `.FirstOrDefaultAsync()` | `SELECT TOP 1` | Getting a single record |
| `.FindAsync()` | `SELECT WHERE PK = @id` | Primary key lookup (cached) |
| `.ToListAsync()` | Executes the query | Materializing results |
| `.ToDictionary()` | (In-memory) | Converting to key-value pairs |

---

## Authentication & Authorization Deep Dive

This project implements a complete authentication system from scratch using JWT (JSON Web Tokens) and BCrypt password hashing — no third-party identity providers like Auth0 or Firebase Auth.

### How JWT Authentication Works (Step by Step)

**JWT (JSON Web Token)** is a compact, URL-safe token format that encodes user information. Think of it as a digital ID card that the server issues and the client presents with every request.

**The Full Flow:**

```
┌──────────┐                          ┌──────────────┐                    ┌────────────┐
│  Client   │                          │  ASP.NET API  │                    │  SQL Server │
│(React Native)│                       │               │                    │             │
└─────┬─────┘                          └──────┬───────┘                    └──────┬──────┘
      │                                        │                                   │
      │  1. POST /api/auth/login               │                                   │
      │    { email, password }                  │                                   │
      │ ──────────────────────────────────────> │                                   │
      │                                        │  2. Find user by email             │
      │                                        │ ────────────────────────────────> │
      │                                        │  3. User record returned           │
      │                                        │ <──────────────────────────────── │
      │                                        │                                   │
      │                                        │  4. BCrypt.Verify(password, hash)  │
      │                                        │     ✓ Password matches             │
      │                                        │                                   │
      │                                        │  5. Build JWT with claims:         │
      │                                        │     UserId=42                      │
      │                                        │     OrganizationId=7               │
      │                                        │     Role=Admin                     │
      │                                        │     Email, FirstName, LastName     │
      │                                        │                                   │
      │  6. Response: { token, user }          │                                   │
      │ <────────────────────────────────────── │                                   │
      │                                        │                                   │
      │  7. GET /api/people                    │                                   │
      │     Header: Authorization: Bearer <token>                                  │
      │ ──────────────────────────────────────> │                                   │
      │                                        │  8. Middleware validates token:     │
      │                                        │     - Signature valid? ✓           │
      │                                        │     - Not expired? ✓              │
      │                                        │     - Issuer matches? ✓           │
      │                                        │                                   │
      │                                        │  9. Extract claims → UserId=42,    │
      │                                        │     OrgId=7, Role=Admin            │
      │                                        │                                   │
      │                                        │  10. Query: WHERE OrgId = 7        │
      │                                        │ ────────────────────────────────> │
      │  11. Response: { items: [...] }        │                                   │
      │ <────────────────────────────────────── │                                   │
```

### Password Security with BCrypt

Passwords are **never stored as plain text**. Here's what happens:

**During Registration:**
```csharp
// BCrypt generates a random salt and hashes the password
// "MyPassword123" → "$2a$10$N9qo8uLOickgx2ZMRZoMy..." (60 chars, irreversible)
user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.Password);
```

**During Login:**
```csharp
// BCrypt extracts the salt from the stored hash and re-hashes the input
// Then compares the two hashes — never compares plain text
if (!BCrypt.Net.BCrypt.Verify(request.Password, user.PasswordHash))
    throw new UnauthorizedAccessException("Invalid credentials");
```

**Why BCrypt?**
- It's **slow on purpose** — 10 rounds of hashing means a brute-force attacker can only try ~1,000 passwords/second instead of billions
- Each password gets a **unique random salt**, so two users with the same password have different hashes
- The salt is embedded in the hash string itself, so no separate salt column is needed

### JWT Token Structure

A JWT has three parts separated by dots: `header.payload.signature`

```
eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiI0MiIsIm9yZyI6IjciLCJyb2xlIjoiQWRtaW4ifQ.abc123signature
│                     │ │                                                          │ │              │
└── Header ───────────┘ └── Payload (claims) ──────────────────────────────────────┘ └── Signature ─┘
```

**How this project builds the token (`AuthService.GenerateJwtToken`):**

```csharp
var claims = new[]
{
    new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),   // Who is this user?
    new Claim("OrganizationId", orgId.ToString()),               // Which org are they in?
    new Claim("Role", membership?.Role ?? "Member"),             // What's their role?
    new Claim(ClaimTypes.Email, user.Email),                     // Their email
    new Claim(ClaimTypes.GivenName, user.FirstName),             // First name
    new Claim(ClaimTypes.Surname, user.LastName),                // Last name
};

var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey));
var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

var token = new JwtSecurityToken(
    issuer: "MobileCRM",
    audience: "MobileCRMApp",
    claims: claims,
    expires: DateTime.UtcNow.AddMinutes(10080),  // 7 days
    signingCredentials: creds
);
```

**Claims Explained Simply:** Claims are key-value pairs baked into the token. When any controller needs to know "who is making this request?", it reads claims from the token — no database query needed. This is why JWT is stateless and fast.

### How the ASP.NET Middleware Validates Tokens

In `Program.cs`, the JWT middleware is configured to check every incoming request:

```csharp
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,           // Token must say "MobileCRM"
            ValidateAudience = true,         // Token must say "MobileCRMApp"
            ValidateLifetime = true,         // Token must not be expired
            ValidateIssuerSigningKey = true,  // Signature must match our secret key
            ValidIssuer = "MobileCRM",
            ValidAudience = "MobileCRMApp",
            IssuerSigningKey = new SymmetricSecurityKey(keyBytes)
        };
    });
```

**What happens on every request:**
1. Middleware extracts the token from `Authorization: Bearer <token>` header
2. Decodes the header and payload (base64)
3. Re-computes the signature using the server's secret key
4. If the signature matches and the token isn't expired → request is authenticated
5. Claims are attached to `HttpContext.User` so controllers can read them

### Three Layers of Authorization

This project has three levels of access control, each building on the previous:

**Layer 1: `[Authorize]` — Are you logged in?**
```csharp
[Authorize]  // Built-in ASP.NET attribute
[HttpGet("me")]
public async Task<IActionResult> GetMe()
{
    // Only reaches here if the JWT is valid
    var userId = int.Parse(User.FindFirst(ClaimTypes.NameIdentifier)!.Value);
    // ...
}
```

**Layer 2: `[RequireOrganization]` — Are you in an organization?**
```csharp
// Custom filter that reads the OrganizationId claim from the JWT
public class RequireOrganizationAttribute : ActionFilterAttribute
{
    public override void OnActionExecuting(ActionExecutingContext context)
    {
        var orgClaim = context.HttpContext.User.FindFirst("OrganizationId");
        if (orgClaim == null || orgClaim.Value == "0")
        {
            context.Result = new ObjectResult(new { message = "Organization required" })
                { StatusCode = 403 };  // Forbidden
        }
    }
}
```
Users who just registered but haven't created/joined an org yet have `OrganizationId = 0` in their token. This filter blocks them from accessing CRM data until they join an organization.

**Layer 3: `[RequireAdmin]` — Are you an admin?**
```csharp
// Custom filter that reads the Role claim from the JWT
public class RequireAdminAttribute : ActionFilterAttribute
{
    public override void OnActionExecuting(ActionExecutingContext context)
    {
        var roleClaim = context.HttpContext.User.FindFirst("Role");
        if (roleClaim?.Value != "Admin")
        {
            context.Result = new ObjectResult(new { message = "Admin access required" })
                { StatusCode = 403 };
        }
    }
}
```

**How they stack in controllers:**
```csharp
[Authorize]                    // Layer 1: Must be logged in
[RequireOrganization]          // Layer 2: Must be in an org
[ApiController]
public class PeopleController : ControllerBase { ... }

[Authorize]
[RequireOrganization]
[RequireAdmin]                 // Layer 3: Must also be Admin
[ApiController]
public class AdminController : ControllerBase { ... }
```

### Password Reset Flow

```
1. User clicks "Forgot Password"
2. POST /api/auth/forgot-password { email: "user@example.com" }
3. Server generates 6-digit code: Random.Shared.Next(100000, 999999) → "847293"
4. Server stores code + expiry (15 min) on the User record
5. Server sends HTML email via MailKit/Gmail SMTP with the code
6. User enters code in app
7. POST /api/auth/reset-password { email, code: "847293", newPassword: "..." }
8. Server verifies: code matches AND DateTime.UtcNow < expiry
9. Server hashes new password with BCrypt, clears the reset code
10. User can now log in with new password
```

**Security Detail:** If the email doesn't exist, the server returns success anyway (silent failure). This prevents attackers from discovering which emails are registered — a common security best practice.

### Multi-Tenancy Through JWT Claims

The `OrganizationId` claim in the JWT is what makes multi-tenancy work without any extra database lookups:

```
User A (OrgId=7) → GET /api/people → Repository: WHERE OrganizationId = 7 → Sees only Org 7's contacts
User B (OrgId=12) → GET /api/people → Repository: WHERE OrganizationId = 12 → Sees only Org 12's contacts
```

**When the OrganizationId changes** (user creates or joins an org), a **new JWT is issued** with the updated claim. The old token still works but shows `OrganizationId = 0`, so `[RequireOrganization]` blocks access until the client switches to the new token.

---

## Authentication & Authorization

### JWT Token Flow

```
1. User registers    →  POST /api/auth/register  →  Returns JWT + UserDto
2. User logs in      →  POST /api/auth/login     →  Returns JWT + UserDto
3. Authenticated req →  Authorization: Bearer <token>
4. Token decoded     →  Claims: UserId, OrganizationId, Role, Email, Name
```

### Token Details
- **Algorithm:** HMAC-SHA256 (HS256)
- **Expiry:** 7 days (10,080 minutes)
- **Issuer:** `MobileCRM`
- **Audience:** `MobileCRMApp`

### Claims Embedded in JWT
| Claim                  | Purpose                                    |
|------------------------|--------------------------------------------|
| `NameIdentifier`       | User ID (primary key)                      |
| `OrganizationId`       | Current org (0 if not in an org)           |
| `Role`                 | Admin / CoAdmin / Member                   |
| `Email`                | User email                                 |
| `GivenName`            | First name                                 |
| `Surname`              | Last name                                  |

### Authorization Levels

| Attribute                 | Who Can Access                         | HTTP Code on Failure |
|---------------------------|----------------------------------------|----------------------|
| `[Authorize]`             | Any authenticated user                 | 401 Unauthorized     |
| `[RequireOrganization]`   | User with OrganizationId != 0          | 403 Forbidden        |
| `[RequireAdmin]`          | User with Role == "Admin"              | 403 Forbidden        |

### Password Security
- **Hashing:** BCrypt with default cost factor (10 rounds)
- **Password Reset:** 6-digit code sent via email, 15-minute expiry window
- **Change Password:** Requires current password verification

### Multi-Tenancy
- Every data query is filtered by `OrganizationId` at the repository level
- Users join an organization by creating one or using an 8-character invite code
- A new JWT is issued when a user creates/joins an organization (now includes OrgId claim)

---

## Database Schema & Relationships

### Entity Relationship Diagram

```
┌──────────┐     ┌─────────────────────┐     ┌──────────────┐
│   User   │────<│ OrganizationMember  │>────│ Organization │
│  (int PK)│     │ (Role: Admin/       │     │  (int PK)    │
│          │     │  CoAdmin/Member)    │     │  InviteCode  │
└────┬─────┘     └─────────────────────┘     └──────────────┘
     │OwnerUserId
     │
     ├──────────────────────┐
     ▼                      ▼
┌──────────┐         ┌──────────────┐         ┌──────────┐
│  Person  │────────>│ Opportunity  │────────>│  Source   │
│(GUID PK) │ PersonId│  (GUID PK)  │SourceId │ (int PK) │
│          │         │  Amount,     │         └──────────┘
│          │         │  Rating,     │
│          │         │  Status      │────────>┌────────────┐
│          │         └──────┬───────┘SalesStage│ SalesStage │
│          │                │        Id       │  (int PK)  │
└──────────┘                │                 │DisplayOrder│
                            │                 └────────────┘
                            │OpportunityId
                            ▼
                     ┌──────────────┐
                     │   Activity   │
                     │   (int PK)   │
                     │ Type: Call/  │
                     │ Message/     │
                     │ Meeting      │
                     └──────────────┘

┌──────────────┐     ┌────────────────────────┐     ┌─────────────────┐
│  Itinerary   │────<│ TaskRelationItinerary  │>────│ Task_Itinerary  │
│  (GUID PK)   │     │      (GUID PK)         │     │    (int PK)     │
│  Status:     │     │  (M:N Junction Table)  │     │  Priority:      │
│  Planned/    │     └────────────────────────┘     │  low/medium/    │
│  Ongoing/    │                                     │  high/urgent    │
│  Completed/  │                                     │  Status:        │
│  Cancelled   │                                     │  Pending/       │
└──────────────┘                                     │  Completed      │
                                                     └─────────────────┘

┌────────────────────────────────┐
│ ProspectReassignmentHistory    │
│ (int PK)                       │
│ OpportunityId, FromUser,       │
│ ToUser, ReassignedBy, Reason   │
│ (Audit trail for admin)        │
└────────────────────────────────┘
```

### ID Strategy
- **GUID:** Person, Opportunity, Itinerary, TaskRelationItinerary (externally referenced entities)
- **Int (auto-increment):** User, Organization, Activity, Source, SalesStage, Task_Itinerary (internal entities)
- **Decimal(18,2):** Opportunity.Amount (currency precision)

---

## API Endpoints

### Auth (`/api/auth`)
| Method | Endpoint              | Auth Required | Description                    |
|--------|-----------------------|---------------|--------------------------------|
| POST   | `/register`           | No            | Register new user              |
| POST   | `/login`              | No            | Login, returns JWT             |
| POST   | `/forgot-password`    | No            | Send 6-digit reset code        |
| POST   | `/reset-password`     | No            | Reset password with code       |
| POST   | `/change-password`    | Yes           | Change password (logged in)    |
| GET    | `/me`                 | Yes           | Get current user profile       |

### Organizations (`/api/organizations`)
| Method | Endpoint              | Auth Required        | Description                    |
|--------|-----------------------|----------------------|--------------------------------|
| GET    | `/onboarding`         | Yes                  | Check org membership status    |
| POST   | `/`                   | Yes                  | Create new organization        |
| POST   | `/join`               | Yes                  | Join org via invite code       |
| GET    | `/current`            | Yes + Org            | Get current org details        |
| GET    | `/members`            | Yes + Org            | List all org members           |
| DELETE | `/members/{id}`       | Yes + Org (Admin)    | Remove member from org         |
| PUT    | `/members/role`       | Yes + Org (Admin/CoAdmin) | Update member role        |

### People / Contacts (`/api/people`)
| Method | Endpoint              | Auth Required | Description                            |
|--------|-----------------------|---------------|----------------------------------------|
| GET    | `/`                   | Yes + Org     | List contacts (paged, search, filter)  |
| GET    | `/{id}`               | Yes + Org     | Get contact by ID                      |
| POST   | `/`                   | Yes + Org     | Create new contact                     |
| POST   | `/{id}/update`        | Yes + Org     | Update contact                         |
| PATCH  | `/{id}/status`        | Yes + Org     | Change contact status                  |
| POST   | `/{id}/convert`       | Yes + Org     | Convert contact to opportunity         |

### Opportunities / Deals (`/api/opportunities`)
| Method | Endpoint              | Auth Required | Description                            |
|--------|-----------------------|---------------|----------------------------------------|
| GET    | `/`                   | Yes + Org     | List opportunities (paged, search)     |
| GET    | `/{id}`               | Yes + Org     | Get opportunity by ID                  |
| POST   | `/`                   | Yes + Org     | Create new opportunity                 |
| POST   | `/{id}/update`        | Yes + Org     | Update opportunity                     |
| PATCH  | `/{id}/status`        | Yes + Org     | Change status + close reason           |
| PATCH  | `/{id}/rating`        | Yes + Org     | Set rating (Cold/Warm/Hot)             |
| PATCH  | `/{id}/sales-stage`   | Yes + Org     | Move to different sales stage          |

### Activities (`/api/opportunities/{opportunityId}/activities`)
| Method | Endpoint              | Auth Required | Description                            |
|--------|-----------------------|---------------|----------------------------------------|
| GET    | `/`                   | Yes + Org     | List activities for opportunity        |
| POST   | `/`                   | Yes + Org     | Log activity (Call/Message/Meeting)    |

### Sources (`/api/sources`)
| Method | Endpoint              | Auth Required | Description                            |
|--------|-----------------------|---------------|----------------------------------------|
| GET    | `/`                   | Yes + Org     | List sources (search, filter active)   |
| GET    | `/{id}`               | Yes + Org     | Get source by ID                       |
| POST   | `/`                   | Yes + Org     | Create source                          |
| POST   | `/{id}/update`        | Yes + Org     | Update source                          |
| POST   | `/{id}/delete`        | Yes + Org     | Delete source                          |

### Sales Stages (`/api/sales-stages`)
| Method | Endpoint              | Auth Required | Description                            |
|--------|-----------------------|---------------|----------------------------------------|
| GET    | `/`                   | Yes + Org     | List stages (ordered)                  |
| GET    | `/{id}`               | Yes + Org     | Get stage by ID                        |
| POST   | `/`                   | Yes + Org     | Create stage                           |
| POST   | `/reorder`            | Yes + Org     | Reorder stages (list of IDs)           |
| POST   | `/{id}/update`        | Yes + Org     | Update stage                           |
| POST   | `/{id}/delete`        | Yes + Org     | Delete stage                           |

### Itineraries (`/api/itineraries`)
| Method | Endpoint              | Auth Required | Description                            |
|--------|-----------------------|---------------|----------------------------------------|
| GET    | `/`                   | Yes + Org     | List itineraries (paged, user-scoped)  |
| GET    | `/{id}`               | Yes + Org     | Get itinerary by ID                    |
| POST   | `/`                   | Yes + Org     | Create itinerary                       |
| POST   | `/{id}/update`        | Yes + Org     | Update itinerary                       |
| PATCH  | `/{id}/status`        | Yes + Org     | Change itinerary status                |
| POST   | `/{id}/delete`        | Yes + Org     | Delete itinerary                       |

### Tasks (`/api/taskitineraries`)
| Method | Endpoint              | Auth Required | Description                            |
|--------|-----------------------|---------------|----------------------------------------|
| GET    | `/`                   | Yes + Org     | List tasks (paged, user-scoped)        |
| GET    | `/{id}`               | Yes + Org     | Get task by ID                         |
| POST   | `/`                   | Yes + Org     | Create task                            |
| POST   | `/{id}/update`        | Yes + Org     | Update task                            |
| PATCH  | `/{id}/status`        | Yes + Org     | Change task status                     |
| POST   | `/{id}/delete`        | Yes + Org     | Delete task                            |

### Task-Itinerary Relations (`/api/taskrelationitineraries`)
| Method | Endpoint                    | Auth Required | Description                    |
|--------|-----------------------------|---------------|--------------------------------|
| GET    | `/itinerary/{itineraryId}`  | Yes + Org     | Get tasks in an itinerary      |
| GET    | `/task/{taskId}`            | Yes + Org     | Get itineraries for a task     |
| POST   | `/`                         | Yes + Org     | Link task to itinerary         |
| POST   | `/{id}/delete`              | Yes + Org     | Unlink task from itinerary     |

### Dashboard (`/api/dashboard` & `/api/activity`)
| Method | Endpoint                    | Auth Required | Description                    |
|--------|-----------------------------|---------------|--------------------------------|
| GET    | `/api/dashboard/summary`    | Yes + Org     | Org-wide KPI summary           |
| GET    | `/api/dashboard/my-data`    | Yes + Org     | User's personal dashboard      |
| GET    | `/api/dashboard/insights`   | Yes + Org     | Org analytics & insights       |
| GET    | `/api/activity/recent`      | Yes + Org     | Recent activity feed (1-50)    |

### AI Insights (`/api/claude-insights`)
| Method | Endpoint                       | Auth Required | Description                    |
|--------|--------------------------------|---------------|--------------------------------|
| POST   | `/summarize/{opportunityId}`   | Yes + Org     | AI summary of prospect         |
| POST   | `/draft-email/{opportunityId}` | Yes + Org     | AI-drafted follow-up email     |
| POST   | `/score-lead/{opportunityId}`  | Yes + Org     | AI lead score (0-100)          |
| POST   | `/chat`                        | Yes + Org     | Sales chatbot with history     |

### Admin (`/api/admin`)
| Method | Endpoint                                  | Auth Required     | Description                    |
|--------|-------------------------------------------|-------------------|--------------------------------|
| GET    | `/contacts`                               | Yes + Org + Admin | All contacts (org-wide)        |
| GET    | `/prospects`                              | Yes + Org + Admin | All prospects (org-wide)       |
| GET    | `/tasks`                                  | Yes + Org + Admin | All tasks (org-wide)           |
| PATCH  | `/prospects/{id}/reassign`                | Yes + Org + Admin | Reassign opportunity owner     |
| GET    | `/prospects/{id}/reassignment-history`    | Yes + Org + Admin | View reassignment audit trail  |
| POST   | `/tasks`                                  | Yes + Org + Admin | Create task for another member |

---

## Key Design Patterns

### 1. Repository Pattern
Every entity has a dedicated repository interface and implementation. Repositories handle:
- CRUD operations via EF Core
- Pagination returning `(List<T> items, int totalCount)` tuples
- Filtering by OrganizationId, search terms, status, owner, etc.
- Ordering by `CreatedAtUtc` descending

### 2. Service Layer Pattern
Services sit between controllers and repositories, encapsulating:
- Business rule validation
- Data transformation (entity ↔ DTO mapping)
- Cross-cutting concerns (e.g., converting a Person to an Opportunity)
- External API calls (Claude, Email)

### 3. Dependency Injection
All services and repositories are registered as **scoped** in `Program.cs`:
```csharp
builder.Services.AddScoped<IPersonService, PersonService>();
builder.Services.AddScoped<IPersonRepository, PersonRepository>();
// ... 20+ registrations
```

### 4. Custom Authorization Filters
Two action filters enforce access beyond standard JWT auth:
- **`RequireOrganizationAttribute`** — Reads `OrganizationId` from JWT claims, returns 403 if missing or zero
- **`RequireAdminAttribute`** — Reads `Role` claim, returns 403 if not "Admin"

### 5. Pagination
All list endpoints support pagination via `PagedResponse<T>`:
```json
{
  "items": [...],
  "page": 1,
  "pageSize": 10,
  "totalCount": 47,
  "hasNextPage": true,
  "hasPreviousPage": false
}
```

### 6. Multi-Tenancy via Claims
- OrganizationId is embedded in the JWT token
- Every repository query includes `WHERE OrganizationId = @orgId`
- No data leakage between organizations

---

## AI Integration (Claude API)

The API integrates Anthropic's Claude (claude-sonnet-4-6) for sales intelligence:

### Features
| Feature            | Endpoint                          | What It Does                                        |
|--------------------|-----------------------------------|-----------------------------------------------------|
| **Summarize**      | `POST /summarize/{id}`            | 3-5 bullet summary of prospect context              |
| **Draft Email**    | `POST /draft-email/{id}`          | Generates follow-up email based on CRM data         |
| **Score Lead**     | `POST /score-lead/{id}`           | Returns 0-100 score, category, risks, buying signals|
| **Sales Chat**     | `POST /chat`                      | Conversational AI assistant with message history     |

### How It Works
1. `ClaudeService` builds a rich context string from CRM data (opportunity, person, activities, sales stage, owner info)
2. Sends a structured prompt to Claude API via `HttpClient("Anthropic")`
3. Parses and returns the AI response to the client

---

## Email Service

- **Provider:** Gmail SMTP via MailKit
- **Use Case:** Password reset code delivery
- **Connection:** `smtp.gmail.com:587` with STARTTLS
- **Template:** HTML email with styled 6-digit code and 15-minute expiry notice

---

## Error Handling Strategy

Controllers use structured try-catch blocks with consistent HTTP status mapping:

| Exception Type                | HTTP Status | When Used                              |
|-------------------------------|-------------|----------------------------------------|
| `InvalidOperationException`   | 400         | Business rule violations               |
| `UnauthorizedAccessException` | 400         | Wrong password, permission denied      |
| `KeyNotFoundException`        | 404         | Resource not found                     |
| `Exception` (catch-all)       | 500         | Unexpected server errors               |

Additional status codes:
- **201** — Resource created successfully
- **403** — Missing org membership or admin role (from filters)
- **409** — Conflict (duplicate email, already in org)

---

## How to Run

### Prerequisites
- .NET 6.0 SDK
- SQL Server (Express or higher)
- (Optional) Anthropic API key for AI features

### Setup
```bash
# 1. Clone the repository
git clone <repo-url>
cd MobileCRM/MobileCRM

# 2. Update connection string in appsettings.json
#    Set your SQL Server instance name

# 3. Apply database migrations
dotnet ef database update

# 4. Run the API
dotnet run

# 5. Open Swagger UI
#    Navigate to https://localhost:<port>/swagger
```

### Configuration (appsettings.json)
| Setting                          | Purpose                          |
|----------------------------------|----------------------------------|
| `ConnectionStrings.DefaultConnection` | SQL Server connection string |
| `JwtSettings.Key`               | JWT signing key (32+ chars)      |
| `JwtSettings.ExpiryMinutes`     | Token lifetime (default: 10080)  |
| `SmtpSettings.*`                | Gmail SMTP for password resets   |
| `AnthropicSettings.ApiKey`      | Claude API key for AI features   |

---

## Interview Quick Reference

### "Tell me about this project"
> MobileCRM is a multi-tenant REST API built with ASP.NET Core 6.0 for mobile sales teams. It handles the full CRM lifecycle — contact management, sales pipeline tracking with customizable stages, activity logging, itinerary planning, and AI-powered insights using Claude. It supports multi-organization tenancy with role-based access control (Admin/CoAdmin/Member), JWT authentication, and features like lead scoring, email drafting, and a sales chatbot powered by AI.

### "What architecture did you use and why?"
> I used a **layered architecture** (Controller → Service → Repository → Data) because it provides clear separation of concerns. Controllers handle HTTP, services contain business logic, and repositories abstract data access. This makes the codebase testable, maintainable, and allows swapping implementations (e.g., changing the ORM) without affecting business logic. All dependencies are injected via ASP.NET Core's built-in DI container using scoped lifetimes.

### "How does authentication work?"
> Users register or log in via the Auth endpoint, which returns a JWT token (HS256, 7-day expiry). The token contains claims for UserId, OrganizationId, Role, Email, and Name. Every authenticated request includes this token in the Authorization header. Custom action filters (`[RequireOrganization]` and `[RequireAdmin]`) layer additional authorization checks on top of the standard `[Authorize]` attribute. Passwords are hashed with BCrypt, and password resets use a 6-digit code sent via email with a 15-minute expiry.

### "How do you handle multi-tenancy?"
> Multi-tenancy is enforced at the data layer. The OrganizationId is embedded in the JWT token as a claim. Every repository query filters by this OrganizationId, ensuring users only see data belonging to their organization. When a user creates or joins an organization, a new JWT is issued containing the updated OrganizationId. The `[RequireOrganization]` filter rejects requests from users who haven't joined an org yet.

### "What's the AI integration?"
> I integrated Anthropic's Claude API to provide sales intelligence. The ClaudeService builds context from CRM data (opportunity details, contact info, activity history, sales stage) and sends structured prompts to Claude. It supports four features: prospect summarization (3-5 bullets), follow-up email drafting, lead scoring (0-100 with category and risk analysis), and a conversational sales chatbot with message history.

### "How do you handle errors?"
> Controllers use structured try-catch blocks mapping specific exception types to HTTP status codes: InvalidOperationException → 400, KeyNotFoundException → 404, UnauthorizedAccessException → 400, and a catch-all Exception → 500. Custom authorization filters return 403 for insufficient permissions. All error responses include a descriptive message for the client.

### "What database approach did you use?"
> I used Entity Framework Core 6.0 with a Code-First approach. The AppDbContext defines all entity configurations using the Fluent API — relationships, indexes, constraints, and default values. The database has evolved through 40+ migrations. I use GUIDs for externally-referenced entities (Person, Opportunity) and auto-increment integers for internal entities (User, Activity). The connection is configured with retry-on-failure for transient fault handling.

### "What would you improve?"
> Areas for improvement include:
> - Adding unit and integration tests
> - Implementing refresh tokens (current JWT has a 7-day expiry with no refresh mechanism)
> - Adding request validation with FluentValidation
> - Implementing soft deletes instead of hard deletes
> - Adding response caching for dashboard/analytics endpoints
> - Moving to a proper logging framework (Serilog) with structured logging
> - Adding rate limiting for public endpoints (login, register, forgot-password)
> - Environment-specific configuration (move secrets to Azure Key Vault / environment variables)

### Key Numbers
- **13** Controllers
- **11** Services (+ interfaces)
- **9** Repositories (+ interfaces)
- **12** Domain entities
- **40+** Database migrations
- **50+** API endpoints
- **3** Authorization levels (Authenticated, Organization Member, Admin)
- **4** AI-powered features
