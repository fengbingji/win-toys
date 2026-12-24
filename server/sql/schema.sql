CREATE DATABASE IF NOT EXISTS `wintoys` DEFAULT CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci;
USE `wintoys`;

CREATE TABLE IF NOT EXISTS `users` (
  `id` BIGINT NOT NULL AUTO_INCREMENT,
  `wechat_openid` VARCHAR(128) NOT NULL,
  `wechat_unionid` VARCHAR(128) NULL,
  `nickname` VARCHAR(128) NOT NULL DEFAULT 'WinToys用户',
  `avatar_url` VARCHAR(512) NULL,
  `created_at` DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
  `last_login_at` DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  PRIMARY KEY (`id`),
  UNIQUE KEY `uk_openid` (`wechat_openid`),
  KEY `idx_unionid` (`wechat_unionid`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

CREATE TABLE IF NOT EXISTS `login_tickets` (
  `ticket` VARCHAR(64) NOT NULL,
  `mode` VARCHAR(16) NOT NULL DEFAULT 'mock',
  `status` VARCHAR(16) NOT NULL DEFAULT 'pending',
  `user_id` BIGINT NULL,
  `expires_at_ms` BIGINT NOT NULL,
  `created_at` DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
  PRIMARY KEY (`ticket`),
  KEY `idx_expires` (`expires_at_ms`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

CREATE TABLE IF NOT EXISTS `ai_favorites` (
  `user_id` BIGINT NOT NULL,
  `id` VARCHAR(64) NOT NULL,
  `question` TEXT NOT NULL,
  `answer_markdown` LONGTEXT NOT NULL,
  `provider_label` VARCHAR(128) NULL,
  `model_used` VARCHAR(128) NULL,
  `created_at` VARCHAR(64) NULL,
  `updated_at_ms` BIGINT NOT NULL,
  `deleted_at_ms` BIGINT NULL,
  PRIMARY KEY (`user_id`, `id`),
  KEY `idx_fav_updated` (`user_id`, `updated_at_ms`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

CREATE TABLE IF NOT EXISTS `ai_profiles` (
  `user_id` BIGINT NOT NULL,
  `id` VARCHAR(64) NOT NULL,
  `name` VARCHAR(128) NOT NULL,
  `provider` VARCHAR(32) NOT NULL DEFAULT 'free',
  `api_url` VARCHAR(512) NULL,
  `api_key_enc` TEXT NULL,
  `model` VARCHAR(128) NULL,
  `updated_at_ms` BIGINT NOT NULL,
  `deleted_at_ms` BIGINT NULL,
  PRIMARY KEY (`user_id`, `id`),
  KEY `idx_prof_updated` (`user_id`, `updated_at_ms`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

CREATE TABLE IF NOT EXISTS `user_settings` (
  `user_id` BIGINT NOT NULL,
  `settings_json` LONGTEXT NOT NULL,
  `updated_at_ms` BIGINT NOT NULL,
  PRIMARY KEY (`user_id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;
