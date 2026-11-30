using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace MstsDynamicTrackConverter
{
    internal sealed class DppNode
    {
        public uint Tag;
        public byte[] Payload;
    }

    public static class DppReader
    {
        private static uint U32(byte[] b, int o) { return BitConverter.ToUInt32(b, o); }
        private static int I32(byte[] b, int o) { return BitConverter.ToInt32(b, o); }
        private static float F32(byte[] b, int o) { return BitConverter.ToSingle(b, o); }

        private static List<DppNode> ReadNodes(byte[] data, int start, int end)
        {
            List<DppNode> list = new List<DppNode>();
            int p = start;
            while (p + 8 <= end)
            {
                uint tag = U32(data, p);
                uint len = U32(data, p + 4);
                p += 8;
                if (len > int.MaxValue || p + (int)len > end) break;
                byte[] payload = new byte[(int)len];
                Buffer.BlockCopy(data, p, payload, 0, (int)len);
                p += (int)len;
                list.Add(new DppNode { Tag = tag, Payload = payload });
            }
            return list;
        }

        private static List<DppNode> ObjectChildren(DppNode n)
        {
            if (n == null || n.Payload == null || n.Payload.Length < 1 || n.Payload[0] != 0) return new List<DppNode>();
            return ReadNodes(n.Payload, 1, n.Payload.Length);
        }

        private static List<DppNode> ListChildren(DppNode n)
        {
            List<DppNode> result = new List<DppNode>();
            if (n == null || n.Payload == null || n.Payload.Length < 5 || n.Payload[0] != 0) return result;
            uint count = U32(n.Payload, 1);
            int p = 5;
            for (uint i = 0; i < count && p + 8 <= n.Payload.Length; i++)
            {
                uint tag = U32(n.Payload, p);
                uint len = U32(n.Payload, p + 4);
                p += 8;
                if (len > int.MaxValue || p + (int)len > n.Payload.Length) break;
                byte[] payload = new byte[(int)len];
                Buffer.BlockCopy(n.Payload, p, payload, 0, (int)len);
                p += (int)len;
                result.Add(new DppNode { Tag = tag, Payload = payload });
            }
            return result;
        }

        private static DppNode First(List<DppNode> nodes, uint tag)
        {
            foreach (DppNode n in nodes) if (n.Tag == tag) return n;
            return null;
        }

        private static string Str(DppNode n)
        {
            if (n == null || n.Payload == null || n.Payload.Length < 5 || n.Payload[0] != 0) return "";
            int byteCount = I32(n.Payload, 1);
            if (byteCount <= 0 || 5 + byteCount > n.Payload.Length) return "";
            return Encoding.Unicode.GetString(n.Payload, 5, byteCount).TrimEnd('\0');
        }

        private static float Float(DppNode n, float def)
        {
            if (n == null || n.Payload == null || n.Payload.Length < 5 || n.Payload[0] != 0) return def;
            return F32(n.Payload, 1);
        }

        private static int Int(DppNode n, int def)
        {
            if (n == null || n.Payload == null || n.Payload.Length < 5 || n.Payload[0] != 0) return def;
            return I32(n.Payload, 1);
        }

        private static int ByteVal(DppNode n, int def)
        {
            if (n == null || n.Payload == null || n.Payload.Length < 2 || n.Payload[0] != 0) return def;
            return n.Payload[1];
        }

        private static byte[] InflateZlib(byte[] compressed)
        {
            if (compressed.Length < 6) throw new InvalidDataException(Localizer.T("Zlib blok je příliš krátký."));
            int start = 2;
            int end = compressed.Length - 4; // Adler32 trailer
            if ((compressed[1] & 0x20) != 0) start += 4; // preset dictionary id
            if (start >= end) throw new InvalidDataException(Localizer.T("Neplatný zlib blok."));
            using (MemoryStream src = new MemoryStream(compressed, start, end - start, false))
            using (DeflateStream ds = new DeflateStream(src, CompressionMode.Decompress))
            using (MemoryStream dst = new MemoryStream())
            {
                ds.CopyTo(dst);
                return dst.ToArray();
            }
        }

        public static DppPackage Load(string path)
        {
            byte[] file = File.ReadAllBytes(path);
            if (file.Length < 32) throw new InvalidDataException(Localizer.T("Soubor je příliš krátký pro DynaTrax DPP."));
            byte[] sig = new byte[] { 0xFF, 0xFE, 0x44, 0x54, 0x58, 0x5F, 0x50, 0x50 };
            for (int i = 0; i < sig.Length; i++) if (file[i] != sig[i]) throw new InvalidDataException(Localizer.T("Neznámá hlavička DPP (očekáváno DTX_PP)."));
            int uncSize = I32(file, 8);
            int compSize = I32(file, 12);
            if (uncSize <= 0 || compSize <= 0 || 16 + compSize + 16 > file.Length) throw new InvalidDataException(Localizer.T("Neplatné délky v DPP hlavičce."));
            byte[] comp = new byte[compSize];
            Buffer.BlockCopy(file, 16, comp, 0, compSize);
            byte[] data = InflateZlib(comp);
            byte[] expectedMd5 = new byte[16];
            Buffer.BlockCopy(file, 16 + compSize, expectedMd5, 0, 16);
            byte[] actualMd5;
            using (MD5 md5 = MD5.Create()) actualMd5 = md5.ComputeHash(data);
            bool md5ok = true;
            for (int i = 0; i < 16; i++) if (expectedMd5[i] != actualMd5[i]) md5ok = false;
            if (data.Length != uncSize) throw new InvalidDataException(string.Format(Localizer.T("DPP se rozbalil na {0} B, hlavička uvádí {1} B."), data.Length, uncSize));

            List<DppNode> roots = ReadNodes(data, 0, data.Length);
            DppNode root = null;
            foreach (DppNode n in roots) if (n.Tag == 1) { root = n; break; }
            if (root == null) throw new InvalidDataException(Localizer.T("DPP neobsahuje kořenový objekt tag 1."));
            List<DppNode> rootChildren = ObjectChildren(root);

            DppPackage pkg = new DppPackage();
            pkg.FilePath = path;
            pkg.Md5Valid = md5ok;
            pkg.UncompressedSize = uncSize;

            DppNode info = First(rootChildren, 2);
            List<DppNode> infoChildren = ObjectChildren(info);
            pkg.Id = Str(First(infoChildren, 3));
            pkg.Name = Str(First(infoChildren, 4));
            pkg.Email = Str(First(infoChildren, 5));
            pkg.Url = Str(First(infoChildren, 7));
            pkg.Gauge = Float(First(infoChildren, 8), 1.435f);

            DppNode author = First(rootChildren, 10);
            List<DppNode> authorChildren = ObjectChildren(author);
            pkg.Author = Str(First(authorChildren, 4));
            if (string.IsNullOrEmpty(pkg.Email)) pkg.Email = Str(First(authorChildren, 5));

            DppNode profiles = First(rootChildren, 12);
            foreach (DppNode pn in ListChildren(profiles))
            {
                if (pn.Tag != 13) continue;
                DppProfile p = ParseProfile(pn);
                p.Package = pkg;
                pkg.Profiles.Add(p);
            }
            return pkg;
        }

        private static DppProfile ParseProfile(DppNode n)
        {
            List<DppNode> c = ObjectChildren(n);
            DppProfile p = new DppProfile();
            p.Id = Str(First(c, 3));
            p.Name = Str(First(c, 4));
            p.BaseRef = Str(First(c, 14));

            DppNode mats = First(c, 15);
            foreach (DppNode mn in ListChildren(mats)) if (mn.Tag == 18) p.Materials.Add(ParseMaterial(mn));

            DppNode groups = First(c, 16);
            foreach (DppNode gn in ListChildren(groups)) if (gn.Tag == 26) p.Groups.Add(ParseGroup(gn));

            DppNode lods = First(c, 17);
            foreach (DppNode ln in ListChildren(lods)) if (ln.Tag == 58) p.Lods.Add(ParseLod(ln));
            return p;
        }

        private static DppMaterial ParseMaterial(DppNode n)
        {
            List<DppNode> c = ObjectChildren(n);
            DppMaterial m = new DppMaterial();
            m.Id = Str(First(c, 4));
            m.BaseRef = Str(First(c, 14));
            string s;
            s = Str(First(c, 19)); if (!string.IsNullOrEmpty(s)) m.Shader = s;
            s = Str(First(c, 20)); if (!string.IsNullOrEmpty(s)) m.Filter = s;
            s = Str(First(c, 21)); if (!string.IsNullOrEmpty(s)) m.Texture = s;
            DppNode n22 = First(c, 22); if (n22 != null) m.LightMaterial = Int(n22, int.MinValue);
            // Tag 23 odpovídá ZBufMode v prim_state (ověřeno proti DynaTrax DB3 a US1HE).
            DppNode n23 = First(c, 23); if (n23 != null) m.Flags = ByteVal(n23, Int(n23, int.MinValue));
            // Tag 24 odpovídá AlphaTestMode z původního DynaTrax profilu.
            DppNode n24 = First(c, 24); if (n24 != null) m.AlphaTestMode = ByteVal(n24, Int(n24, int.MinValue));
            DppNode n25 = First(c, 25); if (n25 != null) m.MipBias = Float(n25, float.NaN);
            return m;
        }

        private static DppGroup ParseGroup(DppNode n)
        {
            List<DppNode> c = ObjectChildren(n);
            DppGroup g = new DppGroup();
            g.Id = Str(First(c, 4));
            g.BaseRef = Str(First(c, 14));
            DppNode gd = First(c, 48); if (gd != null) { g.Disabled = ByteVal(gd, 0) != 0; g.HasDisabled = true; }
            DppNode prims = First(c, 29);
            foreach (DppNode pn in ListChildren(prims)) if (pn.Tag == 30) g.Primitives.Add(ParsePrimitive(pn));
            return g;
        }

        private static DppPrimitive ParsePrimitive(DppNode n)
        {
            List<DppNode> c = ObjectChildren(n);
            DppPrimitive p = new DppPrimitive();
            p.Id = Str(First(c, 4));
            p.BaseRef = Str(First(c, 14));
            p.MaterialRef = Str(First(c, 18));
            DppNode pk = First(c, 41); if (pk != null) { p.Kind = ByteVal(pk, Int(pk, 0)); p.HasKind = true; }
            DppNode ps = First(c, 9); if (ps != null) { p.SubType = ByteVal(ps, Int(ps, 0)); p.HasSubType = true; }
            DppNode pd = First(c, 48); if (pd != null) { p.Disabled = ByteVal(pd, 0) != 0; p.HasDisabled = true; }
            p.RepeatA = Float(First(c, 38), float.NaN);
            p.RepeatB = Float(First(c, 39), float.NaN);
            p.Param35 = Float(First(c, 35), float.NaN);
            p.Param36 = Float(First(c, 36), float.NaN);
            p.TessellationAngle = Float(First(c, 37), float.NaN);
            DppNode mx = First(c, 46); if (mx != null) { p.MirrorX = ByteVal(mx, 0) != 0; p.HasMirrorX = true; }
            DppNode mz = First(c, 47); if (mz != null) { p.MirrorZ = ByteVal(mz, 0) != 0; p.HasMirrorZ = true; }
            p.Offset = Float(First(c, 49), float.NaN);
            p.Interval = Float(First(c, 50), float.NaN);
            DppNode verts = First(c, 42);
            foreach (DppNode vn in ListChildren(verts)) if (vn.Tag == 43) p.Vertices.Add(ParseVertex(vn));
            return p;
        }

        private static DppVertex ParseVertex(DppNode n)
        {
            DppVertex v = new DppVertex();
            if (n.Payload == null || n.Payload.Length < 13 || n.Payload[0] != 0) return v;
            v.X = F32(n.Payload, 1); v.Y = F32(n.Payload, 5); v.Z = F32(n.Payload, 9);
            List<DppNode> extra = ReadNodes(n.Payload, 13, n.Payload.Length);
            foreach (DppNode e in extra)
            {
                if (e.Tag == 44)
                {
                    DppNode uv = First(ObjectChildren(e), 45);
                    if (uv != null && uv.Payload != null && uv.Payload.Length >= 9 && uv.Payload[0] == 0)
                    {
                        v.U = F32(uv.Payload, 1); v.V = F32(uv.Payload, 5); v.HasUv = true;
                    }
                }
                else if (e.Tag == 31) v.BreakAfter = ByteVal(e, 0) != 0;
            }
            return v;
        }

        private static DppLod ParseLod(DppNode n)
        {
            List<DppNode> c = ObjectChildren(n);
            DppLod l = new DppLod();
            l.Id = Str(First(c, 4));
            l.BaseRef = Str(First(c, 14));
            DppNode ld = First(c, 59); if (ld != null) { l.Distance = Float(ld, 2000f); l.HasDistance = true; }
            DppNode lq = First(c, 60); if (lq != null) { l.Quality = ByteVal(lq, Int(lq, 100)); l.HasQuality = true; }
            DppNode ldrop = First(c, 48); if (ldrop != null) { l.Disabled = ByteVal(ldrop, 0) != 0; l.HasDisabled = true; }
            DppNode sos = First(c, 51);
            foreach (DppNode sn in ListChildren(sos))
            {
                if (sn.Tag != 52) continue;
                List<DppNode> sc = ObjectChildren(sn);
                DppLodSubObject so = new DppLodSubObject();
                so.Id = Str(First(sc, 4));
                so.ParentRef = Str(First(sc, 53));
                DppNode sod = First(sc, 48); if (sod != null) { so.Disabled = ByteVal(sod, 0) != 0; so.HasDisabled = true; }
                DppNode sor = First(sc, 55);
                if (sor != null && sor.Payload != null && sor.Payload.Length >= 13 && sor.Payload[0] == 0)
                { so.OriginX = F32(sor.Payload, 1); so.OriginY = F32(sor.Payload, 5); so.OriginZ = F32(sor.Payload, 9); so.HasOrigin = true; }
                DppNode refs = First(sc, 56);
                foreach (DppNode rn in ListChildren(refs))
                {
                    if (rn.Tag != 57) continue;
                    List<DppNode> rc = ObjectChildren(rn);
                    DppNode rd = First(rc, 48);
                    so.Groups.Add(new DppLodRef { GroupId = Str(First(rc, 4)), Disabled = rd != null && ByteVal(rd, 0) != 0, HasDisabled = rd != null });
                }
                l.SubObjects.Add(so);
            }
            return l;
        }
    }

    public sealed class DppCatalog
    {
        public readonly List<DppPackage> Packages = new List<DppPackage>();

        public void Add(DppPackage p)
        {
            for (int i = Packages.Count - 1; i >= 0; i--) if (string.Equals(Packages[i].FilePath, p.FilePath, StringComparison.OrdinalIgnoreCase)) Packages.RemoveAt(i);
            Packages.Add(p);
        }

        public DppProfile FindProfile(DppPackage preferred, string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            string profileId = id;
            int dot = id.IndexOf('.');
            if (dot > 0) profileId = id.Substring(0, dot);
            if (preferred != null)
                foreach (DppProfile p in preferred.Profiles) if (string.Equals(p.Id, profileId, StringComparison.OrdinalIgnoreCase)) return p;
            foreach (DppPackage pkg in Packages)
                foreach (DppProfile p in pkg.Profiles) if (string.Equals(p.Id, profileId, StringComparison.OrdinalIgnoreCase)) return p;
            return null;
        }

        public DppProfile Resolve(DppProfile source)
        {
            return Resolve(source, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        }

        private DppProfile Resolve(DppProfile source, HashSet<string> stack)
        {
            if (source == null) return null;
            string key = (source.Package == null ? "" : source.Package.Id) + ":" + source.Id;
            if (stack.Contains(key)) throw new InvalidDataException(Localizer.T("Cyklická dědičnost DPP profilu: ") + key);
            stack.Add(key);

            DppProfile result = new DppProfile();
            result.Package = source.Package; result.Id = source.Id; result.Name = source.Name; result.BaseRef = source.BaseRef;

            // Plná dědičnost profilu (např. DR2 -> DB1, DB4 -> DB3).
            if (!string.IsNullOrEmpty(source.BaseRef))
            {
                DppProfile bp = FindProfile(source.Package, source.BaseRef);
                if (bp != null)
                {
                    DppProfile b = Resolve(bp, stack);
                    CopyProfileContent(b, result);
                }
            }

            // Některé profily (typicky DB3) nemají BaseRef na úrovni profilu, ale jejich
            // skupiny/LOD odkazují přímo na db1_1t.*. Materiály pak obsahují pouze rozdíly
            // (např. jinou texturu). Vezmeme proto stejnojmenné materiály z externích
            // referencovaných profilů jako výchozí hodnoty ještě před lokálním overlayem.
            MergeReferencedMaterialDefaults(result, source, stack);

            MergeMaterials(result, source);
            MergeGroups(result, source, stack);
            MergeLods(result, source, stack);
            ResolveLocalReferences(result);
            stack.Remove(key);
            return result;
        }

        private static void CopyProfileContent(DppProfile src, DppProfile dst)
        {
            foreach (DppMaterial m in src.Materials) dst.Materials.Add(m.Clone());
            foreach (DppGroup g in src.Groups) dst.Groups.Add(g.Clone());
            foreach (DppLod l in src.Lods) dst.Lods.Add(l.Clone());
        }

        private void MergeReferencedMaterialDefaults(DppProfile dst, DppProfile src, HashSet<string> stack)
        {
            HashSet<string> ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrEmpty(src.BaseRef)) AddReferenceProfileId(src.Package, src.BaseRef, ids);
            foreach (DppGroup g in src.Groups)
            {
                AddReferenceProfileId(src.Package, g.BaseRef, ids);
                foreach (DppPrimitive p in g.Primitives) AddReferenceProfileId(src.Package, p.BaseRef, ids);
            }
            foreach (DppLod l in src.Lods) AddReferenceProfileId(src.Package, l.BaseRef, ids);

            foreach (string id in ids)
            {
                if (string.Equals(id, src.Id, StringComparison.OrdinalIgnoreCase)) continue;
                DppProfile rp = FindProfile(src.Package, id);
                if (rp == null) continue;
                DppProfile rr = Resolve(rp, stack);
                foreach (DppMaterial m in rr.Materials)
                    if (dst.Materials.FindIndex(delegate(DppMaterial x) { return string.Equals(x.Id, m.Id, StringComparison.OrdinalIgnoreCase); }) < 0)
                        dst.Materials.Add(m.Clone());
            }
        }

        private void AddReferenceProfileId(DppPackage preferred, string reference, HashSet<string> ids)
        {
            if (string.IsNullOrEmpty(reference)) return;
            string[] parts = reference.Split('.');
            if (parts.Length < 2) return;
            DppProfile p = FindProfile(preferred, parts[0]);
            if (p != null) ids.Add(p.Id);
        }

        private static void MergeMaterials(DppProfile dst, DppProfile src)
        {
            foreach (DppMaterial m in src.Materials)
            {
                int idx = dst.Materials.FindIndex(delegate(DppMaterial x) { return string.Equals(x.Id, m.Id, StringComparison.OrdinalIgnoreCase); });
                DppMaterial nm = m.Clone();
                if (idx >= 0) dst.Materials[idx] = OverlayMaterial(dst.Materials[idx], nm); else dst.Materials.Add(nm);
            }
        }

        private static DppMaterial OverlayMaterial(DppMaterial b, DppMaterial c)
        {
            DppMaterial n = b == null ? new DppMaterial() : b.Clone(); n.Id = c.Id;
            if (!string.IsNullOrEmpty(c.BaseRef)) n.BaseRef = c.BaseRef;
            if (!string.IsNullOrEmpty(c.Shader)) n.Shader = c.Shader;
            if (!string.IsNullOrEmpty(c.Filter)) n.Filter = c.Filter;
            if (!string.IsNullOrEmpty(c.Texture)) n.Texture = c.Texture;
            if (c.LightMaterial != int.MinValue) n.LightMaterial = c.LightMaterial;
            if (c.Flags != int.MinValue) n.Flags = c.Flags;
            if (c.AlphaTestMode != int.MinValue) n.AlphaTestMode = c.AlphaTestMode;
            if (!float.IsNaN(c.MipBias)) n.MipBias = c.MipBias;
            if (c.FromLegacyProfile) n.FromLegacyProfile = true;
            return n;
        }

        private void MergeGroups(DppProfile dst, DppProfile src, HashSet<string> stack)
        {
            foreach (DppGroup g in src.Groups)
            {
                DppGroup baseG = null;
                if (!string.IsNullOrEmpty(g.BaseRef)) baseG = FindGroupByRef(dst, src.Package, g.BaseRef, stack);
                int idx = dst.Groups.FindIndex(delegate(DppGroup x) { return string.Equals(x.Id, g.Id, StringComparison.OrdinalIgnoreCase); });
                if (baseG == null && idx >= 0) baseG = dst.Groups[idx];
                DppGroup ng = baseG == null ? new DppGroup() : baseG.Clone();
                ng.Id = g.Id; ng.BaseRef = g.BaseRef;
                if (g.HasDisabled) { ng.Disabled = g.Disabled; ng.HasDisabled = true; }
                if (g.LegacyPoints != null) { ng.LegacyPoints = new List<DppVertex>(); foreach (DppVertex v in g.LegacyPoints) ng.LegacyPoints.Add(v.Clone()); ng.LegacySeg = g.LegacySeg; ng.LegacyObject = g.LegacyObject; ng.LegacyEndShape = g.LegacyEndShape; }

                foreach (DppPrimitive p in g.Primitives)
                {
                    DppPrimitive baseP = null;
                    if (!string.IsNullOrEmpty(p.BaseRef)) baseP = FindPrimitiveByRef(dst, ng, src.Package, p.BaseRef, stack);
                    int pi = ng.Primitives.FindIndex(delegate(DppPrimitive x) { return string.Equals(x.Id, p.Id, StringComparison.OrdinalIgnoreCase); });
                    if (baseP == null && pi >= 0) baseP = ng.Primitives[pi];
                    DppPrimitive np = OverlayPrimitive(baseP, p);
                    if (pi >= 0) ng.Primitives[pi] = np; else ng.Primitives.Add(np);
                }
                if (idx >= 0) dst.Groups[idx] = ng; else dst.Groups.Add(ng);
            }
        }

        private static DppPrimitive OverlayPrimitive(DppPrimitive b, DppPrimitive c)
        {
            DppPrimitive n = b == null ? new DppPrimitive() : b.Clone();
            n.Id = c.Id;
            if (!string.IsNullOrEmpty(c.BaseRef)) n.BaseRef = c.BaseRef;
            if (!string.IsNullOrEmpty(c.MaterialRef)) n.MaterialRef = c.MaterialRef;
            if (c.HasKind) { n.Kind = c.Kind; n.HasKind = true; }
            if (c.HasSubType) { n.SubType = c.SubType; n.HasSubType = true; }
            if (c.HasDisabled) { n.Disabled = c.Disabled; n.HasDisabled = true; }
            if (!float.IsNaN(c.RepeatA)) n.RepeatA = c.RepeatA;
            if (!float.IsNaN(c.RepeatB)) n.RepeatB = c.RepeatB;
            if (!float.IsNaN(c.Param35)) n.Param35 = c.Param35;
            if (!float.IsNaN(c.Param36)) n.Param36 = c.Param36;
            if (!float.IsNaN(c.TessellationAngle)) n.TessellationAngle = c.TessellationAngle;
            if (c.InvertAlongV) n.InvertAlongV = true;
            if (c.LegacySeg != null) n.LegacySeg = c.LegacySeg;
            if (c.HasMirrorX) { n.MirrorX = c.MirrorX; n.HasMirrorX = true; }
            if (c.HasMirrorZ) { n.MirrorZ = c.MirrorZ; n.HasMirrorZ = true; }
            if (!float.IsNaN(c.Offset)) n.Offset = c.Offset;
            if (!float.IsNaN(c.Interval)) n.Interval = c.Interval;
            if (c.Vertices.Count > 0)
            {
                n.Vertices.Clear(); foreach (DppVertex v in c.Vertices) n.Vertices.Add(v.Clone());
            }
            return n;
        }

        private void MergeLods(DppProfile dst, DppProfile src, HashSet<string> stack)
        {
            foreach (DppLod l in src.Lods)
            {
                DppLod baseL = null;
                if (!string.IsNullOrEmpty(l.BaseRef)) baseL = FindLodByRef(dst, src.Package, l.BaseRef, stack);
                int idx = dst.Lods.FindIndex(delegate(DppLod x) { return string.Equals(x.Id, l.Id, StringComparison.OrdinalIgnoreCase); });
                if (baseL == null && idx >= 0) baseL = dst.Lods[idx];
                DppLod nl = OverlayLod(baseL, l);
                if (idx >= 0) dst.Lods[idx] = nl; else dst.Lods.Add(nl);
            }
        }

        private static DppLod OverlayLod(DppLod b, DppLod c)
        {
            DppLod n = b == null ? new DppLod() : b.Clone();
            n.Id = c.Id; if (!string.IsNullOrEmpty(c.BaseRef)) n.BaseRef = c.BaseRef;
            if (c.HasDistance) { n.Distance = c.Distance; n.HasDistance = true; }
            if (c.HasQuality) { n.Quality = c.Quality; n.HasQuality = true; }
            if (c.LegacyIndex >= 0) { n.LegacyDegrade = c.LegacyDegrade; n.LegacyIndex = c.LegacyIndex; }
            if (c.HasDisabled) { n.Disabled = c.Disabled; n.HasDisabled = true; }

            foreach (DppLodSubObject cs in c.SubObjects)
            {
                int si = n.SubObjects.FindIndex(delegate(DppLodSubObject x) { return string.Equals(x.Id, cs.Id, StringComparison.OrdinalIgnoreCase); });
                DppLodSubObject ns = si >= 0 ? n.SubObjects[si].Clone() : new DppLodSubObject();
                ns.Id = cs.Id;
                if (!string.IsNullOrEmpty(cs.ParentRef)) ns.ParentRef = cs.ParentRef;
                if (cs.HasDisabled) { ns.Disabled = cs.Disabled; ns.HasDisabled = true; }
                if (cs.HasOrigin) { ns.OriginX = cs.OriginX; ns.OriginY = cs.OriginY; ns.OriginZ = cs.OriginZ; ns.HasOrigin = true; }

                // Prázdný seznam v odvozeném DPP znamená "ponech odkazy rodiče".
                // Jsou-li odkazy uvedeny, přepíšeme/rozšíříme je podle GroupId.
                foreach (DppLodRef cr in cs.Groups)
                {
                    int ri = ns.Groups.FindIndex(delegate(DppLodRef x) { return string.Equals(x.GroupId, cr.GroupId, StringComparison.OrdinalIgnoreCase); });
                    DppLodRef nr = ri >= 0 ? new DppLodRef { GroupId = ns.Groups[ri].GroupId, Disabled = ns.Groups[ri].Disabled, HasDisabled = ns.Groups[ri].HasDisabled } : new DppLodRef();
                    nr.GroupId = cr.GroupId;
                    if (cr.HasDisabled) { nr.Disabled = cr.Disabled; nr.HasDisabled = true; }
                    if (ri >= 0) ns.Groups[ri] = nr; else ns.Groups.Add(nr);
                }
                if (si >= 0) n.SubObjects[si] = ns; else n.SubObjects.Add(ns);
            }
            return n;
        }

        private void ResolveLocalReferences(DppProfile p)
        {
            Dictionary<string,DppMaterial> original = new Dictionary<string,DppMaterial>(StringComparer.OrdinalIgnoreCase);
            foreach (DppMaterial m in p.Materials) if (!string.IsNullOrEmpty(m.Id)) original[m.Id] = m.Clone();
            foreach (DppMaterial m in p.Materials)
            {
                DppMaterial resolved = ResolveMaterialChain(m.Id, original, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                if (resolved != null) CopyMaterial(resolved, m);
            }
        }

        private static DppMaterial ResolveMaterialChain(string id, Dictionary<string,DppMaterial> all, HashSet<string> stack)
        {
            DppMaterial cur;
            if (string.IsNullOrEmpty(id) || !all.TryGetValue(id, out cur)) return null;
            if (!stack.Add(id)) throw new InvalidDataException(Localizer.T("Cyklická dědičnost DPP materiálu: ") + id);
            DppMaterial result = cur.Clone();
            if (!string.IsNullOrEmpty(cur.BaseRef))
            {
                string bid = LastPart(cur.BaseRef);
                DppMaterial b = ResolveMaterialChain(bid, all, stack);
                if (b != null) result = OverlayMaterial(b, cur);
            }
            stack.Remove(id);
            return result;
        }

        private static void CopyMaterial(DppMaterial src, DppMaterial dst)
        {
            dst.Id = src.Id; dst.BaseRef = src.BaseRef; dst.Shader = src.Shader; dst.Filter = src.Filter; dst.Texture = src.Texture; dst.LightMaterial = src.LightMaterial; dst.Flags = src.Flags; dst.AlphaTestMode = src.AlphaTestMode; dst.MipBias = src.MipBias; dst.FromLegacyProfile = src.FromLegacyProfile; dst.ExactRenderState = src.ExactRenderState;
        }

        private static string LastPart(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string[] p = s.Split('.'); return p[p.Length - 1];
        }

        private DppGroup FindGroupByRef(DppProfile local, DppPackage preferred, string reference, HashSet<string> stack)
        {
            if (string.IsNullOrEmpty(reference)) return null;
            string[] parts = reference.Split('.');
            if (parts.Length >= 2)
            {
                DppProfile rp = FindProfile(preferred, parts[0]);
                if (rp != null)
                {
                    DppProfile rr = Resolve(rp, stack);
                    string gid = parts[parts.Length - 1];
                    DppGroup eg = rr.Groups.Find(delegate(DppGroup x) { return string.Equals(x.Id, gid, StringComparison.OrdinalIgnoreCase); });
                    if (eg != null) return eg.Clone();
                }
            }
            string id = LastPart(reference);
            DppGroup g = local.Groups.Find(delegate(DppGroup x) { return string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase); });
            return g == null ? null : g.Clone();
        }

        private DppPrimitive FindPrimitiveByRef(DppProfile local, DppGroup current, DppPackage preferred, string reference, HashSet<string> stack)
        {
            if (string.IsNullOrEmpty(reference)) return null;
            string[] parts = reference.Split('.');
            string prim = parts[parts.Length - 1];

            if (parts.Length >= 3)
            {
                DppProfile rp = FindProfile(preferred, parts[0]);
                if (rp != null)
                {
                    DppProfile rr = Resolve(rp, stack);
                    string groupId = parts[parts.Length - 2];
                    DppGroup eg = rr.Groups.Find(delegate(DppGroup x) { return string.Equals(x.Id, groupId, StringComparison.OrdinalIgnoreCase); });
                    if (eg != null)
                    {
                        DppPrimitive ep = eg.Primitives.Find(delegate(DppPrimitive x) { return string.Equals(x.Id, prim, StringComparison.OrdinalIgnoreCase); });
                        if (ep != null) return ep.Clone();
                    }
                }
            }

            if (parts.Length >= 2)
            {
                string group = parts[parts.Length - 2];
                DppGroup g = local.Groups.Find(delegate(DppGroup x) { return string.Equals(x.Id, group, StringComparison.OrdinalIgnoreCase); });
                if (g != null)
                {
                    DppPrimitive q = g.Primitives.Find(delegate(DppPrimitive x) { return string.Equals(x.Id, prim, StringComparison.OrdinalIgnoreCase); });
                    if (q != null) return q.Clone();
                }
            }
            if (current != null)
            {
                DppPrimitive q = current.Primitives.Find(delegate(DppPrimitive x) { return string.Equals(x.Id, prim, StringComparison.OrdinalIgnoreCase); });
                if (q != null) return q.Clone();
            }
            foreach (DppGroup g in local.Groups)
            {
                DppPrimitive q = g.Primitives.Find(delegate(DppPrimitive x) { return string.Equals(x.Id, prim, StringComparison.OrdinalIgnoreCase); });
                if (q != null) return q.Clone();
            }
            return null;
        }

        private DppLod FindLodByRef(DppProfile local, DppPackage preferred, string reference, HashSet<string> stack)
        {
            if (string.IsNullOrEmpty(reference)) return null;
            string[] parts = reference.Split('.');
            if (parts.Length >= 2)
            {
                DppProfile rp = FindProfile(preferred, parts[0]);
                if (rp != null)
                {
                    DppProfile rr = Resolve(rp, stack);
                    string lid = parts[parts.Length - 1];
                    DppLod el = rr.Lods.Find(delegate(DppLod x) { return string.Equals(x.Id, lid, StringComparison.OrdinalIgnoreCase); });
                    if (el != null) return el.Clone();
                }
            }
            string id = LastPart(reference);
            DppLod l = local.Lods.Find(delegate(DppLod x) { return string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase); });
            return l == null ? null : l.Clone();
        }
    }
}
