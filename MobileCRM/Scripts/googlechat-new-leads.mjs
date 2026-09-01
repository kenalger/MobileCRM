#!/usr/bin/env node
// @ts-nocheck
/**
 * googlechat-new-leads.mjs — post newly-created CRM leads to a Google Chat space
 * via an INCOMING WEBHOOK (no Google Cloud bot, no service account, no App Review).
 *
 * ─────────────────────────────────────────────────────────────────────────────
 * WHY THIS EXISTS
 *   The .NET `GoogleChatService` sends per-owner DMs, which REQUIRES a Google
 *   Cloud bot + service-account key (blocked on Workspace admin access). This
 *   script is the lightweight alternative Ken asked for: a plain script that
 *   watches for new leads and pushes them to a Google Chat *space* using an
 *   incoming webhook URL.
 *
 * TRADEOFF (important): an incoming webhook is SPACE-scoped. It posts into one
 *   Google Chat room/space — every member of that space sees every lead. It
 *   CANNOT deliver to an individual rep's private DM (that is the one thing the
 *   bot is needed for). If you want per-owner routing, create one webhook per
 *   rep's space and map ownerUserId -> URL in googlechat-new-leads-webhooks.json
 *   (see PER-OWNER ROUTING below); anything unmapped falls back to GCHAT_WEBHOOK_URL.
 *
 * ─────────────────────────────────────────────────────────────────────────────
 * SETUP
 *   1. In Google Chat, open the target space → space name → "Apps & integrations"
 *      → "Add webhooks" → name it (e.g. "CRM Leads") → Copy the webhook URL. It
 *      looks like:
 *        https://chat.googleapis.com/v1/spaces/AAAA.../messages?key=...&token=...
 *      (If "Add webhooks" is missing, a Workspace admin must allow webhooks for
 *       the org — Admin console → Apps → Google Workspace → Google Chat.)
 *   2. Install the one dependency (Postgres driver):
 *        cd Scripts && npm install
 *   3. Provide the DB connection + webhook via env (PowerShell):
 *        $env:CRM_DB = "Host=...;Port=5432;Database=postgres;Username=...;Password=..."
 *        $env:GCHAT_WEBHOOK_URL = "https://chat.googleapis.com/v1/spaces/.../messages?key=...&token=..."
 *      (CRM_DB accepts the exact .NET connection string from appsettings.json.
 *       Alternatively set DATABASE_URL="postgres://user:pass@host:port/db".)
 *
 * RUN
 *   node Scripts/googlechat-new-leads.mjs                 # DRY-RUN (prints, sends nothing)
 *   node Scripts/googlechat-new-leads.mjs --live          # send once, then exit
 *   node Scripts/googlechat-new-leads.mjs --live --watch  # send + keep polling
 *
 * FLAGS
 *   --live                 actually POST to Google Chat (default: dry-run)
 *   --watch                keep polling every --interval seconds (default: one pass)
 *   --interval <seconds>   poll interval for --watch (default 60)
 *   --org <id>             organization id to watch (default 9 = Luftcrete)
 *   --since <iso>          watermark override, e.g. 2026-07-01T00:00:00Z
 *   --backfill <hours>     on first run, look back this many hours (default 0 =
 *                          only leads created from now on; avoids blasting history)
 *   --source <name>        only leads whose Source name matches (case-insensitive),
 *                          e.g. --source Facebook. Omit = all new leads.
 *   --fb-only              only leads with a FacebookId (Messenger-sourced)
 *
 * STATE  (so a lead is never posted twice)
 *   Scripts/googlechat-new-leads-state.json  — { since: <iso>, sent: [<id>...] }
 *   Delete it to reset the watermark.
 *
 * SAFETY: read-only against the DB (SELECT only). Never writes to Postgres.
 */

import { readFileSync, writeFileSync, existsSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { dirname, join } from 'node:path';
import pg from 'pg';

const __dirname = dirname(fileURLToPath(import.meta.url));
const STATE_PATH = join(__dirname, 'googlechat-new-leads-state.json');
const WEBHOOK_MAP_PATH = join(__dirname, 'googlechat-new-leads-webhooks.json');

// ── args ────────────────────────────────────────────────────────────────────
const argv = process.argv.slice(2);
const has = (f) => argv.includes(f);
const val = (f, d) => { const i = argv.indexOf(f); return i >= 0 && argv[i + 1] ? argv[i + 1] : d; };

const LIVE = has('--live');
const WATCH = has('--watch');
const INTERVAL_S = Number(val('--interval', '60'));
const ORG_ID = Number(val('--org', '9'));
const SINCE_OVERRIDE = val('--since', null);
const BACKFILL_HOURS = Number(val('--backfill', '0'));
const SOURCE_FILTER = val('--source', null);
const FB_ONLY = has('--fb-only');

const WEB_BASE = (process.env.GCHAT_CRM_WEB_BASE_URL || 'https://crm.myvancloud.com').replace(/\/+$/, '');
const DEFAULT_WEBHOOK = process.env.GCHAT_WEBHOOK_URL || null;

// ── console helpers ───────────────────────────────────────────────────────────
const c = { g: '\x1b[32m', y: '\x1b[33m', r: '\x1b[31m', b: '\x1b[34m', d: '\x1b[2m', x: '\x1b[0m' };
const log = (...a) => console.log(...a);
const info = (...a) => console.log(c.b + '•' + c.x, ...a);
const ok = (...a) => console.log(c.g + '✓' + c.x, ...a);
const warn = (...a) => console.log(c.y + '!' + c.x, ...a);
const err = (...a) => console.log(c.r + '✗' + c.x, ...a);

// ── DB connection ─────────────────────────────────────────────────────────────
// Accepts either DATABASE_URL (postgres://...) or CRM_DB (the .NET/Npgsql format
// straight out of appsettings.json: "Host=...;Port=...;Username=...;Password=...").
function buildPgConfig() {
  if (process.env.DATABASE_URL) {
    return { connectionString: process.env.DATABASE_URL, ssl: { rejectUnauthorized: false } };
  }
  const raw = process.env.CRM_DB;
  if (!raw) {
    err('No DB connection. Set CRM_DB (the .NET connection string) or DATABASE_URL.');
    process.exit(1);
  }
  const parts = Object.fromEntries(
    raw.split(';').map((s) => s.trim()).filter(Boolean).map((kv) => {
      const i = kv.indexOf('=');
      return [kv.slice(0, i).trim().toLowerCase(), kv.slice(i + 1).trim()];
    }),
  );
  return {
    host: parts['host'] || parts['server'],
    port: Number(parts['port'] || 5432),
    database: parts['database'] || 'postgres',
    user: parts['username'] || parts['user id'] || parts['userid'],
    password: parts['password'],
    ssl: { rejectUnauthorized: false }, // Supabase pooler: encrypted, cert not pinned
  };
}

// ── state ─────────────────────────────────────────────────────────────────────
function loadState() {
  if (existsSync(STATE_PATH)) {
    try { return JSON.parse(readFileSync(STATE_PATH, 'utf8')); } catch { /* fall through */ }
  }
  const since = SINCE_OVERRIDE
    ? new Date(SINCE_OVERRIDE).toISOString()
    : new Date(Date.now() - BACKFILL_HOURS * 3600_000).toISOString();
  return { since, sent: [] };
}
function saveState(state) {
  // keep the "sent" guard list bounded — it only protects the watermark boundary
  if (state.sent.length > 500) state.sent = state.sent.slice(-500);
  writeFileSync(STATE_PATH, JSON.stringify(state, null, 2));
}

// ── per-owner webhook routing (optional) ────────────────────────────────────────
function loadWebhookMap() {
  if (!existsSync(WEBHOOK_MAP_PATH)) return {};
  try { return JSON.parse(readFileSync(WEBHOOK_MAP_PATH, 'utf8')); } catch { return {}; }
}
function webhookFor(ownerUserId, map) {
  if (ownerUserId != null && map[String(ownerUserId)]) return map[String(ownerUserId)];
  return DEFAULT_WEBHOOK;
}

// ── lead query ──────────────────────────────────────────────────────────────────
async function fetchNewLeads(client, sinceIso) {
  const conds = ['o."OrganizationId" = $1', 'o."CreatedAtUtc" > $2'];
  const params = [ORG_ID, sinceIso];
  if (SOURCE_FILTER) { params.push(SOURCE_FILTER); conds.push(`LOWER(src."Name") = LOWER($${params.length})`); }
  if (FB_ONLY) conds.push('p."FacebookId" IS NOT NULL');

  const sql = `
    SELECT o."Id"::text AS id, o."Name" AS deal_name, o."Item" AS item,
           o."Amount" AS amount, o."Status" AS status, o."CreatedAtUtc" AS created_at,
           o."OwnerUserId" AS owner_id,
           p."FirstName" AS person_first, p."LastName" AS person_last,
           p."Phone" AS phone, p."Email" AS email, p."CompanyName" AS company,
           p."FacebookId" AS facebook_id,
           u."FirstName" AS owner_first, u."LastName" AS owner_last,
           s."Name" AS stage_name,
           src."Name" AS source_name
    FROM "Opportunities" o
    LEFT JOIN "Persons"     p   ON p."Id"   = o."PersonId"
    LEFT JOIN "Users"       u   ON u."Id"   = o."OwnerUserId"
    LEFT JOIN "SalesStages" s   ON s."Id"   = o."SalesStageId"
    LEFT JOIN "Sources"     src ON src."Id" = p."SourceId"
    WHERE ${conds.join(' AND ')}
    ORDER BY o."CreatedAtUtc" ASC
    LIMIT 200;`;
  const { rows } = await client.query(sql, params);
  return rows;
}

// ── message formatting (Google Chat text markup) ─────────────────────────────────
function money(n) {
  const v = Number(n);
  if (!v) return null;
  return '₱' + v.toLocaleString('en-PH', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
}
// Treat blanks and common placeholder strings ("N/A", "-", "none") as empty.
function clean(v) {
  if (v == null) return null;
  const s = String(v).trim();
  if (!s) return null;
  return /^(n\/?a|none|null|-|—)$/i.test(s) ? null : s;
}
function formatLead(row) {
  const contact = [clean(row.person_first), clean(row.person_last)].filter(Boolean).join(' ').trim() || 'Unknown contact';
  const owner = [clean(row.owner_first), clean(row.owner_last)].filter(Boolean).join(' ').trim() || 'Unassigned';
  const src = clean(row.source_name) || (row.facebook_id ? 'Facebook / Messenger' : 'CRM');
  const link = `${WEB_BASE}/opportunities/${row.id}`;

  const lines = [];
  lines.push(`🟢 *New lead* — ${src}`);
  lines.push(`*Deal:* ${row.deal_name || row.item || '(untitled)'}`);
  let who = `*Contact:* ${contact}`;
  const company = clean(row.company);
  if (company) who += ` (${company})`;
  lines.push(who);
  const reach = [];
  const phone = clean(row.phone), email = clean(row.email);
  if (phone) reach.push(`📞 ${phone}`);
  if (email) reach.push(`✉️ ${email}`);
  if (reach.length) lines.push(reach.join('   '));
  const meta = [`*Owner:* ${owner}`];
  if (row.stage_name) meta.push(`*Stage:* ${row.stage_name}`);
  const amt = money(row.amount);
  if (amt) meta.push(`*Amount:* ${amt}`);
  lines.push(meta.join('   '));
  lines.push(`<${link}|Open deal in CRM>`);
  return lines.join('\n');
}

async function postToChat(webhookUrl, text) {
  const resp = await fetch(webhookUrl, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json; charset=UTF-8' },
    body: JSON.stringify({ text }),
  });
  if (!resp.ok) {
    const body = await resp.text().catch(() => '');
    throw new Error(`HTTP ${resp.status} ${resp.statusText} — ${body.slice(0, 300)}`);
  }
}

// ── one polling pass ──────────────────────────────────────────────────────────
async function runPass(client, webhookMap) {
  const state = loadState();
  const rows = await fetchNewLeads(client, state.since);
  const fresh = rows.filter((r) => !state.sent.includes(r.id));

  if (fresh.length === 0) { info(`No new leads since ${state.since}`); return; }
  info(`${fresh.length} new lead(s) since ${c.d}${state.since}${c.x}`);

  let maxCreated = state.since;
  for (const row of fresh) {
    const text = formatLead(row);
    const webhook = webhookFor(row.owner_id, webhookMap);
    const label = `${row.deal_name || row.item || row.id} → owner ${row.owner_id ?? '—'}`;

    if (!LIVE) {
      log(`\n${c.d}── DRY-RUN would send ──${c.x}\n${text}\n${c.d}(webhook: ${webhook ? 'set' : 'MISSING'})${c.x}`);
    } else if (!webhook) {
      warn(`No webhook for ${label} — skipped (set GCHAT_WEBHOOK_URL or map it).`);
      continue;
    } else {
      try { await postToChat(webhook, text); ok(`sent: ${label}`); }
      catch (e) { err(`send failed: ${label} — ${e.message}`); continue; }
    }

    state.sent.push(row.id);
    if (new Date(row.created_at) > new Date(maxCreated)) maxCreated = new Date(row.created_at).toISOString();
  }

  // Advance the watermark only in --live (dry-run must stay repeatable).
  if (LIVE) { state.since = maxCreated; saveState(state); }
}

// ── main ──────────────────────────────────────────────────────────────────────
(async () => {
  if (LIVE && !DEFAULT_WEBHOOK && Object.keys(loadWebhookMap()).length === 0) {
    err('LIVE mode but no webhook configured. Set GCHAT_WEBHOOK_URL (or create googlechat-new-leads-webhooks.json).');
    process.exit(1);
  }
  info(`googlechat-new-leads — org ${ORG_ID} — ${LIVE ? c.g + 'LIVE' + c.x : c.y + 'DRY-RUN' + c.x}` +
       (WATCH ? ` — watch every ${INTERVAL_S}s` : '') +
       (SOURCE_FILTER ? ` — source="${SOURCE_FILTER}"` : '') + (FB_ONLY ? ' — fb-only' : ''));

  const client = new pg.Client(buildPgConfig());
  await client.connect();
  const webhookMap = loadWebhookMap();

  try {
    do {
      try { await runPass(client, webhookMap); }
      catch (e) { err('pass failed:', e.message); }
      if (WATCH) await new Promise((r) => setTimeout(r, INTERVAL_S * 1000));
    } while (WATCH);
  } finally {
    await client.end();
  }
})();
