using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace MstsDynamicTrackConverter
{
    // Konzervativní kontrola záznamů před převodem/Rebuildem.
    // Diagnostika nemění geometrii ani neblokuje akce sama o sobě.
    public static class TrackDiagnostics
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static void AnalyzeAll(IList<DynTrackRecord> tracks, string routePath)
        {
            if (tracks == null) return;

            Dictionary<string,int> uidCounts = new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
            foreach (DynTrackRecord d in tracks)
            {
                if (d == null) continue;
                string key = DuplicateKey(d);
                int n; uidCounts.TryGetValue(key, out n); uidCounts[key] = n + 1;
            }

            foreach (DynTrackRecord d in tracks)
            {
                if (d == null) continue;
                List<string> errors = new List<string>();
                List<string> warnings = new List<string>();

                if (!string.IsNullOrEmpty(d.ScanError)) AddUnique(errors, d.ScanError);

                int tx, tz;
                if (!TryParseWorldTile(d.WorldName, out tx, out tz))
                    AddUnique(errors, Localizer.T("Z názvu WORLD nelze určit souřadnice čtverce."));

                int dup;
                if (uidCounts.TryGetValue(DuplicateKey(d), out dup) && dup > 1)
                    AddUnique(errors, string.Format(Inv, Localizer.T("Duplicitní UID {0} v jednom WORLD souboru ({1} záznamy)."), d.UiD, dup));

                int active = 0;
                foreach (DynSection sec in d.Sections)
                {
                    if (sec == null || !sec.Active) continue;
                    active++;
                    if (!Finite(sec.A) || !Finite(sec.Radius))
                    {
                        AddUnique(errors, Localizer.T("Geometrie obsahuje neplatnou číselnou hodnotu."));
                        continue;
                    }
                    if (sec.Type == 0)
                    {
                        // TSRE5 při automatickém položení DynTracku běžně vytváří
                        // aktivní rovné placeholder díly s délkou 0. Nejde o chybu.
                    }
                    else if (sec.Type == 1)
                    {
                        if (sec.Radius <= 0.000001f)
                            AddUnique(errors, Localizer.T("Oblouk má nulový nebo záporný poloměr."));
                        if (Math.Abs(sec.A) <= 0.00000001f)
                            AddUnique(warnings, Localizer.T("Aktivní oblouk má prakticky nulový úhel."));
                    }
                    else
                    {
                        AddUnique(errors, string.Format(Inv, Localizer.T("Nepodporovaný typ SectionCurve: {0}."), sec.Type));
                    }
                }

                if (active == 0 || !Finite(d.TotalLength) || d.TotalLength <= 0.001)
                    AddUnique(errors, Localizer.T("Kolej nemá použitelnou geometrii nebo má nulovou délku."));

                double qn = Math.Sqrt((double)d.QX*d.QX + (double)d.QY*d.QY + (double)d.QZ*d.QZ + (double)d.QW*d.QW);
                if (!Finite(qn) || qn < 0.01)
                    AddUnique(errors, Localizer.T("QDirection je neplatný."));
                else if (Math.Abs(qn - 1.0) > 0.25)
                    AddUnique(warnings, Localizer.T("QDirection není blízko jednotkovému quaternionu."));

                if (d.IsConverted)
                {
                    if (string.IsNullOrEmpty(d.ShapeFileName))
                        AddUnique(errors, Localizer.T("TrackObj nemá FileName odkaz na .s model."));
                    else if (!ShapeExists(routePath, d))
                        AddUnique(errors, Localizer.T("Odkazovaný .s model nebyl nalezen v SHAPES."));

                    if (!d.TdbValidated && string.IsNullOrEmpty(d.ScanError))
                        AddUnique(warnings, Localizer.T("TDB vazba pro Rebuild není potvrzená."));
                }

                d.ProblemLevel = errors.Count > 0 ? 2 : (warnings.Count > 0 ? 1 : 0);
                List<string> all = new List<string>();
                foreach (string x in errors) all.Add(Localizer.T("CHYBA: ") + x);
                foreach (string x in warnings) all.Add(Localizer.T("VAROVÁNÍ: ") + x);
                d.ProblemText = string.Join(" | ", all.ToArray());
            }
        }

        static string DuplicateKey(DynTrackRecord d)
        {
            string w = "";
            try { w = Path.GetFullPath(d.WorldPath ?? ""); } catch { w = d.WorldPath ?? d.WorldName ?? ""; }
            return w + "|" + d.UiD.ToString(Inv);
        }

        static bool ShapeExists(string routePath, DynTrackRecord d)
        {
            string raw = (d.ShapeFileName ?? "").Trim().Trim('"');
            if (raw.Length == 0) return false;
            try { if (Path.IsPathRooted(raw) && File.Exists(raw)) return true; } catch { }
            try
            {
                string rel = raw.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
                string p = Path.GetFullPath(Path.Combine(Path.Combine(routePath ?? "", "WORLD"), rel));
                if (File.Exists(p)) return true;
            }
            catch { }
            try
            {
                string baseName = Path.GetFileName(raw.Replace('/', '\\'));
                if (File.Exists(Path.Combine(routePath ?? "", "SHAPES", baseName))) return true;
            }
            catch { }
            return false;
        }

        static bool TryParseWorldTile(string worldName, out int x, out int z)
        {
            x = 0; z = 0;
            Match m = Regex.Match(Path.GetFileName(worldName ?? ""), @"^w([+-]\d+)([+-]\d+)\.w$", RegexOptions.IgnoreCase);
            return m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.Integer, Inv, out x) && int.TryParse(m.Groups[2].Value, NumberStyles.Integer, Inv, out z);
        }

        static bool Finite(float v) { return !float.IsNaN(v) && !float.IsInfinity(v); }
        static bool Finite(double v) { return !double.IsNaN(v) && !double.IsInfinity(v); }

        static void AddUnique(List<string> list, string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            foreach (string x in list) if (string.Equals(x, value, StringComparison.OrdinalIgnoreCase)) return;
            list.Add(value);
        }
    }
}
