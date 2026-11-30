using System;
using System.IO;
using System.Text;
using System.Windows.Input;

namespace ClipboardPlusPlus
{
    internal sealed class HotkeySettings
    {
        public uint Modifiers = 3;
        public uint Key = 0x56;
        public bool Paused;
        public bool ImageHoverEnabled = true;
        public int MaxItems = 500, MaxMegabytes = 100;
        public static HotkeySettings Load(string root)
        {
            var value = new HotkeySettings(); string path = Path.Combine(root, "agent.ini");
            if (File.Exists(path))
            {
                foreach (var line in File.ReadAllLines(path))
                {
                    var pair = line.Split('='); uint number;
                    if (pair.Length != 2 || !uint.TryParse(pair[1].Trim(), out number)) continue;
                    if (pair[0].Trim() == "Modifiers") value.Modifiers = number;
                    if (pair[0].Trim() == "Key") value.Key = number;
                    if (pair[0].Trim() == "Paused") value.Paused = number != 0;
                    if (pair[0].Trim() == "ImageHoverEnabled") value.ImageHoverEnabled = number != 0;
                    if (pair[0].Trim() == "MaxItems") value.MaxItems = Math.Max(50, Math.Min(5000, (int)number));
                    if (pair[0].Trim() == "MaxMegabytes") value.MaxMegabytes = Math.Max(20, Math.Min(2048, (int)number));
                }
            }
            if (!Valid(value.Modifiers, value.Key)) { value.Modifiers = 3; value.Key = 0x56; }
            return value;
        }
        public static bool Valid(uint modifiers, uint key) { return (modifiers & ~15U) == 0 && (modifiers & 11) != 0 && ((key >= 0x30 && key <= 0x39) || (key >= 0x41 && key <= 0x5A) || (key >= 0x70 && key <= 0x87) || key == 0x20); }
        public void Save(string root)
        {
            string path = Path.Combine(root, "agent.ini"), temporary = path + ".tmp";
            File.WriteAllText(temporary, "[Agent]\r\nModifiers=" + Modifiers + "\r\nKey=" + Key + "\r\nPaused=" + (Paused ? 1 : 0) + "\r\nImageHoverEnabled=" + (ImageHoverEnabled ? 1 : 0) + "\r\nMaxItems=" + MaxItems + "\r\nMaxMegabytes=" + MaxMegabytes + "\r\n", Encoding.Unicode);
            if (File.Exists(path)) File.Replace(temporary, path, null); else File.Move(temporary, path);
        }
        public string Label
        {
            get
            {
                string label = "";
                if ((Modifiers & 2) != 0) label += "Ctrl + "; if ((Modifiers & 1) != 0) label += "Alt + ";
                if ((Modifiers & 4) != 0) label += "Shift + "; if ((Modifiers & 8) != 0) label += "Win + ";
                return label + (Key >= 0x30 && Key <= 0x39 ? ((char)Key).ToString() : KeyInterop.KeyFromVirtualKey((int)Key).ToString());
            }
        }
    }
}
