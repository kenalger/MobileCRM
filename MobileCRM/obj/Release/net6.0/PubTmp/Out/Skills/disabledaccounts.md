You are a senior backend engineer working on a LIVE production system.

⚠️ STRICT RULES:
- DO NOT break existing functionality
- DO NOT modify existing core logic unnecessarily
- DO NOT rename existing entities/tables
- KEEP backward compatibility
- APPLY minimal, incremental changes only
- REUSE existing email sending setup (DO NOT rewrite it)

---

## 🎯 OBJECTIVE

Implement:

1. Account Disable (User-initiated)
2. Hidden Disabled Accounts (system-wide filtering)
3. Account Re-enable via Email Verification Code

---

## 📌 FUNCTIONAL REQUIREMENTS

---

### 1. DISABLE ACCOUNT (USER ACTION)

- User can disable their own account
- MUST use HTTP POST (STRICT REQUIREMENT)

Endpoint example:
POST /api/account/disable

Behavior:
- Set user.IsDisabled = true
- Set DisabledDate = NOW
- Invalidate active sessions/tokens (if applicable)

Response:
"Your account has been disabled."

---

### 2. SYSTEM-WIDE FILTERING (CRITICAL)

- ALL queries must EXCLUDE disabled accounts by default
- Applies to:
  - User listings
  - Assignments
  - Lookups
  - Any feature using users

Only include disabled accounts IF explicitly requested (admin or special flag)

Example:
WHERE IsDisabled = false

⚠️ This must NOT break existing queries — apply minimal safe filters

---

### 3. LOGIN BEHAVIOR

If user.IsDisabled == true:

- BLOCK login
- Return message:
"Your account is disabled. Please verify your email to re-enable your account."

---

### 4. RE-ENABLE ACCOUNT (EMAIL VERIFICATION REQUIRED)

Flow:

STEP 1: Request Re-enable

POST /api/account/request-enable

- Input: email
- Generate verification code (6-digit or secure random)
- Store in DB:
  - userId
  - code (hashed if possible)
  - expiration (e.g., 15 minutes)
  - isUsed = false

- Send email using EXISTING email system:

Subject: Account Re-Enable Verification

Body:
"Your verification code is: {CODE}
This code will expire in 15 minutes."

---

STEP 2: Verify Code

POST /api/account/verify-enable

- Input:
  - email
  - code

Validation:
- Code matches
- Not expired
- Not used

If valid:
- Set user.IsDisabled = false
- Clear/mark code as used
- Allow login again

Response:
"Your account has been re-enabled successfully."

---

### 5. DATABASE (MINIMAL ADDITION)

Add fields to existing User table:
- IsDisabled (bool, default false)
- DisabledDate (datetime, nullable)

Add new table:
AccountEnableRequests:
- Id
- UserId
- Code
- ExpirationDate
- IsUsed
- CreatedDate

---

### 6. SECURITY RULES

- DO NOT expose whether email exists
- ALWAYS return generic responses:
  "If the account exists, a verification code has been sent."

- Invalidate previous codes when generating a new one
- Limit verification attempts (optional but recommended)

---

### 7. EDGE CASES

- Expired code → reject
- Used code → reject
- Multiple requests → only latest code valid
- Disabled user should not appear anywhere in system unless explicitly allowed

---

### 8. IMPORTANT INTEGRATION NOTES

- Reuse existing email service (DO NOT rewrite)
- Do NOT redesign authentication system
- Do NOT modify existing login logic heavily — just add a check for IsDisabled
- Ensure filtering is applied safely without breaking existing features

---

## 🚫 DO NOT

- Do not use PUT or DELETE for disabling (STRICT: use POST)
- Do not expose sensitive account state unnecessarily
- Do not create breaking schema changes
- Do not introduce complex architecture changes

---

## ✅ OUTPUT

Provide:
- Controller endpoints (Disable, Request Enable, Verify Enable)
- Minimal service logic
- DB changes
- Login check update
- Filtering strategy (safe integration)
- Comments explaining where to plug into existing system