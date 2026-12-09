using System;
using System.IO;
using System.Text.Json;
using System.Windows.Input;

namespace Circlo
{
    /// <summary>What opens the file wheel while a file is being dragged.</summary>
    public enum WheelTrigger { MiddleClick, Shift, Ctrl, Alt, Off }

    /// <summary>User settings, stored as JSON in %APPDATA%\Circlo\settings.json.</summary>
    public class AppSettings
    {
        // Circle to Search shortcut. Default: the Home key on its own.
        public int HotkeyModifiers { get; set; } = 0;      // Native.MOD_* flags
        public int HotkeyKey { get; set; } = 0x24;         // virtual-key code (0x24 = Home)

        public WheelTrigger WheelTrigger { get; set; } = WheelTrigger.MiddleClick;
        /// <summary>Only open the wheel for drags that start in File Explorer or on the desktop (never in apps or games).</summary>
        public bool WheelOnlyFromExplorer { get; set; } = true;

        public bool StartWithWindows { get; set; } = true;
        public string DefaultEngine { get; set; } = "Google";
        public bool ShowStartupTip { get; set; } = true;

        public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Circlo");
        private static string FilePath => Path.Combine(Folder, "settings.json");

        public static AppSettings Current { get; private set; } = Load();
        public static event Action Changed;

        private static AppSettings Load()
        {
            try { if (File.Exists(FilePath)) return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings(); }
            catch { }
            return new AppSettings();
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Folder);
                File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch { }
            Changed?.Invoke();
        }

        /// <summary>Human-readable shortcut, e.g. "Home" or "Ctrl + Shift + Space".</summary>
        public static string HotkeyText(int mods, int vk)
        {
            var parts = new System.Collections.Generic.List<string>();
            if ((mods & Native.MOD_CONTROL) != 0) parts.Add("Ctrl");
            if ((mods & Native.MOD_ALT) != 0) parts.Add("Alt");
            if ((mods & Native.MOD_SHIFT) != 0) parts.Add("Shift");
            if ((mods & Native.MOD_WIN) != 0) parts.Add("Win");
            var key = KeyInterop.KeyFromVirtualKey(vk);
            parts.Add(key switch
            {
                Key.Home => "Home", Key.Space => "Space", Key.PrintScreen => "Print Screen", Key.Insert => "Insert",
                Key.Scroll => "Scroll Lock", Key.Pause => "Pause", Key.End => "End",
                _ => key.ToString()
            });
            return string.Join(" + ", parts);
        }

        public string HotkeyText() => HotkeyText(HotkeyModifiers, HotkeyKey);
    }
}
