// Web Push (RFC 8291 aes128gcm + RFC 8292 VAPID) — tashqi kutubxonasiz, faqat WebCrypto
const enc = new TextEncoder();

export const b64u = (buf) => btoa(String.fromCharCode(...new Uint8Array(buf))).replace(/\+/g, "-").replace(/\//g, "_").replace(/=+$/, "");
export function unb64u(s) {
  s = String(s).replace(/-/g, "+").replace(/_/g, "/");
  while (s.length % 4) s += "=";
  return Uint8Array.from(atob(s), (c) => c.charCodeAt(0));
}
const cat = (...a) => { const o = new Uint8Array(a.reduce((n, x) => n + x.length, 0)); let i = 0; for (const x of a) { o.set(x, i); i += x.length; } return o; };

async function hmac(key, data) {
  const k = await crypto.subtle.importKey("raw", key, { name: "HMAC", hash: "SHA-256" }, false, ["sign"]);
  return new Uint8Array(await crypto.subtle.sign("HMAC", k, data));
}
// HKDF (bitta blok yetarli: chiqish ≤ 32 bayt)
async function hkdf(salt, ikm, info, len) {
  const prk = await hmac(salt, ikm);
  return (await hmac(prk, cat(info, new Uint8Array([1])))).slice(0, len);
}

/** VAPID kalit juftligi (KV'da saqlanadi) */
export async function vapidKeys(DB) {
  let v = await DB.get("cfg:vapid", "json");
  if (!v) {
    const kp = await crypto.subtle.generateKey({ name: "ECDSA", namedCurve: "P-256" }, true, ["sign", "verify"]);
    v = { priv: await crypto.subtle.exportKey("jwk", kp.privateKey), pub: b64u(await crypto.subtle.exportKey("raw", kp.publicKey)) };
    await DB.put("cfg:vapid", JSON.stringify(v));
  }
  return v;
}

async function vapidAuth(v, endpoint) {
  const aud = new URL(endpoint).origin;
  const head = b64u(enc.encode(JSON.stringify({ typ: "JWT", alg: "ES256" })));
  const body = b64u(enc.encode(JSON.stringify({ aud, exp: Math.floor(Date.now() / 1000) + 12 * 3600, sub: "mailto:admin@maxsoft.workers.dev" })));
  const key = await crypto.subtle.importKey("jwk", v.priv, { name: "ECDSA", namedCurve: "P-256" }, false, ["sign"]);
  const sig = await crypto.subtle.sign({ name: "ECDSA", hash: "SHA-256" }, key, enc.encode(`${head}.${body}`));
  return `vapid t=${head}.${body}.${b64u(sig)}, k=${v.pub}`;
}

/** Xabarni shifrlaydi (aes128gcm). Test uchun ham eksport qilinadi. */
export async function encryptPayload(sub, payload, saltIn, ephemeral) {
  const ua = unb64u(sub.keys.p256dh), auth = unb64u(sub.keys.auth);
  const kp = ephemeral || await crypto.subtle.generateKey({ name: "ECDH", namedCurve: "P-256" }, true, ["deriveBits"]);
  const asPub = new Uint8Array(await crypto.subtle.exportKey("raw", kp.publicKey));
  const uaKey = await crypto.subtle.importKey("raw", ua, { name: "ECDH", namedCurve: "P-256" }, false, []);
  const secret = new Uint8Array(await crypto.subtle.deriveBits({ name: "ECDH", public: uaKey }, kp.privateKey, 256));
  const ikm = await hkdf(auth, secret, cat(enc.encode("WebPush: info\0"), ua, asPub), 32);
  const salt = saltIn || crypto.getRandomValues(new Uint8Array(16));
  const cek = await hkdf(salt, ikm, enc.encode("Content-Encoding: aes128gcm\0"), 16);
  const nonce = await hkdf(salt, ikm, enc.encode("Content-Encoding: nonce\0"), 12);
  const key = await crypto.subtle.importKey("raw", cek, "AES-GCM", false, ["encrypt"]);
  const ct = new Uint8Array(await crypto.subtle.encrypt({ name: "AES-GCM", iv: nonce }, key, cat(enc.encode(payload), new Uint8Array([2]))));
  const hdr = new Uint8Array(21); hdr.set(salt, 0); new DataView(hdr.buffer).setUint32(16, 4096); hdr[20] = asPub.length;
  return cat(hdr, asPub, ct);
}

/** Barcha obunachilarga yuboradi; eskirgan obunalarni o'chiradi */
export async function notifyAll(DB, title, body) {
  const l = await DB.list({ prefix: "push:" });
  if (!l.keys.length) return;
  const v = await DB.get("cfg:vapid", "json");   // kalit faqat push-key'da yaratiladi
  if (!v) return;
  const payload = JSON.stringify({ title, body });
  await Promise.all(l.keys.map(async (it) => {
    const sub = await DB.get(it.name, "json");
    if (!sub || !sub.endpoint) return;
    try {
      const r = await fetch(sub.endpoint, {
        method: "POST",
        headers: { authorization: await vapidAuth(v, sub.endpoint), "content-encoding": "aes128gcm",
                   "content-type": "application/octet-stream", ttl: "86400", urgency: "high" },
        body: await encryptPayload(sub, payload),
      });
      if (r.status === 404 || r.status === 410) await DB.delete(it.name);
    } catch (e) { /* tarmoq xatosi — keyingi safar */ }
  }));
}

export async function subKey(endpoint) {
  const h = new Uint8Array(await crypto.subtle.digest("SHA-256", enc.encode(endpoint)));
  return "push:" + [...h.slice(0, 12)].map((x) => x.toString(16).padStart(2, "0")).join("");
}
