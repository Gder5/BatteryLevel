using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace BatteryLevel
{
    /// <summary>
    /// 手柄：DualSense / DualShock 4、Switch Pro、八位堂、盖世小鸡（HID），以及 Xbox 无线手柄（XInput）。
    /// 前三类只读取手柄持续上报的输入报告，不发送任何数据。
    /// 协议参考 Linux hid-playstation、SDL 与 Wireless-Device-Battery-Monitor。
    /// </summary>
    static class Gamepads
    {
        public static void Register(List<VendorDriver> list)
        {
            list.Add(new VendorDriver("PlayStation 手柄", (h, g) => h.Vid == 0x054C && Vendors.In(h.Pid, 0x0CE6, 0x0DF2, 0x05C4, 0x09CC, 0x0BA0) && h.Is(1, 5) && h.InLen == 64, ReadPlayStation));
            list.Add(new VendorDriver("Switch Pro 手柄", (h, g) => h.Vid == 0x057E && h.Pid == 0x2009 && h.UsagePage == 1 && (h.Usage == 4 || h.Usage == 5) && h.InLen >= 13, ReadSwitch));
            list.Add(new VendorDriver("八位堂（X-input）", (h, g) => h.Vid == 0x2DC8 && h.Pid == 0x310B && (h.UsagePage == 0xFF7A || h.UsagePage == 0xFFA0) && h.Usage == 1 && h.OutLen >= 8 && h.InLen >= 19, Read8BitDoVendor));
            list.Add(new VendorDriver("八位堂（D-input）", (h, g) => h.Vid == 0x2DC8 && Vendors.In(h.Pid, 0x6012, 0x202F, 0x202E, 0x301B, 0x301A, 0x310A, 0x6009, 0x6003, 0x6006, 0x6001, 0x6101, 0x6000, 0x6100) && h.Is(1, 5) && h.InLen >= 15, Read8BitDo));
            list.Add(new VendorDriver("盖世小鸡", (h, g) => h.Vid == 0x3537 && Vendors.In(h.Pid, 0x1098, 0x1141, 0x10BD, 0x105A, 0x10BE) && h.UsagePage == 0xFF7A && h.OutLen >= 3 && h.InLen >= 20, ReadGameSir));
        }

        static bool Done(VendorGroup g, int level, bool charging, string name, bool? wired)
        {
            if (level > 100) return true;
            var d = g.Add(Math.Max(1, level), charging);
            d.Kind = DeviceKind.Gamepad;
            d.Name = name;
            d.Wired = wired;
            return true;
        }

        static bool ReadPlayStation(HidInfo h, VendorGroup g)
        {
            bool sense = h.Pid == 0x0CE6 || h.Pid == 0x0DF2, adapter = h.Pid == 0x0BA0;
            using (var p = HidPort.Open(h))
            {
                var r = p.WaitFor(500, x => x.Length >= 54 && x[0] == 0x01);
                if (r == null) return false;
                if (sense)
                {
                    int step = r[53] & 0x0F, state = r[53] >> 4;      // 状态：0 使用中，1 充电，2 已充满
                    int level = state == 2 ? 100 : Math.Min(100, step * 10 + 5);
                    return Done(g, level, state == 1 || state == 2, h.Pid == 0x0DF2 ? "DualSense Edge" : "DualSense", true);
                }
                int b = r[30] & 0x0F;
                bool cable = (r[30] & 0x10) != 0;
                if (adapter && r[30] == 0) { g.Offline = true; return true; }
                if (!cable) return !adapter || Done(g, Math.Min(100, b * 10 + 5), false, "DualShock 4", false);
                return Done(g, b >= 11 ? 100 : b * 10, true, "DualShock 4", !adapter);
            }
        }

        static bool ReadSwitch(HidInfo h, VendorGroup g)
        {
            using (var p = HidPort.Open(h))
            {
                var r = p.WaitFor(350, x => x.Length >= 13 && x[0] == 0x30 && x[2] >> 5 <= 4);
                return r != null && Done(g, (r[2] >> 5) * 25, (r[2] & 0x10) != 0, "Switch Pro 手柄", true);
            }
        }

        static bool Read8BitDo(HidInfo h, VendorGroup g)
        {
            using (var p = HidPort.Open(h))
            {
                // Pro 2 / Pro 3 / SN30 Pro / SF30 Pro 默认只上报不含电量的基本数据，读取一次特性报告 06 后才切换到完整格式
                if (Vendors.In(h.Pid, 0x6009, 0x6003, 0x6006, 0x6001, 0x6101, 0x6000, 0x6100)) p.GetFeature(0x06);
                var r = p.WaitFor(600, x => x.Length >= 15 && (x[0] == 1 || x[0] == 4) && (x[14] & 0x7F) >= 1 && (x[14] & 0x7F) <= 100);
                return r != null && Done(g, r[14] & 0x7F, (r[14] & 0x80) != 0, Discovery.IsGeneric(g.Product) ? "8BitDo 手柄" : g.Product, false);
            }
        }

        static bool Read8BitDoVendor(HidInfo h, VendorGroup g)
        {
            using (var p = HidPort.Open(h))
            {
                var r = p.Ask(500, x => Vendors.Starts(x, 19, 2, 4, 4, 0, 0x20, 1), 0x81, 0x04, 0x20, 0x01);
                if (r == null) return false;
                if (r[18] != 1) { g.Offline = true; return true; }
                r = p.Ask(500, x => Vendors.Starts(x, 19, 2, 4, 4, 0, 0x21, 1), 0x81, 0x04, 0x21, 0x01, 0x00, 0x00, 0x06);
                // [18] 低 7 位为电量，最高位表示充电
                return r == null || (r[18] & 0x7F) == 0 || Done(g, r[18] & 0x7F, (r[18] & 0x80) != 0, "8BitDo 无线手柄", false);
            }
        }

        static bool ReadGameSir(HidInfo h, VendorGroup g)
        {
            using (var p = HidPort.Open(h))
            {
                // 应答 [1]=01，[19] 电量；FF 表示正在充电、无读数
                var r = p.Ask(600, x => Vendors.Starts(x, 20, 0, 0x01), 0x00, 0x01, 0x01);
                if (r == null) return false;
                if (r[19] == 0) return true;
                if (r[19] == 0xFF)
                {
                    var c = g.AddCharging();
                    c.Kind = DeviceKind.Gamepad;
                    c.Name = "盖世小鸡 无线手柄";
                    c.Wired = false;
                    return true;
                }
                bool flag = h.Pid != 0x1098;            // 这些型号用最高位表示充电
                return Done(g, flag ? r[19] & 0x7F : r[19], flag && (r[19] & 0x80) != 0, "盖世小鸡 无线手柄", false);
            }
        }

        // ───────── Xbox（XInput） ─────────

        [StructLayout(LayoutKind.Sequential)]
        struct XInputState { public uint Packet; public ushort Buttons; public byte LT, RT; public short LX, LY, RX, RY; }
        [StructLayout(LayoutKind.Sequential)]
        struct XInputBattery { public byte Type, Level; }

        [DllImport("xinput1_4.dll")] static extern uint XInputGetState(uint user, out XInputState state);
        [DllImport("xinput1_4.dll")] static extern uint XInputGetBatteryInformation(uint user, byte devType, out XInputBattery info);

        /// <summary>
        /// Xbox 手柄只提供四档电量。蓝牙连接的 Xbox 手柄系统已给出百分比，不重复列出。
        /// </summary>
        public static void ReadXInput(List<DeviceBattery> output)
        {
            var pads = new List<DeviceBattery>();
            for (uint i = 0; i < 4; i++)
            {
                XInputState s; XInputBattery b;
                if (XInputGetState(i, out s) != 0 || XInputGetBatteryInformation(i, 0, out b) != 0) continue;
                if (b.Type != 2 && b.Type != 3) continue;      // 2 碱性电池，3 镍氢/充电电池；其余为有线或未知
                var d = new DeviceBattery();
                d.Id = "xi:" + i;
                d.Kind = DeviceKind.Gamepad;
                d.Level = b.Level >= 3 ? 100 : b.Level == 2 ? 60 : b.Level == 1 ? 20 : 5;
                d.Connection = "2.4G 接收器";
                pads.Add(d);
            }
            AddXboxPads(pads, output);
        }

        /// <summary>XInput 不说明手柄的连接方式：每有一只蓝牙 Xbox 手柄，就去掉电量与它最接近的一项。</summary>
        internal static void AddXboxPads(List<DeviceBattery> pads, List<DeviceBattery> output)
        {
            foreach (var bt in output)
            {
                if (bt.Connection != "蓝牙" || (bt.Name ?? "").IndexOf("Xbox", StringComparison.OrdinalIgnoreCase) < 0) continue;
                DeviceBattery same = null;
                foreach (var p in pads)
                    if (same == null || Math.Abs(p.Level - bt.Level) < Math.Abs(same.Level - bt.Level)) same = p;
                if (same != null) pads.Remove(same);
            }
            for (int i = 0; i < pads.Count; i++)
            {
                pads[i].Name = i == 0 ? "Xbox 无线手柄" : "Xbox 无线手柄 " + (i + 1);
                output.Add(pads[i]);
            }
        }
    }
}
