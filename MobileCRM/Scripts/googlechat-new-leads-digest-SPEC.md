# Daily "New Contacts & Deals" digest — EA / MCP spec

**Goal:** every day at **10:00 AM Manila time (02:00 UTC)**, post one Google Chat
message to **each sales rep's own space** listing the **new contacts and new
deals** created for them in the **last 24 hours**. Same channel the EA already
uses to post the Cold-Deal digests (post as `admin@myvanpropertiesph.com`), so
no new credentials, webhooks, or policy changes are needed.

A rep gets a message **only if** they had at least one new contact or deal.
Reps with nothing new are skipped (no empty pings).

---

## 1. Schedule

- Fire once daily at **02:00 UTC** (= 10:00 PHT).
- Lookback window: **24 hours** (everything created since the previous run).

## 2. Data source — CRM Postgres (Supabase)

Use the same DB connection the existing digests use. Organization = **9**
(LUFTCRETE PHILIPPINES OPC). Postgres identifiers are quoted PascalCase.

### Query A — new deals (last 24h, per owner)
```sql
SELECT o."OwnerUserId"        AS owner_id,
       o."Id"::text           AS id,
       o."Name"               AS name,
       o."Amount"             AS amount,
       o."CreatedAtUtc"       AS created_at
FROM   "Opportunities" o
WHERE  o."OrganizationId" = 9
  AND  o."CreatedAtUtc" >= NOW() - INTERVAL '24 hours'
  AND  o."IsReleased" = false
ORDER  BY o."OwnerUserId", o."CreatedAtUtc" DESC;
```

### Query B — new contacts (last 24h, per owner)
```sql
SELECT p."OwnerUserId"        AS owner_id,
       p."Id"::text           AS id,
       p."FirstName"          AS first_name,
       p."LastName"           AS last_name,
       p."CompanyName"        AS company,
       p."CreatedAtUtc"       AS created_at
FROM   "Persons" p
WHERE  p."OrganizationId" = 9
  AND  p."CreatedAtUtc" >= NOW() - INTERVAL '24 hours'
  AND  p."OwnerUserId" IS NOT NULL
ORDER  BY p."OwnerUserId", p."CreatedAtUtc" DESC;
```

### Query C — reps and their Chat spaces
```sql
SELECT u."Id"              AS owner_id,
       u."FirstName"       AS first_name,
       u."GoogleChatSpace" AS space
FROM   "Users" u
WHERE  u."GoogleChatSpace" IS NOT NULL
  AND  u."GoogleChatSpace" <> ''
  AND  u."IsDisabled" = false;
```

`GoogleChatSpace` is already populated for the 7 Luftcrete reps. If you prefer a
hardcoded map instead of Query C, it is:

| owner_id | Rep | space |
|---|---|---|
| 8  | Kristine Joyce Jucal | `spaces/AAQAFDHlkWE` |
| 7  | Earl John Gala       | `spaces/AAQAsUKyDmY` |
| 51 | Bryan Paul Cabrera   | `spaces/AAQADuN4V0s` |
| 20 | Ma. Theresa Tactay   | `spaces/AAQAdPQWgOo` |
| 50 | Ian Concepcion       | `spaces/AAQAuc-ll8U` |
| 27 | Jane Fuerte          | `spaces/AAQA92l0Moo` |
| 30 | Dennis Carl Jalandoni| `spaces/AAQAh7VP6ug` |

## 3. Grouping

Group Query A rows by `owner_id` (deals) and Query B rows by `owner_id`
(contacts). For each rep in Query C who has ≥1 deal or ≥1 contact, build one
message. Cap each section at 10 rows; summarise the rest as "…and N more".

## 4. Message format (Google Chat text markup)

`WEB_BASE = https://crm.myvancloud.com`. Money = `₱` + amount with thousands
separators and 2 decimals. Blank/`N/A`/`-`/`none` values are treated as empty.

```
🆕 *Hi {FirstName} — your new leads today*
*{D}* new deal(s) · *{C}* new contact(s) — ₱{sumOfDealAmounts} in new pipeline.

*Deals*                       ← omit whole section if D == 0
• *{deal.name || "(untitled)"}* — ₱{deal.amount}      ← "— ₱…" only if amount > 0
   <{WEB_BASE}/opportunities/{deal.id}|Open deal>
… (up to 10, highest amount first) …
…and *{overflow}* more deal(s).                        ← only if > 10

*Contacts*                    ← omit whole section if C == 0
• *{first} {last}* ({company})                         ← "({company})" only if present
   <{WEB_BASE}/contacts/{contact.id}|Open contact>
… (up to 10, newest first) …
…and *{overflow}* more contact(s).                     ← only if > 10
```

### Reference JS formatter (drop-in)
```js
const WEB_BASE = 'https://crm.myvancloud.com';
const peso = (n) => '₱' + Number(n || 0).toLocaleString('en-PH',
  { minimumFractionDigits: 2, maximumFractionDigits: 2 });
const clean = (v) => {
  const s = (v ?? '').toString().trim();
  return !s || /^(n\/?a|none|null|-|—)$/i.test(s) ? '' : s;
};

function buildCard(firstName, deals, contacts) {
  const D = deals.length, C = contacts.length;
  const pipeline = deals.reduce((t, d) => t + Number(d.amount || 0), 0);
  const lines = [];
  lines.push(`🆕 *Hi ${clean(firstName) || 'there'} — your new leads today*`);
  const parts = [];
  if (D) parts.push(`*${D}* new deal${D === 1 ? '' : 's'}`);
  if (C) parts.push(`*${C}* new contact${C === 1 ? '' : 's'}`);
  let summary = parts.join(' · ');
  if (pipeline > 0) summary += ` — ${peso(pipeline)} in new pipeline`;
  lines.push(summary + '.');

  if (D) {
    lines.push('\n*Deals*');
    deals.slice().sort((a, b) => Number(b.amount) - Number(a.amount)).slice(0, 10)
      .forEach((d) => {
        const amt = Number(d.amount) > 0 ? ` — ${peso(d.amount)}` : '';
        lines.push(`• *${clean(d.name) || '(untitled)'}*${amt}`);
        lines.push(`   <${WEB_BASE}/opportunities/${d.id}|Open deal>`);
      });
    if (D > 10) lines.push(`…and *${D - 10}* more deal(s).`);
  }
  if (C) {
    lines.push('\n*Contacts*');
    contacts.slice(0, 10).forEach((c) => {
      let name = `${clean(c.first_name)} ${clean(c.last_name)}`.trim() || '(unnamed)';
      const co = clean(c.company);
      lines.push(`• *${name}*${co ? ` (${co})` : ''}`);
      lines.push(`   <${WEB_BASE}/contacts/${c.id}|Open contact>`);
    });
    if (C > 10) lines.push(`…and *${C - 10}* more contact(s).`);
  }
  return lines.join('\n');
}
```

## 5. Delivery

For each eligible rep, post the card to their space using the **same Chat-send
the EA already does** (as `admin@myvanpropertiesph.com`):

```
POST https://chat.googleapis.com/v1/{space}/messages
Authorization: Bearer {admin OAuth access token}   ← the EA's existing auth
Content-Type: application/json

{ "text": "<the buildCard output>" }
```

`{space}` is the rep's `GoogleChatSpace` value (e.g. `spaces/AAQAFDHlkWE`).
Reuse whatever function the EA already uses to post the Cold-Deal digests — the
only differences here are the message text and the target space per rep.

## 6. Idempotency

Because it runs once a day over a fixed 24h window, natural de-duplication is
usually enough. If a run can retry, keep a small "sent deal/contact ids" list
for the day (like the `.mjs` state file) and skip ids already sent, so a retry
never double-posts.
```

## Notes

- **Read-only** on the CRM DB (SELECT only) — never writes.
- This intentionally covers **all** new deals/contacts for the org (not just
  Messenger leads), grouped to the owning rep.
- Mirrors the in-API `NewLeadsDailyDigestService` logic 1:1, so the two stay
  consistent if you ever switch channels.
