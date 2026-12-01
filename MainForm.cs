using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MstsDynamicTrackConverter
{

    public sealed class TrackPreviewPanel : Panel
    {
        public DynTrackRecord Track;
        public TrackPreviewPanel() { DoubleBuffered=true; BackColor=SystemColors.Window; BorderStyle=BorderStyle.FixedSingle; }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.Clear(BackColor);
            if (Track==null) { TextRenderer.DrawText(e.Graphics,Localizer.T("Vyber Dynamic Track"),Font,ClientRectangle,SystemColors.GrayText,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter); return; }
            List<PathSample> p=WorldScanner.BuildPath(Track,Math.PI/90.0);
            if(p.Count<2)return;
            double minx=p[0].X,maxx=p[0].X,minz=p[0].Z,maxz=p[0].Z;
            foreach(PathSample q in p){minx=Math.Min(minx,q.X);maxx=Math.Max(maxx,q.X);minz=Math.Min(minz,q.Z);maxz=Math.Max(maxz,q.Z);}
            double dx=Math.Max(1,maxx-minx),dz=Math.Max(1,maxz-minz); double scale=Math.Min((Width-30)/dx,(Height-30)/dz);
            if(double.IsInfinity(scale)||scale<=0)scale=1;
            PointF[] pts=new PointF[p.Count];
            for(int i=0;i<p.Count;i++)pts[i]=new PointF((float)(15+(p[i].X-minx)*scale),(float)(Height-15-(p[i].Z-minz)*scale));
            using(Pen pen=new Pen(SystemColors.Highlight,2)) e.Graphics.DrawLines(pen,pts);
            using(Brush b=new SolidBrush(SystemColors.ControlText)) { e.Graphics.FillEllipse(b,pts[0].X-3,pts[0].Y-3,6,6); }
            string txt=string.Format(CultureInfo.InvariantCulture,Localizer.T("UID {0}   délka {1:0.00} m"),Track.UiD,Track.TotalLength);
            TextRenderer.DrawText(e.Graphics,txt,Font,new Point(6,6),SystemColors.ControlText);
        }
    }

    public sealed class ProfilePreviewPanel : Panel
    {
        public DppProfile Profile;
        public ProfilePreviewPanel() { DoubleBuffered=true; BackColor=SystemColors.Window; BorderStyle=BorderStyle.FixedSingle; }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e); e.Graphics.Clear(BackColor);
            List<DppPrimitive> primitives; double minx,maxx,miny,maxy,dx,dy; string title;
            if(!ProfilePreviewSupport.TryCollect(Profile,out primitives,out minx,out maxx,out miny,out maxy,out dx,out dy,out title))
            {
                TextRenderer.DrawText(e.Graphics,Profile==null?Localizer.T("Vyber profil"):Localizer.T("Profil neobsahuje kreslitelnou geometrii"),Font,ClientRectangle,SystemColors.GrayText,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
                return;
            }

            int top=34,pad=18; double scale=Math.Min((ClientSize.Width-pad*2)/dx,(ClientSize.Height-top-pad-24)/dy);
            if(double.IsInfinity(scale)||double.IsNaN(scale)||scale<=0)scale=1;
            double ox=(ClientSize.Width-(minx+maxx)*scale)/2.0;
            double oy=top+(ClientSize.Height-top+(miny+maxy)*scale)/2.0;

            using(Pen axis=new Pen(SystemColors.ControlLight,1))
            {
                float y0=(float)(oy-0*scale); e.Graphics.DrawLine(axis,pad,y0,ClientSize.Width-pad,y0);
                float x0=(float)(ox+0*scale); e.Graphics.DrawLine(axis,x0,top,x0,ClientSize.Height-pad-24);
            }
            using(Pen pen=new Pen(SystemColors.Highlight,2))
            {
                foreach(DppPrimitive q in primitives)
                {
                    DppVertex prev=null;
                    foreach(DppVertex v in q.Vertices)
                    {
                        if(prev!=null)
                        {
                            PointF a=new PointF((float)(ox+prev.X*scale),(float)(oy-prev.Y*scale));
                            PointF b=new PointF((float)(ox+v.X*scale),(float)(oy-v.Y*scale));
                            e.Graphics.DrawLine(pen,a,b);
                        }
                        if(v.BreakAfter) prev=null; else prev=v;
                    }
                }
            }
            TextRenderer.DrawText(e.Graphics,title,Font,new Rectangle(6,5,ClientSize.Width-12,20),SystemColors.ControlText,TextFormatFlags.EndEllipsis);
            string dims=string.Format(CultureInfo.InvariantCulture,Localizer.T("šířka {0:0.###} m   výška {1:0.###} m"),dx,dy);
            TextRenderer.DrawText(e.Graphics,dims,Font,new Rectangle(6,ClientSize.Height-22,ClientSize.Width-12,18),SystemColors.ControlText,TextFormatFlags.Left|TextFormatFlags.EndEllipsis);
        }
    }

    public static class ProfilePreviewSupport
    {
        public static string RefPart(string s)
        {
            if(string.IsNullOrEmpty(s))return "";
            string[] a=s.Split('.'); return a[a.Length-1];
        }

        public static bool TryCollect(DppProfile profile,out List<DppPrimitive> primitives,out double minx,out double maxx,out double miny,out double maxy,out double dx,out double dy,out string title)
        {
            primitives=new List<DppPrimitive>(); minx=maxx=miny=maxy=dx=dy=0; title="";
            if(profile==null) return false;

            HashSet<string> active=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            DppLod nearest=null;
            foreach(DppLod l in profile.Lods) if(nearest==null || l.Distance<nearest.Distance) nearest=l;
            if(nearest!=null)
                foreach(DppLodSubObject so in nearest.SubObjects)
                    if(!so.Disabled)
                        foreach(DppLodRef rr in so.Groups)
                            if(!rr.Disabled && !string.IsNullOrEmpty(rr.GroupId)) active.Add(RefPart(rr.GroupId));

            foreach(DppGroup g in profile.Groups)
            {
                if(g.Disabled)continue;
                if(active.Count>0 && !active.Contains(RefPart(g.Id)))continue;
                foreach(DppPrimitive q in g.Primitives) if(!q.Disabled && q.Vertices.Count>=2) primitives.Add(q);
            }
            if(primitives.Count==0) return false;

            minx=double.MaxValue; maxx=double.MinValue; miny=double.MaxValue; maxy=double.MinValue;
            foreach(DppPrimitive q in primitives) foreach(DppVertex v in q.Vertices)
            { minx=Math.Min(minx,v.X); maxx=Math.Max(maxx,v.X); miny=Math.Min(miny,v.Y); maxy=Math.Max(maxy,v.Y); }
            dx=Math.Max(0.05,maxx-minx); dy=Math.Max(0.05,maxy-miny);
            title=(string.IsNullOrEmpty(profile.Name)?profile.Id:profile.Name);
            return true;
        }

        public static Color ResolveMaterialColor(DppProfile profile, DppPrimitive primitive)
        {
            string id=primitive.MaterialRef??"";
            string tex="";
            foreach(DppMaterial m in profile.Materials)
            {
                if(string.Equals(RefPart(m.Id),RefPart(id),StringComparison.OrdinalIgnoreCase) || string.Equals(m.Id,id,StringComparison.OrdinalIgnoreCase))
                { tex=m.Texture??""; break; }
            }
            string key=((id+" "+tex).ToLowerInvariant());
            if(key.Contains("rail") || key.Contains("railtop")) return Color.FromArgb(130,130,130);
            if(key.Contains("sleeper") || key.Contains("tie")) return Color.FromArgb(145,111,77);
            if(key.Contains("embankment") || key.Contains("shoulder")) return Color.FromArgb(188,210,164);
            if(key.Contains("trackbed") || key.Contains("ballast") || key.Contains("base")) return Color.FromArgb(224,224,219);
            return Color.FromArgb(210,190,160);
        }
    }

    public sealed class MainForm : Form
    {
        TextBox routeBox=new TextBox(), ffeditBox=new TextBox(), infoBox=new TextBox();
        ComboBox packageBox=new ComboBox(), profileBox=new ComboBox(), tileFilterBox=new ComboBox(), stateFilterBox=new ComboBox(), problemFilterBox=new ComboBox();
        TextBox uidSearchBox=new TextBox();
        Button scanButton=new Button(), convertButton=new Button(), generateButton=new Button(), rebuildButton=new Button(), reverseButton=new Button(), restoreButton=new Button(), statisticsButton=new Button();
        DataGridView grid=new DataGridView(); TrackPreviewPanel preview=new TrackPreviewPanel(); ProfilePreviewPanel profilePreviewTech=new ProfilePreviewPanel();
        ContextMenuStrip gridMenu=new ContextMenuStrip(), settingsMenu=new ContextMenuStrip(); ToolStripMenuItem openShapeViewerMenu=new ToolStripMenuItem(), setFfeditMenu=new ToolStripMenuItem(), setShapeViewerMenu=new ToolStripMenuItem(), languageMenu=new ToolStripMenuItem(), langAutoMenu=new ToolStripMenuItem(), langCsMenu=new ToolStripMenuItem(), langEnMenu=new ToolStripMenuItem(), langRuMenu=new ToolStripMenuItem();
        readonly Dictionary<Control,string> originalControlTexts=new Dictionary<Control,string>(); readonly Dictionary<ToolStripItem,string> originalMenuTexts=new Dictionary<ToolStripItem,string>(); readonly Dictionary<DataGridViewColumn,string> originalColumnTexts=new Dictionary<DataGridViewColumn,string>();
        Label status=new Label(), packageInfo=new Label(), selectedCount=new Label(), tileFilterInfo=new Label(), loadPercent=new Label(); CheckBox generateSd=new CheckBox(); ProgressBar loadProgress=new ProgressBar();
        int selectionAnchor=-1; bool bulkCheckUpdate=false, tileFilterUpdating=false;
        readonly DppCatalog catalog=new DppCatalog(); readonly List<DynTrackRecord> tracks=new List<DynTrackRecord>(); readonly HashSet<string> checkedTrackKeys=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly AppSettings settings=AppSettings.Load();
        string lastBackup="";

        public MainForm()
        {
            Text="ORTS Dynamic Track Converter 1.2"; Width=1240; Height=800; StartPosition=FormStartPosition.CenterScreen; MinimumSize=new Size(1000,650);
            try{this.Icon=System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);}catch{}
            Localizer.Language=(settings.LanguageAuto || string.IsNullOrWhiteSpace(settings.Language)) ? DetectWindowsLanguage() : settings.Language;
            BuildUi();
            ApplyLanguage();
            Load += delegate
            {
                LoadBundledProfiles();
                if(!string.IsNullOrEmpty(settings.LastRoute) && Directory.Exists(settings.LastRoute)) routeBox.Text=settings.LastRoute;
                if(!string.IsNullOrEmpty(settings.FfeditPath) && File.Exists(settings.FfeditPath)) ffeditBox.Text=settings.FfeditPath;
                else { string f=FfeditBridge.FindDefault(); if(!string.IsNullOrEmpty(f))ffeditBox.Text=f; }
                ApplyLanguage();
            };
            FormClosing += delegate { SaveSettings(); };
        }

        Image UiIcon(string name)
        {
            try
            {
                Assembly a=Assembly.GetExecutingAssembly();
                using(Stream s=a.GetManifestResourceStream("ORTS.UI."+name+".png"))
                {
                    if(s==null)return null;
                    using(Image src=Image.FromStream(s)) return new Bitmap(src);
                }
            }
            catch{return null;}
        }

        void StyleActionButton(Button b,string iconName)
        {
            StyleActionButton(b,iconName,24);
        }

        void StyleActionButton(Button b,string iconName,int iconSize)
        {
            Image im=UiIcon(iconName);
            if(im!=null)
            {
                if(iconSize>0 && (im.Width!=iconSize || im.Height!=iconSize))
                {
                    Image scaled=new Bitmap(im,new Size(iconSize,iconSize));
                    im.Dispose();
                    im=scaled;
                }
                b.Image=im;
            }
            b.ImageAlign=ContentAlignment.MiddleLeft;
            b.TextImageRelation=TextImageRelation.ImageBeforeText;
            b.Padding=new Padding(iconSize<=16?2:4,0,iconSize<=16?2:5,0);
        }

        Label UiLabel(string text)
        {
            return new Label{Text=text,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,Margin=new Padding(3,3,3,3),Padding=System.Windows.Forms.Padding.Empty};
        }

        void AlignField(Control c)
        {
            c.Anchor=AnchorStyles.Left|AnchorStyles.Right;
            c.Margin=new Padding(3,4,3,3);
        }

        void BuildUi()
        {
            TableLayoutPanel root=new TableLayoutPanel(); root.Dock=DockStyle.Fill; root.RowCount=4; root.ColumnCount=1; root.RowStyles.Add(new RowStyle(SizeType.Absolute,84)); root.RowStyles.Add(new RowStyle(SizeType.Absolute,163)); root.RowStyles.Add(new RowStyle(SizeType.Percent,100)); root.RowStyles.Add(new RowStyle(SizeType.Absolute,48)); Controls.Add(root);

            TableLayoutPanel route=new TableLayoutPanel(); route.Dock=DockStyle.Fill; route.ColumnCount=8; route.RowCount=2; route.RowStyles.Add(new RowStyle(SizeType.Absolute,40)); route.RowStyles.Add(new RowStyle(SizeType.Absolute,44)); route.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,90)); route.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100)); route.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,94)); route.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,126)); route.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,120)); route.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,132)); route.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,126)); route.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,120));
            route.Controls.Add(new Label{Text="Trať:",Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft},0,0); route.Controls.Add(routeBox,1,0); routeBox.Dock=DockStyle.Fill;
            Button browseRoute=new Button{Text="Vybrat...",Dock=DockStyle.Fill}; StyleActionButton(browseRoute,"folder",16); browseRoute.Click+=BrowseRoute; route.Controls.Add(browseRoute,2,0); scanButton.Text="Načíst trať"; scanButton.Dock=DockStyle.Fill; StyleActionButton(scanButton,"load",16); scanButton.Click+=Scan; route.Controls.Add(scanButton,3,0);
            Button all=new Button{Text="Označit vše",Dock=DockStyle.Fill}; StyleActionButton(all,"check",16); all.Click+=delegate{SetAllChecked(true);}; route.Controls.Add(all,4,0);
            Button none=new Button{Text="Odznačit vše",Dock=DockStyle.Fill}; StyleActionButton(none,"clear",16); none.Click+=delegate{SetAllChecked(false);}; route.Controls.Add(none,5,0);
            Button clearAll=new Button{Text="Zrušit výběr",Dock=DockStyle.Fill}; StyleActionButton(clearAll,"clear",16); clearAll.Click+=delegate{SetWholeRouteChecked(false);}; route.Controls.Add(clearAll,6,0);
            Button settingsButton=new Button{Text="Nastavení ▼",Dock=DockStyle.Fill}; StyleActionButton(settingsButton,"settings",16); settingsButton.Click+=ShowSettingsMenu; route.Controls.Add(settingsButton,7,0);

            setFfeditMenu.Text="Nastavit FFEDIT..."; setFfeditMenu.Image=UiIcon("folder"); setFfeditMenu.Click+=BrowseFfedit;
            setShapeViewerMenu.Text="Nastavit Shape Viewer..."; setShapeViewerMenu.Image=UiIcon("sv"); setShapeViewerMenu.Click+=ConfigureShapeViewer;
            languageMenu.Text="Jazyk";
            langAutoMenu.Text="Automaticky podle Windows"; langAutoMenu.Click+=LanguageMenuClick;
            langCsMenu.Text="Čeština"; langCsMenu.Click+=LanguageMenuClick;
            langEnMenu.Text="English"; langEnMenu.Click+=LanguageMenuClick;
            langRuMenu.Text="Русский"; langRuMenu.Click+=LanguageMenuClick;
            languageMenu.DropDownItems.Add(langAutoMenu); languageMenu.DropDownItems.Add(new ToolStripSeparator()); languageMenu.DropDownItems.Add(langCsMenu); languageMenu.DropDownItems.Add(langEnMenu); languageMenu.DropDownItems.Add(langRuMenu);
            settingsMenu.Items.Add(setFfeditMenu); settingsMenu.Items.Add(setShapeViewerMenu); settingsMenu.Items.Add(new ToolStripSeparator()); settingsMenu.Items.Add(languageMenu);

            route.Controls.Add(new Label{Text="Průběh:",Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft},0,1);
            TableLayoutPanel progressHost=new TableLayoutPanel(); progressHost.Dock=DockStyle.Fill; progressHost.Margin=new Padding(0); progressHost.Padding=new Padding(0); progressHost.ColumnCount=3; progressHost.RowCount=1; progressHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,62)); progressHost.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,72)); progressHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,38));
            loadProgress.Dock=DockStyle.Fill; loadProgress.Margin=new Padding(3,6,3,8); loadProgress.Minimum=0; loadProgress.Maximum=100; loadProgress.Value=0; loadProgress.Style=ProgressBarStyle.Continuous; progressHost.Controls.Add(loadProgress,0,0);
            loadPercent.Text="0 %"; loadPercent.Dock=DockStyle.Fill; loadPercent.TextAlign=ContentAlignment.MiddleCenter; loadPercent.Margin=new Padding(0,3,0,6); progressHost.Controls.Add(loadPercent,1,0);
            status.Dock=DockStyle.Fill; status.TextAlign=ContentAlignment.MiddleLeft; status.Text="Připraveno"; status.Margin=new Padding(8,3,3,6); progressHost.Controls.Add(status,2,0);
            route.SetColumnSpan(progressHost,7); route.Controls.Add(progressHost,1,1);
            root.Controls.Add(route,0,0);

            TableLayoutPanel prof=new TableLayoutPanel();prof.Dock=DockStyle.Fill;prof.Margin=new Padding(0,3,0,0);prof.Padding=System.Windows.Forms.Padding.Empty;prof.ColumnCount=6;prof.RowCount=5;prof.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,90));prof.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,35));prof.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,85));prof.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,45));prof.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,130));prof.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,20));
            for(int _r=0;_r<5;_r++) prof.RowStyles.Add(new RowStyle(SizeType.Absolute,32));

            prof.Controls.Add(UiLabel("Balíček:"),0,0); AlignField(packageBox);packageBox.DropDownStyle=ComboBoxStyle.DropDownList;packageBox.SelectedIndexChanged+=PackageChanged;prof.Controls.Add(packageBox,1,0);
            prof.Controls.Add(UiLabel("Profil:"),2,0); AlignField(profileBox);profileBox.DropDownStyle=ComboBoxStyle.DropDownList;profileBox.SelectedIndexChanged+=ProfileChanged;prof.Controls.Add(profileBox,3,0);
            Button addDpp=new Button{Text="Přidat profil...",Dock=DockStyle.Fill,Margin=new Padding(3,3,3,3)};StyleActionButton(addDpp,"load",16);addDpp.Click+=AddDpp;prof.Controls.Add(addDpp,4,0); packageInfo.Dock=DockStyle.Fill;packageInfo.TextAlign=ContentAlignment.MiddleLeft;packageInfo.Margin=new Padding(3,3,3,3);prof.Controls.Add(packageInfo,5,0);
            generateSd.Text="Vytvářet .sd (DynaTrax, Alternative Texture 2)";generateSd.Checked=true;generateSd.Dock=DockStyle.Fill;generateSd.Margin=new Padding(3,3,3,3);prof.SetColumnSpan(generateSd,3);prof.Controls.Add(generateSd,0,1);
            prof.Controls.Add(UiLabel("Čtverec:"),0,2); AlignField(tileFilterBox);tileFilterBox.DropDownStyle=ComboBoxStyle.DropDownList;tileFilterBox.SelectedIndexChanged+=TileFilterChanged;prof.Controls.Add(tileFilterBox,1,2); tileFilterInfo.Dock=DockStyle.Fill;tileFilterInfo.TextAlign=ContentAlignment.MiddleLeft;tileFilterInfo.Margin=new Padding(3,3,3,3);prof.SetColumnSpan(tileFilterInfo,4);prof.Controls.Add(tileFilterInfo,2,2);
            prof.Controls.Add(UiLabel("Stav:"),0,3); AlignField(stateFilterBox);stateFilterBox.DropDownStyle=ComboBoxStyle.DropDownList;stateFilterBox.Items.AddRange(new object[]{"Vše","Nepřevedené","Převedené"});stateFilterBox.SelectedIndex=0;stateFilterBox.SelectedIndexChanged+=StateFilterChanged;prof.Controls.Add(stateFilterBox,1,3);
            prof.Controls.Add(UiLabel("UID:"),2,3);AlignField(uidSearchBox);uidSearchBox.TextChanged+=UidSearchChanged;prof.Controls.Add(uidSearchBox,3,3);Button clearUid=new Button{Text="Vymazat UID",Dock=DockStyle.Fill,Margin=new Padding(3,3,3,3)};StyleActionButton(clearUid,"clear",16);clearUid.Click+=delegate{uidSearchBox.Clear();uidSearchBox.Focus();};prof.Controls.Add(clearUid,4,3);prof.Controls.Add(UiLabel("hledá i část UID"),5,3);
            prof.Controls.Add(UiLabel("Kontrola:"),0,4);AlignField(problemFilterBox);problemFilterBox.DropDownStyle=ComboBoxStyle.DropDownList;problemFilterBox.Items.AddRange(new object[]{"Vše","Problémové","Varování","Chyby","OK"});problemFilterBox.SelectedIndex=0;problemFilterBox.SelectedIndexChanged+=ProblemFilterChanged;prof.Controls.Add(problemFilterBox,1,4);Label diagHint=UiLabel("Předběžná kontrola geometrie, UID, TDB a .s odkazů");prof.SetColumnSpan(diagHint,4);prof.Controls.Add(diagHint,2,4);
            root.Controls.Add(prof,0,1);

            SplitContainer split=new SplitContainer();split.Dock=DockStyle.Fill;split.Orientation=Orientation.Vertical;split.SplitterDistance=800;root.Controls.Add(split,0,2);
            grid.Dock=DockStyle.Fill;grid.AllowUserToAddRows=false;grid.AllowUserToDeleteRows=false;grid.AllowUserToResizeRows=false;grid.ReadOnly=false;grid.RowHeadersVisible=false;grid.SelectionMode=DataGridViewSelectionMode.FullRowSelect;grid.MultiSelect=false;grid.AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.None;grid.AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.None;grid.ScrollBars=ScrollBars.Both;grid.RowTemplate.Height=22;grid.RowTemplate.MinimumHeight=22;grid.RowTemplate.Resizable=DataGridViewTriState.False;grid.SelectionChanged+=GridSelectionChanged;grid.CellMouseDown+=GridCellMouseDown;grid.CellDoubleClick+=GridCellDoubleClick;grid.CurrentCellDirtyStateChanged+=GridCurrentCellDirtyStateChanged;grid.CellValueChanged+=GridCellValueChanged;
            grid.Columns.Add(new DataGridViewCheckBoxColumn{Name="Use",HeaderText="✓",Width=38,MinimumWidth=34});
            grid.Columns.Add(new DataGridViewTextBoxColumn{Name="Kind",HeaderText="Typ",ReadOnly=true,Width=90,MinimumWidth=70});
            grid.Columns.Add(new DataGridViewTextBoxColumn{Name="UID",HeaderText="UID",ReadOnly=true,Width=72,MinimumWidth=58});
            grid.Columns.Add(new DataGridViewTextBoxColumn{Name="World",HeaderText="WORLD",ReadOnly=true,Width=155,MinimumWidth=120});
            grid.Columns.Add(new DataGridViewTextBoxColumn{Name="Shape",HeaderText="Shape",ReadOnly=true,Width=150,MinimumWidth=105});
            grid.Columns.Add(new DataGridViewTextBoxColumn{Name="CurrentProfile",HeaderText="Aktuální profil",ReadOnly=true,Width=205,MinimumWidth=150});
            grid.Columns.Add(new DataGridViewTextBoxColumn{Name="Length",HeaderText="Délka",ReadOnly=true,Width=88,MinimumWidth=72});
            grid.Columns.Add(new DataGridViewTextBoxColumn{Name="Dir",HeaderText="Směr",ReadOnly=true,Width=105,MinimumWidth=85});
            grid.Columns.Add(new DataGridViewTextBoxColumn{Name="Check",HeaderText="Kontrola",ReadOnly=true,Width=105,MinimumWidth=85});
            grid.Columns.Add(new DataGridViewTextBoxColumn{Name="Geometry",HeaderText="Geometrie",ReadOnly=true,Width=285,MinimumWidth=180});
            openShapeViewerMenu.Text="Otevřít .s v Shape Vieweru";openShapeViewerMenu.Image=UiIcon("sv");openShapeViewerMenu.Click+=OpenShapeInViewer;gridMenu.Items.Add(openShapeViewerMenu);gridMenu.Opening+=GridMenuOpening;grid.ContextMenuStrip=gridMenu;
            split.Panel1.Controls.Add(grid);
            TableLayoutPanel right=new TableLayoutPanel();right.Dock=DockStyle.Fill;right.RowCount=2;right.ColumnCount=1;right.RowStyles.Add(new RowStyle(SizeType.Percent,52));right.RowStyles.Add(new RowStyle(SizeType.Percent,48));
            TabControl previewTabs=new TabControl();previewTabs.Dock=DockStyle.Fill;TabPage trackTab=new TabPage("Kolej");TabPage profileTechTab=new TabPage("Profil");preview.Dock=DockStyle.Fill;profilePreviewTech.Dock=DockStyle.Fill;trackTab.Controls.Add(preview);profileTechTab.Controls.Add(profilePreviewTech);previewTabs.TabPages.Add(trackTab);previewTabs.TabPages.Add(profileTechTab);right.Controls.Add(previewTabs,0,0);
            infoBox.Dock=DockStyle.Fill;infoBox.Multiline=true;infoBox.ScrollBars=ScrollBars.Vertical;infoBox.ReadOnly=true;infoBox.Font=new Font(FontFamily.GenericMonospace,9);right.Controls.Add(infoBox,0,1);split.Panel2.Controls.Add(right);

            FlowLayoutPanel buttons=new FlowLayoutPanel();buttons.Dock=DockStyle.Fill;buttons.FlowDirection=FlowDirection.LeftToRight;buttons.Padding=new Padding(6);
            selectedCount.AutoSize=true;selectedCount.Font=new Font(Font,FontStyle.Bold);selectedCount.Padding=new Padding(2,7,14,0);selectedCount.Text="Vybráno: 0";buttons.Controls.Add(selectedCount);
            generateButton.Text="Pouze vygenerovat .S";generateButton.AutoSize=true;StyleActionButton(generateButton,"shape");generateButton.Click+=GenerateOnly;buttons.Controls.Add(generateButton);
            convertButton.Text="Převést + zapsat WORLD";convertButton.AutoSize=true;StyleActionButton(convertButton,"convert");convertButton.Click+=ConvertSelected;buttons.Controls.Add(convertButton);
            rebuildButton.Text="Rebuild / změnit profil";rebuildButton.AutoSize=true;StyleActionButton(rebuildButton,"rebuild");rebuildButton.Click+=RebuildSelected;buttons.Controls.Add(rebuildButton);
            reverseButton.Text="Zpět na DynTrack";reverseButton.AutoSize=true;StyleActionButton(reverseButton,"reverse");reverseButton.Click+=ReverseToDyntrack;buttons.Controls.Add(reverseButton);
            restoreButton.Text="Obnovit poslední zálohu";restoreButton.AutoSize=true;StyleActionButton(restoreButton,"backup");restoreButton.Click+=RestoreLast;buttons.Controls.Add(restoreButton);
            statisticsButton.Text="Statistika tratě";statisticsButton.AutoSize=true;StyleActionButton(statisticsButton,"diagnostics");statisticsButton.Click+=ShowRouteStatistics;buttons.Controls.Add(statisticsButton);
            root.Controls.Add(buttons,0,3);
        }

        static string DetectWindowsLanguage()
        {
            try
            {
                string v=CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.ToLowerInvariant();
                if(v=="cs") return "cs";
                if(v=="ru") return "ru";
            }
            catch { }
            return "en";
        }

        void LanguageMenuClick(object sender,EventArgs e)
        {
            if(sender==langAutoMenu)
            {
                settings.LanguageAuto=true;
                Localizer.Language=DetectWindowsLanguage();
            }
            else
            {
                settings.LanguageAuto=false;
                if(sender==langEnMenu) Localizer.Language="en";
                else if(sender==langRuMenu) Localizer.Language="ru";
                else Localizer.Language="cs";
            }
            settings.Language=Localizer.Language;
            SaveSettings();
            ApplyLanguage();
            PopulateGrid();
            UpdateProfilePreview();
            UpdateInfo();
        }

        void ApplyLanguage()
        {
            ApplyControlLanguage(this);
            ApplyMenuLanguage(settingsMenu.Items);
            ApplyMenuLanguage(gridMenu.Items);
            foreach(DataGridViewColumn c in grid.Columns)
            {
                string key;
                if(!originalColumnTexts.TryGetValue(c,out key)) { key=c.HeaderText; originalColumnTexts[c]=key; }
                c.HeaderText=Localizer.T(key);
            }

            int si=stateFilterBox.SelectedIndex<0?0:stateFilterBox.SelectedIndex;
            stateFilterBox.BeginUpdate(); stateFilterBox.Items.Clear();
            stateFilterBox.Items.AddRange(new object[]{Localizer.T("Vše"),Localizer.T("Nepřevedené"),Localizer.T("Převedené")});
            stateFilterBox.SelectedIndex=Math.Min(si,stateFilterBox.Items.Count-1); stateFilterBox.EndUpdate();

            int pi=problemFilterBox.SelectedIndex<0?0:problemFilterBox.SelectedIndex;
            problemFilterBox.BeginUpdate(); problemFilterBox.Items.Clear();
            problemFilterBox.Items.AddRange(new object[]{Localizer.T("Vše"),Localizer.T("Problémové"),Localizer.T("Varování"),Localizer.T("Chyby"),"OK"});
            problemFilterBox.SelectedIndex=Math.Min(pi,problemFilterBox.Items.Count-1); problemFilterBox.EndUpdate();

            if(tileFilterBox.Items.Count>0 && tileFilterBox.SelectedIndex==0) tileFilterBox.Items[0]=Localizer.T("Všechny čtverce");
            else if(tileFilterBox.Items.Count>0) tileFilterBox.Items[0]=Localizer.T("Všechny čtverce");

            langAutoMenu.Checked=settings.LanguageAuto;
            langCsMenu.Checked=!settings.LanguageAuto && Localizer.Language=="cs";
            langEnMenu.Checked=!settings.LanguageAuto && Localizer.Language=="en";
            langRuMenu.Checked=!settings.LanguageAuto && Localizer.Language=="ru";
            langAutoMenu.CheckOnClick=false; langCsMenu.CheckOnClick=false; langEnMenu.CheckOnClick=false; langRuMenu.CheckOnClick=false;
            UpdateSelectedCount();
            if(packageBox.SelectedItem is DppPackage)
            {
                DppPackage pp=(DppPackage)packageBox.SelectedItem;
                packageInfo.Text=string.Format(CultureInfo.InvariantCulture,Localizer.T("{0} profilů, {1:0.000} m"),pp.Profiles.Count,pp.Gauge);
            }
            preview.Invalidate(); profilePreviewTech.Invalidate();
        }

        void ApplyControlLanguage(Control c)
        {
            string key;
            if(!string.IsNullOrEmpty(c.Text))
            {
                if(!originalControlTexts.TryGetValue(c,out key)) { key=c.Text; originalControlTexts[c]=key; }
                c.Text=Localizer.T(key);
            }
            foreach(Control child in c.Controls) ApplyControlLanguage(child);
        }

        void ApplyMenuLanguage(ToolStripItemCollection items)
        {
            foreach(ToolStripItem it in items)
            {
                ToolStripSeparator sep=it as ToolStripSeparator; if(sep!=null) continue;
                string key;
                if(!string.IsNullOrEmpty(it.Text))
                {
                    if(!originalMenuTexts.TryGetValue(it,out key)) { key=it.Text; originalMenuTexts[it]=key; }
                    it.Text=Localizer.T(key);
                }
                ToolStripMenuItem mi=it as ToolStripMenuItem;
                if(mi!=null && mi.DropDownItems.Count>0) ApplyMenuLanguage(mi.DropDownItems);
            }
        }

        void BrowseRoute(object sender,EventArgs e){using(FolderBrowserDialog d=new FolderBrowserDialog()){d.Description=Localizer.T("Vyber složku tratě (obsahuje WORLD, SHAPES, TEXTURES)");if(Directory.Exists(routeBox.Text))d.SelectedPath=routeBox.Text;if(d.ShowDialog()==DialogResult.OK){routeBox.Text=d.SelectedPath;SaveSettings();}}}

        void ShowSettingsMenu(object sender,EventArgs e)
        {
            Control c=sender as Control; if(c==null)return;
            settingsMenu.Show(c,new Point(0,c.Height));
        }

        void BrowseFfedit(object sender,EventArgs e)
        {
            using(OpenFileDialog d=new OpenFileDialog())
            {
                d.Title=Localizer.T("Nastavit FFEDIT"); d.Filter="FFEDIT|ffeditc_unicode.exe;ffeditc.exe;*.exe|EXE|*.exe";
                if(File.Exists(ffeditBox.Text)){try{d.InitialDirectory=Path.GetDirectoryName(ffeditBox.Text);d.FileName=Path.GetFileName(ffeditBox.Text);}catch{}}
                if(d.ShowDialog(this)==DialogResult.OK){ffeditBox.Text=d.FileName;SaveSettings();status.Text=string.Format(CultureInfo.InvariantCulture,Localizer.T("FFEDIT nastaven: {0}"),Path.GetFileName(d.FileName));}
            }
        }

        void ConfigureShapeViewer(object sender,EventArgs e)
        {
            SelectShapeViewerPath(true);
        }

        void SaveSettings()
        {
            settings.LastRoute=routeBox.Text.Trim(); settings.FfeditPath=ffeditBox.Text.Trim(); settings.Language=Localizer.Language; settings.Save();
        }

        void LoadBundledProfiles()
        {
            string p=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"profiles"); if(!Directory.Exists(p))return;
            foreach(string f in Directory.GetFiles(p,"*.dpp")) TryLoadDpp(f,false);
            foreach(string f in Directory.GetFiles(p,"*.profile")) TryLoadDpp(f,false);
            RefillPackages();
        }

        void AddDpp(object sender,EventArgs e){using(OpenFileDialog d=new OpenFileDialog()){d.Filter=Localizer.T("DynaTrax profily (*.dpp;*.profile)|*.dpp;*.profile|Moderní DPP (*.dpp)|*.dpp|Staré profily (*.profile)|*.profile");d.Multiselect=true;if(d.ShowDialog()!=DialogResult.OK)return;foreach(string f in d.FileNames)TryLoadDpp(f,true);RefillPackages();}}
        void TryLoadDpp(string f,bool showError){try{DppPackage p=string.Equals(Path.GetExtension(f),".profile",StringComparison.OrdinalIgnoreCase)?LegacyProfileReader.Load(f):DppReader.Load(f);catalog.Add(p);}catch(Exception ex){if(showError)MessageBox.Show(this,ex.Message,"DynaTrax profil",MessageBoxButtons.OK,MessageBoxIcon.Error);}}
        void RefillPackages(){object keep=packageBox.SelectedItem;packageBox.Items.Clear();foreach(DppPackage p in catalog.Packages)packageBox.Items.Add(p);if(packageBox.Items.Count>0)packageBox.SelectedIndex=0;}
        void PackageChanged(object sender,EventArgs e){profileBox.Items.Clear();DppPackage p=packageBox.SelectedItem as DppPackage;if(p==null)return;foreach(DppProfile x in p.Profiles)profileBox.Items.Add(x);if(profileBox.Items.Count>0)profileBox.SelectedIndex=0;packageInfo.Text=string.Format(CultureInfo.InvariantCulture,Localizer.T("{0} profilů, {1:0.000} m"),p.Profiles.Count,p.Gauge);}
        void ProfileChanged(object sender,EventArgs e){UpdateProfilePreview();UpdateInfo();}

        void UpdateProfilePreview()
        {
            try{profilePreviewTech.Profile=SelectedResolved();}catch{profilePreviewTech.Profile=null;}
            profilePreviewTech.Invalidate();
        }

        void StateFilterChanged(object sender,EventArgs e){PopulateGrid();}
        void ProblemFilterChanged(object sender,EventArgs e){PopulateGrid();}
        void UidSearchChanged(object sender,EventArgs e){PopulateGrid();}

        void SetLoadProgress(int value,string text)
        {
            if(value<0)value=0;if(value>100)value=100;
            loadProgress.Value=value;
            loadPercent.Text=value.ToString(CultureInfo.InvariantCulture)+" %";
            if(!string.IsNullOrEmpty(text))status.Text=text;
            loadProgress.Refresh();loadPercent.Refresh();status.Refresh();
            Application.DoEvents();
        }

        int LoadWorkerCount()
        {
            // Necháme jedno logické jádro pro UI/Windows a současně neotvíráme neomezený počet FFEDIT procesů.
            int cpu=Math.Max(1,Environment.ProcessorCount);
            if(cpu<=2)return cpu;
            return Math.Max(2,Math.Min(8,cpu-1));
        }

        List<DynTrackRecord> ScanWorldsMulticore(string route,string ffedit)
        {
            WorldScanProgress wp=new WorldScanProgress();
            List<DynTrackRecord> result=null; Exception failure=null;
            int workers=LoadWorkerCount();
            Thread worker=new Thread(delegate()
            {
                try{result=WorldScanner.ScanRouteParallel(route,ffedit,wp,workers);}
                catch(Exception ex){failure=ex;}
            });
            worker.IsBackground=true; worker.Name="DTC WORLD loader"; worker.Start();

            int lastDone=-1; string lastName="";
            while(worker.IsAlive)
            {
                int done=wp.Completed,total=wp.Total; string name=wp.CurrentName??"";
                if(done!=lastDone || !string.Equals(name,lastName,StringComparison.Ordinal))
                {
                    int pct=total>0?(int)Math.Round(55.0*done/total):0;
                    SetLoadProgress(pct,string.Format(CultureInfo.InvariantCulture,Localizer.T("Načítám WORLD {0}/{1}: {2}   ({3} vláken)"),done,total,name,workers));
                    lastDone=done; lastName=name;
                }
                Application.DoEvents();
                Thread.Sleep(15);
            }
            worker.Join();
            if(failure!=null)throw failure;
            return result??new List<DynTrackRecord>();
        }

        void ProcessTracksMulticore(string route,RouteTrackDatabase db,string dbError)
        {
            int workers=LoadWorkerCount(); int processed=0; Exception failure=null;
            // Snapshot katalogu zabrání souběžné změně kolekce, pokud uživatel během načítání otevře dialog DPP.
            DppCatalog scanCatalog=new DppCatalog();
            foreach(DppPackage pkg in catalog.Packages)scanCatalog.Packages.Add(pkg);
            Thread worker=new Thread(delegate()
            {
                try
                {
                    ParallelOptions po=new ParallelOptions(); po.MaxDegreeOfParallelism=workers;
                    Parallel.ForEach(tracks,po,delegate(DynTrackRecord d)
                    {
                        if(d.IsConverted)
                        {
                            ShapeProfileDetector.Detect(route,d,scanCatalog);
                            if(db!=null)
                            {
                                string reason; if(!db.ReconstructGeometry(d,out reason))d.ScanError=reason;
                            }
                            else if(!string.IsNullOrEmpty(dbError))d.ScanError="Rebuild: "+dbError;
                        }
                        Interlocked.Increment(ref processed);
                    });
                }
                catch(Exception ex){failure=ex;}
            });
            worker.IsBackground=true; worker.Name="DTC track processor"; worker.Start();

            int last=-1;
            while(worker.IsAlive)
            {
                int done=processed;
                if(done!=last)
                {
                    int tail=tracks.Count>0?(int)Math.Round(14.0*done/tracks.Count):14;
                    SetLoadProgress(Math.Min(99,85+tail),string.Format(CultureInfo.InvariantCulture,Localizer.T("Zpracovávám seznam kolejí {0}/{1}...   ({2} vláken)"),done,tracks.Count,workers));
                    last=done;
                }
                Application.DoEvents();
                Thread.Sleep(15);
            }
            worker.Join();
            if(failure!=null)throw failure;
            int finalTail=tracks.Count>0?14:14;
            SetLoadProgress(Math.Min(99,85+finalTail),string.Format(CultureInfo.InvariantCulture,Localizer.T("Zpracovávám seznam kolejí {0}/{1}...   ({2} vláken)"),tracks.Count,tracks.Count,workers));
        }

        void Scan(object sender,EventArgs e)
        {
            string keepTileFilter=tileFilterBox.SelectedItem as string;
            string route=routeBox.Text.Trim();if(!Directory.Exists(route)){MessageBox.Show(this,Localizer.T("Vyber platnou složku tratě."));return;}
            SaveSettings(); Cursor=Cursors.WaitCursor;scanButton.Enabled=false;
            try
            {
                tracks.Clear();checkedTrackKeys.Clear();grid.Rows.Clear();tileFilterUpdating=true;tileFilterBox.Items.Clear();tileFilterUpdating=false;selectionAnchor=-1;UpdateSelectedCount();SetLoadProgress(0,Localizer.T("Připravuji načítání tratě..."));
                List<DynTrackRecord> found=ScanWorldsMulticore(route,ffeditBox.Text.Trim());
                tracks.AddRange(found);

                int convertedCount=0; foreach(DynTrackRecord d in tracks)if(d.IsConverted)convertedCount++;
                RouteTrackDatabase db=null; string dbError="";
                if(convertedCount>0)
                {
                    try
                    {
                        SetLoadProgress(56,Localizer.T("Načítám route tsection.dat pro Rebuild..."));
                        db=RouteTrackDatabase.Load(route,ffeditBox.Text.Trim(),delegate(int p,string msg)
                        {
                            int pct=56+(int)Math.Round(p*0.29);
                            SetLoadProgress(pct,msg);
                        });
                    }
                    catch(Exception ex){dbError=ex.Message;}
                }

                ProcessTracksMulticore(route,db,dbError);
                SetLoadProgress(99,Localizer.T("Kontroluji problémové koleje..."));
                TrackDiagnostics.AnalyzeAll(tracks,route);
                int dyn=tracks.Count-convertedCount;
                RefillTileFilter(keepTileFilter);
                PopulateGrid();
                SetLoadProgress(100,string.Format(CultureInfo.InvariantCulture,Localizer.T("Dyntrack: {0}   převedené TrackObj: {1}"),dyn,convertedCount)+(db!=null&&!string.IsNullOrEmpty(db.Warning)?"   TDB: "+db.Warning:""));UpdateSelectedCount();
            }
            catch(Exception ex){MessageBox.Show(this,ex.Message,Localizer.T("Načtení tratě"),MessageBoxButtons.OK,MessageBoxIcon.Error);SetLoadProgress(0,Localizer.T("Chyba"));}
            finally{Cursor=Cursors.Default;scanButton.Enabled=true;}
        }

        void UpdateSelectedCount()
        {
            int n=0;
            foreach(DynTrackRecord d in tracks)
            {
                if(!string.IsNullOrEmpty(d.ScanError))continue;
                if(checkedTrackKeys.Contains(ConversionEngine.TrackKey(d)))n++;
            }
            selectedCount.Text=Localizer.T("Vybráno: ")+n.ToString(CultureInfo.InvariantCulture);
        }

        void RefillTileFilter(string keep)
        {
            HashSet<string> unique=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(DynTrackRecord d in tracks) unique.Add(WorldTileDisplay(d.WorldName));
            List<string> items=new List<string>(unique); items.Sort(delegate(string a,string b)
            {
                int ax,az,bx,bz; bool ap=TryParseWorldTile(a,out ax,out az),bp=TryParseWorldTile(b,out bx,out bz);
                if(ap&&bp)
                {
                    // Filtr čtverců řadíme podle čísel viditelných v názvu WORLD.
                    // U záporných souřadnic tak jde např. -6132, -6133, -6134,
                    // místo matematického pořadí -6134, -6133, -6132.
                    int c=CompareTileNumber(ax,bx);
                    return c!=0?c:CompareTileNumber(az,bz);
                }
                if(ap!=bp)return ap?-1:1;
                return StringComparer.OrdinalIgnoreCase.Compare(a,b);
            });
            tileFilterUpdating=true;
            try
            {
                tileFilterBox.Items.Clear();
                tileFilterBox.Items.Add(Localizer.T("Všechny čtverce"));
                foreach(string s in items)tileFilterBox.Items.Add(s);
                int idx=0;
                if(!string.IsNullOrEmpty(keep))
                    for(int i=0;i<tileFilterBox.Items.Count;i++)if(string.Equals(tileFilterBox.Items[i] as string,keep,StringComparison.OrdinalIgnoreCase)){idx=i;break;}
                tileFilterBox.SelectedIndex=idx;
            }
            finally{tileFilterUpdating=false;}
        }

        void TileFilterChanged(object sender,EventArgs e)
        {
            if(tileFilterUpdating)return;
            PopulateGrid();
        }

        void PopulateGrid()
        {
            string filter=tileFilterBox.SelectedItem as string;
            bool all=tileFilterBox.SelectedIndex<=0 || string.IsNullOrEmpty(filter);
            int stateIndex=stateFilterBox.SelectedIndex;
            int problemIndex=problemFilterBox.SelectedIndex;
            string uid=(uidSearchBox.Text??"").Trim();
            bulkCheckUpdate=true;
            try
            {
                grid.Rows.Clear(); selectionAnchor=-1;
                foreach(DynTrackRecord d in tracks)
                {
                    if(!all && !string.Equals(WorldTileDisplay(d.WorldName),filter,StringComparison.OrdinalIgnoreCase))continue;
                    if(stateIndex==1 && d.IsConverted)continue;
                    if(stateIndex==2 && !d.IsConverted)continue;
                    if(problemIndex==1 && d.ProblemLevel==0)continue;
                    if(problemIndex==2 && d.ProblemLevel!=1)continue;
                    if(problemIndex==3 && d.ProblemLevel<2)continue;
                    if(problemIndex==4 && d.ProblemLevel!=0)continue;
                    if(uid.Length>0 && d.UiD.ToString(CultureInfo.InvariantCulture).IndexOf(uid,StringComparison.OrdinalIgnoreCase)<0)continue;
                    string key=ConversionEngine.TrackKey(d);
                    bool use=string.IsNullOrEmpty(d.ScanError) && checkedTrackKeys.Contains(key);
                    string shapeDisplay=string.IsNullOrEmpty(d.ShapeFileName)?"—":Path.GetFileName(d.ShapeFileName.Trim().Trim('"').Replace('/',Path.DirectorySeparatorChar));
                    int r=grid.Rows.Add(use,Localizer.T(d.KindText),d.UiD,d.WorldName,shapeDisplay,d.ProfileText,d.TotalLength.ToString("0.00 m",CultureInfo.InvariantCulture),Localizer.T(d.CurveSignText),Localizer.T(d.ProblemStatusText),d.GeometryText);
                    grid.Rows[r].Tag=d;grid.Rows[r].Height=22;grid.Rows[r].MinimumHeight=22;grid.Rows[r].Resizable=DataGridViewTriState.False;
                    grid.Rows[r].Cells["Shape"].ToolTipText=string.IsNullOrEmpty(d.ShapeFileName)?Localizer.T("Nepřevedený Dyntrack – bez statického Shape."):d.ShapeFileName;
                    grid.Rows[r].Cells["Check"].ToolTipText=string.IsNullOrEmpty(d.ProblemText)?Localizer.T("Bez zjištěných problémů."):d.ProblemText;
                    if(d.ProblemLevel>=2)grid.Rows[r].Cells["Check"].Style.ForeColor=Color.Firebrick;
                    else if(d.ProblemLevel==1)grid.Rows[r].Cells["Check"].Style.ForeColor=Color.DarkOrange;
                    if(!string.IsNullOrEmpty(d.ScanError)){grid.Rows[r].DefaultCellStyle.ForeColor=SystemColors.GrayText;grid.Rows[r].Cells[0].ReadOnly=true;}
                }
            }
            finally{bulkCheckUpdate=false;}
            int warnCount=0,errorCount=0;foreach(DynTrackRecord x in tracks){if(x.ProblemLevel>=2)errorCount++;else if(x.ProblemLevel==1)warnCount++;}
            tileFilterInfo.Text=string.Format(CultureInfo.InvariantCulture,Localizer.T("Zobrazeno: {0} / {1}   Varování: {2}   Chyby: {3}"),grid.Rows.Count,tracks.Count,warnCount,errorCount);
            preview.Track=grid.Rows.Count>0?grid.Rows[0].Tag as DynTrackRecord:null; preview.Invalidate();
            UpdateInfo();
            UpdateSelectedCount();
        }

        static int CompareTileNumber(int a,int b)
        {
            long aa=Math.Abs((long)a),bb=Math.Abs((long)b);
            int c=aa.CompareTo(bb);
            if(c!=0)return c;
            // Stejná číselná část: záporná varianta před kladnou, aby bylo pořadí stabilní.
            return a.CompareTo(b);
        }

        static string WorldTileDisplay(string worldName)
        {
            int x,z;
            if(TryParseWorldTile(worldName,out x,out z))return string.Format(CultureInfo.InvariantCulture,"w{0:+0;-0;+0}{1:+0;-0;+0}",x,z);
            string n=Path.GetFileNameWithoutExtension(worldName??"");
            return string.IsNullOrEmpty(n)?Localizer.T("(neznámý)"):n;
        }

        void SetAllChecked(bool value)
        {
            bulkCheckUpdate=true;
            try
            {
                foreach(DataGridViewRow r in grid.Rows)
                {
                    if(r.Cells[0].ReadOnly)continue;
                    r.Cells[0].Value=value;
                    DynTrackRecord d=r.Tag as DynTrackRecord;if(d==null)continue;
                    string key=ConversionEngine.TrackKey(d);
                    if(value)checkedTrackKeys.Add(key);else checkedTrackKeys.Remove(key);
                }
            }
            finally{bulkCheckUpdate=false;}
            UpdateSelectedCount();
        }

        void SetWholeRouteChecked(bool value)
        {
            bulkCheckUpdate=true;
            try
            {
                foreach(DynTrackRecord d in tracks)
                {
                    if(!string.IsNullOrEmpty(d.ScanError))continue;
                    string key=ConversionEngine.TrackKey(d);
                    if(value)checkedTrackKeys.Add(key);else checkedTrackKeys.Remove(key);
                }
                foreach(DataGridViewRow r in grid.Rows)
                {
                    DynTrackRecord d=r.Tag as DynTrackRecord;
                    if(d==null || r.Cells[0].ReadOnly)continue;
                    r.Cells[0].Value=checkedTrackKeys.Contains(ConversionEngine.TrackKey(d));
                }
            }
            finally{bulkCheckUpdate=false;}
            UpdateSelectedCount();
        }

        void CheckRange(int from,int to)
        {
            if(grid.Rows.Count==0)return;
            if(from<0)from=0;if(to<0)to=0;
            if(from>=grid.Rows.Count)from=grid.Rows.Count-1;if(to>=grid.Rows.Count)to=grid.Rows.Count-1;
            int a=Math.Min(from,to),b=Math.Max(from,to);
            bulkCheckUpdate=true;
            try
            {
                for(int i=a;i<=b;i++)
                {
                    DataGridViewRow r=grid.Rows[i];
                    if(r.Cells[0].ReadOnly)continue;
                    r.Cells[0].Value=true;
                    DynTrackRecord d=r.Tag as DynTrackRecord;if(d!=null)checkedTrackKeys.Add(ConversionEngine.TrackKey(d));
                }
            }
            finally{bulkCheckUpdate=false;}
            UpdateSelectedCount();
        }

        void GridCellMouseDown(object sender,DataGridViewCellMouseEventArgs e)
        {
            if(e.RowIndex<0)return;
            if(e.Button==MouseButtons.Right)
            {
                grid.ClearSelection();grid.Rows[e.RowIndex].Selected=true;
                int col=e.ColumnIndex>=0?e.ColumnIndex:1;grid.CurrentCell=grid.Rows[e.RowIndex].Cells[Math.Max(1,col)];
                return;
            }
            if(e.Button!=MouseButtons.Left)return;
            bool shift=(Control.ModifierKeys & Keys.Shift)==Keys.Shift;
            if(!shift)
            {
                selectionAnchor=e.RowIndex;
                return;
            }
            int anchor=selectionAnchor>=0?selectionAnchor:e.RowIndex;
            int target=e.RowIndex;
            BeginInvoke(new MethodInvoker(delegate
            {
                CheckRange(anchor,target);
                if(target>=0 && target<grid.Rows.Count)
                {
                    grid.CurrentCell=grid.Rows[target].Cells[Math.Max(1,e.ColumnIndex)];
                }
            }));
        }

        void GridCellDoubleClick(object sender,DataGridViewCellEventArgs e)
        {
            if(e.RowIndex<0 || e.RowIndex>=grid.Rows.Count)return;
            DynTrackRecord d=grid.Rows[e.RowIndex].Tag as DynTrackRecord;
            if(d!=null)ShowTrackDetails(d);
        }

        static void SetupReadOnlyGrid(DataGridView g)
        {
            g.Dock=DockStyle.Fill;g.AllowUserToAddRows=false;g.AllowUserToDeleteRows=false;g.AllowUserToResizeRows=false;g.ReadOnly=true;g.RowHeadersVisible=false;g.SelectionMode=DataGridViewSelectionMode.FullRowSelect;g.MultiSelect=false;g.AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill;g.AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.None;g.RowTemplate.Height=23;g.BackgroundColor=SystemColors.Window;g.BorderStyle=BorderStyle.FixedSingle;
        }

        void ShowTrackDetails(DynTrackRecord d)
        {
            Form f=new Form();f.Text=string.Format(CultureInfo.InvariantCulture,Localizer.T("Vlastnosti koleje — UID {0}"),d.UiD);f.StartPosition=FormStartPosition.CenterParent;f.Size=new Size(760,640);f.MinimumSize=new Size(620,500);f.ShowIcon=false;
            TabControl tabs=new TabControl();tabs.Dock=DockStyle.Fill;
            TabPage propTab=new TabPage(Localizer.T("Vlastnosti"));TabPage secTab=new TabPage(Localizer.T("Úseky geometrie"));tabs.TabPages.Add(propTab);tabs.TabPages.Add(secTab);f.Controls.Add(tabs);

            DataGridView props=new DataGridView();SetupReadOnlyGrid(props);props.ColumnHeadersVisible=false;props.Columns.Add(new DataGridViewTextBoxColumn{Name="Property",FillWeight=36});props.Columns.Add(new DataGridViewTextBoxColumn{Name="Value",FillWeight=64});propTab.Controls.Add(props);
            Action<string,string> add=delegate(string name,string value){props.Rows.Add(Localizer.T(name),value??"");};
            add("Typ",Localizer.T(d.KindText));add("UID",d.UiD.ToString(CultureInfo.InvariantCulture));add("WORLD",d.WorldName);add("Čtverec",WorldTileDisplay(d.WorldName));add("SectionIdx",d.SectionIdx.ToString(CultureInfo.InvariantCulture));
            add("Pozice XYZ",string.Format(CultureInfo.InvariantCulture,"{0:0.###}, {1:0.###}, {2:0.###}",d.PosX,d.PosY,d.PosZ));add("QDirection",string.Format(CultureInfo.InvariantCulture,"{0:0.######}, {1:0.######}, {2:0.######}, {3:0.######}",d.QX,d.QY,d.QZ,d.QW));add("Elevation",d.Elevation.ToString("0.###",CultureInfo.InvariantCulture));add("VDbId",d.VDbId.ToString(CultureInfo.InvariantCulture));
            add("Délka",d.TotalLength.ToString("0.000",CultureInfo.InvariantCulture)+" m");add("Směr",Localizer.T(d.CurveSignText));add("Kontrola",Localizer.T(d.ProblemStatusText));
            if(!string.IsNullOrEmpty(d.ProblemText))add("Podrobnosti kontroly",d.ProblemText);
            if(!string.IsNullOrEmpty(d.ScanError))add("Chyba načtení",d.ScanError);
            if(d.IsConverted)
            {
                add("Shape",d.ShapeFileName);add("Aktuální profil",d.ProfileText);add("ID profilu",string.IsNullOrEmpty(d.CurrentProfileId)?"—":d.CurrentProfileId);add("Balíček profilu",string.IsNullOrEmpty(d.CurrentProfilePackageId)?"—":d.CurrentProfilePackageId);add("Zdroj geometrie",string.IsNullOrEmpty(d.GeometrySource)?"—":d.GeometrySource);add("TDB vazba",d.TdbValidated?string.Format(CultureInfo.InvariantCulture,Localizer.T("potvrzena, node {0}"),d.TdbNodeIndex):Localizer.T("nepotvrzena"));
            }

            DataGridView secs=new DataGridView();SetupReadOnlyGrid(secs);secs.Columns.Add(new DataGridViewTextBoxColumn{Name="No",HeaderText="#",FillWeight=12});secs.Columns.Add(new DataGridViewTextBoxColumn{Name="Active",HeaderText=Localizer.T("Aktivní"),FillWeight=18});secs.Columns.Add(new DataGridViewTextBoxColumn{Name="Type",HeaderText=Localizer.T("Typ"),FillWeight=26});secs.Columns.Add(new DataGridViewTextBoxColumn{Name="Section",HeaderText="SectionIdx",FillWeight=26});secs.Columns.Add(new DataGridViewTextBoxColumn{Name="Length",HeaderText=Localizer.T("Délka"),FillWeight=28});secs.Columns.Add(new DataGridViewTextBoxColumn{Name="Angle",HeaderText=Localizer.T("Úhel"),FillWeight=24});secs.Columns.Add(new DataGridViewTextBoxColumn{Name="Radius",HeaderText=Localizer.T("Poloměr"),FillWeight=28});secTab.Controls.Add(secs);
            for(int i=0;i<d.Sections.Count;i++)
            {
                DynSection x=d.Sections[i];string type=x.Type==0?Localizer.T("rovina"):(x.Type==1?Localizer.T("oblouk"):string.Format(CultureInfo.InvariantCulture,Localizer.T("typ {0}"),x.Type));
                string angle=(x.Active&&x.Type==1)?(x.A*180.0/Math.PI).ToString("+0.###;-0.###;0",CultureInfo.InvariantCulture)+"°":"—";string radius=(x.Active&&x.Type==1)?x.Radius.ToString("0.###",CultureInfo.InvariantCulture)+" m":"—";
                secs.Rows.Add(i+1,x.Active?Localizer.T("ano"):Localizer.T("ne"),type,x.SectionIndex,x.Length.ToString("0.###",CultureInfo.InvariantCulture)+" m",angle,radius);
            }
            f.ShowDialog(this);
        }

        void ShowRouteStatistics(object sender,EventArgs e)
        {
            if(tracks.Count==0){MessageBox.Show(this,Localizer.T("Nejprve načti trať."),Localizer.T("Statistika tratě"),MessageBoxButtons.OK,MessageBoxIcon.Information);return;}
            int dyn=0,conv=0,ok=0,warn=0,err=0,straight=0,pos=0,neg=0,both=0;double totalLen=0,dynLen=0,convLen=0;HashSet<string> tiles=new HashSet<string>(StringComparer.OrdinalIgnoreCase);Dictionary<string,int> profileCount=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);Dictionary<string,double> profileLength=new Dictionary<string,double>(StringComparer.OrdinalIgnoreCase);
            foreach(DynTrackRecord d in tracks)
            {
                totalLen+=d.TotalLength;tiles.Add(WorldTileDisplay(d.WorldName));if(d.IsConverted){conv++;convLen+=d.TotalLength;string pn=d.ProfileText;int pc;profileCount.TryGetValue(pn,out pc);profileCount[pn]=pc+1;double pl;profileLength.TryGetValue(pn,out pl);profileLength[pn]=pl+d.TotalLength;}else{dyn++;dynLen+=d.TotalLength;}
                if(d.ProblemLevel>=2)err++;else if(d.ProblemLevel==1)warn++;else ok++;
                string c=d.CurveSignText;if(c=="+ oblouk")pos++;else if(c=="− oblouk")neg++;else if(c=="oba směry")both++;else straight++;
            }
            Form f=new Form();f.Text=Localizer.T("Statistika tratě");f.StartPosition=FormStartPosition.CenterParent;f.Size=new Size(700,560);f.MinimumSize=new Size(560,440);f.ShowIcon=false;TabControl tabs=new TabControl();tabs.Dock=DockStyle.Fill;TabPage sumTab=new TabPage(Localizer.T("Souhrn"));TabPage profTab=new TabPage(Localizer.T("Profily"));tabs.TabPages.Add(sumTab);tabs.TabPages.Add(profTab);f.Controls.Add(tabs);
            DataGridView sum=new DataGridView();SetupReadOnlyGrid(sum);sum.ColumnHeadersVisible=false;sum.Columns.Add(new DataGridViewTextBoxColumn{Name="Item",FillWeight=58});sum.Columns.Add(new DataGridViewTextBoxColumn{Name="Value",FillWeight=42});sumTab.Controls.Add(sum);Action<string,string> row=delegate(string n,string v){sum.Rows.Add(Localizer.T(n),v);};
            row("Celkem kolejí",tracks.Count.ToString(CultureInfo.InvariantCulture));row("Dyntrack",dyn.ToString(CultureInfo.InvariantCulture));row("Převedené TrackObj",conv.ToString(CultureInfo.InvariantCulture));row("Vybrané koleje",CheckedTracks().Count.ToString(CultureInfo.InvariantCulture));row("Čtverce",tiles.Count.ToString(CultureInfo.InvariantCulture));row("Celková délka",(totalLen/1000.0).ToString("0.000",CultureInfo.InvariantCulture)+" km");row("Délka Dyntrack",(dynLen/1000.0).ToString("0.000",CultureInfo.InvariantCulture)+" km");row("Délka převedených",(convLen/1000.0).ToString("0.000",CultureInfo.InvariantCulture)+" km");row("OK",ok.ToString(CultureInfo.InvariantCulture));row("Varování",warn.ToString(CultureInfo.InvariantCulture));row("Chyby",err.ToString(CultureInfo.InvariantCulture));row("Roviny",straight.ToString(CultureInfo.InvariantCulture));row("+ oblouky",pos.ToString(CultureInfo.InvariantCulture));row("− oblouky",neg.ToString(CultureInfo.InvariantCulture));row("Oba směry",both.ToString(CultureInfo.InvariantCulture));
            DataGridView pg=new DataGridView();SetupReadOnlyGrid(pg);pg.Columns.Add(new DataGridViewTextBoxColumn{Name="Profile",HeaderText=Localizer.T("Profil"),FillWeight=58});pg.Columns.Add(new DataGridViewTextBoxColumn{Name="Count",HeaderText=Localizer.T("Počet kolejí"),FillWeight=20});pg.Columns.Add(new DataGridViewTextBoxColumn{Name="Length",HeaderText=Localizer.T("Délka"),FillWeight=22});profTab.Controls.Add(pg);string[] names=new string[profileCount.Count];profileCount.Keys.CopyTo(names,0);Array.Sort(names,StringComparer.CurrentCultureIgnoreCase);foreach(string name in names)pg.Rows.Add(name,profileCount[name],(profileLength[name]/1000.0).ToString("0.000",CultureInfo.InvariantCulture)+" km");
            f.ShowDialog(this);
        }

        void GridMenuOpening(object sender,CancelEventArgs e)
        {
            DynTrackRecord d=grid.CurrentRow==null?null:grid.CurrentRow.Tag as DynTrackRecord;
            openShapeViewerMenu.Enabled=d!=null && d.IsConverted;
        }

        string ResolveShapePath(DynTrackRecord d)
        {
            if(d==null || string.IsNullOrEmpty(d.ShapeFileName))return "";
            string raw=d.ShapeFileName.Trim().Trim('"');
            try{if(Path.IsPathRooted(raw) && File.Exists(raw))return Path.GetFullPath(raw);}catch{}
            string route=routeBox.Text.Trim();
            try
            {
                string rel=raw.Replace('\\',Path.DirectorySeparatorChar).Replace('/',Path.DirectorySeparatorChar);
                string fromWorld=Path.GetFullPath(Path.Combine(Path.Combine(route,"WORLD"),rel));
                if(File.Exists(fromWorld))return fromWorld;
            }
            catch{}
            try
            {
                string baseName=Path.GetFileName(raw.Replace('/','\\'));
                string p=Path.Combine(route,"SHAPES",baseName);
                if(File.Exists(p))return p;
            }
            catch{}
            return "";
        }

        string SelectShapeViewerPath(bool forceDialog)
        {
            if(!forceDialog && !string.IsNullOrEmpty(settings.ShapeViewerPath) && File.Exists(settings.ShapeViewerPath))return settings.ShapeViewerPath;
            using(OpenFileDialog d=new OpenFileDialog())
            {
                d.Title=Localizer.T("Nastavit Shape Viewer");d.Filter="Shape Viewer (SView.exe)|SView.exe|Program (*.exe)|*.exe";d.FileName="SView.exe";
                if(!string.IsNullOrEmpty(settings.ShapeViewerPath))try{d.InitialDirectory=Path.GetDirectoryName(settings.ShapeViewerPath);d.FileName=Path.GetFileName(settings.ShapeViewerPath);}catch{}
                if(d.ShowDialog(this)!=DialogResult.OK)return "";
                settings.ShapeViewerPath=d.FileName;SaveSettings();status.Text=string.Format(CultureInfo.InvariantCulture,Localizer.T("Shape Viewer nastaven: {0}"),Path.GetFileName(d.FileName));return settings.ShapeViewerPath;
            }
        }

        string EnsureShapeViewerPath()
        {
            return SelectShapeViewerPath(false);
        }

        void OpenShapeInViewer(object sender,EventArgs e)
        {
            DynTrackRecord d=grid.CurrentRow==null?null:grid.CurrentRow.Tag as DynTrackRecord;
            if(d==null || !d.IsConverted){MessageBox.Show(this,Localizer.T("Vyber již převedenou kolej TrackObj."));return;}
            string shape=ResolveShapePath(d);
            if(string.IsNullOrEmpty(shape)){MessageBox.Show(this,"Soubor .s nebyl nalezen v SHAPES:\r\n"+(d.ShapeFileName??""),"Shape Viewer",MessageBoxButtons.OK,MessageBoxIcon.Warning);return;}
            string viewer=EnsureShapeViewerPath();if(string.IsNullOrEmpty(viewer))return;
            try
            {
                ProcessStartInfo psi=new ProcessStartInfo();psi.FileName=viewer;psi.Arguments="\""+shape+"\"";psi.WorkingDirectory=Path.GetDirectoryName(viewer);psi.UseShellExecute=false;Process.Start(psi);
            }
            catch(Exception ex){MessageBox.Show(this,Localizer.T("Shape Viewer se nepodařilo spustit:\r\n")+ex.Message,"Shape Viewer",MessageBoxButtons.OK,MessageBoxIcon.Error);}
        }

        void GridCurrentCellDirtyStateChanged(object sender,EventArgs e)
        {
            if(grid.IsCurrentCellDirty && grid.CurrentCell!=null && grid.CurrentCell.ColumnIndex==0)
                grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        }

        void GridCellValueChanged(object sender,DataGridViewCellEventArgs e)
        {
            if(e.RowIndex<0 || e.ColumnIndex!=0 || bulkCheckUpdate)return;
            DataGridViewRow r=grid.Rows[e.RowIndex]; DynTrackRecord d=r.Tag as DynTrackRecord;
            if(d!=null && string.IsNullOrEmpty(d.ScanError))
            {
                object v=r.Cells[0].Value; string key=ConversionEngine.TrackKey(d);
                if(v is bool && (bool)v)checkedTrackKeys.Add(key);else checkedTrackKeys.Remove(key);
            }
            UpdateSelectedCount();
        }

        void GridSelectionChanged(object sender,EventArgs e){if(grid.CurrentRow!=null){preview.Track=grid.CurrentRow.Tag as DynTrackRecord;preview.Invalidate();UpdateInfo();}}
        DppProfile SelectedResolved(){DppProfile p=profileBox.SelectedItem as DppProfile;if(p==null)return null;return catalog.Resolve(p);}

        void UpdateInfo()
        {
            StringBuilder b=new StringBuilder();
            DppProfile raw=profileBox.SelectedItem as DppProfile;
            if(raw!=null)
            {
                try
                {
                    DppProfile p=catalog.Resolve(raw);
                    b.AppendLine(Localizer.T("Balíček: ")+(raw.Package==null?"":raw.Package.Name));
                    b.AppendLine(Localizer.T("Profil: ")+p.Name+" ["+p.Id+"]");
                    b.AppendLine("Base: "+(string.IsNullOrEmpty(raw.BaseRef)?"—":raw.BaseRef));
                    b.AppendLine(Localizer.T("Materiály: ")+p.Materials.Count);
                    b.AppendLine(Localizer.T("Skupiny geometrie: ")+p.Groups.Count);
                    b.AppendLine("LOD: "+p.Lods.Count);
                    if(p.Lods.Count>0)
                    {
                        List<DppLod> lodInfo=new List<DppLod>(); foreach(DppLod ll in p.Lods)lodInfo.Add(ll); lodInfo.Sort(delegate(DppLod a,DppLod c){return a.Distance.CompareTo(c.Distance);});
                        foreach(DppLod ll in lodInfo)
                        {
                            HashSet<string> ag=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                            foreach(DppLodSubObject so in ll.SubObjects)if(!so.Disabled)foreach(DppLodRef rr in so.Groups)if(!rr.Disabled&&!string.IsNullOrEmpty(rr.GroupId))ag.Add(LastRefPart(rr.GroupId));
                            string[] aa=new string[ag.Count];ag.CopyTo(aa);Array.Sort(aa,StringComparer.OrdinalIgnoreCase);
                            b.AppendLine(string.Format(CultureInfo.InvariantCulture,"  {0}: {1:0} m, q{2}, skupiny: {3}",ll.Id,ll.Distance,ll.Quality,aa.Length==0?"—":string.Join(",",aa)));
                        }
                    }

                    HashSet<string> texNames=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    Dictionary<string,DppMaterial> mats=new Dictionary<string,DppMaterial>(StringComparer.OrdinalIgnoreCase);
                    foreach(DppMaterial mm in p.Materials)
                    {
                        if(!string.IsNullOrEmpty(mm.Id))mats[mm.Id]=mm;
                        if(!string.IsNullOrEmpty(mm.Texture))texNames.Add(mm.Texture);
                    }
                    string[] texArr=new string[texNames.Count];
                    texNames.CopyTo(texArr);
                    Array.Sort(texArr,StringComparer.OrdinalIgnoreCase);
                    b.AppendLine(Localizer.T("Textury profilu: ")+(texArr.Length==0?"—":string.Join(", ",texArr)));
                    // Souhrn podle toho, co generátor skutečně vytvoří (.dpp = DynaTrax 0.62,
                    // .profile = DynaTrax 0.52). Počítají se jen prvky aktivních LOD/objektů.
                    bool isDpp=raw.Package!=null && !string.IsNullOrEmpty(raw.Package.FilePath) && raw.Package.FilePath.EndsWith(".dpp",StringComparison.OrdinalIgnoreCase);
                    if(isDpp)
                    {
                        b.AppendLine(Localizer.T("Generování podle DynaTrax 0.62: podél koleje U = vzdálenost/uScale, V = vzdálenost/vScale; zapisuje se (U, -V)"));
                        Dictionary<string,DppGroup> gById=new Dictionary<string,DppGroup>(StringComparer.OrdinalIgnoreCase);
                        foreach(DppGroup g in p.Groups)if(!string.IsNullOrEmpty(g.Id))gById[g.Id]=g;
                        HashSet<string> seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        int[] byType=new int[3]; bool wire=false, lzb=false;
                        foreach(DppLod ll in p.Lods)
                        {
                            if(ll.Disabled)continue;
                            foreach(DppLodSubObject so in ll.SubObjects)
                            {
                                if(so.Disabled)continue;
                                foreach(DppLodRef rr in so.Groups)
                                {
                                    DppGroup g;
                                    if(rr.Disabled||!gById.TryGetValue(LastRefPart(rr.GroupId),out g)||g.Disabled)continue;
                                    foreach(DppPrimitive x in g.Primitives)
                                    {
                                        if(x.Disabled||x.SubType<0||x.SubType>2||x.Vertices.Count<(x.SubType==0?2:3))continue;
                                        if(!seen.Add(g.Id+"/"+x.Id))continue;
                                        byType[x.SubType]++;
                                        string sem=((g.Id??"")+" "+(x.Id??"")).ToLowerInvariant();
                                        if(sem.Contains("wire")||sem.Contains("hanger")||sem.Contains("layer_w"))wire=true;
                                        if(sem.Contains("lzb"))lzb=true;
                                    }
                                }
                            }
                        }
                        b.AppendLine(Localizer.T("Vytažené vrstvy (typ 0): ")+byType[0]);
                        b.AppendLine(Localizer.T("Koncové plochy (typ 1): ")+byType[1]);
                        b.AppendLine(Localizer.T("Klony podél koleje (typ 2): ")+byType[2]);
                        if(wire||lzb)
                        {
                            List<string> sp=new List<string>();
                            if(wire)sp.Add(Localizer.T("trolej"));
                            if(lzb)sp.Add("LZB");
                            b.AppendLine(Localizer.T("Zvláštní prvky (generují se): ")+string.Join(", ",sp.ToArray()));
                        }
                    }
                    else
                    {
                        b.AppendLine(Localizer.T("Generování podle DynaTrax 0.52: podél koleje U = vzdálenost/uScale nebo V = vzdálenost/vScale; zapisuje se (U, 1 - V)"));
                        int lines=0,ends=0;
                        foreach(DppGroup g in p.Groups){ if(g.LegacyPoints==null)continue; if(g.LegacyEndShape)ends++; else lines++; }
                        b.AppendLine(Localizer.T("Řádky profile=: ")+lines);
                        b.AppendLine(Localizer.T("Řádky endshape=: ")+ends);
                    }

                    b.AppendLine();
                    b.AppendLine(Localizer.T("Mapování DPP vrstvy → textura → UV/m:"));
                    int shown=0;
                    foreach(DppGroup g in p.Groups)
                    {
                        foreach(DppPrimitive x in g.Primitives)
                        {
                            if(x.Disabled || x.Vertices.Count<2)continue;
                            string mid=LastRefPart(x.MaterialRef);
                            DppMaterial mm;
                            string texture=Localizer.T("<materiál nenalezen>");
                            if(!string.IsNullOrEmpty(mid) && mats.TryGetValue(mid,out mm))
                                texture=string.IsNullOrEmpty(mm.Texture)?Localizer.T("<bez textury>"):mm.Texture;
                            double du=(!float.IsNaN(x.RepeatA)&&x.RepeatA>0.0001f)?1.0/x.RepeatA:0.0;
                            double dv=(!float.IsNaN(x.RepeatB)&&x.RepeatB>0.0001f)?1.0/x.RepeatB:0.0;
                            b.AppendLine(string.Format(CultureInfo.InvariantCulture,"  {0}.{1} → {2} → ({3:0.####}, {4:0.####})",g.Id,x.Id,texture,du,dv)+(x.SubType!=0?" ["+Localizer.T("typ")+" "+x.SubType.ToString(CultureInfo.InvariantCulture)+"]":""));
                            shown++;
                            if(shown>=30){b.AppendLine(Localizer.T("  ... další vrstvy nezobrazeny"));break;}
                        }
                        if(shown>=30)break;
                    }
                }
                catch(Exception ex){b.AppendLine("DPP ERROR: "+ex.Message);}
            }
            DynTrackRecord d=preview.Track;
            if(d!=null)
            {
                b.AppendLine();
                b.AppendLine("WORLD: "+d.WorldName);
                b.AppendLine("UID: "+d.UiD);
                b.AppendLine(Localizer.T("Typ: ")+Localizer.T(d.KindText));
                b.AppendLine("SectionIdx: "+d.SectionIdx);
                if(d.IsConverted)
                {
                    b.AppendLine("Shape: "+d.ShapeFileName);
                    b.AppendLine(Localizer.T("Aktuální profil: ")+d.ProfileText+(string.IsNullOrEmpty(d.CurrentProfileId)?"":" ["+d.CurrentProfileId+"]"));
                    b.AppendLine(Localizer.T("Geometrie pro Rebuild: ")+(string.IsNullOrEmpty(d.GeometrySource)?"—":d.GeometrySource));
                    b.AppendLine(Localizer.T("TDB vazba: ")+(d.TdbValidated?("ano, node "+d.TdbNodeIndex):"nepotvrzená"));
                    if(!string.IsNullOrEmpty(d.ScanError))b.AppendLine("Rebuild ERROR: "+d.ScanError);
                }
                b.AppendLine(Localizer.T("Délka: ")+d.TotalLength.ToString("0.000",CultureInfo.InvariantCulture)+" m");
                b.AppendLine(Localizer.T("Kontrola: ")+Localizer.T(d.ProblemStatusText));
                if(!string.IsNullOrEmpty(d.ProblemText))
                {
                    string[] issues=d.ProblemText.Split(new string[]{" | "},StringSplitOptions.RemoveEmptyEntries);
                    foreach(string issue in issues)b.AppendLine("  "+issue);
                }
                for(int i=0;i<d.Sections.Count;i++)if(d.Sections[i].Active)b.AppendLine("  "+(i+1)+": "+d.Sections[i]);
            }
            infoBox.Text=b.ToString();
        }

        static string LastRefPart(string s)
        {
            if(string.IsNullOrEmpty(s))return "";
            string[] a=s.Split('.');
            return a[a.Length-1];
        }

        List<DynTrackRecord> CheckedTracks(){List<DynTrackRecord> l=new List<DynTrackRecord>();foreach(DynTrackRecord d in tracks)if(string.IsNullOrEmpty(d.ScanError)&&checkedTrackKeys.Contains(ConversionEngine.TrackKey(d)))l.Add(d);return l;}

        string ShapeName(DynTrackRecord d,DppProfile p)
        {
            int tx=0,tz=0;
            if(!TryParseWorldTile(d.WorldName,out tx,out tz))
                throw new InvalidOperationException(Localizer.T("Nelze určit souřadnice WORLD čtverce z názvu: ")+d.WorldName);
            return string.Format(CultureInfo.InvariantCulture,"DTC_w{0:+0;-0;+0}{1:+0;-0;+0}_u{2}.s",tx,tz,d.UiD);
        }

        static bool TryParseWorldTile(string worldName,out int tileX,out int tileZ)
        {
            tileX=0;tileZ=0;
            string n=Path.GetFileNameWithoutExtension(worldName??"");
            Match m=Regex.Match(n,@"^w([+-]\d+)([+-]\d+)$",RegexOptions.IgnoreCase);
            if(!m.Success)return false;
            return int.TryParse(m.Groups[1].Value,NumberStyles.Integer,CultureInfo.InvariantCulture,out tileX)
                && int.TryParse(m.Groups[2].Value,NumberStyles.Integer,CultureInfo.InvariantCulture,out tileZ);
        }

        static bool IsDtcShapeName(string fileName)
        {
            string b=Path.GetFileName((fileName??"").Replace('\\','/'));
            return !string.IsNullOrEmpty(b) && b.StartsWith("DTC_",StringComparison.OrdinalIgnoreCase);
        }

        static bool SameRecord(DynTrackRecord a,DynTrackRecord b)
        {
            if(object.ReferenceEquals(a,b))return true;
            if(a==null||b==null)return false;
            return a.UiD==b.UiD && a.BlockStart==b.BlockStart && string.Equals(a.WorldPath,b.WorldPath,StringComparison.OrdinalIgnoreCase);
        }

        static string ShapeBaseName(string s)
        {
            if(string.IsNullOrWhiteSpace(s))return "";
            try{return Path.GetFileName(s.Trim().Trim('"').Replace('/','\\'));}catch{return s.Trim();}
        }

        bool CheckShapeConflicts(List<DynTrackRecord> selected,DppProfile profile)
        {
            List<string> errors=new List<string>(),warnings=new List<string>();HashSet<string> errorKeys=new HashSet<string>(StringComparer.OrdinalIgnoreCase),warningKeys=new HashSet<string>(StringComparer.OrdinalIgnoreCase);Dictionary<string,List<DynTrackRecord>> targets=new Dictionary<string,List<DynTrackRecord>>(StringComparer.OrdinalIgnoreCase);Dictionary<string,List<DynTrackRecord>> owners=new Dictionary<string,List<DynTrackRecord>>(StringComparer.OrdinalIgnoreCase);
            foreach(DynTrackRecord x in tracks)
            {
                try
                {
                    string target=ShapeName(x,profile);List<DynTrackRecord> tl;if(!targets.TryGetValue(target,out tl)){tl=new List<DynTrackRecord>();targets[target]=tl;}tl.Add(x);
                }
                catch{}
                if(x.IsConverted)
                {
                    string bn=ShapeBaseName(x.ShapeFileName);if(!string.IsNullOrEmpty(bn)){List<DynTrackRecord> ol;if(!owners.TryGetValue(bn,out ol)){ol=new List<DynTrackRecord>();owners[bn]=ol;}ol.Add(x);}
                }
            }
            string shapes=Path.Combine(routeBox.Text.Trim(),"SHAPES");
            foreach(DynTrackRecord d in selected)
            {
                string target;try{target=ShapeName(d,profile);}catch(Exception ex){if(errorKeys.Add("name|"+d.WorldName+"|"+d.UiD))errors.Add(ex.Message);continue;}List<DynTrackRecord> tl;
                if(targets.TryGetValue(target,out tl))
                {
                    bool other=false;foreach(DynTrackRecord x in tl)if(!SameRecord(d,x)){other=true;break;}
                    if(other && errorKeys.Add("target|"+target))errors.Add(string.Format(CultureInfo.InvariantCulture,Localizer.T("Cílový Shape {0} odpovídá více kolejím se stejným UID ve stejném čtverci."),target));
                }
                List<DynTrackRecord> ol;bool ownedByOther=false;
                if(owners.TryGetValue(target,out ol))foreach(DynTrackRecord x in ol)if(!SameRecord(d,x)){ownedByOther=true;break;}
                if(ownedByOther && errorKeys.Add("owner|"+target))errors.Add(string.Format(CultureInfo.InvariantCulture,Localizer.T("Shape {0} už používá jiný TrackObj. Přepsání bylo zablokováno."),target));
                string path=Path.Combine(shapes,target);bool ownCurrent=d.IsConverted && string.Equals(ShapeBaseName(d.ShapeFileName),target,StringComparison.OrdinalIgnoreCase);
                if(File.Exists(path) && !ownCurrent && !ownedByOther && warningKeys.Add(target))warnings.Add(string.Format(CultureInfo.InvariantCulture,Localizer.T("Soubor {0} už existuje v SHAPES, ale žádný načtený TrackObj na něj neodkazuje."),target));
            }
            if(errors.Count>0)
            {
                StringBuilder b=new StringBuilder();b.AppendLine(Localizer.T("Byl zjištěn konflikt UID / názvu Shape. Operace nebyla spuštěna."));b.AppendLine();int max=Math.Min(10,errors.Count);for(int i=0;i<max;i++)b.AppendLine("• "+errors[i]);if(errors.Count>max)b.AppendLine(string.Format(CultureInfo.InvariantCulture,Localizer.T("... a dalších {0} konfliktů."),errors.Count-max));MessageBox.Show(this,b.ToString(),Localizer.T("Konflikt UID / Shape"),MessageBoxButtons.OK,MessageBoxIcon.Error);return false;
            }
            if(warnings.Count>0)
            {
                StringBuilder b=new StringBuilder();b.AppendLine(Localizer.T("Byly nalezeny existující neodkazované Shape soubory. Pokračování je přepíše."));b.AppendLine();int max=Math.Min(8,warnings.Count);for(int i=0;i<max;i++)b.AppendLine("• "+warnings[i]);if(warnings.Count>max)b.AppendLine(string.Format(CultureInfo.InvariantCulture,Localizer.T("... a dalších {0} souborů."),warnings.Count-max));b.AppendLine();b.Append(Localizer.T("Pokračovat?"));if(MessageBox.Show(this,b.ToString(),Localizer.T("Kontrola cílových Shape"),MessageBoxButtons.YesNo,MessageBoxIcon.Warning)!=DialogResult.Yes)return false;
            }
            return true;
        }

        void GenerateOnly(object sender,EventArgs e)
        {
            List<DynTrackRecord> sel=CheckedTracks();if(sel.Count==0){MessageBox.Show(this,Localizer.T("Označ alespoň jednu kolej."));return;}DppProfile p;try{p=SelectedResolved();}catch(Exception ex){MessageBox.Show(this,ex.Message);return;}if(p==null){MessageBox.Show(this,Localizer.T("Vyber profil koleje."));return;}
            if(!CheckShapeConflicts(sel,p))return;
            string shapes=Path.Combine(routeBox.Text.Trim(),"SHAPES");if(!Directory.Exists(shapes))Directory.CreateDirectory(shapes);int ok=0;List<string>warnings=new List<string>();Cursor=Cursors.WaitCursor;
            try{foreach(DynTrackRecord d in sel){string outp=Path.Combine(shapes,ShapeName(d,p));ShapeBuildResult r=ShapeGenerator.Generate(d,p,outp,ffeditBox.Text.Trim(),generateSd.Checked);ok++;warnings.AddRange(r.Warnings);status.Text=string.Format(CultureInfo.InvariantCulture,Localizer.T("Generuji {0}/{1}"),ok,sel.Count);Application.DoEvents();}string summary=string.Format(CultureInfo.InvariantCulture,Localizer.T("Vygenerováno .s: {0}"),ok)+(generateSd.Checked?" + .sd":" (bez .sd)")+"\r\n"+Localizer.T("WORLD nebyl změněn.");if(warnings.Count>0)summary+="\r\n"+string.Format(CultureInfo.InvariantCulture,Localizer.T("Upozornění: {0}"),warnings.Count);MessageBox.Show(this,summary,Localizer.T("Hotovo"),MessageBoxButtons.OK,MessageBoxIcon.Information);}catch(Exception ex){MessageBox.Show(this,ex.Message,Localizer.T("Generování .s"),MessageBoxButtons.OK,MessageBoxIcon.Error);}finally{Cursor=Cursors.Default;}
        }

        void ConvertSelected(object sender,EventArgs e)
        {
            List<DynTrackRecord> sel=CheckedTracks();
            if(sel.Count==0){MessageBox.Show(this,Localizer.T("Označ alespoň jednu kolej."));return;}
            foreach(DynTrackRecord x in sel)if(x.IsConverted){MessageBox.Show(this,Localizer.T("Tlačítko Převést je určeno pro Dyntrack. Pro již převedené TrackObj použij Rebuild / změnit profil."));return;}
            DppProfile p;
            try{p=SelectedResolved();}catch(Exception ex){MessageBox.Show(this,ex.Message);return;}
            if(p==null){MessageBox.Show(this,Localizer.T("Vyber profil koleje."));return;}
            if(!CheckShapeConflicts(sel,p))return;
            if(MessageBox.Show(this,Localizer.T("Program nejprve připraví všechny modely do pracovní složky, vytvoří zálohu a teprve potom nahradí Dyntrack za TrackObj.\r\n\r\nPokračovat?"),Localizer.T("Bezpečný převod"),MessageBoxButtons.YesNo,MessageBoxIcon.Warning)!=DialogResult.Yes)return;

            string route=routeBox.Text.Trim();
            string shapes=Path.Combine(route,"SHAPES");
            Directory.CreateDirectory(shapes);
            string backup=ConversionEngine.CreateBackupFolder(route);
            lastBackup=backup;
            string staged=Path.Combine(backup,"STAGED_SHAPES");
            string oldShapes=Path.Combine(backup,"SHAPES");
            Directory.CreateDirectory(staged);
            Directory.CreateDirectory(oldShapes);
            Dictionary<string,string> names=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            List<string> generated=new List<string>();
            List<string> warns=new List<string>();
            bool shapesCommitted=false;
            try
            {
                Cursor=Cursors.WaitCursor;

                // 1) Nejdřív se vše vygeneruje mimo ROUTE\SHAPES. Pokud profil není bezpečně podporovaný, trať zůstane beze změny.
                foreach(DynTrackRecord d in sel)
                {
                    string name=ShapeName(d,p);
                    string stagePath=Path.Combine(staged,name);
                    ShapeBuildResult r=ShapeGenerator.Generate(d,p,stagePath,ffeditBox.Text.Trim(),generateSd.Checked);
                    names[ConversionEngine.TrackKey(d)]=name;
                    warns.AddRange(r.Warnings);
                }

                // 2) Záloha případných stejně pojmenovaných shape a commit připravených modelů.
                foreach(DynTrackRecord d in sel)
                {
                    string name=names[ConversionEngine.TrackKey(d)];
                    string outp=Path.Combine(shapes,name);
                    string stagePath=Path.Combine(staged,name);
                    string sdName=Path.ChangeExtension(name,".sd");
                    string sdOut=Path.Combine(shapes,sdName);
                    string sdStage=Path.ChangeExtension(stagePath,".sd");
                    if(File.Exists(outp))File.Copy(outp,Path.Combine(oldShapes,name),true);
                    if(File.Exists(sdOut))File.Copy(sdOut,Path.Combine(oldShapes,sdName),true);
                    File.Copy(stagePath,outp,true);
                    if(File.Exists(sdStage)) File.Copy(sdStage,sdOut,true);
                    else if(File.Exists(sdOut)) File.Delete(sdOut); // diagnostika: starý .sd nesmí ovlivnit OR test
                    generated.Add(outp); generated.Add(sdOut);
                }
                shapesCommitted=true;

                File.WriteAllLines(Path.Combine(backup,"GENERATED_SHAPES.txt"),generated.ToArray(),Encoding.UTF8);
                File.WriteAllText(Path.Combine(backup,"INFO.txt"),"ORTS Dynamic Track Converter 1.2\r\nProfile: "+p.Id+" - "+p.Name+"\r\nCount: "+sel.Count+"\r\n",Encoding.UTF8);
                List<string> worldRefs=new List<string>();
                foreach(DynTrackRecord d in sel)
                {
                    string sn=names[ConversionEngine.TrackKey(d)];
                    worldRefs.Add(Path.GetFileName(d.WorldPath)+"  UiD="+d.UiD+"  FileName ( \""+WorldScanner.EscapeStfQuotedString(WorldScanner.MakeWorldShapeReference(route,sn))+"\" )");
                }
                File.WriteAllLines(Path.Combine(backup,"WORLD_REFERENCES.txt"),worldRefs.ToArray(),Encoding.UTF8);

                // 3) WORLD se připraví transakčně a při chybě se automaticky vrátí záloha.
                // Diagnostika jednotlivých Shape zůstává v WARNINGS.txt, ale dokončovací dialog ji nevypisuje.
                List<string> worldWarns=ConversionEngine.ReplaceWorldBlocks(route,sel,names,ffeditBox.Text.Trim(),backup);
                warns.AddRange(worldWarns);
                if(warns.Count>0) File.WriteAllLines(Path.Combine(backup,"WARNINGS.txt"),warns.ToArray(),Encoding.UTF8);
                MessageBox.Show(this,string.Format(CultureInfo.InvariantCulture,Localizer.T("Převedeno kolejí: {0}\r\nWORLD byl po zápisu znovu ověřen.\r\nZáloha: {1}"),sel.Count,backup)+(worldWarns.Count>0?"\r\n\r\n"+string.Join("\r\n",worldWarns.ToArray()):""),Localizer.T("Převod dokončen"),MessageBoxButtons.OK,MessageBoxIcon.Information);
                Scan(null,EventArgs.Empty);
            }
            catch(Exception ex)
            {
                if(shapesCommitted)
                {
                    foreach(string outp in generated)
                    {
                        string old=Path.Combine(oldShapes,Path.GetFileName(outp));
                        try{if(File.Exists(old))File.Copy(old,outp,true);else if(File.Exists(outp))File.Delete(outp);}catch{}
                    }
                }
                MessageBox.Show(this,ex.Message+"\r\n\r\n"+string.Format(CultureInfo.InvariantCulture,Localizer.T("Záloha/pracovní data: {0}"),backup),Localizer.T("Převod zastaven"),MessageBoxButtons.OK,MessageBoxIcon.Error);
            }
            finally{Cursor=Cursors.Default;}
        }


        void ReverseToDyntrack(object sender,EventArgs e)
        {
            List<DynTrackRecord> sel=CheckedTracks();
            if(sel.Count==0){MessageBox.Show(this,Localizer.T("Označ alespoň jednu kolej."));return;}
            foreach(DynTrackRecord d in sel)
            {
                if(!d.IsConverted){MessageBox.Show(this,Localizer.T("Zpětný převod je určen pouze pro již převedené TrackObj."),Localizer.T("Zpět na DynTrack"),MessageBoxButtons.OK,MessageBoxIcon.Information);return;}
                if(!d.TdbValidated){MessageBox.Show(this,string.Format(CultureInfo.InvariantCulture,Localizer.T("UID {0} nemá potvrzenou TDB vazbu. Načti znovu trať a zkontroluj TDB/tsection."),d.UiD),Localizer.T("Zpět na DynTrack"),MessageBoxButtons.OK,MessageBoxIcon.Error);return;}
                int active=0;foreach(DynSection s in d.Sections)if(s.Active)active++;
                if(active==0||active>5){MessageBox.Show(this,string.Format(CultureInfo.InvariantCulture,Localizer.T("UID {0} nemá platnou rekonstruovanou DynTrack geometrii."),d.UiD),Localizer.T("Zpět na DynTrack"),MessageBoxButtons.OK,MessageBoxIcon.Error);return;}
            }
            string question=string.Format(CultureInfo.InvariantCulture,Localizer.T("Vybrané TrackObj budou ve WORLD převedeny zpět na Dyntrack pomocí TDB + route tsection.dat.\r\n\r\nPočet: {0}\r\n\r\nPůvodní .s/.sd soubory zůstanou v SHAPES a nebudou automaticky smazány.\r\nBude vytvořena bezpečnostní záloha WORLD.\r\n\r\nPokračovat?"),sel.Count);
            if(MessageBox.Show(this,question,Localizer.T("Zpět na DynTrack"),MessageBoxButtons.YesNo,MessageBoxIcon.Warning)!=DialogResult.Yes)return;

            string route=routeBox.Text.Trim();
            string backup=ConversionEngine.CreateBackupFolder(route);lastBackup=backup;
            try
            {
                Cursor=Cursors.WaitCursor;
                File.WriteAllText(Path.Combine(backup,"INFO.txt"),"ORTS Dynamic Track Converter 1.2\r\nAction: TrackObj -> Dyntrack\r\nCount: "+sel.Count+"\r\n",Encoding.UTF8);
                List<string> warnings=ConversionEngine.RestoreTrackObjsToDyntrack(route,sel,ffeditBox.Text.Trim(),backup);
                if(warnings.Count>0)File.WriteAllLines(Path.Combine(backup,"WARNINGS.txt"),warnings.ToArray(),Encoding.UTF8);
                string msg=string.Format(CultureInfo.InvariantCulture,Localizer.T("Zpětně převedeno na Dyntrack: {0}\r\nWORLD byl po zápisu ověřen.\r\nZáloha: {1}\r\n\r\nShape soubory byly ponechány v SHAPES."),sel.Count,backup);
                if(warnings.Count>0)msg+="\r\n"+string.Format(CultureInfo.InvariantCulture,Localizer.T("Upozornění: {0}"),warnings.Count);
                MessageBox.Show(this,msg,Localizer.T("Zpětný převod dokončen"),MessageBoxButtons.OK,MessageBoxIcon.Information);
                Scan(null,EventArgs.Empty);
            }
            catch(Exception ex){MessageBox.Show(this,ex.Message,Localizer.T("Zpětný převod zastaven"),MessageBoxButtons.OK,MessageBoxIcon.Error);}
            finally{Cursor=Cursors.Default;}
        }

        void RebuildSelected(object sender,EventArgs e)
        {
            List<DynTrackRecord> sel=CheckedTracks();
            if(sel.Count==0){MessageBox.Show(this,Localizer.T("Označ alespoň jednu již převedenou kolej s platnou TDB/tsection geometrií."));return;}
            foreach(DynTrackRecord d in sel)if(!d.IsConverted){MessageBox.Show(this,Localizer.T("Rebuild je určen pouze pro již převedené TrackObj. Původní Dyntrack převáděj tlačítkem Převést."));return;}
            DppProfile p;try{p=SelectedResolved();}catch(Exception ex){MessageBox.Show(this,ex.Message);return;}
            if(p==null){MessageBox.Show(this,Localizer.T("Vyber nový profil koleje."));return;}
            if(!CheckShapeConflicts(sel,p))return;
            string rebuildQuestion=string.Format(CultureInfo.InvariantCulture,Localizer.T("Rebuild vytvoří nový model z TDB + route tsection.dat s profilem:\r\n\r\n{0} [{1}]\r\n\r\nTDB ani SectionIdx se nemění.\r\n\r\nPokračovat?"),p.Name,p.Id);
            if(MessageBox.Show(this,rebuildQuestion,Localizer.T("Rebuild / změnit profil"),MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;

            string route=routeBox.Text.Trim(), shapes=Path.Combine(route,"SHAPES");Directory.CreateDirectory(shapes);
            string backup=ConversionEngine.CreateBackupFolder(route);lastBackup=backup;
            string staged=Path.Combine(backup,"STAGED_SHAPES"), oldShapes=Path.Combine(backup,"SHAPES");Directory.CreateDirectory(staged);Directory.CreateDirectory(oldShapes);
            Dictionary<string,string> names=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string,string> oldDtcToDelete=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            List<string> generated=new List<string>(), warns=new List<string>();bool shapesCommitted=false;
            try
            {
                Cursor=Cursors.WaitCursor;
                foreach(DynTrackRecord d in sel)
                {
                    if(d.Sections.Count==0 || d.TotalLength<=0.001)throw new InvalidOperationException(string.Format(CultureInfo.InvariantCulture,Localizer.T("UID {0} nemá rekonstruovanou geometrii. Načti znovu trať a zkontroluj TDB/tsection."),d.UiD));
                    string name=ShapeName(d,p), stagePath=Path.Combine(staged,name);
                    string currentBase=Path.GetFileName((d.ShapeFileName??"").Replace('\\','/'));
                    if(IsDtcShapeName(currentBase) && !string.Equals(currentBase,name,StringComparison.OrdinalIgnoreCase))
                        oldDtcToDelete[ConversionEngine.TrackKey(d)]=currentBase;
                    ShapeBuildResult r=ShapeGenerator.Generate(d,p,stagePath,ffeditBox.Text.Trim(),generateSd.Checked);
                    names[ConversionEngine.TrackKey(d)]=name;warns.AddRange(r.Warnings);
                }
                foreach(DynTrackRecord d in sel)
                {
                    string name=names[ConversionEngine.TrackKey(d)], outp=Path.Combine(shapes,name), stagePath=Path.Combine(staged,name);
                    string sdName=Path.ChangeExtension(name,".sd"), sdOut=Path.Combine(shapes,sdName), sdStage=Path.ChangeExtension(stagePath,".sd");
                    string oldDtcName;
                    if(oldDtcToDelete.TryGetValue(ConversionEngine.TrackKey(d),out oldDtcName))
                    {
                        string oldDtcPath=Path.Combine(shapes,oldDtcName);
                        string oldDtcSd=Path.ChangeExtension(oldDtcPath,".sd");
                        if(File.Exists(oldDtcPath))File.Copy(oldDtcPath,Path.Combine(oldShapes,oldDtcName),true);
                        if(File.Exists(oldDtcSd))File.Copy(oldDtcSd,Path.Combine(oldShapes,Path.GetFileName(oldDtcSd)),true);
                    }
                    if(File.Exists(outp))File.Copy(outp,Path.Combine(oldShapes,name),true);
                    if(File.Exists(sdOut))File.Copy(sdOut,Path.Combine(oldShapes,sdName),true);
                    File.Copy(stagePath,outp,true);if(File.Exists(sdStage))File.Copy(sdStage,sdOut,true);else if(File.Exists(sdOut))File.Delete(sdOut);
                    generated.Add(outp);generated.Add(sdOut);
                }
                shapesCommitted=true;
                File.WriteAllLines(Path.Combine(backup,"GENERATED_SHAPES.txt"),generated.ToArray(),Encoding.UTF8);
                File.WriteAllText(Path.Combine(backup,"INFO.txt"),"ORTS Dynamic Track Converter 1.2\r\nAction: Rebuild independent of backup\r\nGeometry: TDB + route tsection.dat\r\nNew profile: "+p.Id+" - "+p.Name+"\r\nCount: "+sel.Count+"\r\n",Encoding.UTF8);
                warns.AddRange(ConversionEngine.RebuildTrackObjReferences(route,sel,names,ffeditBox.Text.Trim(),backup));
                foreach(DynTrackRecord d in sel)
                {
                    string oldDtcName;
                    if(!oldDtcToDelete.TryGetValue(ConversionEngine.TrackKey(d),out oldDtcName))continue;
                    string oldDtcPath=Path.Combine(shapes,oldDtcName);
                    string oldDtcSd=Path.ChangeExtension(oldDtcPath,".sd");
                    try{if(File.Exists(oldDtcPath))File.Delete(oldDtcPath);}catch(Exception ex){warns.Add(Localizer.T("Starý DTC shape nebyl odstraněn: ")+oldDtcName+" - "+ex.Message);}
                    try{if(File.Exists(oldDtcSd))File.Delete(oldDtcSd);}catch(Exception ex){warns.Add(Localizer.T("Starý DTC .sd nebyl odstraněn: ")+Path.GetFileName(oldDtcSd)+" - "+ex.Message);}
                }
                if(warns.Count>0)File.WriteAllLines(Path.Combine(backup,"WARNINGS.txt"),warns.ToArray(),Encoding.UTF8);
                string rebuildSummary=string.Format(CultureInfo.InvariantCulture,Localizer.T("Rebuild dokončen: {0} kolejí.\r\nNový profil: {1}\r\nZáloha: {2}"),sel.Count,p.Name,backup);
                if(warns.Count>0) rebuildSummary+="\r\n"+string.Format(CultureInfo.InvariantCulture,Localizer.T("Upozornění: {0}"),warns.Count);
                MessageBox.Show(this,rebuildSummary,Localizer.T("Rebuild dokončen"),MessageBoxButtons.OK,MessageBoxIcon.Information);
                Scan(null,EventArgs.Empty);
            }
            catch(Exception ex)
            {
                if(shapesCommitted)foreach(string outp in generated){string old=Path.Combine(oldShapes,Path.GetFileName(outp));try{if(File.Exists(old))File.Copy(old,outp,true);else if(File.Exists(outp))File.Delete(outp);}catch{}}
                MessageBox.Show(this,ex.Message+"\r\n\r\n"+string.Format(CultureInfo.InvariantCulture,Localizer.T("Pracovní/záložní data: {0}"),backup),Localizer.T("Rebuild zastaven"),MessageBoxButtons.OK,MessageBoxIcon.Error);
            }
            finally{Cursor=Cursors.Default;}
        }

        void RestoreLast(object sender,EventArgs e)
        {
            string route=routeBox.Text.Trim();string b=lastBackup;if(string.IsNullOrEmpty(b)||!Directory.Exists(b)){string root=Path.Combine(route,"DynTrackConverter_Backup");if(Directory.Exists(root)){string[] dirs=Directory.GetDirectories(root);Array.Sort(dirs,StringComparer.OrdinalIgnoreCase);if(dirs.Length>0)b=dirs[dirs.Length-1];}}
            if(string.IsNullOrEmpty(b)||!Directory.Exists(b)){MessageBox.Show(this,Localizer.T("Nebyla nalezena záloha."));return;}if(MessageBox.Show(this,string.Format(CultureInfo.InvariantCulture,Localizer.T("Obnovit WORLD z:\r\n{0} ?"),b),Localizer.T("Obnova"),MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
            try
            {
                int n=ConversionEngine.RestoreBackup(route,b);
                string oldShapes=Path.Combine(b,"SHAPES");
                string generatedList=Path.Combine(b,"GENERATED_SHAPES.txt");
                if(File.Exists(generatedList))
                {
                    foreach(string gpath in File.ReadAllLines(generatedList,Encoding.UTF8))
                    {
                        if(string.IsNullOrWhiteSpace(gpath))continue;
                        string old=Path.Combine(oldShapes,Path.GetFileName(gpath));
                        try{if(!File.Exists(old)&&File.Exists(gpath))File.Delete(gpath);}catch{}
                    }
                }
                if(Directory.Exists(oldShapes))
                {
                    string dest=Path.Combine(route,"SHAPES");
                    foreach(string f in Directory.GetFiles(oldShapes,"*.s"))File.Copy(f,Path.Combine(dest,Path.GetFileName(f)),true);
                    foreach(string f in Directory.GetFiles(oldShapes,"*.sd"))File.Copy(f,Path.Combine(dest,Path.GetFileName(f)),true);
                }
                MessageBox.Show(this,string.Format(CultureInfo.InvariantCulture,Localizer.T("Obnoveno WORLD souborů: {0}\r\nShape/.sd byly vráceny do stavu před převodem."),n));
                Scan(null,EventArgs.Empty);
            }
            catch(Exception ex){MessageBox.Show(this,ex.Message,"Obnova",MessageBoxButtons.OK,MessageBoxIcon.Error);}
        }
    }
}
