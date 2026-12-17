const { SlashCommandBuilder, EmbedBuilder, PermissionFlagsBits, MessageFlags } = require('discord.js');
const db = require('../../db');
const { log } = require('../../logger');
const { isStaff, hasOwnerRole } = require('../../permissions');
const { parseDuration, formatDuration, code } = require('../../utils');

const EPH = MessageFlags.Ephemeral;
const COLORS = { ban: 0xe74c3c, tempban: 0xe67e22, kick: 0xf39c12, warn: 0xf1c40f };

const deny = (i, msg) => i.reply({ content: `❌ ${msg}`, flags: EPH }).then(() => false);

/** Vérification serveur des rôles à chaque exécution. */
async function guard(i, ownerOnly = false) {
  if (ownerOnly ? hasOwnerRole(i.member) : isStaff(i.member)) return true;
  await i.reply({ content: '⛔ Vous n’avez pas la permission d’utiliser cette commande.', flags: EPH });
  await log('security', 'Commande refusée', { actor: i.user.id, details: `/${i.commandName}` });
  return false;
}

/** Hiérarchie : on ne sanctionne pas soi-même, le propriétaire, ni un rang >= au sien / à celui du bot. */
async function hierarchy(i, user, member) {
  if (user.id === i.user.id) return deny(i, 'Vous ne pouvez pas vous sanctionner vous-même.');
  if (user.id === i.client.user.id) return deny(i, 'Je ne peux pas me sanctionner moi-même.');
  if (member) {
    if (member.id === i.guild.ownerId) return deny(i, 'Impossible de sanctionner le propriétaire du serveur.');
    if (i.guild.ownerId !== i.user.id && member.roles.highest.comparePositionTo(i.member.roles.highest) >= 0)
      return deny(i, 'Ce membre a un rang supérieur ou égal au vôtre.');
    if (member.roles.highest.comparePositionTo(i.guild.members.me.roles.highest) >= 0)
      return deny(i, 'Mon rôle est inférieur ou égal à celui de ce membre.');
  }
  return true;
}

function addSanction({ userId, moderatorId, type, reason, durationMs = null }) {
  const now = Date.now();
  const expires = durationMs ? now + durationMs : null;
  for (let n = 0; n < 5; n++) {
    const c = code();
    try {
      db.prepare(`INSERT INTO sanctions(code,user_id,moderator_id,type,reason,created_at,duration_ms,expires_at,active)
                  VALUES(?,?,?,?,?,?,?,?,?)`).run(c, userId, moderatorId, type, reason, now, durationMs, expires, type === 'tempban' ? 1 : 0);
      return c;
    } catch (e) { if (!String(e.message).includes('UNIQUE')) throw e; }
  }
  throw new Error('Impossible de générer un identifiant de sanction unique');
}

const dm = (user, text) => user.send(text).catch(() => {});

function resultEmbed(type, user, mod, reason, c, extra = []) {
  return new EmbedBuilder().setColor(COLORS[type]).setTitle(`${type.toUpperCase()} — ${user.tag}`)
    .addFields({ name: 'Membre', value: `<@${user.id}>`, inline: true }, { name: 'Modérateur', value: `<@${mod.id}>`, inline: true },
      ...extra, { name: 'Motif', value: reason.slice(0, 1000) }, { name: 'ID sanction', value: `\`${c}\`` }).setTimestamp();
}

const userOpt = (o) => o.setName('membre').setDescription('Membre concerné').setRequired(true);
const reasonOpt = (o) => o.setName('motif').setDescription('Motif').setRequired(true).setMaxLength(500);

const commands = [
  {
    data: new SlashCommandBuilder().setName('ban').setDescription('Bannir un membre')
      .setDefaultMemberPermissions(PermissionFlagsBits.BanMembers).setDMPermission(false)
      .addUserOption(userOpt).addStringOption(reasonOpt)
      .addIntegerOption((o) => o.setName('purge_jours').setDescription('Jours de messages à supprimer (0-7)').setMinValue(0).setMaxValue(7)),
    async execute(i) {
      if (!(await guard(i))) return;
      const user = i.options.getUser('membre'), reason = i.options.getString('motif');
      const member = await i.guild.members.fetch(user.id).catch(() => null);
      if (!(await hierarchy(i, user, member))) return;
      await dm(user, `🔨 Vous avez été **banni** de **${i.guild.name}**.\nMotif : ${reason}`);
      try {
        await i.guild.members.ban(user, { reason: `${i.user.tag} : ${reason}`, deleteMessageSeconds: (i.options.getInteger('purge_jours') || 0) * 86400 });
      } catch (e) { return deny(i, `Bannissement impossible : ${e.message}`); }
      const c = addSanction({ userId: user.id, moderatorId: i.user.id, type: 'ban', reason });
      await log('moderation', 'Ban', { actor: i.user.id, details: `Membre : <@${user.id}> (${user.id})\nMotif : ${reason}\nSanction : \`${c}\`` });
      await i.reply({ embeds: [resultEmbed('ban', user, i.user, reason, c)] });
    },
  },
  {
    data: new SlashCommandBuilder().setName('kick').setDescription('Expulser un membre')
      .setDefaultMemberPermissions(PermissionFlagsBits.KickMembers).setDMPermission(false)
      .addUserOption(userOpt).addStringOption(reasonOpt),
    async execute(i) {
      if (!(await guard(i))) return;
      const user = i.options.getUser('membre'), reason = i.options.getString('motif');
      const member = await i.guild.members.fetch(user.id).catch(() => null);
      if (!member) return deny(i, 'Ce membre n’est pas sur le serveur.');
      if (!(await hierarchy(i, user, member))) return;
      await dm(user, `👢 Vous avez été **expulsé** de **${i.guild.name}**.\nMotif : ${reason}`);
      try { await member.kick(`${i.user.tag} : ${reason}`); } catch (e) { return deny(i, `Expulsion impossible : ${e.message}`); }
      const c = addSanction({ userId: user.id, moderatorId: i.user.id, type: 'kick', reason });
      await log('moderation', 'Kick', { actor: i.user.id, details: `Membre : <@${user.id}> (${user.id})\nMotif : ${reason}\nSanction : \`${c}\`` });
      await i.reply({ embeds: [resultEmbed('kick', user, i.user, reason, c)] });
    },
  },
  {
    data: new SlashCommandBuilder().setName('warn').setDescription('Avertir un membre')
      .setDefaultMemberPermissions(PermissionFlagsBits.ModerateMembers).setDMPermission(false)
      .addUserOption(userOpt).addStringOption(reasonOpt),
    async execute(i) {
      if (!(await guard(i))) return;
      const user = i.options.getUser('membre'), reason = i.options.getString('motif');
      if (user.bot) return deny(i, 'Impossible d’avertir un bot.');
      const member = await i.guild.members.fetch(user.id).catch(() => null);
      if (!(await hierarchy(i, user, member))) return;
      const c = addSanction({ userId: user.id, moderatorId: i.user.id, type: 'warn', reason });
      const total = db.prepare("SELECT COUNT(*) n FROM sanctions WHERE user_id=? AND type='warn'").get(user.id).n;
      await dm(user, `⚠️ Avertissement sur **${i.guild.name}** (n°${total}).\nMotif : ${reason}`);
      await log('moderation', 'Warn', { actor: i.user.id, details: `Membre : <@${user.id}> (${user.id})\nMotif : ${reason}\nSanction : \`${c}\` (warn n°${total})` });
      await i.reply({ embeds: [resultEmbed('warn', user, i.user, reason, c, [{ name: 'Total warns', value: String(total), inline: true }])] });
    },
  },
  {
    data: new SlashCommandBuilder().setName('tempban').setDescription('Bannir temporairement un membre')
      .setDefaultMemberPermissions(PermissionFlagsBits.BanMembers).setDMPermission(false)
      .addUserOption(userOpt)
      .addStringOption((o) => o.setName('duree').setDescription('Durée : 30m, 12h, 7d, 2w (max 365d)').setRequired(true))
      .addStringOption(reasonOpt),
    async execute(i) {
      if (!(await guard(i))) return;
      const user = i.options.getUser('membre'), reason = i.options.getString('motif');
      const ms = parseDuration(i.options.getString('duree'));
      if (!ms || ms < 60_000 || ms > 365 * 864e5) return deny(i, 'Durée invalide. Exemples : `30m`, `12h`, `7d`, `2w` (1 min à 365 j).');
      const member = await i.guild.members.fetch(user.id).catch(() => null);
      if (!(await hierarchy(i, user, member))) return;
      await dm(user, `⏳ Vous avez été **banni temporairement** de **${i.guild.name}** pour ${formatDuration(ms)}.\nMotif : ${reason}`);
      try { await i.guild.members.ban(user, { reason: `[TEMPBAN ${formatDuration(ms)}] ${i.user.tag} : ${reason}` }); }
      catch (e) { return deny(i, `Bannissement impossible : ${e.message}`); }
      const c = addSanction({ userId: user.id, moderatorId: i.user.id, type: 'tempban', reason, durationMs: ms });
      const until = Math.floor((Date.now() + ms) / 1000);
      await log('moderation', 'Tempban', { actor: i.user.id, details: `Membre : <@${user.id}> (${user.id})\nDurée : ${formatDuration(ms)}\nFin : <t:${until}:F>\nMotif : ${reason}\nSanction : \`${c}\`` });
      await i.reply({ embeds: [resultEmbed('tempban', user, i.user, reason, c, [{ name: 'Durée', value: `${formatDuration(ms)} (fin <t:${until}:R>)`, inline: true }])] });
    },
  },
  {
    data: new SlashCommandBuilder().setName('clearsanction').setDescription('Supprimer les sanctions d’un membre (OWNER / CO-OWNER)')
      .setDefaultMemberPermissions(PermissionFlagsBits.Administrator).setDMPermission(false)
      .addUserOption(userOpt)
      .addStringOption((o) => o.setName('code').setDescription('ID d’une sanction précise (sinon : toutes)')),
    async execute(i) {
      if (!(await guard(i, true))) return;
      const user = i.options.getUser('membre'), c = i.options.getString('code');
      const rows = c
        ? db.prepare('SELECT * FROM sanctions WHERE user_id=? AND code=?').all(user.id, c.trim().toUpperCase())
        : db.prepare('SELECT * FROM sanctions WHERE user_id=?').all(user.id);
      if (!rows.length) return deny(i, 'Aucune sanction correspondante.');
      for (const r of rows.filter((x) => x.active)) await i.guild.members.unban(r.user_id, 'Sanction supprimée').catch(() => {});
      const del = db.prepare('DELETE FROM sanctions WHERE id=?');
      db.transaction(() => rows.forEach((r) => del.run(r.id)))();
      await log('moderation', 'Sanctions supprimées', {
        actor: i.user.id,
        details: `Membre : <@${user.id}> (${user.id})\n${rows.length} sanction(s) :\n` + rows.map((r) => `• \`${r.code}\` ${r.type} — ${r.reason}`).join('\n'),
      });
      await i.reply({ content: `✅ ${rows.length} sanction(s) supprimée(s) pour <@${user.id}>.`, flags: EPH });
    },
  },
  {
    data: new SlashCommandBuilder().setName('casier').setDescription('Consulter l’historique des sanctions d’un membre')
      .setDefaultMemberPermissions(PermissionFlagsBits.ModerateMembers).setDMPermission(false).addUserOption(userOpt),
    async execute(i) {
      if (!(await guard(i))) return;
      const user = i.options.getUser('membre');
      const rows = db.prepare('SELECT * FROM sanctions WHERE user_id=? ORDER BY created_at DESC').all(user.id);
      const embed = new EmbedBuilder().setColor(0x2f6bff).setTitle(`Casier de ${user.tag}`).setThumbnail(user.displayAvatarURL()).setTimestamp();
      if (!rows.length) embed.setDescription('✅ Casier vierge.');
      else {
        const count = (t) => rows.filter((r) => r.type === t).length;
        let desc = `**${rows.length}** sanction(s) — warns : ${count('warn')} · kicks : ${count('kick')} · bans : ${count('ban')} · tempbans : ${count('tempban')}\n\n`;
        for (const r of rows.slice(0, 15)) {
          const line = `\`${r.code}\` **${r.type.toUpperCase()}** · <t:${Math.floor(r.created_at / 1000)}:d> · par <@${r.moderator_id}>` +
            `${r.duration_ms ? ` · ${formatDuration(r.duration_ms)}${r.active ? ' (en cours)' : ''}` : ''}\n└ ${r.reason.slice(0, 120)}\n`;
          if ((desc + line).length > 3900) break;
          desc += line;
        }
        if (rows.length > 15) desc += `\n… et ${rows.length - 15} autre(s).`;
        embed.setDescription(desc);
      }
      await i.reply({ embeds: [embed], flags: EPH });
    },
  },
];

module.exports = { commands, guard, deny };
