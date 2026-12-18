const db = require('./db');

// Permissions are explicit and deny-by-default for every non-owner role.
const PERMISSIONS = [
  { key: 'licenses.view', label: 'Consulter les licences' },
  { key: 'licenses.revoke', label: 'Révoquer / réactiver une licence' },
  { key: 'licenses.reset_hwid', label: 'Réinitialiser une empreinte matérielle' },
  { key: 'roles.assign', label: 'Attribuer / retirer les rôles staff' },
  { key: 'roles.permissions', label: 'Modifier les permissions des rôles' },
  { key: 'optimizations.manage', label: 'Gérer le catalogue des optimisations' },
];

const DEFAULT_OPTIMIZATIONS = [
  ['win-game-mode', 'Mode Jeu Windows'],
  ['win-capture-off', 'Captures en arrière-plan'],
  ['win-visual-effects-performance', 'Effets visuels Windows'],
  ['win-mouse-acceleration-off', 'Accélération souris'],
  ['win-transparency-off', 'Transparence Windows'],
  ['win-window-animation-off', 'Animations des fenêtres'],
  ['win-disable-menu-animation', 'Délai des menus'],
  ['win-disable-thumbnails-cache', 'Cache des miniatures'],
];

db.exec(`
CREATE TABLE IF NOT EXISTS staff_role_permissions (
  role_id TEXT NOT NULL,
  permission TEXT NOT NULL,
  enabled INTEGER NOT NULL DEFAULT 0,
  updated_by TEXT,
  updated_at INTEGER NOT NULL,
  PRIMARY KEY(role_id, permission)
);
CREATE TABLE IF NOT EXISTS optimization_catalog (
  optimization_id TEXT PRIMARY KEY,
  label TEXT NOT NULL,
  enabled INTEGER NOT NULL DEFAULT 1,
  updated_by TEXT,
  updated_at INTEGER NOT NULL
);
`);

for (const [id, label] of DEFAULT_OPTIMIZATIONS) {
  db.prepare('INSERT OR IGNORE INTO optimization_catalog(optimization_id,label,enabled,updated_at) VALUES(?,?,1,?)').run(id, label, Date.now());
}

function getRolePermissions(roleId) {
  return db.prepare('SELECT permission, enabled FROM staff_role_permissions WHERE role_id=?').all(roleId);
}
function setRolePermission(roleId, permission, enabled, actor) {
  if (!PERMISSIONS.some(p => p.key === permission)) throw new Error('Permission inconnue');
  db.prepare(`INSERT INTO staff_role_permissions(role_id,permission,enabled,updated_by,updated_at)
    VALUES(?,?,?,?,?) ON CONFLICT(role_id,permission) DO UPDATE SET
    enabled=excluded.enabled, updated_by=excluded.updated_by, updated_at=excluded.updated_at`)
    .run(roleId, permission, enabled ? 1 : 0, actor, Date.now());
}
function listOptimizationFlags() {
  return db.prepare('SELECT * FROM optimization_catalog ORDER BY optimization_id').all();
}
function setOptimizationFlag(id, label, enabled, actor) {
  const known = DEFAULT_OPTIMIZATIONS.find(item => item[0] === id);
  if (!known) throw new Error('Optimisation absente du catalogue intégré VAYRON');
  label = known[1];
  db.prepare(`INSERT INTO optimization_catalog(optimization_id,label,enabled,updated_by,updated_at)
    VALUES(?,?,?,?,?) ON CONFLICT(optimization_id) DO UPDATE SET
    label=excluded.label, enabled=excluded.enabled, updated_by=excluded.updated_by, updated_at=excluded.updated_at`)
    .run(id, label, enabled ? 1 : 0, actor, Date.now());
}
module.exports = { PERMISSIONS, DEFAULT_OPTIMIZATIONS, getRolePermissions, setRolePermission, listOptimizationFlags, setOptimizationFlag };
