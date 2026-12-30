using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.Linq;

namespace Guardian
{
    internal sealed class Dashboard : Form
    {
        readonly Engine engine;
        readonly ActionButton[] tabs=new ActionButton[3],looks=new ActionButton[3];
        readonly ActionButton[] marks=new ActionButton[Marks.Names.Length];
        readonly ActionButton pause,check,manual,primary,copy,quick;
        readonly Toggle chat,vpn,backup;
        readonly ListBox log;
        readonly ToolTip tip=new ToolTip();
        readonly Timer clock=new Timer { Interval=1000 };
        int page,currentMark=-1;
        string topEntry="";
        bool syncing;
        Icon brand;
        DateTime nextThemeCheck;
        [DllImport("kernel32.dll")] static extern ulong GetTickCount64();
        [DllImport("user32.dll")] static extern bool ChangeWindowMessageFilterEx(IntPtr window,uint msg,uint action,IntPtr data);
        internal Dashboard(Engine model,float previewZoom=0f)
        {
            engine=model;
            using(var g=Graphics.FromHwnd(IntPtr.Zero)) {
                var area=Screen.FromPoint(Cursor.Position).WorkingArea;
                float fit=Math.Min((area.Height-10)/552f,(area.Width-10)/488f);
                Design.Zoom=previewZoom>0?previewZoom:Math.Max(.85f,Math.Min(fit,Math.Min(2.5f,g.DpiX/96f)));
            }
            Theme.Apply(Theme.Resolve(engine.Options.Look));
            AutoScaleMode=AutoScaleMode.None; Font=Design.FontOf(14);
            Text=Brand.Title; AccessibleName=Brand.Title;
            StartPosition=FormStartPosition.CenterScreen;
            FormBorderStyle=FormBorderStyle.None; MaximizeBox=false;
            ClientSize=new Size(Design.U(488),Design.U(552));
            BackColor=Theme.Paper; ForeColor=Theme.Ink; DoubleBuffered=true;
            quick=ButtonAt("Оформление",366,19,32,32,()=>SetLook(Theme.Dark?Appearance.Light:Appearance.Dark),ButtonKind.Icon);
            var minimize=ButtonAt("Свернуть",404,19,32,32,()=>WindowState=FormWindowState.Minimized,ButtonKind.Icon,Glyph.Minimize);
            var close=ButtonAt("Скрыть в трей",441,19,32,32,Close,ButtonKind.Icon,Glyph.Close);
            tip.OwnerDraw=true;
            tip.Draw+=(o,e)=>{
                using(var b=new SolidBrush(Theme.Field)) e.Graphics.FillRectangle(b,e.Bounds);
                using(var pen=new Pen(Theme.Edge)) e.Graphics.DrawRectangle(pen,0,0,e.Bounds.Width-1,e.Bounds.Height-1);
                TextRenderer.DrawText(e.Graphics,e.ToolTipText,e.Font,e.Bounds,Theme.Ink,Design.Single|TextFormatFlags.HorizontalCenter);
            };
            tip.SetToolTip(minimize,"Свернуть"); tip.SetToolTip(close,"Скрыть в трей");
            string[] names={"Обзор","Журнал","Настройки"};
            int[] xs={15,114,219},ws={92,99,121};
            Glyph[] icons={Glyph.Activity,Glyph.History,Glyph.Settings};
            for(int i=0;i<3;i++) {
                int index=i;
                tabs[i]=ButtonAt(names[i],xs[i],65,ws[i],44,()=>SelectPage(index),ButtonKind.Tab,icons[i]);
            }
            pause=ButtonAt("Пауза на 30 мин",24,494,164,37,()=>engine.Pause(engine.Options.Paused?0:30),ButtonKind.Outline,Glyph.Pause);
            check=ButtonAt("Проверить сейчас",285,494,179,37,()=>{engine.CheckSoon();engine.Tick();RefreshState();},ButtonKind.Primary,Glyph.Refresh);
            if(Wire.HasBackup) {
                manual=ButtonAt("Сменить VPN",327,328,137,32,SwitchNow,ButtonKind.Outline,Glyph.Switch);
                manual.Small=true;
                primary=ButtonAt(Wire.Label(engine.Options.Primary),321,368,143,33,ChangePrimary,ButtonKind.Picker,Glyph.Chevron);
                primary.Small=true;
            }
            string[] labels={"Система","Светлая","Тёмная"};
            Glyph[] symbols={Glyph.Screen,Glyph.Sun,Glyph.Moon};
            for(int i=0;i<3;i++) {
                int n=i;
                looks[i]=ButtonAt(labels[i],190+i*91,129,90,31,()=>SetLook((Appearance)n),ButtonKind.Choice,symbols[i]);
                looks[i].AccessibleName=Theme.Names[i]; tip.SetToolTip(looks[i],Theme.Names[i]);
            }
            int rowHeight=SettingsRowHeight;
            int firstToggle=180+(rowHeight-26)/2;
            chat=MakeToggle("Запускать ChatGPT от администратора",firstToggle,on=>engine.Options.ChatAuto=on);
            if(Wire.Enabled) {
                vpn=MakeToggle("Восстанавливать VPN",firstToggle+rowHeight,on=>engine.Options.VpnAuto=on);
                if(Wire.HasBackup) backup=MakeToggle("Переключать профиль",firstToggle+2*rowHeight,on=>engine.Options.Failover=on);
                else tip.SetToolTip(vpn,Wire.Label(Wire.First));
            }
            for(int i=0;i<marks.Length;i++) {
                int index=i;
                var button=ButtonAt(Marks.Names[i],280+48*i,423,40,40,()=>{engine.ChooseMark(index);RefreshState();},ButtonKind.Mark);
                button.Mark=i; tip.SetToolTip(button,Marks.Names[i]); marks[i]=button;
            }
            log=new ListBox { Bounds=Design.R(22,172,444,290),BorderStyle=BorderStyle.None,
                BackColor=Theme.Paper,ForeColor=Theme.Ink,Font=Design.FontOf(13.5f),
                DrawMode=DrawMode.OwnerDrawFixed,ItemHeight=Design.U(57),IntegralHeight=false,
                TabStop=true,AccessibleName="Журнал дежурства" };
            log.HandleCreated+=(o,e)=>Theme.Scrollbar(log);
            log.DrawItem+=DrawEntry;
            Controls.Add(log);
            copy=ButtonAt("Скопировать",332,125,132,32,CopyLog,ButtonKind.Outline,Glyph.Copy);
            copy.Small=true;
            ApplyTheme();
            SelectPage(0);
            clock.Tick+=(o,e)=>{ if(Visible && WindowState!=FormWindowState.Minimized) RefreshState(); };
            VisibleChanged+=UpdateClock;
            Resize+=UpdateClock;
        }
        internal bool RefreshTimerEnabled { get { return clock.Enabled; } }
        void UpdateClock(object sender,EventArgs e)
        {
            if(Disposing || IsDisposed) return;
            bool active=Visible && WindowState!=FormWindowState.Minimized;
            if(clock.Enabled==active) return;
            clock.Enabled=active;
            if(active) RefreshState();
        }
        void CopyLog()
        {
            try {
                if(engine.Log.Lines.Count>0) Clipboard.SetText(String.Join(Environment.NewLine,engine.Log.Lines));
                copy.Text="Скопировано"; copy.Symbol=Glyph.Check;
            } catch(ExternalException) { copy.Text="Повторить"; }
        }
        void DrawEntry(object sender,DrawItemEventArgs e)
        {
            if(e.Index<0 || e.Index>=log.Items.Count) return;
            string item=log.Items[e.Index].ToString();
            var b=e.Bounds;var g=e.Graphics;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            bool selected=(e.State&DrawItemState.Selected)!=0;
            using(var brush=new SolidBrush(Theme.Paper)) g.FillRectangle(brush,b);
            if(selected) Design.Round(g,Rectangle.Inflate(b,0,-1),Theme.Hover,Design.U(7));
            string stamp=item.Substring(0,Math.Min(15,item.Length)).Trim();
            string message=item.Length>15?item.Substring(15).Trim():item;
            var date=stamp.Length>=5?stamp.Substring(0,5):"";
            var time=stamp.Length>=15?stamp.Substring(7,8):stamp;
            int x=b.Left+Design.U(4),y=b.Top;
            using(var f=Design.FontOf(12.5f)) {
                TextRenderer.DrawText(g,time,f,new Rectangle(x,y+Design.U(9),Design.U(68),Design.U(19)),Theme.Ink,Design.Single);
                TextRenderer.DrawText(g,date,f,new Rectangle(x,y+Design.U(28),Design.U(68),Design.U(18)),Theme.Quiet,Design.Single);
            }
            var row=new Rectangle(x+Design.U(89),y+Design.U(6),b.Width-Design.U(103),Design.U(45));
            bool alert=message.StartsWith("Сбой") || message.StartsWith("Ошибка") || message.Contains("не удалось") || message.Contains("нет интернета");
            Color dot=alert?Theme.Warning:message.Contains("работает") || message.Contains("доступен") || message.Contains("на пост")?Theme.Good:Theme.Quiet;
            int cx=x+Design.U(73),cy=y+b.Height/2,r=Design.U(3);
            using(var pen=new Pen(Theme.Edge)) {
                if(e.Index>0) g.DrawLine(pen,cx,y,cx,cy-Design.U(7));
                if(e.Index+1<log.Items.Count) g.DrawLine(pen,cx,cy+Design.U(7),cx,b.Bottom);
            }
            using(var brush=new SolidBrush(dot)) g.FillEllipse(brush,cx-r,cy-r,2*r,2*r);
            TextRenderer.DrawText(g,message,log.Font,row,alert?Theme.Warning:Theme.Ink,TextFormatFlags.NoPrefix|
                TextFormatFlags.NoPadding|TextFormatFlags.WordBreak|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
        }
        ActionButton ButtonAt(string label,int x,int y,int w,int h,Action action,ButtonKind kind,Glyph glyph=Glyph.None)
        {
            var button=new ActionButton(label,Design.R(x,y,w,h),action){Kind=kind,Symbol=glyph,BackColor=Theme.Paper};
            Controls.Add(button); return button;
        }
        Toggle MakeToggle(string name,int y,Action<bool> apply)
        {
            var control=new Toggle(name,425,y,on=>{
                if(syncing) return;
                apply(on); engine.Configure(name+(on?" включено":" выключено")); RefreshState();
            });
            Controls.Add(control); return control;
        }
        internal void SelectPage(int n)
        {
            page=n;
            for(int i=0;i<3;i++) {
                tabs[i].Selected=n==i;
                tabs[i].AccessibleDescription=n==i?"Текущая вкладка":"";
                tabs[i].Invalidate(); looks[i].Visible=n==2;
            }
            chat.Visible=n==2;
            if(vpn!=null) vpn.Visible=n==2;
            if(backup!=null) backup.Visible=primary.Visible=n==2;
            foreach(var button in marks) button.Visible=n==2;
            if(manual!=null) manual.Visible=n==0;
            log.Visible=copy.Visible=n==1;
            copy.Text="Скопировать"; copy.Symbol=Glyph.Copy;
            RefreshState();
        }
        internal void SetLook(Appearance value)
        {
            engine.ChooseAppearance(value);
            ApplyTheme();
        }
        internal void SyncTheme()
        {
            if(engine.Options.Look!=Appearance.System) return;
            if(Theme.Resolve(Appearance.System)==Theme.Dark) return;
            ApplyTheme();
        }
        void ApplyTheme()
        {
            Theme.Apply(Theme.Resolve(engine.Options.Look));
            BackColor=Theme.Paper; ForeColor=Theme.Ink;
            foreach(Control child in Controls) {
                child.ForeColor=Theme.Ink; child.BackColor=Theme.Paper;
            }
            if(IsHandleCreated) Theme.Window(Handle);
            Theme.Scrollbar(log);
            quick.Symbol=Theme.Dark?Glyph.Sun:Glyph.Moon;
            quick.AccessibleName=Theme.Dark?"Включить светлую тему":"Включить тёмную тему";
            tip.SetToolTip(quick,quick.AccessibleName);
            for(int i=0;i<looks.Length;i++) {
                looks[i].Selected=i==(int)engine.Options.Look;
                looks[i].AccessibleDescription=looks[i].Selected?"Выбрано":"";
                looks[i].BackColor=Theme.Field;
            }
            nextThemeCheck=DateTime.UtcNow.AddSeconds(3);
            Invalidate(true);
        }
        void ChangePrimary()
        {
            var popup=new ContextMenuStrip();
            foreach(var value in new[]{Wire.First,Wire.Second}) {
                string choice=value;
                var entry=new ToolStripMenuItem((choice==engine.Options.Primary?"✓   ":"      ")+Wire.Label(choice));
                entry.Click+=(o,e)=>{
                    engine.Options.SecondFirst=choice==Wire.Second;
                    engine.Configure("Основной профиль · "+Wire.Label(engine.Options.Primary)); RefreshState();
                };
                popup.Items.Add(entry);
            }
            Theme.Menu(popup);
            popup.Closed+=(o,e)=>popup.Dispose();
            popup.Show(primary,new Point(0,primary.Height));
        }
        void SwitchNow()
        {
            if(!Wire.HasBackup || engine.VpnBusy || engine.Vpn==null) return;
            var s=engine.Vpn;
            string target=s.Connected?Wire.Other(s.Profile):engine.Options.Primary;
            using(var prompt=new SwitchPrompt(Wire.Label(target)))
                if(prompt.ShowDialog(this)==DialogResult.Yes) engine.Manual(target);
        }
        internal void RefreshState()
        {
            if(DateTime.UtcNow>=nextThemeCheck) { nextThemeCheck=DateTime.UtcNow.AddSeconds(3); SyncTheme(); }
            var o=engine.Options;
            if(currentMark!=o.Mark) {
                currentMark=o.Mark;
                var old=brand;
                brand=Marks.IconFor(o.Mark,48,null); Icon=brand;
                if(old!=null) old.Dispose();
                foreach(var button in marks) {button.Selected=button.Mark==o.Mark;button.Invalidate();}
            }
            syncing=true;
            chat.Checked=o.ChatAuto;
            if(vpn!=null) { vpn.Checked=o.VpnAuto; vpn.Enabled=!engine.Switching; }
            if(backup!=null) {
                backup.Checked=o.Failover;
                backup.Enabled=o.VpnAuto && !engine.Switching;
                primary.Enabled=!engine.Switching;
                primary.Text=Wire.Label(o.Primary);
                tip.SetToolTip(primary,Wire.Label(o.Primary)+" · нажмите, чтобы изменить приоритет");
            }
            syncing=false;
            pause.Text=o.Paused?"Возобновить":"Пауза на 30 мин";
            pause.Symbol=o.Paused?Glyph.Resume:Glyph.Pause;
            pause.Enabled=!engine.Switching;
            check.Enabled=!engine.ChatBusy && !engine.VpnBusy;
            check.Text=check.Enabled?"Проверить сейчас":engine.BusySeconds<1?"Проверяем…":
                engine.BusyLabel+" · "+engine.BusySeconds+" с";
            var s=engine.Vpn;
            if(Wire.Enabled) {
                var current=s!=null && !String.IsNullOrEmpty(s.Profile)?Wire.Label(s.Profile):Wire.Label(o.Primary);
                tip.SetToolTip(tabs[0],current);
                if(manual!=null) {
                    manual.Enabled=!engine.VpnBusy && s!=null && s.Known && s.SafeConfig && s.Link && (s.Managed || String.IsNullOrEmpty(s.Profile));
                    manual.Text=engine.Switching?"Подключаем…":s!=null && s.Known && !s.Connected ? "Подключить" : "Сменить VPN";
                    tip.SetToolTip(manual,current+" · переключение временно прерывает VPN");
                }
            }
            if(page==1) {
                string head=engine.Log.Lines.FirstOrDefault();
                if(topEntry!=head || log.Items.Count!=engine.Log.Lines.Count) {
                    topEntry=head; log.BeginUpdate(); log.Items.Clear(); log.Items.AddRange(engine.Log.Lines.ToArray());
                    log.TopIndex=0; log.EndUpdate(); copy.Text="Скопировать";copy.Symbol=Glyph.Copy;
                }
            }
            Invalidate();
        }
        internal void Present()
        {
            SyncTheme(); RefreshState();
            if(!Visible) Show();
            if(WindowState==FormWindowState.Minimized) WindowState=FormWindowState.Normal;
            Activate(); BringToFront();
        }
        internal static string Duration(TimeSpan span)
        {
            if(span.TotalMinutes<1) return "меньше минуты";
            return (span.Days>0?span.Days+" д ":"")+(span.TotalHours>=1?span.Hours+" ч ":"")+span.Minutes+" мин";
        }
        protected override CreateParams CreateParams
        {
            get {
                var p=base.CreateParams;
                p.ClassStyle|=0x00020000; // Drop shadow for the custom caption.
                return p;
            }
        }
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.Window(Handle);
            if(Program.ShowMessage!=0) ChangeWindowMessageFilterEx(Handle,Program.ShowMessage,1,IntPtr.Zero);
        }
        protected override void WndProc(ref Message m)
        {
            if(Program.ShowMessage!=0 && m.Msg==Program.ShowMessage) { BeginInvoke(new Action(Present)); return; }
            base.WndProc(ref m);
            if(m.Msg==0x84 && m.Result==(IntPtr)1) {
                // Keep native dragging on the non-interactive part of the header.
                long p=m.LParam.ToInt64();
                Point pt=PointToClient(new Point(unchecked((short)p),unchecked((short)(p>>16))));
                if(pt.Y<Design.U(64) && GetChildAtPoint(pt)==null) m.Result=(IntPtr)2;
            }
            if(m.Msg==0x1a && !IsDisposed && IsHandleCreated && quick!=null) nextThemeCheck=DateTime.MinValue;
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys key)
        {
            if(key==(Keys.Control|Keys.Tab) || key==(Keys.Control|Keys.Shift|Keys.Tab)) {
                SelectPage((page+(((key&Keys.Shift)!=0)?2:1))%3); tabs[page].Focus(); return true;
            }
            if(key==Keys.Escape){Hide();return true;}
            return base.ProcessCmdKey(ref msg,key);
        }
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if(e.CloseReason==CloseReason.UserClosing && !engine.Closing) { e.Cancel=true; Hide(); return; }
            base.OnFormClosing(e);
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing) { clock.Dispose(); tip.Dispose(); if(brand!=null) brand.Dispose(); }
            base.Dispose(disposing);
        }
        static void Line(Graphics g,string text,int x,int y,int w,int h,float size,Color color,bool strong=false,bool right=false)
        { Design.Text(g,text,x,y,w,h,size,color,strong,right); }
        static void Heading(Graphics g,string text,Glyph symbol,int y)
        {
            Design.Icon(g,symbol,24,y+2,21,Theme.Ink);
            Line(g,text,58,y,223,25,15.5f,Theme.Title,true);
        }
        static void StateLabel(Graphics g,string text,int y,Color color)
        {
            int width;
            using(var f=Design.FontOf(13.5f,true)) width=(int)Math.Ceiling(Design.WidthOf(g,text,f)/Design.Zoom)+2;
            width=Math.Min(width,163);
            Line(g,text,464-width,y,width,25,13.5f,Theme.Ink,true,true);
            Design.Dot(g,451-width,y+9,7,color);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            var o=engine.Options;var a=engine.App;var s=engine.Vpn;
            bool waiting=a==null || (Wire.Enabled && (s==null || engine.Rechecking));
            bool healthy=!waiting && a.Alive && !a.Unknown && a.Admin && a.Packaged &&
                (!Wire.Enabled || (s.Known && s.Connected && s.OpenAi && s.Locked && s.SafeConfig && s.Managed));
            bool verifying=healthy && Wire.Enabled && engine.VpnBusy && engine.BusySeconds>=1 && !engine.Switching;
            bool partial=!o.ChatAuto || (Wire.Enabled && !o.VpnAuto);
            string caption=o.Paused?Brand.Paused+" до "+o.PauseUntil.ToLocalTime().ToString("HH:mm"):engine.Switching?"Смена VPN":
                engine.Updating?"Обновление ChatGPT":engine.Rechecking?"Уточняю статус VPN":waiting || verifying?"Проверяем":!healthy?"Требуется внимание":partial?"Часть функций отключена":Brand.Healthy;
            Color color=o.Paused || partial || engine.Switching?Theme.Warning:waiting||engine.Updating||verifying?Theme.Accent:healthy?Theme.Good:Theme.Warning;
            Marks.Draw(g,Design.U(22),Design.U(17),Design.U(39),o.Mark,null);
            Line(g,Brand.Title,72,12,280,26,18,Theme.Title,true);
            Design.Dot(g,73,45,7,color);
            DateTime stamp=!Wire.Enabled || engine.ChatAt<engine.VpnAt?engine.ChatAt:engine.VpnAt;
            string suffix=stamp.Year>1 && (!Wire.Enabled || (s!=null && s.Known && !verifying))?"   ·   Проверено в "+stamp.ToString("HH:mm:ss"):"";
            using(var f=Design.FontOf(12.6f))
                if(Design.WidthOf(g,caption+suffix,f)>Design.U(275) && stamp.Year>1) suffix="   ·   "+stamp.ToString("HH:mm:ss");
            Line(g,caption+suffix,87,37,275,21,12.6f,Theme.Muted);
            Design.Rule(g,0,109,488);
            if(page==0) Overview(g);
            else if(page==1) Line(g,"События",24,127,245,28,16,Theme.Title,true);
            else SettingsPage(g);
            Design.Rule(g,0,474,488);
            Design.Round(g,ClientRectangle,Color.Transparent,Design.U(8),Theme.Edge);
        }
        void Overview(Graphics g)
        {
            var o=engine.Options;var a=engine.App;var s=engine.Vpn;
            Heading(g,"ChatGPT / Codex",Glyph.Terminal,128);
            string detail=a==null?"Проверяем процесс":a.Description;
            if(!o.ChatAuto) detail="Автозапуск выключен";
            else if(engine.Store.Installing) detail="Ждём завершения установки в Windows";
            else if(engine.Updating && !o.Paused) detail="Ждём запуска ChatGPT ещё "+Math.Max(0,(int)Math.Ceiling((engine.Store.ReadyAt-DateTime.UtcNow).TotalSeconds))+" с";
            else if(engine.ChatNote!="") detail=engine.ChatNote;
            Line(g,detail,58,155,406,21,13.4f,Theme.Muted);
            bool up=a!=null && a.Alive && !a.Unknown;
            string state=engine.Updating?(engine.Store.Installing?"Установка":"Ожидание"):a==null?"Проверка":a.Unknown?"Нет данных":up?"Работает":"Нет процесса";
            StateLabel(g,state,128,engine.Updating || a==null?Theme.Accent:up && a.Admin && a.Packaged?Theme.Good:Theme.Warning);
            Line(g,engine.Updating?"По журналу Windows":up && a.Started.Year>1?"В работе  "+Duration(DateTime.Now-a.Started):"Проверка каждые 30 с",58,181,230,24,13.4f,Theme.Muted);
            Line(g,"Восстановлений  "+engine.Recoveries,285,181,179,24,13.4f,Theme.Muted,false,true);
            Design.Rule(g,24,222,464);

            if(Wire.Enabled) {
                Heading(g,"WireSock VPN",Glyph.Globe,241);
                bool connected=s!=null && s.Connected && s.Internet && s.Known && s.SafeConfig && s.Locked && s.Managed;
                bool slow=engine.VpnBusy && !engine.Switching && engine.BusySeconds>=1;
                string vpnState=engine.Switching?"Смена VPN":slow || s==null || engine.NetworkSettling?"Проверка":engine.RetryVpn?"Ждём ответ":
                    s.TimedOut || s.Source=="error"?"Нет данных":!s.ServiceUp?"Нет службы":!s.Link?"Нет сети":
                    !s.Known?"Нет данных":s.Transitional?"В процессе":!s.Connected?"Отключён":!Wire.CanProbe(s)?s.Country:!s.Internet?"Нет интернета":s.Country;
                StateLabel(g,vpnState,241,engine.Switching || slow || engine.RetryVpn || engine.NetworkSettling || s==null?Theme.Accent:connected?Theme.Good:Theme.Warning);
                string hint=!o.VpnAuto?"Восстановление выключено":engine.VpnNote!=""?engine.VpnNote:s==null?"Проверяем соединение":
                    (s.Locked?"Kill Switch включён":"Блокировка не подтверждена")+(Wire.HasBackup && s.Managed?"  ·  "+(s.Profile==o.Primary?"Основной профиль":"Резервный профиль"):"");
                if(slow) hint=engine.CheckingWeb?"WireSock ответил · проверяю доступ к сайтам":"Жду ответа WireSock · "+engine.BusySeconds+" с";
                else if(!engine.Switching && s!=null && s.TimedOut) {
                    hint=engine.RetryVpn?"WireSock задержал ответ · повторяю проверку":s.Notice;
                    if(!engine.RetryVpn && engine.LastVpnConfirmed.Year>1)
                        hint+=" · был ответ в "+engine.LastVpnConfirmed.ToString("HH:mm:ss");
                }
                Line(g,hint,58,268,406,21,13.4f,Theme.Muted);
                Line(g,"Доступ к ChatGPT",58,295,203,24,13.4f,Theme.Muted);
                bool checking=s==null || slow;
                Line(g,checking?"Проверка":!Wire.CanProbe(s)?"Не проверялся":s.OpenAi?"Доступен":s.ChatCode>0?"Ответ HTTP "+s.ChatCode:"Нет ответа",266,295,198,24,13.4f,checking || !Wire.CanProbe(s)?Theme.Muted:s.OpenAi?Theme.Positive:Theme.Warning,false,true);
                if(Wire.HasBackup)
                    Line(g,o.Failover?"Резервный VPN  ·  "+Wire.Label(Wire.Other(o.Primary)):"Автосмена отключена",58,330,260,26,13.4f,Theme.Muted);
                else Line(g,"Профиль  ·  "+Wire.Label(Wire.First),58,330,406,26,13.4f,Theme.Muted);
            } else {
                Heading(g,"Обновления Codex",Glyph.History,241);
                Line(g,"Microsoft Store",58,268,406,21,13.4f,Theme.Muted);
                Line(g,"Проверка запуска",58,295,202,24,13.4f,Theme.Muted);
                Line(g,engine.Store.Unavailable?"Журнал недоступен":"Через минуту",260,295,204,24,13.4f,engine.Store.Unavailable?Theme.Warning:Theme.Ink,false,true);
                Line(g,engine.Store.Unavailable?"Ждём 2 минуты после закрытия":"Локальная проверка по журналу Windows",58,330,406,26,13.4f,Theme.Muted);
            }
            Design.Rule(g,24,378,464);

            Heading(g,"Компьютер",Glyph.Screen,396);
            string source="От сети";
            if(!engine.IsPreview) {
                var power=SystemInformation.PowerStatus;
                source=power.PowerLineStatus==PowerLineStatus.Online?"От сети":power.PowerLineStatus==PowerLineStatus.Offline?"От батареи":"Питание";
                if(power.BatteryLifePercent>=0 && power.BatteryLifePercent<=1) source+="  ·  "+Math.Round(power.BatteryLifePercent*100)+"%";
            }
            Line(g,source,255,396,209,25,13.4f,Theme.Ink,false,true);
            Line(g,"С последней загрузки",58,425,225,24,13.4f,Theme.Muted);
            Line(g,engine.IsPreview?"5 ч 12 мин":Duration(TimeSpan.FromMilliseconds(GetTickCount64())),282,425,182,24,13.4f,Theme.Muted,false,true);
        }
        static int SettingsRowHeight { get { return Wire.HasBackup?58:Wire.Enabled?77:96; } }
        void SettingsPage(Graphics g)
        {
            var o=engine.Options;
            Line(g,"Оформление",24,121,160,24,14.4f,Theme.Title,true);
            Line(g,o.Look==Appearance.System?"Как в Windows":Theme.Names[(int)o.Look]+" тема",24,145,160,21,12.8f,Theme.Muted);
            Design.Round(g,Design.R(187,126,278,37),Theme.Field,Design.U(9));
            Design.Rule(g,24,180,464);
            string[] titles={"Запускать ChatGPT от администратора","Восстанавливать VPN","Переключать профиль при сбое"};
            string[] notes={"Через минуту после обновления","После двух минут без связи","Если повторное подключение не помогло"};
            int rows=Wire.HasBackup?3:Wire.Enabled?2:1;
            for(int i=0;i<rows;i++){
                int y=180+i*SettingsRowHeight+(SettingsRowHeight-42)/2;
                Line(g,titles[i],24,y,389,23,14.2f,Theme.Ink,true);
                Line(g,notes[i],24,y+22,391,20,12.8f,Theme.Muted);
                Design.Rule(g,24,180+(i+1)*SettingsRowHeight,464);
            }
            if(Wire.HasBackup) {
                Line(g,"Основной VPN",24,362,271,23,14.2f,Theme.Ink,true);
                Line(g,"Резервный профиль  ·  "+Wire.Label(Wire.Other(o.Primary)),24,384,284,20,12.8f,Theme.Muted);
            } else if(Wire.Enabled) {
                Line(g,"Профиль WireSock",24,352,440,23,14.2f,Theme.Ink,true);
                Line(g,Wire.Label(Wire.First),24,374,440,20,12.8f,Theme.Muted);
            } else {
                Line(g,"При обновлении Codex",24,310,440,24,14.2f,Theme.Ink,true);
                Line(g,"Через минуту запустим Codex, если он",24,337,440,21,13.4f,Theme.Muted);
                Line(g,"не открылся самостоятельно.",24,358,440,21,13.4f,Theme.Muted);
            }
            Design.Rule(g,24,413,464);
            Line(g,"Значок в трее",24,421,224,23,14.2f,Theme.Ink,true);
            Line(g,Marks.Names[o.Mark],24,443,221,20,12.8f,Theme.Muted);
        }
    }

    internal sealed class SwitchPrompt : Form
    {
        readonly string[] lines;
        readonly int extra;
        internal SwitchPrompt(string target)
        {
            Text="Смена VPN"; AccessibleName=Text+" · "+target;
            AutoScaleMode=AutoScaleMode.None;
            FormBorderStyle=FormBorderStyle.None; ShowInTaskbar=false; StartPosition=FormStartPosition.CenterParent;
            BackColor=Theme.Paper; ForeColor=Theme.Ink; DoubleBuffered=true;
            // Keep similar long profile names distinguishable in the confirmation dialog.
            var parts=new System.Collections.Generic.List<string>();
            string remaining="Профиль  ·  "+target;
            using(var g=Graphics.FromHwnd(IntPtr.Zero))
            using(var f=Design.FontOf(14)) {
                while(remaining.Length>0) {
                    int n=remaining.Length;
                    while(n>1 && Design.WidthOf(g,remaining.Substring(0,n),f)>Design.U(340)) n--;
                    parts.Add(remaining.Substring(0,n));
                    remaining=remaining.Substring(n);
                }
            }
            lines=parts.ToArray();
            extra=(lines.Length-1)*21;
            ClientSize=new Size(Design.U(388),Design.U(195+extra));
            var cancel=new ActionButton("Отмена",Design.R(133,137+extra,100,36),()=>DialogResult=DialogResult.Cancel);
            var accept=new ActionButton("Подключить",Design.R(242,137+extra,124,36),()=>DialogResult=DialogResult.Yes){Kind=ButtonKind.Primary};
            Controls.Add(cancel); Controls.Add(accept);
            CancelButton=cancel; AcceptButton=cancel; ActiveControl=cancel;
        }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme.Window(Handle); }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g=e.Graphics;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            Design.Round(g,ClientRectangle,Color.Transparent,Design.U(8),Theme.Edge);
            Design.Text(g,"Подключить VPN?",22,17,344,28,17,Theme.Title,true);
            for(int i=0;i<lines.Length;i++) Design.Text(g,lines[i],22,49+21*i,344,22,14,Theme.Ink);
            Design.Text(g,"Связь может временно прерваться. Если VPN",22,77+extra,344,21,13.4f,Theme.Muted);
            Design.Text(g,"не подключится, проверьте его в WireSock.",22,97+extra,344,21,13.4f,Theme.Muted);
        }
    }
}
