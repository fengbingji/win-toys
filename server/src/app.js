const crypto = require('crypto');
const express = require('express');
const jwt = require('jsonwebtoken');
const QRCode = require('qrcode');
const { encryptSecret, decryptSecret } = require('./crypto');

function createApp(store, config) {
  const app = express();
  app.set('trust proxy', 1);
  app.use(express.json({ limit: '5mb' }));
  app.use(express.urlencoded({ extended: false }));

  const isWeChatConfigured = Boolean(config.wechatAppId && config.wechatAppSecret);
  const allowMock = config.allowMockLogin !== false;

  function resolveBaseUrl(req) {
    if (config.publicBaseUrl && !config.publicBaseUrl.includes('127.0.0.1')) {
      return config.publicBaseUrl.replace(/\/+$/, '');
    }
    const host = req.get('host');
    if (host) {
      return (req.protocol || 'http') + '://' + host;
    }
    return (config.publicBaseUrl || 'http://127.0.0.1:3000').replace(/\/+$/, '');
  }

  function signUserToken(user) {
    return jwt.sign(
      {
        uid: user.id,
        openid: user.openid,
        nickname: user.nickname || 'WinToys用户'
      },
      config.jwtSecret,
      { expiresIn: '30d' }
    );
  }

  function authMiddleware(req, res, next) {
    const header = req.headers.authorization || '';
    const match = header.match(/^Bearer\s+(.+)$/i);
    if (!match) {
      return res.status(401).json({ error: '未登录或缺少令牌' });
    }
    try {
      const payload = jwt.verify(match[1], config.jwtSecret);
      req.auth = payload;
      return next();
    } catch (e) {
      return res.status(401).json({ error: '登录已过期，请重新扫码登录' });
    }
  }

  app.get('/api/health', (req, res) => {
    res.json({
      ok: true,
      mode: isWeChatConfigured ? 'wechat' : 'mock',
      version: '1.0.0',
      serverTimeMs: Date.now()
    });
  });

  app.get('/api/app/version', (req, res) => {
    res.json({
      version: config.appLatestVersion || '2.0.0',
      downloadUrl: config.appDownloadUrl || '',
      releaseNotes: config.appReleaseNotes || '支持微信扫码登录与云端数据同步'
    });
  });

  // 1. Generate WeChat / Mock QR Login Ticket
  app.post('/api/auth/wechat/qr', async (req, res) => {
    try {
      const ticket = crypto.randomBytes(16).toString('hex');
      const mode = isWeChatConfigured ? 'wechat' : 'mock';
      const expiresInSec = 300;
      const expiresAtMs = Date.now() + expiresInSec * 1000;

      await store.createLoginTicket({ ticket, mode, expiresAtMs });

      let qrUrl;
      if (isWeChatConfigured) {
        const redirectUri = encodeURIComponent(config.wechatRedirectUri || (resolveBaseUrl(req) + '/api/auth/wechat/callback'));
        qrUrl =
          'https://open.weixin.qq.com/connect/qrconnect' +
          '?appid=' + encodeURIComponent(config.wechatAppId) +
          '&redirect_uri=' + redirectUri +
          '&response_type=code' +
          '&scope=snsapi_login' +
          '&state=' + encodeURIComponent(ticket) +
          '#wechat_redirect';
      } else {
        qrUrl = resolveBaseUrl(req) + '/api/auth/wechat/mock-page?ticket=' + encodeURIComponent(ticket);
      }

      const dataUrl = await QRCode.toDataURL(qrUrl, {
        width: 240,
        margin: 1,
        color: { dark: '#111827', light: '#FFFFFF' }
      });
      const qrPngBase64 = dataUrl.replace(/^data:image\/png;base64,/, '');

      res.json({
        ticket,
        mode,
        qrUrl,
        qrPngBase64,
        expiresInSec
      });
    } catch (err) {
      res.status(500).json({ error: '生成登录二维码失败: ' + err.message });
    }
  });

  // 2. Mock QR Confirmation Web Page (used when WeChat Open Platform creds are not set yet)
  app.get('/api/auth/wechat/mock-page', async (req, res) => {
    const ticket = String(req.query.ticket || '');
    const t = await store.getLoginTicket(ticket);
    if (!t) {
      return res.status(404).send('<h3>登录二维码不存在或已失效，请在桌面端重新生成。</h3>');
    }
    const html = `<!doctype html>
<html lang="zh-CN">
<head>
<meta charset="utf-8"/>
<meta name="viewport" content="width=device-width,initial-scale=1"/>
<title>WinToys 微信模拟登录</title>
<style>
  body { margin:0; font-family: -apple-system, "Microsoft YaHei", sans-serif; background:#14151b; color:#f3f4f6; display:flex; align-items:center; justify-content:center; min-height:100vh; }
  .card { width:90%; max-width:380px; background:#1f212b; border:1px solid #353848; border-radius:14px; padding:24px; box-sizing:border-box; }
  h2 { margin:0 0 8px; font-size:20px; }
  p { margin:0 0 16px; color:#9ca3af; font-size:13px; line-height:1.5; }
  input { width:100%; box-sizing:border-box; padding:10px 12px; border-radius:8px; border:1px solid #404452; background:#14151b; color:#fff; font-size:14px; margin-bottom:14px; }
  button { width:100%; padding:11px; border:none; border-radius:8px; background:#07c160; color:#fff; font-size:15px; font-weight:600; cursor:pointer; }
  button:disabled { opacity:.6; }
  .msg { margin-top:12px; font-size:13px; color:#34d399; }
</style>
</head>
<body>
  <div class="card">
    <h2>WinToys 模拟微信授权</h2>
    <p>当前服务端处于开发/模拟登录模式（尚未填写微信开放平台 AppID）。输入演示昵称即可完成扫码登录验证。</p>
    <input id="nick" value="微信测试用户" placeholder="输入测试昵称"/>
    <button id="btn" onclick="confirmLogin()">确认授权登录</button>
    <div id="msg" class="msg"></div>
  </div>
  <script>
    async function confirmLogin() {
      const btn = document.getElementById('btn');
      btn.disabled = true;
      const nickname = document.getElementById('nick').value.trim() || '微信测试用户';
      const resp = await fetch('/api/auth/wechat/mock-confirm', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ ticket: ${JSON.stringify(ticket)}, nickname })
      });
      const data = await resp.json();
      if (resp.ok && data.ok) {
        document.getElementById('msg').textContent = '✓ 登录授权成功！请返回 WinToys 桌面端。';
      } else {
        document.getElementById('msg').style.color = '#f87171';
        document.getElementById('msg').textContent = data.error || '授权失败';
        btn.disabled = false;
      }
    }
  </script>
</body>
</html>`;
    res.type('html').send(html);
  });

  // 3. Mock Confirm Endpoint
  app.post('/api/auth/wechat/mock-confirm', async (req, res) => {
    if (isWeChatConfigured && !allowMock) {
      return res.status(403).json({ error: '生产环境已禁用模拟登录' });
    }
    try {
      const ticket = String((req.body && req.body.ticket) || '');
      const nickname = String((req.body && req.body.nickname) || '微信测试用户').trim().slice(0, 60) || '微信测试用户';
      const customOpenId = req.body && req.body.openid ? String(req.body.openid).trim() : '';

      const t = await store.getLoginTicket(ticket);
      if (!t || t.status === 'expired') {
        return res.status(400).json({ error: '二维码已过期，请刷新' });
      }

      const openid = customOpenId || ('mock_' + crypto.createHash('sha1').update(nickname).digest('hex').slice(0, 16));
      const user = await store.upsertWeChatUser({
        openid,
        unionid: null,
        nickname,
        avatarUrl: ''
      });
      const confirmed = await store.confirmLoginTicket(ticket, user.id);
      if (!confirmed) {
        return res.status(400).json({ error: '确认失败，票据已失效' });
      }
      res.json({ ok: true, user });
    } catch (err) {
      res.status(500).json({ error: err.message });
    }
  });

  // 4. Real WeChat Open Platform OAuth2 Callback
  app.get('/api/auth/wechat/callback', async (req, res) => {
    if (!isWeChatConfigured) {
      return res.status(400).send('WeChat Open Platform credentials are not configured.');
    }
    const code = String(req.query.code || '');
    const ticket = String(req.query.state || '');
    if (!code || !ticket) {
      return res.status(400).send('Missing code or state.');
    }

    try {
      const tokenUrl =
        'https://api.weixin.qq.com/sns/oauth2/access_token' +
        '?appid=' + encodeURIComponent(config.wechatAppId) +
        '&secret=' + encodeURIComponent(config.wechatAppSecret) +
        '&code=' + encodeURIComponent(code) +
        '&grant_type=authorization_code';

      const tokResp = await fetch(tokenUrl);
      const tokData = await tokResp.json();
      if (!tokData.access_token || !tokData.openid) {
        return res.status(400).send('微信授权失败: ' + (tokData.errmsg || 'invalid code'));
      }

      let nickname = '微信用户';
      let avatarUrl = '';
      let unionid = tokData.unionid || null;

      try {
        const infoUrl =
          'https://api.weixin.qq.com/sns/userinfo' +
          '?access_token=' + encodeURIComponent(tokData.access_token) +
          '&openid=' + encodeURIComponent(tokData.openid) +
          '&lang=zh_CN';
        const infoResp = await fetch(infoUrl);
        const infoData = await infoResp.json();
        if (infoData.nickname) nickname = infoData.nickname;
        if (infoData.headimgurl) avatarUrl = infoData.headimgurl;
        if (infoData.unionid) unionid = infoData.unionid;
      } catch (e) {
        // Proceed with openid even if userinfo fetch fails
      }

      const user = await store.upsertWeChatUser({
        openid: tokData.openid,
        unionid,
        nickname,
        avatarUrl
      });
      await store.confirmLoginTicket(ticket, user.id);

      res.type('html').send(
        '<!doctype html><html><meta charset="utf-8"/><body style="background:#14151b;color:#f3f4f6;font-family:sans-serif;text-align:center;padding-top:60px;">' +
        '<h2>✓ 微信登录成功</h2><p>欢迎，' + nickname.replace(/[<>&]/g, '') + '。请返回 WinToys 客户端继续使用。</p></body></html>'
      );
    } catch (err) {
      res.status(500).send('回调处理失败: ' + err.message);
    }
  });

  // 5. Client Polls Login Status
  app.get('/api/auth/wechat/poll', async (req, res) => {
    try {
      const ticket = String(req.query.ticket || '');
      if (!ticket) return res.status(400).json({ error: 'missing ticket' });

      const t = await store.getLoginTicket(ticket);
      if (!t) {
        return res.json({ status: 'expired' });
      }
      if (t.status !== 'confirmed') {
        return res.json({ status: t.status });
      }

      const user = await store.getUserById(t.userId);
      if (!user) {
        return res.json({ status: 'expired' });
      }

      const token = signUserToken(user);
      return res.json({
        status: 'confirmed',
        token,
        user: {
          id: user.id,
          openid: user.openid,
          nickname: user.nickname,
          avatarUrl: user.avatarUrl || ''
        }
      });
    } catch (err) {
      res.status(500).json({ error: err.message });
    }
  });

  // 6. Current User Info
  app.get('/api/auth/me', authMiddleware, async (req, res) => {
    const user = await store.getUserById(req.auth.uid);
    if (!user) {
      return res.status(404).json({ error: '用户不存在' });
    }
    res.json({
      user: {
        id: user.id,
        openid: user.openid,
        nickname: user.nickname,
        avatarUrl: user.avatarUrl || ''
      }
    });
  });

  // 7. Bidirectional Incremental Sync (Favorites + AI Profiles + Settings)
  app.post('/api/sync/pull-push', authMiddleware, async (req, res) => {
    try {
      const userId = req.auth.uid;
      const body = req.body || {};
      const includeApiKeys = body.includeApiKeys !== false;

      // --- A. Merge AI Favorites ---
      const existingFavs = await store.getFavorites(userId);
      const favMap = new Map();
      for (const f of existingFavs) {
        favMap.set(f.id, f);
      }

      const incomingFavs = Array.isArray(body.favorites) ? body.favorites : [];
      for (const item of incomingFavs) {
        if (!item || !item.id) continue;
        const incUpdated = Number(item.updatedAtMs || 0);
        const cur = favMap.get(item.id);
        if (!cur || incUpdated > Number(cur.updatedAtMs || 0)) {
          const merged = {
            id: String(item.id).slice(0, 64),
            question: String(item.question || ''),
            answerMarkdown: String(item.answerMarkdown || ''),
            providerLabel: String(item.providerLabel || ''),
            modelUsed: String(item.modelUsed || ''),
            createdAt: String(item.createdAt || ''),
            updatedAtMs: incUpdated > 0 ? incUpdated : Date.now(),
            deletedAtMs: item.deletedAtMs ? Number(item.deletedAtMs) : null
          };
          await store.upsertFavorite(userId, merged);
          favMap.set(merged.id, merged);
        }
      }

      // --- B. Merge AI Profiles (with optional AES-256-GCM encrypted API Key) ---
      const existingProfiles = await store.getProfiles(userId);
      const profMap = new Map();
      for (const p of existingProfiles) {
        profMap.set(p.id, p);
      }

      const incomingProfiles = Array.isArray(body.profiles) ? body.profiles : [];
      for (const item of incomingProfiles) {
        if (!item || !item.id) continue;
        const incUpdated = Number(item.updatedAtMs || 0);
        const cur = profMap.get(item.id);
        if (!cur || incUpdated > Number(cur.updatedAtMs || 0)) {
          let apiKeyEnc = cur ? cur.apiKeyEnc : null;
          if (includeApiKeys) {
            apiKeyEnc = item.apiKey ? encryptSecret(String(item.apiKey), config.apiKeyEncSecret) : null;
          }
          const merged = {
            id: String(item.id).slice(0, 64),
            name: String(item.name || 'AI 配置').slice(0, 128),
            provider: String(item.provider || 'free').slice(0, 32),
            apiUrl: String(item.apiUrl || '').slice(0, 512),
            apiKeyEnc,
            model: String(item.model || '').slice(0, 128),
            updatedAtMs: incUpdated > 0 ? incUpdated : Date.now(),
            deletedAtMs: item.deletedAtMs ? Number(item.deletedAtMs) : null
          };
          await store.upsertProfile(userId, merged);
          profMap.set(merged.id, merged);
        }
      }

      // --- C. Merge General Settings ---
      let mergedSettingsObj = null;
      const existingSettingsRow = await store.getUserSettings(userId);
      if (existingSettingsRow && existingSettingsRow.settingsJson) {
        try {
          mergedSettingsObj = JSON.parse(existingSettingsRow.settingsJson);
        } catch (e) {
          mergedSettingsObj = null;
        }
      }

      const incomingSettings = body.settings;
      if (incomingSettings && typeof incomingSettings === 'object') {
        const incUpdated = Number(incomingSettings.updatedAtMs || 0);
        const curUpdated = existingSettingsRow ? Number(existingSettingsRow.updatedAtMs || 0) : 0;
        if (!existingSettingsRow || incUpdated > curUpdated) {
          mergedSettingsObj = {
            hotkeyModifiers: Number(incomingSettings.hotkeyModifiers || 1),
            hotkeyVk: Number(incomingSettings.hotkeyVk || 32),
            translateProvider: String(incomingSettings.translateProvider || 'auto'),
            customApiUrl: String(incomingSettings.customApiUrl || ''),
            customApiKey: includeApiKeys ? String(incomingSettings.customApiKey || '') : (mergedSettingsObj && mergedSettingsObj.customApiKey ? mergedSettingsObj.customApiKey : ''),
            customModel: String(incomingSettings.customModel || 'gpt-4o-mini'),
            activeAiProfileId: String(incomingSettings.activeAiProfileId || 'free-default'),
            updatedAtMs: incUpdated > 0 ? incUpdated : Date.now()
          };
          await store.upsertUserSettings(userId, JSON.stringify(mergedSettingsObj), mergedSettingsObj.updatedAtMs);
        }
      }

      // Prepare client-friendly decrypted profiles response (respecting includeApiKeys)
      const responseProfiles = Array.from(profMap.values()).map((p) => ({
        id: p.id,
        name: p.name,
        provider: p.provider,
        apiUrl: p.apiUrl || '',
        apiKey: includeApiKeys && p.apiKeyEnc ? decryptSecret(p.apiKeyEnc, config.apiKeyEncSecret) : '',
        model: p.model || '',
        updatedAtMs: Number(p.updatedAtMs || 0),
        deletedAtMs: p.deletedAtMs ? Number(p.deletedAtMs) : null
      }));

      if (mergedSettingsObj && !includeApiKeys) {
        mergedSettingsObj = { ...mergedSettingsObj, customApiKey: '' };
      }

      res.json({
        serverTimeMs: Date.now(),
        favorites: Array.from(favMap.values()),
        profiles: responseProfiles,
        settings: mergedSettingsObj
      });
    } catch (err) {
      res.status(500).json({ error: '同步失败: ' + err.message });
    }
  });

  return app;
}

module.exports = { createApp };
