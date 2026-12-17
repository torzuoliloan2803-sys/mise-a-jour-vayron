const crypto = require('crypto');
const config = require('./config');

const TYPES = { none: 'Aucune', one_time: 'Usage unique', week: '1 semaine', month: '1 mois', lifetime: 'À vie' };
const ALPHABET = 'ABCDEFGHJKLMNPQRSTUVWXYZ23456789'; // 32 caractères, sans I/O/0/1 ambigus
const KEY_RE = /^VAYR-[A-Z2-9]{5}(-[A-Z2-9]{5}){3}$/;

const enabled = () => !!(config.supabase.url && config.supabase.serviceKey);
const normalize = (k) => String(k || '').trim().toUpperCase();
const validKey = (k) => KEY_RE.test(normalize(k));

/** VAYR-XXXXX-XXXXX-XXXXX-XXXXX : 20 caractères aléatoires (100 bits), générés avec crypto. */
function genKey() {
  const g = () => Array.from(crypto.randomBytes(5), (b) => ALPHABET[b % 32]).join('');
  return `VAYR-${g()}-${g()}-${g()}-${g()}`;
}

async function sb(path, { method = 'GET', body, prefer } = {}) {
  if (!enabled()) throw new Error('Supabase non configuré (SUPABASE_URL / SUPABASE_SERVICE_KEY)');
  const k = config.supabase.serviceKey;
  const r = await fetch(`${config.supabase.url}/rest/v1/${path}`, {
    method,
    headers: { apikey: k, Authorization: `Bearer ${k}`, 'Content-Type': 'application/json', ...(prefer ? { Prefer: prefer } : {}) },
    body: body ? JSON.stringify(body) : undefined,
  });
  const t = await r.text();
  if (!r.ok) throw new Error(`Supabase ${r.status}: ${t.slice(0, 200)}`);
  return t ? JSON.parse(t) : null;
}

/** Crée une clé (idempotent par order_id : une commande = une seule clé). */
async function createLicense({ type, discordId = null, orderId = null, productName = null, note = null }) {
  if (!TYPES[type] || type === 'none') throw new Error('Type de licence invalide');
  if (orderId) {
    const ex = await sb(`licenses?order_id=eq.${encodeURIComponent(orderId)}&select=*`);
    if (ex.length) return ex[0];
  }
  for (let n = 0; n < 3; n++) {
    try {
      const [row] = await sb('licenses', { method: 'POST', prefer: 'return=representation',
        body: { key: genKey(), type, discord_id: discordId, order_id: orderId, product_name: productName, note } });
      return row;
    } catch (e) {
      if (!/23505|duplicate/i.test(e.message)) throw e;
      if (orderId) { const ex = await sb(`licenses?order_id=eq.${encodeURIComponent(orderId)}&select=*`); if (ex.length) return ex[0]; }
    }
  }
  throw new Error('Génération de clé impossible');
}

async function getLicense(key) {
  if (!validKey(key)) return null;
  const r = await sb(`licenses?key=eq.${encodeURIComponent(normalize(key))}&select=*`);
  return r[0] || null;
}
/** Calls the existing Supabase security-definer RPC; server credentials stay on this backend. */
async function redeemLicense(key, deviceHash) {
  if (!validKey(key)) return { ok: false, error: 'invalid_key' };
  if (typeof deviceHash !== 'string' || !/^[0-9a-f]{64}$/i.test(deviceHash)) return { ok: false, error: 'invalid_request' };
  const result = await sb('rpc/redeem_license', {
    method: 'POST',
    body: { p_key: normalize(key), p_hwid: deviceHash.toLowerCase() },
  });
  if (!result || typeof result !== 'object' || typeof result.ok !== 'boolean')
    throw new Error('Réponse de validation de licence invalide');
  return result;
}
async function patch(key, body) {
  if (!validKey(key)) return null;
  const r = await sb(`licenses?key=eq.${encodeURIComponent(normalize(key))}`, { method: 'PATCH', prefer: 'return=representation', body });
  return r[0] || null;
}
const resetHwid = (key) => patch(key, { hwid: null });
const revokeLicense = (key) => patch(key, { status: 'revoked' });
const restoreLicense = (key) => patch(key, { status: 'active' });

module.exports = { TYPES, enabled, validKey, normalize, createLicense, getLicense, redeemLicense, resetHwid, revokeLicense, restoreLicense };
