using System;
using System.Collections.Generic;

namespace BatteryLevel
{
    /// <summary>
    /// 赛睿：Arctis 系列无线耳机，Aerox / Prime / Rival 系列无线鼠标。
    /// 协议参考 HeadsetControl、rivalcfg 与 Wireless-Device-Battery-Monitor。
    /// </summary>
    static class SteelSeries
    {
        const ushort Vid = 0x1038;

        public static void Register(List<VendorDriver> list)
        {
            list.Add(new VendorDriver("赛睿耳机", IsHeadset, ReadHeadset));
            list.Add(new VendorDriver("赛睿鼠标", IsMouse, ReadMouse));
        }

        // ───────── 耳机 ─────────

        static readonly ushort[] Arctis1 = { 0x12B3, 0x12B6, 0x12D7 };
        static readonly ushort[] Arctis7 = { 0x1260, 0x12AD, 0x1252 };
        static readonly ushort[] NovaPro = { 0x12E0, 0x12E5, 0x225D };
        static readonly ushort[] Arctis7Plus = { 0x220E, 0x2212, 0x2216, 0x2236 };
        static readonly ushort[] Nova5 = { 0x2269, 0x226D, 0x2232, 0x2253 };
        static readonly ushort[] GameBuds = { 0x230A, 0x2317 };
        static readonly ushort[] Nova7 = { 0x2202, 0x22A1, 0x227E, 0x2206, 0x2258, 0x229E, 0x22AD, 0x223A, 0x22A9, 0x227A, 0x22A4, 0x22A5, 0x220A, 0x22A7 };
        static readonly ushort[] Nova7Steps = { 0x2202, 0x2206, 0x220A, 0x223A, 0x227A, 0x22A4 };   // 只有 0-4 五档
        const ushort Arctis9 = 0x12C2, ArctisPro = 0x1290;

        static bool IsHeadset(HidInfo h, VendorGroup g)
        {
            if (h.Vid != Vid || h.OutLen < 3) return false;
            if (Vendors.In(h.Pid, Arctis1) || Vendors.In(h.Pid, Arctis7)) return h.Is(0xFF43, 0x0202);
            if (h.Pid == Arctis9 || h.Pid == ArctisPro) return h.Interface == 0;
            if (Vendors.In(h.Pid, NovaPro)) return h.Interface == 4;
            if (Vendors.In(h.Pid, Arctis7Plus) || Vendors.In(h.Pid, Nova5) || Vendors.In(h.Pid, GameBuds) || Vendors.In(h.Pid, Nova7))
                return h.Is(0xFFC0, 0x0001);
            return false;
        }

        static int Steps(int v, int max) { return v > max ? 100 : Math.Max(1, v * 100 / max); }

        /// <summary>
        /// 这些型号的应答没有可靠的特征，同一通道上还会出现旋钮、按键之类的报告。
        /// 因此先按取值范围过滤，再重复查询一次，两次的关键字节一致才采信。
        /// </summary>
        static byte[] AskTwice(HidPort p, int ms, Func<byte[], bool> valid, int[] key, params byte[] query)
        {
            var a = p.Ask(ms, valid, query);
            if (a == null) return null;
            return p.Ask(ms, x => valid(x) && Array.TrueForAll(key, i => x[i] == a[i]), query);
        }

        static bool ReadHeadset(HidInfo h, VendorGroup g)
        {
            int level = -1; bool charging = false; string name;
            using (var p = HidPort.Open(h))
            {
                byte[] r;
                if (Vendors.In(h.Pid, Arctis1))
                {
                    if ((r = AskTwice(p, 1000, x => x.Length >= 4 && (x[2] == 1 || x[3] <= 100), new[] { 2, 3 }, 0x06, 0x12)) == null) return false;
                    name = "Arctis 1 Wireless";
                    if (r[2] != 1) level = r[3];
                }
                else if (Vendors.In(h.Pid, Arctis7))
                {
                    if ((r = AskTwice(p, 1000, x => x.Length >= 3 && x[2] <= 100, new[] { 2 }, 0x06, 0x18)) == null) return false;
                    name = h.Pid == 0x1252 ? "Arctis Pro" : "Arctis 7";
                    level = r[2];
                }
                else if (h.Pid == Arctis9)
                {
                    if ((r = AskTwice(p, 1000, x => x.Length >= 6 && x[4] <= 0xA0, new[] { 4, 5 }, 0x00, 0x20)) == null) return false;
                    name = "Arctis 9";
                    level = Math.Max(1, Math.Min(100, (r[4] - 0x64) * 100 / (0x9A - 0x64)));
                    if (r[4] < 0x64) level = -1;
                    charging = r[5] == 1;
                }
                else if (h.Pid == ArctisPro)
                {
                    if ((r = AskTwice(p, 1000, x => x.Length >= 2 && (x[1] == 2 || x[1] == 4), new[] { 1 }, 0x00, 0x41, 0xAA)) == null) return false;
                    name = "Arctis Pro Wireless";
                    if (r[1] == 4)       // 2 离线，4 在线
                    {
                        if ((r = AskTwice(p, 1000, x => x.Length >= 2 && x[1] <= 4, new[] { 1 }, 0x00, 0x40, 0xAA)) == null) return true;
                        level = Steps(r[1], 4);
                    }
                }
                else if (Vendors.In(h.Pid, NovaPro))
                {
                    if ((r = p.Ask(1000, x => x.Length >= 16 && x[0] == 0x06 && x[1] == 0xB0, 0x06, 0xB0)) == null) return false;
                    name = "Arctis Nova Pro Wireless";
                    if (r[15] != 1) level = Steps(r[6], 8);
                    charging = r[15] == 2;
                }
                else
                {
                    // 应答：[1]=B0，其后的布局因型号而异
                    if ((r = p.Ask(1000, x => x.Length >= 8 && x[1] == 0xB0, 0x00, 0xB0)) == null) return false;
                    if (Vendors.In(h.Pid, Arctis7Plus))
                    {
                        name = "Arctis 7+";
                        if (r[2] != 1) level = Steps(r[3], 4);
                        charging = r[4] == 1;
                    }
                    else if (Vendors.In(h.Pid, Nova5))
                    {
                        name = Vendors.In(h.Pid, 0x2232, 0x2253) ? "Arctis Nova 5" : "Arctis Nova 3P";
                        if (r[2] != 2) level = r[4];
                        charging = r[5] == 1;
                    }
                    else if (Vendors.In(h.Pid, GameBuds))
                    {
                        name = "Arctis GameBuds";
                        if (r[4] == 3) level = r[6];                                   // 左、右耳：3 表示已取出
                        if (r[5] == 3) level = level < 0 ? r[7] : Math.Min(level, r[7]);
                    }
                    else
                    {
                        name = "Arctis Nova 7";
                        if (r[4] != 0) level = Vendors.In(h.Pid, Nova7Steps) ? Steps(r[3], 4) : r[3];
                        charging = r[4] == 1 || r[4] == 2;
                    }
                }
            }
            if (level <= 0) { g.Offline = true; return true; }
            var d = g.Add(level, charging);
            d.Name = "SteelSeries " + name;
            d.Kind = DeviceKind.Headset;
            d.Wired = false;
            return true;
        }

        // ───────── 鼠标 ─────────

        sealed class Mouse
        {
            public string Name;
            public bool Cable, Gen2;
            public Mouse(string name, bool cable, bool gen2) { Name = name; Cable = cable; Gen2 = gen2; }
        }

        static readonly Dictionary<ushort, Mouse> mice = new Dictionary<ushort, Mouse>
        {
            { 0x1838, new Mouse("Aerox 3 Wireless", false, false) }, { 0x183A, new Mouse("Aerox 3 Wireless", true, false) },
            { 0x1878, new Mouse("Aerox 3 Wireless", false, false) }, { 0x187A, new Mouse("Aerox 3 Wireless", true, false) },
            { 0x1890, new Mouse("Aerox 3 Wireless Gen 2", false, true) }, { 0x1892, new Mouse("Aerox 3 Wireless Gen 2", true, true) },
            { 0x1852, new Mouse("Aerox 5 Wireless", false, false) }, { 0x1854, new Mouse("Aerox 5 Wireless", true, false) },
            { 0x185C, new Mouse("Aerox 5 Wireless", false, false) }, { 0x185E, new Mouse("Aerox 5 Wireless", true, false) },
            { 0x1860, new Mouse("Aerox 5 Wireless", false, false) }, { 0x1862, new Mouse("Aerox 5 Wireless", true, false) },
            { 0x1858, new Mouse("Aerox 9 Wireless", false, false) }, { 0x185A, new Mouse("Aerox 9 Wireless", true, false) },
            { 0x1840, new Mouse("Prime Wireless", false, false) }, { 0x1842, new Mouse("Prime Wireless", true, false) },
            { 0x1848, new Mouse("Prime Mini Wireless", false, false) }, { 0x184A, new Mouse("Prime Mini Wireless", true, false) },
        };

        static bool IsRival3(ushort pid) { return pid == 0x1830 || pid == 0x1872; }
        static bool IsRival650(ushort pid) { return pid == 0x172B || pid == 0x1726; }

        static bool IsMouse(HidInfo h, VendorGroup g)
        {
            if (h.Vid != Vid || h.OutLen < 3) return false;
            if (mice.ContainsKey(h.Pid) || IsRival3(h.Pid)) return h.Interface == 3;
            if (IsRival650(h.Pid)) return h.Interface == 0;
            return h.Pid == 0x1880 && h.Interface == 2;
        }

        static bool ReadMouse(HidInfo h, VendorGroup g)
        {
            Mouse m;
            bool known = mice.TryGetValue(h.Pid, out m);
            g.Model = known ? "SteelSeries " + m.Name : IsRival650(h.Pid) ? "SteelSeries Rival 650 Wireless" : null;
            using (var p = HidPort.Open(h))
            {
                Reading d = null;
                if (known)
                {
                    byte cmd = (byte)(m.Cable ? 0x92 : 0xD2);
                    byte[] r = null;
                    // 鼠标唤醒时第一条查询可能丢失，隔 100 毫秒重发；40 FF 表示接收器联系不上鼠标
                    for (int i = 0; i < 8 && r == null; i++)
                        r = p.Ask(100, x => x.Length >= 4 && (x[1] == cmd || (x[1] == 0x40 && x[2] == 0xFF)), 0x00, cmd);
                    if (r == null) return false;
                    if (r[1] != cmd) return true;
                    if (m.Gen2)
                    {
                        if (r[2] <= 2 && r[3] <= 100) d = g.Add(r[3], r[2] != 0);
                    }
                    else
                    {
                        int step = r[2] & 0x7F;      // 1..21 对应 0%..100%，每档 5%
                        if (step >= 1 && step <= 21) d = g.Add(Math.Max(1, (step - 1) * 5), (r[2] & 0x80) != 0);
                    }
                    if (d != null) { d.Name = "SteelSeries " + m.Name; d.Wired = m.Cable; }
                }
                else if (h.Pid == 0x1880)
                {
                    var r = p.Ask(500, x => Vendors.Starts(x, 4, 0, 0x92, 0), 0x00, 0x92);
                    if (r == null) return false;
                    if (r[3] <= 100) { d = g.Add(r[3], false); d.Name = "SteelSeries Rival Pro"; d.Wired = false; }
                }
                else
                {
                    var r = AskTwice(p, 400, x => x.Length >= 4 && x[1] <= 100, new[] { 1, 3 }, 0x00, 0xAA, 0x01);
                    if (r == null) return false;
                    d = g.Add(r[1], r[3] != 0);
                    if (d != null)
                    {
                        d.Name = IsRival650(h.Pid) ? "SteelSeries Rival 650 Wireless" : "SteelSeries Rival 3 Wireless";
                        d.Wired = h.Pid == 0x172B;
                    }
                }
                if (d != null) d.Kind = DeviceKind.Mouse;
                return true;
            }
        }
    }
}
