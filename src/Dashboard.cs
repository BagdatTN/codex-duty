using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Linq;

namespace Guardian
{
    internal sealed class Dashboard : Form
    {
        readonly Engine engine;
        readonly ActionButton[] tabs=new ActionButton[3];
        readonly ActionButton pause,check,manual,primary,copy;
        readonly Toggle chat,vpn,backup;
        readonly ListBox log;
        string topEntry="";
        Icon brand;
        int currentMark=-1;
        readonly ActionButton[] marks=new ActionButton[Marks.Names.Length];
        readonly ToolTip tip=new ToolTip();
        int page;
        bool syncing;
        readonly Timer clock=new Timer { Interval=1000 };
        [DllImport("kernel32.dll")] static extern ulong GetTickCount64();
        [DllImport("user32.dll")] static extern bool ChangeWindowMessageFilterEx(IntPtr window,uint msg,uint action,IntPtr data);
        public Dashboard(Engine model)
        {
            engine=model;
            using(var g=Graphics.FromHwnd(IntPtr.Zero)) Design.Zoom=Math.Max(1f,Math.Min(2.5f,g.DpiX/96f));
            AutoScaleMode=AutoScaleMode.None; Font=Design.FontOf(14);
            Text=Brand.Title;
            StartPosition=FormStartPosition.CenterScreen;
            BackColor=Design.Paper; ForeColor=Design.Ink;
            FormBorderStyle=FormBorderStyle.FixedSingle; MaximizeBox=false;
            ClientSize=new Size(Design.U(480),Design.U(564));
            DoubleBuffered=true;
            var names=new[]{"Обзор","Журнал","Настройки"};
            for(int i=0;i<3;i++) {
                int index=i;
                tabs[i]=ButtonAt(names[i],20+i*148,78,i==2?144:144,34,()=>SelectPage(index));
                tabs[i].Tab=true;
            }
            pause=ButtonAt("Пауза на 30 мин",21,507,176,37,()=>engine.Pause(engine.Options.Paused?0:30));
            check=ButtonAt("Проверить сейчас",269,507,190,37,()=>{engine.CheckSoon(); engine.Tick(); RefreshState();});
            check.Primary=true;
            manual=ButtonAt("Сменить VPN",315,357,127,30,SwitchNow);
            manual.BackColor=Color.White; manual.Small=true;
            primary=ButtonAt("Выбрать профиль",297,353,145,32,ChangePrimary);
            primary.BackColor=Color.White; primary.Small=true;
            tip.SetToolTip(primary,"Приоритет меняется без прерывания текущего соединения");
            chat=MakeToggle("Восстановление ChatGPT",146,on=>engine.Options.ChatAuto=on);
            if(Wire.Enabled) {
                vpn=MakeToggle("Восстановление VPN",209,on=>engine.Options.VpnAuto=on);
                if(Wire.HasBackup) backup=MakeToggle("Переключение на резервный VPN",272,on=>engine.Options.Failover=on);
            }
            for(int i=0;i<marks.Length;i++) {
                int index=i;
                var button=ButtonAt(Marks.Names[i],222+57*i,429,49,48,()=>{engine.ChooseMark(index); RefreshState();});
                button.BackColor=Color.White; button.Mark=i;
                tip.SetToolTip(button,Marks.Names[i]);
                marks[i]=button;
            }
            log=new ListBox { Bounds=Design.R(36,181,409,294),BorderStyle=BorderStyle.None,BackColor=Color.White,
                ForeColor=Design.Ink, Font=Design.FontOf(13.5f), DrawMode=DrawMode.OwnerDrawFixed,ItemHeight=Design.U(58),IntegralHeight=false,
                TabStop=true, AccessibleName="Журнал дежурства" };
            log.DrawItem+=(o,e)=>{
                if(e.Index<0) return;
                string item=log.Items[e.Index].ToString();
                var b=e.Bounds;
                using(var brush=new SolidBrush((e.State & DrawItemState.Selected)!=0?Design.Tint:Color.White))
                    e.Graphics.FillRectangle(brush,b);
                var label=new Rectangle(b.Left+3,b.Top+2,b.Width-8,Design.U(18));
                using(var f=Design.FontOf(12))
                    TextRenderer.DrawText(e.Graphics,item.Substring(0,Math.Min(15,item.Length)),f,label,Design.Muted,TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix);
                var row=new Rectangle(b.Left+3,b.Top+Design.U(20),b.Width-8,Design.U(36));
                TextRenderer.DrawText(e.Graphics,item.Length>15?item.Substring(15).Trim():item,log.Font,row,Design.Ink,
                    TextFormatFlags.NoPadding|TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix|TextFormatFlags.EndEllipsis);
            };
            Controls.Add(log);
            copy=ButtonAt("Скопировать",314,140,128,29,()=>{try{if(engine.Log.Lines.Count>0) Clipboard.SetText(String.Join(Environment.NewLine,engine.Log.Lines)); copy.Text="Скопировано";}catch(ExternalException){copy.Text="Повторить";}});
            copy.BackColor=Color.White; copy.Small=true;
            SelectPage(0);
            clock.Tick+=(o,e)=>{ if(Visible) RefreshState(); };
            clock.Start();
        }
        Toggle MakeToggle(string name,int y,Action<bool> apply)
        {
            var control=new Toggle(name,396,y,on=>{
                if(syncing) return;
                apply(on); engine.Configure(name+(on?" включено":" выключено")); RefreshState();
            });
            Controls.Add(control); return control;
        }
        ActionButton ButtonAt(string label,int x,int y,int w,int h,Action action)
        {
            var button=new ActionButton(label,Design.R(x,y,w,h),action) {BackColor=Design.Paper};
            Controls.Add(button); return button;
        }
        internal void SelectPage(int n)
        {
            page=n;
            for(int i=0;i<3;i++) {tabs[i].Selected=n==i; tabs[i].Invalidate();}
            chat.Visible=n==2;
            if(vpn!=null) vpn.Visible=n==2;
            if(backup!=null) backup.Visible=n==2 && Wire.HasBackup;
            primary.Visible=n==2 && Wire.Enabled && Wire.HasBackup;
            foreach(var button in marks) button.Visible=n==2;
            manual.Visible=n==0 && Wire.HasBackup;
            log.Visible=copy.Visible=n==1;
            copy.Text="Скопировать";
            RefreshState();
        }
        void ChangePrimary()
        {
            var popup=new ContextMenuStrip();
            foreach(var value in new[]{Wire.First,Wire.Second}) {
                if(String.IsNullOrEmpty(value)) continue;
                string choice=value;
                var entry=new ToolStripMenuItem(Wire.Label(choice)) {Checked=choice==engine.Options.Primary};
                entry.Click+=(o,e)=>{
                    engine.Options.SecondFirst=choice==Wire.Second;
                    engine.Configure("Основной профиль · "+Wire.Label(engine.Options.Primary));
                    RefreshState();
                };
                popup.Items.Add(entry);
            }
            popup.Closed+=(o,e)=>popup.Dispose();
            popup.Show(primary,new Point(0,primary.Height));
        }
        void SwitchNow()
        {
            if(!Wire.HasBackup || engine.VpnBusy || engine.Vpn==null) return;
            var s=engine.Vpn;
            string target=s.Connected?Wire.Other(s.Profile):engine.Options.Primary;
            if(MessageBox.Show(this,"Подключить профиль «"+Wire.Label(target)+"»?"+Environment.NewLine+Environment.NewLine+
                "Связь может прерваться. Если VPN не подключится, откройте WireSock и проверьте соединение.",
                "Смена VPN", MessageBoxButtons.YesNo, MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes)
                engine.Manual(target);
        }
        internal void RefreshState()
        {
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
            if(vpn!=null) vpn.Checked=o.VpnAuto;
            if(backup!=null) backup.Checked=o.Failover;
            if(vpn!=null) vpn.Enabled=primary.Enabled=!engine.Switching;
            if(backup!=null) backup.Enabled=o.VpnAuto && !engine.Switching;
            syncing=false;
            if(primary!=null) {
                primary.Text=Wire.Label(o.Primary)+"  ▾";
                tip.SetToolTip(primary,Wire.Label(o.Primary)+" · нажмите, чтобы изменить приоритет");
            }
            pause.Text=o.Paused?"Возобновить":"Пауза на 30 мин";
            pause.Enabled=!engine.Switching;
            check.Enabled=!engine.ChatBusy && !engine.VpnBusy;
            check.Text=check.Enabled?"Проверить сейчас":"Проверяем…";
            var s=engine.Vpn;
            if(Wire.Enabled && manual!=null) {
                manual.Enabled=Wire.HasBackup && !engine.VpnBusy && s!=null && s.Known && s.SafeConfig && s.Link && (s.Managed || String.IsNullOrEmpty(s.Profile));
                manual.Text=engine.Switching?"Подключаем…":s!=null && s.Connected ? "Сменить VPN" : "Подключить";
                string profile=s!=null && !String.IsNullOrEmpty(s.Profile)?Wire.Label(s.Profile):Wire.Label(o.Primary);
                tip.SetToolTip(manual,Wire.HasBackup?profile+" · переключение временно прерывает VPN":"Подключённый профиль VPN");
                tip.SetToolTip(tabs[0],String.IsNullOrEmpty(s==null?"":s.Profile)?"Контроль VPN WireSock":Wire.Label(s.Profile));
            }
            if(page==1) {
                string head=engine.Log.Lines.FirstOrDefault();
                if(topEntry!=head || log.Items.Count!=engine.Log.Lines.Count) {
                    topEntry=head; log.BeginUpdate(); log.Items.Clear(); log.Items.AddRange(engine.Log.Lines.ToArray());
                    log.TopIndex=0; log.EndUpdate(); copy.Text="Скопировать";
                }
            }
            Invalidate();
        }
        internal void Present()
        {
            RefreshState();
            if(!Visible) Show();
            if(WindowState==FormWindowState.Minimized) WindowState=FormWindowState.Normal;
            Activate(); BringToFront();
        }
        internal static string Duration(TimeSpan span)
        {
            if(span.TotalMinutes<1) return "меньше минуты";
            return (span.Days>0?span.Days+" д ":"")+(span.TotalHours>=1?span.Hours+" ч ":"")+span.Minutes+" мин";
        }
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            // The one whitelisted message can only show this window; its parameters are ignored.
            if(Program.ShowMessage!=0) ChangeWindowMessageFilterEx(Handle,Program.ShowMessage,1,IntPtr.Zero);
        }
        protected override void WndProc(ref Message m)
        {
            if(Program.ShowMessage!=0 && m.Msg==Program.ShowMessage) { BeginInvoke(new Action(Present)); return; }
            base.WndProc(ref m);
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
        void Line(Graphics g,string text,int x,int y,int w,int h,float size,Color color,bool bold=false,bool right=false)
        { Design.Text(g,text,x,y,w,h,size,color,bold,right); }
        void Card(Graphics g,int y,int h) { Design.Round(g,Design.R(20,y,440,h),Color.White,Design.U(14),Design.Line); }
        void Badge(Graphics g,string text,int y,bool good)
        {
            int w;
            using(var f=Design.FontOf(12.5f,true)) w=(int)Math.Ceiling(TextRenderer.MeasureText(g,text,f,new Size(Int32.MaxValue,Int32.MaxValue),TextFormatFlags.NoPadding).Width/Design.Zoom)+24;
            w=Math.Min(w,158);
            Design.Round(g,Design.R(442-w,y,w,26),good?Design.Mint:Design.Honey,Design.U(13));
            Line(g,text,454-w,y,w-21,25,12.5f,good?Design.Green:Design.Gold,true);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g=e.Graphics; g.SmoothingMode=SmoothingMode.AntiAlias;
            var o=engine.Options; var a=engine.App; var s=engine.Vpn;
            bool waiting=a==null || (Wire.Enabled && s==null);
            bool vpnHealthy=!Wire.Enabled || s!=null && s.Connected && s.OpenAi && s.Locked && s.SafeConfig && s.Managed;
            bool healthy=!waiting && a.Alive && !a.Unknown && a.Admin && a.Packaged && vpnHealthy;
            bool partial=!o.ChatAuto || (Wire.Enabled && !o.VpnAuto);
            string caption=o.Paused ? Brand.Paused+" до "+o.PauseUntil.ToLocalTime().ToString("HH:mm") : engine.Switching?"Подключение VPN":
                engine.Updating?"Обновление ChatGPT":waiting?Wire.Enabled?"Проверяю подключение":"Проверяю Codex": !healthy?"Требуется внимание":partial?"Часть функций отключена":Brand.Healthy;
            Color color=o.Paused || partial || engine.Switching?Design.Gold:waiting||engine.Updating?Design.Blue:healthy?Design.Green:Design.Gold;
            Marks.Draw(g,Design.U(19),Design.U(18),Design.U(43),o.Mark,null);
            Line(g,Brand.Title,70,13,276,31,21f,Design.Ink,true);
            Design.Dot(g,71,51,7,color);
            Line(g,caption,85,43,260,22,13,color,true);
            DateTime stamp=!Wire.Enabled?engine.ChatAt:engine.ChatAt<engine.VpnAt?engine.ChatAt:engine.VpnAt;
            if(stamp.Year>1) {
                Line(g,"Проверено",348,17,110,21,12.5f,Design.Muted,false,true);
                Line(g,stamp.ToString("HH:mm:ss"),344,37,114,25,15,Design.Ink,true,true);
            }
            if(page==0) {
                Card(g,128,118);
                Design.Symbol(g,37,144,false);
                Line(g,"ChatGPT / Codex",85,141,203,26,16.3f,Design.Ink,true);
                string chatDetail=a==null?"Проверяем процесс":a.Description;
                if(!o.ChatAuto) chatDetail="Автозапуск выключен";
                else if(engine.Store.Installing) chatDetail="Ждём завершения установки в Windows";
                else if(engine.Updating && !o.Paused) chatDetail="Даём ChatGPT запуститься · "+Math.Max(0,(int)Math.Ceiling((engine.Store.ReadyAt-DateTime.UtcNow).TotalSeconds))+" с";
                else if(engine.ChatNote!="") chatDetail=engine.ChatNote;
                Line(g,chatDetail,85,166,350,21,13.2f,Design.Muted);
                bool up=a!=null && a.Alive && !a.Unknown;
                Badge(g,engine.Updating?(engine.Store.Installing?"Установка":"Ожидание"):a==null?"Проверка":up?"Работает":"Нет процесса",145,up && a.Admin && a.Packaged && !engine.Updating);
                Design.Rule(g,38,199,442);
                Line(g,engine.Updating?"По журналу Windows":up && a.Started.Year>1?"В работе "+Duration(DateTime.Now-a.Started):"Проверка каждые 30 с",38,206,228,29,13,Design.Muted);
                Line(g,"Восстановлений  "+engine.Recoveries,257,206,185,29,13,Design.Ink,false,true);

                if(Wire.Enabled) {
                Card(g,258,147); Design.Symbol(g,37,274,true);
                Line(g,"WireSock VPN",85,270,190,27,16.3f,Design.Ink,true);
                bool connected=s!=null && s.Connected && s.Internet && s.Known;
                string vpnBadge=engine.Switching?"Подключение":s==null?"Проверка":!s.Link?"Нет сети":!s.Known?"Нет данных":!s.Connected?"Отключён":!s.Internet?"Нет интернета":Wire.Label(s.Profile);
                Badge(g,vpnBadge,275,connected && !engine.Switching);
                string hint=!o.VpnAuto?"Восстановление выключено":engine.VpnNote!=""?engine.VpnNote:s==null?"Проверяем соединение":
                   (s.Locked?"Kill Switch включён":"Блокировка не подтверждена")+(Wire.HasBackup && s.Managed?"  ·  "+(s.Profile==o.Primary?"Основной профиль":"Резервный профиль"):"");
                Line(g,hint,85,296,355,21,13,Design.Muted);
                Line(g,"Доступ к ChatGPT",38,320,192,25,13.5f,Design.Muted);
                Line(g,s==null?"Проверка":!Wire.CanProbe(s)?"Не проверялся":s.OpenAi?"Доступен":s.ChatCode>0?"Ответ HTTP "+s.ChatCode:"Нет ответа",235,320,207,25,13.5f,s!=null && s.OpenAi?Design.Green:Design.Gold,true,true);
                Design.Rule(g,38,350,442);
                if(Wire.HasBackup) {
                    string other=Wire.Other(o.Primary);
                    Line(g,o.Failover?"Резервный VPN  ·  "+Wire.Label(other):"Автосмена отключена",38,358,270,28,13,Design.Muted);
                } else Line(g,"Профиль  ·  "+Wire.Label(Wire.First),38,358,300,28,13,Design.Muted);
                } else {
                    Card(g,258,147); Design.Symbol(g,37,274,false);
                    Line(g,"Обновления Codex",85,270,260,27,16.3f,Design.Ink,true);
                    Line(g,"Microsoft Store",85,296,355,21,13,Design.Muted);
                    Line(g,"Проверка запуска",38,321,180,24,13.5f,Design.Muted);
                    Line(g,engine.Store.Unavailable?"Журнал недоступен":"Через минуту",197,321,245,24,13.5f,engine.Store.Unavailable?Design.Gold:Design.Green,true,true);
                    Design.Rule(g,38,350,442);
                    Line(g,engine.Store.Unavailable?"Ждём 2 минуты после закрытия":"Локальная проверка по журналу Windows",38,358,390,28,13,Design.Muted);
                }
                Card(g,417,73);
                var power=SystemInformation.PowerStatus;
                string source=power.PowerLineStatus==PowerLineStatus.Online?"От сети":power.PowerLineStatus==PowerLineStatus.Offline?"От батареи":"Питание";
                if(power.BatteryLifePercent>=0 && power.BatteryLifePercent<=1) source+="  ·  "+Math.Round(power.BatteryLifePercent*100)+"%";
                Line(g,"Компьютер",38,427,200,25,15,Design.Ink,true);
                Line(g,engine.IsPreview?"От сети":source,242,427,200,25,13.5f,Design.Ink,false,true);
                Line(g,"С последней загрузки",38,453,200,24,13.3f,Design.Muted);
                Line(g,engine.IsPreview?"5 ч 12 мин":Duration(TimeSpan.FromMilliseconds(GetTickCount64())),239,453,203,24,13.3f,Design.Muted,false,true);
            } else if(page==1) {
                Card(g,128,362);
                Line(g,"События",37,139,220,32,16,Design.Ink,true);
            } else {
                int rows=Wire.Enabled?(Wire.HasBackup?3:2):1;
                int settingsHeight=rows==3?194:rows==2?143:83;
                Card(g,128,settingsHeight);
                string[] titles=Wire.Enabled?(Wire.HasBackup?
                    new[]{"Запускать ChatGPT от администратора","Восстанавливать VPN","Переключать профиль при сбое"}:
                    new[]{"Запускать ChatGPT от администратора","Восстанавливать VPN"}):
                    new[]{"Запускать ChatGPT от администратора"};
                string[] notes=Wire.Enabled?(Wire.HasBackup?
                    new[]{"После обновления ждать 1 минуту","После двух минут без связи","Если основной профиль недоступен"}:
                    new[]{"После обновления ждать 1 минуту","Восстанавливать подключение WireSock"}):
                    new[]{"После обновления ждать 1 минуту"};
                int[] ys=rows==3?new[]{135,198,261}:rows==2?new[]{145,208}:new[]{151};
                for(int i=0;i<rows;i++) {
                    int y=ys[i];
                    Line(g,titles[i],38,y,344,26,15,Design.Ink,true);
                    Line(g,notes[i],38,y+24,353,20,13,Design.Muted);
                    if(i<rows-1) Design.Rule(g,38,y+55,442);
                }
                int nextY=Wire.Enabled?128+settingsHeight+12:334;
                if(!Wire.Enabled) {
                    Card(g,225,91);
                    Line(g,"При обновлении Codex",38,238,344,24,15,Design.Ink,true);
                    Line(g,"Через минуту запустим Codex, если он",38,264,380,21,13,Design.Muted);
                    Line(g,"не открылся самостоятельно.",38,285,380,21,13,Design.Muted);
                }
                if(Wire.Enabled) {
                    int profileHeight=Wire.HasBackup?70:68;
                    Card(g,nextY,profileHeight);
                    Line(g,Wire.HasBackup?"Основной профиль VPN":"Профиль WireSock",38,nextY+10,240,24,15,Design.Ink,true);
                    if(Wire.HasBackup) {
                        string other=Wire.Other(o.Primary);
                        Line(g,"Резерв · "+Wire.Label(other),38,nextY+36,248,22,13,Design.Muted);
                        tip.SetToolTip(primary,Wire.Label(o.Primary)+" · нажмите, чтобы изменить приоритет");
                    } else {
                        Line(g,Wire.Label(Wire.First),38,nextY+36,390,22,13,Design.Muted);
                        tip.SetToolTip(vpn,"Проверяется только настроенный профиль WireSock");
                    }
                    nextY+=profileHeight+12;
                }
                Card(g,Math.Min(nextY,416),Math.Max(74,488-Math.Min(nextY,416)));
                Line(g,"Значок в трее",38,Math.Min(nextY,416)+12,180,24,15,Design.Ink,true);
                Line(g,Marks.Names[o.Mark],38,Math.Min(nextY,416)+37,170,22,13,Design.Muted);
            }
        }
    }
}
