using System;
using System.IO;
using System.Drawing;
using System.Threading;
using System.Diagnostics;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Reflection;
using Microsoft.Win32;

[assembly: AssemblyTitle(Guardian.Brand.Title)]
[assembly: AssemblyProduct(Guardian.Brand.Title)]
[assembly: AssemblyDescription("Локальный контроль ChatGPT и WireSock")]
[assembly: AssemblyVersion("1.4.0.0")]
[assembly: AssemblyFileVersion("1.4.0.0")]

namespace Guardian
{
    internal static class Brand
    {
        internal const string Title="Дежурный по Codex";
        internal const string ProcessName="CodexDuty";
        internal const string Healthy="На посту";
        internal const string Paused="Перерыв";
    }

    internal sealed class Tray : ApplicationContext
    {
        readonly Engine engine;
        readonly Dashboard panel;
        readonly NotifyIcon icon;
        readonly Icon[,] marks=new Icon[Marks.Names.Length,3];
        Icon StatusIcon(int kind)
        {
            int n=engine.Options.Mark;
            if(marks[n,kind]==null) marks[n,kind]=Marks.IconFor(n,32,kind==0?Color.FromArgb(13,185,110):
                kind==1?Color.FromArgb(95,198,248):Color.FromArgb(255,159,33));
            return marks[n,kind];
        }
        readonly ContextMenuStrip menu;
        readonly ToolStripMenuItem resume,pause,quit;
        readonly System.Windows.Forms.Timer pulse=new System.Windows.Forms.Timer{Interval=1000};
        internal Tray()
        {
            engine=new Engine(false);
            panel=new Dashboard(engine);
            IntPtr created=panel.Handle;
            menu=new ContextMenuStrip { ShowImageMargin=false,Font=new Font("Segoe UI",10) };
            menu.Items.Add("Открыть «"+Brand.Title+"»",null,(o,e)=>panel.Present());
            menu.Items.Add("Проверить сейчас",null,(o,e)=>{engine.CheckSoon();engine.Tick();});
            menu.Items.Add("Настройки",null,(o,e)=>{panel.SelectPage(2);panel.Present();});
            menu.Items.Add("Журнал событий",null,(o,e)=>{panel.SelectPage(1);panel.Present();});
            menu.Items.Add(new ToolStripSeparator());
            pause=new ToolStripMenuItem("Приостановить восстановление");
            foreach(int n in new[]{15,30,60,120}) {
                int length=n;
                pause.DropDownItems.Add(n+" мин",null,(o,e)=>engine.Pause(length));
            }
            menu.Items.Add(pause);
            resume=new ToolStripMenuItem("Возобновить",null,(o,e)=>engine.Pause(0));
            menu.Items.Add(resume);
            menu.Items.Add(new ToolStripSeparator());
            quit=new ToolStripMenuItem("Завершить дежурство до входа в Windows",null,(o,e)=>{Program.MarkStopped(true);ExitThread();});
            menu.Items.Add(quit);
            Theme.Menu(menu);
            menu.Opening+=(o,e)=>{panel.SyncTheme();menu.BackColor=Theme.Paper;menu.ForeColor=Theme.Ink;};
            icon=new NotifyIcon{ Icon=StatusIcon(1),Text=Brand.Title,ContextMenuStrip=menu,Visible=true };
            icon.MouseClick+=(o,e)=>{ if(e.Button==MouseButtons.Left) panel.Present(); };
            engine.Alert=m=>{if(!panel.Visible) icon.ShowBalloonTip(4500,Brand.Title,m,ToolTipIcon.Info);};
            engine.Changed=Update;
            pulse.Tick+=(o,e)=>engine.Tick(); pulse.Start(); Update();
        }
        void Update()
        {
            if(engine.Closing) return;
            var a=engine.App;
            var s=engine.Vpn;
            bool pending=a==null || (Wire.Enabled && (s==null || engine.Rechecking));
            bool normal=!pending && a.Alive && !a.Unknown && a.Admin && a.Packaged &&
                (!Wire.Enabled || (s.Known && s.Connected && s.Locked && s.SafeConfig && s.Managed && s.OpenAi));
            bool partial=!engine.Options.ChatAuto || (Wire.Enabled && !engine.Options.VpnAuto);
            string state=engine.Options.Paused?Brand.Paused:engine.Switching?"Смена VPN":engine.Updating?"Обновление ChatGPT":engine.Rechecking?"Уточняю статус VPN":pending?(Wire.Enabled?"Проверяю подключение":"Проверяю Codex"):!normal?"Требуется внимание":partial?"Частичный контроль":Brand.Healthy;
            var mark=StatusIcon(engine.Options.Paused||partial||engine.Switching?2:pending||engine.Updating?1:normal?0:2);
            if(icon.Icon!=mark) icon.Icon=mark;
            string tip=Brand.Title+" · "+state;
            if(icon.Text!=tip) icon.Text=tip;
            pause.Visible=!engine.Options.Paused; resume.Visible=engine.Options.Paused;
            pause.Enabled=resume.Enabled=quit.Enabled=!engine.Switching;
            if(panel.Visible && panel.WindowState!=FormWindowState.Minimized) panel.RefreshState();
        }
        protected override void ExitThreadCore()
        {
            if(!engine.Closing) {
                pulse.Stop(); pulse.Dispose(); engine.Dispose();
                engine.Log.Add("Дежурство завершено");
                icon.Visible=false; icon.Dispose(); menu.Dispose(); panel.Dispose();
                foreach(Icon i in marks) if(i!=null) i.Dispose();
            }
            base.ExitThreadCore();
        }
    }

    internal static class Program
    {
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern uint RegisterWindowMessage(string name);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string type,string title);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h,uint msg,IntPtr w,IntPtr l);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out int pid);
        [DllImport("advapi32.dll")] static extern bool GetTokenInformation(IntPtr token,int kind,IntPtr buffer,int size,out int used);
        static string LogonId()
        {
            using(var me=WindowsIdentity.GetCurrent()) {
                IntPtr data=Marshal.AllocHGlobal(256);
                try {
                    int used;
                    if(!GetTokenInformation(me.Token,10,data,256,out used) || used<16) return null;
                    // TOKEN_STATISTICS.AuthenticationId is constant for this logon, including scheduler retries.
                    return Marshal.ReadInt64(data,8).ToString("X16");
                } finally { Marshal.FreeHGlobal(data); }
            }
        }
        internal static void MarkStopped(bool stop)
        {
            using(var key=Registry.CurrentUser.CreateSubKey(@"Software\CodexGuardian")) {
                string id=stop?LogonId():null;
                if(id!=null) key.SetValue("StoppedLogon",id);
                else key.DeleteValue("StoppedLogon",false);
            }
        }
        static bool ExitedThisLogon()
        {
            using(var key=Registry.CurrentUser.OpenSubKey(@"Software\CodexGuardian")) {
                var old=key==null?null:key.GetValue("StoppedLogon") as string;
                return !String.IsNullOrEmpty(old) && old==LogonId();
            }
        }
        internal static readonly uint ShowMessage=RegisterWindowMessage("CodexGuardian.Open.3467E7C3.A599.4D7B.B91E");
        static bool ShowExisting()
        {
            IntPtr h=IntPtr.Zero;
            while((h=FindWindowEx(IntPtr.Zero,h,null,Brand.Title))!=IntPtr.Zero) {
                int id; GetWindowThreadProcessId(h,out id);
                try { using(var p=Process.GetProcessById(id))
                    if(p.ProcessName==Brand.ProcessName && ShowMessage!=0) return PostMessage(h,ShowMessage,IntPtr.Zero,IntPtr.Zero);
                } catch(ArgumentException) {}
            }
            return false;
        }
        static int Open()
        {
            MarkStopped(false);
            if(ShowExisting()) return 0;
            var info=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"schtasks.exe"),"/Run /TN \""+Brand.Title+"\"") {UseShellExecute=false,CreateNoWindow=true};
            using(var p=Process.Start(info)) p.WaitForExit(3500);
            for(int i=0;i<24;i++) { Thread.Sleep(250); if(ShowExisting()) return 0; }
            MessageBox.Show("Не удалось открыть приложение. Проверьте задание «"+Brand.Title+"» в Планировщике Windows.",Brand.Title,MessageBoxButtons.OK,MessageBoxIcon.Warning);
            return 1;
        }
        [STAThread]
        static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if(args.Length==0 || (args.Length==1 && args[0]=="--show")) return Open();
            if(args.Length!=1 || args[0]!="--tray") return 2;
            if(!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator)) return 3;
            var trusted=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),Brand.Title,Brand.ProcessName+".exe");
            if(!String.Equals(Application.ExecutablePath,trusted,StringComparison.OrdinalIgnoreCase)) return 4;
            if(ExitedThisLogon()) return 0;
            try { Installation.Load(); }
            catch(Exception) { new Journal(false).Add("Не удалось прочитать режим. Повторите установку."); return 6; }
            bool first;
            using(var single=new Mutex(true,@"Local\CodexGuardian.8d7e9c2a",out first)) {
                if(!first) return 0;
                try {
                    // Logon tasks may run below the normal priority of desktop applications.
                    try {
                        using(var self=Process.GetCurrentProcess())
                            if(self.PriorityClass==ProcessPriorityClass.BelowNormal)
                                self.PriorityClass=ProcessPriorityClass.Normal;
                    } catch(System.ComponentModel.Win32Exception) {}
                    Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
                    using(var tray=new Tray()) Application.Run(tray);
                    return 0;
                } catch(Exception ex) {
                    try { new Journal(false).Add( "Ошибка программы · "+ex.GetType().Name+" · "+ex.Message); } catch {}
                    return 5;
                } finally { single.ReleaseMutex(); }
            }
        }
    }
}
