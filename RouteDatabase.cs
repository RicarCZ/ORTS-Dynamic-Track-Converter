using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace MstsDynamicTrackConverter
{
    public sealed class RouteSectionDefinition
    {
        public uint Id;
        public int Type;
        public float A;
        public float Radius;
    }

    public sealed class TdbVectorSection
    {
        public int NodeIndex;
        public int Order;
        public readonly double[] P = new double[16];
        public uint SectionId { get { return ToUInt(P[0]); } }
        public uint ShapeId { get { return ToUInt(P[1]); } }
        public int TileX { get { return ToInt(P[2]); } }
        public int TileZ { get { return ToInt(P[3]); } }
        public uint WorldUid { get { return ToUInt(P[4]); } }
        static int ToInt(double d) { return (int)Math.Round(d); }
        static uint ToUInt(double d) { if (d < 0) return 0; return (uint)Math.Round(d); }
    }

    public sealed class RouteTrackDatabase
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        public string RoutePath;
        public string TsectionPath;
        public string TdbPath;
        public readonly Dictionary<uint,List<uint>> TrackPaths = new Dictionary<uint,List<uint>>();
        public readonly Dictionary<uint,RouteSectionDefinition> Sections = new Dictionary<uint,RouteSectionDefinition>();
        public readonly List<TdbVectorSection> VectorSections = new List<TdbVectorSection>();
        public string Warning = "";

        public static RouteTrackDatabase Load(string routePath, string ffedit)
        {
            return Load(routePath, ffedit, null);
        }

        public static RouteTrackDatabase Load(string routePath, string ffedit, Action<int,string> progress)
        {
            RouteTrackDatabase db = new RouteTrackDatabase();
            db.RoutePath = Path.GetFullPath(routePath);
            Report(progress,2,Localizer.T("Hledám route tsection.dat a TDB..."));
            db.TsectionPath = Path.Combine(db.RoutePath, "tsection.dat");
            if (!File.Exists(db.TsectionPath)) throw new FileNotFoundException(Localizer.T("V kořeni tratě nebyl nalezen route tsection.dat. Rebuild převedených kolejí jej potřebuje."), db.TsectionPath);
            db.TdbPath = FindTdb(db.RoutePath);
            if (string.IsNullOrEmpty(db.TdbPath)) throw new FileNotFoundException(Localizer.T("V kořeni tratě nebyl nalezen soubor .tdb. Rebuild převedených kolejí jej potřebuje."));

            Report(progress,8,Localizer.T("Načítám tsection.dat..."));
            string ts = FfeditBridge.ReadUnicodeOrAnsi(db.TsectionPath);
            if (ts.IndexOf("TrackPath",StringComparison.OrdinalIgnoreCase)<0 && ts.IndexOf("TrackSections",StringComparison.OrdinalIgnoreCase)<0 && !string.IsNullOrEmpty(ffedit) && File.Exists(ffedit))
            {
                Report(progress,12,Localizer.T("Rozbaluji tsection.dat přes FFEDIT..."));
                ts = FfeditBridge.UncompressAnyToText(db.TsectionPath,ffedit);
            }
            Report(progress,18,"Parsuji tsection.dat...");
            db.ParseTsection(ts,progress);

            Report(progress,76,Localizer.T("Načítám TDB: ")+Path.GetFileName(db.TdbPath)+"...");
            string tdb = ReadTdbText(db.TdbPath, ffedit);
            Report(progress,82,"Parsuji TrVectorSections z TDB...");
            db.ParseTdb(tdb,progress);
            Report(progress,100,Localizer.T("TDB + tsection.dat načteny."));
            return db;
        }

        static void Report(Action<int,string> progress,int value,string text)
        {
            if(progress!=null)progress(Math.Max(0,Math.Min(100,value)),text);
        }

        static string FindTdb(string route)
        {
            string[] files = Directory.GetFiles(route, "*.tdb");
            if (files.Length == 0) return "";
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            // MSTS route má standardně jednu TDB. Pokud jich je více, preferujeme soubor,
            // jehož základní název odpovídá .trk RouteID / názvu .trk souboru.
            string[] trk = Directory.GetFiles(route, "*.trk");
            if (trk.Length > 0)
            {
                string baseName = Path.GetFileNameWithoutExtension(trk[0]);
                foreach (string f in files) if (string.Equals(Path.GetFileNameWithoutExtension(f), baseName, StringComparison.OrdinalIgnoreCase)) return f;
            }
            return files[0];
        }

        static string ReadTdbText(string path, string ffedit)
        {
            string txt = FfeditBridge.ReadUnicodeOrAnsi(path);
            if (txt.IndexOf("TrackDB", StringComparison.OrdinalIgnoreCase) >= 0 || txt.IndexOf("TrackNodes", StringComparison.OrdinalIgnoreCase) >= 0) return txt;
            if (!string.IsNullOrEmpty(ffedit) && File.Exists(ffedit)) return FfeditBridge.UncompressAnyToText(path, ffedit);
            throw new InvalidDataException(Localizer.T("TDB není čitelná jako textový SIMIS a FFEDIT není dostupný pro její rozbalení: ") + path);
        }

        void ParseTsection(string text,Action<int,string> progress)
        {
            if(text==null)text="";
            int textLen=Math.Max(1,text.Length);
            Regex pathRe = new Regex(@"TrackPath\s*\(\s*(\d+)\s+(\d+)((?:\s+\d+)*)\s*\)", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            Match m=pathRe.Match(text); int pathCount=0;
            while(m.Success)
            {
                uint id; int count;
                if (uint.TryParse(m.Groups[1].Value, NumberStyles.Integer, Inv, out id) && int.TryParse(m.Groups[2].Value, NumberStyles.Integer, Inv, out count))
                {
                    List<uint> ids = new List<uint>();
                    foreach (Match n in Regex.Matches(m.Groups[3].Value, @"\d+"))
                    {
                        uint sid; if (uint.TryParse(n.Value, NumberStyles.Integer, Inv, out sid)) ids.Add(sid);
                    }
                    if (count >= 0 && ids.Count > count) ids.RemoveRange(count, ids.Count-count);
                    TrackPaths[id] = ids; pathCount++;
                }
                if((pathCount&63)==0)
                {
                    int pct=20+(int)(25.0*m.Index/textLen);
                    Report(progress,pct,"tsection.dat: TrackPath "+pathCount+"...");
                }
                m=m.NextMatch();
            }
            Report(progress,48,string.Format(Inv,Localizer.T("tsection.dat: načteno TrackPath {0}."),TrackPaths.Count));

            Regex secRe = new Regex(@"SectionCurve\s*\(\s*(-?\d+)\s*\)\s*(\d+)\s+([-+0-9.eE]+)\s+([-+0-9.eE]+)", RegexOptions.IgnoreCase);
            m=secRe.Match(text); int sectionCount=0;
            while(m.Success)
            {
                int declaredType; uint id; float a, r;
                if (int.TryParse(m.Groups[1].Value, NumberStyles.Integer, Inv, out declaredType) &&
                    uint.TryParse(m.Groups[2].Value, NumberStyles.Integer, Inv, out id) &&
                    float.TryParse(m.Groups[3].Value, NumberStyles.Float, Inv, out a) &&
                    float.TryParse(m.Groups[4].Value, NumberStyles.Float, Inv, out r))
                {
                    RouteSectionDefinition sec = new RouteSectionDefinition();
                    sec.Id=id; sec.A=a; sec.Radius=r;
                    sec.Type = Math.Abs(r) < 0.000001f ? 0 : 1;
                    Sections[id]=sec; sectionCount++;
                }
                if((sectionCount&127)==0)
                {
                    int pct=50+(int)(24.0*m.Index/textLen);
                    Report(progress,pct,"tsection.dat: SectionCurve "+sectionCount+"...");
                }
                m=m.NextMatch();
            }
            Report(progress,75,"tsection.dat hotovo: "+TrackPaths.Count+" TrackPath, "+Sections.Count+" SectionCurve.");
            if (TrackPaths.Count == 0) Warning += Localizer.T("Route tsection.dat neobsahuje žádné TrackPath. ");
            if (Sections.Count == 0) Warning += Localizer.T("Route tsection.dat neobsahuje žádné SectionCurve. ");
        }

        void ParseTdb(string text,Action<int,string> progress)
        {
            if(text==null)text=""; int totalLen=Math.Max(1,text.Length);
            int pos=0, nodeCounter=0;
            while (pos < text.Length)
            {
                int p = IndexOfWord(text, "TrVectorSections", pos);
                if (p < 0) break;
                int open = text.IndexOf('(', p + 16);
                if (open < 0) break;
                int close = FindMatchingParen(text, open);
                if (close < 0) break;
                string body = text.Substring(open+1, close-open-1);
                MatchCollection nums = Regex.Matches(body, @"[-+]?(?:\d+(?:\.\d*)?|\.\d+)(?:[eE][-+]?\d+)?");
                if (nums.Count > 0)
                {
                    int count; if (int.TryParse(nums[0].Value, NumberStyles.Integer, Inv, out count) && count > 0)
                    {
                        nodeCounter++;
                        int available = (nums.Count-1)/16;
                        int use = Math.Min(count, available);
                        for (int i=0;i<use;i++)
                        {
                            TdbVectorSection v=new TdbVectorSection(); v.NodeIndex=nodeCounter; v.Order=i;
                            bool ok=true;
                            for (int j=0;j<16;j++)
                            {
                                double x; if (!double.TryParse(nums[1+i*16+j].Value, NumberStyles.Float, Inv, out x)) { ok=false; break; }
                                v.P[j]=x;
                            }
                            if(ok) VectorSections.Add(v);
                        }
                    }
                }
                pos=close+1;
                if((nodeCounter&31)==0){int pct=82+(int)(17.0*pos/totalLen);Report(progress,pct,string.Format(Inv,Localizer.T("TDB: uzlů TrVectorSections {0}..."),nodeCounter));}
            }
            Report(progress,99,"TDB hotovo: "+VectorSections.Count+" vector sections.");
            if (VectorSections.Count == 0) Warning += Localizer.T("TDB neobsahuje čitelné TrVectorSections. ");
        }

        public bool ReconstructGeometry(DynTrackRecord d, out string reason)
        {
            reason="";
            if (d == null) { reason=Localizer.T("Prázdný záznam."); return false; }
            int tileX, tileZ;
            if (!TryParseWorldTile(d.WorldName, out tileX, out tileZ)) { reason=Localizer.T("Nelze určit tile z názvu WORLD ") + d.WorldName; return false; }

            List<TdbVectorSection> matched = FindBestTdbMatch(d, tileX, tileZ);
            List<uint> sectionIds = new List<uint>();
            if (matched.Count == 0)
            {
                d.TdbValidated=false;
                reason=Localizer.T("V TDB nebyla nalezena jednoznačná vazba WORLD tile + UiD pro tento TrackObj. Rebuild je z bezpečnostních důvodů zakázán.");
                return false;
            }
            d.TdbValidated=true; d.TdbNodeIndex=matched[0].NodeIndex;

            // TDB potvrzuje, že TrackObj opravdu patří danému kolejovému úseku.
            // Vlastní pořadí dynamických section ID ale čteme z route TrackPath(SectionIdx),
            // protože pořadí TrVectorSections může být orientováno opačně než lokální WORLD objekt.
            List<uint> path;
            if (!TrackPaths.TryGetValue(d.SectionIdx,out path) || path.Count==0)
            {
                reason=string.Format(Inv,Localizer.T("TDB vazba byla nalezena, ale route tsection.dat neobsahuje TrackPath {0}. Rebuild je zakázán, aby se neotočila geometrie."),d.SectionIdx);
                return false;
            }
            sectionIds.AddRange(path);
            d.GeometrySource="TDB tile+UiD + TrackPath " + d.SectionIdx + " z route tsection.dat";

            List<DynSection> rebuilt = new List<DynSection>();
            foreach (uint sid in sectionIds)
            {
                RouteSectionDefinition s;
                if (!Sections.TryGetValue(sid, out s))
                {
                    reason="Route tsection.dat neobsahuje SectionCurve " + sid + ".";
                    return false;
                }
                rebuilt.Add(new DynSection{Type=s.Type,SectionIndex=s.Id,A=s.A,Radius=s.Radius});
            }
            if (rebuilt.Count == 0) { reason=Localizer.T("Rekonstruovaná geometrie je prázdná."); return false; }
            d.Sections.Clear(); d.Sections.AddRange(rebuilt);
            return true;
        }

        List<TdbVectorSection> FindBestTdbMatch(DynTrackRecord d, int tileX, int tileZ)
        {
            // TSRE5 při ifTrackExist() obrací znaménko world Z před porovnáním s param[3].
            // Nejprve proto zkoušíme přesnou MSTS/TSRE konvenci, poté tolerantní přímou variantu.
            List<TdbVectorSection> best = FindBest(d,tileX,-tileZ);
            if(best.Count==0) best = FindBest(d,tileX,tileZ);
            return best;
        }

        List<TdbVectorSection> FindBest(DynTrackRecord d, int tx, int tz)
        {
            Dictionary<int,List<TdbVectorSection>> byNode = new Dictionary<int,List<TdbVectorSection>>();
            foreach(TdbVectorSection v in VectorSections)
            {
                if(v.TileX!=tx || v.TileZ!=tz || v.WorldUid!=d.UiD) continue;
                List<TdbVectorSection> l; if(!byNode.TryGetValue(v.NodeIndex,out l)){l=new List<TdbVectorSection>();byNode[v.NodeIndex]=l;} l.Add(v);
            }
            List<TdbVectorSection> best=new List<TdbVectorSection>(); int bestScore=-1;
            foreach(List<TdbVectorSection> l in byNode.Values)
            {
                l.Sort(delegate(TdbVectorSection a,TdbVectorSection b){return a.Order.CompareTo(b.Order);});
                int shapeHits=0; foreach(TdbVectorSection v in l) if(v.ShapeId==d.SectionIdx) shapeHits++;
                int score=l.Count*10+shapeHits*100;
                if(score>bestScore){bestScore=score;best=l;}
            }
            return best;
        }

        public static bool TryParseWorldTile(string worldName, out int x, out int z)
        {
            x=0;z=0;
            Match m=Regex.Match(Path.GetFileName(worldName), @"^w([+-]\d+)([+-]\d+)\.w$", RegexOptions.IgnoreCase);
            return m.Success && int.TryParse(m.Groups[1].Value,NumberStyles.Integer,Inv,out x) && int.TryParse(m.Groups[2].Value,NumberStyles.Integer,Inv,out z);
        }

        static int IndexOfWord(string s,string word,int start)
        {
            int p=start; while(true){p=s.IndexOf(word,p,StringComparison.OrdinalIgnoreCase);if(p<0)return -1;bool a=p==0||!char.IsLetterOrDigit(s[p-1]);int e=p+word.Length;bool b=e>=s.Length||!char.IsLetterOrDigit(s[e]);if(a&&b)return p;p=e;}
        }
        static int FindMatchingParen(string s,int open)
        {
            int depth=0;bool quote=false;for(int i=open;i<s.Length;i++){char c=s[i];if(c=='"'&&(i==0||s[i-1]!='\\'))quote=!quote;if(quote)continue;if(c=='(')depth++;else if(c==')'){depth--;if(depth==0)return i;}}return -1;
        }
    }
}
