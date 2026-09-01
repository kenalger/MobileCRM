#!/usr/bin/env node
/**
 * meta-send-test.mjs — Graph API Send-API smoke test for the Meta/Messenger integration.
 *
 * What it does (the Graph side only):
 *   1. Looks up the sender's profile  → GET /{PSID}?fields=first_name,last_name,profile_pic
 *      This is the ONLY "contact info" Graph exposes: name + photo. NEVER email/phone.
 *   2. Sends a message to that PSID    → POST /me/messages   (the Send API)
 *
 * What it deliberately does NOT do:
 *   - It does not write the Person / Conversation / Deal to the database. That already
 *     happens automatically in the deployed .NET pipeline (MetaLeadService) the moment
 *     the customer's INBOUND message hits the webhook. Duplicating it here would bypass
 *     the multi-tenant (OrganizationId) isolation, which has no DB-level RLS to fall back on.
 *   - It cannot fetch the customer's email or phone. Those only exist if the customer
 *     TYPES them in chat; the webhook + MetaLeadParser then save them. (See META_HANDOFF.md.)
 *
 * Prerequisites:
 *   - A PSID. You only get one AFTER the customer/tester has messaged the Page (it opens
 *     the 24-hour standard messaging window AND is where the PSID comes from). Grab it from
 *     MetaConversation.SenderPsid in the DB, or ask Claude to pull it from the webhook log.
 *   - A raw Page Access Token (Messenger -> Settings -> Generate access tokens). The token
 *     stored in the CRM is encrypted, so use a fresh one from the dashboard for this test.
 *
 * Usage (PowerShell):
 *   $env:PAGE_TOKEN = "EAAG..."          # never commit / paste this anywhere shared
 *   node Scripts/meta-send-test.mjs <PSID> "Hello from the CRM"
 *
 * Usage (bash):
 *   PAGE_TOKEN="EAAG..." node Scripts/meta-send-test.mjs <PSID> "Hello from the CRM"
 *
 * Requires Node 18+ (uses global fetch).
 */

const GRAPH_VERSION = process.env.GRAPH_VERSION || "v21.0";
const BASE = `https://graph.facebook.com/${GRAPH_VERSION}`;

const PAGE_TOKEN = process.env.PAGE_TOKEN;
const PSID = process.argv[2] || process.env.RECIPIENT_PSID;
const MESSAGE = process.argv[3] || "Hello from the CRM 👋 — this is a Send API test.";

function die(msg) {
  console.error(`\n❌ ${msg}\n`);
  process.exit(1);
}

if (!PAGE_TOKEN) {
  die(
    "Missing PAGE_TOKEN env var.\n" +
      '   PowerShell:  $env:PAGE_TOKEN = "EAAG..."; node Scripts/meta-send-test.mjs <PSID> "msg"\n' +
      '   bash:        PAGE_TOKEN="EAAG..." node Scripts/meta-send-test.mjs <PSID> "msg"'
  );
}
if (!PSID) {
  die(
    "Missing PSID (first argument).\n" +
      "   You get a PSID only after the customer/tester messages the Page first.\n" +
      "   Find it in MetaConversation.SenderPsid, then:\n" +
      '   node Scripts/meta-send-test.mjs <PSID> "your message"'
  );
}

/** Pretty-print a Graph error body with the common gotchas decoded. */
function explainGraphError(err) {
  if (!err) return "Unknown error.";
  const code = err.code;
  const sub = err.error_subcode;
  let hint = "";
  if (code === 190) hint = " → Page token invalid/expired. Re-grab it from Messenger -> Settings -> Generate access tokens.";
  else if (code === 10 || code === 200) hint = " → Permissions issue: you can only message admins/devs/testers until pages_messaging gets Advanced Access (App Review).";
  else if (code === 100 && sub === 2018001) hint = " → 'No matching user': bad PSID, or the PSID is not from THIS Page.";
  else if (code === 10 && sub === 2018278) hint = " → Outside the 24-hour window: the user must have messaged the Page within the last 24h (or you need a message tag).";
  return `${err.type || "Error"} (code ${code}${sub ? `/${sub}` : ""}): ${err.message}${hint}`;
}

async function graph(path, { method = "GET", body } = {}) {
  const url = new URL(`${BASE}/${path}`);
  // Send the token as a query param so it never lands in a header log.
  url.searchParams.set("access_token", PAGE_TOKEN);
  const res = await fetch(url, {
    method,
    headers: body ? { "Content-Type": "application/json" } : undefined,
    body: body ? JSON.stringify(body) : undefined,
  });
  const json = await res.json().catch(() => ({}));
  if (!res.ok || json.error) {
    throw new Error(explainGraphError(json.error) || `HTTP ${res.status}`);
  }
  return json;
}

async function main() {
  console.log(`\n🔧 Graph ${GRAPH_VERSION} | PSID ${PSID}\n`);

  // 1. Profile lookup — the only "contact info" Graph will ever give you.
  console.log("1) Looking up sender profile (name + photo only — Graph never returns email/phone)…");
  try {
    const profile = await graph(`${PSID}?fields=first_name,last_name,profile_pic`);
    const name = [profile.first_name, profile.last_name].filter(Boolean).join(" ") || "(no name on profile)";
    console.log(`   ✅ Name:  ${name}`);
    console.log(`   ✅ Photo: ${profile.profile_pic || "(none)"}`);
    console.log("   ℹ️  Email/phone are NOT here by design — they only arrive when the");
    console.log("      customer types them, and the webhook + MetaLeadParser save them.\n");
  } catch (e) {
    console.log(`   ⚠️  Profile lookup failed: ${e.message}`);
    console.log("      (Sending can still work; profile lookup needs the message thread to exist.)\n");
  }

  // 2. Send the message — the actual Send API test Mark asked for.
  console.log(`2) Sending message: "${MESSAGE}"`);
  const result = await graph("me/messages", {
    method: "POST",
    body: {
      recipient: { id: PSID },
      messaging_type: "RESPONSE", // a reply within the 24h window
      message: { text: MESSAGE },
    },
  });
  console.log(`   ✅ Sent. recipient_id=${result.recipient_id} message_id=${result.message_id}\n`);

  console.log("🎉 Send API works. If the tester sees the message in Messenger, the outbound");
  console.log("   path is proven — that's Mark's green light to wire auto-reply into .NET next.\n");
  console.log("   Reminder: the conversation + contact are saved by the deployed webhook when");
  console.log("   the customer messages IN — this script only proves the Graph/outbound side.\n");
}

main().catch((e) => die(e.message));
