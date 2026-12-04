// Max kalitlar — litsenziya serveri (Cloudflare Worker)
// Kalit birinchi faollashtirilgan Mac'ga bog'lanadi; javobda Ed25519 bilan imzolangan litsenziya qaytadi.
// Maxfiy kalit faqat shu serverning KV omborida turadi.

const ALPHA = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ";
const enc = new TextEncoder();
const PRODUCTS = {
  maxclean: "Max Clean", maxdock: "Max Dock", maxdownloader: "Max Downloader",
  maxplayer: "Max Player", maxplay: "Max Play", maxzwsp: "Max ZWSP", maxrelease: "Max Release",
};
const DOWNLOAD = {
  maxclean: "https://github.com/maxburonov/maxclean/releases/latest/",
  maxdock: "https://github.com/maxburonov/max-dock/releases/latest",
};

const b64url = (bytes) => btoa(String.fromCharCode(...new Uint8Array(bytes))).replace(/\+/g, "-").replace(/\//g, "_").replace(/=+$/, "");
const b64 = (bytes) => btoa(String.fromCharCode(...new Uint8Array(bytes)));
const clean = (s, n) => String(s || "").replace(/[<>"'&]/g, "").slice(0, n);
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
  const list = (await env.DB.get("log", "json")) || [];
  list.unshift({ at: now(), type, key, ...extra });
  await env.DB.put("log", JSON.stringify(list.slice(0, 300)));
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
async function failed(env, ip) {
  await env.DB.put(`rl:${ip}`, String((Number(await env.DB.get(`rl:${ip}`)) || 0) + 1), { expirationTtl: 900 });
}
async function newSession(env, ip) {
  const tok = [...crypto.getRandomValues(new Uint8Array(32))].map((x) => x.toString(16).padStart(2, "0")).join("");
  await env.DB.put(`sess:${tok}`, JSON.stringify({ ip, at: now() }), { expirationTtl: 12 * 3600 });
  await env.DB.delete(`rl:${ip}`);
  return tok;
}
async function sessionOK(req, env) {
  const t = bearer(req);
  return /^[0-9a-f]{64}$/.test(t) && !!(await env.DB.get(`sess:${t}`));
}
async function readJSON(req) { try { return await req.json(); } catch { return {}; } }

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
  async fetch(req, env) {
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
          await log(env, "rejected", k, { host: clean(host, 60) });
          return json({ error: "used" }, 403);
        }
        m = { id: machine, host: clean(host, 60), at: now(), seen: now() };
        rec.machines.push(m);
        await log(env, "activated", k, { host: m.host, product });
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

    // ---------- Admin ----------
    if (p === "/" || p === "/admin") {
      return new Response(ADMIN_HTML, { headers: {
        "content-type": "text/html; charset=utf-8", "x-robots-tag": "noindex", "referrer-policy": "no-referrer",
        "content-security-policy": "default-src 'self'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; img-src data:; connect-src 'self'" } });
    }
    if (!p.startsWith("/admin/api/")) return json({ error: "not-found" }, 404);
    const a = p.slice("/admin/api/".length);
    const body = req.method === "POST" ? await readJSON(req) : {};
    const ip = ipOf(req);

    // GitHub Actions uchun: faqat ochiq kalitni qaytaradi (hech narsa o'zgartirmaydi)
    if (a === "setup" && !/^[0-9a-f]{64}$/.test(bearer(req))) {
      if (await tooMany(env, ip)) return json({ error: "locked" }, 429);
      if (!passOK(env, bearer(req))) { await failed(env, ip); return json({ error: "unauthorized" }, 401); }
      return json({ publicKey: await setup(env) });
    }

    if (a === "login" && req.method === "POST") {
      if (await tooMany(env, ip)) return json({ error: "locked" }, 429);
      if (!passOK(env, body.password)) { await failed(env, ip); await log(env, "login-fail", "admin", { host: ip }); return json({ error: "bad" }, 401); }
      const t = await env.DB.get("cfg:totp", "json");
      if (!t) {
        // 2FA hali yoqilmagan — yangi maxfiy kalit beramiz, tasdiqlangandan keyin kuchga kiradi
        let pend = await env.DB.get("cfg:totp_pending");
        if (!pend) { pend = b32enc(crypto.getRandomValues(new Uint8Array(20))); await env.DB.put("cfg:totp_pending", pend, { expirationTtl: 1800 }); }
        const uri = `otpauth://totp/Max%20kalitlar:admin?secret=${pend}&issuer=Max%20kalitlar&algorithm=SHA1&digits=6&period=30`;
        return json({ setup2fa: true, secret: pend, uri });
      }
      const c = await totpCheck(t.secret, body.code, t.last);
      if (c < 0) { await failed(env, ip); await log(env, "login-fail", "admin (kod)", { host: ip }); return json({ error: "code" }, 401); }
      t.last = c; await env.DB.put("cfg:totp", JSON.stringify(t));
      await log(env, "login", "admin", { host: ip });
      return json({ session: await newSession(env, ip) });
    }

    if (a === "2fa-enable" && req.method === "POST") {
      if (await tooMany(env, ip)) return json({ error: "locked" }, 429);
      if (!passOK(env, body.password)) { await failed(env, ip); return json({ error: "bad" }, 401); }
      if (await env.DB.get("cfg:totp")) return json({ error: "already" }, 409);
      const pend = await env.DB.get("cfg:totp_pending");
      const c = pend ? await totpCheck(pend, body.code, 0) : -1;
      if (c < 0) { await failed(env, ip); return json({ error: "code" }, 401); }
      await env.DB.put("cfg:totp", JSON.stringify({ secret: pend, last: c, at: now() }));
      await env.DB.delete("cfg:totp_pending");
      await log(env, "2fa-on", "admin", { host: ip });
      return json({ session: await newSession(env, ip) });
    }

    if (!(await sessionOK(req, env))) return json({ error: "unauthorized" }, 401);

    if (a === "logout") { await env.DB.delete(`sess:${bearer(req)}`); return json({ ok: true }); }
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

const ADMIN_HTML = `<!doctype html><html lang="uz"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<meta name="robots" content="noindex"><meta name="theme-color" content="#0a0a0c"><title>Max kalitlar</title><style>
*{box-sizing:border-box}body{margin:0;font-family:-apple-system,system-ui,sans-serif;color:#fff;min-height:100vh;
background:radial-gradient(900px 500px at 85% -10%,rgba(255,255,255,.06),transparent 60%),linear-gradient(180deg,#0e0e11,#08080a);background-attachment:fixed}
main{max-width:980px;margin:0 auto;padding:28px 18px 60px}
h1{font-weight:300;font-size:36px;margin:0;letter-spacing:-.5px}
.top{display:flex;align-items:center;gap:12px;margin-bottom:20px}.top .sp{flex:1}
.g{background:linear-gradient(180deg,rgba(255,255,255,.06),rgba(255,255,255,.03));border:.5px solid rgba(255,255,255,.10);border-radius:20px;padding:16px;margin-bottom:14px;box-shadow:0 12px 40px rgba(0,0,0,.4)}
input,select{background:rgba(255,255,255,.06);border:.5px solid rgba(255,255,255,.14);color:#fff;border-radius:12px;padding:11px 12px;font-size:14.5px;width:100%;font-family:inherit}
input::placeholder{color:rgba(255,255,255,.4)}input:focus,select:focus{outline:none;border-color:rgba(255,255,255,.4)}select option{color:#000}
.row{display:flex;gap:10px;flex-wrap:wrap}.row>*{flex:1;min-width:130px}
button{border:0;border-radius:999px;padding:11px 20px;font-weight:600;font-size:14.5px;color:#0a0a0c;background:#fff;cursor:pointer;box-shadow:0 6px 20px rgba(0,0,0,.4);white-space:nowrap;font-family:inherit}
.b2{color:#fff;background:rgba(255,255,255,.08);border:.5px solid rgba(255,255,255,.16);box-shadow:none;padding:7px 12px;font-size:12.5px;font-weight:500}
.b2:hover{background:rgba(255,255,255,.15)}.red{color:#ff8a9b}
.k{font:600 16px ui-monospace,Menlo,monospace;letter-spacing:.8px;cursor:pointer;color:#fff}.m{color:rgba(255,255,255,.62);font-size:13px}
.stats{display:grid;grid-template-columns:repeat(4,1fr);gap:10px;margin-bottom:14px}
.st{padding:14px 16px}.st b{display:block;font-size:28px;font-weight:300}.st span{font-size:12.5px;color:rgba(255,255,255,.6)}
.it{padding:14px 4px;border-top:.5px solid rgba(255,255,255,.08)}.it:first-child{border:0}
.ih{display:flex;align-items:center;gap:10px;flex-wrap:wrap}.ih .sp{flex:1;min-width:10px}
.tag{font-size:11.5px;padding:3px 9px;border-radius:99px;background:rgba(255,255,255,.08);white-space:nowrap}
.t-ok{background:rgba(48,209,88,.16);color:#7ee2a0}.t-no{background:rgba(255,69,58,.18);color:#ff9a92}.t-wait{background:rgba(255,214,10,.14);color:#ffe27a}
.mac{display:flex;align-items:center;gap:8px;margin-top:8px;padding:8px 10px;border-radius:12px;background:rgba(255,255,255,.04);font-size:13px}
.tabs{display:flex;gap:6px;flex-wrap:wrap;margin-bottom:12px}.tab{padding:7px 13px;border-radius:99px;font-size:13px;background:rgba(255,255,255,.06);cursor:pointer;border:.5px solid rgba(255,255,255,.14)}
.tab.on{background:#fff;color:#0a0a0c;font-weight:600}
.new{display:none;margin-top:14px;padding:14px;border-radius:16px;background:rgba(255,255,255,.06);border:.5px solid rgba(255,255,255,.3)}
.lg{font-size:13px;padding:8px 0;border-top:.5px solid rgba(255,255,255,.07);display:flex;gap:10px}.lg:first-child{border:0}
.toast{position:fixed;left:50%;bottom:24px;transform:translateX(-50%);background:#fff;color:#0a0a0c;padding:10px 18px;border-radius:99px;font-weight:600;font-size:14px;opacity:0;transition:.2s;pointer-events:none}
.toast.on{opacity:1}
@media(max-width:640px){.stats{grid-template-columns:repeat(2,1fr)}h1{font-size:30px}}
</style></head><body><main>
<div class="top"><h1>Max kalitlar</h1><div class="sp"></div><button class="b2" id="out" style="display:none" onclick="logout()">Chiqish</button></div>
<div class="g" id="login"><div class="row"><input id="tok" type="password" placeholder="Admin paroli" autocomplete="current-password" onkeydown="if(event.key=='Enter')save()"><input id="code" inputmode="numeric" autocomplete="one-time-code" maxlength="6" placeholder="2FA kodi (6 raqam)" style="max-width:200px" onkeydown="if(event.key=='Enter')save()"><button onclick="save()">Kirish</button></div>
<div id="tfa" style="display:none;margin-top:16px;line-height:1.6">
<b>Ikki bosqichli himoyani yoqing</b><br>
<span class="m">1) Telefondagi Google Authenticator / Authy'da yoki Mac'dagi «Parollar» ilovasida yangi kod qo'shing va shu kalitni kiriting:</span><br>
<span class="k" id="tsec" style="font-size:18px;letter-spacing:2px" onclick="copy(this.dataset.s,'Kalit nusxalandi')"></span>
<a id="turi" class="b2" style="margin-left:10px;text-decoration:none;display:inline-block">Mac «Parollar»ga qo'shish</a><br>
<span class="m">2) Ilova ko'rsatgan 6 xonali kodni yuqoridagi «2FA kodi» maydoniga yozib, «Kirish»ni bosing.</span></div>
<div id="lerr" style="color:#ff6b6b;margin-top:10px;display:none"></div></div>
<div id="app" style="display:none">
 <div class="stats" id="stats"></div>
 <div class="g"><div class="row">
  <select id="prod"></select>
  <select id="max"><option value="1">1 ta Mac</option><option value="2">2 ta Mac</option><option value="3">3 ta Mac</option><option value="5">5 ta Mac</option></select>
  <select id="days"><option value="0">Muddatsiz</option><option value="7">7 kun (sinov)</option><option value="30">30 kun</option><option value="90">3 oy</option><option value="365">1 yil</option></select>
 </div><div class="row" style="margin-top:10px">
  <input id="note" placeholder="Kimga (masalan: Aziz aka)" style="flex:3">
  <select id="count" style="flex:1"><option value="1">1 ta kalit</option><option value="5">5 ta</option><option value="10">10 ta</option></select>
  <button onclick="create()" style="flex:0">Kalit yaratish</button>
 </div>
 <div class="new" id="new"><div class="m">Yangi kalit — bosib nusxalang yoki yuboring:</div><div id="newk" style="margin-top:8px"></div></div></div>
 <div class="g">
  <div class="row" style="margin-bottom:10px"><input id="q" placeholder="Qidirish: kalit, ism yoki Mac nomi" oninput="render()" style="flex:3">
  <select id="fp" onchange="render()" style="flex:1"><option value="">Barcha dasturlar</option></select></div>
  <div class="tabs" id="tabs"></div>
  <div id="list" class="m">Yuklanmoqda…</div>
  <div style="margin-top:12px;display:flex;gap:8px"><button class="b2" onclick="csv()">CSV yuklab olish</button><button class="b2" onclick="load()">Yangilash</button></div>
 </div>
 <div class="g"><div style="font-weight:600;margin-bottom:6px">Faoliyat</div><div id="log" class="m"></div></div>
</div>
<div class="toast" id="toast"></div>
</main><script>
const esc=s=>String(s==null?"":s).replace(/[&<>"']/g,c=>"&#"+c.charCodeAt(0)+";");
let KEYS=[],PROD={},DL={},TAB="all";
try{localStorage.removeItem("t")}catch(e){}
const H=()=>({authorization:"Bearer "+sessionStorage.t,"content-type":"application/json"});
function toast(t){const e=document.getElementById("toast");e.textContent=t;e.classList.add("on");setTimeout(()=>e.classList.remove("on"),1600)}
let SETUP=false;
function lerrShow(t){lerr.textContent=t;lerr.style.display="block"}
async function save(){const pw=tok.value.trim(),c=code.value.replace(/\\D/g,"");if(!pw)return;
 if((SETUP||tfa.dataset.n)&&c.length!=6){lerrShow("6 xonali kodni kiriting");return}
 const r=await fetch("/admin/api/"+(SETUP?"2fa-enable":"login"),{method:"POST",headers:{"content-type":"application/json"},body:JSON.stringify({password:pw,code:c})});
 const j=await r.json().catch(()=>({}));
 if(j.session){sessionStorage.t=j.session;tok.value="";code.value="";init();return}
 if(j.setup2fa){SETUP=true;tsec.textContent=j.secret.replace(/(.{4})/g,"$1 ").trim();tsec.dataset.s=j.secret;turi.href=j.uri;tfa.style.display="block";lerr.style.display="none";code.focus();return}
 if(j.error=="code")tfa.dataset.n="1";code.value="";
 lerrShow({bad:"Parol noto'g'ri.",code:"2FA kodi noto'g'ri yoki eskirgan. Ilovadagi yangi kodni kiriting.",locked:"Juda ko'p noto'g'ri urinish. 15 daqiqadan keyin qayta urinib ko'ring.",already:"2FA allaqachon yoqilgan. Sahifani yangilang."}[j.error]||"Kirib bo'lmadi.")}
async function logout(){try{await fetch("/admin/api/logout",{method:"POST",headers:H()})}catch(e){}sessionStorage.removeItem("t");location.reload()}
async function api(p,b){const r=await fetch("/admin/api/"+p,{method:b?"POST":"GET",headers:H(),body:b?JSON.stringify(b):undefined});if(r.status==401){sessionStorage.removeItem("t");login.style.display="";app.style.display="none";out.style.display="none";lerrShow("Sessiya tugadi, qayta kiring.");throw new Error("401")}return r.json()}
async function init(){if(!sessionStorage.t)return;
 try{await api("setup",{})}catch(e){return}
 lerr.style.display="none";login.style.display="none";app.style.display="block";out.style.display="";const pr=await api("products");PROD=pr.products;DL=pr.download||{};
 prod.innerHTML=Object.entries(PROD).map(([k,v])=>'<option value="'+k+'">'+esc(v)+'</option>').join("");
 fp.innerHTML='<option value="">Barcha dasturlar</option>'+prod.innerHTML;load()}
function status(x){if(x.revoked)return["no","Bekor"];if(x.expires&&Date.now()>x.expires)return["no","Muddati o'tgan"];if(!x.machines.length)return["wait","Ishlatilmagan"];return["ok","Faol"]}
const d=t=>t?new Date(t).toLocaleDateString("uz-UZ",{day:"2-digit",month:"2-digit",year:"numeric"}):"—";
const ago=t=>{if(!t)return"—";const s=(Date.now()-t)/1000;if(s<3600)return Math.max(1,Math.round(s/60))+" daq oldin";if(s<86400)return Math.round(s/3600)+" soat oldin";return Math.round(s/86400)+" kun oldin"};
function msg(x){return (DL[x.product]?DL[x.product]+"\\n":"")+(PROD[x.product]||x.product)+" kalitingiz: "+x.key}
function tgText(x){return (PROD[x.product]||x.product)+" kalitingiz: "+x.key}
function copy(t,m){navigator.clipboard.writeText(t).then(()=>toast(m||"Nusxalandi"))}
function share(k){const x=KEYS.find(y=>y.key==k);window.open("https://t.me/share/url?url="+encodeURIComponent(DL[x.product]||"")+"&text="+encodeURIComponent(tgText(x)),"_blank")}
async function create(){const j=await api("keys",{product:prod.value,max:max.value,note:note.value,days:days.value,count:count.value});
 if(j.keys){document.getElementById("new").style.display="block";
 newk.innerHTML=j.keys.map(x=>'<div class="ih" style="margin:6px 0"><span class="k" onclick="copy(\\''+x.key+'\\')">'+x.key+'</span><div class="sp"></div><button class="b2" onclick="copy(msg(KEYS.find(y=>y.key==\\''+x.key+'\\')),\\'Xabar nusxalandi\\')">Xabar bilan nusxalash</button><button class="b2" onclick="share(\\''+x.key+'\\')">Telegram</button></div>').join("");
 if(j.keys.length==1)copy(j.keys[0].key,"Kalit nusxalandi");note.value="";await load()}}
async function act(a,k,extra){const map={revoke:k+" bekor qilinsinmi?",reset:"Barcha Mac'lar bo'shatilsinmi? Ular litsenziyani yo'qotadi.",delete:k+" butunlay o'chirilsinmi?"};
 if(map[a]&&!confirm(map[a]))return;await api(a,Object.assign({key:k},extra||{}));toast("Bajarildi");load()}
function editKey(k){const x=KEYS.find(y=>y.key==k);const n=prompt("Kimga:",x.note||"");if(n===null)return;const m=prompt("Nechta Mac (1–10):",x.max);if(m===null)return;
 const dd=prompt("Muddat necha kun (0 = muddatsiz, bugundan boshlab):",x.expires?Math.max(0,Math.ceil((x.expires-Date.now())/86400000)):0);if(dd===null)return;act("update",k,{note:n,max:m,days:dd})}
async function load(){const j=await api("keys");KEYS=j.keys||[];stats();render();const l=await api("log");
 const names={login:"admin kirdi","login-fail":"⚠️ admin kirishda xato","2fa-on":"2FA yoqildi",activated:"faollashtirildi",rejected:"rad etildi (boshqa Mac)",created:"yaratildi",revoke:"bekor qilindi",restore:"tiklandi",reset:"Mac'lar bo'shatildi",unbind:"Mac olib tashlandi",update:"o'zgartirildi",deleted:"o'chirildi"};
 document.getElementById("log").innerHTML=(l.log||[]).slice(0,25).map(e=>'<div class="lg"><span style="min-width:110px">'+ago(e.at)+'</span><span>'+esc(e.key)+' — '+esc(names[e.type]||e.type)+(e.host?' · '+esc(e.host):'')+'</span></div>').join("")||"Hali faoliyat yo'q"}
function stats(){const c={all:KEYS.length,ok:0,wait:0,no:0};KEYS.forEach(x=>c[status(x)[0]]++);
 document.getElementById("stats").innerHTML=[["Jami kalit",c.all],["Faol",c.ok],["Ishlatilmagan",c.wait],["Bekor / muddati o'tgan",c.no]].map(s=>'<div class="g st"><b>'+s[1]+'</b><span>'+s[0]+'</span></div>').join("");
 tabs.innerHTML=[["all","Hammasi"],["ok","Faol"],["wait","Ishlatilmagan"],["no","Bekor"]].map(t=>'<span class="tab '+(TAB==t[0]?"on":"")+'" onclick="TAB=\\''+t[0]+'\\';stats();render()">'+t[1]+' · '+c[t[0]]+'</span>').join("")}
function render(){const q=document.getElementById("q").value.toLowerCase();const f=fp.value;
 const rows=KEYS.filter(x=>(!f||x.product==f)&&(TAB=="all"||status(x)[0]==TAB)&&(!q||(x.key+" "+(x.note||"")+" "+x.machines.map(m=>m.host).join(" ")).toLowerCase().includes(q)));
 if(!rows.length){list.innerHTML="Hech narsa topilmadi";return}
 list.innerHTML=rows.map(x=>{const s=status(x);return '<div class="it"><div class="ih"><span class="k" title="Nusxalash" onclick="copy(\\''+x.key+'\\')">'+esc(x.key)+'</span><span class="tag t-'+s[0]+'">'+s[1]+'</span><span class="tag">'+esc(PROD[x.product]||x.product)+'</span><div class="sp"></div>'+
 '<button class="b2" onclick="copy(msg(KEYS.find(y=>y.key==\\''+x.key+'\\')),\\'Xabar nusxalandi\\')">Xabar</button><button class="b2" onclick="share(\\''+x.key+'\\')">Telegram</button><button class="b2" onclick="editKey(\\''+x.key+'\\')">Tahrirlash</button>'+
 (x.revoked?'<button class="b2" onclick="act(\\'restore\\',\\''+x.key+'\\')">Tiklash</button>':'<button class="b2 red" onclick="act(\\'revoke\\',\\''+x.key+'\\')">Bekor</button>')+'<button class="b2 red" onclick="act(\\'delete\\',\\''+x.key+'\\')">O\\'chirish</button></div>'+
 '<div class="m" style="margin-top:6px">'+esc(x.note||"Ism yozilmagan")+' · '+x.machines.length+'/'+x.max+' Mac · yaratilgan '+d(x.created)+(x.expires?' · muddat: '+d(x.expires):' · muddatsiz')+'</div>'+
 x.machines.map(m=>'<div class="mac">💻 <b>'+esc(m.host||"Mac")+'</b><span class="m">faollashgan '+d(m.at)+' · oxirgi aloqa '+ago(m.seen||m.at)+'</span><div style="flex:1"></div><button class="b2" onclick="act(\\'unbind\\',\\''+x.key+'\\',{machine:\\''+m.id+'\\'})">Olib tashlash</button></div>').join("")+'</div>'}).join("")}
function csv(){const r=[["kalit","dastur","kimga","holat","mac_soni","max","yaratilgan","muddat","maclar"]].concat(KEYS.map(x=>[x.key,PROD[x.product]||x.product,x.note||"",status(x)[1],x.machines.length,x.max,d(x.created),x.expires?d(x.expires):"muddatsiz",x.machines.map(m=>m.host).join("; ")]));
 const b=new Blob([r.map(l=>l.map(v=>'"'+String(v).replace(/"/g,'""')+'"').join(",")).join("\\n")],{type:"text/csv"});const a=document.createElement("a");a.href=URL.createObjectURL(b);a.download="max-kalitlar.csv";a.click()}
init()</script></body></html>`;
