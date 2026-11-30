using System;
using System.Collections.Generic;
using System.IO;

namespace MstsDynamicTrackConverter
{
    public sealed class DynSection
    {
        public int Type;
        public uint SectionIndex;
        public float A;
        public float Radius;
        public bool Active { get { return SectionIndex < 100000000U; } }
        public double Length
        {
            get
            {
                if (!Active) return 0.0;
                if (Type == 0) return Math.Abs((double)A);
                if (Type == 1) return Math.Abs((double)A * (double)Radius);
                return 0.0;
            }
        }
        public override string ToString()
        {
            if (!Active) return Localizer.T("neaktivní");
            if (Type == 0) return string.Format(System.Globalization.CultureInfo.InvariantCulture, Localizer.T("rovina {0:0.###} m"), A);
            if (Type == 1) return string.Format(System.Globalization.CultureInfo.InvariantCulture, Localizer.T("oblouk {0:+0.###;-0.###;0}° / R {1:0.###} m"), A * 180.0 / Math.PI, Radius);
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, Localizer.T("typ {0}"), Type);
        }
    }

    public sealed class DynTrackRecord
    {
        public string WorldPath;
        public string WorldName;
        public int BlockStart;
        public int BlockLength;
        public string OriginalBlock;
        public uint UiD;
        public uint SectionIdx;
        public float Elevation;
        public string JNodePosnLine;
        public uint CollideFlags;
        public string StaticFlags;
        public float PosX, PosY, PosZ;
        public float QX, QY, QZ, QW;
        public uint VDbId;
        public int StaticDetailLevel = -1;
        public readonly List<DynSection> Sections = new List<DynSection>();
        public bool NeedsFfedit;
        public string ScanError;

        // Stav objektu v ROUTE\WORLD. Dyntrack = původní dynamická kolej,
        // TrackObj = již převedená kolej DynaTrax/DTC.
        public bool IsConverted;
        public string ShapeFileName = "";
        public string CurrentProfileId = "";
        public string CurrentProfileName = "";
        public string CurrentProfilePackageId = "";

        // Předběžná diagnostika koleje. 0 = OK, 1 = varování, 2 = chyba.
        // Nejde o náhradu ScanError: diagnostika sama převod neblokuje, pouze upozorňuje.
        public int ProblemLevel;
        public string ProblemText = "";
        public string ProblemStatusText { get { return ProblemLevel >= 2 ? "Chyba" : (ProblemLevel == 1 ? "Varování" : "OK"); } }

        // Rekonstrukce původní geometrie pro Rebuild bez zálohy.
        public bool TdbValidated;
        public int TdbNodeIndex = -1;
        public string GeometrySource = "WORLD TrackSections";

        public string KindText { get { return IsConverted ? "TrackObj" : "Dyntrack"; } }
        public string ProfileText
        {
            get
            {
                if (!IsConverted) return "—";
                if (!string.IsNullOrEmpty(CurrentProfileName)) return CurrentProfileName;
                if (!string.IsNullOrEmpty(CurrentProfileId)) return CurrentProfileId;
                return Localizer.T("nerozpoznán");
            }
        }

        public double TotalLength
        {
            get
            {
                double d = 0;
                foreach (DynSection s in Sections) d += s.Length;
                return d;
            }
        }

        public string GeometryText
        {
            get
            {
                List<string> p = new List<string>();
                foreach (DynSection s in Sections) if (s.Active) p.Add(s.ToString());
                return string.Join(" + ", p.ToArray());
            }
        }

        public string CurveSignText
        {
            get
            {
                bool pos = false, neg = false;
                foreach (DynSection s in Sections)
                {
                    if (!s.Active || s.Type != 1) continue;
                    if (s.A > 0.000001f) pos = true;
                    if (s.A < -0.000001f) neg = true;
                }
                if (pos && neg) return "oba směry";
                if (pos) return "+ oblouk";
                if (neg) return "− oblouk";
                return "rovina";
            }
        }
    }

    public sealed class DppMaterial
    {
        public string Id = "";
        public string BaseRef = "";
        public string Shader = "";
        public string Filter = "";
        public string Texture = "";
        public int LightMaterial = int.MinValue;
        public int Flags = int.MinValue;
        public int AlphaTestMode = int.MinValue;
        public float MipBias = float.NaN;
        // Materiál ze starého textového .profile (DynaTrax 0.52): LightMaterial, AlphaTestMode
        // a Flags (= ZBufMode) pocházejí přímo z řádku material= a zapisují se bez heuristik.
        public bool FromLegacyProfile;
        // Materiál pro generování .dpp podle DynaTrax 0.62: LightMaterial se zapisuje do vtx_state.
        public bool ExactRenderState;
        public DppMaterial Clone()
        {
            return (DppMaterial)MemberwiseClone();
        }
    }

    public sealed class DppVertex
    {
        public float X, Y, Z;
        public float U, V;
        public bool HasUv;
        public bool BreakAfter;
        // Staré .profile: bod spojovací plochy mezi dvěma [MATERIÁLY] si nese UV pravidla
        // svého vlastního materiálu (DynaTrax počítá UV každého bodu podle jeho materiálu).
        public bool HasUvRule;
        public float UvRepeatA = float.NaN, UvRepeatB = float.NaN;
        public bool UvInvertAlongV;
        // Staré .profile: materiál a světelný stav bodu (DynaTrax mesh[].materialId / vertexIdx).
        public string LegacyMaterial;
        public int LegacyLight;
        public int LegacyVtxState;   // index vtx_state v DynaTraxu (objekt + osvětlení, pořadí prvního použití)
        public DppVertex Clone() { return (DppVertex)MemberwiseClone(); }
    }

    // minSegAngle/maxSegAngle ve stupních, délky v metrech - přesně jako v DynaTrax 0.52.
    public sealed class LegacySegOptions
    {
        public double MinSegAngleDeg = 1.0;
        public double MaxSegAngleDeg = 360.0;
        public double MinSegLength = 2.0;
        public double MaxSegLength = 20.0;
        // degrade pro jednotlivé LOD tohoto objektu (DynaTrax: lods= nastaví 2^i, degrade= přepíše).
        public int[] Degrade = new int[0];
        public int DegradeAt(int lodIndex)
        {
            if (lodIndex >= 0 && lodIndex < Degrade.Length && Degrade[lodIndex] > 0) return Degrade[lodIndex];
            return lodIndex >= 0 && lodIndex < 30 ? (1 << lodIndex) : 1;
        }
        public string Key() { return MinSegAngleDeg.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "|" + MaxSegAngleDeg.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "|" + MinSegLength.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "|" + MaxSegLength.ToString("R", System.Globalization.CultureInfo.InvariantCulture); }
    }

    public sealed class DppPrimitive
    {
        public string Id = "";
        public string BaseRef = "";
        public string MaterialRef = "";
        public int Kind = 0;
        public int SubType = 0;
        public bool Disabled;
        public bool HasKind;
        public bool HasSubType;
        public bool HasDisabled;
        public float RepeatA = float.NaN;
        public float RepeatB = float.NaN;
        public float Param35 = float.NaN;
        public float Param36 = float.NaN;
        public float TessellationAngle = float.NaN;
        // Staré textové .profile (DynaTrax 0.52): podélné V se zapisuje jako 1-(délka/vscale).
        public bool InvertAlongV;
        // Dělení podle DynaTrax 0.52 (jen staré textové .profile); null = .dpp pravidla.
        public LegacySegOptions LegacySeg;
        // DynaTrax 0.62 EndShape (typ 1): zrcadlení koncové plochy; ShapeArray (typ 2): offset/interval.
        public bool MirrorX, MirrorZ, HasMirrorX, HasMirrorZ;
        public float Offset = float.NaN, Interval = float.NaN;
        public readonly List<DppVertex> Vertices = new List<DppVertex>();
        public DppPrimitive Clone()
        {
            DppPrimitive p = new DppPrimitive();
            p.Id = Id; p.BaseRef = BaseRef; p.MaterialRef = MaterialRef; p.Kind = Kind; p.SubType = SubType;
            p.Disabled = Disabled; p.HasKind = HasKind; p.HasSubType = HasSubType; p.HasDisabled = HasDisabled; p.RepeatA = RepeatA; p.RepeatB = RepeatB; p.Param35 = Param35; p.Param36 = Param36; p.TessellationAngle = TessellationAngle; p.InvertAlongV = InvertAlongV; p.LegacySeg = LegacySeg;
            p.MirrorX = MirrorX; p.MirrorZ = MirrorZ; p.HasMirrorX = HasMirrorX; p.HasMirrorZ = HasMirrorZ; p.Offset = Offset; p.Interval = Interval;
            foreach (DppVertex v in Vertices) p.Vertices.Add(v.Clone());
            return p;
        }
    }

    public sealed class DppGroup
    {
        public string Id = "";
        public string BaseRef = "";
        public bool Disabled;
        public bool HasDisabled;
        public readonly List<DppPrimitive> Primitives = new List<DppPrimitive>();
        // Staré .profile: celý řádek profile= jako posloupnost bodů v pořadí DynaTraxu
        // (BreakAfter = endflag, každý bod nese svůj materiál a UV pravidla). Když není null,
        // ShapeWriter generuje skupinu přesně jako DynaTrax 0.52 (plochy i normály).
        public List<DppVertex> LegacyPoints;
        public LegacySegOptions LegacySeg;
        public int LegacyObject = -1;   // index bloku object { } v profilu (DynaTrax síť = LOD + objekt)
        public bool LegacyEndShape;     // řádek endshape= (čelní plocha na začátku/konci koleje)
        public DppGroup Clone()
        {
            DppGroup g = new DppGroup(); g.Id = Id; g.BaseRef = BaseRef; g.Disabled = Disabled; g.HasDisabled = HasDisabled;
            g.LegacySeg = LegacySeg; g.LegacyObject = LegacyObject; g.LegacyEndShape = LegacyEndShape;
            if (LegacyPoints != null) { g.LegacyPoints = new List<DppVertex>(); foreach (DppVertex v in LegacyPoints) g.LegacyPoints.Add(v.Clone()); }
            foreach (DppPrimitive p in Primitives) g.Primitives.Add(p.Clone());
            return g;
        }
    }

    public sealed class DppLodRef
    {
        public string GroupId = "";
        public bool Disabled;
        public bool HasDisabled;
    }

    public sealed class DppLodSubObject
    {
        public string Id = "";
        public string ParentRef = "";
        public bool Disabled;
        public bool HasDisabled;
        // DynaTrax 0.62 objekt: počátek matice (tag 55) a subobject id (tag 54).
        public float OriginX, OriginY, OriginZ;
        public bool HasOrigin;
        public readonly List<DppLodRef> Groups = new List<DppLodRef>();
        public DppLodSubObject Clone()
        {
            DppLodSubObject s = new DppLodSubObject(); s.Id = Id; s.ParentRef = ParentRef; s.Disabled = Disabled; s.HasDisabled = HasDisabled;
            s.OriginX = OriginX; s.OriginY = OriginY; s.OriginZ = OriginZ; s.HasOrigin = HasOrigin;
            foreach (DppLodRef r in Groups) s.Groups.Add(new DppLodRef { GroupId = r.GroupId, Disabled = r.Disabled, HasDisabled = r.HasDisabled });
            return s;
        }
    }

    public sealed class DppLod
    {
        public string Id = "";
        public string BaseRef = "";
        public float Distance = 2000.0f;
        public int Quality = 100;
        public bool HasDistance;
        public bool HasQuality;
        // Staré .profile: index LOD v řádku lods= a celočíselný degrade (0 = .dpp).
        public int LegacyIndex = -1;
        public int LegacyDegrade = 0;
        public bool Disabled, HasDisabled;   // LOD drop (tag 48)
        public readonly List<DppLodSubObject> SubObjects = new List<DppLodSubObject>();
        public DppLod Clone()
        {
            DppLod l = new DppLod(); l.Id = Id; l.BaseRef = BaseRef; l.Distance = Distance; l.Quality = Quality; l.HasDistance = HasDistance; l.HasQuality = HasQuality; l.LegacyIndex = LegacyIndex; l.LegacyDegrade = LegacyDegrade; l.Disabled = Disabled; l.HasDisabled = HasDisabled;
            foreach (DppLodSubObject so in SubObjects) l.SubObjects.Add(so.Clone());
            return l;
        }
    }

    public sealed class DppProfile
    {
        public string Id = "";
        public string Name = "";
        public string BaseRef = "";
        public readonly List<DppMaterial> Materials = new List<DppMaterial>();
        public readonly List<DppGroup> Groups = new List<DppGroup>();
        public readonly List<DppLod> Lods = new List<DppLod>();
        public DppPackage Package;
        public override string ToString() { return string.IsNullOrEmpty(Name) ? Id : Name + "  [" + Id + "]"; }
    }

    public sealed class DppPackage
    {
        public string FilePath;
        public string Id = "";
        public string Name = "";
        public string Author = "";
        public string Email = "";
        public string Url = "";
        public float Gauge = 1.435f;
        public bool Md5Valid;
        public int UncompressedSize;
        public readonly List<DppProfile> Profiles = new List<DppProfile>();
        public override string ToString() { return string.IsNullOrEmpty(Name) ? Path.GetFileName(FilePath) : Name; }
    }

    public struct Vec2
    {
        public double X, Z;
        public Vec2(double x, double z) { X = x; Z = z; }
    }

    public struct Vec3
    {
        public double X, Y, Z;
        public Vec3(double x, double y, double z) { X = x; Y = y; Z = z; }
        public static Vec3 Sub(Vec3 a, Vec3 b) { return new Vec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z); }
        public static Vec3 Cross(Vec3 a, Vec3 b) { return new Vec3(a.Y*b.Z-a.Z*b.Y, a.Z*b.X-a.X*b.Z, a.X*b.Y-a.Y*b.X); }
        public Vec3 Normalized()
        {
            double l = Math.Sqrt(X*X+Y*Y+Z*Z); if (l < 1e-12) return new Vec3(0,1,0);
            return new Vec3(X/l,Y/l,Z/l);
        }
    }

    public sealed class PathSample
    {
        public double X, Z, Heading, Distance;
        // DynaTrax 0.52 generuje každý úsek zvlášť; true = tento řez nespojovat s předchozím.
        public bool BreakBefore;
    }

    public sealed class MeshVertex
    {
        public Vec3 P;
        public Vec3 N;
        public double U, V;
    }

    public sealed class MeshPrimitive
    {
        public string MaterialId;
        public DppMaterial Material;
        // DynaTrax 0.52: normály vrcholů jsou nenormalizované průměry (zaokrouhlené na 0.001),
        // normály ploch zaokrouhlené na 0.001. Writer je pak nesmí normalizovat.
        public bool LegacyNormals;
        // DynaTrax 0.62: normály vrcholů už spočtené (normalizované, zaokrouhlené) a normála
        // každého trojúhelníku (FaceNormals[t]) z calcNormal - writer je přebírá beze změny.
        public bool ExactNormals;
        public List<Vec3> FaceNormals;
        public readonly List<MeshVertex> Vertices = new List<MeshVertex>();
        public readonly List<int> Indices = new List<int>();
    }

    public sealed class ShapeBuildResult
    {
        public string OutputPath;
        public int TriangleCount;
        public int PrimitiveCount;
        public int SkippedSpecialPrimitives;
        public int UnsupportedCriticalPrimitives;
        public int SkippedEndCaps;
        public int SleeperCount;
        public int MissingMaterialCount;
        public readonly List<string> Warnings = new List<string>();
    }
}
