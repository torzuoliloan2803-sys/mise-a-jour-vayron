const express = require('express');
const config = require('../../config');
const licenses = require('../../licenses');
const access = require('../../staff-access');
const { getClient, log } = require('../../logger');

const r = express.Router();
const wrap = fn => (req, res, next) => Promise.resolve(fn(req, res, next)).catch(next);
const actor = req => req.session.user_id;
const protectedRoleIds = () => [config.roles.owner, config.roles.coOwner].filter(Boolean);
const validId = value => typeof value === 'string' && /^\d{17,20}$/.test(value);

r.get('/', wrap(async (req, res) => {
  const [licenseRows, guild] = await Promise.all([
    licenses.listLicenses(150),
    Promise.resolve(getClient()?.guilds.cache.get(config.discord.guildId)),
  ]);
  const roles = guild ? [...guild.roles.cache.values()]
    .filter(role => !role.managed)
    .sort((a,b) => a.position - b.position)
    .map(role => ({ id: role.id, name: role.name, protected: protectedRoleIds().includes(role.id), permissions: access.getRolePermissions(role.id) })) : [];
  res.render('admin/staff-panel', {
    title: 'Gestion VAYRON', active: 'vayron', layout: 'admin',
    licenses: licenseRows, roles, permissions: access.PERMISSIONS,
    optimizations: access.listOptimizationFlags(),
    error: '', success: '',
  });
}));

r.post('/licenses/:key/revoke', wrap(async (req, res) => {
  const key = String(req.params.key || '').toUpperCase();
  if (!licenses.validKey(key)) return res.status(400).send('Clé invalide.');
  await licenses.revokeLicense(key);
  await log('security', 'Licence révoquée depuis le panel VAYRON', { actor: actor(req), details: key });
  res.redirect('/admin/vayron');
}));
r.post('/licenses/:key/restore', wrap(async (req, res) => {
  const key = String(req.params.key || '').toUpperCase();
  if (!licenses.validKey(key)) return res.status(400).send('Clé invalide.');
  await licenses.restoreLicense(key);
  await log('security', 'Licence réactivée depuis le panel VAYRON', { actor: actor(req), details: key });
  res.redirect('/admin/vayron');
}));
r.post('/licenses/:key/reset-hwid', wrap(async (req, res) => {
  const key = String(req.params.key || '').toUpperCase();
  if (!licenses.validKey(key)) return res.status(400).send('Clé invalide.');
  await licenses.resetHwid(key);
  await log('security', 'Empreinte de licence réinitialisée', { actor: actor(req), details: key });
  res.redirect('/admin/vayron');
}));

r.post('/roles/assign', wrap(async (req, res) => {
  const userId = String(req.body.user_id || '');
  const roleId = String(req.body.role_id || '');
  if (!validId(userId) || !validId(roleId) || protectedRoleIds().includes(roleId))
    return res.status(400).send('Identifiant invalide ou rôle protégé.');
  const guild = getClient()?.guilds.cache.get(config.discord.guildId);
  if (!guild) return res.status(503).send('Bot Discord indisponible.');
  const [member, role] = await Promise.all([
    guild.members.fetch({ user: userId, force: true }).catch(() => null),
    guild.roles.fetch(roleId).catch(() => null),
  ]);
  if (!member || !role || role.managed || role.position >= guild.members.me.roles.highest.position)
    return res.status(400).send('Membre ou rôle indisponible, ou hiérarchie Discord insuffisante.');
  await member.roles.add(role, 'Gestion des accès VAYRON par un Owner');
  await log('security', 'Rôle Discord attribué depuis le panel VAYRON', { actor: actor(req), details: userId + ' → ' + roleId });
  res.redirect('/admin/vayron');
}));
r.post('/roles/remove', wrap(async (req, res) => {
  const userId = String(req.body.user_id || '');
  const roleId = String(req.body.role_id || '');
  if (!validId(userId) || !validId(roleId) || protectedRoleIds().includes(roleId))
    return res.status(400).send('Identifiant invalide ou rôle protégé.');
  const guild = getClient()?.guilds.cache.get(config.discord.guildId);
  if (!guild) return res.status(503).send('Bot Discord indisponible.');
  const [member, role] = await Promise.all([
    guild.members.fetch({ user: userId, force: true }).catch(() => null),
    guild.roles.fetch(roleId).catch(() => null),
  ]);
  if (!member || !role || role.managed || role.position >= guild.members.me.roles.highest.position)
    return res.status(400).send('Membre ou rôle indisponible, ou hiérarchie Discord insuffisante.');
  await member.roles.remove(role, 'Gestion des accès VAYRON par un Owner');
  await log('security', 'Rôle Discord retiré depuis le panel VAYRON', { actor: actor(req), details: userId + ' ← ' + roleId });
  res.redirect('/admin/vayron');
}));
r.post('/roles/:roleId/permissions', wrap(async (req, res) => {
  const roleId = String(req.params.roleId || '');
  const permission = String(req.body.permission || '');
  if (!validId(roleId) || protectedRoleIds().includes(roleId) || !access.PERMISSIONS.some(p => p.key === permission))
    return res.status(400).send('Rôle ou permission invalide.');
  const guild = getClient()?.guilds.cache.get(config.discord.guildId);
  const role = guild && await guild.roles.fetch(roleId).catch(() => null);
  if (!role || role.managed) return res.status(400).send('Rôle Discord introuvable ou géré par une intégration.');
  access.setRolePermission(roleId, permission, req.body.enabled === 'on', actor(req));
  await log('security', 'Permission de rôle modifiée', { actor: actor(req), details: roleId + ' : ' + permission + ' = ' + (req.body.enabled === 'on') });
  res.redirect('/admin/vayron');
}));

r.post('/optimizations', wrap(async (req, res) => {
  const id = String(req.body.optimization_id || '').trim();
  const label = String(req.body.label || '').trim().slice(0, 100);
  if (!/^[a-z0-9._-]{2,64}$/i.test(id) || !label) return res.status(400).send('Identifiant ou nom invalide.');
  access.setOptimizationFlag(id, label, req.body.enabled === 'on', actor(req));
  await log('panel', 'Catalogue des optimisations modifié', { actor: actor(req), details: id + ' = ' + (req.body.enabled === 'on') });
  res.redirect('/admin/vayron');
}));
module.exports = r;
