# 宝塔面板部署指南（Node.js + MySQL）

## 1. 准备 MySQL 数据库
1. 登录宝塔面板 → **数据库** → **添加数据库**。
2. 数据库名填 `wintoys`，字符集选择 `utf8mb4`，记录用户名与密码。
3. （可选）导入 `sql/schema.sql`；服务首次启动时也会自动执行 `CREATE TABLE IF NOT EXISTS` 建表。

## 2. 上传并创建 Node 项目
1. 将本 `server/` 目录上传到服务器（例如 `/www/wwwroot/wintoys-server`）。
2. 复制 `.env.example` 为 `.env`，修改以下配置：
   - `PORT=3000`
   - `PUBLIC_BASE_URL=https://你的域名`
   - `JWT_SECRET` 与 `API_KEY_ENC_SECRET` 替换为随机长密钥
   - `DB_USER` / `DB_PASSWORD` / `DB_NAME` 填写第 1 步创建的数据库信息
   - **微信登录**：
     - 开发测试阶段可将 `WECHAT_APP_ID` 和 `WECHAT_APP_SECRET` 留空（自动启用模拟扫码授权页）。
     - 正式上线时在微信开放平台申请**网站应用**并通过认证，填入 `WECHAT_APP_ID`、`WECHAT_APP_SECRET`、`WECHAT_REDIRECT_URI=https://你的域名/api/auth/wechat/callback`，并将 `ALLOW_MOCK_LOGIN=false`。
3. 宝塔面板 → **网站** → **Node 项目** → **添加 Node 项目**：
   - 项目目录：`/www/wwwroot/wintoys-server`
   - Node 版本：建议 v18+ / v20+
   - 启动选项：`start`（即 `node src/index.js`）
   - 项目端口：`3000`
   - 点击 **模块管理 / 安装依赖**（或目录内执行 `npm install --production`）。

## 3. 绑定域名与 HTTPS（Nginx 反向代理）
1. 在该 Node 项目的设置中绑定你的域名（如 `api.yourdomain.com`）。
2. **SSL** → 申请 Let's Encrypt 免费证书并开启强制 HTTPS。
3. 确认宝塔自动生成的 Nginx 反向代理已将 `/` 转发到 `http://127.0.0.1:3000`（保留 `Host`、`X-Real-IP`、`X-Forwarded-Proto` 请求头）。
4. 浏览器访问 `https://api.yourdomain.com/api/health`，返回 `{"ok":true,...}` 即部署成功！
