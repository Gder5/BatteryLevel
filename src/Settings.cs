using System;
using Microsoft.Win32;

namespace BatteryLevel
{
    /// <summary>用户设置，保存在 HKCU\Software\BatteryLevel\Settings。</summary>
    static class Settings
    {
        internal static string KeyPath = @"Software\BatteryLevel\Settings";

        public static readonly int[] LowChoices = { 10, 15, 20, 30 };

        public static bool NotifyLow = true;      // 低电量提醒
        public static bool NotifyFull;            // 充满时提醒
        public static bool TrayNumber;            // 托盘图标显示数字
        public static bool Pinned;                // 面板固定在屏幕上，不自动收起
        public static int PinX = int.MinValue, PinY = int.MinValue;

        public static void Load()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(KeyPath))
                {
                    if (k == null) return;
                    int low = Get(k, "LowThreshold", Theme.LowThreshold);
                    if (Array.IndexOf(LowChoices, low) >= 0) Theme.LowThreshold = low;
                    NotifyLow = Get(k, "NotifyLow", 1) != 0;
                    NotifyFull = Get(k, "NotifyFull", 0) != 0;
                    TrayNumber = Get(k, "TrayNumber", 0) != 0;
                    Pinned = Get(k, "Pinned", 0) != 0;
                    PinX = Get(k, "PinX", int.MinValue);
                    PinY = Get(k, "PinY", int.MinValue);
                }
            }
            catch { }
        }

        public static void Save()
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(KeyPath))
                {
                    k.SetValue("LowThreshold", Theme.LowThreshold, RegistryValueKind.DWord);
                    k.SetValue("NotifyLow", NotifyLow ? 1 : 0, RegistryValueKind.DWord);
                    k.SetValue("NotifyFull", NotifyFull ? 1 : 0, RegistryValueKind.DWord);
                    k.SetValue("TrayNumber", TrayNumber ? 1 : 0, RegistryValueKind.DWord);
                    k.SetValue("Pinned", Pinned ? 1 : 0, RegistryValueKind.DWord);
                    k.SetValue("PinX", PinX, RegistryValueKind.DWord);
                    k.SetValue("PinY", PinY, RegistryValueKind.DWord);
                }
            }
            catch { }
        }

        static int Get(RegistryKey k, string name, int fallback)
        {
            var v = k.GetValue(name);
            return v is int ? (int)v : fallback;
        }
    }
}
