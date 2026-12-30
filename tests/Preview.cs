using System;
using System.Linq;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;
namespace Guardian
{
    internal static class Preview
    {
        static void Snap(Form form,string name)
        {
            form.Refresh();Application.DoEvents();
            using(var b=new Bitmap(form.Width,form.Height)){
                form.DrawToBitmap(b,new Rectangle(0,0,b.Width,b.Height));
                b.Save("dist\\"+name+".png",ImageFormat.Png);
            }
        }
        static void Check(bool ok,string note) { if(!ok) throw new Exception(note); }
        static void Click(Dashboard form,string label) {
            var b=form.Controls.OfType<ActionButton>().SingleOrDefault(x=>x.Text==label && x.Visible);
            Check(b!=null,"Missing control "+label);
            b.PerformClick();Application.DoEvents();
        }
        static Engine Sample(int profiles)
        {
            Wire.Configure(profiles>0?"Дом":"",profiles==2?"Работа":"");
            var engine=new Engine(true);
            engine.App=new ChatStatus {Pid=4242,Admin=true,Packaged=true,Started=DateTime.Now.AddHours(-3)};
            engine.ChatAt=DateTime.Today.AddHours(12).AddMinutes(30);
            engine.Log.Lines.Clear();
            engine.Log.Lines.Add("01.01  12:30:00   ChatGPT работает · Права администратора");
            if(Wire.Enabled) {
                engine.Vpn=new WireStatus {
                    Known=true,Connected=true,Locked=true,SafeConfig=true,Link=true,ServiceUp=true,
                    Internet=true,OpenAi=true,Profile=Wire.First,Source="Preview",ChatCode=200,WebCode=200
                };
                engine.VpnAt=engine.ChatAt;
                engine.Log.Lines.Add("01.01  12:29:56   VPN · Дом · Kill Switch включён · ChatGPT доступен");
            }
            engine.Log.Lines.AddRange(new[]{"01.01  12:29:54   Дежурный заступил на пост",
                "01.01  12:28:37   Автовосстановление возобновлено",
                "01.01  12:25:20   Восстановление приостановлено на 30 мин",
                "01.01  11:52:26   Обновление ChatGPT завершено · ждём самостоятельного запуска до 11:53:26"});
            return engine;
        }
        static void Run(int profiles,float zoom,string size)
        {
            var e=Sample(profiles);
            string suffix=(profiles==0?"-codex":profiles==1?"-single":"-vpn")+size;
            using(var form=new Dashboard(e,zoom)) {
                e.Changed=form.RefreshState;
                form.StartPosition=FormStartPosition.Manual;
                form.Location=new Point(-23000,-23000);
                form.Show();Application.DoEvents();
                Check(form.Text==Brand.Title && Application.ProductName==Brand.Title,"Window title");
                bool system=Theme.Resolve(Appearance.System);
                Check(Theme.Dark==system && e.Options.Look==Appearance.System,"system default");
                Click(form,"Оформление");Check(Theme.Dark!=system,"quick toggle");
                Click(form,"Настройки");Click(form,"Система");
                Check(e.Options.Look==Appearance.System && Theme.Dark==system,"system theme restored");
                foreach(string mode in new[]{"dark","light"}){
                    form.SelectPage(2);Click(form,mode=="dark"?"Тёмная":"Светлая");
                    Check(Theme.Dark==(mode=="dark") && form.BackColor==Theme.Paper,"explicit mode");
                    Check(e.Options.ChatAuto && e.Options.VpnAuto==(profiles>0) && e.Options.Failover==(profiles==2) && !e.Switching && !e.Options.SecondFirst && !e.Options.Paused,"settings unchanged");
                    for(int n=0;n<3;n++){
                        form.SelectPage(n);
                        Snap(form,mode+suffix+"-"+n);
                        Check(form.Controls.OfType<Toggle>().Count(c=>c.Visible)==(n==2?profiles+1:0),"settings match mode");
                        Check(form.Controls.OfType<ActionButton>().Any(c=>c.Visible && c.Symbol==Glyph.Switch)==(profiles==2 && n==0),"switch visibility");
                        Check(form.Controls.OfType<ActionButton>().Any(c=>c.Visible && c.Kind==ButtonKind.Picker)==(profiles==2 && n==2),"primary choice visibility");
                        Check(e.VpnBusy==false && !e.Switching && (profiles>0 || e.Vpn==null),"no network activity");
                        foreach(Control c in form.Controls) if(c.Visible) Check(form.ClientRectangle.Contains(c.Bounds),"button outside client area");
                    }
                }
                Click(form,"Тёмная");
                if(profiles==2) using(var dialog=new SwitchPrompt(Wire.Label(Wire.Second))) {
                    dialog.StartPosition=FormStartPosition.Manual;
                    dialog.Location=new Point(-21000,-21000);dialog.Show(form);Application.DoEvents();
                    Check(dialog.ActiveControl==dialog.CancelButton,"VPN dialog defaults to cancel");
                    Snap(dialog,"confirm"+suffix);dialog.Close();
                }
                if(profiles==2) using(var longName=new SwitchPrompt(new string('W',63)+"2")) {
                    longName.StartPosition=FormStartPosition.Manual;
                    longName.Location=new Point(-21000,-21000);longName.Show(form);Application.DoEvents();
                    Check(longName.ClientSize.Height>Design.U(195),"long profile must wrap");
                    Snap(longName,"long-profile"+suffix);longName.Close();
                }
                Click(form,"Пульс");Click(form,"Робот");Check(e.Options.Mark==3,"robot");
                form.SelectPage(0);
                Click(form,"Пауза на 30 мин");Check(e.Options.Paused,"pause");Click(form,"Возобновить");Check(!e.Options.Paused,"resume");
                e.Options.ChatAuto=false;form.RefreshState();Snap(form,"partial"+suffix);e.Options.ChatAuto=true;
                e.App=new ChatStatus();e.Store=new StoreState{Ended=DateTime.UtcNow.AddSeconds(-12)};
                form.RefreshState();Snap(form,"waiting"+suffix);
                Console.WriteLine("PASS: DPI {0}, profiles {1}, theme switching, 3 pages and controls",Design.Zoom,profiles);
                form.Close();Application.DoEvents();Check(!form.Visible && !form.IsDisposed,"close to tray");
            }
        }
        [STAThread]
        public static void Main()
        {
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            Marks.WriteIco("dist\\CodexDuty.ico",3);
            using(var avatar=new Bitmap(96,96)) {
                using(var g=Graphics.FromImage(avatar)) Marks.Draw(g,0,0,96,3,null);
                avatar.Save("dist\\robot.png",ImageFormat.Png);
            }
            for(int n=0;n<Marks.Names.Length;n++)
                foreach(int px in new[]{16,20,24,32,48}) using(var icon=Marks.IconFor(n,px,Color.MediumSeaGreen))
                    Check(icon.Width==px && icon.Height==px,"incorrect tray icon size");
            for(int profiles=0;profiles<=2;profiles++) {
                Run(profiles,1.25f,""); Run(profiles,1f,"-100"); Run(profiles,1.5f,"-150");
            }
        }
    }
}
