You are a senior backend engineer working on a LIVE production system.

⚠️ STRICT RULES:
- DO NOT break existing functionality
- DO NOT modify existing authentication logic unnecessarily
- DO NOT change existing email sending implementation (reuse current setup)
- DO NOT rename existing tables/entities
- ADD this as a NON-BREAKING feature
- KEEP backward compatibility
- APPLY minimal, incremental changes only

---

## 🎯 OBJECTIVE

Implement a "Forgot Password" feature using TEMPORARY PASSWORD via email.

---

## 📌 FUNCTIONAL REQUIREMENTS

1. USER REQUEST (FORGOT PASSWORD)
- User inputs email
- Validate if email exists
- DO NOT reveal if email does not exist (return generic success message)

---

2. RATE LIMITING RULES (CRITICAL)

Enforce BOTH:

A. Max 3 requests per 3 days (TEMP PASSWORD SEND)
B. Max 3 requests per 2 weeks (RESET ATTEMPTS)

If exceeded:
- Block request
- Return message:
  "Too many password reset attempts. Please try again later."

---

3. TEMP PASSWORD GENERATION

- Generate secure random temporary password
- Hash it before saving (same hashing as current password system)
- Store in DB with:
  - userId
  - tempPasswordHash
  - expirationDate (NOW + 1 DAY)
  - isUsed = false
  - createdDate

---

4. EMAIL SENDING (IMPORTANT)

- Use EXISTING email sending setup (DO NOT change implementation)
- Send email to user with:
  - Temporary password (PLAIN TEXT)
  - Expiry notice (1 day)

Sample message:

Subject: Password Reset Request

Body:
"Your temporary password is: {TEMP_PASSWORD}

This will expire in 24 hours.

Please login and change your password immediately."

---

5. LOGIN USING TEMP PASSWORD

When user logs in:

- If temp password is used:
  - Validate:
    - Not expired
    - Not used
  - Allow login

- AFTER LOGIN:
  - Force user to change password
  - (Use existing change password flow — DO NOT recreate)

---

6. TEMP PASSWORD POST-USE

After successful login OR password change:
- Mark temp password as:
  - isUsed = true

---

7. EDGE CASES

- Expired temp password → reject login
- Used temp password → reject login
- Multiple requests → only latest temp password is valid (invalidate previous ones)

---

8. DATABASE (MINIMAL ADDITION)

Add a new table:

PasswordResetRequests:
- Id
- UserId
- TempPasswordHash
- ExpirationDate
- IsUsed
- CreatedDate

(Optional for rate limiting tracking)

---

9. SECURITY RULES

- NEVER store temp password in plain text
- ALWAYS hash before saving
- DO NOT expose whether email exists
- DO NOT allow reuse of temp password
- INVALIDATE previous temp passwords on new request

---

10. RESPONSE BEHAVIOR

Always return:

"If the email exists, a temporary password has been sent."

---

## 🚫 DO NOT

- Do not redesign authentication
- Do not modify existing login flow heavily
- Do not add unnecessary abstractions
- Do not introduce breaking schema changes

---

## ✅ OUTPUT

Provide:
- Controller method (Forgot Password)
- Logic for rate limiting
- Temp password generation
- DB insert logic
- Login validation adjustment (minimal)
- Comments explaining integration points ONLY