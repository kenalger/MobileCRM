#!/usr/bin/env node
/**
 * meta-auto-reply.mjs — standalone Messenger auto-reply for a Facebook Page.
 *
 * Uses ONLY the Graph API + a Page Access Token — the exact same "read" setup as
 * the CRM's Graph pull (GET /{pageId}/conversations) plus the Send API
 * (POST /{pageId}/messages). NO webhook, NO .NET, NO database, NO deploy.
 *
 * What it does, each run:
 *   1. Pulls the Page's RECENT Messenger threads (GET /{pageId}/conversations).
 *   2. For each thread whose LATEST message is from the customer (i.e. they're
 *      waiting on us) and is within the 24h messaging window:
 *        - if they've filled the lead form (Project + a contact method) and we
 *          haven't confirmed yet  → send the CONFIRMATION ("forwarded to engineer"),
 *        - else if their message matches an FAQ topic → send that FAQ answer (+ CTA),
 *        - else if we haven't prompted this thread yet → send the lead-form PROMPT.
 *   3. Remembers what it already sent in a local state file so it never spams a
 *      thread (one prompt + one confirmation per thread; FAQ answers fire once per
 *      NEW customer message).
 *
 * What it deliberately does NOT do:
 *   - It does NOT create CRM contacts/deals. That's the .NET pipeline's job
 *     (MetaLeadService, via the Graph sync / webhook, with the lead-form gate).
 *     This script is purely the OUTBOUND reply layer.
 *   - It will not reply outside the 24-hour window, and it skips old/backfilled
 *     threads (only acts on messages newer than REPLY_WINDOW_HOURS).
 *
 * ⚠️ Meta access tier (cannot be coded around): until the app has
 *    `pages_messaging` Advanced Access (App Review), the Send API only delivers
 *    to admin/developer/TESTER accounts. Replies to the general public fail with
 *    code 10/200 until review clears. Test with a tester account first.
 *
 * Prereqs:
 *   - Node 18+ (global fetch).
 *   - A raw Page Access Token (Messenger → Settings → Generate access tokens).
 *     The token stored in the CRM is encrypted — use a fresh dashboard token here.
 *
 * Usage (PowerShell):
 *   $env:PAGE_TOKEN = "EAAG..."
 *   node Scripts/meta-auto-reply.mjs                 # DRY RUN — prints what it WOULD send
 *   node Scripts/meta-auto-reply.mjs --live          # actually sends
 *   node Scripts/meta-auto-reply.mjs --live --watch  # sends, then repeats every POLL_INTERVAL_MIN
 *
 * Usage (bash):
 *   PAGE_TOKEN="EAAG..." node Scripts/meta-auto-reply.mjs --live
 *
 * Env knobs (all optional):
 *   PAGE_ID (default Luftcrete) · GRAPH_VERSION · REPLY_WINDOW_HOURS (24)
 *   POLL_INTERVAL_MIN (15) · MAX_THREADS (100) · STATE_FILE
 */

import { readFileSync, writeFileSync, existsSync } from "node:fs";
import { fileURLToPath } from "node:url";
import { dirname, join } from "node:path";

// ───────────────────────────── config ─────────────────────────────
const GRAPH_VERSION = process.env.GRAPH_VERSION || "v21.0";
const BASE = `https://graph.facebook.com/${GRAPH_VERSION}`;
const PAGE_TOKEN = process.env.PAGE_TOKEN;
const PAGE_ID = process.env.PAGE_ID || "204323436089372"; // Luftcrete Philippines
const REPLY_WINDOW_HOURS = Number(process.env.REPLY_WINDOW_HOURS || 24);
const POLL_INTERVAL_MIN = Number(process.env.POLL_INTERVAL_MIN || 15);
const MAX_THREADS = Number(process.env.MAX_THREADS || 100);
const SEND_DELAY_MS = 700; // be gentle on rate limits between sends

const LIVE = process.argv.includes("--live");
const WATCH = process.argv.includes("--watch");

const __dirname = dirname(fileURLToPath(import.meta.url));
const STATE_FILE = process.env.STATE_FILE || join(__dirname, "meta-auto-reply-state.json");

// ──────────────────── Luftcrete message templates ────────────────────
// Edit freely. {name} = customer first name (blank-safe), {project} = parsed project.
// The CTA is what every FAQ answer funnels into (collect business details → engineer).
const CTA = [
  "To connect you with a Luftcrete engineer, kindly send your business details:",
  "1. Complete Name / Company Name",
  "2. Contact Number / Email",
  "3. Project Type & Location",
].join("\n");

const PROMPT = (name) =>
  `Hi${name ? " " + name : ""}! 👋 Welcome to Luftcrete Philippines — the Philippines' first and original Autoclaved Lightweight Concrete (ALC) wall panels with built-in double mesh rebar.\n\n` +
  `${CTA}\n\nThanks! Looking forward to working with you. 🙂`;

const CONFIRMATION = (name) =>
  `Hi${name ? " " + name : ""}! Thank you for the details. ✅ Your inquiry has now been forwarded to our in-house Luftcrete Engineer — kindly standby for a call or message on the number you provided. 🙏`;

// Level-1 FAQ: first matching entry wins. Each answer ends with the CTA.
// Answers below are the COMPLETE ones from "FB Messenger FAQ v1". Items still
// marked [NEEDS INPUT] in that doc (exact SRP/prices, delivery rates, Viber #)
// intentionally fall through to the lead-capture prompt instead of guessing.
const FAQ = [
  {
    keywords: ["what is aac", "what is alc", "is this legit", "autoclaved", "lightweight concrete", "ano ang aac", "ano to"],
    answer:
      "Luftcrete Philippines is the country's first & original lightweight concrete wall panel with built-in double mesh rebar. AAC/ALC (Autoclaved Lightweight Concrete) is a globally trusted, eco-friendly building technology for interior and exterior walls — fully certified for fire, sound, and seismic resistance.",
  },
  {
    keywords: ["product", "panel", "sizes", "mega", "flexi", "what panels", "thickness"],
    answer:
      "We have 2 series:\n• MEGA ALC Panels — 3m × 0.6m (75/100/125/150mm)\n• FLEXI ALC Panels — 2.44m × 0.6m (75/100/125/150mm)",
  },
  {
    keywords: ["location", "office", "showroom", "address", "warehouse", "saan kayo", "branch"],
    answer:
      "Manila Office/Warehouse: Unit 2A 9003A, Brgy. Batia, Bocaue, Bulacan 1113.\nCebu: FLC Center, Hernan Cortez St., Mandaue City. Warehouse: Zone 7 Birds of Paradise, Canduman, Mandaue City, Cebu 6014.\nOur Manila warehouse serves Luzon; Cebu serves Visayas & Mindanao.",
  },
  {
    keywords: ["payment", "terms", "down payment", "downpayment", "dp", "installment", "bank transfer", "cash"],
    answer:
      "We require a 30% down payment upon ordering, and full payment before delivery.",
  },
  {
    keywords: ["lead time", "how long", "delivery time", "kailan", "when can", "stock"],
    answer:
      "Standard delivery takes about 1 week if stocks are available. If items are out of stock, lead time is at least 60 days.",
  },
  {
    keywords: ["install", "installer", "installation", "kabit"],
    answer:
      "We offer certified installation via our accredited installers, plus complimentary on-site training for your existing workers.",
  },
  {
    keywords: ["moq", "minimum order", "minimum", "bulk", "how many"],
    answer:
      "There's no minimum order — but bulk orders get a discount. If you're unsure of quantity, just send your wall area and we'll compute it for you.",
  },
  {
    keywords: ["deliver to", "ship to", "serve", "available in", "provinces", "area"],
    answer:
      "We have partner logistics for Luzon, Visayas & Mindanao (and we can work with your preferred logistics too). We already serve provinces like Samar, Iloilo, Batangas, and South Cotabato.",
  },
  {
    keywords: ["spec", "technical", "fire rating", "load", "wind", "data sheet", "catalog", "brochure"],
    answer:
      "We'd be happy to send our complete technical data sheet and product catalog (fire rating, load, wind resistance, weight per panel).",
  },
];

// ──────────────────── lead-form parsing (mirrors the .NET gate) ────────────────────
const RX_EMAIL = /[A-Z0-9._%+\-]+@[A-Z0-9.\-]+\.[A-Z]{2,}/i;
const RX_PHONE = /(?:\+?63|0)9\d{2}[\-\s]?\d{3}[\-\s]?\d{4}/;
const RX_PHONE_LABELED = /(?:number|phone|mobile|contact|tel|cell|cp)\s*(?:no\.?|#)?\s*[:\-]?\s*([+()\d][\d\-\s()]{6,})/i;
// Lenient: matches "Project:", "Project Type & Location:", "Project Name:", etc.
const RX_PROJECT = /^\s*(?:project|proyekto)\b[^:\n]*[:\-]\s*(.+)$/im;

function parseLead(text) {
  if (!text) return { project: null, phone: null, email: null, qualified: false };
  const email = (text.match(RX_EMAIL) || [])[0] || null;
  let phone = (text.match(RX_PHONE) || [])[0] || null;
  if (!phone) {
    const labeled = (text.match(RX_PHONE_LABELED) || [])[1];
    if (labeled && labeled.replace(/\D/g, "").length >= 7) phone = labeled.trim();
  }
  const project = (text.match(RX_PROJECT) || [])[1]?.trim() || null;
  const qualified = !!project && (!!phone || !!email);
  return { project, phone, email, qualified };
}

function matchFaq(text) {
  if (!text) return null;
  const t = text.toLowerCase();
  for (const item of FAQ) {
    if (item.keywords.some((k) => t.includes(k))) return item.answer;
  }
  return null;
}

// ───────────────────────────── graph helpers ─────────────────────────────
function die(msg) {
  console.error(`\n❌ ${msg}\n`);
  process.exit(1);
}

function explainGraphError(err) {
  if (!err) return "Unknown error.";
  const code = err.code, sub = err.error_subcode;
  let hint = "";
  if (code === 190) hint = " → Page token invalid/expired. Re-grab from Messenger → Settings → Generate access tokens.";
  else if (code === 10 || code === 200) hint = " → Permissions: you can only message admins/devs/testers until pages_messaging gets Advanced Access (App Review).";
  else if (code === 100 && sub === 2018001) hint = " → 'No matching user': PSID not from this Page.";
  else if (code === 10 && sub === 2018278) hint = " → Outside the 24h window: the user hasn't messaged within 24h (needs a message tag).";
  return `${err.type || "Error"} (code ${code}${sub ? `/${sub}` : ""}): ${err.message}${hint}`;
}

async function graph(path, { method = "GET", body } = {}) {
  const url = new URL(`${BASE}/${path}`);
  url.searchParams.set("access_token", PAGE_TOKEN);
  const res = await fetch(url, {
    method,
    headers: body ? { "Content-Type": "application/json" } : undefined,
    body: body ? JSON.stringify(body) : undefined,
  });
  const json = await res.json().catch(() => ({}));
  if (!res.ok || json.error) throw new Error(explainGraphError(json.error) || `HTTP ${res.status}`);
  return json;
}

async function sendText(psid, text) {
  return graph(`${PAGE_ID}/messages`, {
    method: "POST",
    body: { recipient: { id: psid }, messaging_type: "RESPONSE", message: { text } },
  });
}

// ───────────────────────────── state ─────────────────────────────
function loadState() {
  if (!existsSync(STATE_FILE)) return { pageId: PAGE_ID, threads: {} };
  try { return JSON.parse(readFileSync(STATE_FILE, "utf8")); }
  catch { return { pageId: PAGE_ID, threads: {} }; }
}
function saveState(state) {
  writeFileSync(STATE_FILE, JSON.stringify(state, null, 2));
}

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const firstName = (name) => (name || "").trim().split(/\s+/)[0] || "";

// ───────────────────────────── one pass ─────────────────────────────
async function runOnce() {
  const state = loadState();
  state.threads ||= {};
  const cutoffMs = Date.now() - REPLY_WINDOW_HOURS * 3600 * 1000;

  const fields = `participants,updated_time,messages.limit(25){id,message,from,created_time}`;
  let url = `${PAGE_ID}/conversations?platform=messenger&limit=50&fields=${encodeURIComponent(fields)}`;

  let scanned = 0, replied = 0, skipped = 0;

  outer: while (url && scanned < MAX_THREADS) {
    const page = await graph(url);
    const convos = page.data || [];
    if (convos.length === 0) break;

    for (const conv of convos) {
      if (scanned >= MAX_THREADS) break;
      scanned++;

      // Conversations come newest-first — once we reach one older than the
      // window, every remaining thread (this page and beyond) is older too. Stop.
      if (conv.updated_time && new Date(conv.updated_time).getTime() < cutoffMs) { break outer; }

      const participant = (conv.participants?.data || []).find((p) => p.id !== PAGE_ID);
      const psid = participant?.id;
      if (!psid) { skipped++; continue; }
      const name = participant?.name || "";

      const msgs = (conv.messages?.data || []).slice().sort(
        (a, b) => new Date(a.created_time) - new Date(b.created_time)
      );
      if (msgs.length === 0) { skipped++; continue; }

      const last = msgs[msgs.length - 1];
      const lastFromPage = last.from?.id === PAGE_ID;
      const lastAtMs = new Date(last.created_time).getTime();

      const t = (state.threads[psid] ||= { name, prompted: false, confirmed: false, lastSeenMid: null });
      t.name = name || t.name;

      // The Page (or a human agent) sent the last message → we're not the ones
      // being waited on. Don't pile on.
      if (lastFromPage) { t.lastSeenMid = last.id; skipped++; continue; }

      // Customer's latest message must be within the 24h messaging window.
      if (lastAtMs < cutoffMs) { skipped++; continue; }

      // Only act on a NEW customer message we haven't responded to.
      if (t.lastSeenMid === last.id) { skipped++; continue; }

      // Decide the reply from the WHOLE customer-side conversation text.
      const customerText = msgs.filter((m) => m.from?.id !== PAGE_ID).map((m) => m.message || "").join("\n");
      const lead = parseLead(customerText);

      let reply = null, kind = null;
      if (lead.qualified && !t.confirmed) { reply = CONFIRMATION(firstName(name)); kind = "confirmation"; }
      else {
        const faq = matchFaq(last.message);
        if (faq) { reply = `${faq}\n\n${CTA}`; kind = "faq"; }
        else if (!t.prompted) { reply = PROMPT(firstName(name)); kind = "prompt"; }
      }

      if (!reply) { t.lastSeenMid = last.id; skipped++; continue; }

      const who = `${name || psid}`.slice(0, 30);
      if (LIVE) {
        try {
          const r = await sendText(psid, reply);
          console.log(`   ✉️  [${kind}] → ${who}  (mid ${r.message_id})`);
          if (kind === "confirmation") { t.confirmed = true; t.prompted = true; }
          if (kind === "prompt") t.prompted = true;
          t.lastSeenMid = last.id;
          t.lastReplyAt = new Date().toISOString();
          t.lastReplyKind = kind;
          replied++;
          await sleep(SEND_DELAY_MS);
        } catch (e) {
          console.log(`   ⚠️  [${kind}] → ${who}: ${e.message}`);
          // Don't mark sent on failure → retried next run.
        }
      } else {
        console.log(`   🟡 DRY-RUN would send [${kind}] → ${who}:`);
        console.log(`        ${reply.replace(/\n/g, "\n        ")}`);
        replied++; // state is NOT saved in dry-run, so a later --live run still sends
      }
    }

    url = page.paging?.next || null;
    // paging.next is an absolute URL already carrying the token.
    if (url) url = url.replace(`${BASE}/`, "");
  }

  if (LIVE) saveState(state); // dry-run never persists, so previews don't suppress real sends
  console.log(`\n${LIVE ? "✅ LIVE" : "🟡 DRY-RUN"} pass done — scanned ${scanned}, ${LIVE ? "sent" : "would-send"} ${replied}, skipped ${skipped}.`);
}

// ───────────────────────────── main ─────────────────────────────
if (!PAGE_TOKEN) {
  die('Missing PAGE_TOKEN env var.\n   PowerShell:  $env:PAGE_TOKEN = "EAAG..."; node Scripts/meta-auto-reply.mjs --live\n   bash:        PAGE_TOKEN="EAAG..." node Scripts/meta-auto-reply.mjs --live');
}

console.log(`\n🤖 Luftcrete auto-reply | Graph ${GRAPH_VERSION} | Page ${PAGE_ID}`);
console.log(`   mode: ${LIVE ? "LIVE (sending)" : "DRY-RUN (no sends — pass --live to send)"}${WATCH ? ` | watch every ${POLL_INTERVAL_MIN}m` : ""}`);
console.log(`   window: last ${REPLY_WINDOW_HOURS}h | state: ${STATE_FILE}`);
if (LIVE) console.log(`   ⚠️  Replies reach only admin/dev/TESTER accounts until pages_messaging App Review clears.`);

async function loop() {
  do {
    try { await runOnce(); }
    catch (e) { console.error(`\n❌ pass failed: ${e.message}`); }
    if (WATCH) { console.log(`   …sleeping ${POLL_INTERVAL_MIN}m\n`); await sleep(POLL_INTERVAL_MIN * 60 * 1000); }
  } while (WATCH);
}

loop().catch((e) => die(e.message));
