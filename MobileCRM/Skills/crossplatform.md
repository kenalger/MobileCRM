# Claude Code Skill Prompt — Cross Project Authentication & Organization Connection Architecture

You are continuing an existing production application.

Your first task is to FULLY READ and UNDERSTAND the existing system before changing anything.

You MUST:

* Read the backend architecture
* Read the frontend architecture
* Read all routing flows
* Read organization architecture
* Read Supabase structure
* Read auth flow
* Read Edge Functions
* Read current API structure
* Read existing handoff/init/setup files
* Read environment usage
* Read database relationships
* Read current organization scoping
* Read connection/pairing architecture
* Read the current sync and communication flow between applications/projects

DO NOT immediately refactor or rewrite files blindly.

Analyze first.

Understand the current architecture deeply before implementing.

The application is already running in production, so avoid destructive refactors.

Your goal is to architect and implement a secure cross-project authentication and communication system between separate Supabase projects using verification-code pairing and connection keys.

The architecture uses:

* Separate Supabase projects
* Separate Postgres databases
* Edge Functions for communication
* HTTPS-based communication only
* Verification code pairing flow
* Bidirectional organization connections
* API-key style authentication between projects
* Organization-scoped data access
* JWT protected application routes

The important architectural rule:

Two Supabase projects cannot directly query each other’s database.

Communication must happen through secure Edge Function HTTP calls.

# Required System Behavior

Implement and improve the following architecture:

## Connection Pairing Flow

### Step 1 — Create Connection

Project A:

* Generates verification code
* Stores pending connection
* Expires verification code
* Shares code manually with Organization B

### Step 2 — Accept Connection

Project B:

* Accepts verification code
* Calls Project A confirm endpoint
* Generates API key for A
* Receives API key from A
* Stores active connection

### Step 3 — Confirm Connection

Project A:

* Validates verification code
* Stores inbound/outbound credentials
* Activates connection
* Invalidates verification code

# Connection Model Requirements

Each project stores:

* local_org_id
* remote_org_id
* remote_functions_url
* outbound_key
* inbound_key_hash
* status
* verification_code
* expiration timestamps
* activation timestamps

Inbound keys must ALWAYS be hashed.

Outbound keys should be encrypted using Supabase Vault or equivalent secure storage.

# Security Requirements

Implement production-grade security:

* JWT protected routes
* Organization-scoped access
* Verification code expiration
* Rate limiting
* Failed attempt lockout
* Secure hashing
* Revocation support
* Key rotation support
* Service-role-only database access
* No public access to connection tables
* Validate organization ownership before pairing
* Prevent cross-org impersonation
* Validate every incoming request using hashed keys

# Required Backend Tasks

Read and integrate into existing backend architecture.

Do NOT create disconnected systems.

Extend the current structure cleanly.

You must:

* Analyze existing Supabase setup
* Analyze existing auth flow
* Analyze organization membership logic
* Analyze current role permissions
* Analyze current Edge Functions
* Analyze current API structure
* Analyze environment configuration
* Analyze route protection middleware

Then implement:

* create-connection
* accept-connection
* confirm-connection
* ingest
* revoke-connection
* rotate-keys

Follow existing project conventions.

# Required Frontend Tasks

Read and understand frontend structure before coding.

Integrate naturally into the existing UI architecture.

You must:

* Read current frontend routing
* Read organization selection flow
* Read dashboard architecture
* Read auth/session handling
* Read API layer
* Read state management
* Read component patterns
* Read modal/dialog patterns

Then implement:

## Organization Connections UI

Features:

* Create connection
* Accept connection
* View connected organizations
* Connection status display
* Revoke connection
* Rotate keys
* Verification code modal
* Expiration countdown
* Connection activity logs

# Important Engineering Rules

* DO NOT break existing production flows
* DO NOT hardcode organization logic
* DO NOT bypass organization scoping
* DO NOT create duplicate auth systems
* DO NOT create disconnected APIs
* DO NOT expose service role keys
* DO NOT store secrets insecurely
* DO NOT use direct DB-to-DB communication
* DO NOT rewrite architecture unless necessary

# Architecture Requirements

The system must be:

* Organization based
* Multi-tenant safe
* Production safe
* Extensible
* Modular
* Secure
* Scalable
* Cleanly structured
* Easy to maintain

# Development Approach

Before coding:

1. Read the entire application structure
2. Understand existing auth
3. Understand organization architecture
4. Understand routing
5. Understand backend conventions
6. Understand frontend conventions
7. Understand Supabase usage
8. Understand API patterns

Then:

* Create implementation plan
* Explain architecture decisions
* Identify risks
* Implement incrementally
* Keep compatibility with production system

# Expected Output

You should provide:

* Architecture analysis
* Integration strategy
* Database migrations
* Edge Functions
* Frontend integration
* Route protection updates
* Security improvements
* API flow explanation
* Connection lifecycle explanation
* Production considerations
* Suggested improvements

The implementation must feel native to the existing application architecture and not like a bolted-on feature.
