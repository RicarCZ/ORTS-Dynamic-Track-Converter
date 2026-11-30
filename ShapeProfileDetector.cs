using System;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace MstsDynamicTrackConverter
{
    public static class ShapeProfileDetector
    {
        public static void Detect(string routePath, DynTrackRecord d, DppCatalog catalog)
        {
            d.CurrentProfileId = ""; d.CurrentProfileName = ""; d.CurrentProfilePackageId = "";
            if (d == null || !d.IsConverted || string.IsNullOrEmpty(d.ShapeFileName)) return;
            string baseName = Path.GetFileName(d.ShapeFileName.Replace('\\','/'));
            if (string.IsNullOrEmpty(baseName)) return;

            // Naše soubory: DTC_<world>_<uid>_<profile>.s
            string marker = "_" + d.UiD.ToString(System.Globalization.CultureInfo.InvariantCulture) + "_";
            if (baseName.StartsWith("DTC_", StringComparison.OrdinalIgnoreCase))
            {
                int p = baseName.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
                if (p >= 0)
                {
                    string id = Path.GetFileNameWithoutExtension(baseName.Substring(p + marker.Length));
                    DppProfile prof = catalog == null ? null : catalog.FindProfile(null, id);
                    if (prof != null) { Apply(d, prof); return; }
                    d.CurrentProfileId = id; d.CurrentProfileName = id; return;
                }
            }

            // Starý DynaTrax: identifikace podle labelů matic uvnitř binárního JINX.
            string shapePath = Path.Combine(routePath, "SHAPES", baseName);
            if (!File.Exists(shapePath) || catalog == null) return;
            try
            {
                byte[] data = ReadUncompressed(shapePath);
                foreach (DppPackage pkg in catalog.Packages)
                {
                    foreach (DppProfile prof in pkg.Profiles)
                    {
                        string prefix = (pkg.Id ?? "") + "." + (prof.Id ?? "") + ".";
                        if (prefix.Length < 3) continue;
                        if (ContainsUtf16Le(data, prefix)) { Apply(d, prof); return; }
                    }
                }
            }
            catch { }
        }

        static void Apply(DynTrackRecord d, DppProfile p)
        {
            d.CurrentProfileId = p.Id;
            d.CurrentProfileName = string.IsNullOrEmpty(p.Name) ? p.Id : p.Name;
            d.CurrentProfilePackageId = p.Package == null ? "" : p.Package.Id;
        }

        static bool ContainsUtf16Le(byte[] data, string text)
        {
            byte[] needle = Encoding.Unicode.GetBytes(text);
            if (needle.Length == 0 || data == null || data.Length < needle.Length) return false;
            for (int i = 0; i <= data.Length - needle.Length; i++)
            {
                int j = 0; for (; j < needle.Length; j++) if (data[i+j] != needle[j]) break;
                if (j == needle.Length) return true;
            }
            return false;
        }

        static byte[] ReadUncompressed(string path)
        {
            byte[] raw = File.ReadAllBytes(path);
            if (raw.Length >= 16 && Encoding.ASCII.GetString(raw,0,16).StartsWith("JINX0s1b")) return raw;
            if (raw.Length < 18 || Encoding.ASCII.GetString(raw,0,8) != "SIMISA@F") return raw;
            uint expected = BitConverter.ToUInt32(raw,8);
            using (FileStream fs = new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
            {
                fs.Position = 18; // SIMISA@F + size + @@@@ + zlib CMF/FLG
                using (DeflateStream ds = new DeflateStream(fs,CompressionMode.Decompress))
                using (MemoryStream ms = new MemoryStream())
                {
                    ds.CopyTo(ms); byte[] data=ms.ToArray();
                    if (expected > 0 && data.Length != (int)expected) { /* profil lze často určit i tak */ }
                    return data;
                }
            }
        }
    }
}
