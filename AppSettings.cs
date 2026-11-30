using System;
using System.IO;
using System.Text;

namespace MstsDynamicTrackConverter
{
    public sealed class AppSettings
    {
        public string LastRoute = "";
        public string FfeditPath = "";
        public string ShapeViewerPath = "";
        public string Language = "en";
        public bool LanguageAuto = true;

        public static string SettingsPath
        {
            get
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ORTS Dynamic Track Converter");
                return Path.Combine(dir, "settings.ini");
            }
        }

        static string LegacySettingsPath
        {
            get
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MSTS Dynamic Track Converter");
                return Path.Combine(dir, "settings.ini");
            }
        }

        public static AppSettings Load()
        {
            AppSettings s = new AppSettings();
            try
            {
                string p = SettingsPath;
                if (!File.Exists(p) && File.Exists(LegacySettingsPath)) p = LegacySettingsPath;
                if (!File.Exists(p)) return s;
                foreach (string raw in File.ReadAllLines(p, Encoding.UTF8))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    int eq = line.IndexOf('='); if (eq <= 0) continue;
                    string key = line.Substring(0, eq).Trim();
                    string val = Unescape(line.Substring(eq + 1));
                    if (string.Equals(key, "LastRoute", StringComparison.OrdinalIgnoreCase)) s.LastRoute = val;
                    else if (string.Equals(key, "FfeditPath", StringComparison.OrdinalIgnoreCase)) s.FfeditPath = val;
                    else if (string.Equals(key, "ShapeViewerPath", StringComparison.OrdinalIgnoreCase)) s.ShapeViewerPath = val;
                    else if (string.Equals(key, "Language", StringComparison.OrdinalIgnoreCase)) s.Language = val;
                    else if (string.Equals(key, "LanguageAuto", StringComparison.OrdinalIgnoreCase)) s.LanguageAuto = !string.Equals(val, "false", StringComparison.OrdinalIgnoreCase) && val != "0";
                }
            }
            catch { }
            return s;
        }

        public void Save()
        {
            try
            {
                string p = SettingsPath; Directory.CreateDirectory(Path.GetDirectoryName(p));
                string text = "# ORTS Dynamic Track Converter settings\r\n" +
                              "LastRoute=" + Escape(LastRoute) + "\r\n" +
                              "FfeditPath=" + Escape(FfeditPath) + "\r\n" +
                              "ShapeViewerPath=" + Escape(ShapeViewerPath) + "\r\n" +
                              "Language=" + Escape(Language) + "\r\n" +
                              "LanguageAuto=" + (LanguageAuto ? "true" : "false") + "\r\n";
                File.WriteAllText(p, text, Encoding.UTF8);
            }
            catch { }
        }

        static string Escape(string s) { return (s ?? "").Replace("\\", "\\\\").Replace("\r", "").Replace("\n", ""); }
        static string Unescape(string s)
        {
            if (s == null) return "";
            StringBuilder b = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '\\' && i + 1 < s.Length && s[i + 1] == '\\') { b.Append('\\'); i++; }
                else b.Append(s[i]);
            }
            return b.ToString();
        }
    }
}
