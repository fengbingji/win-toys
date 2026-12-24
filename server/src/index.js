require('dotenv').config();
const { createApp } = require('./app');
const { MySqlStore, MemoryStore } = require('./storage');

async function main() {
  const port = Number(process.env.PORT || 3000);
  const useMemory = process.env.USE_MEMORY_STORE === 'true';

  const store = useMemory
    ? new MemoryStore()
    : new MySqlStore({
        host: process.env.DB_HOST || '127.0.0.1',
        port: Number(process.env.DB_PORT || 3306),
        user: process.env.DB_USER || 'wintoys',
        password: process.env.DB_PASSWORD || '',
        database: process.env.DB_NAME || 'wintoys'
      });

  await store.init();

  const config = {
    publicBaseUrl: process.env.PUBLIC_BASE_URL || ('http://127.0.0.1:' + port),
    jwtSecret: process.env.JWT_SECRET || 'dev-jwt-secret-change-me',
    apiKeyEncSecret: process.env.API_KEY_ENC_SECRET || 'dev-enc-secret-change-me',
    wechatAppId: process.env.WECHAT_APP_ID || '',
    wechatAppSecret: process.env.WECHAT_APP_SECRET || '',
    wechatRedirectUri: process.env.WECHAT_REDIRECT_URI || '',
    allowMockLogin: process.env.ALLOW_MOCK_LOGIN !== 'false',
    appLatestVersion: process.env.APP_LATEST_VERSION || '2.0.0',
    appDownloadUrl: process.env.APP_DOWNLOAD_URL || '',
    appReleaseNotes: process.env.APP_RELEASE_NOTES || ''
  };

  const app = createApp(store, config);
  app.listen(port, '0.0.0.0', () => {
    console.log(`[WinToys Sync Server] listening on http://0.0.0.0:${port} (store=${useMemory ? 'memory' : 'mysql'}, auth=${config.wechatAppId ? 'wechat' : 'mock'})`);
  });
}

main().catch((err) => {
  console.error('[Fatal]', err);
  process.exit(1);
});
