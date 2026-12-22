using System;
using System.Collections.Generic;

namespace BatteryLevel
{
    /// <summary>
    /// 海盗船：Void 系列耳机的状态查询，以及 Bragi 协议（Slipstream 接收器、Virtuoso / HS 系列耳机等）。
    /// 协议参考 HeadsetControl 与 Wireless-Device-Battery-Monitor。
    /// </summary>
    static class Corsair
    {
        const ushort Vid = 0x1B1C;

        static readonly ushort[] VoidPids = { 0x1B1C, 0x1B27, 0x0A14, 0x0A16, 0x0A17, 0x0A1D, 0x0A1A, 0x1B2A, 0x1B23,
            0x1B29, 0x0A55, 0x0A51, 0x0A52, 0x0A38, 0x0A4F, 0x0A2B, 0x0A75, 0x0A56 };
        static readonly ushort[] BragiPids = { 0x2A08, 0x2A02, 0x0A97, 0x0A64, 0x0A62, 0x0A3E, 0x0A3D, 0x2B00, 0x2B22, 0x1BDC, 0x1BA6 };

        const byte Self = 0x08;              // 目标 8 = 接收器或直连设备本身，9 起为已配对的设备
        const byte PropBattery = 0x0F, PropCharge = 0x10, PropProduct = 0x12, PropChildren = 0x36;

        public static void Register(List<VendorDriver> list)
        {
            list.Add(new VendorDriver("海盗船 Void", IsVoid, ReadVoid));
            list.Add(new VendorDriver("海盗船 Bragi", IsBragi, ReadBragi));
        }

        static bool IsVoid(HidInfo h, VendorGroup g)
        {
            return h.Vid == Vid && Vendors.In(h.Pid, VoidPids) && (h.UsagePage == 0xFFC5 || h.UsagePage == 0xFF00) && h.OutLen >= 2;
        }

        static bool ReadVoid(HidInfo h, VendorGroup g)
        {
            using (var p = HidPort.Open(h))
            {
                var r = p.Ask(1000, x => x.Length >= 5 && x[0] == 0x64, 0xC9, 0x64);
                if (r == null) return false;
                // [2] 低 7 位为电量，[4] 状态：0 断开，1 正常，2 低电量，4/5 充电
                bool charging = r[4] == 4 || r[4] == 5;
                if (r[4] == 0) { g.Offline = true; return true; }
                if (r[4] > 2 && !charging) return true;
                var d = g.Add(r[2] & 0x7F, charging);
                d.Kind = DeviceKind.Headset;
                d.Wired = false;
                if (Discovery.IsGeneric(Vendors.CleanName(g.Product))) d.Name = "Corsair 无线耳机";
                return true;
            }
        }

        static bool IsBragi(HidInfo h, VendorGroup g)
        {
            if (h.Vid != Vid || Vendors.In(h.Pid, VoidPids)) return false;
            if ((h.OutLen != 64 && h.OutLen != 65) || (h.InLen != 64 && h.InLen != 65)) return false;
            return h.UsagePage == 0xFF42 || (Vendors.In(h.Pid, BragiPids) && (h.UsagePage >= 0xFF00 || h.Interface == 4));
        }

        /// <summary>Bragi 读属性；framing：0=尚未确定，1=带 02 前缀，2=不带前缀（部分固件）。</summary>
        static bool Get(HidPort p, ref int framing, byte target, byte prop, out uint value)
        {
            value = 0;
            for (int f = 1; f <= 2; f++)
            {
                if (framing != 0 && framing != f) continue;
                byte[] req; int o;     // o：应答中“来源”字节的位置
                if (f == 2) { req = new byte[] { 0x00, target, 0x02, prop }; o = 1; }
                else if (p.Info.OutLen == 64) { req = new byte[] { 0x02, target, 0x02, prop }; o = 1; }
                else { req = new byte[] { 0x00, 0x02, target, 0x02, prop }; o = 2; }
                int src = target & 7;
                var r = p.Ask(300, x => x.Length >= o + 7 && x[o] == src && x[o + 1] == 0x02, req);
                if (r == null) continue;
                framing = f;
                if (r[o + 2] != 0) return false;     // 设备不支持该属性
                value = BitConverter.ToUInt32(r, o + 3);
                return true;
            }
            return false;
        }

        static bool ReadBragi(HidInfo h, VendorGroup g)
        {
            using (var p = HidPort.Open(h))
            {
                int framing = 0;
                uint bits, v;
                bool haveBits = Get(p, ref framing, Self, PropChildren, out bits) && (bits & 0xFE) != 0;
                if (framing == 0) return false;      // 不是这种协议，或设备未响应

                bool receiver = Discovery.LooksWireless(g.Product) || g.Product.Length == 0 || (g.Pid >> 8) == 0x0A;
                for (int i = 1; i <= 8; i++)
                {
                    byte target = (byte)(i == 8 ? Self : Self | i);
                    if (i == 8) { if (g.Readings.Count > 0) break; }
                    else if (haveBits ? ((bits >> i) & 1) == 0 : !receiver || i > 3) continue;

                    if (!Get(p, ref framing, target, PropBattery, out v)) continue;
                    if (v == 0 || v > 1000) { if (!Get(p, ref framing, target, PropBattery, out v)) continue; }   // 刚连接时可能先返回无效值
                    if (v == 0 || v > 1000) continue;

                    uint charge, product;
                    bool charging = Get(p, ref framing, target, PropCharge, out charge) && (charge == 1 || charge == 3);
                    var d = g.Add((int)(v + 5) / 10, charging);
                    d.Wired = target == Self && !receiver;
                    d.Sub = target == Self ? "" : i.ToString();
                    bool headsetReceiver = (g.Pid >> 8) == 0x0A;
                    if (target != Self && Get(p, ref framing, target, PropProduct, out product) && product != 0)
                    {
                        if ((product >> 8) == 0x0A) d.Kind = DeviceKind.Headset;
                        else if (headsetReceiver) d.Kind = DeviceKind.Other;
                        if (product == 0x1B7E) { d.Kind = DeviceKind.Mouse; d.Name = "Corsair Dark Core RGB Pro SE"; }
                    }
                    else if (headsetReceiver) d.Kind = DeviceKind.Headset;
                    if (receiver && d.Name == null && d.Kind == DeviceKind.Headset) d.Name = "Corsair 无线耳机";
                    else if (receiver && d.Name == null) d.Name = "Corsair 无线设备";
                }
                return true;
            }
        }
    }
}
