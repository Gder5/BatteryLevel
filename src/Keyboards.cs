using System;
using System.Collections.Generic;
using System.Threading;

namespace BatteryLevel
{
    /// <summary>
    /// 国产无线键盘常用方案：荣源（AJAZZ / Akko / MonsGeek / Attack Shark，键鼠套装共用接收器）、
    /// BY 方案（狼蛛 F75 / F87 Pro、迈从、红龙）、松翰（黑爵 AK820、RK、EPOMAKER 等）与 Semico。
    /// 协议参考 ak820-rs、OpenMouse 与 Wireless-Device-Battery-Monitor。
    /// </summary>
    static class Keyboards
    {
        public static void Register(List<VendorDriver> list)
        {
            list.Add(new VendorDriver("荣源接收器", (h, g) => rongyuan.Contains(Key(h)) && h.Interface == 2 && h.Is(0xFFFF, 2) && h.FeatLen >= 7, ReadRongyuan));
            list.Add(new VendorDriver("BY 键盘", IsBy, ReadBy));
            list.Add(new VendorDriver("松翰键盘", IsSonix, ReadSonix));
            list.Add(new VendorDriver("Semico 键盘", (h, g) => h.Vid == 0x1A2C && Vendors.In(h.Pid, 0xA034, 0xA036) && h.Is(0xFF02, 2) && h.OutLen == 65, ReadSemico));
            list.Add(new VendorDriver("狼蛛 F87S", (h, g) => Key(h) == 0x0C45FEF9 && h.Is(0xFF60, 0x61) && h.OutLen == 65 && h.InLen >= 28, ReadF87S));
        }

        static uint Key(HidInfo h) { return (uint)h.Vid << 16 | h.Pid; }

        static bool Done(VendorGroup g, int level, bool charging, string name, bool wired)
        {
            if (level > 100) return true;
            var d = g.Add(level, charging);
            d.Kind = DeviceKind.Keyboard;
            d.Wired = wired;
            d.Name = name;
            return true;
        }

        /// <summary>优先使用键盘自报的名称，只有“Receiver”之类的通用名称时才用备选名。</summary>
        static string ProductOr(VendorGroup g, string fallback)
        {
            var p = Vendors.CleanName(g.Product);
            return Discovery.IsGeneric(p) || p.IndexOf("Wireless", StringComparison.OrdinalIgnoreCase) == 0
                || p.IndexOf("Receiver", StringComparison.OrdinalIgnoreCase) >= 0 || p.StartsWith("2.4G", StringComparison.OrdinalIgnoreCase) ? fallback : p;
        }

        // ───────── 荣源：一个接收器可同时带一把键盘和一只鼠标 ─────────

        static readonly HashSet<uint> rongyuan = new HashSet<uint>
        {
            0x046A012F, 0x0DB0197E, 0x0DB08E9A, 0x145F0376, 0x145F038D, 0x14A5C045, 0x25AA2008, 0x25AA4008, 0x25AA4018, 0x31514011,
            0x31514014, 0x31514017, 0x31514021, 0x31514027, 0x3151402D, 0x31514038, 0x31515006, 0x31515007, 0x31515008,
            0x31515020, 0x31515026, 0x3151502B, 0x31515031, 0x31515037, 0x31515038, 0x3151503D, 0x3151503F, 0x31515040,
            0x31515042, 0x31515045, 0x3151504B, 0x3151504E, 0x31515050, 0x31515052, 0x31515055, 0x3151505A, 0x342DE3E0,
            0x342DE3E1, 0x342DE3E2, 0x342DE3E6, 0x342DE3E7, 0x342DE3E8, 0x342DE3F5, 0x342DE3F6, 0x342DE3F7, 0x342DE3FB,
            0x342DE3FC, 0x342DE3FD, 0x347AA302, 0x347AA305, 0x374AA205, 0x374AA217, 0x374AA220, 0x374AA223, 0x374AA226,
            0x374AA229, 0x374AA234, 0x374AA237, 0x374AA251, 0x374AA263, 0x374AA268, 0x374AA272, 0x374AA311, 0x374AA314,
            0x374AA319, 0x374AA322, 0x374AA329, 0x374AA340, 0x374AA355, 0x379A1804, 0x379A1806, 0x379A1807, 0x38A90002,
            0x38EE0000, 0x38EE0002, 0x38EE0004, 0x38EE0039,
            0x391D1A04, 0x391D1A08, 0x391D1A0E, 0x391D1A13, 0x391D1A25, 0x391D1A2B, 0x391D1A34, 0x391D2017, 0x391D2A05
        };

        static bool ReadRongyuan(HidInfo h, VendorGroup g)
        {
            using (var p = HidPort.Open(h))
            {
                byte[] r = null;
                for (int i = 0; i < 3; i++)
                {
                    if (!p.SetFeature(0x00, 0xF7)) return false;
                    Thread.Sleep(i == 0 ? 20 : 60);
                    r = p.GetFeature(0);
                    if (r == null) return false;
                    if ((r[2] | r[3] | r[4] | r[5] | r[6]) != 0) break;
                }
                // [2] 键盘%  [3] 鼠标%  [4] 键盘离线  [5] 鼠标离线
                for (int slot = 0; slot < 2; slot++)
                {
                    int level = r[2 + slot];
                    if (r[4 + slot] != 0 || level < 1 || level > 100) continue;
                    var d = g.Add(level, false);
                    d.Kind = slot == 0 ? DeviceKind.Keyboard : DeviceKind.Mouse;
                    d.Wired = false;
                    d.Sub = slot == 0 ? "kb" : "ms";
                    d.Name = slot == 0 ? ProductOr(g, "无线键盘") : Key(h) == 0x3151402D ? "Attack Shark R3" : "无线鼠标";
                }
                return true;
            }
        }

        // ───────── BY 方案：20 字节报告 13，命令 4A，末字节为前 19 字节之和 ─────────

        static bool IsBy(HidInfo h, VendorGroup g)
        {
            if (h.OutLen != 20 || h.InLen != 20 || h.Usage != 2) return false;
            switch (Key(h))
            {
                case 0x3554FA09: case 0x3554FA08: case 0x3554FB40: case 0x41E42001: case 0x41E42004:
                case 0x258A024F: case 0x258A027B: case 0x258A027F:
                    return h.UsagePage == 0xFF02 || h.UsagePage == 0xFF04;
                case 0x05AC024F:      // 借用苹果的厂商 ID，须布局完全一致
                    return h.Interface == 1 && h.UsagePage == 0xFF02 && g.Has(x => x.Interface == 1 && x.Is(0xFF04, 2) && x.FeatLen > 0);
                default: return false;
            }
        }

        static bool ReadBy(HidInfo h, VendorGroup g)
        {
            using (var p = HidPort.Open(h))
                for (int i = 0; i < 2; i++)     // 键盘刚唤醒时第一条查询可能没有应答
                {
                    var f = new byte[20];
                    f[0] = 0x13; f[1] = 0x4A; f[2] = (byte)i;
                    f[19] = Vendors.Sum(f, 0, 19);
                    var r = p.Ask(1300, x => x.Length >= 20 && x[0] == 0x13 && (x[1] & 0x7F) == 0x4A && x[5] != 0
                        && (x[19] == Vendors.Sum(x, 0, 19) || (x[19] == 0 && x[2] == 1 && x[3] == 0)), f);
                    if (r == null) continue;
                    bool charging = r[6] >> 4 != 0;      // [5] 电量%，[6] 高 4 位为充电标志
                    if (charging && h.Pid == 0x2004)     // 该型号充电时上报固定值，不可信
                    {
                        var c = g.AddCharging();
                        c.Kind = DeviceKind.Keyboard;
                        c.Name = ProductOr(g, "无线键盘");
                        c.Wired = false;
                        return true;
                    }
                    return Done(g, r[5], charging, ProductOr(g, "无线键盘"), false);
                }
            return false;
        }

        // ───────── 松翰：33 字节报告，20 01 查询 ─────────

        static readonly HashSet<uint> sonix = new HashSet<uint>
        {
            0x05AC024F, 0x0C45FEFE, 0x0C45FDFD, 0x342DE479, 0x342DE411, 0x342DE489, 0x342DE485, 0x342DE4BC, 0x342DE4C2, 0x342DE407,
            0x388D0003, 0x0DB00CA0, 0x36B030BD, 0x342DE51A, 0x342DE487, 0x342DE537, 0x19F53245, 0x362DD028, 0x362DD030, 0x362DD101,
            0x342DE49F, 0x0DB08A8F, 0x373B111F, 0x55D40664, 0x373B1053, 0x6D668888, 0x373B1151, 0x373B1193, 0x373B11FF, 0x6D668572,
            0x36B03122, 0x342DE4C5, 0x342DE471, 0x19F532F5, 0x36B03035, 0x36B03005, 0x342DEA80, 0x36B02003, 0x362DD107
        };

        static bool IsSonix(HidInfo h, VendorGroup g)
        {
            if (!sonix.Contains(Key(h)) || !h.Is(0xFF60, 0x61) || h.OutLen != 33 || h.InLen != 33) return false;
            return (h.Vid != 0x05AC && h.Vid != 0x0C45) || h.Interface == 3;
        }

        static bool ReadSonix(HidInfo h, VendorGroup g)
        {
            var f = new byte[33];
            f[1] = 0x20; f[2] = 0x01;
            f[32] = Vendors.Sum(f, 1, 32);
            using (var p = HidPort.Open(h))
            {
                Func<byte[], bool> match = x => Vendors.Starts(x, 5, 0, 0x20, 0x01, 0x00);
                var r = p.Ask(500, match, f) ?? p.Ask(500, match, f);
                if (r == null) return false;
                if (r[4] == 0) return true;      // 键盘未开机，或正处于蓝牙/有线模式
                return Done(g, r[4], false, ProductOr(g, "无线键盘"), false);
            }
        }

        // ───────── Semico（数据线直连；其接收器会主动上报，由 PassiveHid 处理） ─────────

        static bool ReadSemico(HidInfo h, VendorGroup g)
        {
            using (var p = HidPort.Open(h))
            {
                var r = p.Ask(500, x => Vendors.Starts(x, 8, 0, 0xAA, 0x55, 0xCC, 0x33, 0x0E), 0x00, 0xAA, 0x55, 0xCC, 0x33, 0x0E);
                if (r == null) return false;
                return r[7] == 0 || Done(g, r[6], true, h.Pid == 0xA034 ? "Attack Shark X98" : "黑爵 AK820 Max Plus", true);
            }
        }

        static bool ReadF87S(HidInfo h, VendorGroup g)
        {
            using (var p = HidPort.Open(h))
            {
                var r = p.Ask(500, x => Vendors.Starts(x, 28, 0, 0x55, 0x10, 0x38), 0x00, 0xAA, 0x10, 0x38, 0, 0, 0, 0x01);
                return r != null && Done(g, r[26], r[27] != 0, "狼蛛 F87S", false);
            }
        }
    }
}
