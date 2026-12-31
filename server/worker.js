// Max kalitlar — litsenziya serveri (Cloudflare Worker)
// Kalit birinchi faollashtirilgan Mac'ga bog'lanadi; javobda Ed25519 bilan imzolangan litsenziya qaytadi.
// Maxfiy kalit faqat shu serverning KV omborida turadi.

import ADMIN_PAGE from "./admin.html";
import { ICON_180, ICON_192, ICON_512 } from "./icons.js";
import { vapidKeys, notifyAll, subKey } from "./push.js";
import { APP_ICONS } from "./appicons.js";

// Sahifa bitta faylda yoziladi; skript CSP uchun alohida /admin.js sifatida beriladi
const ADMIN_JS = ADMIN_PAGE.split("<script>")[1].split("</script>")[0];
const ADMIN_HTML = ADMIN_PAGE.replace(/<script>[\s\S]*<\/script>/, '<script src="/admin.js"></script>');

const ALPHA = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ";
const enc = new TextEncoder();
const PRODUCTS = {
  maxclean: "Max Clean", maxdock: "Max Dock", maxdownloader: "Max Downloader",
  maxplayer: "Max Player", maxplay: "Max Play", maxzwsp: "Max ZWSP", maxrelease: "Max Release",
  maxcontrol: "Max Control", maxkronos: "Max Kronos", maxmonitoring: "Max Monitoring",
};
const DOWNLOAD = {
  maxclean: "https://github.com/maxburonov/maxclean/releases/latest/",
  maxdock: "https://github.com/maxburonov/max-dock/releases/latest/",
};

const b64url = (bytes) => btoa(String.fromCharCode(...new Uint8Array(bytes))).replace(/\+/g, "-").replace(/\//g, "_").replace(/=+$/, "");
const b64 = (bytes) => btoa(String.fromCharCode(...new Uint8Array(bytes)));
// Ekranga chiqarishda doim escape qilinadi; bu yerda faqat HTML belgilarini olib tashlaymiz (o' va g' qoladi)
const clean = (s, n) => String(s || "").replace(/[<>&\u0000-\u001f]/g, "").slice(0, n);
const now = () => Date.now();

function json(obj, status = 200) {
  return new Response(JSON.stringify(obj), {
    status,
    headers: { "content-type": "application/json; charset=utf-8", "access-control-allow-origin": "*" },
  });
}

function newKey() {
  const r = crypto.getRandomValues(new Uint8Array(12));
  const c = [...r].map((x) => ALPHA[x % ALPHA.length]).join("");
  return `MAX-${c.slice(0, 4)}-${c.slice(4, 8)}-${c.slice(8, 12)}`;
}

function normKey(k) {
  return String(k || "").toUpperCase().replace(/[^A-Z0-9]/g, "").replace(/^MAX/, "")
    .replace(/^(.{4})(.{4})(.{4}).*$/, "MAX-$1-$2-$3");
}

const expired = (rec) => rec.expires && now() > rec.expires;

async function getSigner(env) {
  const jwk = await env.DB.get("cfg:priv", "json");
  if (!jwk) return null;
  return crypto.subtle.importKey("jwk", jwk, { name: "Ed25519" }, false, ["sign"]);
}

async function setup(env) {
  const existing = await env.DB.get("cfg:pub");
  if (existing) return existing;
  const kp = await crypto.subtle.generateKey({ name: "Ed25519" }, true, ["sign", "verify"]);
  await env.DB.put("cfg:priv", JSON.stringify(await crypto.subtle.exportKey("jwk", kp.privateKey)));
  const pub = b64(await crypto.subtle.exportKey("raw", kp.publicKey));
  await env.DB.put("cfg:pub", pub);
  return pub;
}

async function signLicense(env, payload) {
  const key = await getSigner(env);
  if (!key) throw new Error("not-setup");
  const body = enc.encode(JSON.stringify(payload));
  const sig = await crypto.subtle.sign({ name: "Ed25519" }, key, body);
  return `${b64url(body)}.${b64url(sig)}`;
}

// Faoliyat jurnali (oxirgi 300 ta voqea)
async function log(env, type, key, extra = {}) {
  try {
    const list = (await env.DB.get("log", "json")) || [];
    list.unshift({ at: now(), type, key, ...extra });
    await env.DB.put("log", JSON.stringify(list.slice(0, 300)));
  } catch (e) { /* jurnal yozilmasa ham asosiy amal davom etadi */ }
}

// ---------- Admin xavfsizligi: parol + 2FA (TOTP) + sessiya + urinishlar cheklovi ----------
function safeEq(a, b) {
  const x = enc.encode(String(a)), y = enc.encode(String(b));
  let d = x.length ^ y.length;
  for (let i = 0; i < Math.max(x.length, y.length); i++) d |= (x[i] || 0) ^ (y[i] || 0);
  return d === 0;
}
const passOK = (env, pw) => !!env.ADMIN_TOKEN && safeEq(String(pw || "").trim(), String(env.ADMIN_TOKEN).trim());
const bearer = (req) => (req.headers.get("authorization") || "").replace(/^Bearer\s+/i, "").trim();
const ipOf = (req) => req.headers.get("cf-connecting-ip") || "?";

const B32 = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
function b32enc(bytes) {
  let bits = 0, val = 0, out = "";
  for (const b of bytes) { val = (val << 8) | b; bits += 8; while (bits >= 5) { out += B32[(val >>> (bits - 5)) & 31]; bits -= 5; } }
  if (bits > 0) out += B32[(val << (5 - bits)) & 31];
  return out;
}
function b32dec(s) {
  let bits = 0, val = 0; const out = [];
  for (const c of s.replace(/[^A-Z2-7]/g, "")) { val = (val << 5) | B32.indexOf(c); bits += 5; if (bits >= 8) { out.push((val >>> (bits - 8)) & 255); bits -= 8; } }
  return new Uint8Array(out);
}
async function hotp(secret, counter) {
  const key = await crypto.subtle.importKey("raw", b32dec(secret), { name: "HMAC", hash: "SHA-1" }, false, ["sign"]);
  const msg = new Uint8Array(8); let c = counter;
  for (let i = 7; i >= 0; i--) { msg[i] = c & 255; c = Math.floor(c / 256); }
  const h = new Uint8Array(await crypto.subtle.sign("HMAC", key, msg));
  const o = h[19] & 15;
  const n = ((h[o] & 127) << 24) | (h[o + 1] << 16) | (h[o + 2] << 8) | h[o + 3];
  return String(n % 1000000).padStart(6, "0");
}
/** To'g'ri bo'lsa ishlatilgan qadam raqami, aks holda -1. Bir kod ikki marta ishlamaydi. */
async function totpCheck(secret, code, last) {
  code = String(code || "").replace(/\D/g, "");
  if (code.length !== 6) return -1;
  const t = Math.floor(now() / 30000);
  for (const w of [0, -1, 1]) {
    const c = t + w;
    if (c > (last || 0) && safeEq(await hotp(secret, c), code)) return c;
  }
  return -1;
}
async function tooMany(env, ip) {
  const a = Number(await env.DB.get(`rl:${ip}`)) || 0;
  return a >= 5;
}
async function failed(env, ip, ctx) {
  const n = (Number(await env.DB.get(`rl:${ip}`)) || 0) + 1;
  await env.DB.put(`rl:${ip}`, String(n), { expirationTtl: 900 });
  if (n === 5 && ctx) ctx.waitUntil(notifyAll(env.DB, "⚠️ Kiriş bloklandi", `${ip} manzilidan 5 marta notöğri uriniş`));
}
async function newSession(env, ip, remember, ua) {
  const tok = [...crypto.getRandomValues(new Uint8Array(32))].map((x) => x.toString(16).padStart(2, "0")).join("");
  const ttl = remember ? 30 * 86400 : 12 * 3600;
  await env.DB.put(`sess:${tok}`, JSON.stringify({ ip, at: now(), until: now() + ttl * 1000, ua: clean(ua, 120) }), { expirationTtl: ttl });
  await env.DB.delete(`rl:${ip}`);
  return tok;
}
async function sessionOK(req, env) {
  const t = bearer(req);
  return /^[0-9a-f]{64}$/.test(t) && !!(await env.DB.get(`sess:${t}`));
}
async function readJSON(req) { try { return await req.json(); } catch { return {}; } }

// ---------- Ilova yangilanishlari: litsenziyali Mac'lar yangi versiyani shu serverdan oladi ----------
async function sha256hex(data) {
  const d = await crypto.subtle.digest("SHA-256", typeof data === "string" ? enc.encode(data) : data);
  return [...new Uint8Array(d)].map((x) => x.toString(16).padStart(2, "0")).join("");
}
/** Faqat faol litsenziyasi va shu Mac'i bor ilova yangilanish ola oladi. */
async function appAuth(env, b) {
  const k = normKey(b.key);
  if (!/^[0-9a-f]{64}$/.test(String(b.machine || ""))) return json({ error: "bad-machine" }, 400);
  if (!PRODUCTS[b.product]) return json({ error: "product" }, 400);
  const rec = await env.DB.get(`key:${k}`, "json");
  if (!rec || rec.revoked || expired(rec) || rec.product !== b.product) return json({ error: "denied" }, 403);
  if (!(rec.machines || []).some((x) => x.id === b.machine)) return json({ error: "denied" }, 403);
  return null;
}
/** Nashr qilish tokeni: serverda faqat xeshi turadi. Umumiy token hamma mahsulotga, mahsulot tokeni faqat o'ziga yaraydi. */
async function publishOK(env, req, product) {
  const t = bearer(req);
  if (!/^[0-9a-f]{64}$/.test(t)) return false;
  const x = await sha256hex(t), all = await env.DB.get("cfg:publish");
  if (all && safeEq(x, all)) return true;
  const own = Object.hasOwn(PRODUCTS, product) && await env.DB.get(`cfg:publish:${product}`);
  return !!own && safeEq(x, own);
}

async function allKeys(env) {
  const out = [];
  let cursor;
  do {
    const l = await env.DB.list({ prefix: "key:", cursor });
    for (const it of l.keys) {
      const rec = await env.DB.get(it.name, "json");
      if (rec) out.push({ key: it.name.slice(4), ...rec });
    }
    cursor = l.list_complete ? null : l.cursor;
  } while (cursor);
  return out.sort((a, b) => b.created - a.created);
}

async function createKey(env, { product, max, note, days }) {
  let k = newKey();
  while (await env.DB.get(`key:${k}`)) k = newKey();
  const d = Number(days) || 0;
  const rec = {
    product: String(product), max: Math.max(1, Math.min(10, Number(max) || 1)), note: clean(note, 80),
    created: now(), expires: d > 0 ? now() + d * 86400000 : 0, machines: [], revoked: false,
  };
  await env.DB.put(`key:${k}`, JSON.stringify(rec));
  return { key: k, ...rec };
}

export default {
  async fetch(req, env, ctx) {
    const url = new URL(req.url);
    const p = url.pathname;

    if (req.method === "OPTIONS" && p.startsWith("/v1/")) {
      return new Response(null, { headers: {
        "access-control-allow-origin": "*", "access-control-allow-headers": "content-type, authorization",
        "access-control-allow-methods": "GET, POST" } });
    }

    // ---------- Ilovalar uchun ----------
    if (p === "/v1/pubkey") return json({ publicKey: await env.DB.get("cfg:pub") });

    if (p === "/v1/activate" && req.method === "POST") {
      const { key, product, machine, host } = await readJSON(req);
      const k = normKey(key);
      if (!/^[0-9a-f]{64}$/.test(String(machine || ""))) return json({ error: "bad-machine" }, 400);
      const rec = await env.DB.get(`key:${k}`, "json");
      if (!rec) return json({ error: "not-found" }, 404);
      if (rec.revoked) return json({ error: "revoked" }, 403);
      if (expired(rec)) return json({ error: "expired" }, 403);
      if (rec.product !== product) return json({ error: "wrong-product" }, 403);
      rec.machines = rec.machines || [];
      let m = rec.machines.find((x) => x.id === machine);
      if (!m) {
        if (rec.machines.length >= (rec.max || 1)) {
          if (await env.DB.get(`rj:${k}`)) return json({ error: "used" }, 403);
          await env.DB.put(`rj:${k}`, "1", { expirationTtl: 600 });
          await log(env, "rejected", k, { host: clean(host, 60) });
          ctx.waitUntil(notifyAll(env.DB, "⚠️ Kalit boşqa Macʼda sinab körildi", `${k} · «${clean(host, 60) || "Mac"}» rad etildi`));
          return json({ error: "used" }, 403);
        }
        m = { id: machine, host: clean(host, 60), at: now(), seen: now() };
        rec.machines.push(m);
        await log(env, "activated", k, { host: m.host, product });
        ctx.waitUntil(notifyAll(env.DB, "Kalit faollaştirildi ✓", `${PRODUCTS[product] || product} · ${rec.note || k} — «${m.host || "Mac"}»`));
      } else {
        m.seen = now();
      }
      await env.DB.put(`key:${k}`, JSON.stringify(rec));
      const license = await signLicense(env, { k, p: product, m: machine, n: rec.note || "", t: Math.floor(now() / 1000), e: rec.expires ? Math.floor(rec.expires / 1000) : 0 });
      return json({ license, note: rec.note || "", expires: rec.expires || 0 });
    }

    if (p === "/v1/check" && req.method === "POST") {
      const { key, machine } = await readJSON(req);
      const k = normKey(key);
      const rec = await env.DB.get(`key:${k}`, "json");
      if (!rec) return json({ ok: false, revoked: false, missing: true });   // yo'qolgan yozuv litsenziyani o'chirmaydi
      if (rec.revoked || expired(rec)) return json({ ok: false, revoked: true, expired: !!expired(rec) });
      const m = (rec.machines || []).find((x) => x.id === machine);
      if (!m) return json({ ok: false, revoked: true });
      m.seen = now();
      await env.DB.put(`key:${k}`, JSON.stringify(rec));
      return json({ ok: true, revoked: false, expires: rec.expires || 0 });
    }

    // ---------- Ilova yangilanishlari ----------
    if (p === "/v1/app/latest" && req.method === "POST") {
      const b = await readJSON(req);
      const deny = await appAuth(env, b);
      if (deny) return deny;
      return json({ ok: true, meta: (await env.DB.get(`app:${b.product}:meta`, "json")) || null });
    }
    if (p === "/v1/app/chunk" && req.method === "POST") {
      const b = await readJSON(req);
      const deny = await appAuth(env, b);
      if (deny) return deny;
      const meta = await env.DB.get(`app:${b.product}:meta`, "json");
      if (!meta || meta.build !== b.build) return json({ error: "gone" }, 404);
      const buf = await env.DB.get(`app:${b.product}:${meta.build}:${Number(b.i) | 0}`, "arrayBuffer");
      if (!buf) return json({ error: "missing" }, 404);
      return new Response(buf, { headers: { "content-type": "application/octet-stream" } });
    }
    // Nashr qiluvchi Mac bir marta admin parolini beradi va token oladi (parol saqlanmaydi). Qayta olish: admin sahifada "app-reset".
    if (p === "/v1/app/claim" && req.method === "POST") {
      const ip = ipOf(req);
      if (await tooMany(env, ip)) return json({ error: "locked" }, 429);
      const b = await readJSON(req);
      if (!passOK(env, b.password)) { await failed(env, ip, ctx); return json({ error: "unauthorized" }, 401); }
      if (b.product !== undefined) {
        // Bitta mahsulot uchun token: 2FA kodi ham kerak, qayta olinsa shu mahsulotning eskisi bekor bo'ladi, boshqalarga tegmaydi
        if (!Object.hasOwn(PRODUCTS, b.product)) return json({ error: "product" }, 400);
        const t = await env.DB.get("cfg:totp", "json");
        if (!t) return json({ error: "2fa-off" }, 403);
        if (!/^\d{6}$/.test(String(b.code || "").replace(/\s/g, ""))) return json({ error: "code-needed" }, 401);
        const c = await totpCheck(t.secret, b.code, t.last);
        if (c < 0) { await failed(env, ip, ctx); return json({ error: "code" }, 401); }
        t.last = c; await env.DB.put("cfg:totp", JSON.stringify(t));
        const own = [...crypto.getRandomValues(new Uint8Array(32))].map((x) => x.toString(16).padStart(2, "0")).join("");
        await env.DB.put(`cfg:publish:${b.product}`, await sha256hex(own));
        await log(env, "app-claim", b.product, { host: ip });
        return json({ token: own });
      }
      if (await env.DB.get("cfg:publish")) return json({ error: "already" }, 409);
      const tok = [...crypto.getRandomValues(new Uint8Array(32))].map((x) => x.toString(16).padStart(2, "0")).join("");
      await env.DB.put("cfg:publish", await sha256hex(tok));
      await log(env, "app-claim", "publish", { host: ip });
      return json({ token: tok });
    }
    if (p === "/v1/app/publish" && req.method === "PUT") {
      const product = url.searchParams.get("product");
      if (!(await publishOK(env, req, product))) return json({ error: "unauthorized" }, 401);
      const build = clean(url.searchParams.get("build"), 40);
      const i = Number(url.searchParams.get("i")) | 0;
      if (!PRODUCTS[product] || !/^[0-9a-f]{6,40}$/.test(build) || i < 0 || i > 40) return json({ error: "bad" }, 400);
      const data = await req.arrayBuffer();
      if (data.byteLength < 1 || data.byteLength > 20 * 1024 * 1024) return json({ error: "size" }, 413);
      await env.DB.put(`app:${product}:${build}:${i}`, data, { expirationTtl: 60 * 86400 });
      return json({ ok: true });
    }
    if (p === "/v1/app/commit" && req.method === "POST") {
      const b = await readJSON(req);
      if (!(await publishOK(env, req, b.product))) return json({ error: "unauthorized" }, 401);
      if (!PRODUCTS[b.product] || !/^[0-9a-f]{6,40}$/.test(String(b.build)) || !/^[0-9a-f]{64}$/.test(String(b.sha256))) return json({ error: "bad" }, 400);
      const n = Number(b.n) | 0;
      for (let i = 0; i < n; i++) {
        if (!(await env.DB.get(`app:${b.product}:${b.build}:${i}`, "arrayBuffer"))) return json({ error: "missing-chunk", i }, 409);
      }
      const old = await env.DB.get(`app:${b.product}:meta`, "json");
      const meta = { build: b.build, count: Number(b.count) | 0, version: clean(b.version, 12), n, size: Number(b.size) | 0, sha256: b.sha256, notes: clean(b.notes, 400), at: now() };
      await env.DB.put(`app:${b.product}:meta`, JSON.stringify(meta));
      if (old && old.build !== b.build) for (let i = 0; i < (old.n || 0); i++) await env.DB.delete(`app:${b.product}:${old.build}:${i}`);
      await log(env, "app-publish", b.product, { build: b.build, version: meta.version });
      return json({ ok: true, meta });
    }

    // ---------- Admin ----------
    if (p === "/" || p === "/admin") {
      return new Response(ADMIN_HTML, { headers: {
        "content-type": "text/html; charset=utf-8", "x-robots-tag": "noindex", "referrer-policy": "no-referrer",
        "x-frame-options": "DENY", "cache-control": "no-store",
        "content-security-policy": "default-src 'self'; script-src 'self'; style-src 'unsafe-inline'; img-src 'self' data:; connect-src 'self'; worker-src 'self'; manifest-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'; object-src 'none'" } });
    }
    if (p === "/admin.js") {
      return new Response(ADMIN_JS, { headers: { "content-type": "text/javascript; charset=utf-8", "cache-control": "no-store", "x-content-type-options": "nosniff" } });
    }
    if (p === "/manifest.webmanifest") {
      return new Response(JSON.stringify({
        name: "Max kalitlar", short_name: "Kalitlar", start_url: "/", scope: "/", display: "standalone",
        background_color: "#050506", theme_color: "#050506",
        icons: [{ src: "/icon-192.png", sizes: "192x192", type: "image/png" }, { src: "/icon-512.png", sizes: "512x512", type: "image/png", purpose: "any maskable" }],
      }), { headers: { "content-type": "application/manifest+json" } });
    }
    const ICONS = { "/icon-192.png": ICON_192, "/icon-512.png": ICON_512, "/apple-touch-icon.png": ICON_180 };
    if (ICONS[p]) {
      return new Response(Uint8Array.from(atob(ICONS[p]), (c) => c.charCodeAt(0)), { headers: { "content-type": "image/png", "cache-control": "public, max-age=86400" } });
    }
    const ai = p.match(/^\/app\/([a-z]+)\.png$/);
    if (ai && APP_ICONS[ai[1]]) {
      return new Response(Uint8Array.from(atob(APP_ICONS[ai[1]]), (c) => c.charCodeAt(0)), { headers: { "content-type": "image/png", "cache-control": "public, max-age=604800" } });
    }
    if (p === "/sw.js") {
      return new Response(SW_JS, { headers: { "content-type": "text/javascript; charset=utf-8", "cache-control": "no-cache" } });
    }
    if (!p.startsWith("/admin/api/")) return json({ error: "not-found" }, 404);
    const a = p.slice("/admin/api/".length);
    const body = req.method === "POST" ? await readJSON(req) : {};
    const ip = ipOf(req);

    // GitHub Actions uchun: faqat ochiq kalitni qaytaradi (hech narsa o'zgartirmaydi)
    if (a === "setup" && !/^[0-9a-f]{64}$/.test(bearer(req))) {
      if (await tooMany(env, ip)) return json({ error: "locked" }, 429);
      if (!passOK(env, bearer(req))) { await failed(env, ip, ctx); return json({ error: "unauthorized" }, 401); }
      return json({ publicKey: await setup(env) });
    }

    if (a === "login" && req.method === "POST") {
      if (await tooMany(env, ip)) return json({ error: "locked" }, 429);
      if (!passOK(env, body.password)) { await failed(env, ip, ctx); await log(env, "login-fail", "admin", { host: ip }); return json({ error: "bad" }, 401); }
      const t = await env.DB.get("cfg:totp", "json");
      if (!t) {
        // 2FA hali yoqilmagan — yangi maxfiy kalit beramiz, tasdiqlangandan keyin kuchga kiradi
        let pend = await env.DB.get("cfg:totp_pending");
        if (!pend) { pend = b32enc(crypto.getRandomValues(new Uint8Array(20))); await env.DB.put("cfg:totp_pending", pend, { expirationTtl: 1800 }); }
        const uri = `otpauth://totp/Max%20kalitlar:admin?secret=${pend}&issuer=Max%20kalitlar&algorithm=SHA1&digits=6&period=30`;
        return json({ setup2fa: true, secret: pend, uri });
      }
      if (!/^\d{6}$/.test(String(body.code || "").replace(/\s/g, ""))) return json({ error: "code-needed" }, 401);
      const c = await totpCheck(t.secret, body.code, t.last);
      if (c < 0) { await failed(env, ip, ctx); await log(env, "login-fail", "admin (kod)", { host: ip }); return json({ error: "code" }, 401); }
      t.last = c; await env.DB.put("cfg:totp", JSON.stringify(t));
      await log(env, "login", "admin", { host: ip });
      ctx.waitUntil(notifyAll(env.DB, "Admin kirdi", `${ip} · ${clean(req.headers.get("user-agent"), 60)}`));
      return json({ session: await newSession(env, ip, !!body.remember, req.headers.get("user-agent")) });
    }

    if (a === "2fa-enable" && req.method === "POST") {
      if (await tooMany(env, ip)) return json({ error: "locked" }, 429);
      if (!passOK(env, body.password)) { await failed(env, ip, ctx); return json({ error: "bad" }, 401); }
      if (await env.DB.get("cfg:totp")) return json({ error: "already" }, 409);
      const pend = await env.DB.get("cfg:totp_pending");
      if (!pend) return json({ error: "setup-expired" }, 410);
      const c = await totpCheck(pend, body.code, 0);
      if (c < 0) { await failed(env, ip, ctx); return json({ error: "code" }, 401); }
      await env.DB.put("cfg:totp", JSON.stringify({ secret: pend, last: c, at: now() }));
      await env.DB.delete("cfg:totp_pending");
      await log(env, "2fa-on", "admin", { host: ip });
      return json({ session: await newSession(env, ip, !!body.remember, req.headers.get("user-agent")) });
    }

    if (!(await sessionOK(req, env))) return json({ error: "unauthorized" }, 401);

    if (a === "app-reset" && req.method === "POST") { await env.DB.delete("cfg:publish"); await log(env, "app-reset", "publish"); return json({ ok: true }); }
    if (a === "logout") { await env.DB.delete(`sess:${bearer(req)}`); return json({ ok: true }); }
    if (a === "security") {
      const l = await env.DB.list({ prefix: "sess:" });
      const cur = await env.DB.get(`sess:${bearer(req)}`, "json");
      const t = await env.DB.get("cfg:totp", "json");
      return json({ sessions: l.keys.length, until: cur && cur.until || 0, twofaSince: t && t.at || 0,
                    push: (await env.DB.list({ prefix: "push:" })).keys.length });
    }
    if (a === "logout-others" && req.method === "POST") {
      const mine = `sess:${bearer(req)}`;
      let cursor, n = 0;
      do {
        const l = await env.DB.list({ prefix: "sess:", cursor });
        for (const it of l.keys) if (it.name !== mine) { await env.DB.delete(it.name); n++; }
        cursor = l.list_complete ? null : l.cursor;
      } while (cursor);
      await log(env, "logout-others", "admin", { host: ip });
      return json({ ok: true, closed: n });
    }
    if (a === "push-key") return json({ key: (await vapidKeys(env.DB)).pub });
    if (a === "push-sub" && req.method === "POST") {
      const sub = body.sub || {};
      if (!/^https:\/\/[^\s]{10,500}$/.test(String(sub.endpoint || "")) || !sub.keys || !sub.keys.p256dh || !sub.keys.auth) return json({ error: "bad" }, 400);
      await env.DB.put(await subKey(sub.endpoint), JSON.stringify({ endpoint: sub.endpoint, keys: { p256dh: String(sub.keys.p256dh).slice(0, 200), auth: String(sub.keys.auth).slice(0, 100) }, at: now() }));
      return json({ ok: true });
    }
    if (a === "push-unsub" && req.method === "POST") {
      if (body.endpoint) await env.DB.delete(await subKey(String(body.endpoint)));
      return json({ ok: true });
    }
    if (a === "push-test" && req.method === "POST") {
      await notifyAll(env.DB, "Max kalitlar", "Bildirişnomalar işlayapti ✓");
      return json({ ok: true });
    }
    if (a === "setup") return json({ publicKey: await setup(env) });
    if (a === "keys" && req.method === "GET") return json({ keys: await allKeys(env) });
    if (a === "log") return json({ log: (await env.DB.get("log", "json")) || [] });
    if (a === "products") return json({ products: PRODUCTS, download: DOWNLOAD });

    if (a === "keys" && req.method === "POST") {
      if (!PRODUCTS[body.product]) return json({ error: "product" }, 400);
      const n = Math.max(1, Math.min(50, Number(body.count) || 1));
      const made = [];
      for (let i = 0; i < n; i++) made.push(await createKey(env, body));
      await log(env, "created", made.map((x) => x.key).join(", "), { product: body.product, note: clean(body.note, 80) });
      return json({ keys: made });
    }

    const k = normKey(body.key);
    const rec = await env.DB.get(`key:${k}`, "json");
    if (!rec) return json({ error: "not-found" }, 404);

    switch (a) {
      case "revoke": rec.revoked = true; break;
      case "restore": rec.revoked = false; break;
      case "reset": rec.machines = []; break;
      case "unbind": rec.machines = (rec.machines || []).filter((m) => m.id !== body.machine); break;
      case "update":
        if (body.note !== undefined) rec.note = clean(body.note, 80);
        if (body.max !== undefined) rec.max = Math.max(1, Math.min(10, Number(body.max) || 1));
        if (body.days !== undefined) { const d = Number(body.days) || 0; rec.expires = d > 0 ? now() + d * 86400000 : 0; }
        break;
      case "delete":
        await env.DB.delete(`key:${k}`);
        await log(env, "deleted", k);
        return json({ ok: true });
      default: return json({ error: "not-found" }, 404);
    }
    await env.DB.put(`key:${k}`, JSON.stringify(rec));
    await log(env, a, k);
    return json({ ok: true, key: k, ...rec });
  },
};

// Service worker: bildirishnomalarni ko'rsatadi, bosilganda saytni ochadi
const SW_JS = `
self.addEventListener("install", (e) => self.skipWaiting());
self.addEventListener("activate", (e) => e.waitUntil(self.clients.claim()));
self.addEventListener("fetch", () => {});
self.addEventListener("push", (e) => {
  let d = {};
  try { d = e.data ? e.data.json() : {}; } catch (_) { d = { title: "Max kalitlar", body: e.data ? e.data.text() : "" }; }
  e.waitUntil(self.registration.showNotification(d.title || "Max kalitlar", { body: d.body || "", icon: "/icon-192.png", badge: "/icon-192.png" }));
});
self.addEventListener("notificationclick", (e) => {
  e.notification.close();
  e.waitUntil(self.clients.matchAll({ type: "window", includeUncontrolled: true }).then((cs) => {
    for (const c of cs) if ("focus" in c) return c.focus();
    return self.clients.openWindow("/");
  }));
});
`;
