using System;
using System.Collections.Generic;
using System.Threading;

namespace BatteryLevel
{
    /// <summary>
    /// 国产电竞鼠标常用方案（Compx、Areson、DriverCore、赛微等）及若干品牌的私有协议。
    /// 协议参考 mow、mxw、kb-mouse-battery-hid、OpenMouse 与 Wireless-Device-Battery-Monitor。
    /// </summary>
    static class Mice
    {
        public static void Register(List<VendorDriver> list)
        {
            list.Add(new VendorDriver("ATK BitMouse", IsBitMouse, ReadBitMouse));
            list.Add(new VendorDriver("ATK 8K Nano", (h, g) => h.Vid == 0x373B && h.Pid == 0x1178 && h.Is(0xFF10, 1) && h.FeatLen >= 9 && h.InLen >= 11, ReadAtkNano));
            list.Add(new VendorDriver("Compx", IsCompx, ReadCompx));
            list.Add(new VendorDriver("Compx 特性报告", IsSplitCompx, ReadSplitCompx));
            list.Add(new VendorDriver("DriverCore", IsDriverCore, ReadDriverCore));
            list.Add(new VendorDriver("赛微接收器", (h, g) => h.Vid == 0x258A && h.Pid == 0x002F && h.Interface == 1 && h.Is(0xFF00, 1) && h.FeatLen == 8, ReadSinowealth));
            list.Add(new VendorDriver("迈从", IsMchose, (h, g) => InFamily(g, "MCHOSE", ReadMchose(h, g))));
            list.Add(new VendorDriver("达尔优", IsTogran, ReadTogran));
            list.Add(new VendorDriver("Keychron", IsKeychron, (h, g) => InFamily(g, "Keychron", ReadKeychron(h, g))));
            list.Add(new VendorDriver("Keychron 1K", IsKeychron1K, (h, g) => InFamily(g, "Keychron", ReadKeychron1K(h, g))));
            list.Add(new VendorDriver("Keychron 8K", IsKeychron8K, (h, g) => InFamily(g, "Keychron", ReadKeychron8K(h, g))));
            list.Add(new VendorDriver("酷冷至尊", (h, g) => h.Vid == 0x2516 && Vendors.In(h.Pid, 0x01B7, 0x0169, 0x0167) && h.Interface == 3 && h.UsagePage == 0xFF0A, (h, g) => InFamily(g, "Cooler Master", ReadCoolerMaster(h, g))));
            list.Add(new VendorDriver("ZOWIE", (h, g) => h.Vid == 0x04A5 && Vendors.In(h.Pid, 0x8005, 0x8006) && (h.UsagePage >= 0xFF00 || h.UsagePage == 0x00FF) && h.OutLen == 65, ReadZowie));
            list.Add(new VendorDriver("摩豹 X6", (h, g) => h.Vid == 0x0BDA && Vendors.In(h.Pid, 0xFFE0, 0xFFE1, 0xFFE5, 0xFFF2) && h.Interface == 4 && h.OutLen >= 21, ReadMotospeed));
            list.Add(new VendorDriver("黑爵 AJ139", (h, g) => (h.Vid == 0xA8A5 && Vendors.In(h.Pid, 0x2255, 0x2266) || h.Vid == 0xA8A4 && h.Pid == 0x2255) && h.Is(0xFF01, 0x10) && h.OutLen >= 65 && h.InLen >= 65, ReadAj139));
        }

        /// <summary>接收器与数据线的产品名称可能不同，标明家族以便识别设备从一个入口换到另一个入口。</summary>
        static bool InFamily(VendorGroup g, string family, bool done)
        {
            g.Family = family;
            foreach (var r in g.Readings) r.Family = family;
            return done;
        }

        static bool Done(VendorGroup g, int level, bool charging, string name, bool? wired)
        {
            if (level > 100) return true;
            var d = g.Add(level, charging);
            d.Name = name;
            d.Kind = DeviceKind.Mouse;
            d.Wired = wired;
            return true;
        }

        // ───────── Compx：VGN / VXE / ATK / Kysona / Pulsar / Attack Shark / 红龙 / 海盗船 Sabre V2 等 ─────────

        // 同一厂商 ID 下使用其他协议的产品，向它们发送 Compx 查询没有意义
        static readonly HashSet<uint> notCompx = new HashSet<uint>
        {
            0x3554FA09, 0x3554FA08, 0x35BBA009, 0x35BBA209,
            0x33E40017, 0x33E42708, 0x33E42717, 0x33E43508, 0x33E43517, 0x33E43608, 0x33E43617, 0x33E43708, 0x33E43717, 0x33E43808,
            0x33E43817, 0x33E43908, 0x33E43917, 0x33E45308, 0x33E45317, 0x33E45403, 0x33E45404, 0x33E45407, 0x33E45408, 0x33E45417,
            0x33E45608, 0x33E45617, 0x33E45703, 0x33E45704, 0x33E45707, 0x33E45708, 0x33E45717, 0x33E45803, 0x33E45804, 0x33E45807,
            0x33E45808, 0x33E45817, 0x33E45903, 0x33E45904, 0x33E45907, 0x33E45908, 0x33E45917, 0x33E46808, 0x33E46817, 0x33E47203,
            0x33E47204, 0x33E47704, 0x33E47708, 0x33E47713, 0x33E47717, 0x33E47904, 0x33E47908, 0x33E47913, 0x33E47917, 0x33E4FFFF,
            0x37700136, 0x37700194, 0x37700300, 0x3770F101, 0x3770F301,
            0x373B1028, 0x373B1029, 0x373B10D8, 0x373B10EC, 0x373B10F0, 0x373B10F1, 0x373B112D, 0x373B1147, 0x373B1148, 0x373B1154,
            0x373B1155, 0x373B1178, 0x373B1196, 0x373B11CA, 0x373B11CB, 0x373B11DB, 0x373B11DC, 0x373B1203, 0x373B1204, 0x373B120C,
            0x373B1211, 0x373B1213, 0x373B1214, 0x373B1215, 0x373B1216, 0x373B1222, 0x373B1223, 0x373B1224, 0x373B123A, 0x373B124C,
            0x373B124D, 0x373B124F, 0x373B1251, 0x373B1261, 0x373B1262, 0x373B1263, 0x373B1264, 0x373B1268, 0x373B127B, 0x373B1287,
            0x373B1288, 0x373B128F, 0x373B1290, 0x373B1291, 0x373B1299, 0x373B129A, 0x373B129E, 0x373B129F, 0x373B12A3, 0x373B12B1,
            0x373B2151, 0x373B2152, 0x373B215E
        };

        // Pulsar 有的接收器（如 5402）收到 Compx 查询后会停止响应，要重新插拔才能恢复，因此只查询已确认使用该协议的型号：
        // CrazyLight 系列的 8K 接收器（5406）与数据线（3414、3510）
        static readonly ushort[] pulsarCompx = { 0x5406, 0x3414, 0x3510 };

        static readonly Dictionary<uint, string> compxNames = new Dictionary<uint, string>
        {
            { 0x3554F58A, "VXE 蜻蜓 R1" }, { 0x3554F58C, "VXE 蜻蜓 R1" }, { 0x3554F58E, "VXE 蜻蜓 R1" }, { 0x3554F58F, "VXE 蜻蜓 R1" },
            { 0x3554F505, "VXE 蜻蜓 R1" }, { 0x3554F506, "VXE 蜻蜓 R1" }, { 0x373B1085, "VXE 蜻蜓 R1" }, { 0x373B1272, "VXE 蜻蜓 R1" },
            { 0x3554FB43, "Attack Shark R11 Ultra" }, { 0x3554FB44, "Attack Shark R11 Ultra" },
            { 0x379A3328, "HATOR Quasar 3 PRO" }, { 0x379A0CEC, "HATOR Quasar 3 Ultra" }, { 0x379A3319, "HATOR Quasar 3 Ultima" },
            { 0x1B1C2B2A, "Corsair Sabre V2 Pro Ultralight" }, { 0x1B1C2B34, "Corsair Sabre V2 Pro MG" },
            { 0x260D1196, "达尔优 A950 Wing" }, { 0x260D1154, "达尔优 A950 Wing" }
        };
        static readonly HashSet<uint> compxCables = new HashSet<uint>
        {
            0x3554F58C, 0x373B1272, 0x3554F58F, 0x3554F506, 0x3554F55E, 0x3554FB43, 0x373B103F, 0x35BBD3FA, 0x35BBD3FC, 0x35BBD3FD, 0x260D1196
        };

        static uint Key(HidInfo h) { return (uint)h.Vid << 16 | h.Pid; }

        static bool IsCompx(HidInfo h, VendorGroup g)
        {
            if (h.UsagePage < 0xFF00 || h.InLen < 17 || h.OutLen < 17 || notCompx.Contains(Key(h))) return false;
            switch (h.Vid)
            {
                case 0x3554: case 0x3770: case 0x33E4: break;
                case 0x3710: if (!Vendors.In(h.Pid, pulsarCompx)) return false; break;
                case 0x373B: if (h.Pid >= 0x12CD) return false; break;       // 之后的产品改用其他协议
                case 0x35BB: if (h.Pid < 0xD3FA || h.Pid > 0xD3FD) return false; break;
                case 0x379A: case 0x1B1C: case 0x260D: if (!compxNames.ContainsKey(Key(h))) return false; break;
                default: return false;
            }
            // FB40 由 BY 方案键盘与鼠标共用，只有同时带 FF04 特性集合的才是鼠标
            if (h.Vid == 0x3554 && h.Pid == 0xFB40 && (h.InLen != 17 || !g.Has(x => x.Is(0xFF04, 2) && x.FeatLen > 0))) return false;
            if (h.Is(0xFF02, 2)) return true;
            return h.InLen == 17 && h.OutLen == 17 && !g.Has(x => x.Is(0xFF02, 2) && x.InLen >= 17 && x.OutLen >= 17);
        }

        /// <summary>17 字节帧：08 命令 …，末字节使整帧之和为 0x55。</summary>
        static byte[] CompxFrame(byte cmd)
        {
            var f = new byte[17];
            f[0] = 0x08; f[1] = cmd;
            f[16] = (byte)(0x55 - Vendors.Sum(f, 0, 16));
            return f;
        }

        static bool ReadCompx(HidInfo h, VendorGroup g)
        {
            // 数据线与接收器自报的名称不同，另行标明型号或家族，用来判断是不是同一只鼠标
            if (h.Vid == 0x35BB) g.Model = "HECATE";
            else if (h.Vid == 0x3554 && Vendors.In(h.Pid, 0xF55D, 0xF5D5, 0xF55E)) g.Model = "Redragon Compx";
            else if (!compxNames.TryGetValue(Key(h), out g.Model)) g.Family = h.Vid == 0x3554 || h.Vid == 0x373B ? "Compx" : "Compx " + h.Vid.ToString("X4");
            using (var p = HidPort.Open(h))
            {
                Func<byte, byte[]> ask = c => p.Ask(500, x => Vendors.Starts(x, 17, 0x08, c) && Vendors.Sum(x, 0, 17) == 0x55, CompxFrame(c));
                var online = ask(0x03);
                if (online != null && online[6] == 0) return true;            // 鼠标休眠或未连接
                var r = ask(0x04);                                            // [6] 电量% [7] 充电 [8..9] 毫伏
                if (r == null) return online != null;
                string name;
                compxNames.TryGetValue(Key(h), out name);
                bool cable = compxCables.Contains(Key(h)) || (h.Vid == 0x3710 && h.Pid >> 12 != 5);
                if (name == null && Discovery.IsGeneric(Vendors.CleanName(g.Product)))
                    name = h.Vid == 0x373B ? "ATK 无线鼠标" : h.Vid == 0x3710 ? "Pulsar 无线鼠标" : null;
                Done(g, r[6], r[7] != 0, name, cable);
                if (g.Readings.Count == 0) return true;
                var d = g.Readings[0];
                if (name == null) d.Kind = null;                              // 未知型号可能是键盘，按集合类型判断
                d.Model = g.Model;
                d.Family = g.Family;
                return true;
            }
        }

        // 查询走 FF02 的特性报告、应答走 FF01 的输入报告（25A7 系列的电量单位是 10%）
        static readonly Dictionary<uint, string> splitCompx = new Dictionary<uint, string>
        {
            { 0x260D1090, "达尔优 EM901X" }, { 0x260D1074, "达尔优 EM901X" }, { 0x260D1062, "达尔优 无线鼠标" }, { 0x260D1079, "达尔优 无线鼠标" },
            { 0x260D2017, "达尔优 无线鼠标" }, { 0x260D1125, "Sharkoon Skiller SGM50W" }, { 0x14A5C009, "艾芮克 M31R" },
            { 0x047D80D6, "Kensington SlimBlade Pro" }, { 0x3299006A, "Endorfy LIX Plus" }, { 0x3299006C, "Endorfy LIX Plus" }, { 0x3299006E, "Endorfy 无线鼠标" },
            { 0x25A7FA07, null }, { 0x25A7FA08, null }, { 0x25A7FA09, null }, { 0x25A7FA0A, null }, { 0x25A7FA34, null },
            { 0x25A7FA48, null }, { 0x25A7FA49, null }, { 0x25A7FA55, null }, { 0x25A7FA4A, null }
        };

        static bool IsSplitReply(HidInfo h) { return h.Is(0xFF01, 0) && h.InLen == 17; }

        static bool IsSplitCompx(HidInfo h, VendorGroup g)
        {
            return splitCompx.ContainsKey(Key(h)) && h.Is(0xFF02, 2) && h.FeatLen == 17 && g.Has(IsSplitReply);
        }

        static bool ReadSplitCompx(HidInfo h, VendorGroup g)
        {
            bool tens = h.Vid == 0x25A7;
            g.Model = h.Pid == 0x1090 || h.Pid == 0x1074 ? splitCompx[Key(h)] : null;
            using (var cmd = HidPort.Open(h))
            using (var reply = HidPort.Open(g.Find(IsSplitReply)))
            {
                if (!reply.Listen() || !cmd.SetFeature(CompxFrame(0x04))) return false;
                var r = reply.WaitFor(tens ? 1800 : 1000, x => Vendors.Starts(x, 17, 0x09, 0x04, 0x00) && (!tens || Vendors.Sum(x, 0, 17) == 0x55));
                if (r == null) return true;
                return Done(g, tens && r[6] <= 10 ? r[6] * 10 : tens ? 101 : r[6], r[7] != 0, splitCompx[Key(h)], h.Pid == 0x1090);
            }
        }

        // ───────── DriverCore：Glorious / G-Wolves / LAMZU / Hitscan / WLMouse / 迈从 A5 ─────────

        static readonly Dictionary<uint, string> driverCore = CreateDriverCore();

        static Dictionary<uint, string> CreateDriverCore()
        {
            var t = new Dictionary<uint, string>();
            Action<ushort, string, ushort[]> add = delegate (ushort vid, string name, ushort[] pids)
            {
                foreach (var p in pids) t[(uint)vid << 16 | p] = name;
            };
            // 名称末尾的 * 表示该 PID 是数据线直连
            add(0x258A, "Glorious Model O Wireless", new ushort[] { 0x2022 }); add(0x258A, "Glorious Model O Wireless*", new ushort[] { 0x2011 });
            add(0x258A, "Glorious Model D Wireless", new ushort[] { 0x2023 }); add(0x258A, "Glorious Model D Wireless*", new ushort[] { 0x2012 });
            add(0x258A, "Glorious Model O- Wireless", new ushort[] { 0x2024 }); add(0x258A, "Glorious Model O- Wireless*", new ushort[] { 0x2013 });
            add(0x258A, "Glorious Model D- Wireless", new ushort[] { 0x2025 }); add(0x258A, "Glorious Model D- Wireless*", new ushort[] { 0x2014 });
            add(0x258A, "Glorious Model O 2 Wireless", new ushort[] { 0x2033 });
            add(0x258A, "Glorious Model D 2 PRO", new ushort[] { 0x2034, 0x2036 }); add(0x258A, "Glorious Model D 2 PRO*", new ushort[] { 0x201A });
            add(0x3770, "Hitscan Hyperlight X*", new ushort[] { 0x0136 }); add(0x3770, "Hitscan Hyperlight N*", new ushort[] { 0x0194 });
            add(0x36A7, "WLMouse YING", new ushort[] { 0xA874 });
            add(0x2023, "迈从 A5", new ushort[] { 0xF013, 0xF015, 0xF018 }); add(0x2023, "迈从 A5*", new ushort[] { 0xF017, 0xF019 });

            add(0x33E4, "G-Wolves HTM Plus", new ushort[] { 0x3817 }); add(0x33E4, "G-Wolves HTM Plus*", new ushort[] { 0x3808 });
            add(0x33E4, "G-Wolves HSK Pro 2.0", new ushort[] { 0x6817 }); add(0x33E4, "G-Wolves HSK Pro 2.0*", new ushort[] { 0x6808 });
            add(0x33E4, "G-Wolves HTXU", new ushort[] { 0x5617 }); add(0x33E4, "G-Wolves HTXU*", new ushort[] { 0x5608 });
            add(0x33E4, "G-Wolves Fenrir Pro", new ushort[] { 0x3617 }); add(0x33E4, "G-Wolves Fenrir Pro*", new ushort[] { 0x3608 });
            add(0x33E4, "G-Wolves VUK", new ushort[] { 0x3917 }); add(0x33E4, "G-Wolves VUK*", new ushort[] { 0x3908 });
            add(0x33E4, "G-Wolves HT-S2", new ushort[] { 0x7913 }); add(0x33E4, "G-Wolves HT-S2*", new ushort[] { 0x7904 });
            add(0x33E4, "G-Wolves HT-S2 Pro", new ushort[] { 0x7917 }); add(0x33E4, "G-Wolves HT-S2 Pro*", new ushort[] { 0x7908 });
            add(0x33E4, "G-Wolves Fenrir Max", new ushort[] { 0x3717 }); add(0x33E4, "G-Wolves Fenrir Max*", new ushort[] { 0x3708 });
            add(0x33E4, "G-Wolves HTS Ultra", new ushort[] { 0x5317 }); add(0x33E4, "G-Wolves HTS Ultra*", new ushort[] { 0x5308 });
            add(0x33E4, "G-Wolves HTR", new ushort[] { 0x7713 }); add(0x33E4, "G-Wolves HTR*", new ushort[] { 0x7704 });
            add(0x33E4, "G-Wolves HTR Pro", new ushort[] { 0x7717 }); add(0x33E4, "G-Wolves HTR Pro*", new ushort[] { 0x7708 });
            add(0x33E4, "G-Wolves Fenrir", new ushort[] { 0x3517 }); add(0x33E4, "G-Wolves Fenrir*", new ushort[] { 0x3508 });
            add(0x33E4, "G-Wolves HSK Pro", new ushort[] { 0x5817, 0x5803 }); add(0x33E4, "G-Wolves HSK Pro*", new ushort[] { 0x5808, 0x5804 });
            add(0x33E4, "G-Wolves HTX Mini", new ushort[] { 0x2717 }); add(0x33E4, "G-Wolves HTX Mini*", new ushort[] { 0x2708 });
            add(0x33E4, "G-Wolves HTS Plus", new ushort[] { 0x5417, 0x5403 }); add(0x33E4, "G-Wolves HTS Plus*", new ushort[] { 0x5408, 0x5404 });
            add(0x33E4, "G-Wolves HTX", new ushort[] { 0x5717, 0x5703 }); add(0x33E4, "G-Wolves HTX*", new ushort[] { 0x5708, 0x5704 });
            add(0x33E4, "G-Wolves HSK Plus", new ushort[] { 0x5917, 0x5903 }); add(0x33E4, "G-Wolves HSK Plus*", new ushort[] { 0x5908, 0x5904 });
            add(0x33E4, "G-Wolves HSK Lite", new ushort[] { 0x7203 }); add(0x33E4, "G-Wolves HSK Lite*", new ushort[] { 0x7204 });

            add(0x373E, "LAMZU Maya X", new ushort[] { 0x001D, 0x001E, 0x0016 }); add(0x373E, "LAMZU Maya X*", new ushort[] { 0x001C });
            add(0x37B0, "LAMZU Tachi", new ushort[] { 0x000B, 0x000C, 0x001E }); add(0x37B0, "LAMZU Tachi*", new ushort[] { 0x0005, 0x001C });
            add(0x37B0, "LAMZU Inca", new ushort[] { 0x000F, 0x0010 }); add(0x37B0, "LAMZU Inca*", new ushort[] { 0x0009 });
            add(0x37B0, "LAMZU Maya", new ushort[] { 0x0013, 0x0015 }); add(0x37B0, "LAMZU Maya*", new ushort[] { 0x0011, 0x003C, 0x0050 });
            add(0x37B0, "LAMZU Paro", new ushort[] { 0x000D, 0x000E }); add(0x37B0, "LAMZU Paro*", new ushort[] { 0x0007 });
            add(0x37B0, "LAMZU Thorn", new ushort[] { 0x0019, 0x001B, 0x0003, 0x0023, 0x0032 }); add(0x37B0, "LAMZU Thorn*", new ushort[] { 0x0017, 0x0021, 0x0030, 0x0040 });
            add(0x37B0, "LAMZU Atlantis OG Champion", new ushort[] { 0x0027 }); add(0x37B0, "LAMZU Atlantis OG Champion*", new ushort[] { 0x0025 });
            add(0x37B0, "LAMZU Atlantis Mini", new ushort[] { 0x002A, 0x002B, 0x003F }); add(0x37B0, "LAMZU Atlantis Mini*", new ushort[] { 0x0028, 0x003E });
            add(0x37B0, "LAMZU Maya X", new ushort[] { 0x003B }); add(0x37B0, "LAMZU Maya X*", new ushort[] { 0x001F, 0x003A, 0x0044 });
            add(0x37B0, "LAMZU Maya M*", new ushort[] { 0x002C, 0x0052 }); add(0x37B0, "LAMZU Orcus*", new ushort[] { 0x0042, 0x0056 });
            add(0x37B0, "LAMZU Mini", new ushort[] { 0x0054 }); add(0x37B0, "LAMZU Mini*", new ushort[] { 0x0046 });
            return t;
        }

        static bool IsDriverCore(HidInfo h, VendorGroup g)
        {
            if (h.FeatLen != 65 || !driverCore.ContainsKey(Key(h))) return false;
            return (h.Vid != 0x36A7 && h.Vid != 0x2023) || h.UsagePage == 0xFFFF;
        }

        static bool ReadDriverCore(HidInfo h, VendorGroup g)
        {
            var name = driverCore[Key(h)];
            bool cable = name.EndsWith("*");
            g.Model = name.TrimEnd('*');
            using (var p = HidPort.Open(h))
            {
                for (int i = 0; i < 2; i++)
                {
                    if (!p.SetFeature(0, 0, 0, 0x02, 0x02, 0, 0x83)) return false;
                    Thread.Sleep(h.Vid == 0x3770 ? 200 : 100);
                    var r = p.GetFeature(0);
                    if (r == null) return false;
                    int o = r[1] >> 4 == 0xA && r[6] == 0x83 ? 0 : r[0] >> 4 == 0xA && r[5] == 0x83 ? -1 : 1;   // 部分固件的应答整体前移一字节
                    if (o == 1) return false;
                    byte state = r[1 + o];                               // A1 正常，A4 休眠，A0 正在唤醒
                    if (state == 0xA0 && i == 0) { Thread.Sleep(400); continue; }
                    if (state != 0xA1) return true;
                    return Done(g, r[8 + o], cable || r[7 + o] == 1, name.TrimEnd('*'), cable);
                }
                return true;
            }
        }

        // ───────── ATK 其他方案 ─────────

        static bool IsBitMouse(HidInfo h, VendorGroup g)
        {
            return h.Vid == 0x373B && Vendors.In(h.Pid, 0x1216, 0x124C, 0x1154, 0x124F, 0x1155) && h.Is(0xFF05, 1) && h.OutLen == 64 && h.InLen >= 8;
        }

        static bool ReadBitMouse(HidInfo h, VendorGroup g)
        {
            bool zero = Vendors.In(h.Pid, 0x1154, 0x124F, 0x1155), cable = h.Pid == 0x1154 || h.Pid == 0x124C;
            using (var p = HidPort.Open(h))
            {
                Func<byte, int> ask = delegate (byte cmd)
                {
                    var f = new byte[64];
                    f[0] = 0x08; f[2] = 0x72; f[3] = 2; f[5] = (byte)(h.Pid == 0x1154 ? 0 : 1); f[6] = cmd; f[7] = 1;
                    f[1] = zero ? (byte)0x7D : Vendors.Sum(f, 2, 64);
                    var r = p.Ask(700, x => x.Length >= 8 && x[0] == 0x08 && x[1] == 0x72 && x[5] == cmd, f);
                    return r == null || (zero ? r[2] != 0 : r[2] == 0xFF) ? -1 : r[7];
                };
                int level = ask(0x07);
                if (level < 0) return true;      // 休眠时不应答
                return Done(g, level, zero ? cable && ask(0x08) == 2 : cable || ask(0x0F) == 1, zero ? "ATK Zero" : "VXE R1 NK", cable);
            }
        }

        static bool ReadAtkNano(HidInfo h, VendorGroup g)
        {
            using (var p = HidPort.Open(h))
            {
                if (!p.Listen() || !p.SetFeature(0x00, 0x82)) return false;
                var r = p.WaitFor(700, x => Vendors.Starts(x, 11, 0, 0x82));    // [9] 电量（最高位为充电） [10] 连接状态
                if (r == null || r[10] == 0) return true;
                return Done(g, r[9] & 0x7F, (r[9] & 0x80) != 0, "ATK 8K Nano 鼠标", false);
            }
        }

        // ───────── 其他品牌 ─────────

        static bool ReadSinowealth(HidInfo h, VendorGroup g)
        {
            using (var p = HidPort.Open(h))
            {
                if (!p.SetFeature(0x05, 0x80)) return false;
                Thread.Sleep(100);
                var r = p.GetFeature(0x05);
                if (r == null || r[1] != 0x80) return false;
                if (r[2] != 1) return true;                       // 鼠标未连接
                if (!p.SetFeature(0x05, 0x90)) return true;
                Thread.Sleep(100);
                r = p.GetFeature(0x05);
                if (r == null || r[2] != 0x11) return true;
                return Done(g, r[3], false, "无线鼠标", false);
            }
        }

        static bool IsMchose(HidInfo h, VendorGroup g)
        {
            return (h.Vid == 0x5253 || (h.Vid == 0x3837 && Vendors.In(h.Pid, 0x100C, 0x100B, 0x100A, 0x1009, 0x1001, 0x1012)))
                && h.Is(0xFF01, 1) && h.FeatLen >= 65;
        }

        static bool ReadMchose(HidInfo h, VendorGroup g)
        {
            using (var p = HidPort.Open(h))
                foreach (byte id in new byte[] { 0x12, 0x11 })
                {
                    bool spoke = false;
                    for (int i = 0; i < 4; i++)
                    {
                        // 载荷每个字节都按位取反，包括补零部分
                        var q = new byte[h.FeatLen];
                        for (int k = 1; k < q.Length; k++) q[k] = 0xFF;
                        q[0] = id; q[1] = 0xF9;
                        if (!p.SetFeature(q)) break;
                        Thread.Sleep(120);
                        var r = p.GetFeature(id);
                        if (r == null || r[1] != 0xF9) continue;
                        spoke = true;
                        int vid = (byte)~r[2] | (byte)~r[3] << 8, level = (byte)~r[11];
                        if (vid == 0) { Thread.Sleep(60); continue; }          // 鼠标休眠时应答全零
                        bool charging = r[12] != 0xFF;
                        var product = Vendors.CleanName(g.Product);
                        string name = Discovery.IsGeneric(product) ? "迈从 无线鼠标" : product;
                        return Done(g, level, charging, name, r[10] == 0xFF && charging);
                    }
                    if (spoke) return true;
                }
            return false;
        }

        static bool IsTogran(HidInfo h, VendorGroup g)
        {
            return h.Vid == 0x260D && Vendors.In(h.Pid, 0x1131, 0x0042, 0x0046, 0x1148) && h.Is(0x000C, 1) && h.FeatLen == 65;
        }

        static byte[] AskTogran(HidPort p, int slot, byte len, byte cls, byte cmd)
        {
            if (!p.SetFeature(0x0A, (byte)(slot << 4), len, cls, cmd)) return null;
            for (int i = 0; i < 15; i++)
            {
                Thread.Sleep(30);
                var r = p.GetFeature(0x0A);
                if (r == null) return null;
                if ((r[1] & 0x0F) == 2 && r[3] == cls && r[4] == cmd) return r;
            }
            return null;
        }

        static bool ReadTogran(HidInfo h, VendorGroup g)
        {
            using (var p = HidPort.Open(h))
            {
                bool cable = h.Pid == 0x1148 || h.Pid == 0x0046;
                var slots = new List<KeyValuePair<int, int>>();      // 槽位 → 设备 PID
                if (cable) slots.Add(new KeyValuePair<int, int>(0, h.Pid));
                else
                {
                    var r = AskTogran(p, 0, 6, 0x00, 0xA0);
                    if (r == null) return false;
                    for (int i = 1; i <= r[7] && i <= 5; i++)
                    {
                        int o = 8 + (i - 1) * 3;
                        if (r[o] != 0) slots.Add(new KeyValuePair<int, int>(i, r[o + 1] << 8 | r[o + 2]));
                    }
                }
                foreach (var s in slots)
                {
                    var r = AskTogran(p, s.Key, 4, 0x07, 0x80);
                    if (r == null) continue;
                    int max = r[9] == 0 ? 100 : r[9];
                    if (r[8] > max) continue;
                    var d = g.Add(r[8] * 100 / max, r[7] == 1);
                    d.Kind = s.Value == 0x0046 ? DeviceKind.Keyboard : DeviceKind.Mouse;
                    d.Name = s.Value == 0x1148 ? "达尔优 A980 Pro" : s.Value == 0x0046 ? "达尔优 EK75 Pro" : "达尔优 无线鼠标";
                    d.Wired = cable;
                    d.Sub = s.Key == 0 ? "" : s.Key.ToString();
                }
                return true;
            }
        }

        static bool ReadCoolerMaster(HidInfo h, VendorGroup g)
        {
            using (var p = HidPort.Open(h))
            {
                var r = p.Ask(500, x => Vendors.Starts(x, 14, 0, 0x47, 0x81), 0x00, 0x46, 0x81);
                if (r == null) return false;
                string name = h.Pid == 0x0169 || r[3] == 0x50 ? "Cooler Master MM712" : h.Pid == 0x0167 || r[3] == 0x70 ? "Cooler Master MM731" : "Cooler Master 无线鼠标";
                return Done(g, r[11], r[12] != 0, name, r[13] == 0);
            }
        }

        static readonly int[,] ZowieCurve = { { 4200, 100 }, { 4000, 75 }, { 3890, 50 }, { 3760, 25 }, { 3680, 10 }, { 3500, 0 } };

        static bool ReadZowie(HidInfo h, VendorGroup g)
        {
            g.Model = "ZOWIE EC-CW";
            using (var p = HidPort.Open(h))
            {
                Func<byte[], int> volts = x => x[1] | x[2] << 8;
                var r = p.Ask(1000, x => x.Length >= 4 && (volts(x) == 0 || (volts(x) >= 3000 && volts(x) <= 4500)), 0x00, 0xA5, 0x03);
                if (r == null) return false;
                if (volts(r) == 0) return true;      // 鼠标未连接
                bool cable = h.Pid == 0x8005;
                return Done(g, r[3] >= 1 && r[3] <= 100 ? r[3] : Vendors.FromVoltage(volts(r), ZowieCurve), cable, "ZOWIE EC-CW", cable);
            }
        }

        static bool ReadMotospeed(HidInfo h, VendorGroup g)
        {
            using (var p = HidPort.Open(h))
            {
                var r = p.Ask(1500, x => x.Length > 20 && x[0] == 0xB4, 0xB5, 0x06);
                return r != null && Done(g, r[20] & 0x7F, (r[20] & 0x80) != 0, "摩豹 X6", false);
            }
        }

        static bool ReadAj139(HidInfo h, VendorGroup g)
        {
            using (var p = HidPort.Open(h))
            {
                var r = p.Ask(700, x => Vendors.Starts(x, 11, 0, 0xAA, 0x30), 0x00, 0x55, 0x30, 0xA5, 0x2E, 0x2E)
                     ?? p.Ask(800, x => Vendors.Starts(x, 11, 0, 0xAA, 0x30), 0x00, 0x55, 0x30, 0xA5, 0x0B, 0x2E, 0x01, 0x01);
                if (r == null) return false;
                Done(g, r[9], r[10] != 0, "黑爵 无线鼠标", h.Vid == 0xA8A4);
                foreach (var d in g.Readings) d.Model = "AJ139";
                return true;
            }
        }

        // ───────── Keychron（以及使用同一帧格式的达摩鲨 M3S Pro） ─────────

        static bool IsKeychron(HidInfo h, VendorGroup g)
        {
            return ((h.Vid == 0x3434 && h.UsagePage >= 0xFF00) || (h.Vid == 0x1915 && h.Pid == 0x0723 && h.UsagePage == 0xFF0A)) && h.OutLen == 65 && h.InLen == 65;
        }

        static byte[] AskKeychron(HidPort p, byte cmd)
        {
            var f = new byte[65];
            f[1] = cmd; f[3] = 0x81; f[4] = 0x01;
            f[64] = (byte)(0xA1 - Vendors.Sum(f, 1, 64));
            return p.Ask(600, x => x.Length >= 14 && x[1] == cmd && x[4] == 0x01, f);
        }

        static bool ReadKeychron(HidInfo h, VendorGroup g)
        {
            using (var p = HidPort.Open(h))
            {
                byte[] r;
                if (h.Vid == 0x1915)
                {
                    r = AskKeychron(p, 0x41);
                    return r != null && Done(g, r[7], false, "达摩鲨 M3S Pro", false);
                }
                var name = Vendors.CleanName(g.Product);
                if (Discovery.IsGeneric(name) || name.IndexOf("Link", StringComparison.OrdinalIgnoreCase) >= 0) name = "Keychron 鼠标";

                var a = AskKeychron(p, 0x01);
                int tag = a == null ? 0 : a[7] | a[8] << 8;
                if (a != null && h.Is(0xFF0A, 1) && tag != 0x3434 && tag != 0x362D)      // 4K 接收器
                {
                    r = AskKeychron(p, 0x41);
                    return r != null && r[7] >= 1 && Done(g, r[7], r[6] != 0, name, false);
                }
                if (a != null && tag == 0x3434 && a[12] <= 100) return Done(g, a[12], a[11] != 0, name, false);
                r = AskKeychron(p, 0x41);                                                // 8K 接收器
                if (r != null && r[11] <= 3 && r[12] <= 100) return Done(g, r[12], r[11] == 1, name, false);
                return a != null && a[11] <= 3 && a[12] >= 1 && a[6] >= 1 && a[6] <= 8 && Done(g, a[12], a[11] == 1, name, true);
            }
        }

        static readonly Dictionary<int, string> keychronMice = new Dictionary<int, string>
        {
            { 0xD032, "Keychron M3" }, { 0xD033, "Keychron M3" }, { 0xD035, "Keychron M1" }, { 0xD036, "Keychron M3 mini" }, { 0xD03E, "Keychron M3 mini" },
            { 0xD03B, "Keychron M2" }, { 0xD03D, "Keychron M2 mini" }, { 0xD03F, "Keychron M6" }, { 0xD044, "Keychron M7" }
        };

        static bool IsKeychron1K(HidInfo h, VendorGroup g)
        {
            return h.Vid == 0x3434 && h.UsagePage == 0x008C && h.FeatLen >= 16 && (h.Pid == 0xD030 || h.Pid == 0xD031 || keychronMice.ContainsKey(h.Pid));
        }

        static bool ReadKeychron1K(HidInfo h, VendorGroup g)
        {
            using (var p = HidPort.Open(h))
            {
                if (!p.SetFeature(0x51, 0x06)) return false;
                for (int i = 0; i < 5; i++)
                {
                    Thread.Sleep(40);
                    var r = p.GetFeature(0x51);
                    if (r == null || r[1] != 0x06) continue;
                    if (r[2] != 1 || (r[4] | r[5] << 8) != 0x3434) return true;
                    bool cable = keychronMice.ContainsKey(h.Pid);
                    string name;
                    if (!keychronMice.TryGetValue(cable ? h.Pid : r[6] | r[7] << 8, out name)) name = "Keychron 鼠标";
                    return Done(g, r[11], r[12] == 1, name, cable);
                }
                return false;
            }
        }

        static bool IsKeychron8K(HidInfo h, VendorGroup g)
        {
            return h.Vid == 0x3434 && Vendors.In(h.Pid, 0xD026, 0xD028, 0xD029, 0xD05A, 0xD048, 0xD062, 0xD09D) && h.Is(0xFFC1, 1)
                && h.OutLen >= 21 && h.InLen >= 21;
        }

        static bool ReadKeychron8K(HidInfo h, VendorGroup g)
        {
            bool cable = Vendors.In(h.Pid, 0xD048, 0xD062, 0xD09D);
            string name = h.Pid == 0xD048 ? "Keychron M5" : h.Pid == 0xD062 ? "Keychron BM25" : h.Pid == 0xD09D ? "Keychron G6 HE" : "Keychron 鼠标";
            using (var p = HidPort.Open(h))
            {
                if (!cable)
                {
                    // 接收器的三个配对槽：厂商、产品 ID 与连接状态。槽里是键盘时，下面的鼠标查询不会有应答
                    var s = p.Ask(600, x => x.Length >= 21 && x[1] == 0x03, 0xB5, 0x03);
                    if (s == null) return false;
                    bool linked = false;
                    foreach (int o in new[] { 3, 8, 13 })
                    {
                        if ((s[o] | s[o + 1]) == 0 || s[o + 4] == 0) continue;
                        linked = true;
                        int pid = s[o + 2] | s[o + 3] << 8;
                        if (pid == 0xD064) name = "Keychron M6"; else if (pid == 0xD062) name = "Keychron BM25";
                    }
                    if (!linked) return true;
                }
                var r = p.Ask(600, x => x.Length >= 21 && x[1] == 0x06, 0xB3, 0x06);
                return r == null || Done(g, r[20] & 0x7F, (r[20] & 0x80) != 0, name, cable);
            }
        }
    }
}
