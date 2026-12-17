// SQLite intégré à Node (aucune compilation native : fonctionne sur tous les hébergeurs, Node >= 22.13)
const { DatabaseSync } = require('node:sqlite');
const fs = require('fs');
const path = require('path');

const config = require('./config');
const dir = config.dataDir;
fs.mkdirSync(dir, { recursive: true });
const raw = new DatabaseSync(path.join(dir, 'vayron.db'));
raw.exec('PRAGMA journal_mode = WAL; PRAGMA foreign_keys = ON;');
const db = {
  prepare: (sql) => raw.prepare(sql),
  exec: (sql) => raw.exec(sql),
  transaction: (fn) => (...args) => {
    raw.exec('BEGIN');
    try { const r = fn(...args); raw.exec('COMMIT'); return r; } catch (e) { raw.exec('ROLLBACK'); throw e; }
  },
};

db.exec(`
CREATE TABLE IF NOT EXISTS sanctions (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  code TEXT UNIQUE NOT NULL,
  user_id TEXT NOT NULL,
  moderator_id TEXT NOT NULL,
  type TEXT NOT NULL,
  reason TEXT NOT NULL,
  created_at INTEGER NOT NULL,
  duration_ms INTEGER,
  expires_at INTEGER,
  active INTEGER NOT NULL DEFAULT 0
);
CREATE INDEX IF NOT EXISTS idx_sanctions_user ON sanctions(user_id);
CREATE INDEX IF NOT EXISTS idx_sanctions_active ON sanctions(active, expires_at);

CREATE TABLE IF NOT EXISTS tickets (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  channel_id TEXT UNIQUE NOT NULL,
  user_id TEXT NOT NULL,
  category TEXT NOT NULL,
  status TEXT NOT NULL DEFAULT 'open',
  created_at INTEGER NOT NULL,
  closed_at INTEGER,
  closed_by TEXT
);

CREATE TABLE IF NOT EXISTS users (
  id TEXT PRIMARY KEY, username TEXT, avatar TEXT, first_login INTEGER, last_login INTEGER
);
CREATE TABLE IF NOT EXISTS sessions (
  id TEXT PRIMARY KEY, user_id TEXT NOT NULL, username TEXT, avatar TEXT, csrf TEXT NOT NULL, expires_at INTEGER NOT NULL
);

CREATE TABLE IF NOT EXISTS products (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  slug TEXT UNIQUE NOT NULL,
  name TEXT NOT NULL,
  description TEXT NOT NULL DEFAULT '',
  details TEXT NOT NULL DEFAULT '',
  image TEXT NOT NULL DEFAULT '',
  price_cents INTEGER NOT NULL,
  category TEXT NOT NULL DEFAULT 'Optimisation',
  available INTEGER NOT NULL DEFAULT 1,
  delivery_type TEXT NOT NULL DEFAULT 'link',
  delivery_content TEXT NOT NULL DEFAULT '',
  license_type TEXT NOT NULL DEFAULT 'none',
  created_at INTEGER NOT NULL,
  updated_at INTEGER NOT NULL
);

CREATE TABLE IF NOT EXISTS orders (
  id TEXT PRIMARY KEY,
  user_id TEXT NOT NULL,
  username TEXT,
  email TEXT,
  product_id INTEGER,
  product_name TEXT NOT NULL,
  amount_cents INTEGER NOT NULL,
  currency TEXT NOT NULL,
  payment_status TEXT NOT NULL DEFAULT 'pending',
  delivery_status TEXT NOT NULL DEFAULT 'pending',
  method TEXT NOT NULL DEFAULT 'bank',
  reference TEXT,
  provider_ref TEXT,
  license_type TEXT NOT NULL DEFAULT 'none',
  license_key TEXT,
  created_at INTEGER NOT NULL,
  paid_at INTEGER
);
CREATE INDEX IF NOT EXISTS idx_orders_user ON orders(user_id);

CREATE TABLE IF NOT EXISTS giveaways (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  channel_id TEXT NOT NULL, message_id TEXT, prize TEXT NOT NULL, winners INTEGER NOT NULL DEFAULT 1,
  host_id TEXT NOT NULL, ends_at INTEGER NOT NULL, status TEXT NOT NULL DEFAULT 'active', winner_ids TEXT, created_at INTEGER NOT NULL
);
CREATE TABLE IF NOT EXISTS giveaway_entries (
  giveaway_id INTEGER NOT NULL, user_id TEXT NOT NULL, PRIMARY KEY (giveaway_id, user_id)
);

CREATE TABLE IF NOT EXISTS logs (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  category TEXT NOT NULL, actor_id TEXT, action TEXT NOT NULL, details TEXT, created_at INTEGER NOT NULL
);
CREATE INDEX IF NOT EXISTS idx_logs_cat ON logs(category, id);
`);

// Migration douce pour les bases créées avant l'ajout des modes de paiement
const cols = db.prepare('PRAGMA table_info(orders)').all().map((c) => c.name);
for (const [n, d] of [['method', "TEXT NOT NULL DEFAULT 'bank'"], ['reference', 'TEXT'], ['provider_ref', 'TEXT']])
  if (!cols.includes(n)) db.exec(`ALTER TABLE orders ADD COLUMN ${n} ${d}`);

const pcols = db.prepare('PRAGMA table_info(products)').all().map((c) => c.name);
if (!pcols.includes('license_type')) db.exec("ALTER TABLE products ADD COLUMN license_type TEXT NOT NULL DEFAULT 'none'");
for (const [n, d] of [['license_type', "TEXT NOT NULL DEFAULT 'none'"], ['license_key', 'TEXT']])
  if (!cols.includes(n)) db.exec(`ALTER TABLE orders ADD COLUMN ${n} ${d}`);

module.exports = db;
