const crypto = require('crypto');
const db = require('../db');
const config = require('../config');
const { hasOwnerRole } = require('../permissions');
const { log } = require('../logger');

const hash = (s) => crypto.createHash('sha256').update(s).digest('hex');
const cookieOpts = { httpOnly: true, sameSite: 'lax', secure: config.isProd, path: '/' };

module.exports = function makeAuth(client) {
  const cache = new Map();

  /** OWNER / CO-OWNER ? Vérifié côté serveur via le bot (rôles réels du serveur VAYRON). */
  async function isOwnerStaff(userId, force = false) {
    const c = cache.get(userId);
    if (!force && c && c.exp > Date.now()) return c.v;
    let v = false;
    const guild = client.guilds.cache.get(config.discord.guildId);
    if (guild) {
      try { v = hasOwnerRole(await guild.members.fetch({ user: userId, force })); } catch { v = false; }
    }
    cache.set(userId, { v, exp: Date.now() + 30_000 });
    return v;
  }

  function createSession(res, user) {
    const sid = crypto.randomBytes(32).toString('hex');
    const exp = Date.now() + config.web.sessionDays * 864e5;
    db.prepare('INSERT INTO sessions(id,user_id,username,avatar,csrf,expires_at) VALUES(?,?,?,?,?,?)')
      .run(hash(sid), user.id, user.username, user.avatar, crypto.randomBytes(24).toString('hex'), exp);
    res.cookie('sid', sid, { ...cookieOpts, maxAge: config.web.sessionDays * 864e5 });
  }

  function destroySession(req, res) {
    if (req.cookies.sid) db.prepare('DELETE FROM sessions WHERE id=?').run(hash(req.cookies.sid));
    res.clearCookie('sid', cookieOpts);
  }

  async function loadSession(req, res, next) {
    try {
      Object.assign(res.locals, { title: '', user: null, csrf: '', isStaff: false, flash: req.cookies.flash || '' });
      if (req.cookies.flash) res.clearCookie('flash');
      res.flash = (msg) => res.cookie('flash', msg, { ...cookieOpts, maxAge: 15_000 });
      req.session = null;
      const sid = req.cookies.sid;
      if (typeof sid === 'string' && /^[a-f0-9]{64}$/.test(sid)) {
        const row = db.prepare('SELECT * FROM sessions WHERE id=? AND expires_at>?').get(hash(sid), Date.now());
        if (row) {
          req.session = row;
          Object.assign(res.locals, { user: { id: row.user_id, username: row.username, avatar: row.avatar }, csrf: row.csrf, isStaff: await isOwnerStaff(row.user_id) });
        }
      }
      next();
    } catch (e) { next(e); }
  }

  function requireLogin(req, res, next) {
    if (req.session) return next();
    res.redirect('/auth/login?next=' + encodeURIComponent(req.method === 'GET' ? req.originalUrl : '/'));
  }

  /** Re-vérifie les rôles Discord (sans cache) à CHAQUE requête du panel. */
  async function requireStaff(req, res, next) {
    try {
      if (!req.session) return res.redirect('/auth/login?next=' + encodeURIComponent(req.method === 'GET' ? req.originalUrl : '/admin'));
      if (!(await isOwnerStaff(req.session.user_id, true))) {
        await log('security', 'Accès panel refusé', { actor: req.session.user_id, details: `${req.method} ${req.originalUrl}` });
        return res.status(403).render('error', { status: 403, message: 'Accès réservé aux rôles OWNER et CO-OWNER.' });
      }
      next();
    } catch (e) { next(e); }
  }

  function csrf(req, res, next) {
    if (req.method !== 'POST') return next();
    const t = (req.body && req.body._csrf) || req.get('x-csrf-token');
    const ok = req.session && typeof t === 'string' && t.length === req.session.csrf.length &&
      crypto.timingSafeEqual(Buffer.from(t), Buffer.from(req.session.csrf));
    if (!ok) return res.status(403).render('error', { status: 403, message: 'Session expirée ou requête invalide. Rechargez la page.' });
    next();
  }

  return { loadSession, requireLogin, requireStaff, csrf, createSession, destroySession, isOwnerStaff, cookieOpts };
};
