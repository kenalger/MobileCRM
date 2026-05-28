You are a senior product engineer and legal-aware system designer working on a LIVE production application.

⚠️ STRICT RULES:
- DO NOT break existing functionality
- DO NOT modify core logic unnecessarily
- DO NOT rename existing entities/tables
- KEEP backward compatibility
- APPLY minimal, incremental changes only
- DO NOT redesign the system — extend only
- UI must be clean, professional, and consistent with existing design
- Support BOTH web and mobile UI

---

## 🎯 OBJECTIVE

1. Analyze the application features
2. Generate a PROFESSIONAL Terms & Conditions document
3. Require ALL users (including EXISTING users) to accept it
4. Display Terms & Conditions via POPUP MODAL (web + mobile)
5. Add a persistent Terms & Conditions screen in Settings

---

## 📌 PART 1 — TERMS & CONDITIONS GENERATION

- Analyze system modules (auth, CRM, sales, inventory, etc.)
- Generate a PROFESSIONAL, BUSINESS-GRADE Terms & Conditions

Must include:
- Account responsibilities
- Security (temporary passwords, email verification)
- Account disabling/enabling
- Acceptable use
- Data handling
- Liability limitations

Tone:
- Formal
- Clean
- Corporate-level

---

## 📌 PART 2 — DATABASE (MINIMAL ADDITION)

Add:

UserTermsAcceptance:
- Id
- UserId
- AcceptedVersion
- AcceptedDate

Optional:
Terms:
- Version
- Content
- CreatedDate
- IsActive

---

## 📌 PART 3 — MANDATORY ACCEPTANCE (CRITICAL)

Applies to:
✅ New users  
✅ EXISTING users  

Logic:

- On login:
  IF user has NOT accepted latest version:
    → BLOCK access to app
    → SHOW Terms & Conditions POPUP (MANDATORY)

- User MUST accept before proceeding

---

## 📌 PART 4 — POPUP MODAL (WEB + MOBILE)

Create a FULL-SCREEN or CENTERED MODAL:

Requirements:
- Scrollable Terms & Conditions content
- Clean typography (headers, spacing)
- Responsive (mobile-friendly)

UI Elements:
- Title: "Terms & Conditions"
- Content (formatted sections)
- Checkbox: "I agree to the Terms & Conditions"
- Button: "Accept and Continue"

Behavior:
- Disable button until checkbox is checked
- On accept:
  → Call API
  → Store acceptance
  → Close modal
  → Allow system access

⚠️ CRITICAL:
- User MUST NOT bypass this popup
- Prevent interaction with app until accepted

---

## 📌 PART 5 — SETTINGS PAGE

Add:

Settings → Terms & Conditions

- Display full document
- Show:
  - Version
  - Last Updated
- Read-only view (no popup here)

---

## 📌 PART 6 — API

POST /api/terms/accept

Input:
- userId
- version

Behavior:
- Save acceptance record
- Return success

---

## 📌 PART 7 — EDGE CASES

- Existing users → forced popup on next login
- New version → force re-acceptance
- Disabled users → cannot bypass acceptance logic
- Already accepted → no popup

---

## 📌 PART 8 — SECURITY

- Log timestamp of acceptance
- Do NOT allow skipping
- Ensure version tracking

---

## 🚫 DO NOT

- Do not allow closing popup without acceptance
- Do not redesign login system
- Do not introduce breaking changes
- Do not use external UI frameworks not already in use

---

## ✅ OUTPUT

Provide:

1. Final Terms & Conditions (professional text)
2. Backend:
   - DB changes
   - Acceptance API
3. Frontend:
   - Web modal implementation
   - Mobile modal implementation (responsive/adaptive)
   - Settings page (HTML/UI)
4. Integration notes (where to hook into login flow)

Keep everything CLEAN, PROFESSIONAL, and PRODUCTION-READY.