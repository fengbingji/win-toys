using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

namespace WinToys.Services
{
    public enum RandomKind
    {
        MixedAll,
        CustomString,
        Md5,
        Sha1,
        Sha256,
        Uuid,
        Uniqid,
        NumericPin
    }

    public class RandomOptions
    {
        public RandomKind Kind { get; set; }
        public int Length { get; set; }
        public bool IncludeDigits { get; set; }
        public bool IncludeLowercase { get; set; }
        public bool IncludeUppercase { get; set; }
        public bool IncludeSymbols { get; set; }
        public bool ExcludeAmbiguous { get; set; }
        public string CustomExcludedChars { get; set; }

        public RandomOptions()
        {
            Kind = RandomKind.CustomString;
            Length = 16;
            IncludeDigits = true;
            IncludeLowercase = true;
            IncludeUppercase = true;
            IncludeSymbols = false;
            ExcludeAmbiguous = true;
            CustomExcludedChars = "";
        }
    }

    public class RandomGeneratedItem
    {
        public string Label { get; set; }
        public string Value { get; set; }
        public string Detail { get; set; }
    }

    public static class RandomGeneratorService
    {
        public const string AmbiguousChars = "oO01lIi";
        private const string Digits = "0123456789";
        private const string Lowercase = "abcdefghijklmnopqrstuvwxyz";
        private const string Uppercase = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
        private const string Symbols = "!@#$%^&*()-_=+[]{}.,?;:";

        public static List<RandomGeneratedItem> GenerateBatch(RandomOptions opts, int count)
        {
            if (opts == null) opts = new RandomOptions();
            int len = Math.Max(4, Math.Min(256, opts.Length));
            int n = Math.Max(1, Math.Min(12, count));
            bool upperHex = opts.IncludeUppercase && !opts.IncludeLowercase;

            List<RandomGeneratedItem> items = new List<RandomGeneratedItem>();

            if (opts.Kind == RandomKind.MixedAll)
            {
                string customPool = BuildCharacterPool(opts);
                if (!string.IsNullOrEmpty(customPool))
                {
                    items.Add(new RandomGeneratedItem
                    {
                        Label = "自定义随机",
                        Value = GenerateFromPool(customPool, len),
                        Detail = string.Format("长度 {0} · 点击即复制并粘贴", len)
                    });
                }
                items.Add(new RandomGeneratedItem { Label = "UUID", Value = GenerateUuid(true, upperHex), Detail = "标准 36 位 GUID · 点击即复制并粘贴" });
                items.Add(new RandomGeneratedItem { Label = "MD5", Value = GenerateHash("MD5", upperHex), Detail = "32 位 MD5 摘要 · 点击即复制并粘贴" });
                items.Add(new RandomGeneratedItem { Label = "SHA-256", Value = GenerateHash("SHA256", upperHex), Detail = "64 位 SHA-256 摘要 · 点击即复制并粘贴" });
                items.Add(new RandomGeneratedItem { Label = "Uniqid", Value = GenerateUniqid(false), Detail = "13 位微秒时间戳 ID · 点击即复制并粘贴" });
                items.Add(new RandomGeneratedItem { Label = "Uniqid+", Value = GenerateUniqid(true), Detail = "23 位高熵 Uniqid · 点击即复制并粘贴" });
                return items;
            }

            if (opts.Kind == RandomKind.CustomString)
            {
                string pool = BuildCharacterPool(opts);
                if (string.IsNullOrEmpty(pool)) return items;
                for (int i = 0; i < n; i++)
                {
                    items.Add(new RandomGeneratedItem
                    {
                        Label = "随机串",
                        Value = GenerateFromPool(pool, len),
                        Detail = string.Format("长度 {0} · 字符集 {1} 个 · 点击即复制并粘贴", len, pool.Length)
                    });
                }
                return items;
            }

            if (opts.Kind == RandomKind.NumericPin)
            {
                string pinPool = FilterExcluded(Digits, opts);
                if (string.IsNullOrEmpty(pinPool)) return items;
                for (int i = 0; i < n; i++)
                {
                    items.Add(new RandomGeneratedItem
                    {
                        Label = "数字组合",
                        Value = GenerateFromPool(pinPool, len),
                        Detail = string.Format("长度 {0} · 点击即复制并粘贴", len)
                    });
                }
                return items;
            }

            if (opts.Kind == RandomKind.Md5)
            {
                for (int i = 0; i < n; i++)
                {
                    items.Add(new RandomGeneratedItem
                    {
                        Label = "MD5",
                        Value = GenerateHash("MD5", upperHex),
                        Detail = "32 位 MD5 · 点击即复制并粘贴"
                    });
                }
                return items;
            }

            if (opts.Kind == RandomKind.Sha1)
            {
                for (int i = 0; i < n; i++)
                {
                    items.Add(new RandomGeneratedItem
                    {
                        Label = "SHA-1",
                        Value = GenerateHash("SHA1", upperHex),
                        Detail = "40 位 SHA-1 · 点击即复制并粘贴"
                    });
                }
                return items;
            }

            if (opts.Kind == RandomKind.Sha256)
            {
                for (int i = 0; i < n; i++)
                {
                    items.Add(new RandomGeneratedItem
                    {
                        Label = "SHA-256",
                        Value = GenerateHash("SHA256", upperHex),
                        Detail = "64 位 SHA-256 · 点击即复制并粘贴"
                    });
                }
                return items;
            }

            if (opts.Kind == RandomKind.Uuid)
            {
                for (int i = 0; i < n; i++)
                {
                    bool hyphen = (i % 2 == 0);
                    items.Add(new RandomGeneratedItem
                    {
                        Label = hyphen ? "UUID" : "UUID32",
                        Value = GenerateUuid(hyphen, upperHex),
                        Detail = (hyphen ? "标准带横杠格式" : "紧凑 32 位格式") + " · 点击即复制并粘贴"
                    });
                }
                return items;
            }

            if (opts.Kind == RandomKind.Uniqid)
            {
                for (int i = 0; i < n; i++)
                {
                    bool moreEntropy = (i % 2 == 1);
                    items.Add(new RandomGeneratedItem
                    {
                        Label = moreEntropy ? "Uniqid+" : "Uniqid",
                        Value = GenerateUniqid(moreEntropy),
                        Detail = (moreEntropy ? "23 位高熵时间戳 ID" : "13 位十六进制时间戳 ID") + " · 点击即复制并粘贴"
                    });
                }
                return items;
            }

            return items;
        }

        public static string BuildCharacterPool(RandomOptions opts)
        {
            if (opts == null) return "";
            StringBuilder sb = new StringBuilder();
            if (opts.IncludeDigits) sb.Append(Digits);
            if (opts.IncludeLowercase) sb.Append(Lowercase);
            if (opts.IncludeUppercase) sb.Append(Uppercase);
            if (opts.IncludeSymbols) sb.Append(Symbols);

            return FilterExcluded(sb.ToString(), opts);
        }

        private static string FilterExcluded(string source, RandomOptions opts)
        {
            if (string.IsNullOrEmpty(source)) return "";
            HashSet<char> excluded = new HashSet<char>();
            if (opts != null)
            {
                if (opts.ExcludeAmbiguous)
                {
                    for (int i = 0; i < AmbiguousChars.Length; i++) excluded.Add(AmbiguousChars[i]);
                }
                if (!string.IsNullOrEmpty(opts.CustomExcludedChars))
                {
                    for (int i = 0; i < opts.CustomExcludedChars.Length; i++)
                    {
                        excluded.Add(opts.CustomExcludedChars[i]);
                    }
                }
            }

            StringBuilder sb = new StringBuilder(source.Length);
            HashSet<char> seen = new HashSet<char>();
            for (int i = 0; i < source.Length; i++)
            {
                char c = source[i];
                if (!excluded.Contains(c) && seen.Add(c))
                {
                    sb.Append(c);
                }
            }
            return sb.ToString();
        }

        public static string GenerateFromPool(string pool, int length)
        {
            if (string.IsNullOrEmpty(pool) || length <= 0) return "";
            char[] chars = new char[length];
            using (RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider())
            {
                byte[] buf = new byte[4];
                uint poolLen = (uint)pool.Length;
                uint maxValid = uint.MaxValue - (uint.MaxValue % poolLen);

                for (int i = 0; i < length; i++)
                {
                    uint val;
                    do
                    {
                        rng.GetBytes(buf);
                        val = BitConverter.ToUInt32(buf, 0);
                    } while (val >= maxValid);

                    chars[i] = pool[(int)(val % poolLen)];
                }
            }
            return new string(chars);
        }

        public static string GenerateUuid(bool withHyphens, bool uppercase)
        {
            string s = Guid.NewGuid().ToString(withHyphens ? "D" : "N");
            return uppercase ? s.ToUpperInvariant() : s.ToLowerInvariant();
        }

        public static string GenerateHash(string algoName, bool uppercase)
        {
            byte[] seed = new byte[32];
            using (RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider())
            {
                rng.GetBytes(seed);
            }

            byte[] digest;
            if (algoName == "MD5")
            {
                using (MD5 h = MD5.Create()) digest = h.ComputeHash(seed);
            }
            else if (algoName == "SHA1")
            {
                using (SHA1 h = SHA1.Create()) digest = h.ComputeHash(seed);
            }
            else
            {
                using (SHA256 h = SHA256.Create()) digest = h.ComputeHash(seed);
            }

            StringBuilder sb = new StringBuilder(digest.Length * 2);
            string fmt = uppercase ? "X2" : "x2";
            for (int i = 0; i < digest.Length; i++) sb.Append(digest[i].ToString(fmt));
            return sb.ToString();
        }

        public static string GenerateUniqid(bool moreEntropy)
        {
            // Unix seconds (8 hex) + microseconds (5 hex) + optional 10-char entropy tail
            DateTime epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            long ticks = (DateTime.UtcNow - epoch).Ticks;
            long sec = ticks / TimeSpan.TicksPerSecond;
            long usec = (ticks % TimeSpan.TicksPerSecond) / 10;

            // Add small random jitter to microsecond when called in tight loops
            byte[] r = new byte[4];
            using (RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider())
            {
                rng.GetBytes(r);
            }
            usec = (usec + (BitConverter.ToUInt16(r, 0) % 1000)) % 0xFFFFF;

            string baseId = string.Format("{0:x8}{1:x5}", sec, usec);
            if (!moreEntropy) return baseId;

            uint tail = BitConverter.ToUInt32(r, 0) % 1000000000;
            return baseId + "." + tail.ToString("D9");
        }
    }
}
