const config = require('./config');

const ownerRoleIds = () => [config.roles.owner, config.roles.coOwner];
const staffRoleIds = () => [...ownerRoleIds(), ...config.roles.staff];

/** OWNER ou CO-OWNER (fonctions les plus sensibles + panel web) */
const hasOwnerRole = (member) => !!member && ownerRoleIds().some((id) => member.roles.cache.has(id));
/** OWNER, CO-OWNER ou rôles staff additionnels (modération courante) */
const isStaff = (member) => !!member && staffRoleIds().some((id) => member.roles.cache.has(id));

module.exports = { ownerRoleIds, staffRoleIds, hasOwnerRole, isStaff };
