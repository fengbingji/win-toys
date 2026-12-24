const mysql = require('mysql2/promise');

class MemoryStore {
  constructor() {
    this.nextUserId = 1;
    this.usersByOpenId = new Map();
    this.usersById = new Map();
    this.tickets = new Map();
    this.favorites = new Map(); // userId -> Map<id, item>
    this.profiles = new Map();  // userId -> Map<id, item>
    this.settings = new Map();  // userId -> { settingsJson, updatedAtMs }
  }

  async init() {}

  async upsertWeChatUser({ openid, unionid, nickname, avatarUrl }) {
    let user = this.usersByOpenId.get(openid);
    if (!user) {
      user = {
        id: this.nextUserId++,
        openid,
        unionid: unionid || null,
        nickname: nickname || 'WinToys用户',
        avatarUrl: avatarUrl || ''
      };
      this.usersByOpenId.set(openid, user);
      this.usersById.set(user.id, user);
    } else {
      if (unionid) user.unionid = unionid;
      if (nickname) user.nickname = nickname;
      if (avatarUrl !== undefined) user.avatarUrl = avatarUrl;
    }
    return { ...user };
  }

  async getUserById(id) {
    const user = this.usersById.get(Number(id));
    return user ? { ...user } : null;
  }

  async createLoginTicket({ ticket, mode, expiresAtMs }) {
    this.tickets.set(ticket, {
      ticket,
      mode,
      status: 'pending',
      userId: null,
      expiresAtMs
    });
  }

  async getLoginTicket(ticket) {
    const t = this.tickets.get(ticket);
    if (!t) return null;
    if (t.status === 'pending' && Date.now() > t.expiresAtMs) {
      t.status = 'expired';
    }
    return { ...t };
  }

  async confirmLoginTicket(ticket, userId) {
    const t = this.tickets.get(ticket);
    if (!t) return false;
    if (Date.now() > t.expiresAtMs) {
      t.status = 'expired';
      return false;
    }
    t.status = 'confirmed';
    t.userId = userId;
    return true;
  }

  async getFavorites(userId) {
    const map = this.favorites.get(userId);
    return map ? Array.from(map.values()).map((x) => ({ ...x })) : [];
  }

  async upsertFavorite(userId, item) {
    if (!this.favorites.has(userId)) this.favorites.set(userId, new Map());
    this.favorites.get(userId).set(item.id, { ...item });
  }

  async getProfiles(userId) {
    const map = this.profiles.get(userId);
    return map ? Array.from(map.values()).map((x) => ({ ...x })) : [];
  }

  async upsertProfile(userId, item) {
    if (!this.profiles.has(userId)) this.profiles.set(userId, new Map());
    this.profiles.get(userId).set(item.id, { ...item });
  }

  async getUserSettings(userId) {
    const s = this.settings.get(userId);
    return s ? { ...s } : null;
  }

  async upsertUserSettings(userId, settingsJson, updatedAtMs) {
    this.settings.set(userId, { settingsJson, updatedAtMs });
  }

  async close() {}
}

class MySqlStore {
  constructor(dbConfig) {
    this.pool = mysql.createPool({
      host: dbConfig.host,
      port: dbConfig.port || 3306,
      user: dbConfig.user,
      password: dbConfig.password,
      database: dbConfig.database,
      waitForConnections: true,
      connectionLimit: 10,
      charset: 'utf8mb4'
    });
  }

  async init() {
    await this.pool.execute(`
      CREATE TABLE IF NOT EXISTS users (
        id BIGINT NOT NULL AUTO_INCREMENT,
        wechat_openid VARCHAR(128) NOT NULL,
        wechat_unionid VARCHAR(128) NULL,
        nickname VARCHAR(128) NOT NULL DEFAULT 'WinToys用户',
        avatar_url VARCHAR(512) NULL,
        created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
        last_login_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
        PRIMARY KEY (id),
        UNIQUE KEY uk_openid (wechat_openid),
        KEY idx_unionid (wechat_unionid)
      ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci
    `);

    await this.pool.execute(`
      CREATE TABLE IF NOT EXISTS login_tickets (
        ticket VARCHAR(64) NOT NULL,
        mode VARCHAR(16) NOT NULL DEFAULT 'mock',
        status VARCHAR(16) NOT NULL DEFAULT 'pending',
        user_id BIGINT NULL,
        expires_at_ms BIGINT NOT NULL,
        created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
        PRIMARY KEY (ticket),
        KEY idx_expires (expires_at_ms)
      ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci
    `);

    await this.pool.execute(`
      CREATE TABLE IF NOT EXISTS ai_favorites (
        user_id BIGINT NOT NULL,
        id VARCHAR(64) NOT NULL,
        question TEXT NOT NULL,
        answer_markdown LONGTEXT NOT NULL,
        provider_label VARCHAR(128) NULL,
        model_used VARCHAR(128) NULL,
        created_at VARCHAR(64) NULL,
        updated_at_ms BIGINT NOT NULL,
        deleted_at_ms BIGINT NULL,
        PRIMARY KEY (user_id, id),
        KEY idx_fav_updated (user_id, updated_at_ms)
      ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci
    `);

    await this.pool.execute(`
      CREATE TABLE IF NOT EXISTS ai_profiles (
        user_id BIGINT NOT NULL,
        id VARCHAR(64) NOT NULL,
        name VARCHAR(128) NOT NULL,
        provider VARCHAR(32) NOT NULL DEFAULT 'free',
        api_url VARCHAR(512) NULL,
        api_key_enc TEXT NULL,
        model VARCHAR(128) NULL,
        updated_at_ms BIGINT NOT NULL,
        deleted_at_ms BIGINT NULL,
        PRIMARY KEY (user_id, id),
        KEY idx_prof_updated (user_id, updated_at_ms)
      ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci
    `);

    await this.pool.execute(`
      CREATE TABLE IF NOT EXISTS user_settings (
        user_id BIGINT NOT NULL,
        settings_json LONGTEXT NOT NULL,
        updated_at_ms BIGINT NOT NULL,
        PRIMARY KEY (user_id)
      ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci
    `);
  }

  async upsertWeChatUser({ openid, unionid, nickname, avatarUrl }) {
    await this.pool.execute(
      `INSERT INTO users (wechat_openid, wechat_unionid, nickname, avatar_url)
       VALUES (?, ?, ?, ?)
       ON DUPLICATE KEY UPDATE
         wechat_unionid = COALESCE(VALUES(wechat_unionid), wechat_unionid),
         nickname = COALESCE(NULLIF(VALUES(nickname), ''), nickname),
         avatar_url = COALESCE(VALUES(avatar_url), avatar_url),
         last_login_at = CURRENT_TIMESTAMP`,
      [openid, unionid || null, nickname || 'WinToys用户', avatarUrl || null]
    );
    const [rows] = await this.pool.execute(
      'SELECT id, wechat_openid AS openid, wechat_unionid AS unionid, nickname, avatar_url AS avatarUrl FROM users WHERE wechat_openid = ? LIMIT 1',
      [openid]
    );
    return rows[0] || null;
  }

  async getUserById(id) {
    const [rows] = await this.pool.execute(
      'SELECT id, wechat_openid AS openid, wechat_unionid AS unionid, nickname, avatar_url AS avatarUrl FROM users WHERE id = ? LIMIT 1',
      [Number(id)]
    );
    return rows[0] || null;
  }

  async createLoginTicket({ ticket, mode, expiresAtMs }) {
    await this.pool.execute(
      'INSERT INTO login_tickets (ticket, mode, status, user_id, expires_at_ms) VALUES (?, ?, ?, NULL, ?)',
      [ticket, mode, 'pending', expiresAtMs]
    );
  }

  async getLoginTicket(ticket) {
    const [rows] = await this.pool.execute(
      'SELECT ticket, mode, status, user_id AS userId, expires_at_ms AS expiresAtMs FROM login_tickets WHERE ticket = ? LIMIT 1',
      [ticket]
    );
    if (!rows[0]) return null;
    const t = rows[0];
    if (t.status === 'pending' && Date.now() > Number(t.expiresAtMs)) {
      t.status = 'expired';
      await this.pool.execute('UPDATE login_tickets SET status = ? WHERE ticket = ?', ['expired', ticket]);
    }
    return t;
  }

  async confirmLoginTicket(ticket, userId) {
    const current = await this.getLoginTicket(ticket);
    if (!current || current.status === 'expired' || Date.now() > Number(current.expiresAtMs)) {
      return false;
    }
    await this.pool.execute(
      'UPDATE login_tickets SET status = ?, user_id = ? WHERE ticket = ?',
      ['confirmed', userId, ticket]
    );
    return true;
  }

  async getFavorites(userId) {
    const [rows] = await this.pool.execute(
      'SELECT id, question, answer_markdown AS answerMarkdown, provider_label AS providerLabel, model_used AS modelUsed, created_at AS createdAt, updated_at_ms AS updatedAtMs, deleted_at_ms AS deletedAtMs FROM ai_favorites WHERE user_id = ?',
      [userId]
    );
    return rows.map((r) => ({
      id: r.id,
      question: r.question,
      answerMarkdown: r.answerMarkdown,
      providerLabel: r.providerLabel || '',
      modelUsed: r.modelUsed || '',
      createdAt: r.createdAt || '',
      updatedAtMs: Number(r.updatedAtMs || 0),
      deletedAtMs: r.deletedAtMs ? Number(r.deletedAtMs) : null
    }));
  }

  async upsertFavorite(userId, item) {
    await this.pool.execute(
      `INSERT INTO ai_favorites (user_id, id, question, answer_markdown, provider_label, model_used, created_at, updated_at_ms, deleted_at_ms)
       VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?)
       ON DUPLICATE KEY UPDATE
         question = VALUES(question),
         answer_markdown = VALUES(answer_markdown),
         provider_label = VALUES(provider_label),
         model_used = VALUES(model_used),
         created_at = VALUES(created_at),
         updated_at_ms = VALUES(updated_at_ms),
         deleted_at_ms = VALUES(deleted_at_ms)`,
      [
        userId,
        item.id,
        item.question,
        item.answerMarkdown,
        item.providerLabel || '',
        item.modelUsed || '',
        item.createdAt || '',
        Number(item.updatedAtMs || Date.now()),
        item.deletedAtMs ? Number(item.deletedAtMs) : null
      ]
    );
  }

  async getProfiles(userId) {
    const [rows] = await this.pool.execute(
      'SELECT id, name, provider, api_url AS apiUrl, api_key_enc AS apiKeyEnc, model, updated_at_ms AS updatedAtMs, deleted_at_ms AS deletedAtMs FROM ai_profiles WHERE user_id = ?',
      [userId]
    );
    return rows.map((r) => ({
      id: r.id,
      name: r.name,
      provider: r.provider,
      apiUrl: r.apiUrl || '',
      apiKeyEnc: r.apiKeyEnc || null,
      model: r.model || '',
      updatedAtMs: Number(r.updatedAtMs || 0),
      deletedAtMs: r.deletedAtMs ? Number(r.deletedAtMs) : null
    }));
  }

  async upsertProfile(userId, item) {
    await this.pool.execute(
      `INSERT INTO ai_profiles (user_id, id, name, provider, api_url, api_key_enc, model, updated_at_ms, deleted_at_ms)
       VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?)
       ON DUPLICATE KEY UPDATE
         name = VALUES(name),
         provider = VALUES(provider),
         api_url = VALUES(api_url),
         api_key_enc = VALUES(api_key_enc),
         model = VALUES(model),
         updated_at_ms = VALUES(updated_at_ms),
         deleted_at_ms = VALUES(deleted_at_ms)`,
      [
        userId,
        item.id,
        item.name,
        item.provider || 'free',
        item.apiUrl || '',
        item.apiKeyEnc || null,
        item.model || '',
        Number(item.updatedAtMs || Date.now()),
        item.deletedAtMs ? Number(item.deletedAtMs) : null
      ]
    );
  }

  async getUserSettings(userId) {
    const [rows] = await this.pool.execute(
      'SELECT settings_json AS settingsJson, updated_at_ms AS updatedAtMs FROM user_settings WHERE user_id = ? LIMIT 1',
      [userId]
    );
    if (!rows[0]) return null;
    return {
      settingsJson: rows[0].settingsJson,
      updatedAtMs: Number(rows[0].updatedAtMs || 0)
    };
  }

  async upsertUserSettings(userId, settingsJson, updatedAtMs) {
    await this.pool.execute(
      `INSERT INTO user_settings (user_id, settings_json, updated_at_ms)
       VALUES (?, ?, ?)
       ON DUPLICATE KEY UPDATE
         settings_json = VALUES(settings_json),
         updated_at_ms = VALUES(updated_at_ms)`,
      [userId, settingsJson, Number(updatedAtMs || Date.now())]
    );
  }

  async close() {
    await this.pool.end();
  }
}

module.exports = { MemoryStore, MySqlStore };
