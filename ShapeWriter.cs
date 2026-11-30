using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace MstsDynamicTrackConverter
{
    public static partial class ShapeGenerator
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        // Konzervativní limit podle dlouhodobě používaného MSTS/ORTS Blender exporteru.
        // Jeden náš MeshPrimitive je současně jeden sub_object + indexed_trilist.
        private const int MaxOrVerticesPerPrimitive = 7500;

        private sealed class LodMeshSet
        {
            public DppLod Lod;
            public float Distance;
            public int Quality;
            public readonly List<MeshPrimitive> Meshes = new List<MeshPrimitive>();
        }

        public static ShapeBuildResult Generate(DynTrackRecord track, DppProfile resolved, string outputPath, string ffedit, bool generateSd)
        {
            if (track == null) throw new ArgumentNullException("track");
            if (resolved == null) throw new ArgumentNullException("resolved");
            ShapeBuildResult result = new ShapeBuildResult(); result.OutputPath = outputPath;

            Dictionary<string,DppMaterial> materials = new Dictionary<string,DppMaterial>(StringComparer.OrdinalIgnoreCase);
            foreach (DppMaterial m in resolved.Materials) if (!string.IsNullOrEmpty(m.Id)) materials[m.Id] = m;

            // DynaTrax keeps the visible sleeper top/base as repeated 3D geometry in the
            // LODs where layer_t / sleeper groups are explicitly active.  The spacing comes
            // from the profile itself; unlike 1.0.20 we keep the new DynaTrax tessellation
            // for the longitudinal track geometry, so restoring sleepers does not bring back
            // the old sub-metre chord grid.
            double sleeperSpacing = DetermineSleeperSpacing(resolved);
            double sleeperWidth = Math.Max(0.20, Math.Min(0.30, sleeperSpacing * 0.40));

            // Native DynaTrax DPP stores its angular tessellation values one step finer
            // than the angle used by the final Shape builder.  Exact same-track comparison
            // DynaTrax-5346.s vs DTC_w-5486+14880_u62.s shows 0.3 deg DPP layers
            // becoming ~0.4 deg in the generated Shape and 0.6 deg layers becoming
            // ~0.8 deg.  Legacy text .profile files already contain the effective
            // minSegAngle directly, so the 4/3 conversion is only for binary .dpp.
            bool nativeDpp = resolved.Package != null &&
                string.Equals(Path.GetExtension(resolved.Package.FilePath), ".dpp", StringComparison.OrdinalIgnoreCase);
            double dppTessellationScale = nativeDpp ? (4.0 / 3.0) : 1.0;

            List<DppLod> lodDefs = new List<DppLod>();
            foreach (DppLod l in resolved.Lods) lodDefs.Add(l);
            lodDefs.Sort(delegate(DppLod a, DppLod b) { return a.Distance.CompareTo(b.Distance); });
            if (lodDefs.Count == 0)
            {
                DppLod fallback = new DppLod(); fallback.Id = "default"; fallback.Distance = 2000f; fallback.Quality = 100; fallback.HasDistance = true; fallback.HasQuality = true;
                lodDefs.Add(fallback);
            }

            List<LodMeshSet> lodSets = new List<LodMeshSet>();
            foreach (DppLod lod in lodDefs)
            {
                if (nativeDpp && lod.Disabled) continue;   // DynaTrax 0.62: LOD drop
                HashSet<string> activeGroups = GetActiveGroups(lod);
                List<DppGroup> groups = new List<DppGroup>();
                if (activeGroups.Count == 0)
                {
                    // U skutečného LOD s explicitně definovanými subobjekty znamená nulový
                    // výsledek "žádná geometrie". U fallback LOD bez subobjektů použij vše.
                    if (lod.SubObjects.Count == 0) groups.AddRange(resolved.Groups);
                }
                else foreach (DppGroup g in resolved.Groups) if (activeGroups.Contains(g.Id)) groups.Add(g);

                if (groups.Count == 0) continue;

                // DynaTrax tessellates each profile primitive independently.  Do NOT take
                // the smallest TessellationAngle and force it on the whole LOD: that makes
                // coarse ballast/embankment layers inherit the finer rail step and creates
                // considerably more polygons than original DynaTrax.  Reference
                // DynaTrax-1512.s shows both ~0.6° (~16.35 m on its curve) and ~0.3°
                // (~8.18 m) longitudinal steps inside the same near LOD.
                int quality = lod.Quality <= 0 ? 100 : lod.Quality;
                Dictionary<string,List<PathSample>> pathCache = new Dictionary<string,List<PathSample>>(StringComparer.Ordinal);

                Dictionary<string,MeshPrimitive> meshes = new Dictionary<string,MeshPrimitive>(StringComparer.OrdinalIgnoreCase);
                HashSet<string> sleeperKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                // Binární .dpp: generování přesně podle DynaTrax 0.62 (ShapeWriter062.cs).
                if (nativeDpp) AddDppLod062(meshes, materials, resolved, lod, track);

                // Staré textové .profile: DynaTrax 0.52 generuje síť po objektech
                // (všechny řádky profile= objektu v daném LOD najednou) - viz AddLegacyObject052.
                if (lod.LegacyIndex >= 0)
                {
                    SortedDictionary<int,List<DppGroup>> legacyObjects = new SortedDictionary<int,List<DppGroup>>();
                    foreach (DppGroup g in groups)
                    {
                        if (g.Disabled || g.LegacyPoints == null || g.LegacyObject < 0) continue;
                        List<DppGroup> list;
                        if (!legacyObjects.TryGetValue(g.LegacyObject, out list)) { list = new List<DppGroup>(); legacyObjects[g.LegacyObject] = list; }
                        list.Add(g);
                    }
                    foreach (List<DppGroup> objectGroups in legacyObjects.Values)
                        AddLegacyObject052(meshes, materials, objectGroups, track, lod);
                }

                foreach (DppGroup g in (nativeDpp ? new List<DppGroup>() : groups))
                {
                    if (g.Disabled) continue;
                    if (lod.LegacyIndex >= 0 && g.LegacyPoints != null && g.LegacyObject >= 0) continue;
                    foreach (DppPrimitive q in g.Primitives)
                    {
                        if (q.Disabled || q.Vertices.Count < 2) continue;

                        // Match DynaTrax: every primitive keeps its own angular subdivision.
                        // LOD Quality degrades that primitive's native tessellation instead of
                        // applying one global finest grid to all materials.
                        double degrade = Math.Max(1.0, 100.0 / quality);
                        double primitiveTess = (!float.IsNaN(q.TessellationAngle) && q.TessellationAngle > 0.00005f)
                            ? q.TessellationAngle : Math.PI / 300.0; // legacy/default 0.6°
                        primitiveTess *= dppTessellationScale;
                        primitiveTess *= degrade;
                        primitiveTess = Math.Max(Math.PI/3600.0, Math.Min(Math.PI/18.0, primitiveTess));

                        // DynaTrax DPP tags 35/36 are the profile's minSegLength /
                        // maxSegLength.  Degrade them together with minSegAngle for
                        // middle/far LODs.  These length limits are essential on sharp
                        // curves where an angle-only tessellator creates far too many
                        // very short longitudinal strips.
                        double primitiveMinLen = (!float.IsNaN(q.Param35) && q.Param35 > 0.0001f) ? q.Param35 * degrade : double.NaN;
                        double primitiveMaxLen = (!float.IsNaN(q.Param36) && q.Param36 > 0.0001f) ? q.Param36 * degrade : double.NaN;

                        string tessKey = ((long)Math.Round(primitiveTess * 1000000000.0)).ToString(Inv)
                            + "|" + (double.IsNaN(primitiveMinLen) ? "-" : ((long)Math.Round(primitiveMinLen * 1000000.0)).ToString(Inv))
                            + "|" + (double.IsNaN(primitiveMaxLen) ? "-" : ((long)Math.Round(primitiveMaxLen * 1000000.0)).ToString(Inv))
                            + "|" + (quality < 100 ? "D" : "N");
                        bool legacy052 = q.LegacySeg != null && lod.LegacyIndex >= 0;
                        int legacyDegrade = legacy052 ? q.LegacySeg.DegradeAt(lod.LegacyIndex) : 1;
                        if (legacy052) tessKey = "L052|" + q.LegacySeg.Key() + "|" + legacyDegrade.ToString(Inv) + "|" + (lod.LegacyIndex == 0 ? "0" : "n");
                        List<PathSample> path;
                        if (!pathCache.TryGetValue(tessKey, out path))
                        {
                            path = legacy052
                                ? WorldScanner.BuildPathDynaTrax052(track, q.LegacySeg, legacyDegrade, lod.LegacyIndex == 0)
                                : WorldScanner.BuildPathDynaTrax(track, primitiveTess, primitiveMinLen, primitiveMaxLen, quality < 100);
                            if (path.Count < 2) throw new InvalidOperationException(Localizer.T("Dynamic Track nemá použitelnou délku."));
                            pathCache[tessKey] = path;
                        }

                        DppMaterial mat = ResolveMaterial(materials, q, result);
                        MeshPrimitive mesh = GetMesh(meshes, mat);

                        // Exact DynaTrax output does NOT create one geometric sleeper box per
                        // physical tie.  The raised 3D sleeper effect is a longitudinal profile
                        // layer (mb_sleepertop / layer_t) whose texture provides the repeated
                        // tie pattern.  On the same 101 m DR2 curve DynaTrax uses only 132
                        // triangles for both sleeper-top layers, while the old explicit-repeat
                        // implementation generated 3564.  Keep the raised profile geometry,
                        // but extrude it continuously exactly like DynaTrax.
                        if (IsSleeperPrimitive(g, q, mat))
                        {
                            string skey = g.Id + "." + q.Id + "." + mat.Id;
                            if (sleeperKeys.Add(skey)) AddExtrusion(mesh, g, q, mat, path);
                            continue;
                        }

                        if (q.SubType == 0 && (q.Kind == 0 || q.Kind == 1 || q.Kind == 2))
                        {
                            AddExtrusion(mesh, g, q, mat, path);
                            continue;
                        }
                        if (q.SubType == 0 && IsContinuousTrackPrimitive(g, q))
                        {
                            AddExtrusion(mesh, g, q, mat, path);
                            continue;
                        }
                        if (q.SubType != 0)
                        {
                            result.SkippedEndCaps++;
                            continue;
                        }
                        result.SkippedSpecialPrimitives++;
                        if (IsCriticalSpecial(g, q)) result.UnsupportedCriticalPrimitives++;
                    }
                }

                LodMeshSet set = new LodMeshSet(); set.Lod = lod; set.Distance = lod.LegacyIndex >= 0
                    ? (lod.LegacyIndex == 0 ? WorldScanner.LegacyLod0Distance052(track, lod.Distance) : lod.Distance)
                    : (nativeDpp ? Math.Max(1f, lod.Distance) : DynaTraxLodDistance(lodDefs, lod)); set.Quality = quality;
                int beforeSplit = 0;
                foreach (MeshPrimitive m in meshes.Values)
                {
                    if (m.Indices.Count < 3) continue;
                    beforeSplit++;
                    MeshPrimitive optimized = DeduplicateVertices(m);
                    foreach (MeshPrimitive part in SplitForOpenRails(optimized, MaxOrVerticesPerPrimitive)) set.Meshes.Add(part);
                }
                if (set.Meshes.Count > beforeSplit)
                    result.Warnings.Add(string.Format(Inv,Localizer.T("OR-safe dělení {0}: {1} vrstev -> {2} subobjektů (max {3} vrcholů)."),(lod.Id ?? "LOD"),beforeSplit,set.Meshes.Count,MaxOrVerticesPerPrimitive) );
                if (set.Meshes.Count > 0) lodSets.Add(set);
            }

            if (lodSets.Count == 0) throw new InvalidOperationException(Localizer.T("Vybraný profil neobsahuje použitelnou geometrii v žádném LOD."));
            lodSets.Sort(delegate(LodMeshSet a, LodMeshSet b) { return a.Distance.CompareTo(b.Distance); });
            MergeEqualLegacyLods(lodSets);

            Directory.CreateDirectory(Path.GetDirectoryName(outputPath));
            ValidateForOpenRails(lodSets);
            double minX, minY, minZ, maxX, maxY, maxZ;
            WriteMstsShape(outputPath, resolved, lodSets, out minX, out minY, out minZ, out maxX, out maxY, out maxZ);
            string sdPath = Path.ChangeExtension(outputPath, ".sd");
            if (generateSd)
                WriteShapeDescriptor(outputPath, minX, minY, minZ, maxX, maxY, maxZ);
            else if (File.Exists(sdPath))
                File.Delete(sdPath);

            // 1.0 BINARY CORE zapisuje přímo DynaTrax/MSTS kompatibilní JINX0s1b
            // a zlib/SIMISA@F. FFEDIT už pro Shape není potřeba.

            foreach (LodMeshSet set in lodSets)
                foreach (MeshPrimitive m in set.Meshes) { result.TriangleCount += m.Indices.Count/3; result.PrimitiveCount++; }
            result.Warnings.Add("LOD z profilu: " + LodSummary(lodSets));
            if (result.SleeperCount > 0) result.Warnings.Add(string.Format(Inv,Localizer.T("Vygenerované 3D pražce: přibližně {0} ks, rozteč {1:0.###} m."),result.SleeperCount,sleeperSpacing));
            if (generateSd) result.Warnings.Add(Localizer.T("Vytvořen .sd s ESD_Alternative_Texture ( 2 ) pro zimní textury: ") + Path.GetFileNameWithoutExtension(outputPath) + ".sd");
            else result.Warnings.Add(Localizer.T("Diagnostika OR: .sd je vypnutý; OpenRails bude testovat pouze samotný .s."));
            if (result.SkippedEndCaps > 0) result.Warnings.Add(string.Format(Inv,Localizer.T("Přeskočené koncové/patch DPP plochy: {0}."),result.SkippedEndCaps));
            if (result.SkippedSpecialPrimitives > 0) result.Warnings.Add(string.Format(Inv,Localizer.T("Nepodporovaná speciální DPP primitiva: {0}."),result.SkippedSpecialPrimitives));
            return result;
        }

        // DynaTrax 0.52: když mají dva sousední LOD stejný počet vrcholů, nižší LOD převezme
        // vzdálenost vyššího a vyšší se nezapíše. Smyčka jde odspodu a porovnává i s již
        // přeskočeným LOD - stejně jako originál (3 shodné LOD => zůstane jen první se
        // vzdáleností druhého).
        private static void MergeEqualLegacyLods(List<LodMeshSet> sets)
        {
            if (sets.Count < 2) return;
            foreach (LodMeshSet x in sets) if (x.Lod == null || x.Lod.LegacyIndex < 0) return;
            int[] vc = new int[sets.Count];
            for (int i = 0; i < sets.Count; i++) foreach (MeshPrimitive m in sets[i].Meshes) vc[i] += m.Vertices.Count;
            bool[] skip = new bool[sets.Count];
            for (int i = 1; i < sets.Count; i++)
                if (vc[i] == vc[i - 1]) { sets[i - 1].Distance = sets[i].Distance; skip[i] = true; }
            for (int i = sets.Count - 1; i >= 1; i--) if (skip[i]) sets.RemoveAt(i);
        }

        private static float DynaTraxLodDistance(List<DppLod> sortedLods, DppLod lod)
        {
            float d = Math.Max(1f, lod == null ? 1f : lod.Distance);
            if (sortedLods == null || lod == null || sortedLods.Count != 3) return d;

            // Original DynaTrax DB profiles use 500 / 800 / 2000 m.  Some imported DPP
            // definitions expose the middle distance as 840 m, but the generated reference
            // Shape DynaTrax-1512.s contains an exact dlevel_selection of 800.0f.
            // Normalize only this recognizable DynaTrax three-LOD pattern so legacy/custom
            // profiles such as 100/400/1200 keep their own distances unchanged.
            int idx = sortedLods.IndexOf(lod);
            if (idx == 1 &&
                sortedLods[0].Distance >= 450f && sortedLods[0].Distance <= 550f &&
                sortedLods[1].Distance >= 800f && sortedLods[1].Distance <= 850f &&
                sortedLods[2].Distance >= 1900f && sortedLods[2].Distance <= 2100f)
                return 800f;
            return d;
        }

        private static string LodSummary(List<LodMeshSet> sets)
        {
            List<string> s = new List<string>();
            foreach (LodMeshSet x in sets) s.Add((x.Lod == null ? "LOD" : x.Lod.Id) + "=" + x.Distance.ToString("0", Inv) + "m/q" + x.Quality + "/" + x.Meshes.Count + " vrstev");
            return string.Join(", ", s.ToArray());
        }
        // ---------------------------------------------------------------------------
        // DynaTrax 0.52 - generování jednoho objektu ve staré textové .profile
        // (generateCurve/generateStraight + processMesh):
        //  - body všech řádků profile= objektu tvoří v každém řezu jednu řadu (mesh ring),
        //    úseky koleje jsou samostatné (na styku se nespojují),
        //  - čtyřúhelník bodu k mezi řezy r a r+1 (pokud bod k nemá endflag) = trojúhelníky
        //    (a0,a1,b0) a (a1,b1,b0), každý s vlastní normalizovanou normálou, materiál
        //    i světelný stav podle bodu a0,
        //  - normála bodu = průměr normál ploch se stejným vtx_state, které bod obsahují;
        //    součet se NEnuluje u každého bodu, ale až po bodu s endflag nebo při změně
        //    vtx_state oproti předchozímu bodu (počáteční "předchozí" vtx_state = 0),
        //  - normála bodu se nenormalizuje, zaokrouhlí se na 0.001; UV na 0.001.
        // ---------------------------------------------------------------------------
        private sealed class LegacyFace052
        {
            public int A, B, C;
            public float NX, NY, NZ;
            public string Material;
            public int VtxState;
        }

        private static void AddLegacyObject052(Dictionary<string,MeshPrimitive> meshes, Dictionary<string,DppMaterial> materials, List<DppGroup> groups, DynTrackRecord track, DppLod lod)
        {
            List<DppVertex> pts = new List<DppVertex>();
            List<DppVertex> caps = new List<DppVertex>();
            foreach (DppGroup g in groups) (g.LegacyEndShape ? caps : pts).AddRange(g.LegacyPoints);
            int K = pts.Count;
            if (K == 0) return; // DynaTrax: bez bodů profilu se negeneruje ani endshape
            LegacySegOptions seg = groups[0].LegacySeg ?? new LegacySegOptions();
            List<PathSample> path = WorldScanner.BuildPathDynaTrax052(track, seg, seg.DegradeAt(lod.LegacyIndex), lod.LegacyIndex == 0);
            if (path.Count < 2) throw new InvalidOperationException(Localizer.T("Dynamic Track nemá použitelnou délku."));

            Dictionary<string,DppMaterial> mats = new Dictionary<string,DppMaterial>(StringComparer.OrdinalIgnoreCase);
            List<DppVertex> allPts = new List<DppVertex>(pts); allPts.AddRange(caps);
            foreach (DppVertex v in allPts)
            {
                if (mats.ContainsKey(v.LegacyMaterial)) continue;
                DppMaterial m;
                if (!materials.TryGetValue(v.LegacyMaterial ?? "", out m) || string.IsNullOrEmpty(m.Texture))
                    throw new InvalidDataException(string.Format(Inv,Localizer.T("Profilový materiál '{0}' nebyl nalezen nebo nemá texturu. Generování bylo zastaveno."),v.LegacyMaterial));
                mats[v.LegacyMaterial] = m;
            }

            // DTC rozšíření: pásy tvořené jen tunelovými plochami se na koncích koleje
            // prodlouží o 20 mm (TUBUS/TUNFLOOR), stejně jako u ostatních profilů.
            List<PathSample> ext = ExtendPathEnds(path, TunnelJoinOverlapMeters);
            bool[] seam = new bool[K];
            for (int s0 = 0; s0 < K; )
            {
                int s1 = s0; while (s1 < K - 1 && !pts[s1].BreakAfter) s1++;
                bool all = true;
                for (int k = s0; k <= s1; k++) if (!IsTunnelSeamSurface(mats[pts[k].LegacyMaterial])) { all = false; break; }
                for (int k = s0; k <= s1; k++) seam[k] = all;
                s0 = s1 + 1;
            }

            // Úseky = souvislé řady řezů (BreakBefore začíná nový úsek).
            List<int> sectionStart = new List<int>();
            for (int i = 0; i < path.Count; i++) if (i == 0 || path[i].BreakBefore) sectionStart.Add(i);
            sectionStart.Add(path.Count);

            List<Vec3> P = new List<Vec3>();
            List<double> U = new List<double>(), V = new List<double>();
            List<DppVertex> meta = new List<DppVertex>();   // bod sítě: materiál, vtx_state, endflag
            List<bool> endFlag = new List<bool>();
            List<LegacyFace052> faces = new List<LegacyFace052>();
            int sectionCount = sectionStart.Count - 1;
            for (int s = 0; s < sectionCount; s++)
            {
                int a = sectionStart[s], rings = sectionStart[s + 1] - a;
                int baseIndex = P.Count;
                for (int r = 0; r < rings; r++)
                    for (int k = 0; k < K; k++)
                    {
                        PathSample sample = seam[k] ? ext[a + r] : path[a + r];
                        AddLegacyPoint052(P, U, V, meta, endFlag, pts[k], sample, pts[k].BreakAfter);
                    }
                for (int r = 0; r + 1 < rings; r++)
                    for (int k = 0; k + 1 < K; k++)
                    {
                        if (pts[k].BreakAfter) continue;
                        int a0 = baseIndex + r * K + k, a1 = a0 + K, b0 = a0 + 1, b1 = a1 + 1;
                        faces.Add(MakeFace052(a0, a1, b0, Vec3.Sub(P[a1], P[a0]), Vec3.Sub(P[b0], P[a0]), pts[k]));
                        faces.Add(MakeFace052(a1, b1, b0, Vec3.Sub(P[b1], P[b0]), Vec3.Sub(P[b1], P[a1]), pts[k]));
                    }

                // endshape: začátek koleje za řezy prvního úseku (body v pořadí), konec koleje
                // za řezy posledního úseku (body v obráceném pořadí). Každé 3 body = trojúhelník.
                if (caps.Count > 0 && s == 0)
                    AddLegacyCap052(P, U, V, meta, endFlag, faces, caps, path[a], false);
                if (caps.Count > 0 && s == sectionCount - 1)
                    AddLegacyCap052(P, U, V, meta, endFlag, faces, caps, path[a + rings - 1], true);
            }

            // Normály bodů - kumulativní průměr podle processMesh.
            List<int>[] touching = new List<int>[P.Count];
            for (int f = 0; f < faces.Count; f++)
                foreach (int pi in new int[] { faces[f].A, faces[f].B, faces[f].C })
                {
                    if (touching[pi] == null) touching[pi] = new List<int>();
                    touching[pi].Add(f);
                }
            Vec3[] N = new Vec3[P.Count];
            float sx = 0f, sy = 0f, sz = 0f; int cnt = 0; int prevVtx = 0;
            for (int i = 0; i < P.Count; i++)
            {
                DppVertex pt = meta[i];
                if (touching[i] != null)
                    foreach (int f in touching[i])
                        if (faces[f].VtxState == pt.LegacyVtxState) { sx += faces[f].NX; sy += faces[f].NY; sz += faces[f].NZ; cnt++; }
                N[i] = cnt > 0
                    ? new Vec3(Math.Round((double)(sx / (float)cnt), 3), Math.Round((double)(sy / (float)cnt), 3), Math.Round((double)(sz / (float)cnt), 3))
                    : new Vec3(0, 1, 0);
                if (N[i].X == 0 && N[i].Y == 0 && N[i].Z == 0)
                {
                    // DynaTrax by zde zapsal nulovou normálu (např. endshape na koleji s jediným
                    // úsekem: začátek a konec jdou v síti za sebou a +Z/-Z se vyruší). OpenRails
                    // nulovou normálu nepřijme, proto jen v tomto případě průměr vlastních ploch bodu.
                    float ox = 0f, oy = 0f, oz = 0f; int oc = 0;
                    if (touching[i] != null)
                        foreach (int f in touching[i])
                            if (faces[f].VtxState == pt.LegacyVtxState) { ox += faces[f].NX; oy += faces[f].NY; oz += faces[f].NZ; oc++; }
                    N[i] = oc > 0 ? new Vec3(Math.Round((double)(ox / (float)oc), 3), Math.Round((double)(oy / (float)oc), 3), Math.Round((double)(oz / (float)oc), 3)) : new Vec3(0, 1, 0);
                    if (N[i].X == 0 && N[i].Y == 0 && N[i].Z == 0) N[i] = new Vec3(0, 1, 0);
                }
                if (endFlag[i] || pt.LegacyVtxState != prevVtx) { sx = 0f; sy = 0f; sz = 0f; cnt = 0; }
                prevVtx = pt.LegacyVtxState;
            }

            foreach (LegacyFace052 f in faces)
            {
                MeshPrimitive mesh = GetMesh(meshes, mats[f.Material]);
                mesh.LegacyNormals = true;
                AddTri(mesh,
                    new MeshVertex { P=P[f.A], N=N[f.A], U=U[f.A], V=V[f.A] },
                    new MeshVertex { P=P[f.B], N=N[f.B], U=U[f.B], V=V[f.B] },
                    new MeshVertex { P=P[f.C], N=N[f.C], U=U[f.C], V=V[f.C] });
            }
        }

        private static void AddLegacyPoint052(List<Vec3> P, List<double> U, List<double> V, List<DppVertex> meta, List<bool> endFlag, DppVertex pt, PathSample sample, bool isEnd)
        {
            MeshVertex mv = TransformProfileUv(pt, sample, 0.0, 0.0, null);
            P.Add(mv.P);
            U.Add(Math.Round((double)(float)mv.U, 3));
            V.Add(1.0 - Math.Round((double)(float)(1.0 - mv.V), 3));
            meta.Add(pt);
            endFlag.Add(isEnd);
        }

        private static void AddLegacyCap052(List<Vec3> P, List<double> U, List<double> V, List<DppVertex> meta, List<bool> endFlag, List<LegacyFace052> faces, List<DppVertex> caps, PathSample sample, bool flip)
        {
            int start = P.Count;
            for (int i = 0; i < caps.Count; i++)
                AddLegacyPoint052(P, U, V, meta, endFlag, caps[flip ? caps.Count - 1 - i : i], sample, false);
            // processMesh: trojice po sobě jdoucích bodů mimo profil; zbylé 1-2 body se ignorují.
            for (int t = start; t + 2 < P.Count; t += 3)
                faces.Add(MakeFace052(t, t + 1, t + 2, Vec3.Sub(P[t + 1], P[t]), Vec3.Sub(P[t + 2], P[t + 1]), meta[t], true));
        }

        private static LegacyFace052 MakeFace052(int a, int b, int c, Vec3 e1, Vec3 e2, DppVertex owner)
        {
            return MakeFace052(a, b, c, e1, e2, owner, false);
        }

        // round6: plochy endshape - DynaTrax zaokrouhlí složky součinu na 6 míst před normalizací.
        private static LegacyFace052 MakeFace052(int a, int b, int c, Vec3 e1, Vec3 e2, DppVertex owner, bool round6)
        {
            Vec3 n = Vec3.Cross(e1, e2);
            float nx = (float)n.X, ny = (float)n.Y, nz = (float)n.Z;
            if (round6) { nx = (float)Math.Round((double)nx, 6); ny = (float)Math.Round((double)ny, 6); nz = (float)Math.Round((double)nz, 6); }
            float len = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz);
            if (len == 0f) len = 1f;
            nx /= len; ny /= len; nz /= len;
            if (nx == 0f && ny == 0f && nz == 0f) { ny = 1f; }
            return new LegacyFace052 { A=a, B=b, C=c, NX=nx, NY=ny, NZ=nz, Material=owner.LegacyMaterial, VtxState=owner.LegacyVtxState };
        }

        // Normála plochy v DynaTrax 0.52: normalizovaný součin (b-a)x(c-a), zaokrouhlený na 0.001.
        private static Vec3 LegacyFaceNormal(Vec3 a, Vec3 b, Vec3 c)
        {
            Vec3 n = Vec3.Cross(Vec3.Sub(b, a), Vec3.Sub(c, a));
            float nx = (float)n.X, ny = (float)n.Y, nz = (float)n.Z;
            float len = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz);
            if (len == 0f) len = 1f;
            nx /= len; ny /= len; nz /= len;
            if (nx == 0f && ny == 0f && nz == 0f) ny = 1f;
            return new Vec3(Math.Round((double)nx, 3), Math.Round((double)ny, 3), Math.Round((double)nz, 3));
        }

        private static DppMaterial ResolveMaterial(Dictionary<string,DppMaterial> materials, DppPrimitive p, ShapeBuildResult result)
        {
            DppMaterial mat;
            string id = LastPart(p.MaterialRef);
            if (string.IsNullOrEmpty(id) || !materials.TryGetValue(id, out mat))
            {
                result.MissingMaterialCount++;
                throw new InvalidDataException(string.Format(Inv,Localizer.T("Profilové primitivum '{0}' odkazuje na nenalezený materiál '{1}'. Generování bylo zastaveno, aby nevznikla kolej s náhradní chybnou texturou."),p.Id,p.MaterialRef));
            }
            if (string.IsNullOrEmpty(mat.Texture))
                throw new InvalidDataException(string.Format(Inv,Localizer.T("Profilový materiál '{0}' po vyřešení dědičnosti nemá texturu. Generování bylo zastaveno."),mat.Id));
            return mat;
        }

        private static MeshPrimitive GetMesh(Dictionary<string,MeshPrimitive> meshes, DppMaterial mat)
        {
            MeshPrimitive mesh;
            string key = string.IsNullOrEmpty(mat.Id) ? "fallback" : mat.Id;
            if (!meshes.TryGetValue(key, out mesh))
            {
                mesh = new MeshPrimitive { MaterialId=key, Material=mat };
                meshes[key]=mesh;
            }
            return mesh;
        }

        private static string LastPart(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string[] p=s.Split('.'); return p[p.Length-1];
        }

        private static DppLod SelectNearLod(DppProfile p)
        {
            DppLod best=null;
            foreach (DppLod l in p.Lods) if (best==null || l.Distance < best.Distance) best=l;
            return best;
        }

        private static HashSet<string> GetActiveGroups(DppLod lod)
        {
            HashSet<string> h=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (lod==null) return h;
            foreach (DppLodSubObject so in lod.SubObjects)
            {
                if (so.Disabled) continue;
                foreach (DppLodRef r in so.Groups) if (!r.Disabled && !string.IsNullOrEmpty(r.GroupId)) h.Add(LastPart(r.GroupId));
            }
            return h;
        }

        private static bool ContainsI(string s, string part)
        {
            return !string.IsNullOrEmpty(s) && s.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsSleeperPrimitive(DppGroup g, DppPrimitive p, DppMaterial m)
        {
            if (ContainsI(p.Id, "sleeper") || ContainsI(p.MaterialRef, "sleeper") || ContainsI(m.Id, "sleeper")) return true;
            if (ContainsI(g.Id, "layer_t")) return true; // DBTracks/USTracks tie layers
            return false;
        }

        private static bool IsContinuousTrackPrimitive(DppGroup g, DppPrimitive p)
        {
            if (ContainsI(g.Id, "track") || ContainsI(g.Id, "rail") || ContainsI(g.Id, "emb")) return p.Kind >= 0 && p.Kind <= 6;
            if (ContainsI(p.Id, "emb") || ContainsI(p.Id, "trbed") || ContainsI(p.Id, "rail")) return p.Kind >= 0 && p.Kind <= 6;
            return false;
        }

        private static bool IsCriticalSpecial(DppGroup g, DppPrimitive p)
        {
            return ContainsI(g.Id, "layer_w") || ContainsI(g.Id, "wire") || ContainsI(p.Id, "wire") || ContainsI(p.Id, "hanger") || ContainsI(g.Id, "lzb") || ContainsI(p.Id, "lzb");
        }

        private static double DetermineSleeperSpacing(DppProfile p)
        {
            // DBTracks explicitně přepisuje rbase.RepeatA pro varianty s60/s63 atd.
            foreach (DppGroup g in p.Groups)
                foreach (DppPrimitive q in g.Primitives)
                    if (string.Equals(q.Id, "rbase", StringComparison.OrdinalIgnoreCase) && !float.IsNaN(q.RepeatA) && q.RepeatA >= 0.35f && q.RepeatA <= 1.0f)
                        return q.RepeatA;

            // Základní DPP balíčky mají osminásobek rozteče v RepeatB (4.9867 m = 8 x 0.6233375 m).
            foreach (DppGroup g in p.Groups)
                foreach (DppPrimitive q in g.Primitives)
                    if (IsSleeperName(g, q) && !float.IsNaN(q.RepeatB) && q.RepeatB >= 3.0f && q.RepeatB <= 8.0f)
                        return q.RepeatB / 8.0;

            foreach (DppGroup g in p.Groups)
                foreach (DppPrimitive q in g.Primitives)
                    if (!float.IsNaN(q.RepeatA) && q.RepeatA >= 0.35f && q.RepeatA <= 1.0f)
                        return q.RepeatA;
            return 0.625;
        }

        private static bool IsSleeperName(DppGroup g, DppPrimitive p)
        {
            return ContainsI(g.Id,"layer_t") || ContainsI(p.Id,"sleeper") || ContainsI(p.MaterialRef,"sleeper");
        }

        private static int AddRepeatedSleeper(MeshPrimitive mesh, DppGroup g, DppPrimitive p, DppMaterial mat, List<PathSample> path, double spacing, double width)
        {
            double total = path[path.Count-1].Distance;
            if (total <= 0.01 || spacing <= 0.05) return 0;
            List<List<DppVertex>> lines = SplitLines(p.Vertices);
            if (lines.Count == 0) return 0;
            double du, dv; GetUvAdvance(p, out du, out dv);
            int count=0;

            // Začínáme půl rozteče od konce, aby nevznikaly dvojité pražce na styku sousedních shape.
            for (double center=spacing*0.5; center < total-spacing*0.15; center += spacing)
            {
                double d0=Math.Max(0,center-width*0.5), d1=Math.Min(total,center+width*0.5);
                if (d1-d0 < 0.03) continue;
                PathSample s0=SampleAtDistance(path,d0), s1=SampleAtDistance(path,d1);
                foreach (List<DppVertex> line in lines)
                {
                    if (line.Count < 2) continue;
                    for (int edge=0; edge<line.Count-1; edge++)
                    {
                        DppVertex a=line[edge], b=line[edge+1];
                        MeshVertex a0=TransformProfileUv(a,s0,du,dv,mat);
                        MeshVertex b0=TransformProfileUv(b,s0,du,dv,mat);
                        MeshVertex a1=TransformProfileUv(a,s1,du,dv,mat);
                        MeshVertex b1=TransformProfileUv(b,s1,du,dv,mat);

                        // 0.5 zde stále používala geometrickou normálu každého jednotlivého
                        // pražce. Na oblouku se proto horní plocha opticky lámala pražec po
                        // pražci. Normálu určujeme z průřezu DynaTrax profilu stejně jako u
                        // kontinuální koleje: horní vodorovné hrany jsou vždy (0,1,0),
                        // boční hrany mají vlastní profilovou normálu.
                        Vec3 localNormal=DetermineSleeperNormal(g,p,mat,a,b);
                        a0.N=TransformProfileNormal(localNormal,s0);
                        b0.N=a0.N;
                        a1.N=TransformProfileNormal(localNormal,s1);
                        b1.N=a1.N;
                        AddSmoothQuad(mesh,a0,a1,b1,b0);
                    }
                }
                count++;
            }
            return count;
        }

        private static Vec3 DetermineSleeperNormal(DppGroup g, DppPrimitive p, DppMaterial mat, DppVertex a, DppVertex b)
        {
            double dx=b.X-a.X, dy=b.Y-a.Y;
            string pid=(p==null?"":(p.Id??"")).ToLowerInvariant();
            string mid=(mat==null?"":(mat.Id??"")).ToLowerInvariant();

            // Horní plocha pražce musí mít stejnou světelnou normálu bez ohledu na
            // zakřivení trasy. DPP/STF profily ji používají jako čisté UP osvětlení.
            // Vodorovnou hranu poznáme geometricky; názvy sleepertop/track_layer jsou
            // další pojistka pro profily, které mají velmi mírně zkosenou horní hranu.
            if (Math.Abs(dy) <= Math.Max(0.001, Math.Abs(dx)*0.03) ||
                pid.IndexOf("sleepertop")>=0 || pid.IndexOf("track_layer")>=0 ||
                mid.IndexOf("sleepertop")>=0)
                return new Vec3(0,1,0);

            // Bok pražce zůstává ostrý vůči horní ploše, ale je konzistentní mezi
            // oběma konci téhož pražce a pouze se otočí podle headingu koleje.
            return ProfileEdgeNormal(a,b);
        }

        private static PathSample SampleAtDistance(List<PathSample> path, double d)
        {
            if (d <= path[0].Distance) return new PathSample { X=path[0].X, Z=path[0].Z, Heading=path[0].Heading, Distance=d };
            PathSample last=path[path.Count-1];
            if (d >= last.Distance) return new PathSample { X=last.X, Z=last.Z, Heading=last.Heading, Distance=d };
            int lo=0,hi=path.Count-1;
            while (hi-lo>1)
            {
                int mid=(lo+hi)/2;
                if (path[mid].Distance <= d) lo=mid; else hi=mid;
            }
            PathSample a=path[lo], b=path[hi];
            double span=b.Distance-a.Distance;
            double t=span<=1e-9?0:(d-a.Distance)/span;
            return new PathSample {
                X=a.X+(b.X-a.X)*t,
                Z=a.Z+(b.Z-a.Z)*t,
                Heading=InterpolateAngle(a.Heading,b.Heading,t),
                Distance=d
            };
        }

        private static double InterpolateAngle(double a, double b, double t)
        {
            double d=b-a;
            while(d>Math.PI)d-=Math.PI*2;
            while(d<-Math.PI)d+=Math.PI*2;
            return a+d*t;
        }

        private const double TunnelJoinOverlapMeters = 0.020;

        private static void AddExtrusion(MeshPrimitive mesh, DppGroup g, DppPrimitive p, DppMaterial mat, List<PathSample> path)
        {
            // Tunelové díly jsou samostatné TrackObj. I při téměř přesném TDB joinu může
            // po transformaci dvou nezávislých Shape vzniknout sub-pixelová štěrbina.
            // Pouze TUBUS/TUNFLOOR proto prodloužíme o 20 mm na oba konce.
            // Kolejnice a běžný trackbed se nepřekrývají, takže nehrozí z-fighting.
            List<PathSample> extrusionPath = IsTunnelSeamSurface(mat)
                ? ExtendPathEnds(path, TunnelJoinOverlapMeters)
                : path;

            List<List<DppVertex>> lines = SplitLines(p.Vertices);
            double du, dv;
            GetUvAdvance(p, out du, out dv);
            foreach (List<DppVertex> line in lines)
            {
                if (line.Count < 2) continue;

                // Skutečný DynaTrax US1 w.h.shoulders+embankment nepoužívá na zeleném
                // tělese náspu jednu plochou normálu na každou hranu průřezu. Vnitřní
                // vrcholy polyline mají bisektorovou (smooth) normálu. Např. referenční
                // DynaTrax-2434.s dává na přechodu 45° svahu přibližně
                // (-0.5432, 0.8396) a na dalším přechodu (-0.1884, 0.9821).
                // Ballastové shoulder vrstvy mb_embankment jsou naopak záměrně plošné,
                // proto smoothing zapínáme jen pro vlastní zelené těleso náspu.
                bool smoothAcrossProfile = ShouldSmoothAcrossProfile(g,p,mat);
                List<Vec3> smoothNormals = smoothAcrossProfile ? BuildSmoothProfileNormals(line) : null;

                for (int edge=0; edge<line.Count-1; edge++)
                {
                    DppVertex a=line[edge], b=line[edge+1];
                    Vec3 normalA, normalB;
                    if (smoothAcrossProfile)
                    {
                        normalA=smoothNormals[edge];
                        normalB=smoothNormals[edge+1];
                    }
                    else
                    {
                        Vec3 localNormal = DetermineProfileNormal(g,p,mat,a,b);
                        normalA=localNormal;
                        normalB=localNormal;
                    }

                    for (int i=0;i<extrusionPath.Count-1;i++)
                    {
                        if (extrusionPath[i+1].BreakBefore) continue; // nový úsek DynaTrax 0.52
                        MeshVertex a0=TransformProfileUv(a,extrusionPath[i],du,dv,mat);
                        MeshVertex b0=TransformProfileUv(b,extrusionPath[i],du,dv,mat);
                        MeshVertex a1=TransformProfileUv(a,extrusionPath[i+1],du,dv,mat);
                        MeshVertex b1=TransformProfileUv(b,extrusionPath[i+1],du,dv,mat);

                        // Normály na stejném řezu jsou shodné a podél trasy se pouze
                        // analyticky otáčejí podle headingu. U smooth náspu se navíc
                        // interpolují i přes zlomy průřezu stejně jako u DynaTraxu.
                        a0.N=TransformProfileNormal(normalA,extrusionPath[i]);
                        b0.N=TransformProfileNormal(normalB,extrusionPath[i]);
                        a1.N=TransformProfileNormal(normalA,extrusionPath[i+1]);
                        b1.N=TransformProfileNormal(normalB,extrusionPath[i+1]);
                        AddSmoothQuad(mesh,a0,a1,b1,b0);
                    }
                }
            }
        }

        private static bool IsTunnelSeamSurface(DppMaterial mat)
        {
            if (mat == null) return false;
            string id = (mat.Id ?? "").ToLowerInvariant();
            string tex = (mat.Texture ?? "").ToLowerInvariant();
            return id == "tubus" || id == "tunfloor" ||
                   tex.IndexOf("atrackrndtunwall") >= 0 ||
                   tex.IndexOf("graveltun_1") >= 0;
        }

        private static List<PathSample> ExtendPathEnds(List<PathSample> path, double overlap)
        {
            if (path == null || path.Count < 2 || overlap <= 0.000001) return path;

            List<PathSample> r = new List<PathSample>(path.Count);
            foreach (PathSample p in path)
                r.Add(new PathSample { X=p.X, Z=p.Z, Heading=p.Heading, Distance=p.Distance, BreakBefore=p.BreakBefore });

            PathSample a = r[0];
            // Lokální dopředný vektor při Heading h je (-sin(h), +cos(h)).
            a.X += Math.Sin(a.Heading) * overlap;
            a.Z -= Math.Cos(a.Heading) * overlap;
            a.Distance -= overlap;

            PathSample b = r[r.Count-1];
            b.X -= Math.Sin(b.Heading) * overlap;
            b.Z += Math.Cos(b.Heading) * overlap;
            b.Distance += overlap;

            return r;
        }

        private static bool ShouldSmoothAcrossProfile(DppGroup g, DppPrimitive p, DppMaterial mat)
        {
            string gid=(g==null?"":(g.Id??"")).ToLowerInvariant();
            string pid=(p==null?"":(p.Id??"")).ToLowerInvariant();
            string mid=(mat==null?"":(mat.Id??"")).ToLowerInvariant();

            // mt_embgreen je vlastní zelené těleso násypu USTracks. emb_corp_* jsou
            // jeho levá/pravá/střední část v profilech us1he/us2he/us3he. Tyto plochy
            // DynaTrax vyhlazuje napříč sousedními hranami průřezu.
            if (mid.IndexOf("embgreen")>=0) return true;
            if (pid.IndexOf("emb_corp")>=0 || gid.IndexOf("emb_corp")>=0) return true;

            // mb_embankment/embmt představuje ballastové rameno. Referenční 2434.s
            // zde používá samostatné plošné normály (např. +/-0.4108,0.9117), takže
            // tyto hrany záměrně nesléváme.
            return false;
        }

        private static List<Vec3> BuildSmoothProfileNormals(List<DppVertex> line)
        {
            List<Vec3> result=new List<Vec3>();
            if (line==null || line.Count==0) return result;
            if (line.Count==1) { result.Add(new Vec3(0,1,0)); return result; }

            List<Vec3> edges=new List<Vec3>();
            for (int i=0;i<line.Count-1;i++) edges.Add(ProfileEdgeNormal(line[i],line[i+1]));

            for (int i=0;i<line.Count;i++)
            {
                if (i==0) result.Add(edges[0]);
                else if (i==line.Count-1) result.Add(edges[edges.Count-1]);
                else
                {
                    // Normalizovaný součet dvou jednotkových normál = úhlová bisektora.
                    // Přesně reprodukuje hlavní smoothing DynaTraxu na US_Emb1 tělese.
                    Vec3 a=edges[i-1], b=edges[i];
                    Vec3 sum=new Vec3(a.X+b.X,a.Y+b.Y,a.Z+b.Z);
                    double len=Math.Sqrt(sum.X*sum.X+sum.Y*sum.Y+sum.Z*sum.Z);
                    if (len<1e-8) result.Add(b); else result.Add(sum.Normalized());
                }
            }
            return result;
        }

        private static Vec3 DetermineProfileNormal(DppGroup g, DppPrimitive p, DppMaterial mat, DppVertex a, DppVertex b)
        {
            string gid=(g==null?"":(g.Id??"")).ToLowerInvariant();
            string pid=(p==null?"":(p.Id??"")).ToLowerInvariant();
            string mid=(mat==null?"":(mat.Id??"")).ToLowerInvariant();

            // DynaTrax/STF profily nepoužívají vždy geometrickou normálu hrany.
            // DBTracks např. osvětluje celé štěrkové lože, horní plochy kolejnic,
            // patu kolejnice, upevňovadla a pražce normálou (0,1,0), i když je
            // daná hrana průřezu mírně šikmá. To zabraňuje ostrým světelným pruhům.
            if (pid.IndexOf("trbed")>=0 || pid.IndexOf("trackbed")>=0 ||
                pid.IndexOf("rtop")>=0 || pid.IndexOf("rbase")>=0 ||
                pid.IndexOf("sleeper")>=0 || pid.IndexOf("track_layer")>=0 ||
                pid.IndexOf("clamp")>=0 || mid.IndexOf("trackbed")>=0 ||
                mid.IndexOf("sleeper")>=0 || mid.IndexOf("tclamp")>=0)
                return new Vec3(0,1,0);

            // Bok kolejnice je výjimka: v původních profilech má normálu kolmou
            // k hraně průřezu (např. DB1 ~ +/-0.981, -0.193, 0).
            if ((pid.IndexOf("rside")>=0 || mid.IndexOf("rside")>=0) &&
                pid.IndexOf("rbase")<0 && pid.IndexOf("trbed")<0)
                return ProfileEdgeNormal(a,b);

            // U násypů a neznámých profilů je bezpečnější geometrická normála.
            if (gid.IndexOf("emb")>=0 || pid.IndexOf("emb")>=0 || mid.IndexOf("emb")>=0)
                return ProfileEdgeNormal(a,b);

            return ProfileEdgeNormal(a,b);
        }

        private static Vec3 ProfileEdgeNormal(DppVertex a, DppVertex b)
        {
            double dx=b.X-a.X, dy=b.Y-a.Y;
            Vec3 n=new Vec3(-dy,dx,0).Normalized();
            return n;
        }

        private static Vec3 TransformProfileNormal(Vec3 n, PathSample p)
        {
            double c=Math.Cos(p.Heading), s=Math.Sin(p.Heading);
            double ox=n.X*c-n.Z*s;
            double oz=n.Z*c+n.X*s;
            // TrackObj používá QDirection přímo. Předchozí verze zde navíc zapékala
            // rotaci PI kolem Y podle interního chování DynTrackObj v TSRE5, ale po
            // skutečném převodu do WORLD to otočilo pevný model přesně o 180°.
            // Normálu proto ponecháme ve stejné lokální orientaci jako geometrii.
            return new Vec3(ox,n.Y,oz).Normalized();
        }

        private static List<List<DppVertex>> SplitLines(List<DppVertex> vertices)
        {
            List<List<DppVertex>> lines=new List<List<DppVertex>>(); List<DppVertex> cur=new List<DppVertex>();
            foreach (DppVertex v in vertices)
            {
                cur.Add(v);
                if (v.BreakAfter) { if(cur.Count>0) lines.Add(cur); cur=new List<DppVertex>(); }
            }
            if(cur.Count>0) lines.Add(cur);
            return lines;
        }

        private static void GetUvAdvance(DppPrimitive p, out double duPerMeter, out double dvPerMeter)
        {
            // DynaTrax DPP ukládá fyzickou periodu pro každou UV osu samostatně.
            // Např. DBTracks rail má RepeatA ~0.623 m => U se posune o 1/0.623 na metr,
            // trackbed má RepeatB ~4.987 m => V se posune o 1/4.987 na metr.
            // Neurčená osa se NESMÍ domýšlet (0.2 zde používala falešných 5 m).
            duPerMeter = (!float.IsNaN(p.RepeatA) && p.RepeatA > 0.0001f) ? 1.0 / p.RepeatA : 0.0;
            dvPerMeter = (!float.IsNaN(p.RepeatB) && p.RepeatB > 0.0001f) ? 1.0 / p.RepeatB : 0.0;
            if (p.InvertAlongV) dvPerMeter = -dvPerMeter;
        }

        private static MeshVertex TransformProfileUv(DppVertex v, PathSample p, double duPerMeter, double dvPerMeter, DppMaterial mat)
        {
            if (v.HasUvRule)
            {
                duPerMeter = (!float.IsNaN(v.UvRepeatA) && v.UvRepeatA > 0.0001f) ? 1.0 / v.UvRepeatA : 0.0;
                dvPerMeter = (!float.IsNaN(v.UvRepeatB) && v.UvRepeatB > 0.0001f) ? 1.0 / v.UvRepeatB : 0.0;
                if (v.UvInvertAlongV) dvPerMeter = -dvPerMeter;
            }
            double c=Math.Cos(p.Heading), s=Math.Sin(p.Heading);
            double ox=v.X*c-v.Z*s;
            double oz=v.Z*c+v.X*s;
            double u=v.HasUv?v.U:0;

            // DynaTrax používá pro ballastové rameno mb_embankment přesnou zápornou
            // V souřadnici z profilu. Referenční DB1b w.shoulders DynaTrax-1512.s:
            // DPP V 0.270 / 0.112 / 0.082 -> Shape V -0.270 / -0.112 / -0.082.
            // Obecné 1-V je modulo 1 stejné jen u opakované textury; u atlasové
            // DB_Rails1.ace může vybrat jinou oblast. Proto shoulder materiál zapisujeme
            // stejně jako originální DynaTrax, ostatní materiály ponecháváme beze změny.
            string mid=(mat==null?"":(mat.Id??"")).ToLowerInvariant();
            bool exactShoulderV = mid.IndexOf("embankment") >= 0;
            double vv=v.HasUv?(exactShoulderV ? -v.V : (1.0-v.V)):0;
            u += p.Distance * duPerMeter;
            vv += p.Distance * dvPerMeter;

            // Pevný TrackObj používá stejné Position + QDirection jako původní
            // Dynamic Track. Do Shape se proto NESMÍ přidávat další rotace PI kolem Y.
            // Verze 0.6 ji zapékala a výsledná kolej vedla na opačnou stranu.
            double px = p.X + ox;
            double pz = p.Z + oz;
            return new MeshVertex { P=new Vec3(px,v.Y,pz), U=u, V=vv };
        }

        private static MeshVertex Clone(MeshVertex v) { return new MeshVertex { P=v.P,N=v.N,U=v.U,V=v.V }; }

        private static void AddSmoothQuad(MeshPrimitive m, MeshVertex a, MeshVertex b, MeshVertex c, MeshVertex d)
        {
            // Vrcholové normály jsou už připravené z DynaTrax průřezu a průběhu trasy.
            // Zachováme je na obou trojúhelnících místo přepočtu ploché normály.
            AddTri(m,a,b,c);
            AddTri(m,Clone(a),Clone(c),Clone(d));
        }

        private static void AddQuad(MeshPrimitive m, MeshVertex a, MeshVertex b, MeshVertex c, MeshVertex d)
        {
            // Fallback pro plochy bez profilové normály: jedna normála pro celou čtyřúhelníkovou
            // plochu. 0.3 počítala každému ze dvou trojúhelníků jinou normálu, takže byl
            // někdy vidět diagonální světelný zlom i na rovné ploše.
            Vec3 n1=Vec3.Cross(Vec3.Sub(b.P,a.P),Vec3.Sub(c.P,a.P));
            Vec3 n2=Vec3.Cross(Vec3.Sub(c.P,a.P),Vec3.Sub(d.P,a.P));
            Vec3 n=new Vec3(n1.X+n2.X,n1.Y+n2.Y,n1.Z+n2.Z).Normalized();
            a.N=n;b.N=n;c.N=n;d.N=n;
            AddTri(m,a,b,c);
            AddTri(m,Clone(a),Clone(c),Clone(d));
        }

        private static void AddTri(MeshPrimitive m, MeshVertex a, MeshVertex b, MeshVertex c)
        {
            int i=m.Vertices.Count;
            m.Vertices.Add(a); m.Vertices.Add(b); m.Vertices.Add(c);

            // Původní MSTS winding. Pokus 0.9.2 o obrácení indexů poškodil orientaci
            // normál/ploch v TSRE5 i Shape Vieweru a OpenRails tím opraven nebyl.
            m.Indices.Add(i); m.Indices.Add(i+1); m.Indices.Add(i+2);
        }

        private struct VertexKey : IEquatable<VertexKey>
        {
            public long PX,PY,PZ,NX,NY,NZ,U,V;
            public bool Equals(VertexKey o)
            {
                return PX==o.PX && PY==o.PY && PZ==o.PZ && NX==o.NX && NY==o.NY && NZ==o.NZ && U==o.U && V==o.V;
            }
            public override bool Equals(object obj) { return obj is VertexKey && Equals((VertexKey)obj); }
            public override int GetHashCode()
            {
                unchecked
                {
                    int h=17;
                    h=h*31+PX.GetHashCode();h=h*31+PY.GetHashCode();h=h*31+PZ.GetHashCode();
                    h=h*31+NX.GetHashCode();h=h*31+NY.GetHashCode();h=h*31+NZ.GetHashCode();
                    h=h*31+U.GetHashCode();h=h*31+V.GetHashCode();return h;
                }
            }
        }

        private struct Vec3FloatKey : IEquatable<Vec3FloatKey>
        {
            public float X,Y,Z;
            public bool Equals(Vec3FloatKey o) { return X.Equals(o.X) && Y.Equals(o.Y) && Z.Equals(o.Z); }
            public override bool Equals(object obj) { return obj is Vec3FloatKey && Equals((Vec3FloatKey)obj); }
            public override int GetHashCode()
            {
                unchecked { int h=17; h=h*31+X.GetHashCode(); h=h*31+Y.GetHashCode(); h=h*31+Z.GetHashCode(); return h; }
            }
        }

        private struct Vec2FloatKey : IEquatable<Vec2FloatKey>
        {
            public float X,Y;
            public bool Equals(Vec2FloatKey o) { return X.Equals(o.X) && Y.Equals(o.Y); }
            public override bool Equals(object obj) { return obj is Vec2FloatKey && Equals((Vec2FloatKey)obj); }
            public override int GetHashCode()
            {
                unchecked { int h=17; h=h*31+X.GetHashCode(); h=h*31+Y.GetHashCode(); return h; }
            }
        }

        private static int AddSharedVec3(List<Vec3> values, Dictionary<Vec3FloatKey,int> map, Vec3 value)
        {
            // The Shape file serialises vectors as IEEE single precision. Deduplicate only values
            // that are identical after that exact conversion, so no geometry or lighting changes.
            Vec3FloatKey key=new Vec3FloatKey{X=(float)value.X,Y=(float)value.Y,Z=(float)value.Z};
            int idx;
            if(map.TryGetValue(key,out idx))return idx;
            idx=values.Count; map[key]=idx; values.Add(new Vec3(key.X,key.Y,key.Z)); return idx;
        }

        private static int AddSharedVec2(List<Vec2> values, Dictionary<Vec2FloatKey,int> map, double x, double y)
        {
            Vec2FloatKey key=new Vec2FloatKey{X=(float)x,Y=(float)y};
            int idx;
            if(map.TryGetValue(key,out idx))return idx;
            idx=values.Count; map[key]=idx; values.Add(new Vec2(key.X,key.Y)); return idx;
        }

        private static long VertexQuant(double v)
        {
            // DynaTrax stores single precision values. Quantising below float precision merges
            // identical shared ring vertices without welding genuinely different UVs/normals.
            return (long)Math.Round(v*1000000.0);
        }

        private static VertexKey MakeVertexKey(MeshVertex v)
        {
            return new VertexKey {
                PX=VertexQuant(v.P.X),PY=VertexQuant(v.P.Y),PZ=VertexQuant(v.P.Z),
                NX=VertexQuant(v.N.X),NY=VertexQuant(v.N.Y),NZ=VertexQuant(v.N.Z),
                U=VertexQuant(v.U),V=VertexQuant(v.V)
            };
        }

        private static MeshPrimitive DeduplicateVertices(MeshPrimitive source)
        {
            MeshPrimitive dst=new MeshPrimitive { MaterialId=source.MaterialId, Material=source.Material, LegacyNormals=source.LegacyNormals, ExactNormals=source.ExactNormals };
            if (source.FaceNormals != null) dst.FaceNormals = new List<Vec3>(source.FaceNormals);
            Dictionary<VertexKey,int> map=new Dictionary<VertexKey,int>();
            foreach(int oldIndex in source.Indices)
            {
                MeshVertex v=source.Vertices[oldIndex];
                VertexKey key=MakeVertexKey(v); int ni;
                if(!map.TryGetValue(key,out ni))
                {
                    ni=dst.Vertices.Count; map[key]=ni; dst.Vertices.Add(Clone(v));
                }
                dst.Indices.Add(ni);
            }
            return dst;
        }

        private static List<MeshPrimitive> SplitForOpenRails(MeshPrimitive source, int maxVertices)
        {
            List<MeshPrimitive> parts = new List<MeshPrimitive>();
            if(source.Vertices.Count<=maxVertices)
            {
                parts.Add(source); return parts;
            }

            MeshPrimitive current = null;
            Dictionary<int,int> remap = null;
            int triCount = source.Indices.Count / 3;
            for (int t = 0; t < triCount; t++)
            {
                int ia=source.Indices[t*3], ib=source.Indices[t*3+1], ic=source.Indices[t*3+2];
                int need=0;
                if(current==null || !remap.ContainsKey(ia))need++;
                if(current==null || !remap.ContainsKey(ib))need++;
                if(current==null || !remap.ContainsKey(ic))need++;
                if(current == null || current.Vertices.Count + need > maxVertices)
                {
                    current = new MeshPrimitive { MaterialId = source.MaterialId, Material = source.Material, LegacyNormals = source.LegacyNormals, ExactNormals = source.ExactNormals };
                    if (source.FaceNormals != null) current.FaceNormals = new List<Vec3>();
                    remap = new Dictionary<int,int>();
                    parts.Add(current);
                }
                if (source.FaceNormals != null) current.FaceNormals.Add(source.FaceNormals[t]);
                int[] oldIdx=new int[]{ia,ib,ic};
                for(int k=0;k<3;k++)
                {
                    int oi=oldIdx[k], ni;
                    if(!remap.TryGetValue(oi,out ni))
                    {
                        ni=current.Vertices.Count;remap[oi]=ni;current.Vertices.Add(Clone(source.Vertices[oi]));
                    }
                    current.Indices.Add(ni);
                }
            }
            return parts;
        }

        private static bool IsFinite(double v)
        {
            return !double.IsNaN(v) && !double.IsInfinity(v);
        }

        private static void ValidateForOpenRails(List<LodMeshSet> lods)
        {
            if (lods == null || lods.Count == 0) throw new InvalidDataException(Localizer.T("Shape nemá LOD."));
            foreach (LodMeshSet set in lods)
            {
                if (!IsFinite(set.Distance) || set.Distance <= 0) throw new InvalidDataException(Localizer.T("Neplatná LOD vzdálenost."));
                if (set.Meshes.Count == 0) throw new InvalidDataException("LOD bez subobjektu.");
                foreach (MeshPrimitive m in set.Meshes)
                {
                    if (m.Material == null || string.IsNullOrEmpty(m.Material.Texture)) throw new InvalidDataException(Localizer.T("Subobjekt nemá platný materiál/texturu."));
                    if (m.Vertices.Count == 0 || m.Vertices.Count > MaxOrVerticesPerPrimitive) throw new InvalidDataException(string.Format(Inv,Localizer.T("Neplatný počet vrcholů subobjektu: {0}"),m.Vertices.Count));
                    if (m.Indices.Count == 0 || (m.Indices.Count % 3) != 0) throw new InvalidDataException(Localizer.T("Neplatný indexed_trilist."));
                    for (int i=0;i<m.Vertices.Count;i++)
                    {
                        MeshVertex v=m.Vertices[i];
                        if (v==null || !IsFinite(v.P.X)||!IsFinite(v.P.Y)||!IsFinite(v.P.Z)||!IsFinite(v.N.X)||!IsFinite(v.N.Y)||!IsFinite(v.N.Z)||!IsFinite(v.U)||!IsFinite(v.V))
                            throw new InvalidDataException(string.Format(Inv,Localizer.T("Neplatná číselná hodnota ve vrcholu {0}."),i));
                        double nl=v.N.X*v.N.X+v.N.Y*v.N.Y+v.N.Z*v.N.Z;
                        if (!IsFinite(nl) || nl < 1e-10) throw new InvalidDataException(string.Format(Inv,Localizer.T("Nulová/neplatná normála ve vrcholu {0}."),i));
                    }
                    foreach (int idx in m.Indices) if (idx < 0 || idx >= m.Vertices.Count) throw new InvalidDataException("Index vrcholu mimo rozsah: " + idx + ".");
                }
            }
        }

        private static string N(double v) { if (!IsFinite(v)) throw new InvalidDataException("Shape obsahuje NaN/Infinity."); return v.ToString("0.######",Inv); }
        private static string Q(string s) { return s.IndexOf(' ')>=0 ? "\""+s.Replace("\"","\\\"")+"\"" : s; }

        // Binary JINX token IDs used by MSTS/OpenRails Shape format.
        private const ushort T_POINT=2, T_VECTOR=3, T_NORMAL_IDXS=6, T_POINTS=7, T_UV_POINT=8, T_UV_POINTS=9,
            T_COLOURS=11, T_IMAGE=13, T_IMAGES=14, T_TEXTURE=15, T_TEXTURES=16, T_LIGHT_MATERIALS=18,
            T_LOD_CONTROLS=31, T_LOD_CONTROL=32, T_DISTANCE_LEVELS_HEADER=33, T_DISTANCE_LEVEL_HEADER=34,
            T_DLEVEL_SELECTION=35, T_DISTANCE_LEVELS=36, T_DISTANCE_LEVEL=37, T_SUB_OBJECTS=38,
            T_SUB_OBJECT=39, T_SUB_OBJECT_HEADER=40, T_GEOMETRY_INFO=41, T_GEOMETRY_NODES=42,
            T_GEOMETRY_NODE=43, T_GEOMETRY_NODE_MAP=44, T_CULLABLE_PRIMS=45, T_VTX_STATE=46,
            T_VTX_STATES=47, T_VERTEX=48, T_VERTEX_UVS=49, T_VERTICES=50, T_VERTEX_SET=51,
            T_VERTEX_SETS=52, T_PRIMITIVES=53, T_PRIM_STATE=54, T_PRIM_STATES=55,
            T_PRIM_STATE_IDX=56, T_INDEXED_TRILIST=60, T_TEX_IDXS=61, T_VERTEX_IDXS=63,
            T_FLAGS=64, T_MATRIX=65, T_MATRICES=66, T_HIERARCHY=67, T_VOLUMES=68,
            T_VOL_SPHERE=69, T_SHAPE_HEADER=70, T_SHAPE=71, T_SHADER_NAMES=72,
            T_TEXTURE_FILTER_NAMES=74, T_SORT_VECTORS=76, T_LIGHT_MODEL_CFGS=79,
            T_LIGHT_MODEL_CFG=80, T_UV_OPS=81, T_UV_OP_COPY=84, T_SUBOBJECT_SHADERS=104,
            T_SUBOBJECT_LIGHT_CFGS=105, T_NAMED_FILTER_MODE=125, T_NAMED_SHADER=129;

        private sealed class SphereInfo
        {
            public Vec3 Center;
            public double Radius;
        }

        private sealed class TextureEntry
        {
            public int ImageIndex;
            public int FilterIndex;
            public float MipBias;
            public uint BorderColor;
        }

        private sealed class PrimStateEntry
        {
            public string Label;
            public int ShaderIndex;
            public int TextureIndex;
            public int VertexStateIndex;
            public int AlphaTest;
            public int ZBufferMode;
        }

        private static string ProfileMatrixLabel(DppProfile profile)
        {
            string pkg=(profile!=null && profile.Package!=null)?(profile.Package.Id??""):"";
            string id=profile==null?"":(profile.Id??"");
            if(!string.IsNullOrEmpty(pkg) && !string.IsNullOrEmpty(id))return pkg+"."+id+".track";
            if(!string.IsNullOrEmpty(id))return "DTC."+id+".track";
            return "DTC_MAIN";
        }

        private static void WriteMstsShape(string path, DppProfile profile, List<LodMeshSet> lods, out double minX, out double minY, out double minZ, out double maxX, out double maxY, out double maxZ)
        {
            // Flatten every LOD subobject once; DynaTrax uses one sort vector and one
            // dedicated volume for every subobject plus volume 0 for the whole shape.
            List<MeshPrimitive> allMeshes = new List<MeshPrimitive>();
            foreach (LodMeshSet set in lods)
                foreach (MeshPrimitive m in set.Meshes) allMeshes.Add(m);

            Dictionary<MeshPrimitive,int> meshOrdinal = new Dictionary<MeshPrimitive,int>();
            for (int i=0;i<allMeshes.Count;i++) meshOrdinal[allMeshes[i]]=i;

            List<Vec3> points=new List<Vec3>();
            List<Vec3> normals=new List<Vec3>();
            List<Vec2> uvs=new List<Vec2>();
            Dictionary<Vec3FloatKey,int> pointMap=new Dictionary<Vec3FloatKey,int>();
            Dictionary<Vec3FloatKey,int> normalMap=new Dictionary<Vec3FloatKey,int>();
            Dictionary<Vec2FloatKey,int> uvMap=new Dictionary<Vec2FloatKey,int>();
            Dictionary<MeshPrimitive,int[]> meshPointIndices=new Dictionary<MeshPrimitive,int[]>();
            Dictionary<MeshPrimitive,int[]> meshNormalIndices=new Dictionary<MeshPrimitive,int[]>();
            Dictionary<MeshPrimitive,int[]> meshUvIndices=new Dictionary<MeshPrimitive,int[]>();
            Dictionary<MeshPrimitive,int[]> meshFaceNormalIndices=new Dictionary<MeshPrimitive,int[]>();
            List<SphereInfo> meshSpheres=new List<SphereInfo>();

            minX=minY=minZ=double.PositiveInfinity;
            maxX=maxY=maxZ=double.NegativeInfinity;

            foreach(MeshPrimitive m in allMeshes)
            {
                int[] pidx=new int[m.Vertices.Count];
                int[] nidx=new int[m.Vertices.Count];
                int[] uidx=new int[m.Vertices.Count];
                for(int i=0;i<m.Vertices.Count;i++)
                {
                    MeshVertex v=m.Vertices[i];
                    pidx[i]=AddSharedVec3(points,pointMap,v.P);
                    nidx[i]=AddSharedVec3(normals,normalMap,(m.LegacyNormals||m.ExactNormals)?v.N:v.N.Normalized());
                    uidx[i]=AddSharedVec2(uvs,uvMap,v.U,v.V);
                    minX=Math.Min(minX,v.P.X); minY=Math.Min(minY,v.P.Y); minZ=Math.Min(minZ,v.P.Z);
                    maxX=Math.Max(maxX,v.P.X); maxY=Math.Max(maxY,v.P.Y); maxZ=Math.Max(maxZ,v.P.Z);
                }
                meshPointIndices[m]=pidx;
                meshNormalIndices[m]=nidx;
                meshUvIndices[m]=uidx;
                meshSpheres.Add(CalcSphere(m.Vertices));
            }
            if (double.IsInfinity(minX)) { minX=minY=minZ=-1; maxX=maxY=maxZ=1; }

            foreach(MeshPrimitive m in allMeshes)
            {
                int tri=m.Indices.Count/3;
                int[] fidx=new int[tri];
                for(int t=0;t<tri;t++)
                {
                    MeshVertex va=m.Vertices[m.Indices[t*3]];
                    MeshVertex vb=m.Vertices[m.Indices[t*3+1]];
                    MeshVertex vc=m.Vertices[m.Indices[t*3+2]];
                    Vec3 fn=Vec3.Cross(Vec3.Sub(vb.P,va.P),Vec3.Sub(vc.P,va.P)).Normalized();
                    if (m.LegacyNormals) fn=LegacyFaceNormal(va.P,vb.P,vc.P);
                    if (m.ExactNormals && m.FaceNormals != null && t < m.FaceNormals.Count) fn=m.FaceNormals[t];
                    fidx[t]=AddSharedVec3(normals,normalMap,fn);
                }
                meshFaceNormalIndices[m]=fidx;
            }

            SphereInfo whole=CalcSphereFromBounds(minX,minY,minZ,maxX,maxY,maxZ,allMeshes);

            Dictionary<string,int> shaderMap=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string,int> filterMap=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string,int> imageMap=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
            List<string> shaders=new List<string>(), filters=new List<string>(), images=new List<string>();
            foreach(MeshPrimitive m in allMeshes)
            {
                string sh=string.IsNullOrEmpty(m.Material.Shader)?"TexDiff":m.Material.Shader;
                string fi=string.IsNullOrEmpty(m.Material.Filter)?"LinearMipLinear":m.Material.Filter;
                string im=m.Material.Texture;
                AddName(shaderMap,shaders,sh); AddName(filterMap,filters,fi); AddName(imageMap,images,im);
            }

            List<TextureEntry> textures=new List<TextureEntry>();
            Dictionary<string,int> textureMap=new Dictionary<string,int>(StringComparer.Ordinal);
            Dictionary<MeshPrimitive,int> meshTexture=new Dictionary<MeshPrimitive,int>();
            foreach(MeshPrimitive m in allMeshes)
            {
                string fi=string.IsNullOrEmpty(m.Material.Filter)?"LinearMipLinear":m.Material.Filter;
                float mip=float.IsNaN(m.Material.MipBias)?-1f:m.Material.MipBias;
                int ii=imageMap[m.Material.Texture], ff=filterMap[fi];
                string key=ii.ToString(Inv)+"|"+ff.ToString(Inv)+"|"+mip.ToString("R",Inv);
                int ti;
                if(!textureMap.TryGetValue(key,out ti))
                {
                    ti=textures.Count; textureMap[key]=ti;
                    textures.Add(new TextureEntry{ImageIndex=ii,FilterIndex=ff,MipBias=mip,BorderColor=0xff000000U});
                }
                meshTexture[m]=ti;
            }

            // One identity matrix is sufficient for generated world-space geometry.
            // The state values themselves match DynaTrax: flags=0, LightMat=-5,
            // LightCfg=0, LightFlags=2.
            const int matrixCount=1;
            // vtx_state 0 = LightMat -5 (OptSpecular0) jako dosud. Materiály ze starých
            // .profile si nesou vlastní světelný materiál z material= (DynaTrax 0.52:
            // OptSpecular25 = -6, OptFullBright = -8, ...); každý další dostane vlastní vtx_state.
            List<int> vertexStateLights=new List<int>{-5};
            Dictionary<MeshPrimitive,int> meshVertexState=new Dictionary<MeshPrimitive,int>();
            foreach(MeshPrimitive m in allMeshes)
            {
                int light=(m.Material!=null && (m.Material.FromLegacyProfile || m.Material.ExactRenderState) && m.Material.LightMaterial!=int.MinValue)?m.Material.LightMaterial:-5;
                int vi=vertexStateLights.IndexOf(light);
                if(vi<0){vi=vertexStateLights.Count;vertexStateLights.Add(light);}
                meshVertexState[m]=vi;
            }

            List<PrimStateEntry> primStates=new List<PrimStateEntry>();
            Dictionary<string,int> primStateMap=new Dictionary<string,int>(StringComparer.Ordinal);
            Dictionary<MeshPrimitive,int> meshPrimState=new Dictionary<MeshPrimitive,int>();
            foreach(MeshPrimitive m in allMeshes)
            {
                string sh=string.IsNullOrEmpty(m.Material.Shader)?"TexDiff":m.Material.Shader;
                int shader=shaderMap[sh], tex=meshTexture[m], alpha=AlphaTestMode(m.Material), zbuf=ZBufferMode(m.Material);
                string label=string.IsNullOrEmpty(m.Material.Id)?"DTC_material":m.Material.Id;
                int vtxState=meshVertexState[m];
                string key=label+"|"+shader+"|"+tex+"|"+alpha+"|"+zbuf+(vtxState==0?"":"|v"+vtxState.ToString(Inv));
                int pi;
                if(!primStateMap.TryGetValue(key,out pi))
                {
                    pi=primStates.Count; primStateMap[key]=pi;
                    primStates.Add(new PrimStateEntry{Label=label,ShaderIndex=shader,TextureIndex=tex,VertexStateIndex=vtxState,AlphaTest=alpha,ZBufferMode=zbuf});
                }
                meshPrimState[m]=pi;
            }

            byte[] binaryBody;
            using(MemoryStream ms=new MemoryStream())
            using(BinaryWriter bw=new BinaryWriter(ms,Encoding.Unicode,true))
            {
                bw.Write(Encoding.ASCII.GetBytes("JINX0s1b______\r\n"));
                JinxBlock(bw,T_SHAPE,"",delegate(BinaryWriter shape)
                {
                    JinxBlock(shape,T_SHAPE_HEADER,"",delegate(BinaryWriter x){x.Write((uint)0);x.Write((uint)0);});
                    JinxBlock(shape,T_VOLUMES,"",delegate(BinaryWriter x){x.Write(allMeshes.Count+1);WriteSphere(x,whole);foreach(SphereInfo sp in meshSpheres)WriteSphere(x,sp);});
                    JinxBlock(shape,T_SHADER_NAMES,"",delegate(BinaryWriter x){x.Write(shaders.Count);foreach(string a in shaders)JinxBlock(x,T_NAMED_SHADER,"",delegate(BinaryWriter q){WriteJinxString(q,a);});});
                    JinxBlock(shape,T_TEXTURE_FILTER_NAMES,"",delegate(BinaryWriter x){x.Write(filters.Count);foreach(string a in filters)JinxBlock(x,T_NAMED_FILTER_MODE,"",delegate(BinaryWriter q){WriteJinxString(q,a);});});
                    JinxBlock(shape,T_POINTS,"",delegate(BinaryWriter x){x.Write(points.Count);foreach(Vec3 a in points)JinxBlock(x,T_POINT,"",delegate(BinaryWriter q){q.Write((float)a.X);q.Write((float)a.Y);q.Write((float)a.Z);});});
                    JinxBlock(shape,T_UV_POINTS,"",delegate(BinaryWriter x){x.Write(uvs.Count);foreach(Vec2 a in uvs)JinxBlock(x,T_UV_POINT,"",delegate(BinaryWriter q){q.Write((float)a.X);q.Write((float)a.Z);});});
                    JinxBlock(shape,5,"",delegate(BinaryWriter x){x.Write(normals.Count);foreach(Vec3 a in normals)JinxBlock(x,T_VECTOR,"",delegate(BinaryWriter q){q.Write((float)a.X);q.Write((float)a.Y);q.Write((float)a.Z);});});
                    JinxBlock(shape,T_SORT_VECTORS,"",delegate(BinaryWriter x){x.Write(meshSpheres.Count);foreach(SphereInfo sp in meshSpheres)JinxBlock(x,T_VECTOR,"",delegate(BinaryWriter q){q.Write((float)sp.Center.X);q.Write((float)sp.Center.Y);q.Write((float)sp.Center.Z);});});
                    JinxBlock(shape,T_COLOURS,"",delegate(BinaryWriter x){x.Write(0);});
                    JinxBlock(shape,T_MATRICES,"",delegate(BinaryWriter x){x.Write(matrixCount);JinxBlock(x,T_MATRIX,ProfileMatrixLabel(profile),delegate(BinaryWriter q){WriteIdentityMatrix(q);});});
                    JinxBlock(shape,T_IMAGES,"",delegate(BinaryWriter x){x.Write(images.Count);foreach(string a in images)JinxBlock(x,T_IMAGE,"",delegate(BinaryWriter q){WriteJinxString(q,a);});});
                    JinxBlock(shape,T_TEXTURES,"",delegate(BinaryWriter x){x.Write(textures.Count);foreach(TextureEntry t in textures)JinxBlock(x,T_TEXTURE,"",delegate(BinaryWriter q){q.Write(t.ImageIndex);q.Write(t.FilterIndex);q.Write(t.MipBias);q.Write(t.BorderColor);});});
                    JinxBlock(shape,T_LIGHT_MATERIALS,"",delegate(BinaryWriter x){x.Write(0);});
                    JinxBlock(shape,T_LIGHT_MODEL_CFGS,"",delegate(BinaryWriter x){x.Write(1);JinxBlock(x,T_LIGHT_MODEL_CFG,"",delegate(BinaryWriter q){q.Write((uint)0);JinxBlock(q,T_UV_OPS,"",delegate(BinaryWriter u){u.Write(1);JinxBlock(u,T_UV_OP_COPY,"",delegate(BinaryWriter z){z.Write(1);z.Write(0);});});});});
                    JinxBlock(shape,T_VTX_STATES,"",delegate(BinaryWriter x){x.Write(vertexStateLights.Count);foreach(int light in vertexStateLights)JinxBlock(x,T_VTX_STATE,"",delegate(BinaryWriter q){q.Write((uint)0);q.Write(0);q.Write(light);q.Write(0);q.Write((uint)2);});});
                    JinxBlock(shape,T_PRIM_STATES,"",delegate(BinaryWriter x)
                    {
                        x.Write(primStates.Count);
                        foreach(PrimStateEntry ps in primStates)
                            JinxBlock(x,T_PRIM_STATE,ps.Label,delegate(BinaryWriter q)
                            {
                                q.Write((uint)0);q.Write(ps.ShaderIndex);
                                JinxBlock(q,T_TEX_IDXS,"",delegate(BinaryWriter z){z.Write(1);z.Write(ps.TextureIndex);});
                                q.Write(0f);q.Write(ps.VertexStateIndex);q.Write(ps.AlphaTest);q.Write(0);q.Write(ps.ZBufferMode);
                            });
                    });
                    JinxBlock(shape,T_LOD_CONTROLS,"",delegate(BinaryWriter x)
                    {
                        x.Write(1);
                        JinxBlock(x,T_LOD_CONTROL,"",delegate(BinaryWriter lc)
                        {
                            JinxBlock(lc,T_DISTANCE_LEVELS_HEADER,"",delegate(BinaryWriter q){q.Write(0);});
                            JinxBlock(lc,T_DISTANCE_LEVELS,"",delegate(BinaryWriter dl)
                            {
                                dl.Write(lods.Count);
                                foreach(LodMeshSet set in lods)
                                {
                                    JinxBlock(dl,T_DISTANCE_LEVEL,"",delegate(BinaryWriter lev)
                                    {
                                        JinxBlock(lev,T_DISTANCE_LEVEL_HEADER,"",delegate(BinaryWriter h)
                                        {
                                            JinxBlock(h,T_DLEVEL_SELECTION,"",delegate(BinaryWriter q){q.Write(set.Distance);});
                                            JinxBlock(h,T_HIERARCHY,"",delegate(BinaryWriter q){q.Write(matrixCount);q.Write(-1);});
                                        });
                                        JinxBlock(lev,T_SUB_OBJECTS,"",delegate(BinaryWriter so)
                                        {
                                            so.Write(set.Meshes.Count);
                                            foreach(MeshPrimitive m in set.Meshes)
                                            {
                                                int ord=meshOrdinal[m];
                                                WriteBinarySubObject(so,m,meshPointIndices[m],meshNormalIndices[m],meshUvIndices[m],meshFaceNormalIndices[m],meshPrimState[m],meshVertexState[m],shaderMap[string.IsNullOrEmpty(m.Material.Shader)?"TexDiff":m.Material.Shader],ord,1+ord,matrixCount);
                                            }
                                        });
                                    });
                                }
                            });
                        });
                    });
                });
                binaryBody=ms.ToArray();
            }

            WriteCompressedBinarySimis(path,binaryBody);
            VerifyWrittenBinaryShape(path);
        }

        private static void AddName(Dictionary<string,int> map,List<string> list,string value)
        {
            if(!map.ContainsKey(value)){map[value]=list.Count;list.Add(value);}
        }

        private static SphereInfo CalcSphere(List<MeshVertex> vertices)
        {
            if(vertices==null || vertices.Count==0)return new SphereInfo{Center=new Vec3(0,0,0),Radius=1};
            double ax=double.PositiveInfinity,ay=double.PositiveInfinity,az=double.PositiveInfinity,bx=double.NegativeInfinity,by=double.NegativeInfinity,bz=double.NegativeInfinity;
            foreach(MeshVertex v in vertices){ax=Math.Min(ax,v.P.X);ay=Math.Min(ay,v.P.Y);az=Math.Min(az,v.P.Z);bx=Math.Max(bx,v.P.X);by=Math.Max(by,v.P.Y);bz=Math.Max(bz,v.P.Z);}
            Vec3 c=new Vec3((ax+bx)*0.5,(ay+by)*0.5,(az+bz)*0.5);double r=0;
            foreach(MeshVertex v in vertices){double dx=v.P.X-c.X,dy=v.P.Y-c.Y,dz=v.P.Z-c.Z;r=Math.Max(r,Math.Sqrt(dx*dx+dy*dy+dz*dz));}
            return new SphereInfo{Center=c,Radius=Math.Max(0.01,r)};
        }

        private static SphereInfo CalcSphereFromBounds(double minX,double minY,double minZ,double maxX,double maxY,double maxZ,List<MeshPrimitive> all)
        {
            Vec3 c=new Vec3((minX+maxX)*0.5,(minY+maxY)*0.5,(minZ+maxZ)*0.5);double r=0;
            foreach(MeshPrimitive m in all)foreach(MeshVertex v in m.Vertices){double dx=v.P.X-c.X,dy=v.P.Y-c.Y,dz=v.P.Z-c.Z;r=Math.Max(r,Math.Sqrt(dx*dx+dy*dy+dz*dz));}
            return new SphereInfo{Center=c,Radius=Math.Max(1.0,r*1.02)};
        }

        private static void WriteSphere(BinaryWriter bw,SphereInfo sp)
        {
            JinxBlock(bw,T_VOL_SPHERE,"",delegate(BinaryWriter q){JinxBlock(q,T_VECTOR,"",delegate(BinaryWriter v){v.Write((float)sp.Center.X);v.Write((float)sp.Center.Y);v.Write((float)sp.Center.Z);});q.Write((float)sp.Radius);});
        }

        private static void WriteIdentityMatrix(BinaryWriter q)
        {
            q.Write(1f);q.Write(0f);q.Write(0f); q.Write(0f);q.Write(1f);q.Write(0f); q.Write(0f);q.Write(0f);q.Write(1f); q.Write(0f);q.Write(0f);q.Write(0f);
        }

        private static void WriteBinarySubObject(BinaryWriter owner,MeshPrimitive m,int[] pointIndices,int[] normalIndices,int[] uvIndices,int[] faceNormalIndices,int primStateIndex,int vertexStateIndex,int shaderIndex,int sortVectorIndex,int volumeIndex,int matrixCount)
        {
            int tri=m.Indices.Count/3,count=m.Vertices.Count;
            uint subFlags=(uint)(IsSortedSubObject(m.Material)?0x100:0);
            JinxBlock(owner,T_SUB_OBJECT,"",delegate(BinaryWriter so)
            {
                JinxBlock(so,T_SUB_OBJECT_HEADER,"",delegate(BinaryWriter h)
                {
                    h.Write(subFlags);h.Write(sortVectorIndex);h.Write(volumeIndex);h.Write((uint)466);h.Write((uint)452);
                    JinxBlock(h,T_GEOMETRY_INFO,"",delegate(BinaryWriter g)
                    {
                        g.Write(tri);g.Write(1);g.Write(0);g.Write(tri*3);g.Write(0);g.Write(0);g.Write(1);g.Write(0);g.Write(0);g.Write(0);
                        JinxBlock(g,T_GEOMETRY_NODES,"",delegate(BinaryWriter ns)
                        {
                            ns.Write(1);
                            JinxBlock(ns,T_GEOMETRY_NODE,"",delegate(BinaryWriter n){n.Write(1);n.Write(0);n.Write(0);n.Write(0);n.Write(0);JinxBlock(n,T_CULLABLE_PRIMS,"",delegate(BinaryWriter c){c.Write(1);c.Write(tri);c.Write(tri*3);});});
                        });
                        JinxBlock(g,T_GEOMETRY_NODE_MAP,"",delegate(BinaryWriter mp){mp.Write(matrixCount);mp.Write(0);});
                    });
                    JinxBlock(h,T_SUBOBJECT_SHADERS,"",delegate(BinaryWriter sh){sh.Write(1);sh.Write(shaderIndex);});
                    JinxBlock(h,T_SUBOBJECT_LIGHT_CFGS,"",delegate(BinaryWriter li){li.Write(1);li.Write(0);});
                    h.Write(0);
                });
                JinxBlock(so,T_VERTICES,"",delegate(BinaryWriter vs)
                {
                    vs.Write(count);
                    for(int i=0;i<count;i++)
                    {
                        int pi=pointIndices[i], ni=normalIndices[i], ui=uvIndices[i];
                        JinxBlock(vs,T_VERTEX,"",delegate(BinaryWriter v){v.Write((uint)0);v.Write(pi);v.Write(ni);v.Write((uint)0xff969696U);v.Write((uint)0xff808080U);JinxBlock(v,T_VERTEX_UVS,"",delegate(BinaryWriter u){u.Write(1);u.Write(ui);});});
                    }
                });
                JinxBlock(so,T_VERTEX_SETS,"",delegate(BinaryWriter sets){sets.Write(1);JinxBlock(sets,T_VERTEX_SET,"",delegate(BinaryWriter q){q.Write(vertexStateIndex);q.Write(0);q.Write(count);});});
                JinxBlock(so,T_PRIMITIVES,"",delegate(BinaryWriter ps)
                {
                    ps.Write(2);
                    JinxBlock(ps,T_PRIM_STATE_IDX,"",delegate(BinaryWriter q){q.Write(primStateIndex);});
                    JinxBlock(ps,T_INDEXED_TRILIST,"",delegate(BinaryWriter it)
                    {
                        JinxBlock(it,T_VERTEX_IDXS,"",delegate(BinaryWriter q){q.Write(m.Indices.Count);foreach(int idx in m.Indices)q.Write(idx);});
                        JinxBlock(it,T_NORMAL_IDXS,"",delegate(BinaryWriter q){q.Write(tri);for(int t=0;t<tri;t++){q.Write(faceNormalIndices[t]);q.Write(3);}});
                        JinxBlock(it,T_FLAGS,"",delegate(BinaryWriter q){q.Write(tri);for(int t=0;t<tri;t++)q.Write((uint)0);});
                    });
                });
            });
        }

        private static bool IsSortedSubObject(DppMaterial m)
        {
            if(m==null)return false;
            string id=(m.Id??"").ToLowerInvariant();
            return AlphaTestMode(m)>0 || id.IndexOf("sleeper")>=0 || id.IndexOf("clamp")>=0;
        }

        private static int ZBufferMode(DppMaterial m)
        {
            if(m==null)return 1;

            // DPP tag 23 není obecný render flag, ale hodnota odpovídající ZBufMode
            // v DynaTrax prim_state. Ověřeno proti referencím DB3 i US1HE:
            // DB trackbed = 3, rail vrstvy = 1; US1HE přepisuje track/embankment
            // vrstvy na 1 a DynaTrax-2434.s je také zapisuje jako ZBufMode=1.
            // Explicitní hodnota z profilu má proto vždy přednost před heuristikou.
            if(m.Flags!=int.MinValue)return m.Flags;

            string id=(m.Id??"").ToLowerInvariant();
            if(id.IndexOf("rail")>=0 || id.IndexOf("rside")>=0 || id.IndexOf("rtop")>=0 || id.IndexOf("clamp")>=0)return 1;
            return 3;
        }

        private static int AlphaTestMode(DppMaterial m)
        {
            if (m != null && m.AlphaTestMode != int.MinValue) return m.AlphaTestMode;
            string id=(m==null?"":(m.Id??"")).ToLowerInvariant();
            if (id.IndexOf("clamp")>=0 || id.IndexOf("sleeperbase")>=0) return 1;
            return 0;
        }

        private static void JinxBlock(BinaryWriter target,ushort token,string label,Action<BinaryWriter> payload)
        {
            if(label==null)label="";
            if(label.Length>255)throw new InvalidDataException(Localizer.T("JINX label je příliš dlouhý: ")+label);
            byte[] data;
            using(MemoryStream ms=new MemoryStream())
            using(BinaryWriter q=new BinaryWriter(ms,Encoding.Unicode,true))
            { payload(q); q.Flush(); data=ms.ToArray(); }
            target.Write(token);target.Write((ushort)0);
            uint remaining=(uint)(1+label.Length*2+data.Length);
            target.Write(remaining);target.Write((byte)label.Length);
            if(label.Length>0)target.Write(Encoding.Unicode.GetBytes(label));
            target.Write(data);
        }

        private static void WriteJinxString(BinaryWriter bw,string value)
        {
            if(value==null)value="";
            if(value.Length>ushort.MaxValue)throw new InvalidDataException(Localizer.T("JINX string je příliš dlouhý."));
            bw.Write((ushort)value.Length);if(value.Length>0)bw.Write(Encoding.Unicode.GetBytes(value));
        }

        private static uint Adler32(byte[] data)
        {
            const uint Mod=65521;uint a=1,b=0;
            for(int i=0;i<data.Length;i++){a=(a+data[i])%Mod;b=(b+a)%Mod;}
            return (b<<16)|a;
        }

        private static bool IsCompleteZlibStream(byte[] data,uint adler)
        {
            if(data==null || data.Length<6)return false;
            int cmf=data[0],flg=data[1];
            if((cmf&15)!=8 || (((cmf<<8)+flg)%31)!=0)return false;
            int n=data.Length;
            return data[n-4]==(byte)((adler>>24)&255) && data[n-3]==(byte)((adler>>16)&255)
                && data[n-2]==(byte)((adler>>8)&255) && data[n-1]==(byte)(adler&255);
        }

        private static void WriteCompressedBinarySimis(string path,byte[] uncompressed)
        {
            byte[] deflated;
            using(MemoryStream ms=new MemoryStream())
            {
                using(DeflateStream ds=new DeflateStream(ms,CompressionMode.Compress,true))
                    ds.Write(uncompressed,0,uncompressed.Length);
                deflated=ms.ToArray();
            }
            uint ad=Adler32(uncompressed);
            using(FileStream fs=new FileStream(path,FileMode.Create,FileAccess.Write,FileShare.None))
            using(BinaryWriter bw=new BinaryWriter(fs))
            {
                bw.Write(Encoding.ASCII.GetBytes("SIMISA@F"));
                bw.Write((uint)uncompressed.Length);
                bw.Write(Encoding.ASCII.GetBytes("@@@@"));
                // .NET Framework obvykle vrací raw DEFLATE. Pokud by konkrétní runtime
                // už vrátil kompletní zlib stream, poznáme jej i podle koncového Adler32.
                if(IsCompleteZlibStream(deflated,ad))
                    bw.Write(deflated);
                else
                {
                    bw.Write((byte)0x78); bw.Write((byte)0x9C);
                    bw.Write(deflated);
                    bw.Write((byte)((ad>>24)&255));bw.Write((byte)((ad>>16)&255));bw.Write((byte)((ad>>8)&255));bw.Write((byte)(ad&255));
                }
            }
        }

        private static void VerifyWrittenBinaryShape(string path)
        {
            byte[] raw=File.ReadAllBytes(path);
            if(raw.Length<24 || Encoding.ASCII.GetString(raw,0,8)!="SIMISA@F")throw new InvalidDataException(Localizer.T("Binární Shape nemá SIMISA@F hlavičku."));
            uint expected=BitConverter.ToUInt32(raw,8);
            using(FileStream fs=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
            {
                fs.Position=18; // skip SIMISA@F + size + @@@@ + zlib CMF/FLG
                using(DeflateStream ds=new DeflateStream(fs,CompressionMode.Decompress))
                using(MemoryStream ms=new MemoryStream())
                {
                    ds.CopyTo(ms);byte[] d=ms.ToArray();
                    if(d.Length!=(int)expected)throw new InvalidDataException(string.Format(Inv,Localizer.T("Binární Shape: nesedí rozbalená velikost ({0}/{1})."),d.Length,expected));
                    if(d.Length<25 || Encoding.ASCII.GetString(d,0,16)!="JINX0s1b______\r\n")throw new InvalidDataException(Localizer.T("Binární Shape: chybí JINX0s1b subheader."));
                    if(BitConverter.ToUInt16(d,16)!=T_SHAPE)throw new InvalidDataException(Localizer.T("Binární Shape: první blok není shape."));
                    uint len=BitConverter.ToUInt32(d,20);
                    if(16+8+len!=d.Length)throw new InvalidDataException(Localizer.T("Binární Shape: nesedí délka hlavního shape bloku."));
                }
            }
        }

        private static void WriteShapeDescriptor(string shapePath, double minX, double minY, double minZ, double maxX, double maxY, double maxZ)
        {
            string sdPath=Path.ChangeExtension(shapePath,".sd");
            using(StreamWriter w=new StreamWriter(sdPath,false,Encoding.Unicode))
            {
                // Deliberately matches real DynaTrax .sd output: no bounding box.
                w.WriteLine("SIMISA@@@@@@@@@@JINX0t1t______");w.WriteLine();
                w.WriteLine("shape ( "+Path.GetFileName(shapePath));
                w.WriteLine("      ESD_Detail_Level ( 0 )");
                w.WriteLine("      ESD_Alternative_Texture ( 2 )");
                w.WriteLine("      ESD_No_Visual_Obstruction ()");
                w.WriteLine(")");
            }
        }
    }
}
