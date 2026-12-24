const assert = require('assert');
const http = require('http');
const { createApp } = require('../src/app');
const { MemoryStore } = require('../src/storage');

async function request(port, method, path, body, token) {
  return new Promise((resolve, reject) => {
    const payload = body ? JSON.stringify(body) : null;
    const headers = { 'Content-Type': 'application/json' };
    if (token) headers['Authorization'] = 'Bearer ' + token;
    if (payload) headers['Content-Length'] = Buffer.byteLength(payload);

    const req = http.request({ hostname: '127.0.0.1', port, path, method, headers }, (res) => {
      let data = '';
      res.on('data', (chunk) => { data += chunk; });
      res.on('end', () => {
        let json = null;
        try { json = JSON.parse(data); } catch (e) {}
        resolve({ status: res.statusCode, data, json });
      });
    });
    req.on('error', reject);
    if (payload) req.write(payload);
    req.end();
  });
}

async function runTests() {
  const store = new MemoryStore();
  await store.init();

  const app = createApp(store, {
    publicBaseUrl: 'http://127.0.0.1',
    jwtSecret: 'test-jwt-secret',
    apiKeyEncSecret: 'test-enc-secret',
    wechatAppId: '',
    wechatAppSecret: '',
    allowMockLogin: true,
    appLatestVersion: '2.1.0',
    appDownloadUrl: 'https://example.com/WinToys.zip',
    appReleaseNotes: 'Test release'
  });

  const server = await new Promise((resolve) => {
    const s = app.listen(0, '127.0.0.1', () => resolve(s));
  });
  const port = server.address().port;

  try {
    // 1. Health & version
    const h = await request(port, 'GET', '/api/health');
    assert.strictEqual(h.status, 200);
    assert.strictEqual(h.json.ok, true);
    assert.strictEqual(h.json.mode, 'mock');

    const v = await request(port, 'GET', '/api/app/version');
    assert.strictEqual(v.status, 200);
    assert.strictEqual(v.json.version, '2.1.0');

    // 2. QR creation -> poll pending -> mock confirm -> poll confirmed -> JWT
    const qr = await request(port, 'POST', '/api/auth/wechat/qr', {});
    assert.strictEqual(qr.status, 200);
    assert.ok(qr.json.ticket);
    assert.ok(qr.json.qrPngBase64.length > 50);

    const poll1 = await request(port, 'GET', '/api/auth/wechat/poll?ticket=' + qr.json.ticket);
    assert.strictEqual(poll1.json.status, 'pending');

    const conf = await request(port, 'POST', '/api/auth/wechat/mock-confirm', {
      ticket: qr.json.ticket,
      nickname: '测试员小王'
    });
    assert.strictEqual(conf.status, 200);
    assert.strictEqual(conf.json.ok, true);

    const poll2 = await request(port, 'GET', '/api/auth/wechat/poll?ticket=' + qr.json.ticket);
    assert.strictEqual(poll2.json.status, 'confirmed');
    assert.ok(poll2.json.token);
    assert.strictEqual(poll2.json.user.nickname, '测试员小王');

    const token = poll2.json.token;

    // 3. Auth me
    const me = await request(port, 'GET', '/api/auth/me', null, token);
    assert.strictEqual(me.status, 200);
    assert.strictEqual(me.json.user.nickname, '测试员小王');

    // 4. Sync pull-push across Device A and Device B (favorites + encrypted API key + tombstone)
    const now = Date.now();
    const syncA = await request(port, 'POST', '/api/sync/pull-push', {
      includeApiKeys: true,
      favorites: [
        { id: 'fav1', question: '什么是TCP', answerMarkdown: '**TCP**', providerLabel: 'GLM', modelUsed: 'glm-4-flash', createdAt: '2026-12-24 08:00', updatedAtMs: now, deletedAtMs: null }
      ],
      profiles: [
        { id: 'p1', name: '智谱', provider: 'custom', apiUrl: 'https://open.bigmodel.cn/api/paas/v4', apiKey: 'secret-key-xyz', model: 'glm-4-flash', updatedAtMs: now, deletedAtMs: null }
      ],
      settings: {
        hotkeyModifiers: 1,
        hotkeyVk: 32,
        translateProvider: 'auto',
        customApiUrl: '',
        customApiKey: '',
        customModel: 'gpt-4o-mini',
        activeAiProfileId: 'p1',
        updatedAtMs: now
      }
    }, token);

    assert.strictEqual(syncA.status, 200);
    assert.strictEqual(syncA.json.favorites.length, 1);
    assert.strictEqual(syncA.json.profiles[0].apiKey, 'secret-key-xyz');

    // Verify encrypted at rest in store
    const storedProfiles = await store.getProfiles(poll2.json.user.id);
    assert.ok(storedProfiles[0].apiKeyEnc && !storedProfiles[0].apiKeyEnc.includes('secret-key-xyz'));

    // Device B pushes fav2 WITHOUT includeApiKeys -> gets both fav1 & fav2, and no apiKey exposed
    const syncB = await request(port, 'POST', '/api/sync/pull-push', {
      includeApiKeys: false,
      favorites: [
        { id: 'fav2', question: '什么是UDP', answerMarkdown: '**UDP**', providerLabel: 'GLM', modelUsed: 'glm-4-flash', createdAt: '2026-12-24 08:01', updatedAtMs: now + 100, deletedAtMs: null }
      ],
      profiles: [],
      settings: null
    }, token);
    assert.strictEqual(syncB.status, 200);
    assert.strictEqual(syncB.json.favorites.length, 2);
    assert.strictEqual(syncB.json.profiles[0].apiKey, '');

    // Device A deletes fav1 with newer tombstone -> Device B pulls deletion
    const syncDel = await request(port, 'POST', '/api/sync/pull-push', {
      includeApiKeys: true,
      favorites: [
        { id: 'fav1', question: '什么是TCP', answerMarkdown: '**TCP**', providerLabel: 'GLM', modelUsed: 'glm-4-flash', createdAt: '2026-12-24 08:00', updatedAtMs: now + 500, deletedAtMs: now + 500 }
      ],
      profiles: [],
      settings: null
    }, token);
    const fav1After = syncDel.json.favorites.find((f) => f.id === 'fav1');
    assert.ok(fav1After && fav1After.deletedAtMs > 0);

    console.log('All server tests passed!');
  } finally {
    server.close();
    await store.close();
  }
}

runTests().catch((err) => {
  console.error('Server test failed:', err);
  process.exit(1);
});
