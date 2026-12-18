const express = require('express');
const rateLimit = require('express-rate-limit');
const licenses = require('../../licenses');
const config = require('../../config');
const { getClient } = require('../../logger');
const staffAccess = require('../../staff-access');
const permissions = require('../../permissions');

const r = express.Router();
const redeemLimit = rateLimit({ windowMs: 15 * 60_000, limit: 10, standardHeaders: true, legacyHeaders: false });
const DEVICE_HASH = /^[0-9a-f]{64}$/i;
const PUBLIC_ERRORS = new Set(['invalid_key', 'revoked', 'hwid_mismatch', 'already_used', 'expired', 'invalid_request', 'missing_client_role']);
const ticketUrl = `https://discord.com/channels/${encodeURIComponent(config.discord.guildId)}/${encodeURIComponent(config.ticket.channelId)}`;

r.use(express.json({ limit: '8kb', strict: true, type: 'application/json' }));

r.post('/license/redeem', redeemLimit, async (req, res) => {
  res.set('Cache-Control', 'no-store');
  if (!req.is('application/json')) return res.status(415).json({ ok: false, error: 'json_required', ticket_url: ticketUrl });
  const key = typeof req.body?.licenseKey === 'string' ? req.body.licenseKey.trim() : '';
  const deviceHash = typeof req.body?.deviceHash === 'string' ? req.body.deviceHash.trim() : '';
  if (!licenses.validKey(key) || !DEVICE_HASH.test(deviceHash))
    return res.status(400).json({ ok: false, error: 'invalid_request', ticket_url: ticketUrl });
  if (!licenses.enabled()) return res.status(503).json({ ok: false, error: 'license_service_unavailable', ticket_url: ticketUrl });

  try {
    const license = await licenses.getLicense(key);
    const client = getClient();
    const guild = client?.guilds.cache.get(config.discord.guildId);
    const member = license?.discord_id && guild
      ? await guild.members.fetch({ user: license.discord_id, force: true }).catch(() => null)
      : null;
    if (license && (!member || !config.roles.buyer || !member.roles.cache.has(config.roles.buyer)))
      return res.status(403).json({ ok: false, error: 'missing_client_role', ticket_url: ticketUrl });

    const result = await licenses.redeemLicense(key, deviceHash);
    if (!result.ok) {
      const error = PUBLIC_ERRORS.has(result.error) ? result.error : 'license_rejected';
      return res.status(error === 'invalid_request' ? 400 : 403).json({ ok: false, error, expires_at: result.expires_at ?? null, ticket_url: ticketUrl });
    }
    const discordRoles = member
      ? [...member.roles.cache.values()].filter(role => role.id !== guild.id).map(role => ({ id: role.id, name: role.name }))
      : [];
    const isOwner = member && permissions.hasOwnerRole(member);
    const staffPermissions = isOwner
      ? staffAccess.PERMISSIONS.map(item => item.key)
      : member
        ? [...new Set([...member.roles.cache.values()].flatMap(role => staffAccess.getRolePermissions(role.id).filter(item => item.enabled).map(item => item.permission)))]
        : [];
    return res.status(200).json({
      ok: true,
      type: result.type,
      expires_at: result.expires_at ?? null,
      first_activation: result.first_activation === true,
      discord_username: member?.user?.globalName || member?.user?.username || null,
      discord_roles: discordRoles,
      staff_permissions: staffPermissions,
      disabled_optimization_ids: staffAccess.listOptimizationFlags().filter(item => !item.enabled).map(item => item.optimization_id),
      ticket_url: ticketUrl,
    });
  } catch {
    return res.status(503).json({ ok: false, error: 'license_service_unavailable', ticket_url: ticketUrl });
  }
});

r.use((error, req, res, next) => {
  if (error?.type === 'entity.parse.failed' || error?.type === 'entity.too.large')
    return res.status(error.type === 'entity.too.large' ? 413 : 400).json({ ok: false, error: 'invalid_request' });
  return next(error);
});

module.exports = r;
