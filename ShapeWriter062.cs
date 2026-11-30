using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace MstsDynamicTrackConverter
{
    // =====================================================================================
    // Generování Shape z binárních .dpp profilů přesně podle DynaTrax 0.62
    // (dynatrax_v0.62.exe: common.makeShape, tsSections.getVectorByDistance, rotateXZ,
    //  mstsShapeClass.addFaces / calcNormal / points / uvpoints / normals).
    //
    //  - Každý objekt LOD (matice v DynaTraxu) má vlastní seznam ploch; vyhlazování normál
    //    probíhá jen uvnitř objektu.
    //  - Nástroj typ 0 (Extrusion): kolej se prochází od 0 v krocích minSegLen a řez vznikne,
    //    jakmile se směr změní o minSegAng nebo délka od posledního řezu dosáhne maxSegLen
    //    (všechny tři hodnoty / (kvalita LOD / 100)); poslední řez je vždy na konci koleje.
    //    Hrana profilu k,k+1 = trojúhelníky (k@a, k@b, k+1@a) a (k+1@a, k@b, k+1@b);
    //    po bodu s isEnd se další hrana vynechá. UV: u = d/uScale (je-li uScale > 0, jinak
    //    u z bodu), v = d/vScale (je-li vScale > 0, jinak v z bodu); zapisuje se (u, -v).
    //  - Typ 1 (EndShape): trojúhelníky z bodů (k,k+1,k+2) na začátku koleje, na konci
    //    se zrcadlením mirrorX/mirrorZ a obráceným pořadím (není-li mirrorZ). UV (u, -v).
    //  - Typ 2 (ShapeArray): stejné trojúhelníky opakované od offset po interval.
    //  - Normály: smoothing_group 0 = normála plochy, jinak normalizovaný součet normál
    //    ploch stejné skupiny se shodnou polohou bodu. Body na 4 místa, UV na 5, normály na 4.
    // =====================================================================================
    public static partial class ShapeGenerator
    {
        private struct Vec062 { public float X, Y, Z, Angle; }

        private sealed class Section062
        {
            public float Length, Radius, Angle, StartX, StartY, StartZ, StartAngle;
            public bool IsCurve { get { return Radius != 0f; } }
            public float Distance { get { return IsCurve ? Math.Abs(Angle * Radius) : Math.Abs(Length); } }

            public Vec062 VectorAt(float dist)
            {
                if (dist == float.MaxValue) dist = Distance;
                float num = 0f, num2 = 0f, num3 = Angle;
                Vec062 r = new Vec062();
                if (dist > 0f)
                {
                    if (IsCurve)
                    {
                        if (dist < Distance) num3 = dist / Distance * num3;
                        float num4 = (float)((double)(num + Radius) * Math.Cos(num3) - (double)num2 * Math.Sin(num3) - (double)Radius);
                        float num5 = (float)((double)(num + Radius) * Math.Sin(num3) + (double)num2 * Math.Cos(num3));
                        r.X = (float)((double)StartX + ((double)num4 * Math.Cos(StartAngle) - (double)num5 * Math.Sin(StartAngle)));
                        r.Z = (float)((double)StartZ + ((double)num4 * Math.Sin(StartAngle) + (double)num5 * Math.Cos(StartAngle)));
                        r.Y = StartY;
                        r.Angle = StartAngle + num3;
                    }
                    else
                    {
                        float obj = Length;
                        if (dist != 0f) obj = dist / Distance * Length;
                        num2 = num2 + obj;
                        float num6 = (float)((double)num * Math.Cos(StartAngle + num3) - (double)num2 * Math.Sin(StartAngle + num3));
                        float num7 = (float)((double)num * Math.Sin(StartAngle + num3) + (double)num2 * Math.Cos(StartAngle + num3));
                        r.X = num6 + StartX;
                        r.Z = num7 + StartZ;
                        r.Y = StartY;
                        r.Angle = StartAngle + num3;
                    }
                }
                else
                {
                    r.X = StartX; r.Z = StartZ; r.Y = StartY; r.Angle = StartAngle;
                }
                return r;
            }
        }

        private sealed class Path062
        {
            public readonly List<Section062> Sections = new List<Section062>();

            public float Distance
            {
                get { float n = 0f; foreach (Section062 s in Sections) n += s.Distance; return n; }
            }

            public void Add(float length, float radius, float angle)
            {
                Section062 s = new Section062 { Length = length, Radius = radius, Angle = angle };
                if (Sections.Count > 0)
                {
                    Vec062 v = Sections[Sections.Count - 1].VectorAt(float.MaxValue);
                    s.StartX = v.X; s.StartY = v.Y; s.StartZ = v.Z; s.StartAngle = v.Angle;
                }
                Sections.Add(s);
            }

            public Vec062 VectorAt(float dist)
            {
                if (dist == float.MaxValue) dist = Distance;
                float num = 0f;
                for (int i = 0; i < Sections.Count; i++)
                {
                    if (dist <= num + Sections[i].Distance) return Sections[i].VectorAt(dist - num);
                    num += Sections[i].Distance;
                }
                return Sections[Sections.Count - 1].VectorAt(float.MaxValue);
            }

            // Úseky Dynamic Track v orientaci DTC: oblouk doleva (úhel > 0) odpovídá vzorci
            // DynaTraxu přímo, oblouk doprava odpovídá stejnému vzorci se záporným poloměrem.
            public static Path062 FromTrack(DynTrackRecord track)
            {
                Path062 p = new Path062();
                foreach (DynSection sec in track.Sections)
                {
                    if (!sec.Active) continue;
                    if (sec.Type == 0) p.Add(sec.A, 0f, 0f);
                    else if (sec.Type == 1 && Math.Abs(sec.A) > 1e-8 && sec.Radius > 0)
                    {
                        float angle = -sec.A;
                        p.Add(0f, angle >= 0f ? sec.Radius : -sec.Radius, angle);
                    }
                }
                if (p.Sections.Count == 0) throw new InvalidOperationException(Localizer.T("Dynamic Track nemá použitelnou délku."));
                return p;
            }
        }

        private sealed class Face062
        {
            public string Material;
            public byte Smooth;
            public readonly float[] X = new float[3], Y = new float[3], Z = new float[3], U = new float[3], V = new float[3];
            public float NX, NY, NZ;                       // calcNormal (zaokrouhleno na 5 míst)
            public readonly Vec3[] VN = new Vec3[3];      // výsledné normály vrcholů
        }

        private static void RotateXZ062(ref float x, ref float z, float angle)
        {
            float a = (float)((double)x * Math.Cos(angle) - (double)z * Math.Sin(angle));
            float b = (float)((double)x * Math.Sin(angle) + (double)z * Math.Cos(angle));
            x = a; z = b;
        }

        private static void SetVertex062(Face062 f, int i, DppVertex pv, float u, float v, Vec062 at, bool negX, bool negZ)
        {
            float x = negX ? -pv.X : pv.X, z = negZ ? -pv.Z : pv.Z;
            RotateXZ062(ref x, ref z, at.Angle);
            f.X[i] = x + at.X; f.Y[i] = pv.Y; f.Z[i] = z + at.Z;
            f.U[i] = u; f.V[i] = v;
        }

        private static float Default062(float value, float def) { return float.IsNaN(value) ? def : value; }

        private static void AddDppLod062(Dictionary<string,MeshPrimitive> meshes, Dictionary<string,DppMaterial> materials, DppProfile profile, DppLod lod, DynTrackRecord track)
        {
            Path062 path = Path062.FromTrack(track);
            Dictionary<string,DppGroup> groups = new Dictionary<string,DppGroup>(StringComparer.OrdinalIgnoreCase);
            foreach (DppGroup g in profile.Groups) if (!string.IsNullOrEmpty(g.Id)) groups[g.Id] = g;
            Dictionary<string,DppLodSubObject> objectsById = new Dictionary<string,DppLodSubObject>(StringComparer.OrdinalIgnoreCase);
            foreach (DppLodSubObject so in lod.SubObjects) if (!string.IsNullOrEmpty(so.Id) && !objectsById.ContainsKey(so.Id)) objectsById[so.Id] = so;

            foreach (DppLodSubObject so in lod.SubObjects)
            {
                if (so.Disabled) continue;
                List<Face062> faces = new List<Face062>();
                foreach (DppLodRef dr in so.Groups)
                {
                    if (dr.Disabled) continue;
                    DppGroup g;
                    if (!groups.TryGetValue(LastPart(dr.GroupId), out g) || g.Disabled) continue;
                    foreach (DppPrimitive t in g.Primitives)
                    {
                        if (t.Disabled) continue;
                        // Nástroj bez geometrie (např. dědičný přepis jen vScale bez bodů a materiálu)
                        // nic nevytvoří - DynaTrax by u prázdného materiálu přerušil celé generování.
                        if (t.Vertices.Count < (t.SubType == 0 ? 2 : 3)) continue;
                        string mat = LastPart(t.MaterialRef);
                        DppMaterial m;
                        if (string.IsNullOrEmpty(mat) || !materials.TryGetValue(mat, out m) || string.IsNullOrEmpty(m.Texture))
                            throw new InvalidDataException(string.Format(CultureInfo.InvariantCulture, Localizer.T("Profilové primitivum '{0}' odkazuje na nenalezený materiál '{1}'. Generování bylo zastaveno, aby nevznikla kolej s náhradní chybnou texturou."), t.Id, t.MaterialRef));
                        byte sg = (byte)(t.HasKind ? t.Kind : 0);
                        if (t.SubType == 0) Extrude062(faces, t, mat, sg, path, lod.Quality);
                        else if (t.SubType == 1) EndShape062(faces, t, mat, sg, path);
                        else if (t.SubType == 2) ShapeArray062(faces, t, mat, sg, path);
                    }
                }
                if (faces.Count == 0) continue;
                ComputeNormals062(faces);

                // Počátek matice objektu (a jeho rodičů) - DynaTrax plochy počítá v souřadnicích
                // Shape a umísťuje je pod matici s tímto posunem.
                float ox = 0f, oy = 0f, oz = 0f;
                DppLodSubObject cur = so; int guard = 0;
                while (cur != null && guard++ < 32)
                {
                    if (cur.HasOrigin) { ox += cur.OriginX; oy += cur.OriginY; oz += cur.OriginZ; }
                    DppLodSubObject parent;
                    cur = (!string.IsNullOrEmpty(cur.ParentRef) && objectsById.TryGetValue(LastPart(cur.ParentRef), out parent) && parent != cur) ? parent : null;
                }

                foreach (Face062 f in faces)
                {
                    DppMaterial m = materials[f.Material];
                    if (!m.ExactRenderState) { m = m.Clone(); m.ExactRenderState = true; materials[f.Material] = m; }
                    MeshPrimitive mesh = GetMesh(meshes, m);
                    mesh.ExactNormals = true;
                    if (mesh.FaceNormals == null) mesh.FaceNormals = new List<Vec3>();
                    MeshVertex[] vv = new MeshVertex[3];
                    for (int i = 0; i < 3; i++)
                        vv[i] = new MeshVertex {
                            P = new Vec3(Math.Round((double)f.X[i], 4) + ox, Math.Round((double)f.Y[i], 4) + oy, Math.Round((double)f.Z[i], 4) + oz),
                            N = f.VN[i],
                            U = Math.Round((double)f.U[i], 5),
                            V = Math.Round((double)f.V[i], 5) };
                    AddTri(mesh, vv[0], vv[1], vv[2]);
                    mesh.FaceNormals.Add(new Vec3(Math.Round((double)f.NX, 4), Math.Round((double)f.NY, 4), Math.Round((double)f.NZ, 4)));
                }
            }
        }

        private static void Extrude062(List<Face062> faces, DppPrimitive t, string mat, byte sg, Path062 path, int quality)
        {
            if (t.Vertices.Count < 2) return;
            float minAng = Default062(t.TessellationAngle, (float)Math.PI / 300f);
            float maxLen = Default062(t.Param36, 12.5f);
            float minLen = Default062(t.Param35, 2.286f);
            double q = (double)quality / 100.0;
            if (q <= 0.0) q = 1.0;
            float distance2 = path.Distance;
            float num20 = (float)((double)minLen / q);
            float num21 = (float)((double)maxLen / q);
            float num22 = (float)((double)minAng / q);
            if (num20 <= 0f) num20 = 2.286f;
            float uScale = Default062(t.RepeatA, 0f), vScale = Default062(t.RepeatB, 0f);

            Vec062 a = path.VectorAt(0f);
            float num23 = 0f, num24 = 0f;
            while (num24 < distance2)
            {
                if (num24 > distance2 - num20) num24 = distance2;
                Vec062 b = path.VectorAt(num24);
                while (Math.Abs(b.Angle - a.Angle) < num22 && Math.Abs(num24 - num23) < num21 && num24 < distance2 - num20)
                {
                    num24 += num20;
                    if (num24 > distance2 - num20) num24 = distance2;
                    b = path.VectorAt(num24);
                }
                if (num24 > num23)
                {
                    for (int k = 0; k <= t.Vertices.Count - 2; k++)
                    {
                        DppVertex v4 = t.Vertices[k], v5 = t.Vertices[k + 1];
                        float u4a = uScale > 0f ? num23 / uScale : v4.U, v4a = vScale > 0f ? num23 / vScale : v4.V;
                        float u4b = uScale > 0f ? num24 / uScale : v4.U, v4b = vScale > 0f ? num24 / vScale : v4.V;
                        float u5a = uScale > 0f ? num23 / uScale : v5.U, v5a = vScale > 0f ? num23 / vScale : v5.V;
                        float u5b = uScale > 0f ? num24 / uScale : v5.U, v5b = vScale > 0f ? num24 / vScale : v5.V;

                        Face062 f1 = new Face062 { Material = mat, Smooth = sg };
                        SetVertex062(f1, 0, v4, u4a, 0f - v4a, a, false, false);
                        SetVertex062(f1, 1, v4, u4b, 0f - v4b, b, false, false);
                        SetVertex062(f1, 2, v5, u5a, 0f - v5a, a, false, false);
                        faces.Add(f1);
                        Face062 f2 = new Face062 { Material = mat, Smooth = sg };
                        SetVertex062(f2, 0, v5, u5a, 0f - v5a, a, false, false);
                        SetVertex062(f2, 1, v4, u4b, 0f - v4b, b, false, false);
                        SetVertex062(f2, 2, v5, u5b, 0f - v5b, b, false, false);
                        faces.Add(f2);
                        if (v5.BreakAfter) k++;
                    }
                }
                num23 = num24;
                num24 += num20;
                a = b;
            }
        }

        private static void EndShape062(List<Face062> faces, DppPrimitive t, string mat, byte sg, Path062 path)
        {
            Vec062 start = path.VectorAt(0f);
            Vec062 end = path.VectorAt(path.Distance);
            for (int k = 0; k <= t.Vertices.Count - 3; k++)
            {
                DppVertex v6 = t.Vertices[k], v7 = t.Vertices[k + 1], v8 = t.Vertices[k + 2];
                Face062 f1 = new Face062 { Material = mat, Smooth = sg };
                SetVertex062(f1, 0, v6, v6.U, 0f - v6.V, start, false, false);
                SetVertex062(f1, 1, v7, v7.U, 0f - v7.V, start, false, false);
                SetVertex062(f1, 2, v8, v8.U, 0f - v8.V, start, false, false);
                faces.Add(f1);
                Face062 f2 = new Face062 { Material = mat, Smooth = sg };
                bool mx = t.MirrorX, mz = t.MirrorZ;
                SetVertex062(f2, 0, v6, v6.U, 0f - v6.V, end, mx, mz);
                if (mz)
                {
                    SetVertex062(f2, 1, v7, v7.U, 0f - v7.V, end, mx, mz);
                    SetVertex062(f2, 2, v8, v8.U, 0f - v8.V, end, mx, mz);
                }
                else
                {
                    SetVertex062(f2, 1, v8, v8.U, 0f - v8.V, end, mx, mz);
                    SetVertex062(f2, 2, v7, v7.U, 0f - v7.V, end, mx, mz);
                }
                faces.Add(f2);
                if (v8.BreakAfter) k++;
                k++;
            }
        }

        private static void ShapeArray062(List<Face062> faces, DppPrimitive t, string mat, byte sg, Path062 path)
        {
            float distance = path.Distance;
            float interval = Default062(t.Interval, 0f), offset = Default062(t.Offset, 0f);
            if (interval <= 0f) return;   // DynaTrax by se zde zacyklil
            for (float d = offset; d < distance; d += interval)
            {
                if (!(d > 0f && d < distance)) continue;
                Vec062 at = path.VectorAt(d);
                for (int k = 0; k <= t.Vertices.Count - 3; k++)
                {
                    DppVertex v1 = t.Vertices[k], v2 = t.Vertices[k + 1], v3 = t.Vertices[k + 2];
                    Face062 f = new Face062 { Material = mat, Smooth = sg };
                    SetVertex062(f, 0, v1, v1.U, 0f - v1.V, at, false, false);
                    SetVertex062(f, 1, v2, v2.U, 0f - v2.V, at, false, false);
                    SetVertex062(f, 2, v3, v3.U, 0f - v3.V, at, false, false);
                    faces.Add(f);
                    if (v3.BreakAfter) k++;
                    k++;
                }
            }
        }

        private static float Round5(float v, float d) { return (float)Math.Round((double)(v / d), 5); }

        private static void ComputeNormals062(List<Face062> faces)
        {
            // calcNormal: (v2-v1) x (v3-v1), dělení délkou se zaokrouhlením na 5 míst.
            foreach (Face062 f in faces)
            {
                float a = f.X[1] - f.X[0], b = f.Y[1] - f.Y[0], c = f.Z[1] - f.Z[0];
                float d = f.X[2] - f.X[0], e = f.Y[2] - f.Y[0], g = f.Z[2] - f.Z[0];
                float nx = b * g - c * e, ny = c * d - a * g, nz = a * e - b * d;
                float len = (float)Math.Sqrt(Math.Pow(nx, 2.0) + Math.Pow(ny, 2.0) + Math.Pow(nz, 2.0));
                if (len > 0f) { nx = Round5(nx, len); ny = Round5(ny, len); nz = Round5(nz, len); }
                f.NX = nx; f.NY = ny; f.NZ = nz;
            }

            // Plochy podle polohy bodu (jen nenulové vyhlazovací skupiny), v pořadí ploch.
            Dictionary<string,List<int>> byPos = new Dictionary<string,List<int>>(StringComparer.Ordinal);
            for (int i = 0; i < faces.Count; i++)
            {
                if (faces[i].Smooth == 0) continue;
                for (int k = 0; k < 3; k++)
                {
                    string key = PosKey062(faces[i], k);
                    List<int> list;
                    if (!byPos.TryGetValue(key, out list)) { list = new List<int>(); byPos[key] = list; }
                    if (list.Count == 0 || list[list.Count - 1] != i) list.Add(i);
                }
            }

            foreach (Face062 f in faces)
            {
                for (int k = 0; k < 3; k++)
                {
                    float sx, sy, sz;
                    if (f.Smooth == 0) { sx = f.NX; sy = f.NY; sz = f.NZ; }
                    else
                    {
                        sx = 0f; sy = 0f; sz = 0f;
                        foreach (int j in byPos[PosKey062(f, k)])
                        {
                            if (faces[j].Smooth != f.Smooth) continue;
                            sx += faces[j].NX; sy += faces[j].NY; sz += faces[j].NZ;
                        }
                    }
                    float len = (float)Math.Sqrt(Math.Pow(sx, 2.0) + Math.Pow(sy, 2.0) + Math.Pow(sz, 2.0));
                    if (len > 0f) { sx = Round5(sx, len); sy = Round5(sy, len); sz = Round5(sz, len); }
                    else { sx = f.NX; sy = f.NY; sz = f.NZ; }   // DynaTrax by zde dělil nulou
                    Vec3 n = new Vec3(Math.Round((double)sx, 4), Math.Round((double)sy, 4), Math.Round((double)sz, 4));
                    if (n.X == 0 && n.Y == 0 && n.Z == 0) n = new Vec3(0, 1, 0);
                    f.VN[k] = n;
                }
            }
        }

        private static string PosKey062(Face062 f, int k)
        {
            // DynaTrax isEqualTo porovnává float hodnoty: -0.0 == 0.0.
            float x = f.X[k] == 0f ? 0f : f.X[k], y = f.Y[k] == 0f ? 0f : f.Y[k], z = f.Z[k] == 0f ? 0f : f.Z[k];
            return BitConverter.ToString(BitConverter.GetBytes(x)) + BitConverter.ToString(BitConverter.GetBytes(y)) + BitConverter.ToString(BitConverter.GetBytes(z));
        }
    }
}
