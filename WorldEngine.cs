using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace MstsDynamicTrackConverter
{
    public sealed class WorldTextResult
    {
        public string Text;
        public bool UsedFfedit;
        public string Error;
    }

    // Thread-safe stav průběhu pro vícevláknové načítání WORLD souborů.
    // UI jej pouze čte; worker vlákna mění počet dokončených souborů.
    public sealed class WorldScanProgress
    {
        public volatile int Completed;
        public volatile int Total;
        public volatile string CurrentName;
    }

    public static class FfeditBridge
    {
        public static string FindDefault()
        {
            foreach (string root in FindMstsRoots())
            {
                string p = FindFfeditUnderRoot(root); if (!string.IsNullOrEmpty(p)) return p;
            }
            string[] known = new string[] {
                @"C:\Program Files (x86)\Microsoft Games\Train Simulator\UTILS\FFEDIT\ffeditc_unicode.exe",
                @"C:\Program Files (x86)\Microsoft Games\Train Simulator\UTILS\FFEDIT\ffeditc.exe",
                @"C:\Program Files\Microsoft Games\Train Simulator\UTILS\FFEDIT\ffeditc_unicode.exe",
                @"C:\Program Files\Microsoft Games\Train Simulator\UTILS\FFEDIT\ffeditc.exe"
            };
            foreach (string p in known) if (File.Exists(p)) return p;
            return "";
        }

        public static List<string> FindMstsRoots()
        {
            List<string> roots = new List<string>();
            string[] subkeys = new string[] {
                @"SOFTWARE\Microsoft\Microsoft Games\Train Simulator\1.0",
                @"SOFTWARE\WOW6432Node\Microsoft\Microsoft Games\Train Simulator\1.0"
            };
            RegistryKey[] hives = new RegistryKey[] { Registry.LocalMachine, Registry.CurrentUser };
            foreach (RegistryKey hive in hives) foreach (string sub in subkeys)
            {
                try
                {
                    using (RegistryKey k = hive.OpenSubKey(sub))
                    {
                        if (k == null) continue;
                        string[] values = new string[] { "Path", "InstallPath", "EXE Path" };
                        foreach (string vn in values)
                        {
                            object o = k.GetValue(vn); string v = o == null ? "" : Convert.ToString(o);
                            if (string.IsNullOrEmpty(v)) continue;
                            v = Environment.ExpandEnvironmentVariables(v.Trim().Trim('"'));
                            if (File.Exists(v)) v = Path.GetDirectoryName(v);
                            if (Directory.Exists(v) && !ContainsPath(roots,v)) roots.Add(v);
                        }
                    }
                }
                catch { }
            }
            return roots;
        }

        static bool ContainsPath(List<string> list,string path)
        {
            foreach(string x in list) if(string.Equals(Path.GetFullPath(x).TrimEnd('\\'),Path.GetFullPath(path).TrimEnd('\\'),StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        static string FindFfeditUnderRoot(string root)
        {
            if (string.IsNullOrEmpty(root)) return "";
            string dir=Path.Combine(root,"UTILS","FFEDIT");
            string p=Path.Combine(dir,"ffeditc_unicode.exe"); if(File.Exists(p)) return p;
            p=Path.Combine(dir,"ffeditc.exe"); if(File.Exists(p)) return p;
            return "";
        }

        private static int Run(string exe, string work, string args, out string output)
        {
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = exe;
            psi.WorkingDirectory = work;
            psi.Arguments = args;
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            using (Process p = Process.Start(psi))
            {
                string a = p.StandardOutput.ReadToEnd();
                string b = p.StandardError.ReadToEnd();
                p.WaitForExit();
                output = (a + Environment.NewLine + b).Trim();
                return p.ExitCode;
            }
        }

        private static string MakeWorkFolder(string ffedit, out string ffRoot, out string relFolder)
        {
            if (string.IsNullOrEmpty(ffedit) || !File.Exists(ffedit))
                throw new FileNotFoundException("FFEDIT nebyl nalezen.", ffedit);
            ffRoot = Path.GetDirectoryName(Path.GetFullPath(ffedit));
            relFolder = "MSTSRC_" + Guid.NewGuid().ToString("N").Substring(0, 12);
            string full = Path.Combine(ffRoot, relFolder);
            Directory.CreateDirectory(full);
            return full;
        }

        private static string Rel(string folder, string file)
        {
            return folder + "\\" + file;
        }

        private static string ShortLog(string log)
        {
            if (string.IsNullOrWhiteSpace(log)) return "bez diagnostiky FFEDIT";
            log = log.Replace("\r", " ").Replace("\n", " ").Trim();
            return log.Length > 700 ? log.Substring(0, 700) + "..." : log;
        }

        public static string UncompressToText(string source, string ffedit)
        {
            string root, rel;
            string work = MakeWorkFolder(ffedit, out root, out rel);
            try
            {
                string input = Path.Combine(work, "input.w");
                string output = Path.Combine(work, "output.w");
                File.Copy(source, input, true);
                string log;
                // Stejný způsob jako ve funkčním ShapeConverteru Route Cleaneru:
                // CWD je přímo UTILS\\FFEDIT a FFEDIT dostává pouze relativní cestu do MSTSRC_xxx.
                int ec = Run(ffedit, root, Rel(rel,"input.w") + " /u /o:" + Rel(rel,"output.w"), out log);
                if (ec != 0 || !File.Exists(output))
                    throw new InvalidOperationException("FFEDIT nerozbalil WORLD soubor. ExitCode=" + ec + "\r\n" + ShortLog(log));
                return ReadUnicodeOrAnsi(output);
            }
            finally { try { Directory.Delete(work, true); } catch { } }
        }

        public static string UncompressAnyToText(string source, string ffedit)
        {
            string root, rel;
            string work = MakeWorkFolder(ffedit, out root, out rel);
            try
            {
                string ext = Path.GetExtension(source); if (string.IsNullOrEmpty(ext)) ext = ".dat";
                string inputName = "input" + ext; string outputName = "output" + ext;
                string input = Path.Combine(work, inputName); string output = Path.Combine(work, outputName);
                File.Copy(source, input, true);
                string log; int ec = Run(ffedit, root, Rel(rel,inputName) + " /u /o:" + Rel(rel,outputName), out log);
                if (ec != 0 || !File.Exists(output))
                    throw new InvalidOperationException("FFEDIT nerozbalil soubor " + Path.GetFileName(source) + ". ExitCode=" + ec + "\r\n" + ShortLog(log));
                return ReadUnicodeOrAnsi(output);
            }
            finally { try { Directory.Delete(work, true); } catch { } }
        }

        public static void CompressTextToFile(string text, string destination, string ffedit)
        {
            string root, rel;
            string work = MakeWorkFolder(ffedit, out root, out rel);
            try
            {
                string input = Path.Combine(work, "input.w");
                string output = Path.Combine(work, "output.w");
                string verify = Path.Combine(work, "verify.w");
                WriteUnicode(input, text);
                string log;
                // /c je zde záměrně explicitní. Cleaner používá stejný příkaz.
                int ec = Run(ffedit, root, Rel(rel,"input.w") + " /c /o:" + Rel(rel,"output.w"), out log);
                if (ec != 0 || !File.Exists(output))
                    throw new InvalidOperationException("FFEDIT nezkomprimoval WORLD soubor. ExitCode=" + ec + "\r\n" + ShortLog(log));

                string verifyLog;
                int vec = Run(ffedit, root, Rel(rel,"output.w") + " /u /o:" + Rel(rel,"verify.w"), out verifyLog);
                if (vec != 0 || !File.Exists(verify))
                    throw new InvalidOperationException(Localizer.T("FFEDIT vytvořil WORLD, ale jeho kontrolní rozbalení selhalo. ExitCode=") + vec + "\r\n" + ShortLog(verifyLog));
                string vt = ReadUnicodeOrAnsi(verify);
                if (vt.IndexOf("Tr_Worldfile", StringComparison.OrdinalIgnoreCase) < 0)
                    throw new InvalidOperationException(Localizer.T("FFEDIT kontrola WORLD selhala: rozbalený soubor neobsahuje Tr_Worldfile."));
                File.Copy(output, destination, true);
            }
            finally { try { Directory.Delete(work, true); } catch { } }
        }

        public static void CompressShapeInPlace(string shapePath, string ffedit)
        {
            string root, rel;
            string work = MakeWorkFolder(ffedit, out root, out rel);
            try
            {
                string input = Path.Combine(work, "input.s");
                string output = Path.Combine(work, "output.s");
                string verify = Path.Combine(work, "verify.s");
                File.Copy(shapePath, input, true);
                string log;
                int ec = Run(ffedit, root, Rel(rel,"input.s") + " /c /o:" + Rel(rel,"output.s"), out log);
                if (ec != 0 || !File.Exists(output))
                    throw new InvalidOperationException("FFEDIT nezkomprimoval Shape. ExitCode=" + ec + "\r\n" + ShortLog(log));

                string verifyLog;
                int vec = Run(ffedit, root, Rel(rel,"output.s") + " /u /o:" + Rel(rel,"verify.s"), out verifyLog);
                if (vec != 0 || !File.Exists(verify))
                    throw new InvalidOperationException(Localizer.T("Kontrola komprimovaného Shape selhala. ExitCode=") + vec + "\r\n" + ShortLog(verifyLog));
                string vt = ReadUnicodeOrAnsi(verify);
                if (vt.IndexOf("shape", StringComparison.OrdinalIgnoreCase) < 0 || vt.IndexOf("SIMISA", StringComparison.OrdinalIgnoreCase) < 0)
                    throw new InvalidOperationException(Localizer.T("Kontrola komprimovaného Shape selhala: rozbalený výstup nemá platnou SIMIS Shape hlavičku."));
                File.Copy(output, shapePath, true);
            }
            finally { try { Directory.Delete(work, true); } catch { } }
        }

        public static string ReadUnicodeOrAnsi(string path)
        {
            byte[] b = File.ReadAllBytes(path);
            if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE) return Encoding.Unicode.GetString(b, 2, b.Length - 2);
            if (b.Length >= 2 && b[0] == 0xFE && b[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(b, 2, b.Length - 2);
            return Encoding.Default.GetString(b);
        }

        public static void WriteUnicode(string path, string text)
        {
            using (StreamWriter w = new StreamWriter(path, false, Encoding.Unicode)) w.Write(text);
        }
    }

    public static class WorldScanner
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static WorldTextResult ReadWorld(string path, string ffedit)
        {
            WorldTextResult r = new WorldTextResult();
            try
            {
                string text = FfeditBridge.ReadUnicodeOrAnsi(path);
                if (text.IndexOf("Dyntrack", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("Tr_Worldfile", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    r.Text = text; return r;
                }
                if (!string.IsNullOrEmpty(ffedit) && File.Exists(ffedit))
                {
                    r.Text = FfeditBridge.UncompressToText(path, ffedit); r.UsedFfedit = true; return r;
                }
                r.Error = Localizer.T("Soubor není čitelný jako textový WORLD a FFEDIT není nastaven.");
            }
            catch (Exception ex) { r.Error = ex.Message; }
            return r;
        }

        public static List<DynTrackRecord> ScanRoute(string routePath, string ffedit, Action<int,int,string> progress)
        {
            string world = Path.Combine(routePath, "WORLD");
            if (!Directory.Exists(world)) throw new DirectoryNotFoundException(Localizer.T("Nenalezena složka WORLD: ") + world);
            string[] files = Directory.GetFiles(world, "*.w");
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            List<DynTrackRecord> all = new List<DynTrackRecord>();
            for (int i = 0; i < files.Length; i++)
            {
                if (progress != null) progress(i + 1, files.Length, Path.GetFileName(files[i]));
                WorldTextResult wr = ReadWorld(files[i], ffedit);
                if (string.IsNullOrEmpty(wr.Text)) continue;
                List<DynTrackRecord> found = ParseDyntracks(wr.Text, files[i]);
                found.AddRange(ParseConvertedTrackObjs(wr.Text, files[i]));
                foreach (DynTrackRecord d in found) d.NeedsFfedit = wr.UsedFfedit;
                all.AddRange(found);
            }
            return all;
        }

        // Stejný parser jako ScanRoute, ale jednotlivé WORLD soubory se čtou/parsuji paralelně.
        // Výsledky se nakonec složí podle původně seřazeného seznamu WORLD souborů,
        // takže pořadí kolejí v UI zůstává shodné se starým jednovláknovým načítáním.
        public static List<DynTrackRecord> ScanRouteParallel(string routePath, string ffedit, WorldScanProgress progress, int maxDegreeOfParallelism)
        {
            string world = Path.Combine(routePath, "WORLD");
            if (!Directory.Exists(world)) throw new DirectoryNotFoundException(Localizer.T("Nenalezena složka WORLD: ") + world);
            string[] files = Directory.GetFiles(world, "*.w");
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);

            if (progress != null)
            {
                progress.Total = files.Length;
                progress.Completed = 0;
                progress.CurrentName = "";
            }

            List<DynTrackRecord>[] perFile = new List<DynTrackRecord>[files.Length];
            ParallelOptions options = new ParallelOptions();
            options.MaxDegreeOfParallelism = Math.Max(1, maxDegreeOfParallelism);

            Parallel.For(0, files.Length, options, delegate(int i)
            {
                string file = files[i];
                try
                {
                    WorldTextResult wr = ReadWorld(file, ffedit);
                    List<DynTrackRecord> found = new List<DynTrackRecord>();
                    if (!string.IsNullOrEmpty(wr.Text))
                    {
                        found = ParseDyntracks(wr.Text, file);
                        found.AddRange(ParseConvertedTrackObjs(wr.Text, file));
                        foreach (DynTrackRecord d in found) d.NeedsFfedit = wr.UsedFfedit;
                    }
                    perFile[i] = found;
                }
                finally
                {
                    if (progress != null)
                    {
                        progress.CurrentName = Path.GetFileName(file);
                        Interlocked.Increment(ref progress.Completed);
                    }
                }
            });

            List<DynTrackRecord> all = new List<DynTrackRecord>();
            for (int i = 0; i < perFile.Length; i++)
                if (perFile[i] != null) all.AddRange(perFile[i]);
            return all;
        }

        public static List<DynTrackRecord> ParseDyntracks(string text, string path)
        {
            List<DynTrackRecord> list = new List<DynTrackRecord>();
            int pos = 0;
            while (pos < text.Length)
            {
                int k = IndexOfWord(text, "Dyntrack", pos);
                if (k < 0) break;
                int open = text.IndexOf('(', k + 8);
                if (open < 0) break;
                int close = FindMatchingParen(text, open);
                if (close < 0) break;
                string block = text.Substring(k, close - k + 1);
                try
                {
                    DynTrackRecord d = ParseBlock(block);
                    d.WorldPath = path; d.WorldName = Path.GetFileName(path); d.BlockStart = k; d.BlockLength = close - k + 1; d.OriginalBlock = block;
                    list.Add(d);
                }
                catch (Exception ex)
                {
                    DynTrackRecord d = new DynTrackRecord(); d.WorldPath = path; d.WorldName = Path.GetFileName(path); d.BlockStart = k; d.BlockLength = close - k + 1; d.OriginalBlock = block; d.ScanError = ex.Message; list.Add(d);
                }
                pos = close + 1;
            }
            return list;
        }

        public static List<DynTrackRecord> ParseConvertedTrackObjs(string text, string path)
        {
            List<DynTrackRecord> list = new List<DynTrackRecord>();
            int pos = 0;
            while (pos < text.Length)
            {
                int k = IndexOfWord(text, "TrackObj", pos);
                if (k < 0) break;
                int open = text.IndexOf('(', k + 8);
                if (open < 0) break;
                int close = FindMatchingParen(text, open);
                if (close < 0) break;
                string block = text.Substring(k, close-k+1);
                string fileName = ReadQuotedField(block, "FileName");
                string baseName = Path.GetFileName((fileName ?? "").Replace('/','\\'));
                bool converted = !string.IsNullOrEmpty(baseName) &&
                    (baseName.StartsWith("DynaTrax-",StringComparison.OrdinalIgnoreCase) || baseName.StartsWith("DTC_",StringComparison.OrdinalIgnoreCase));
                if (converted)
                {
                    try
                    {
                        DynTrackRecord d=ParseBlock(block); d.IsConverted=true; d.ShapeFileName=fileName;
                        d.GeometrySource=Localizer.T("čeká na TDB + route tsection.dat");
                        d.WorldPath=path; d.WorldName=Path.GetFileName(path); d.BlockStart=k; d.BlockLength=close-k+1; d.OriginalBlock=block;
                        list.Add(d);
                    }
                    catch(Exception ex)
                    {
                        DynTrackRecord d=new DynTrackRecord(); d.IsConverted=true; d.ShapeFileName=fileName; d.WorldPath=path; d.WorldName=Path.GetFileName(path); d.BlockStart=k; d.BlockLength=close-k+1; d.OriginalBlock=block; d.ScanError=ex.Message; list.Add(d);
                    }
                }
                pos=close+1;
            }
            return list;
        }

        static string ReadQuotedField(string block,string name)
        {
            Match m=Regex.Match(block,Regex.Escape(name)+@"\s*\(\s*""((?:\\.|[^""])*)""",RegexOptions.IgnoreCase);
            return m.Success ? UnescapeStfQuotedString(m.Groups[1].Value) : "";
        }

        public static string UnescapeStfQuotedString(string value)
        {
            if(string.IsNullOrEmpty(value))return value??"";
            StringBuilder b=new StringBuilder();
            for(int i=0;i<value.Length;i++)
            {
                char c=value[i];
                if(c=='\\' && i+1<value.Length)
                {
                    char n=value[i+1];
                    if(n=='\\' || n=='"'){b.Append(n);i++;continue;}
                }
                b.Append(c);
            }
            return b.ToString();
        }

        public static int FindWordPosition(string s, string word, int start) { return IndexOfWord(s, word, start); }
        public static int FindBlockClose(string s, int open) { return FindMatchingParen(s, open); }

        private static int IndexOfWord(string s, string word, int start)
        {
            int p = start;
            while (true)
            {
                p = s.IndexOf(word, p, StringComparison.OrdinalIgnoreCase);
                if (p < 0) return -1;
                bool before = p == 0 || !char.IsLetterOrDigit(s[p - 1]);
                int e = p + word.Length;
                bool after = e >= s.Length || !char.IsLetterOrDigit(s[e]);
                if (before && after) return p;
                p = e;
            }
        }

        private static int FindMatchingParen(string s, int open)
        {
            int depth = 0; bool quote = false;
            for (int i = open; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '"' && (i == 0 || s[i - 1] != '\\')) quote = !quote;
                if (quote) continue;
                if (c == '(') depth++;
                else if (c == ')') { depth--; if (depth == 0) return i; }
            }
            return -1;
        }

        private static uint U(string block, string name, uint def)
        {
            Match m = Regex.Match(block, Regex.Escape(name) + @"\s*\(\s*(\d+)", RegexOptions.IgnoreCase);
            uint v; return m.Success && uint.TryParse(m.Groups[1].Value, NumberStyles.Integer, Inv, out v) ? v : def;
        }
        private static int I(string block, string name, int def)
        {
            Match m = Regex.Match(block, Regex.Escape(name) + @"\s*\(\s*(-?\d+)", RegexOptions.IgnoreCase);
            int v; return m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.Integer, Inv, out v) ? v : def;
        }
        private static float F(string v, float def)
        {
            float x; return float.TryParse(v, NumberStyles.Float, Inv, out x) ? x : def;
        }

        private static DynTrackRecord ParseBlock(string block)
        {
            DynTrackRecord d = new DynTrackRecord();
            d.UiD = U(block, "UiD", 0);
            d.SectionIdx = U(block, "SectionIdx", 0);
            d.Elevation = F(RegexMatch1(block, @"Elevation\s*\(\s*([-+0-9.eE]+)"), 0);
            d.CollideFlags = U(block, "CollideFlags", 535);
            d.StaticFlags = RegexMatch1(block, @"StaticFlags\s*\(\s*([^\)]+)").Trim();
            if (string.IsNullOrEmpty(d.StaticFlags)) d.StaticFlags = "00200180";
            d.VDbId = U(block, "VDbId", 4294967294U);
            d.StaticDetailLevel = I(block, "StaticDetailLevel", -1);
            Match jn = Regex.Match(block, @"JNodePosn\s*\([^\)]*\)", RegexOptions.IgnoreCase); if (jn.Success) d.JNodePosnLine = jn.Value;
            Match pm = Regex.Match(block, @"Position\s*\(\s*([-+0-9.eE]+)\s+([-+0-9.eE]+)\s+([-+0-9.eE]+)\s*\)", RegexOptions.IgnoreCase);
            if (pm.Success) { d.PosX=F(pm.Groups[1].Value,0); d.PosY=F(pm.Groups[2].Value,0); d.PosZ=F(pm.Groups[3].Value,0); }
            Match qm = Regex.Match(block, @"QDirection\s*\(\s*([-+0-9.eE]+)\s+([-+0-9.eE]+)\s+([-+0-9.eE]+)\s+([-+0-9.eE]+)\s*\)", RegexOptions.IgnoreCase);
            if (qm.Success) { d.QX=F(qm.Groups[1].Value,0); d.QY=F(qm.Groups[2].Value,0); d.QZ=F(qm.Groups[3].Value,0); d.QW=F(qm.Groups[4].Value,1); } else d.QW=1;

            Regex sr = new Regex(@"SectionCurve\s*\(\s*(-?\d+)\s*\)\s*(\d+)\s+([-+0-9.eE]+)\s+([-+0-9.eE]+)", RegexOptions.IgnoreCase);
            foreach (Match m in sr.Matches(block))
            {
                DynSection s = new DynSection();
                s.Type = int.Parse(m.Groups[1].Value, Inv);
                s.SectionIndex = uint.Parse(m.Groups[2].Value, Inv);
                s.A = F(m.Groups[3].Value, 0); s.Radius = F(m.Groups[4].Value, 0);
                d.Sections.Add(s);
                if (d.Sections.Count == 5) break;
            }
            while (d.Sections.Count < 5) d.Sections.Add(new DynSection { Type=0, SectionIndex=4294967295U, A=0, Radius=0 });
            return d;
        }

        private static string RegexMatch1(string s, string pattern)
        {
            Match m = Regex.Match(s, pattern, RegexOptions.IgnoreCase); return m.Success ? m.Groups[1].Value : "";
        }

        public static List<PathSample> BuildPath(DynTrackRecord d, double maxAngleRad)
        {
            return BuildPath(d, maxAngleRad, double.PositiveInfinity);
        }

        // DynaTrax uses the profile tessellation angle as a target subdivision and
        // rounds the angular segment count to the nearest whole number.  Using Ceiling
        // adds one extra ring whenever the source angle is only fractionally above an
        // exact multiple (e.g. 18.01 -> 19), which multiplies across every profile layer.
        // Keep the original BuildPath for previews/diagnostics; Shape generation calls
        // this DynaTrax-compatible variant.
        public static List<PathSample> BuildPathDynaTrax(DynTrackRecord d, double maxAngleRad)
        {
            return BuildPathDynaTrax(d, maxAngleRad, false);
        }

        // DynaTrax uses a slightly different integer subdivision rule in degraded
        // (middle/far) LODs. Exact same-track comparison shows q100 using nearest
        // rounding, while q<100 drops the fractional remainder. This prevents one
        // extra longitudinal strip in the 800 m LOD.
        public static List<PathSample> BuildPathDynaTrax(DynTrackRecord d, double maxAngleRad, bool degradedLod)
        {
            return BuildPathDynaTrax(d, maxAngleRad, double.NaN, double.NaN, degradedLod);
        }

        // Original DynaTrax profiles define three subdivision controls together:
        //   minSegAngle, minSegLength and maxSegLength.
        // Binary DPP stores these on a primitive as tags 37, 35 and 36 respectively.
        // The angular rule gives the preferred number of curve slices; the length
        // limits clamp that number so tight-radius curves are not over-tessellated
        // into very short strips, while very long strips are still split when needed.
        public static List<PathSample> BuildPathDynaTrax(DynTrackRecord d, double maxAngleRad, double minSegLength, double maxSegLength, bool degradedLod)
        {
            if (maxAngleRad <= 0) maxAngleRad = Math.PI / 180.0;
            bool hasMinLen = !double.IsNaN(minSegLength) && !double.IsInfinity(minSegLength) && minSegLength > 0.0001;
            bool hasMaxLen = !double.IsNaN(maxSegLength) && !double.IsInfinity(maxSegLength) && maxSegLength > 0.0001;
            if (hasMinLen && hasMaxLen && maxSegLength < minSegLength)
            {
                double t=minSegLength; minSegLength=maxSegLength; maxSegLength=t;
            }

            List<PathSample> samples = new List<PathSample>();
            double offX=0, offZ=0, offRot=0, dist=0;
            samples.Add(new PathSample { X=0, Z=0, Heading=0, Distance=0 });
            foreach (DynSection sec in d.Sections)
            {
                if (!sec.Active) continue;
                if (sec.Type == 0)
                {
                    double len = sec.A;
                    double absLen = Math.Abs(len);
                    int steps = 1;
                    // DynaTrax maxSegLength also limits long straight strips. Equal
                    // subdivision avoids a tiny remainder segment at the end.
                    if (hasMaxLen && absLen > maxSegLength + 1e-9)
                        steps = Math.Max(1, (int)Math.Ceiling(absLen / maxSegLength - 1e-12));

                    double startX=offX, startZ=offZ;
                    for(int i=1;i<=steps;i++)
                    {
                        double part = len * i / steps;
                        Vec2 step = RotateAroundRadius(0, part, offRot, 0);
                        double nx=startX+step.X, nz=startZ+step.Z;
                        double px=samples[samples.Count-1].X, pz=samples[samples.Count-1].Z;
                        dist += Math.Sqrt((nx-px)*(nx-px)+(nz-pz)*(nz-pz));
                        samples.Add(new PathSample { X=nx, Z=nz, Heading=offRot, Distance=dist });
                    }
                    Vec2 full = RotateAroundRadius(0, len, offRot, 0);
                    offX = startX + full.X; offZ = startZ + full.Z;
                }
                else if (sec.Type == 1 && Math.Abs(sec.A) > 1e-8 && sec.Radius > 0)
                {
                    double angle = -sec.A;
                    double absAngle = Math.Abs(angle);
                    double arcLength = absAngle * sec.Radius;
                    double direction = angle > 0 ? -1.0 : 1.0;

                    double rawSteps = absAngle / maxAngleRad;
                    int steps = degradedLod
                        ? Math.Max(1, (int)Math.Floor(rawSteps + 1e-9))
                        : Math.Max(1, (int)Math.Floor(rawSteps + 0.5));

                    // minSegLength is a lower bound for one generated strip.  This is
                    // the key DynaTrax behaviour on sharp curves: a small radius must
                    // not create dozens of strips shorter than the profile allows.
                    if (hasMinLen)
                    {
                        int maxStepsByLength = Math.Max(1, (int)Math.Floor(arcLength / minSegLength + 1e-9));
                        if (steps > maxStepsByLength) steps = maxStepsByLength;
                    }
                    // maxSegLength is the opposite safety bound. It matters mostly on
                    // broad curves and long sections where the angular rule is coarse.
                    if (hasMaxLen)
                    {
                        int minStepsByLength = Math.Max(1, (int)Math.Ceiling(arcLength / maxSegLength - 1e-12));
                        if (steps < minStepsByLength) steps = minStepsByLength;
                    }

                    double prevX=offX, prevZ=offZ;
                    for (int i=1; i<=steps; i++)
                    {
                        double a = angle * i / steps;
                        Vec2 local = RotateAroundRadius(0, 0, a, sec.Radius * direction);
                        Vec2 rot = RotateAroundRadius(local.X, local.Z, offRot, 0);
                        double nx = offX + rot.X, nz = offZ + rot.Z;
                        dist += Math.Sqrt((nx-prevX)*(nx-prevX) + (nz-prevZ)*(nz-prevZ));
                        samples.Add(new PathSample { X=nx, Z=nz, Heading=offRot+a, Distance=dist });
                        prevX=nx; prevZ=nz;
                    }
                    Vec2 endpoint = RotateAroundRadius(0, 0, angle, sec.Radius * direction);
                    endpoint = RotateAroundRadius(endpoint.X, endpoint.Z, offRot, 0);
                    offX += endpoint.X; offZ += endpoint.Z; offRot += angle;
                }
            }
            return samples;
        }

        // ---------------------------------------------------------------------------
        // DynaTrax 0.52 (staré textové .profile) - přepis generateCurve/generateStraight.
        // Výpočty záměrně používají float a VB zaokrouhlování (Math.Round = na sudou),
        // aby počty dílů vycházely stejně jako v originále.
        //
        // Oblouk (úhel ve stupních, délka oblouku L):
        //   n = floor(úhel / minSegAngle), min 1
        //   dokud L/n > maxSegLength: n++
        //   dokud L/n < minSegLength a n > 1: n--
        //   n = round(n / degrade)
        //   LOD0: n < 3 a L/3 > minSegLength => n = 3;  další LOD: n < 2 a L/2 > minSegLength => n = 2
        //   LOD0: dokud úhel/n > maxSegAngle: n++
        // Přímá: n = floor(délka / maxSegLength / degrade), min 1
        // Podélná délka pro texturu = začátek úseku + (L/n)*i; u oblouku je začátek
        // zaokrouhlen na celé metry (DynaTrax předává tlen jako int).
        // Každý úsek je v DynaTraxu samostatná síť - na styku se pásy nespojují.
        // ---------------------------------------------------------------------------
        public static List<PathSample> BuildPathDynaTrax052(DynTrackRecord d, LegacySegOptions o, int degrade, bool lod0)
        {
            if (o == null) o = new LegacySegOptions();
            if (degrade < 1) degrade = 1;
            float minSegAngle = (float)o.MinSegAngleDeg, maxSegAngle = (float)o.MaxSegAngleDeg;
            float minSegLength = (float)o.MinSegLength, maxSegLength = (float)o.MaxSegLength;
            if (minSegAngle <= 0f) minSegAngle = 1f;
            if (maxSegLength <= 0f) maxSegLength = 20f;

            List<PathSample> samples = new List<PathSample>();
            double offX=0, offZ=0, offRot=0;
            float tlen = 0f;
            bool first = true;
            foreach (DynSection sec in d.Sections)
            {
                if (!sec.Active) continue;
                if (sec.Type == 0)
                {
                    float length = (float)Math.Abs(sec.A);
                    if (length <= 0f) continue;
                    int n = (int)Math.Floor((double)(length / maxSegLength) / (double)degrade);
                    if (n < 1) n = 1;
                    float seg = length / (float)n;
                    double len = sec.A;
                    AddSection052(samples, ref first, tlen, offX, offZ, offRot, n, seg, delegate(int i, out double x, out double z, out double h)
                    {
                        Vec2 step = RotateAroundRadius(0, len * i / n, offRot, 0);
                        x = offX + step.X; z = offZ + step.Z; h = offRot;
                    });
                    Vec2 full = RotateAroundRadius(0, len, offRot, 0);
                    offX += full.X; offZ += full.Z;
                    tlen += length;
                }
                else if (sec.Type == 1 && Math.Abs(sec.A) > 1e-8 && sec.Radius > 0)
                {
                    double angle = -sec.A;
                    float radius = (float)sec.Radius;
                    float angleDeg = (float)((double)((float)Math.Abs(sec.A) * 180f) / 3.1415927);
                    float L = (float)Math.Abs((double)(radius * 2f) * Math.PI / 360.0 * (double)angleDeg);
                    int n = (int)Math.Round(Math.Abs(Math.Floor((double)(angleDeg / minSegAngle))));
                    if (n < 1) n = 1;
                    float seg;
                    for (seg = L / (float)n; seg > maxSegLength; seg = L / (float)n) n++;
                    while (seg < minSegLength && n > 1) { n--; seg = L / (float)n; }
                    n = (int)Math.Round((double)n / (double)degrade);
                    if (lod0 && n < 3 && L / 3f > minSegLength) n = 3;
                    if (!lod0 && n < 2 && L / 2f > minSegLength) n = 2;
                    if (lod0) while (n > 0 && angleDeg / (float)n > maxSegAngle) n++;
                    if (n < 1) n = 1;
                    seg = L / (float)n;

                    double direction = angle > 0 ? -1.0 : 1.0;
                    double r = sec.Radius;
                    AddSection052(samples, ref first, (float)(int)Math.Round(tlen), offX, offZ, offRot, n, seg, delegate(int i, out double x, out double z, out double h)
                    {
                        double a = angle * i / n;
                        Vec2 local = RotateAroundRadius(0, 0, a, r * direction);
                        Vec2 rot = RotateAroundRadius(local.X, local.Z, offRot, 0);
                        x = offX + rot.X; z = offZ + rot.Z; h = offRot + a;
                    });
                    Vec2 endpoint = RotateAroundRadius(0, 0, angle, r * direction);
                    endpoint = RotateAroundRadius(endpoint.X, endpoint.Z, offRot, 0);
                    offX += endpoint.X; offZ += endpoint.Z; offRot += angle;
                    tlen += radius * (float)Math.Abs(sec.A);
                }
            }
            if (samples.Count == 0) samples.Add(new PathSample { X=0, Z=0, Heading=0, Distance=0 });
            return samples;
        }

        private delegate void Ring052(int i, out double x, out double z, out double heading);

        private static void AddSection052(List<PathSample> samples, ref bool first, float startLen, double offX, double offZ, double offRot, int n, float seg, Ring052 ring)
        {
            for (int i = 0; i <= n; i++)
            {
                double x, z, h; ring(i, out x, out z, out h);
                double dist = (double)(seg * (float)i) + startLen;
                if (i == 0 && !first)
                {
                    // Styk úseků: pokud DynaTrax začíná nový úsek se stejnou délkou,
                    // stačí sdílený řez; jinak (zaokrouhlený tlen oblouku) přidáme
                    // samostatný řez bez spojení s předchozím úsekem.
                    PathSample last = samples[samples.Count - 1];
                    if (Math.Abs(last.Distance - dist) < 1e-6) continue;
                    samples.Add(new PathSample { X=x, Z=z, Heading=h, Distance=dist, BreakBefore=true });
                    continue;
                }
                samples.Add(new PathSample { X=x, Z=z, Heading=h, Distance=dist });
            }
            first = false;
        }

        // DynaTrax 0.52 přičítá k vzdálenosti LOD0 polovinu délky každého úseku
        // (zaokrouhleno na celé metry po každém úseku).
        public static float LegacyLod0Distance052(DynTrackRecord d, float baseDistance)
        {
            int dist = (int)Math.Round(baseDistance);
            foreach (DynSection sec in d.Sections)
            {
                if (!sec.Active) continue;
                if (sec.Type == 0)
                {
                    float length = (float)Math.Abs(sec.A);
                    dist = (int)Math.Round((float)dist + length / 2f);
                }
                else if (sec.Type == 1 && Math.Abs(sec.A) > 1e-8 && sec.Radius > 0)
                {
                    float angleDeg = (float)((double)((float)Math.Abs(sec.A) * 180f) / 3.1415927);
                    float L = (float)Math.Abs((double)((float)sec.Radius * 2f) * Math.PI / 360.0 * (double)angleDeg);
                    dist = (int)Math.Round((float)dist + L / 2f);
                }
            }
            return dist;
        }

        public static List<PathSample> BuildPath(DynTrackRecord d, double maxAngleRad, double maxChordMeters)
        {
            if (maxAngleRad <= 0) maxAngleRad = Math.PI / 180.0;
            if (maxChordMeters <= 0) maxChordMeters = double.PositiveInfinity;
            List<PathSample> samples = new List<PathSample>();
            double offX=0, offZ=0, offRot=0, dist=0;
            samples.Add(new PathSample { X=0, Z=0, Heading=0, Distance=0 });
            foreach (DynSection sec in d.Sections)
            {
                if (!sec.Active) continue;
                if (sec.Type == 0)
                {
                    double len = sec.A;
                    Vec2 step = RotateAroundRadius(0, len, offRot, 0);
                    offX += step.X; offZ += step.Z; dist += Math.Abs(len);
                    samples.Add(new PathSample { X=offX, Z=offZ, Heading=offRot, Distance=dist });
                }
                else if (sec.Type == 1 && Math.Abs(sec.A) > 1e-8 && sec.Radius > 0)
                {
                    // DynTrack a pevný TrackObj používají po převodu stejný WORLD QDirection,
                    // ale lokální geometrie Shape má proti procedurálnímu DynTracku opačnou
                    // konvenci znaménka oblouku. Rovné díly proto zůstávají beze změny,
                    // zatímco pro Shape musíme efektivní úhel oblouku obrátit.
                    // Důležité: obrací se současně poloha i Heading; pouhé přehození radiusu
                    // by sice změnilo stranu oblouku, ale průřez koleje by se natáčel špatně.
                    double angle = -sec.A;
                    double direction = angle > 0 ? -1.0 : 1.0;
                    int stepsByAngle = Math.Max(1, (int)Math.Ceiling(Math.Abs(angle) / maxAngleRad));
                    double arcLength = Math.Abs(angle) * sec.Radius;
                    int stepsByChord = double.IsInfinity(maxChordMeters) ? 1 : Math.Max(1, (int)Math.Ceiling(arcLength / maxChordMeters));
                    int steps = Math.Max(stepsByAngle, stepsByChord);
                    double prevX=offX, prevZ=offZ;
                    for (int i=1; i<=steps; i++)
                    {
                        double a = angle * i / steps;
                        Vec2 local = RotateAroundRadius(0, 0, a, sec.Radius * direction);
                        Vec2 rot = RotateAroundRadius(local.X, local.Z, offRot, 0);
                        double nx = offX + rot.X, nz = offZ + rot.Z;
                        dist += Math.Sqrt((nx-prevX)*(nx-prevX) + (nz-prevZ)*(nz-prevZ));
                        samples.Add(new PathSample { X=nx, Z=nz, Heading=offRot+a, Distance=dist });
                        prevX=nx; prevZ=nz;
                    }
                    Vec2 endpoint = RotateAroundRadius(0, 0, angle, sec.Radius * direction);
                    endpoint = RotateAroundRadius(endpoint.X, endpoint.Z, offRot, 0);
                    offX += endpoint.X; offZ += endpoint.Z; offRot += angle;
                }
            }
            return samples;
        }

        private static Vec2 RotateAroundRadius(double x, double z, double angle, double radius)
        {
            x -= radius;
            double nz = z * Math.Cos(-angle) - x * Math.Sin(-angle);
            double nx = z * Math.Sin(-angle) + x * Math.Cos(-angle);
            return new Vec2(nx + radius, nz);
        }

        // MSTS STF quoted strings use backslash escaping. A physical Windows path
        // must therefore be serialized with doubled backslashes in the WORLD text,
        // e.g. "..\\..\\routes\\Route\\shapes\\DynaTrax-1.s".
        // TSRE5 is tolerant of single backslashes, but OpenRails parses the quoted
        // STF string strictly and can otherwise resolve a corrupted/non-existent path.
        public static string EscapeStfQuotedString(string value)
        {
            if (value == null) return "";
            return value.Replace("\\", "\\\\").Replace("\"", "\\\"");
        }

        public static string MakeTrackObjBlock(DynTrackRecord d, string worldShapeReference)
        {
            // Nejspolehlivější je zachovat původní WORLD blok a změnit jen to,
            // co DynaTrax skutečně mění. Tím se neztratí případné rozšířené
            // položky TSRE/ORCZ ani jejich pořadí (např. StaticDetailLevel před UiD).
            if (!string.IsNullOrEmpty(d.OriginalBlock))
            {
                string block = d.OriginalBlock;
                int dyn = IndexOfWord(block, "Dyntrack", 0);
                if (dyn >= 0)
                    block = block.Remove(dyn, "Dyntrack".Length).Insert(dyn, "TrackObj");

                // TrackSections do TrackObj nepatří.
                int ts = IndexOfWord(block, "TrackSections", 0);
                if (ts >= 0)
                {
                    int open = block.IndexOf('(', ts + "TrackSections".Length);
                    int close = open < 0 ? -1 : FindMatchingParen(block, open);
                    if (close >= 0)
                    {
                        int rs = ts;
                        while (rs > 0 && block[rs-1] != '\r' && block[rs-1] != '\n' &&
                               (block[rs-1] == ' ' || block[rs-1] == '\t')) rs--;
                        int re = close + 1;
                        while (re < block.Length && (block[re] == ' ' || block[re] == '\t')) re++;
                        if (re < block.Length && block[re] == '\r') { re++; if (re < block.Length && block[re] == '\n') re++; }
                        else if (re < block.Length && block[re] == '\n') re++;
                        block = block.Remove(rs, re - rs);
                    }
                }

                int sf = IndexOfWord(block, "StaticFlags", 0);
                if (sf >= 0)
                {
                    int open = block.IndexOf('(', sf + "StaticFlags".Length);
                    int close = open < 0 ? -1 : FindMatchingParen(block, open);
                    if (close > open)
                        block = block.Remove(open + 1, close - open - 1).Insert(open + 1, " 00200180 ");
                }

                // FileName má být hned za CollideFlags, stejně jako v reálném
                // DynaTrax TrackObj. Route-local cesta je vždy v uvozovkách.
                int cf = IndexOfWord(block, "CollideFlags", 0);
                if (cf >= 0)
                {
                    int open = block.IndexOf('(', cf + "CollideFlags".Length);
                    int close = open < 0 ? -1 : FindMatchingParen(block, open);
                    if (close >= 0)
                    {
                        string nl = block.IndexOf("\r\n", StringComparison.Ordinal) >= 0 ? "\r\n" : "\n";
                        int ls = cf;
                        while (ls > 0 && block[ls-1] != '\r' && block[ls-1] != '\n') ls--;
                        string indent = block.Substring(ls, cf - ls);
                        string fn = nl + indent + "FileName ( \"" + EscapeStfQuotedString(worldShapeReference) + "\" )";
                        block = block.Insert(close + 1, fn);
                    }
                }
                return block;
            }

            // Fallback pro nestandardní záznam bez uchovaného původního bloku.
            StringBuilder b = new StringBuilder();
            b.AppendLine("TrackObj (");
            b.AppendLine("\tUiD ( " + d.UiD.ToString(Inv) + " )");
            b.AppendLine("\tSectionIdx ( " + d.SectionIdx.ToString(Inv) + " )");
            b.AppendLine("\tElevation ( " + d.Elevation.ToString("R", Inv) + " )");
            if (!string.IsNullOrEmpty(d.JNodePosnLine)) b.AppendLine("\t" + d.JNodePosnLine.Trim());
            b.AppendLine("\tCollideFlags ( " + d.CollideFlags.ToString(Inv) + " )");
            b.AppendLine("\tFileName ( \"" + EscapeStfQuotedString(worldShapeReference) + "\" )");
            b.AppendLine("\tStaticFlags ( 00200180 )");
            b.AppendLine(string.Format(Inv, "\tPosition ( {0:R} {1:R} {2:R} )", d.PosX,d.PosY,d.PosZ));
            b.AppendLine(string.Format(Inv, "\tQDirection ( {0:R} {1:R} {2:R} {3:R} )", d.QX,d.QY,d.QZ,d.QW));
            b.AppendLine("\tVDbId ( " + d.VDbId.ToString(Inv) + " )");
            if (d.StaticDetailLevel >= 0) b.AppendLine("\tStaticDetailLevel ( " + d.StaticDetailLevel.ToString(Inv) + " )");
            b.Append(")");
            return b.ToString();
        }

        public static string MakeDyntrackBlock(DynTrackRecord d)
        {
            if (d == null) throw new ArgumentNullException("d");
            List<DynSection> active = new List<DynSection>();
            foreach (DynSection s in d.Sections) if (s != null && s.Active) active.Add(s);
            if (active.Count == 0) throw new InvalidOperationException(Localizer.T("Nelze vytvořit Dyntrack bez rekonstruovaných TrackSections."));
            if (active.Count > 5) throw new InvalidOperationException(string.Format(Inv, Localizer.T("Dyntrack UID {0} má {1} aktivních TrackSections; MSTS Dyntrack podporuje nejvýše 5."), d.UiD, active.Count));

            // Canonical MSTS Dyntrack has five fixed slots: straight, curve, straight,
            // curve, straight. TDB reconstruction gives us only the active sequence,
            // so place each section back into the next compatible slot and leave the
            // remaining slots inactive with section index 4294967295.
            int[] slotTypes = new int[] { 0, 1, 0, 1, 0 };
            List<DynSection> slots = new List<DynSection>();
            for (int si=0;si<5;si++) slots.Add(new DynSection { Type=slotTypes[si], SectionIndex=4294967295U, A=0, Radius=0 });
            int cursor=0;
            foreach(DynSection src in active)
            {
                while(cursor<5 && slotTypes[cursor]!=src.Type)cursor++;
                if(cursor>=5)throw new InvalidOperationException(string.Format(Inv,"Dyntrack UID {0}: reconstructed TrackSections cannot be mapped to the MSTS 0/1/0/1/0 slot order.",d.UiD));
                slots[cursor]=src;
                cursor++;
            }

            string nl = (!string.IsNullOrEmpty(d.OriginalBlock) && d.OriginalBlock.IndexOf("\r\n", StringComparison.Ordinal) >= 0) ? "\r\n" : "\n";
            string block = d.OriginalBlock ?? "";
            if (!string.IsNullOrEmpty(block))
            {
                int obj = IndexOfWord(block, "TrackObj", 0);
                if (obj >= 0) block = block.Remove(obj, "TrackObj".Length).Insert(obj, "Dyntrack");

                // Remove static Shape reference; Dyntrack geometry is stored in TrackSections.
                Regex fileRx = new Regex(@"^[ \t]*FileName\s*\(\s*""(?:\\.|[^""])*""\s*\)[ \t]*(?:\r?\n)?", RegexOptions.IgnoreCase | RegexOptions.Multiline);
                block = fileRx.Replace(block, "", 1);

                // Remove any stale TrackSections before inserting the reconstructed set.
                int oldTs = IndexOfWord(block, "TrackSections", 0);
                if (oldTs >= 0)
                {
                    int op = block.IndexOf('(', oldTs + "TrackSections".Length);
                    int cl = op < 0 ? -1 : FindMatchingParen(block, op);
                    if (cl >= 0)
                    {
                        int rs = oldTs;
                        while (rs > 0 && block[rs-1] != '\r' && block[rs-1] != '\n' && (block[rs-1] == ' ' || block[rs-1] == '\t')) rs--;
                        int re = cl + 1;
                        while (re < block.Length && (block[re] == ' ' || block[re] == '\t')) re++;
                        if (re < block.Length && block[re] == '\r') { re++; if (re < block.Length && block[re] == '\n') re++; }
                        else if (re < block.Length && block[re] == '\n') re++;
                        block = block.Remove(rs, re-rs);
                    }
                }

                int sf = IndexOfWord(block, "StaticFlags", 0);
                if (sf >= 0)
                {
                    int op = block.IndexOf('(', sf + "StaticFlags".Length);
                    int cl = op < 0 ? -1 : FindMatchingParen(block, op);
                    if (cl > op) block = block.Remove(op+1, cl-op-1).Insert(op+1, " 00100000 ");
                }

                // Preserve the indentation already used by UiD and insert TrackSections directly after it.
                int uid = IndexOfWord(block, "UiD", 0);
                int insertAt = -1;
                string indent = "\t";
                if (uid >= 0)
                {
                    int ls = uid; while (ls > 0 && block[ls-1] != '\r' && block[ls-1] != '\n') ls--;
                    indent = block.Substring(ls, uid-ls);
                    int op = block.IndexOf('(', uid + 3);
                    int cl = op < 0 ? -1 : FindMatchingParen(block, op);
                    if (cl >= 0)
                    {
                        insertAt = cl + 1;
                        while (insertAt < block.Length && (block[insertAt] == ' ' || block[insertAt] == '\t')) insertAt++;
                        if (insertAt < block.Length && block[insertAt] == '\r') { insertAt++; if (insertAt < block.Length && block[insertAt] == '\n') insertAt++; }
                        else if (insertAt < block.Length && block[insertAt] == '\n') insertAt++;
                    }
                }
                if (insertAt < 0)
                {
                    int op = block.IndexOf('(');
                    insertAt = op >= 0 ? op + 1 : 0;
                    indent = "\t";
                }

                StringBuilder ts = new StringBuilder();
                ts.Append(indent).Append("TrackSections (").Append(nl);
                for (int i=0;i<5;i++)
                {
                    DynSection s = slots[i];
                    // Canonical MSTS/DynaTrax WORLD syntax: every SectionCurve is
                    // wrapped in its own TrackSection block. Writing SectionCurve
                    // directly inside TrackSections can make the MSTS/OR STF parser
                    // lose synchronization and ignore following WORLD objects.
                    ts.Append(indent).Append('\t').Append("TrackSection (").Append(nl);
                    ts.Append(indent).Append("\t\t").Append("SectionCurve ( ").Append(s.Type.ToString(Inv)).Append(" ) ")
                      .Append(s.SectionIndex.ToString(Inv)).Append(' ')
                      .Append(s.A.ToString("R", Inv)).Append(' ')
                      .Append(s.Radius.ToString("R", Inv)).Append(nl);
                    ts.Append(indent).Append('\t').Append(")").Append(nl);
                }
                ts.Append(indent).Append(")").Append(nl);
                block = block.Insert(insertAt, ts.ToString());
                return block;
            }

            StringBuilder b = new StringBuilder();
            b.AppendLine("Dyntrack (");
            b.AppendLine("\tUiD ( " + d.UiD.ToString(Inv) + " )");
            b.AppendLine("\tTrackSections (");
            for (int i=0;i<5;i++)
            {
                DynSection s = slots[i];
                b.AppendLine("\t\tTrackSection (");
                b.AppendLine(string.Format(Inv,"\t\t\tSectionCurve ( {0} ) {1} {2:R} {3:R}",s.Type,s.SectionIndex,s.A,s.Radius));
                b.AppendLine("\t\t)");
            }
            b.AppendLine("\t)");
            b.AppendLine("\tSectionIdx ( " + d.SectionIdx.ToString(Inv) + " )");
            b.AppendLine("\tElevation ( " + d.Elevation.ToString("R", Inv) + " )");
            if (!string.IsNullOrEmpty(d.JNodePosnLine)) b.AppendLine("\t" + d.JNodePosnLine.Trim());
            b.AppendLine("\tCollideFlags ( " + d.CollideFlags.ToString(Inv) + " )");
            b.AppendLine("\tStaticFlags ( 00100000 )");
            b.AppendLine(string.Format(Inv,"\tPosition ( {0:R} {1:R} {2:R} )",d.PosX,d.PosY,d.PosZ));
            b.AppendLine(string.Format(Inv,"\tQDirection ( {0:R} {1:R} {2:R} {3:R} )",d.QX,d.QY,d.QZ,d.QW));
            b.AppendLine("\tVDbId ( " + d.VDbId.ToString(Inv) + " )");
            if (d.StaticDetailLevel >= 0) b.AppendLine("\tStaticDetailLevel ( " + d.StaticDetailLevel.ToString(Inv) + " )");
            b.Append(")");
            return b.ToString();
        }

        public static string MakeWorldShapeReference(string routePath, string shapeFileName)
        {
            string clean = Path.GetFullPath(routePath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string routeName = new DirectoryInfo(clean).Name;
            // DynaTrax používá pro route-local SHAPES z WORLD relativní cestu od GLOBAL\SHAPES:
            // ..\..\routes\<route>\shapes\shape.s
            return "..\\..\\routes\\" + routeName + "\\shapes\\" + shapeFileName;
        }

        private static string QuoteIfNeeded(string s)
        {
            if (s.IndexOf(' ') >= 0 || s.IndexOf('(')>=0 || s.IndexOf(')')>=0) return "\"" + s.Replace("\"","\\\"") + "\"";
            return s;
        }
    }

    public static class ConversionEngine
    {
        public static string BackupRoot(string route)
        {
            string d = Path.Combine(route, "DynTrackConverter_Backup"); Directory.CreateDirectory(d); return d;
        }

        public static string CreateBackupFolder(string route)
        {
            string d = Path.Combine(BackupRoot(route), DateTime.Now.ToString("yyyy-MM-dd_HHmmss")); Directory.CreateDirectory(d); return d;
        }

        public static string TrackKey(DynTrackRecord d)
        {
            return Path.GetFullPath(d.WorldPath).ToUpperInvariant() + "|" + d.UiD.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        public static List<string> ReplaceWorldBlocks(string route, IList<DynTrackRecord> selected, Dictionary<string,string> shapeNames, string ffedit, string backupFolder)
        {
            Dictionary<string,List<DynTrackRecord>> byFile = new Dictionary<string,List<DynTrackRecord>>(StringComparer.OrdinalIgnoreCase);
            foreach (DynTrackRecord d in selected)
            {
                List<DynTrackRecord> l;
                if (!byFile.TryGetValue(d.WorldPath, out l)) { l = new List<DynTrackRecord>(); byFile[d.WorldPath] = l; }
                l.Add(d);
            }

            List<string> warnings = new List<string>();
            string bw = Path.Combine(backupFolder, "WORLD");
            string prepared = Path.Combine(backupFolder, "PREPARED_WORLD");
            Directory.CreateDirectory(bw);
            Directory.CreateDirectory(prepared);

            // Nejdřív zálohujeme VŠECHNY dotčené WORLD soubory. Teprve potom připravíme nové verze.
            foreach (string worldPath in byFile.Keys)
                File.Copy(worldPath, Path.Combine(bw, Path.GetFileName(worldPath)), true);

            try
            {
                foreach (KeyValuePair<string,List<DynTrackRecord>> kv in byFile)
                {
                    string worldPath = kv.Key;
                    WorldTextResult wr = WorldScanner.ReadWorld(worldPath, ffedit);
                    if (string.IsNullOrEmpty(wr.Text)) throw new InvalidOperationException(Localizer.T("Nelze načíst WORLD ") + worldPath + ": " + wr.Error);
                    string text = wr.Text;
                    List<DynTrackRecord> fresh = WorldScanner.ParseDyntracks(text, worldPath);
                    Dictionary<uint,DynTrackRecord> map = new Dictionary<uint,DynTrackRecord>();
                    foreach (DynTrackRecord f in fresh) map[f.UiD] = f;
                    List<DynTrackRecord> targets = new List<DynTrackRecord>();
                    foreach (DynTrackRecord old in kv.Value)
                    {
                        DynTrackRecord f;
                        if (!map.TryGetValue(old.UiD, out f)) throw new InvalidOperationException(string.Format(System.Globalization.CultureInfo.InvariantCulture,Localizer.T("UID {0} už ve WORLD není."),old.UiD));
                        targets.Add(f);
                    }
                    // DynaTrax pořadí: nejdřív zůstávají všechny Dyntrack a teprve ZA
                    // posledním Dyntrackem následují převedené TrackObj. Bod vložení proto
                    // zjistíme ještě z původního WORLD, před odstraněním vybraných bloků.
                    // Tr_Watermark je logicky svázán s následujícím objektem, proto se při
                    // přesunu přenese společně s vybraným Dyntrackem.
                    int insertionPointOriginal = FindTrackObjInsertionPoint(text);
                    targets.Sort(delegate(DynTrackRecord a, DynTrackRecord b) { return a.BlockStart.CompareTo(b.BlockStart); });
                    List<WorldReplacement> replacements = new List<WorldReplacement>();
                    foreach (DynTrackRecord d in targets)
                    {
                        string shape = shapeNames[TrackKey(d)];
                        string worldRef = WorldScanner.MakeWorldShapeReference(route, shape);
                        int lineStart = LineStart(text, d.BlockStart);
                        int prefixStart = FindAssociatedWatermarkStart(text, lineStart);
                        string prefix = prefixStart < lineStart ? text.Substring(prefixStart, lineStart - prefixStart) : "";
                        string indent = text.Substring(lineStart, d.BlockStart - lineStart);
                        int removeStart = prefixStart;
                        int removeEnd = ExtendPastLineEnd(text, d.BlockStart + d.BlockLength);
                        string moved = prefix + indent + WorldScanner.MakeTrackObjBlock(d, worldRef) + Environment.NewLine;
                        replacements.Add(new WorldReplacement { Start=removeStart, Length=removeEnd-removeStart, NewBlock=moved });
                    }

                    // Po odstranění vybraných Dyntracků přepočítáme původní bod vložení
                    // o délku odstraněných bloků před ním. Tím zůstane skupina TrackObj přesně
                    // na místě ZA původní sekcí Dyntrack i tehdy, když byly převedeny všechny.
                    int removedBeforeInsertion = 0;
                    foreach (WorldReplacement r in replacements)
                        if (r.Start < insertionPointOriginal)
                            removedBeforeInsertion += Math.Min(r.Length, insertionPointOriginal - r.Start);

                    replacements.Sort(delegate(WorldReplacement a, WorldReplacement b) { return b.Start.CompareTo(a.Start); });
                    foreach (WorldReplacement r in replacements)
                        text = text.Remove(r.Start, r.Length);

                    int insertAt = Math.Max(0, Math.Min(text.Length, insertionPointOriginal - removedBeforeInsertion));
                    List<string> newBlocks = new List<string>();
                    replacements.Sort(delegate(WorldReplacement a, WorldReplacement b) { return a.Start.CompareTo(b.Start); });
                    foreach (WorldReplacement r in replacements) newBlocks.Add(r.NewBlock);
                    string joined = string.Join("", newBlocks.ToArray());
                    text = text.Insert(insertAt, joined);

                    string outFile = Path.Combine(prepared, Path.GetFileName(worldPath));
                    if (wr.UsedFfedit)
                    {
                        try
                        {
                            FfeditBridge.CompressTextToFile(text, outFile, ffedit);
                        }
                        catch (Exception ex)
                        {
                            // Komprese nesmí zablokovat samotný bezpečný převod. MSTS/OR umí
                            // načíst i Unicode WORLD; uživatel dostane přesnou diagnostiku FFEDITu.
                            FfeditBridge.WriteUnicode(outFile, text);
                            warnings.Add(string.Format(System.Globalization.CultureInfo.InvariantCulture,Localizer.T("WORLD {0} byl zapsán nekomprimovaně, protože FFEDIT selhal: {1}"),Path.GetFileName(worldPath),ex.Message));
                        }
                    }
                    else FfeditBridge.WriteUnicode(outFile, text);
                    VerifyWorldFile(route, outFile, ffedit, targets, shapeNames);
                }

                // Commit až když se podařilo připravit a znovu načíst všechny soubory.
                foreach (string worldPath in byFile.Keys)
                    File.Copy(Path.Combine(prepared, Path.GetFileName(worldPath)), worldPath, true);

                // Poslední kontrola už nad skutečnými WORLD v trati.
                foreach (KeyValuePair<string,List<DynTrackRecord>> kv in byFile)
                    VerifyWorldFile(route, kv.Key, ffedit, kv.Value, shapeNames);
                return warnings;
            }
            catch
            {
                // Při jakékoli chybě vrátíme všechny WORLD ze zálohy.
                foreach (string worldPath in byFile.Keys)
                {
                    string src = Path.Combine(bw, Path.GetFileName(worldPath));
                    if (File.Exists(src)) try { File.Copy(src, worldPath, true); } catch { }
                }
                throw;
            }
        }


        public static List<string> RestoreTrackObjsToDyntrack(string route, IList<DynTrackRecord> selected, string ffedit, string backupFolder)
        {
            Dictionary<string,List<DynTrackRecord>> byFile=new Dictionary<string,List<DynTrackRecord>>(StringComparer.OrdinalIgnoreCase);
            foreach(DynTrackRecord d in selected)
            {
                if(!d.IsConverted) throw new InvalidOperationException(Localizer.T("Zpětný převod lze použít pouze na převedený TrackObj."));
                if(!d.TdbValidated) throw new InvalidOperationException(string.Format(System.Globalization.CultureInfo.InvariantCulture,Localizer.T("UID {0} nemá potvrzenou TDB vazbu; zpětný převod byl z bezpečnostních důvodů zablokován."),d.UiD));
                int active=0;foreach(DynSection s in d.Sections)if(s.Active)active++;
                if(active==0 || active>5) throw new InvalidOperationException(string.Format(System.Globalization.CultureInfo.InvariantCulture,Localizer.T("UID {0} nemá platnou rekonstruovanou DynTrack geometrii."),d.UiD));
                List<DynTrackRecord> l;if(!byFile.TryGetValue(d.WorldPath,out l)){l=new List<DynTrackRecord>();byFile[d.WorldPath]=l;}l.Add(d);
            }

            string bw=Path.Combine(backupFolder,"WORLD"),prepared=Path.Combine(backupFolder,"PREPARED_WORLD");
            Directory.CreateDirectory(bw);Directory.CreateDirectory(prepared);
            List<string>warnings=new List<string>();
            foreach(string wp in byFile.Keys)File.Copy(wp,Path.Combine(bw,Path.GetFileName(wp)),true);
            try
            {
                foreach(KeyValuePair<string,List<DynTrackRecord>> kv in byFile)
                {
                    WorldTextResult wr=WorldScanner.ReadWorld(kv.Key,ffedit);
                    if(string.IsNullOrEmpty(wr.Text))throw new InvalidOperationException(Localizer.T("Nelze načíst WORLD ")+kv.Key+": "+wr.Error);
                    string text=wr.Text;
                    List<DynTrackRecord> fresh=WorldScanner.ParseConvertedTrackObjs(text,kv.Key);
                    Dictionary<uint,DynTrackRecord> map=new Dictionary<uint,DynTrackRecord>();foreach(DynTrackRecord f in fresh)map[f.UiD]=f;
                    // Restored Dyntracks are grouped again at the Dyntrack/TrackObj boundary,
                    // matching the established WORLD ordering used by the converter.  Unlike
                    // 1.0.31, the actual Dyntrack block itself keeps the corrected canonical
                    // five TrackSection(...) wrappers introduced in 1.0.32.
                    int firstDyn=WorldScanner.FindWordPosition(text,"Dyntrack",0);
                    int insertionPointOriginal;
                    if(firstDyn>=0) insertionPointOriginal=FindTrackObjInsertionPoint(text);
                    else
                    {
                        int firstObj=WorldScanner.FindWordPosition(text,"TrackObj",0);
                        insertionPointOriginal=firstObj>=0?LineStart(text,firstObj):FindTrackObjInsertionPoint(text);
                    }
                    List<WorldReplacement> reps=new List<WorldReplacement>();
                    foreach(DynTrackRecord old in kv.Value)
                    {
                        DynTrackRecord f;if(!map.TryGetValue(old.UiD,out f))throw new InvalidOperationException(string.Format(System.Globalization.CultureInfo.InvariantCulture,Localizer.T("TrackObj UID {0} už ve WORLD není."),old.UiD));
                        f.Sections.Clear();foreach(DynSection s in old.Sections)f.Sections.Add(new DynSection{Type=s.Type,SectionIndex=s.SectionIndex,A=s.A,Radius=s.Radius});
                        f.TdbValidated=old.TdbValidated;f.TdbNodeIndex=old.TdbNodeIndex;f.GeometrySource=old.GeometrySource;
                        int lineStart=LineStart(text,f.BlockStart);
                        int prefixStart=FindAssociatedWatermarkStart(text,lineStart);
                        string prefix=prefixStart<lineStart?text.Substring(prefixStart,lineStart-prefixStart):"";
                        string indent=text.Substring(lineStart,f.BlockStart-lineStart);
                        int removeStart=prefixStart;
                        int removeEnd=ExtendPastLineEnd(text,f.BlockStart+f.BlockLength);
                        string moved=prefix+indent+WorldScanner.MakeDyntrackBlock(f)+Environment.NewLine;
                        reps.Add(new WorldReplacement{Start=removeStart,Length=removeEnd-removeStart,NewBlock=moved});
                    }

                    int removedBeforeInsertion=0;
                    foreach(WorldReplacement r in reps)if(r.Start<insertionPointOriginal)removedBeforeInsertion+=Math.Min(r.Length,insertionPointOriginal-r.Start);
                    reps.Sort(delegate(WorldReplacement a,WorldReplacement b){return b.Start.CompareTo(a.Start);});
                    foreach(WorldReplacement r in reps)text=text.Remove(r.Start,r.Length);
                    int insertAt=Math.Max(0,Math.Min(text.Length,insertionPointOriginal-removedBeforeInsertion));
                    reps.Sort(delegate(WorldReplacement a,WorldReplacement b){return a.Start.CompareTo(b.Start);});
                    List<string> blocks=new List<string>();foreach(WorldReplacement r in reps)blocks.Add(r.NewBlock);
                    text=text.Insert(insertAt,string.Join("",blocks.ToArray()));

                    string outFile=Path.Combine(prepared,Path.GetFileName(kv.Key));
                    if(wr.UsedFfedit)
                    {
                        try{FfeditBridge.CompressTextToFile(text,outFile,ffedit);}
                        catch(Exception ex){FfeditBridge.WriteUnicode(outFile,text);warnings.Add(string.Format(System.Globalization.CultureInfo.InvariantCulture,Localizer.T("WORLD {0} byl po zpětném převodu zapsán nekomprimovaně: {1}"),Path.GetFileName(kv.Key),ex.Message));}
                    }
                    else FfeditBridge.WriteUnicode(outFile,text);
                    VerifyRestoredDyntrackWorld(outFile,ffedit,kv.Value);
                }
                foreach(string wp in byFile.Keys)File.Copy(Path.Combine(prepared,Path.GetFileName(wp)),wp,true);
                foreach(KeyValuePair<string,List<DynTrackRecord>> kv in byFile)VerifyRestoredDyntrackWorld(kv.Key,ffedit,kv.Value);
                return warnings;
            }
            catch
            {
                foreach(string wp in byFile.Keys){string src=Path.Combine(bw,Path.GetFileName(wp));if(File.Exists(src))try{File.Copy(src,wp,true);}catch{}}
                throw;
            }
        }

        static void VerifyRestoredDyntrackWorld(string worldPath,string ffedit,IList<DynTrackRecord> targets)
        {
            WorldTextResult wr=WorldScanner.ReadWorld(worldPath,ffedit);
            if(string.IsNullOrEmpty(wr.Text))throw new InvalidOperationException(Localizer.T("Kontrola WORLD po zpětném převodu selhala: ")+worldPath+" - "+wr.Error);
            List<DynTrackRecord> dyn=WorldScanner.ParseDyntracks(wr.Text,worldPath);
            Dictionary<uint,DynTrackRecord> map=new Dictionary<uint,DynTrackRecord>();foreach(DynTrackRecord d in dyn)map[d.UiD]=d;
            List<DynTrackRecord> objs=WorldScanner.ParseConvertedTrackObjs(wr.Text,worldPath);
            HashSet<uint> trackObjUids=new HashSet<uint>();foreach(DynTrackRecord o in objs)trackObjUids.Add(o.UiD);
            foreach(DynTrackRecord t in targets)
            {
                DynTrackRecord d;if(!map.TryGetValue(t.UiD,out d))throw new InvalidOperationException(string.Format(System.Globalization.CultureInfo.InvariantCulture,Localizer.T("Po zpětném převodu chybí Dyntrack UID {0}."),t.UiD));
                if(trackObjUids.Contains(t.UiD))throw new InvalidOperationException(string.Format(System.Globalization.CultureInfo.InvariantCulture,Localizer.T("WORLD stále obsahuje TrackObj UID {0} po zpětném převodu."),t.UiD));
                if(d.SectionIdx!=t.SectionIdx)throw new InvalidOperationException(string.Format(System.Globalization.CultureInfo.InvariantCulture,Localizer.T("Dyntrack UID {0} má po zpětném převodu jiný SectionIdx."),t.UiD));
                int a=0;foreach(DynSection s in d.Sections)if(s.Active)a++;
                int b=0;foreach(DynSection s in t.Sections)if(s.Active)b++;
                if(a!=b)throw new InvalidOperationException(string.Format(System.Globalization.CultureInfo.InvariantCulture,Localizer.T("Dyntrack UID {0} má po zpětném převodu jiný počet TrackSections."),t.UiD));
                int canonical=Regex.Matches(d.OriginalBlock??"",@"\bTrackSection\s*\(",RegexOptions.IgnoreCase).Count;
                if(canonical!=5)throw new InvalidOperationException(string.Format(System.Globalization.CultureInfo.InvariantCulture,"Dyntrack UID {0} has invalid MSTS TrackSections structure ({1}/5 TrackSection blocks).",t.UiD,canonical));
            }
        }

        public static List<string> RebuildTrackObjReferences(string route, IList<DynTrackRecord> selected, Dictionary<string,string> shapeNames, string ffedit, string backupFolder)
        {
            Dictionary<string,List<DynTrackRecord>> byFile=new Dictionary<string,List<DynTrackRecord>>(StringComparer.OrdinalIgnoreCase);
            foreach(DynTrackRecord d in selected)
            {
                if(!d.IsConverted) throw new InvalidOperationException(Localizer.T("Rebuild lze použít pouze na již převedený TrackObj."));
                List<DynTrackRecord> l; if(!byFile.TryGetValue(d.WorldPath,out l)){l=new List<DynTrackRecord>();byFile[d.WorldPath]=l;} l.Add(d);
            }
            string bw=Path.Combine(backupFolder,"WORLD"), prepared=Path.Combine(backupFolder,"PREPARED_WORLD");
            Directory.CreateDirectory(bw);Directory.CreateDirectory(prepared);
            List<string>warnings=new List<string>();
            foreach(string wp in byFile.Keys)File.Copy(wp,Path.Combine(bw,Path.GetFileName(wp)),true);
            try
            {
                foreach(KeyValuePair<string,List<DynTrackRecord>> kv in byFile)
                {
                    WorldTextResult wr=WorldScanner.ReadWorld(kv.Key,ffedit);
                    if(string.IsNullOrEmpty(wr.Text))throw new InvalidOperationException(Localizer.T("Nelze načíst WORLD ")+kv.Key+": "+wr.Error);
                    string text=wr.Text;
                    List<DynTrackRecord> fresh=WorldScanner.ParseConvertedTrackObjs(text,kv.Key);
                    Dictionary<uint,DynTrackRecord> map=new Dictionary<uint,DynTrackRecord>();foreach(DynTrackRecord f in fresh)map[f.UiD]=f;
                    List<WorldReplacement> reps=new List<WorldReplacement>();
                    foreach(DynTrackRecord old in kv.Value)
                    {
                        DynTrackRecord f;if(!map.TryGetValue(old.UiD,out f))throw new InvalidOperationException(string.Format(System.Globalization.CultureInfo.InvariantCulture,Localizer.T("TrackObj UID {0} už ve WORLD není."),old.UiD));
                        string shape;if(!shapeNames.TryGetValue(TrackKey(old),out shape))throw new InvalidOperationException(string.Format(System.Globalization.CultureInfo.InvariantCulture,Localizer.T("Chybí nový shape pro UID {0}."),old.UiD));
                        string worldRef=WorldScanner.MakeWorldShapeReference(route,shape);
                        string nb=ReplaceFileNameInTrackObj(f.OriginalBlock,worldRef);
                        reps.Add(new WorldReplacement{Start=f.BlockStart,Length=f.BlockLength,NewBlock=nb});
                    }
                    reps.Sort(delegate(WorldReplacement a,WorldReplacement b){return b.Start.CompareTo(a.Start);});
                    foreach(WorldReplacement r in reps)text=text.Remove(r.Start,r.Length).Insert(r.Start,r.NewBlock);
                    string outFile=Path.Combine(prepared,Path.GetFileName(kv.Key));
                    if(wr.UsedFfedit)
                    {
                        try{FfeditBridge.CompressTextToFile(text,outFile,ffedit);}
                        catch(Exception ex){FfeditBridge.WriteUnicode(outFile,text);warnings.Add(string.Format(System.Globalization.CultureInfo.InvariantCulture,Localizer.T("WORLD {0} byl po Rebuild zapsán nekomprimovaně: {1}"),Path.GetFileName(kv.Key),ex.Message));}
                    }
                    else FfeditBridge.WriteUnicode(outFile,text);
                    VerifyRebuildWorldFile(route,outFile,ffedit,kv.Value,shapeNames);
                }
                foreach(string wp in byFile.Keys)File.Copy(Path.Combine(prepared,Path.GetFileName(wp)),wp,true);
                foreach(KeyValuePair<string,List<DynTrackRecord>> kv in byFile)VerifyRebuildWorldFile(route,kv.Key,ffedit,kv.Value,shapeNames);
                return warnings;
            }
            catch
            {
                foreach(string wp in byFile.Keys){string src=Path.Combine(bw,Path.GetFileName(wp));if(File.Exists(src))try{File.Copy(src,wp,true);}catch{}}
                throw;
            }
        }

        static string ReplaceFileNameInTrackObj(string block,string worldRef)
        {
            string serialized=WorldScanner.EscapeStfQuotedString(worldRef);
            Regex rx=new Regex(@"\bFileName\s*\(\s*""(?:\\.|[^""])*""\s*\)",RegexOptions.IgnoreCase);
            Match m=rx.Match(block);
            if(!m.Success)throw new InvalidOperationException("TrackObj neobsahuje FileName.");
            string indent="";int ls=block.LastIndexOf('\n',m.Index);if(ls>=0){int q=ls+1;while(q<m.Index&&(block[q]==' '||block[q]=='\t')){indent+=block[q];q++;}}
            return block.Substring(0,m.Index)+"FileName ( \""+serialized+"\" )"+block.Substring(m.Index+m.Length);
        }

        static void VerifyRebuildWorldFile(string route,string worldPath,string ffedit,IList<DynTrackRecord> targets,Dictionary<string,string> shapeNames)
        {
            WorldTextResult wr=WorldScanner.ReadWorld(worldPath,ffedit);if(string.IsNullOrEmpty(wr.Text))throw new InvalidOperationException("Kontrola Rebuild WORLD selhala: "+worldPath+" - "+wr.Error);
            List<DynTrackRecord> objs=WorldScanner.ParseConvertedTrackObjs(wr.Text,worldPath);
            Dictionary<uint,DynTrackRecord> map=new Dictionary<uint,DynTrackRecord>();foreach(DynTrackRecord o in objs)map[o.UiD]=o;
            foreach(DynTrackRecord d in targets)
            {
                DynTrackRecord o;if(!map.TryGetValue(d.UiD,out o))throw new InvalidOperationException(string.Format(System.Globalization.CultureInfo.InvariantCulture,Localizer.T("Po Rebuild chybí TrackObj UID {0}."),d.UiD));
                string shape;if(!shapeNames.TryGetValue(TrackKey(d),out shape))throw new InvalidOperationException(string.Format(System.Globalization.CultureInfo.InvariantCulture,Localizer.T("Chybí název shape pro kontrolu UID {0}."),d.UiD));
                if(!string.Equals(Path.GetFileName((o.ShapeFileName??"").Replace('/','\\')),shape,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(string.Format(System.Globalization.CultureInfo.InvariantCulture,Localizer.T("Rebuild WORLD se nepodařilo ověřit pro UID {0}. Očekáván {1}, nalezen {2}."),d.UiD,shape,o.ShapeFileName));
            }
        }


        private sealed class WorldReplacement
        {
            public int Start;
            public int Length;
            public string NewBlock;
            public uint UiD;
        }

        private static int FindAssociatedWatermarkStart(string text, int objectLineStart)
        {
            int p = objectLineStart;
            // Přeskočíme maximálně prázdné řádky bez dalšího objektu.
            int prevEnd = p;
            while (prevEnd > 0 && (text[prevEnd-1] == '\r' || text[prevEnd-1] == '\n')) prevEnd--;
            if (prevEnd <= 0) return objectLineStart;
            int prevStart = LineStart(text, prevEnd);
            string prev = text.Substring(prevStart, prevEnd - prevStart).Trim();
            if (Regex.IsMatch(prev, @"^Tr_Watermark\s*\(\s*[-+0-9]+\s*\)\s*$", RegexOptions.IgnoreCase))
                return prevStart;
            return objectLineStart;
        }

        private static int ExtendPastLineEnd(string text, int p)
        {
            while (p < text.Length && (text[p] == ' ' || text[p] == '\t')) p++;
            if (p < text.Length && text[p] == '\r') { p++; if (p < text.Length && text[p] == '\n') p++; }
            else if (p < text.Length && text[p] == '\n') p++;
            return p;
        }

        private sealed class WorldOrderEntry
        {
            public int Start;
            public int End;
            public uint UiD;
            public bool HasUiD;
        }

        // Enumerate only direct child blocks of Tr_Worldfile. This is important because
        // nested objects can also contain numeric fields and must not participate in the
        // WORLD object ordering decision.
        private static List<WorldOrderEntry> EnumerateTopLevelWorldObjects(string text)
        {
            List<WorldOrderEntry> result=new List<WorldOrderEntry>();
            int root=WorldScanner.FindWordPosition(text,"Tr_Worldfile",0);
            int ropen=root<0?-1:text.IndexOf('(',root+"Tr_Worldfile".Length);
            int rclose=ropen<0?-1:WorldScanner.FindBlockClose(text,ropen);
            if(ropen<0||rclose<0)return result;

            int p=ropen+1;
            while(p<rclose)
            {
                while(p<rclose && char.IsWhiteSpace(text[p]))p++;
                if(p>=rclose)break;
                if(!(char.IsLetter(text[p])||text[p]=='_')){p++;continue;}
                int nameStart=p;
                p++;
                while(p<rclose && (char.IsLetterOrDigit(text[p])||text[p]=='_'))p++;
                int q=p;while(q<rclose && char.IsWhiteSpace(text[q]))q++;
                if(q>=rclose || text[q]!='('){p=q+1;continue;}
                int close=WorldScanner.FindBlockClose(text,q);
                if(close<0||close>rclose)break;
                string block=text.Substring(nameStart,close-nameStart+1);
                Match m=Regex.Match(block,@"\bUiD\s*\(\s*(\d+)\s*\)",RegexOptions.IgnoreCase);
                uint uid=0;
                WorldOrderEntry e=new WorldOrderEntry();
                e.Start=FindAssociatedWatermarkStart(text,LineStart(text,nameStart));
                e.End=ExtendPastLineEnd(text,close+1);
                e.HasUiD=m.Success && uint.TryParse(m.Groups[1].Value,NumberStyles.Integer,System.Globalization.CultureInfo.InvariantCulture,out uid);
                if(e.HasUiD)e.UiD=uid;
                result.Add(e);
                p=close+1;
            }
            return result;
        }

        private static int FindDyntrackInsertionPointByUid(string text,uint uid)
        {
            List<WorldOrderEntry> entries=EnumerateTopLevelWorldObjects(text);
            WorldOrderEntry lower=null,higher=null;
            foreach(WorldOrderEntry e in entries)
            {
                if(!e.HasUiD)continue;
                if(e.UiD<uid && (lower==null || e.UiD>lower.UiD))lower=e;
                if(e.UiD>uid && (higher==null || e.UiD<higher.UiD))higher=e;
            }
            if(lower!=null)return lower.End;
            if(higher!=null)return higher.Start;
            return FindTrackObjInsertionPoint(text);
        }

        private static int FindTrackObjInsertionPoint(string text)
        {
            // DynaTrax pořadí ve WORLD: všechny Dyntrack bloky jsou před převedenými
            // TrackObj. Vracíme proto pozici bezprostředně ZA posledním Dyntrack blokem.
            int pos = 0, lastEnd = -1;
            while (true)
            {
                int k = WorldScanner.FindWordPosition(text, "Dyntrack", pos);
                if (k < 0) break;
                int open = text.IndexOf('(', k + "Dyntrack".Length);
                int close = open < 0 ? -1 : WorldScanner.FindBlockClose(text, open);
                if (close < 0) break;
                lastEnd = ExtendPastLineEnd(text, close + 1);
                pos = close + 1;
            }
            if (lastEnd >= 0) return lastEnd;

            // Nouzový fallback: pokud WORLD už žádný Dyntrack nemá, vložíme za poslední
            // existující TrackObj, jinak před koncovou závorku Tr_Worldfile.
            pos = 0; lastEnd = -1;
            while (true)
            {
                int k = WorldScanner.FindWordPosition(text, "TrackObj", pos);
                if (k < 0) break;
                int open = text.IndexOf('(', k + "TrackObj".Length);
                int close = open < 0 ? -1 : WorldScanner.FindBlockClose(text, open);
                if (close < 0) break;
                lastEnd = ExtendPastLineEnd(text, close + 1);
                pos = close + 1;
            }
            if (lastEnd >= 0) return lastEnd;

            int root = text.IndexOf("Tr_Worldfile", StringComparison.OrdinalIgnoreCase);
            int ropen = root < 0 ? -1 : text.IndexOf('(', root);
            int rclose = ropen < 0 ? -1 : WorldScanner.FindBlockClose(text, ropen);
            return rclose >= 0 ? LineStart(text, rclose) : text.Length;
        }

        private static int LineStart(string text, int p)
        {
            while (p > 0 && text[p - 1] != '\n' && text[p - 1] != '\r') p--;
            return p;
        }


        private static void VerifyWorldFile(string route, string worldPath, string ffedit, IList<DynTrackRecord> targets, Dictionary<string,string> shapeNames)
        {
            WorldTextResult wr = WorldScanner.ReadWorld(worldPath, ffedit);
            if (string.IsNullOrEmpty(wr.Text)) throw new InvalidOperationException("Kontrola WORLD selhala: " + worldPath + " - " + wr.Error);
            foreach (DynTrackRecord d in targets)
            {
                string shape;
                if (!shapeNames.TryGetValue(TrackKey(d), out shape)) throw new InvalidOperationException(string.Format(System.Globalization.CultureInfo.InvariantCulture,Localizer.T("Chybí název shape pro WORLD kontrolu UID {0}."),d.UiD));
                string worldRef = WorldScanner.MakeWorldShapeReference(route, shape);
                string worldRefSerialized = WorldScanner.EscapeStfQuotedString(worldRef);
                bool hasTrackObj = false, hasShape = false;
                int trackObjPos = -1;
                int pos = 0;
                while (true)
                {
                    int k = WorldScanner.FindWordPosition(wr.Text, "TrackObj", pos);
                    if (k < 0) break;
                    int open = wr.Text.IndexOf('(', k + "TrackObj".Length);
                    int close = open < 0 ? -1 : WorldScanner.FindBlockClose(wr.Text, open);
                    if (close < 0) break;
                    string block = wr.Text.Substring(k, close - k + 1);
                    Match uid = Regex.Match(block, @"\bUiD\s*\(\s*" + d.UiD.ToString(System.Globalization.CultureInfo.InvariantCulture) + @"\s*\)", RegexOptions.IgnoreCase);
                    if (uid.Success)
                    {
                        hasTrackObj = true;
                        trackObjPos = k;
                        hasShape = block.IndexOf(worldRefSerialized, StringComparison.OrdinalIgnoreCase) >= 0;
                        break;
                    }
                    pos = close + 1;
                }
                if (!hasTrackObj || !hasShape)
                    throw new InvalidOperationException(string.Format(System.Globalization.CultureInfo.InvariantCulture,Localizer.T("WORLD se nepodařilo ověřit po zápisu: {0}, UID {1}, FileName \"{2}\"."),Path.GetFileName(worldPath),d.UiD,worldRef));

                // Převedený TrackObj musí být až ZA všemi zbývajícími Dyntrack bloky.
                int scanDyn = 0, lastDynPos = -1;
                while (true)
                {
                    int dk = WorldScanner.FindWordPosition(wr.Text, "Dyntrack", scanDyn);
                    if (dk < 0) break;
                    int dop = wr.Text.IndexOf('(', dk + "Dyntrack".Length);
                    int dcl = dop < 0 ? -1 : WorldScanner.FindBlockClose(wr.Text, dop);
                    if (dcl < 0) break;
                    lastDynPos = dk;
                    scanDyn = dcl + 1;
                }
                if (lastDynPos >= 0 && trackObjPos >= 0 && trackObjPos < lastDynPos)
                    throw new InvalidOperationException(string.Format(System.Globalization.CultureInfo.InvariantCulture,Localizer.T("WORLD pořadí je chybné: TrackObj UID {0} je zapsán před posledním Dyntrack."),d.UiD));

                // Původní Dyntrack se stejným UID už po převodu nesmí ve WORLD nacházet.
                pos = 0;
                while (true)
                {
                    int k = WorldScanner.FindWordPosition(wr.Text, "Dyntrack", pos);
                    if (k < 0) break;
                    int open = wr.Text.IndexOf('(', k + "Dyntrack".Length);
                    int close = open < 0 ? -1 : WorldScanner.FindBlockClose(wr.Text, open);
                    if (close < 0) break;
                    string block = wr.Text.Substring(k, close - k + 1);
                    if (Regex.IsMatch(block, @"\bUiD\s*\(\s*" + d.UiD.ToString(System.Globalization.CultureInfo.InvariantCulture) + @"\s*\)", RegexOptions.IgnoreCase))
                        throw new InvalidOperationException(string.Format(System.Globalization.CultureInfo.InvariantCulture,Localizer.T("WORLD stále obsahuje původní Dyntrack UID {0} po převodu."),d.UiD));
                    pos = close + 1;
                }
            }
        }

        public static int RestoreBackup(string route, string backupFolder)
        {
            string bw = Path.Combine(backupFolder, "WORLD"); if (!Directory.Exists(bw)) throw new DirectoryNotFoundException(Localizer.T("Záloha neobsahuje WORLD."));
            string world = Path.Combine(route, "WORLD"); int n=0;
            foreach (string f in Directory.GetFiles(bw, "*.w")) { File.Copy(f, Path.Combine(world, Path.GetFileName(f)), true); n++; }
            string shapes = Path.Combine(backupFolder, "GENERATED_SHAPES.txt");
            if (File.Exists(shapes))
            {
                foreach (string line in File.ReadAllLines(shapes)) { string p=line.Trim(); if (p.Length>0 && File.Exists(p)) try { File.Delete(p); } catch { } }
            }
            return n;
        }
    }
}
