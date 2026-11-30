using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace MstsDynamicTrackConverter
{
    // Reader for the original text based DynaTrax 0.x *.profile format.
    // The output is normalized into the same in-memory DppPackage/DppProfile model
    // used by the modern binary *.dpp reader, so ShapeGenerator needs no legacy path.
    public static class LegacyProfileReader
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        private sealed class LegacyMaterial
        {
            public string Id = "";
            public DppMaterial Material = new DppMaterial();
            public float RepeatA = float.NaN;
            public float RepeatB = float.NaN;
        }

        private sealed class TextBlock
        {
            public string Id = "";
            public string Body = "";
            public int BodyStart;   // index začátku Body v rodičovském textu
            public int BodyEnd;     // index konce Body (exkluzivně)
        }

        public static DppPackage Load(string path)
        {
            string text;
            using (StreamReader sr = new StreamReader(path, Encoding.Default, true)) text = sr.ReadToEnd();
            if (string.IsNullOrWhiteSpace(text)) throw new InvalidDataException(Localizer.T("Starý DynaTrax .profile je prázdný."));

            string profileSet = ReadScalar(text, "profileSet");
            string support = ReadScalar(text, "support");

            Dictionary<string, LegacyMaterial> materials = ParseMaterials(text);
            if (materials.Count == 0) throw new InvalidDataException(Localizer.T(".profile neobsahuje žádné material= definice."));
            Dictionary<string, string> variables = ParseVariables(text);

            DppPackage pkg = new DppPackage();
            pkg.FilePath = path;
            pkg.Name = string.IsNullOrWhiteSpace(profileSet) ? Path.GetFileNameWithoutExtension(path) : profileSet.Trim();
            pkg.Id = SanitizeId(pkg.Name);
            if (string.IsNullOrEmpty(pkg.Id)) pkg.Id = SanitizeId(Path.GetFileNameWithoutExtension(path));
            pkg.Url = support;
            pkg.Md5Valid = true;
            pkg.UncompressedSize = Encoding.Default.GetByteCount(text);

            List<TextBlock> profileBlocks = FindBlocks(text, "profile");
            if (profileBlocks.Count == 0) throw new InvalidDataException(Localizer.T(".profile neobsahuje žádný blok 'profile NAME { ... }'."));

            foreach (TextBlock pb in profileBlocks)
            {
                DppProfile p = ParseProfile(text, pb, pkg, materials, variables);
                if (p.Groups.Count == 0) throw new InvalidDataException(string.Format(Inv,Localizer.T("Profil '{0}' neobsahuje použitelnou geometrii profile=."),pb.Id));
                p.Package = pkg;
                pkg.Profiles.Add(p);
                if (pkg.Profiles.Count == 1) pkg.Gauge = (float)ReadDouble(pb.Body, "gauge", 1.435);
            }
            return pkg;
        }

        private static DppProfile ParseProfile(string fileText, TextBlock block, DppPackage pkg, Dictionary<string, LegacyMaterial> materials, Dictionary<string, string> variables)
        {
            DppProfile p = new DppProfile();
            p.Id = block.Id.Trim();
            p.Name = ReadScalar(block.Body, "profilename");
            if (string.IsNullOrWhiteSpace(p.Name)) p.Name = p.Id;

            foreach (LegacyMaterial lm in materials.Values) p.Materials.Add(lm.Material.Clone());

            List<TextBlock> objectBlocks = FindBlocks(block.Body, "object");
            // lods= se v DynaTraxu čte jen z těla profilu (mimo objekty).
            string profileOwn = RemoveSpans(block.Body, 0, block.Body.Length, objectBlocks, int.MaxValue);
            List<double> lodDistances = ParseNumberList(ReadLastScalar(profileOwn, "lods"));
            if (lodDistances.Count == 0) lodDistances.Add(1200.0);

            Dictionary<int, List<string>> lodGroups = new Dictionary<int, List<string>>();
            int groupSerial = 0;
            // DynaTrax getuniquevertexstate(matice objektu, osvětlení): index podle pořadí
            // prvního použití v tagách [MATERIÁL] vybraného profilu; matice = jméno objektu.
            Dictionary<string, int> vtxStates = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int oi = 0; oi < objectBlocks.Count; oi++)
            {
                TextBlock ob = objectBlocks[oi];
                int subObject = (int)ReadDouble(ob.Body, "subobject", 0);
                LegacySegOptions seg = ResolveSegOptions(fileText, block, objectBlocks, oi);
                // profile= i endshape= v pořadí, jak jsou v objektu (pořadí vtx_state v DynaTraxu).
                foreach (Match m in Regex.Matches(ob.Body, @"(?im)^\s*(profile|endshape)\s*=\s*(\d+)\s*,\s*(.+?)\s*$"))
                {
                    bool endShape = m.Groups[1].Value.Equals("endshape", StringComparison.OrdinalIgnoreCase);
                    int lodIndex;
                    if (!int.TryParse(m.Groups[2].Value, NumberStyles.Integer, Inv, out lodIndex) || lodIndex < 0) continue;
                    string geometry = ResolveGeometry(m.Groups[3].Value.Trim(), variables);
                    if (string.IsNullOrEmpty(geometry)) throw new InvalidDataException(string.Format(Inv,Localizer.T("Profil '{0}' odkazuje na neznámou geometrii {1}."),p.Id,m.Groups[3].Value.Trim()));

                    string groupId = SanitizeId(ob.Id) + "_s" + subObject.ToString(Inv) + "_l" + lodIndex.ToString(Inv) + (endShape ? "_end" : "") + "_" + groupSerial.ToString(Inv);
                    groupSerial++;
                    DppGroup g = new DppGroup(); g.Id = groupId;
                    if (endShape) ParseEndShapeIntoGroup(geometry, g, materials, seg, ob.Id, vtxStates);
                    else ParseGeometryIntoGroup(geometry, g, materials, seg, ob.Id, vtxStates);
                    g.LegacyObject = oi;
                    if (endShape) { if (g.LegacyPoints.Count == 0) continue; }
                    else if (g.Primitives.Count == 0) throw new InvalidDataException(string.Format(Inv,Localizer.T("Geometrie v profilu '{0}' neobsahuje žádné platné úseky [MATERIAL](...)."),p.Id));
                    p.Groups.Add(g);
                    List<string> refs;
                    if (!lodGroups.TryGetValue(lodIndex, out refs)) { refs = new List<string>(); lodGroups[lodIndex] = refs; }
                    refs.Add(groupId);
                }
            }

            int maxLod = lodDistances.Count - 1;
            foreach (int idx in lodGroups.Keys) if (idx > maxLod) maxLod = idx;
            for (int i = 0; i <= maxLod; i++)
            {
                List<string> refs;
                if (!lodGroups.TryGetValue(i, out refs) || refs.Count == 0) continue;
                DppLod l = new DppLod();
                l.Id = "legacy_lod" + i.ToString(Inv);
                l.Distance = (float)(i < lodDistances.Count ? lodDistances[i] : lodDistances[lodDistances.Count - 1]);
                l.HasDistance = true;
                // Skutečný degrade je u každého objektu v LegacySegOptions; zde jen index LOD.
                l.LegacyIndex = i;
                l.LegacyDegrade = 1 << Math.Min(i, 29);
                l.Quality = Math.Max(1, Math.Min(100, (int)Math.Round(100.0 / l.LegacyDegrade)));
                l.HasQuality = true;
                DppLodSubObject so = new DppLodSubObject(); so.Id = "legacy_subobject";
                foreach (string gid in refs) so.Groups.Add(new DppLodRef { GroupId = gid, Disabled = false, HasDisabled = true });
                l.SubObjects.Add(so);
                p.Lods.Add(l);
            }
            return p;
        }

        // Nastavení dělení pro jeden objekt v pořadí, jak je DynaTrax 0.52 čte:
        //  - minSegAngle/maxSegAngle/minSegLength/maxSegLength mimo objekty vybraného profilu
        //    mění globální stav (platí poslední výskyt v souboru před objektem),
        //    uvnitř objektu přepisují hodnotu jen pro tento objekt,
        //  - lods= nastaví degrade na 1,2,4,...; degrade= v těle profilu je přepíše;
        //    objekt si hodnoty zkopíruje při svém vzniku, degrade= uvnitř objektu je přepíše,
        //  - výchozí hodnoty DynaTraxu: minSegAngle 1, maxSegAngle 360, minSegLength 2.
        private static LegacySegOptions ResolveSegOptions(string fileText, TextBlock profile, List<TextBlock> objects, int objectIndex)
        {
            TextBlock ob = objects[objectIndex];
            int objAbs = profile.BodyStart + ob.BodyStart;
            // Globální kontext = vše před objektem kromě dřívějších objektů tohoto profilu.
            List<TextBlock> earlierAbs = new List<TextBlock>();
            for (int k = 0; k < objectIndex; k++)
                earlierAbs.Add(new TextBlock { BodyStart = profile.BodyStart + objects[k].BodyStart, BodyEnd = profile.BodyStart + objects[k].BodyEnd });
            string global = RemoveSpans(fileText, 0, objAbs, earlierAbs, int.MaxValue);

            LegacySegOptions o = new LegacySegOptions();
            o.MinSegAngleDeg = ReadLastDouble(global, "minSegAngle", o.MinSegAngleDeg);
            o.MaxSegAngleDeg = ReadLastDouble(global, "maxSegAngle", o.MaxSegAngleDeg);
            o.MinSegLength = ReadLastDouble(global, "minSegLength", o.MinSegLength);
            o.MaxSegLength = ReadLastDouble(global, "maxSegLength", o.MaxSegLength);
            o.MinSegAngleDeg = ReadLastDouble(ob.Body, "minSegAngle", o.MinSegAngleDeg);
            o.MaxSegAngleDeg = ReadLastDouble(ob.Body, "maxSegAngle", o.MaxSegAngleDeg);
            o.MinSegLength = ReadLastDouble(ob.Body, "minSegLength", o.MinSegLength);
            o.MaxSegLength = ReadLastDouble(ob.Body, "maxSegLength", o.MaxSegLength);

            // degrade: řádky lods=/degrade= v těle profilu před objektem, v pořadí.
            string before = RemoveSpans(profile.Body, 0, ob.BodyStart, objects, objectIndex);
            List<int> deg = new List<int>();
            foreach (Match m in Regex.Matches(before, @"(?im)^\s*(lods|degrade)\s*=\s*([^\r\n]*)$"))
                ApplyLodDegradeLine(deg, m.Groups[1].Value, m.Groups[2].Value);
            foreach (Match m in Regex.Matches(ob.Body, @"(?im)^\s*(degrade)\s*=\s*([^\r\n]*)$"))
                ApplyLodDegradeLine(deg, m.Groups[1].Value, m.Groups[2].Value);
            o.Degrade = deg.ToArray();
            return o;
        }

        private static void ApplyLodDegradeLine(List<int> deg, string key, string value)
        {
            string[] parts = value.Split(',');
            if (key.Equals("lods", StringComparison.OrdinalIgnoreCase))
            {
                deg.Clear();
                for (int i = 0; i < parts.Length; i++) deg.Add(1 << Math.Min(i, 29));
                return;
            }
            for (int i = 0; i < parts.Length; i++)
            {
                int d = (int)Math.Round(VbVal(parts[i]));
                while (deg.Count <= i) deg.Add(1 << Math.Min(deg.Count, 29));
                deg[i] = d;
            }
        }

        // Vrátí text[start..end) bez těl prvních 'count' bloků.
        private static string RemoveSpans(string text, int start, int end, List<TextBlock> blocks, int count)
        {
            StringBuilder b = new StringBuilder();
            int pos = start;
            for (int i = 0; i < blocks.Count && i < count; i++)
            {
                int s0 = Math.Max(blocks[i].BodyStart, pos), e0 = Math.Min(blocks[i].BodyEnd, end);
                if (e0 <= s0) continue;
                b.Append(text, pos, s0 - pos); b.Append('\n');
                pos = e0;
            }
            if (end > pos) b.Append(text, pos, end - pos);
            return b.ToString();
        }

        private static string ReadLastScalar(string text, string key)
        {
            MatchCollection ms = Regex.Matches(text, @"(?im)^\s*" + Regex.Escape(key) + @"\s*=\s*([^\r\n]+?)\s*$");
            return ms.Count > 0 ? Unquote(ms[ms.Count - 1].Groups[1].Value.Trim()) : "";
        }

        private static double ReadLastDouble(string text, string key, double def)
        {
            string v = ReadLastScalar(text, key);
            return v.Length == 0 ? def : VbVal(v);
        }

        private static void ParseGeometryIntoGroup(string geometry, DppGroup group, Dictionary<string, LegacyMaterial> materials, LegacySegOptions seg, string objectName, Dictionary<string, int> vtxStates)
        {
            // Pravidla odpovídají DynaTrax 0.52 (dynatrax.exe, common.cs - parser "extrude"
            // a generateCurve), který staré textové *.profile zpracovává:
            //  - bod s přesně 5 hodnotami = (x,y,z,u,v); bod s jiným počtem hodnot se
            //    nenačte a DynaTrax použije znovu hodnoty předchozího bodu (stav x,y,z,u,v
            //    se nuluje jen na začátku řádku profile=, ne na každém [MATERIÁLU]),
            //  - "." hned za bodem ukončuje pás; změna [MATERIÁLU] bez tečky pás nepřeruší,
            //  - tag [JMENO,uscale,vscale,uoffset,voffset] - nepovinné parametry přepisují
            //    opakování materiálu a přidávají posun UV,
            //  - uscale > 0: U = délka/uscale + uoffset, V = v + voffset (u z bodu se ignoruje),
            //    jinak:     U = u + uoffset, V = délka/vscale + voffset (v z bodu se ignoruje),
            //  - do Shape se zapisuje (U, 1 - V).
            MatchCollection tags = Regex.Matches(geometry, @"\[([^\]]+)\]");
            float px = 0f, py = 0f, pz = 0f, pu = 0f, pv = 0f;
            DppVertex prevLast = null; DppPrimitive prevPrim = null;
            List<DppVertex> line = new List<DppVertex>();
            for (int i = 0; i < tags.Count; i++)
            {
                List<string> tagArgs = SplitCsv(tags[i].Groups[1].Value);
                string matId = tagArgs[0].Trim();
                LegacyMaterial lm;
                if (!materials.TryGetValue(matId, out lm)) throw new InvalidDataException(string.Format(Inv,Localizer.T("Geometrie odkazuje na nedefinovaný materiál [{0}]."),matId));
                float uscale = float.IsNaN(lm.RepeatA) ? 0f : lm.RepeatA;
                float vscale = float.IsNaN(lm.RepeatB) ? 0f : lm.RepeatB;
                float uoffset = 0f, voffset = 0f;
                if (tagArgs.Count > 1 && tagArgs[1].Trim().Length > 0) uscale = (float)VbVal(tagArgs[1]);
                if (tagArgs.Count > 2 && tagArgs[2].Trim().Length > 0) vscale = (float)VbVal(tagArgs[2]);
                if (tagArgs.Count > 3) uoffset = (float)VbVal(tagArgs[3]);
                if (tagArgs.Count > 4) voffset = (float)VbVal(tagArgs[4]);
                bool alongU = uscale > 0f;
                int light = lm.Material.LightMaterial != int.MinValue ? lm.Material.LightMaterial : -5;
                string vsKey = objectName + "|" + light.ToString(Inv);
                int vtxState;
                if (!vtxStates.TryGetValue(vsKey, out vtxState)) { vtxState = vtxStates.Count; vtxStates[vsKey] = vtxState; }

                int start = tags[i].Index + tags[i].Length;
                int end = i + 1 < tags.Count ? tags[i + 1].Index : geometry.Length;
                string part = geometry.Substring(start, end - start);
                MatchCollection tuples = Regex.Matches(part, @"\(([^()]*)\)");

                DppPrimitive prim = new DppPrimitive();
                prim.Id = "legacy_" + SanitizeId(matId) + "_" + i.ToString(Inv);
                prim.MaterialRef = matId;
                prim.Kind = 0; prim.HasKind = true;
                prim.SubType = 0; prim.HasSubType = true;
                prim.RepeatA = alongU ? uscale : float.NaN;
                prim.RepeatB = (!alongU && vscale > 0.0001f) ? vscale : float.NaN;
                // DynaTrax zapisuje 1-(délka/vscale): podélné V běží proti směru délky.
                prim.InvertAlongV = !alongU;
                prim.LegacySeg = seg;
                if (seg.MinSegAngleDeg > 0.0001) prim.TessellationAngle = (float)(seg.MinSegAngleDeg * Math.PI / 180.0);
                if (seg.MinSegLength > 0.0001) prim.Param35 = (float)seg.MinSegLength;
                if (seg.MaxSegLength > 0.0001) prim.Param36 = (float)seg.MaxSegLength;

                for (int t = 0; t < tuples.Count; t++)
                {
                    Match tm = tuples[t];
                    List<string> vals = SplitCsv(tm.Groups[1].Value);
                    if (vals.Count == 5)
                    {
                        px = ParseFloat(vals[0], "X"); py = ParseFloat(vals[1], "Y"); pz = ParseFloat(vals[2], "Z");
                        pu = ParseFloat(vals[3], "U"); pv = ParseFloat(vals[4], "V");
                    }
                    else if (vals.Count == 2)
                    {
                        // (bod,uv) = odkaz do tabulek points=/uvs=. Žádný známý profil je nepoužívá.
                        throw new InvalidDataException(string.Format(Inv,Localizer.T("Bod ({0}) odkazuje do tabulky bodů, to zatím není podporováno."),tm.Groups[1].Value));
                    }
                    // jiný počet hodnot (např. 6 v DB3): DynaTrax bod nenačte a zopakuje předchozí
                    DppVertex v = new DppVertex(); v.X = px; v.Y = py; v.Z = pz; v.HasUv = true;
                    v.U = alongU ? uoffset : pu + uoffset;
                    v.V = alongU ? pv + voffset : voffset;
                    // "." hned za bodem ukončuje pás.
                    int after = tm.Index + tm.Length;
                    if (after < part.Length && part[after] == '.') v.BreakAfter = true;

                    // Změna materiálu bez tečky pás NEpřeruší (DynaTrax processMesh spojí
                    // každý bod s následujícím, pokud nemá endflag). Plocha mezi posledním
                    // bodem předchozího [MATERIÁLU] a prvním bodem tohoto dostane materiál
                    // prvního z nich; druhý bod si ponechá UV pravidla svého materiálu.
                    if (t == 0 && prevLast != null && !prevLast.BreakAfter)
                    {
                        DppPrimitive bridge = CloneLegacyPrimitiveSettings(prevPrim);
                        bridge.Id = prevPrim.Id + "_join" + i.ToString(Inv);
                        DppVertex a = prevLast.Clone(); a.BreakAfter = false;
                        DppVertex b = v.Clone(); b.BreakAfter = false;
                        b.HasUvRule = true;
                        b.UvRepeatA = prim.RepeatA; b.UvRepeatB = prim.RepeatB; b.UvInvertAlongV = prim.InvertAlongV;
                        bridge.Vertices.Add(a); bridge.Vertices.Add(b);
                        group.Primitives.Add(bridge);
                    }
                    prim.Vertices.Add(v);

                    // Bod řádku tak, jak ho vidí DynaTrax (profileTable): vlastní materiál,
                    // UV pravidla a světelný stav.
                    DppVertex lp = v.Clone();
                    lp.HasUvRule = true;
                    lp.UvRepeatA = prim.RepeatA; lp.UvRepeatB = prim.RepeatB; lp.UvInvertAlongV = prim.InvertAlongV;
                    lp.LegacyMaterial = matId;
                    lp.LegacyLight = light;
                    lp.LegacyVtxState = vtxState;
                    line.Add(lp);
                }
                if (prim.Vertices.Count >= 2) group.Primitives.Add(prim);
                if (prim.Vertices.Count > 0) { prevLast = prim.Vertices[prim.Vertices.Count - 1]; prevPrim = prim; }
            }
            // DynaTrax přidá na konec řádku "." - poslední bod vždy ukončuje pás.
            if (line.Count > 0) line[line.Count - 1].BreakAfter = true;
            group.LegacyPoints = line;
            group.LegacySeg = seg;
        }

        // endshape=LOD,[MATERIÁL](x,y,z,u,v)... - DynaTrax 0.52 (endShapeTable, generateEnd):
        //  - bod s 5 hodnotami = (x,y,z,u,v), jiný počet hodnot zopakuje předchozí bod,
        //  - UV jsou přímo u,v z bodu (parametry tagu ani opakování materiálu se nepoužijí),
        //  - každé 3 body = 1 trojúhelník, tečky nemají vliv, body nemají endflag.
        private static void ParseEndShapeIntoGroup(string geometry, DppGroup group, Dictionary<string, LegacyMaterial> materials, LegacySegOptions seg, string objectName, Dictionary<string, int> vtxStates)
        {
            List<DppVertex> pts = new List<DppVertex>();
            float px = 0f, py = 0f, pz = 0f, pu = 0f, pv = 0f;
            MatchCollection tags = Regex.Matches(geometry, @"\[([^\]]+)\]");
            for (int i = 0; i < tags.Count; i++)
            {
                string matId = SplitCsv(tags[i].Groups[1].Value)[0].Trim();
                LegacyMaterial lm;
                if (!materials.TryGetValue(matId, out lm)) throw new InvalidDataException(string.Format(Inv,Localizer.T("Geometrie odkazuje na nedefinovaný materiál [{0}]."),matId));
                int light = lm.Material.LightMaterial != int.MinValue ? lm.Material.LightMaterial : -5;
                string vsKey = objectName + "|" + light.ToString(Inv);
                int vtxState;
                if (!vtxStates.TryGetValue(vsKey, out vtxState)) { vtxState = vtxStates.Count; vtxStates[vsKey] = vtxState; }

                int start = tags[i].Index + tags[i].Length;
                int end = i + 1 < tags.Count ? tags[i + 1].Index : geometry.Length;
                foreach (Match tm in Regex.Matches(geometry.Substring(start, end - start), @"\(([^()]*)\)"))
                {
                    List<string> vals = SplitCsv(tm.Groups[1].Value);
                    if (vals.Count == 5)
                    {
                        px = ParseFloat(vals[0], "X"); py = ParseFloat(vals[1], "Y"); pz = ParseFloat(vals[2], "Z");
                        pu = ParseFloat(vals[3], "U"); pv = ParseFloat(vals[4], "V");
                    }
                    else if (vals.Count == 2)
                        throw new InvalidDataException(string.Format(Inv,Localizer.T("Bod ({0}) odkazuje do tabulky bodů, to zatím není podporováno."),tm.Groups[1].Value));
                    DppVertex v = new DppVertex();
                    v.X = px; v.Y = py; v.Z = pz; v.U = pu; v.V = pv; v.HasUv = true;
                    v.HasUvRule = true; v.UvRepeatA = float.NaN; v.UvRepeatB = float.NaN; v.UvInvertAlongV = false;
                    v.LegacyMaterial = matId; v.LegacyLight = light; v.LegacyVtxState = vtxState;
                    pts.Add(v);
                }
            }
            group.LegacyPoints = pts;
            group.LegacySeg = seg;
            group.LegacyEndShape = true;
        }

        private static DppPrimitive CloneLegacyPrimitiveSettings(DppPrimitive s)
        {
            DppPrimitive p = new DppPrimitive();
            p.MaterialRef = s.MaterialRef;
            p.Kind = s.Kind; p.HasKind = s.HasKind;
            p.SubType = s.SubType; p.HasSubType = s.HasSubType;
            p.RepeatA = s.RepeatA; p.RepeatB = s.RepeatB; p.InvertAlongV = s.InvertAlongV;
            p.LegacySeg = s.LegacySeg;
            p.TessellationAngle = s.TessellationAngle; p.Param35 = s.Param35; p.Param36 = s.Param36;
            return p;
        }

        private static Dictionary<string, LegacyMaterial> ParseMaterials(string text)
        {
            Dictionary<string, LegacyMaterial> result = new Dictionary<string, LegacyMaterial>(StringComparer.OrdinalIgnoreCase);
            foreach (Match m in Regex.Matches(text, @"(?im)^\s*material\s*=\s*([^\s(]+)\s*\(([^\r\n]*)\)\s*$"))
            {
                string id = m.Groups[1].Value.Trim();
                List<string> a = SplitCsv(m.Groups[2].Value);
                if (a.Count < 4) throw new InvalidDataException(string.Format(Inv,Localizer.T("Neplatná definice material={0}."),id));
                LegacyMaterial lm = new LegacyMaterial(); lm.Id = id;
                lm.Material.Id = id;
                lm.Material.Texture = Unquote(a[0].Trim());
                float mip;
                if (a.Count > 1 && float.TryParse(a[1].Trim(), NumberStyles.Float, Inv, out mip)) lm.Material.MipBias = mip;
                lm.Material.Shader = a.Count > 2 ? a[2].Trim() : "TexDiff";
                lm.Material.Filter = a.Count > 3 ? a[3].Trim() : "LinearMipLinear";
                lm.Material.FromLegacyProfile = true;
                // DynaTrax 0.52: material=ID (image,mipbias,shader,filter,lighting,alphatest,zbuffer,uscale,vscale)
                if (a.Count > 4) lm.Material.LightMaterial = LegacyLighting(id, a[4]);
                if (a.Count > 5) lm.Material.AlphaTestMode = LegacyAlphaTest(id, a[5]);
                if (a.Count > 6) lm.Material.Flags = LegacyZBuffer(id, a[6]);
                if (a.Count > 8)
                {
                    float ra, rb;
                    if (float.TryParse(a[7].Trim(), NumberStyles.Float, Inv, out ra) && ra > 0.0001f) lm.RepeatA = ra;
                    if (float.TryParse(a[8].Trim(), NumberStyles.Float, Inv, out rb) && rb > 0.0001f) lm.RepeatB = rb;
                }
                result[id] = lm;
            }
            return result;
        }

        // Mapování přesně podle DynaTrax 0.52; neznámá hodnota je v DynaTraxu chyba profilu.
        private static int LegacyLighting(string id, string value)
        {
            switch (value.Trim().ToLowerInvariant())
            {
                case "optspecular0": return -5;
                case "optspecular25": return -6;
                case "optspecular750": return -7;
                case "optfullbright": return -8;
                case "cruciform": return -9;
                case "cruciformlong": return -10;
                case "opthalfbright": return -11;
                case "darkshade": return -12;
            }
            throw new InvalidDataException(string.Format(Inv,Localizer.T("Materiál {0}: neznámý typ osvětlení '{1}'."),id,value.Trim()));
        }

        private static int LegacyAlphaTest(string id, string value)
        {
            switch (value.Trim().ToLowerInvariant())
            {
                case "none": return 0;
                case "trans": return 1;
            }
            throw new InvalidDataException(string.Format(Inv,Localizer.T("Materiál {0}: neplatný alpha test '{1}' (má být none nebo trans)."),id,value.Trim()));
        }

        private static int LegacyZBuffer(string id, string value)
        {
            switch (value.Trim().ToLowerInvariant())
            {
                case "none": return 0;
                case "normal": return 1;
                case "write": return 2;
                case "test": return 3;
            }
            throw new InvalidDataException(string.Format(Inv,Localizer.T("Materiál {0}: neplatný z-buffer '{1}' (má být none, normal, write nebo test)."),id,value.Trim()));
        }

        private static Dictionary<string, string> ParseVariables(string text)
        {
            Dictionary<string, string> result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (!line.StartsWith("$", StringComparison.Ordinal)) continue;
                int eq = line.IndexOf('='); if (eq <= 1) continue;
                string key = line.Substring(0, eq).Trim();
                string value = line.Substring(eq + 1).Trim();
                if (value.StartsWith("\"", StringComparison.Ordinal))
                {
                    StringBuilder b = new StringBuilder();
                    string cur = value;
                    bool done = false;
                    while (true)
                    {
                        int last = FindClosingQuote(cur, 1);
                        if (last >= 0) { b.Append(cur.Substring(1, last - 1)); done = true; break; }
                        b.Append(cur.Substring(1));
                        // Staré profily (default, tex_Tr321, Tor_mostowy, Tor_z_odb) mají
                        // chybějící koncovou uvozovku. DynaTrax je bere jako ukončené na konci
                        // řádku. Pokračujeme jen tehdy, když další řádek je zjevně geometrie.
                        string next = i + 1 < lines.Length ? lines[i + 1].Trim() : "";
                        if (next.Length == 0 || "[(.".IndexOf(next[0]) < 0) { done = true; break; }
                        if (++i >= lines.Length) break;
                        b.Append(' '); cur = "\"" + lines[i].Trim();
                    }
                    if (!done) throw new InvalidDataException(string.Format(Inv,Localizer.T("Neukončená proměnná {0} v .profile."),key));
                    result[key] = b.ToString();
                }
                else result[key] = Unquote(value);
            }
            return result;
        }

        private static int FindClosingQuote(string s, int start)
        {
            bool escape = false;
            for (int i = start; i < s.Length; i++)
            {
                char c = s[i];
                if (escape) { escape = false; continue; }
                if (c == '\\') { escape = true; continue; }
                if (c == '"') return i;
            }
            return -1;
        }

        private static string ResolveGeometry(string expr, Dictionary<string, string> variables)
        {
            expr = expr.Trim();
            if (expr.StartsWith("$", StringComparison.Ordinal))
            {
                string v; return variables.TryGetValue(expr, out v) ? v : "";
            }
            return Unquote(expr);
        }

        private static List<TextBlock> FindBlocks(string text, string keyword)
        {
            List<TextBlock> blocks = new List<TextBlock>();
            Regex re = new Regex(@"(?im)^\s*" + Regex.Escape(keyword) + @"\s+([^\s{]+)\s*\{");
            int search = 0;
            while (search < text.Length)
            {
                Match m = re.Match(text, search); if (!m.Success) break;
                int open = text.IndexOf('{', m.Index + m.Length - 1); if (open < 0) break;
                int close = MatchBrace(text, open); if (close < 0) throw new InvalidDataException(string.Format(Inv,Localizer.T("Neuzavřený blok {0} {1}."),keyword,m.Groups[1].Value));
                blocks.Add(new TextBlock { Id = m.Groups[1].Value.Trim(), Body = text.Substring(open + 1, close - open - 1), BodyStart = open + 1, BodyEnd = close });
                search = close + 1;
            }
            return blocks;
        }

        private static int MatchBrace(string s, int open)
        {
            int depth = 0; bool quote = false; bool escape = false;
            for (int i = open; i < s.Length; i++)
            {
                char c = s[i];
                if (quote)
                {
                    if (escape) { escape = false; continue; }
                    if (c == '\\') { escape = true; continue; }
                    if (c == '"') quote = false;
                    continue;
                }
                if (c == '"') { quote = true; continue; }
                if (c == '{') depth++;
                else if (c == '}') { depth--; if (depth == 0) return i; }
            }
            return -1;
        }

        private static string ReadScalar(string text, string key)
        {
            Match m = Regex.Match(text, @"(?im)^\s*" + Regex.Escape(key) + @"\s*=\s*([^\r\n]+?)\s*$");
            return m.Success ? Unquote(m.Groups[1].Value.Trim()) : "";
        }

        private static double ReadDouble(string text, string key, double def)
        {
            double v; return double.TryParse(ReadScalar(text, key), NumberStyles.Float, Inv, out v) ? v : def;
        }

        private static List<double> ParseNumberList(string s)
        {
            List<double> r = new List<double>();
            foreach (string x in s.Split(',')) { double v; if (double.TryParse(x.Trim(), NumberStyles.Float, Inv, out v)) r.Add(v); }
            return r;
        }

        private static List<string> SplitCsv(string s)
        {
            List<string> r = new List<string>(); StringBuilder b = new StringBuilder(); bool quote = false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '"') { quote = !quote; b.Append(c); }
                else if (c == ',' && !quote) { r.Add(b.ToString().Trim()); b.Length = 0; }
                else b.Append(c);
            }
            r.Add(b.ToString().Trim()); return r;
        }

        private static float ParseFloat(string s, string field)
        {
            float v; if (!float.TryParse(s.Trim(), NumberStyles.Float, Inv, out v)) throw new InvalidDataException(string.Format(Inv,Localizer.T("Neplatná hodnota {0}='{1}' ve starém DynaTrax profilu."),field,s.Trim()));
            return v;
        }

        // Ekvivalent VB Conversion.Val, kterým DynaTrax čte čísla: přečte číslo ze začátku
        // řetězce a zbytek ignoruje; neplatný vstup = 0.
        private static double VbVal(string s)
        {
            s = (s ?? "").Trim();
            Match m = Regex.Match(s, @"^[+-]?(\d+\.?\d*|\.\d+)([eE][+-]?\d+)?");
            double v;
            return m.Success && double.TryParse(m.Value, NumberStyles.Float, Inv, out v) ? v : 0.0;
        }

        private static string Unquote(string s)
        {
            s = (s ?? "").Trim();
            if (s.Length >= 2 && s[0] == '"' && s[s.Length - 1] == '"') return s.Substring(1, s.Length - 2);
            return s;
        }

        private static string SanitizeId(string s)
        {
            if (string.IsNullOrEmpty(s)) return "legacy_profile";
            StringBuilder b = new StringBuilder();
            foreach (char c in s) b.Append(char.IsLetterOrDigit(c) || c == '_' || c == '-' ? c : '_');
            return b.ToString().Trim('_');
        }
    }
}
