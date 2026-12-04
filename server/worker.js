// Max litsenziya serveri (Cloudflare Worker)
// Kalit birinchi faollashtirilgan Mac'ga bog'lanadi, javobda Ed25519 bilan imzolangan litsenziya qaytadi.
// Maxfiy kalit faqat shu serverning KV omborida turadi — hech qayerga chiqmaydi.

const ALPHA = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ";
const enc = new TextEncoder();

function b64url(bytes) {
  let s = btoa(String.fromCharCode(...new Uint8Array(bytes)));
  return s.replace(/\+/g, "-").replace(/\//g, "_").replace(/=+$/, "");
}
function b64(bytes) { return btoa(String.fromCharCode(...new Uint8Array(bytes))); }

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

async function getSigner(env) {
  const jwk = await env.DB.get("cfg:priv", "json");
  if (!jwk) return null;
  return crypto.subtle.importKey("jwk", jwk, { name: "Ed25519" }, false, ["sign"]);
}

async function setup(env) {
  const existing = await env.DB.get("cfg:pub");
  if (existing) return existing;
  const kp = await crypto.subtle.generateKey({ name: "Ed25519" }, true, ["sign", "verify"]);
  const priv = await crypto.subtle.exportKey("jwk", kp.privateKey);
  const pub = b64(await crypto.subtle.exportKey("raw", kp.publicKey));
  await env.DB.put("cfg:priv", JSON.stringify(priv));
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

function authed(req, env) {
  const h = req.headers.get("authorization") || "";
  return env.ADMIN_TOKEN && h === `Bearer ${env.ADMIN_TOKEN}`;
}

async function readJSON(req) {
  try { return await req.json(); } catch { return {}; }
}

export default {
  async fetch(req, env) {
    const url = new URL(req.url);
    const p = url.pathname;

    if (req.method === "OPTIONS") {
      return new Response(null, { headers: {
        "access-control-allow-origin": "*", "access-control-allow-headers": "content-type, authorization",
        "access-control-allow-methods": "GET, POST" } });
    }

    // ---- Ilovalar uchun ----
    if (p === "/v1/pubkey") return json({ publicKey: await env.DB.get("cfg:pub") });

    if (p === "/v1/activate" && req.method === "POST") {
      const { key, product, machine, host } = await readJSON(req);
      const k = normKey(key);
      if (!/^[0-9a-f]{64}$/.test(String(machine || ""))) return json({ error: "bad-machine" }, 400);
      const rec = await env.DB.get(`key:${k}`, "json");
      if (!rec) return json({ error: "not-found" }, 404);
      if (rec.revoked) return json({ error: "revoked" }, 403);
      if (rec.product !== product) return json({ error: "wrong-product" }, 403);
      rec.machines = rec.machines || [];
      if (!rec.machines.find((m) => m.id === machine)) {
        if (rec.machines.length >= (rec.max || 1)) return json({ error: "used" }, 403);
        rec.machines.push({ id: machine, host: String(host || "").replace(/[<>"'&]/g, "").slice(0, 60), at: Date.now() });
        await env.DB.put(`key:${k}`, JSON.stringify(rec));
      }
      const license = await signLicense(env, { k, p: product, m: machine, n: rec.note || "", t: Math.floor(Date.now() / 1000) });
      return json({ license, note: rec.note || "" });
    }

    if (p === "/v1/check" && req.method === "POST") {
      const { key, machine } = await readJSON(req);
      const rec = await env.DB.get(`key:${normKey(key)}`, "json");
      if (!rec) return json({ ok: false, revoked: false, missing: true });   // yo'qolgan yozuv litsenziyani o'chirmaydi
      if (rec.revoked) return json({ ok: false, revoked: true });
      const bound = (rec.machines || []).some((m) => m.id === machine);
      return json({ ok: bound, revoked: !bound });
    }

    // ---- Admin ----
    if (p === "/" || p === "/admin") {
      return new Response(ADMIN_HTML, { headers: { "content-type": "text/html; charset=utf-8" } });
    }
    if (p.startsWith("/admin/api/")) {
      if (!authed(req, env)) return json({ error: "unauthorized" }, 401);
      if (p === "/admin/api/setup" && req.method === "POST") return json({ publicKey: await setup(env) });
      if (p === "/admin/api/keys" && req.method === "POST") {
        const { product, max, note } = await readJSON(req);
        if (!product) return json({ error: "product" }, 400);
        let k = newKey();
        while (await env.DB.get(`key:${k}`)) k = newKey();
        const rec = { product: String(product), max: Math.max(1, Math.min(10, Number(max) || 1)), note: String(note || "").replace(/[<>"'&]/g, "").slice(0, 80),
          created: Date.now(), machines: [], revoked: false };
        await env.DB.put(`key:${k}`, JSON.stringify(rec));
        return json({ key: k, ...rec });
      }
      if (p === "/admin/api/keys" && req.method === "GET") {
        const out = [];
        let cursor;
        do {
          const l = await env.DB.list({ prefix: "key:", cursor });
          for (const it of l.keys) out.push({ key: it.name.slice(4), ...(await env.DB.get(it.name, "json")) });
          cursor = l.list_complete ? null : l.cursor;
        } while (cursor);
        out.sort((a, b) => b.created - a.created);
        return json({ keys: out });
      }
      if ((p === "/admin/api/revoke" || p === "/admin/api/restore" || p === "/admin/api/reset") && req.method === "POST") {
        const { key } = await readJSON(req);
        const k = normKey(key);
        const rec = await env.DB.get(`key:${k}`, "json");
        if (!rec) return json({ error: "not-found" }, 404);
        if (p.endsWith("revoke")) rec.revoked = true;
        if (p.endsWith("restore")) rec.revoked = false;
        if (p.endsWith("reset")) rec.machines = [];
        await env.DB.put(`key:${k}`, JSON.stringify(rec));
        return json({ ok: true, key: k, ...rec });
      }
    }
    return json({ error: "not-found" }, 404);
  },
};

const ADMIN_HTML = `<!doctype html><html lang="uz"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>Max kalitlar</title><style>
*{box-sizing:border-box}body{margin:0;font-family:-apple-system,system-ui,sans-serif;color:#fff;min-height:100vh;
background:radial-gradient(800px 500px at 90% 0,#7a2fb8,transparent 60%),linear-gradient(160deg,#4a1a8c,#2a0f5e 45%,#160840)}
main{max-width:760px;margin:0 auto;padding:28px 18px}h1{font-weight:300;font-size:34px;margin:0 0 18px}
.g{background:linear-gradient(180deg,rgba(255,255,255,.13),rgba(255,255,255,.05));border:.5px solid rgba(255,255,255,.22);border-radius:20px;padding:16px;margin-bottom:14px}
input,select{background:rgba(255,255,255,.1);border:.5px solid rgba(255,255,255,.25);color:#fff;border-radius:12px;padding:11px 12px;font-size:15px;width:100%}
select option{color:#000}.row{display:flex;gap:10px;flex-wrap:wrap}.row>*{flex:1;min-width:140px}
button{border:0;border-radius:999px;padding:12px 20px;font-weight:600;font-size:15px;color:#fff;background:linear-gradient(90deg,#c026d3,#db2777);cursor:pointer}
button.g2{background:rgba(255,255,255,.12);border:.5px solid rgba(255,255,255,.25);padding:7px 12px;font-size:13px;font-weight:500}
.k{font:600 17px ui-monospace,Menlo,monospace;letter-spacing:1px}.m{color:rgba(235,220,255,.72);font-size:13px}
.it{display:flex;align-items:center;gap:10px;padding:12px 4px;border-top:.5px solid rgba(255,255,255,.12)}.it:first-child{border:0}
.tag{font-size:12px;padding:3px 9px;border-radius:99px;background:rgba(255,255,255,.12)}.r{background:rgba(255,80,110,.35)}
#new{display:none}</style></head><body><main>
<h1>Max kalitlar</h1>
<div class="g" id="login"><div class="row"><input id="tok" type="password" placeholder="Admin paroli"><button onclick="save()">Kirish</button></div></div>
<div id="app" style="display:none">
<div class="g"><div class="row">
<select id="prod"><option value="maxclean">Max Clean</option><option value="maxdock">Max Dock</option><option value="maxdownloader">Max Downloader</option><option value="maxplayer">Max Player</option><option value="maxplay">Max Play</option><option value="maxzwsp">Max ZWSP</option></select>
<select id="max"><option value="1">1 ta Mac</option><option value="2">2 ta Mac</option><option value="3">3 ta Mac</option></select>
<input id="note" placeholder="Kimga (masalan: Aziz aka)"></div>
<div style="margin-top:12px;display:flex;gap:10px;align-items:center"><button onclick="create()">Kalit yaratish</button><span class="m" id="msg"></span></div>
<div id="new" class="g" style="margin:14px 0 0"><div class="m">Yangi kalit — nusxalab yuboring:</div><div class="k" id="newk" style="margin-top:6px"></div></div></div>
<div class="g"><div id="list" class="m">Yuklanmoqda…</div></div></div>
</main><script>
const esc=s=>String(s==null?"":s).replace(/[&<>"']/g,c=>"&#"+c.charCodeAt(0)+";");
const H=()=>({authorization:"Bearer "+localStorage.t,"content-type":"application/json"});
function save(){localStorage.t=document.getElementById("tok").value;init()}
async function api(p,b){const r=await fetch(p,{method:b?"POST":"GET",headers:H(),body:b?JSON.stringify(b):undefined});if(r.status==401){localStorage.removeItem("t");location.reload()}return r.json()}
async function init(){if(!localStorage.t)return;document.getElementById("login").style.display="none";document.getElementById("app").style.display="block";await api("/admin/api/setup",{});load()}
async function create(){const j=await api("/admin/api/keys",{product:prod.value,max:max.value,note:note.value});
if(j.key){document.getElementById("new").style.display="block";newk.textContent=j.key;navigator.clipboard&&navigator.clipboard.writeText(j.key);msg.textContent="Nusxalandi";note.value="";load()}}
async function act(a,k){if(a=="revoke"&&!confirm(k+" bekor qilinsinmi?"))return;await api("/admin/api/"+a,{key:k});load()}
const names={maxclean:"Max Clean",maxdock:"Max Dock",maxdownloader:"Max Downloader",maxplayer:"Max Player",maxplay:"Max Play",maxzwsp:"Max ZWSP"};
async function load(){const j=await api("/admin/api/keys");const L=document.getElementById("list");
if(!j.keys||!j.keys.length){L.textContent="Hali kalit yo'q";return}
L.innerHTML=j.keys.map(x=>'<div class="it"><div style="flex:1"><div class="k">'+esc(x.key)+'</div><div class="m">'+esc(names[x.product]||x.product)+' · '+esc(x.note||"—")+' · '+x.machines.length+'/'+x.max+' Mac'+(x.machines.length?' · '+x.machines.map(m=>esc(m.host)).join(", "):'')+'</div></div>'+
(x.revoked?'<span class="tag r">bekor</span><button class="g2" onclick="act(\\'restore\\',\\''+x.key+'\\')">Tiklash</button>':
'<button class="g2" onclick="act(\\'reset\\',\\''+x.key+'\\')">Mac\\'ni bo\\'shatish</button><button class="g2" onclick="act(\\'revoke\\',\\''+x.key+'\\')">Bekor</button>')+'</div>').join("")}
init()</script></body></html>`;
