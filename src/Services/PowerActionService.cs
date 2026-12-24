using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WinToys.Models;
using Forms = System.Windows.Forms;

namespace WinToys.Services
{
    public sealed class PowerActionService
    {
        private sealed class PowerActionDef
        {
            public PowerActionKind Kind;
            public string Title;
            public string Subtitle;
            public string[] Keywords;
            public List<string[]> TitleUnits;
            public string EnglishInitials;
            public ImageSource Icon;
        }

        private readonly PinyinService _pinyin;
        private readonly List<PowerActionDef> _actions = new List<PowerActionDef>();

        public PowerActionService(PinyinService pinyin)
        {
            _pinyin = pinyin;

            _actions.Add(new PowerActionDef
            {
                Kind = PowerActionKind.Sleep,
                Title = "睡眠",
                Subtitle = "使计算机进入低功耗睡眠状态（保留当前工作现场） · Enter 或点击执行",
                Keywords = new string[] { "sleep", "shuimian", "sm", "待机", "daiji", "dj", "suspend", "standby" },
                TitleUnits = _pinyin.ExtractUnits("睡眠"),
                EnglishInitials = "",
                Icon = CreateSleepIcon()
            });

            _actions.Add(new PowerActionDef
            {
                Kind = PowerActionKind.Hibernate,
                Title = "休眠",
                Subtitle = "将内存状态保存到硬盘并完全断电 · Enter 或点击执行",
                Keywords = new string[] { "hibernate", "hib", "xiumian", "xm" },
                TitleUnits = _pinyin.ExtractUnits("休眠"),
                EnglishInitials = "",
                Icon = CreateHibernateIcon()
            });
        }

        public List<KeyValuePair<int, SearchResultItem>> SearchScored(string rawQuery)
        {
            List<KeyValuePair<int, SearchResultItem>> results = new List<KeyValuePair<int, SearchResultItem>>();
            if (string.IsNullOrWhiteSpace(rawQuery)) return results;

            string query = rawQuery.Trim();
            string lower = query.ToLowerInvariant();

            // Prevent accidental single-letter ASCII matches (e.g. typing 's' or 'x')
            if (IsAsciiOnly(lower) && lower.Length < 2)
            {
                return results;
            }

            for (int i = 0; i < _actions.Count; i++)
            {
                PowerActionDef def = _actions[i];
                int score = _pinyin.ComputeTextMatchScore(def.Title, null, def.EnglishInitials, query, def.TitleUnits);

                for (int k = 0; k < def.Keywords.Length; k++)
                {
                    string kw = def.Keywords[k];
                    if (kw == lower)
                    {
                        score = Math.Max(score, 1005);
                    }
                    else if (kw.StartsWith(lower, StringComparison.Ordinal))
                    {
                        score = Math.Max(score, 965);
                    }
                    else if (lower.Length >= 3 && kw.IndexOf(lower, StringComparison.Ordinal) >= 0)
                    {
                        score = Math.Max(score, 870);
                    }
                }

                if (score > 0)
                {
                    SearchResultItem item = new SearchResultItem
                    {
                        Kind = ResultKind.SystemAction,
                        Title = def.Title,
                        Subtitle = def.Subtitle,
                        BadgeText = "系统电源",
                        Icon = def.Icon,
                        PowerAction = def.Kind
                    };
                    results.Add(new KeyValuePair<int, SearchResultItem>(score, item));
                }
            }

            return results;
        }

        public static bool CanHibernate()
        {
            try
            {
                SYSTEM_POWER_CAPABILITIES spc;
                if (GetPwrCapabilities(out spc))
                {
                    return spc.HiberFilePresent != 0 || spc.SystemS4 != 0;
                }
            }
            catch
            {
            }
            return true;
        }

        public static bool CanSleep()
        {
            try
            {
                SYSTEM_POWER_CAPABILITIES spc;
                if (GetPwrCapabilities(out spc))
                {
                    return spc.SystemS1 != 0 || spc.SystemS2 != 0 || spc.SystemS3 != 0 || spc.AoAc != 0;
                }
            }
            catch
            {
            }
            return true;
        }

        public static bool QueryPowerCapabilitiesSupported(out bool sleepSupported, out bool hibernateSupported)
        {
            sleepSupported = false;
            hibernateSupported = false;
            try
            {
                SYSTEM_POWER_CAPABILITIES spc;
                if (GetPwrCapabilities(out spc))
                {
                    sleepSupported = (spc.SystemS1 != 0 || spc.SystemS2 != 0 || spc.SystemS3 != 0 || spc.AoAc != 0);
                    hibernateSupported = (spc.HiberFilePresent != 0 && spc.SystemS4 != 0);
                    return true;
                }
            }
            catch
            {
            }
            return false;
        }

        public static void ExecuteAsync(PowerActionKind kind, Action<string> onError)
        {
            if (kind == PowerActionKind.Hibernate && !CanHibernate())
            {
                if (onError != null)
                {
                    onError("当前系统未启用休眠功能，请以管理员身份执行 powercfg /h on 开启");
                }
                return;
            }

            if (kind == PowerActionKind.Sleep && !CanSleep())
            {
                if (onError != null)
                {
                    onError("当前系统或显卡驱动不支持睡眠状态");
                }
                return;
            }

            Task.Run(delegate()
            {
                // Brief delay so the launcher window hides cleanly before suspending
                System.Threading.Thread.Sleep(140);
                try
                {
                    Forms.PowerState state = (kind == PowerActionKind.Hibernate)
                        ? Forms.PowerState.Hibernate
                        : Forms.PowerState.Suspend;

                    bool ok = Forms.Application.SetSuspendState(state, false, false);
                    if (!ok && onError != null)
                    {
                        onError(kind == PowerActionKind.Hibernate
                            ? "进入休眠失败，请检查系统休眠权限或配置"
                            : "进入睡眠失败，请检查系统电源设置");
                    }
                }
                catch (Exception ex)
                {
                    if (onError != null) onError(ex.Message);
                }
            });
        }

        private static bool IsAsciiOnly(string s)
        {
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] > 127) return false;
            }
            return true;
        }

        private static ImageSource CreateSleepIcon()
        {
            DrawingVisual visual = new DrawingVisual();
            using (DrawingContext dc = visual.RenderOpen())
            {
                dc.DrawRoundedRectangle(
                    new SolidColorBrush(Color.FromRgb(79, 70, 229)),
                    null,
                    new Rect(0, 0, 26, 26),
                    6,
                    6);

                // Crescent moon vector glyph
                Geometry moon = Geometry.Parse("M 15.5,6.2 C 11.2,6.4 8,9.9 8,14.1 C 8,18.4 11.5,21.8 15.8,21.8 C 17.7,21.8 19.4,21.1 20.8,19.9 C 17.2,19.8 14.3,16.9 14.3,13.2 C 14.3,10.4 15.9,7.9 18.2,6.7 C 17.3,6.3 16.4,6.2 15.5,6.2 Z");
                dc.DrawGeometry(Brushes.White, null, moon);
            }
            RenderTargetBitmap rtb = new RenderTargetBitmap(26, 26, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(visual);
            rtb.Freeze();
            return rtb;
        }

        private static ImageSource CreateHibernateIcon()
        {
            DrawingVisual visual = new DrawingVisual();
            using (DrawingContext dc = visual.RenderOpen())
            {
                dc.DrawRoundedRectangle(
                    new SolidColorBrush(Color.FromRgb(2, 132, 199)),
                    null,
                    new Rect(0, 0, 26, 26),
                    6,
                    6);

                Pen pen = new Pen(Brushes.White, 2.0);
                pen.StartLineCap = PenLineCap.Round;
                pen.EndLineCap = PenLineCap.Round;

                // Power symbol: open circle + vertical stem
                Geometry arc = Geometry.Parse("M 9.2,9.2 A 5.8,5.8 0 1 0 16.8,9.2");
                dc.DrawGeometry(null, pen, arc);
                dc.DrawLine(pen, new Point(13, 6.0), new Point(13, 12.2));
            }
            RenderTargetBitmap rtb = new RenderTargetBitmap(26, 26, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(visual);
            rtb.Freeze();
            return rtb;
        }

        #region Native Power Capabilities

        [StructLayout(LayoutKind.Sequential)]
        private struct BATTERY_REPORTING_SCALE
        {
            public uint Granularity;
            public uint Capacity;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SYSTEM_POWER_CAPABILITIES
        {
            public byte PowerButtonPresent;
            public byte SleepButtonPresent;
            public byte LidPresent;
            public byte SystemS1;
            public byte SystemS2;
            public byte SystemS3;
            public byte SystemS4;
            public byte SystemS5;
            public byte HiberFilePresent;
            public byte FullWake;
            public byte VideoDimPresent;
            public byte ApmPresent;
            public byte UpsPresent;
            public byte ThermalControl;
            public byte ProcessorThrottle;
            public byte ProcessorMinThrottle;
            public byte ProcessorMaxThrottle;
            public byte FastSystemS4;
            public byte Hiberboot;
            public byte WakeAlarmPresent;
            public byte AoAc;
            public byte DiskSpinDown;
            public byte HiberFileType;
            public byte AoAcConnectivitySupported;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 6)]
            public byte[] spare3;
            public byte SystemBatteriesPresent;
            public byte BatteriesAreShortTerm;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 3)]
            public BATTERY_REPORTING_SCALE[] BatteryScale;
            public uint AcOnLineWake;
            public uint SoftLidWake;
            public uint RtcWake;
            public uint MinDeviceWakeState;
            public uint DefaultLowLatencyWake;
        }

        [DllImport("powrprof.dll", SetLastError = true)]
        private static extern bool GetPwrCapabilities(out SYSTEM_POWER_CAPABILITIES lpSystemPowerCapabilities);

        #endregion
    }
}
