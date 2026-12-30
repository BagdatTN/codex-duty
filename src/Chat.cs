using System;
using System.IO;
using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.ComponentModel;

namespace Guardian
{
    internal sealed class ChatStatus
    {
        public int Pid;
        public bool Admin, Packaged, Unknown;
        public DateTime Started;
        public bool Alive { get { return Pid > 0; } }
        public string Description {
            get {
                if (Unknown) return "Не удалось проверить процесс";
                if (!Alive) return "Приложение закрыто";
                if (!Packaged) return "Запущен вне пакета Store";
                return Admin ? "Права администратора" : "Обычные права";
            }
        }
    }

    internal static class Chat
    {
        internal const string Family = "OpenAI.Codex_2p2nqsd0c76g0";
        static readonly string Alias = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
             "Microsoft", "WindowsApps", Family, "chatgpt-desktop.exe");
        [DllImport("kernel32.dll", SetLastError=true)] static extern IntPtr OpenProcess(int access, bool inherit, int id);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern int GetPackageFamilyName(IntPtr process, ref int length, StringBuilder name);
        [DllImport("advapi32.dll",SetLastError=true)] static extern bool OpenProcessToken(IntPtr process,int rights,out IntPtr token);
        [DllImport("advapi32.dll",SetLastError=true)] static extern bool GetTokenInformation(IntPtr token,int info,out int value,int size,out int bytes);
        [DllImport("kernel32.dll",SetLastError=true,CharSet=CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct Startup { public int size; public string reserved,desktop,title; public int x,y,cx,cy,xb,yb,attr,flags; public short show,cb; public IntPtr p,stdin,stdout,stderr; }
        [StructLayout(LayoutKind.Sequential)]
        struct Created { public IntPtr process,thread; public int pid,tid; }
        [DllImport("kernel32.dll", SetLastError=true, CharSet=CharSet.Unicode)]
        static extern bool CreateProcessW(string file, StringBuilder args, IntPtr pa,IntPtr ta,bool inherit,uint flags,IntPtr env,string cwd,ref Startup si,out Created pi);
        [DllImport("kernel32.dll", SetLastError=true)] static extern uint ResumeThread(IntPtr thread);
        [DllImport("kernel32.dll")] static extern bool TerminateProcess(IntPtr process,uint code);
        [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr handle,uint ms);

        static bool Elevated(IntPtr process)
        {
            IntPtr token;
            if(!OpenProcessToken(process,8,out token)) return false;
            try { int result,len; return GetTokenInformation(token,20,out result,4,out len) && result!=0; }
            finally { CloseHandle(token); }
        }
        static bool FromStore(IntPtr process)
        {
            int n=512; var b=new StringBuilder(n);
            return GetPackageFamilyName(process,ref n,b)==0 && String.Equals(b.ToString(),Family,StringComparison.Ordinal);
        }
        static bool IsChatImage(IntPtr process)
        {
            int n=2048; var b=new StringBuilder(n);
            if(!QueryFullProcessImageName(process,0,b,ref n)) return false;
            string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"WindowsApps","OpenAI.Codex_");
            return b.ToString().StartsWith(root,StringComparison.OrdinalIgnoreCase) && b.ToString().EndsWith(@"__2p2nqsd0c76g0\app\ChatGPT.exe",StringComparison.OrdinalIgnoreCase);
        }
        internal static ChatStatus Inspect()
        {
            var result=new ChatStatus();
            int session=Process.GetCurrentProcess().SessionId;
            using(var query=new ManagementObjectSearcher("SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name='ChatGPT.exe' AND SessionId="+session))
            {
                query.Options.Timeout=TimeSpan.FromSeconds(6);
                using(var rows=query.Get())
                foreach(ManagementObject row in rows)
                using(row)
                {
                    var args=row["CommandLine"] as string;
                    if(String.IsNullOrEmpty(args)) { result.Unknown=true; continue; }
                    if(args.IndexOf("--type=",StringComparison.OrdinalIgnoreCase)>=0) continue;
                    int pid=Convert.ToInt32(row["ProcessId"]);
                    IntPtr p=OpenProcess(4096,false,pid);
                    if(p==IntPtr.Zero) { result.Unknown=true; continue; }
                    try {
                        if(!IsChatImage(p)) continue;
                        var s=new ChatStatus { Pid=pid,Admin=Elevated(p),Packaged=FromStore(p) };
                        try { using(var proc=Process.GetProcessById(pid)) s.Started=proc.StartTime; } catch(ArgumentException) { continue; }
                        if(s.Admin && s.Packaged) return s;
                        result=s;
                    } finally { CloseHandle(p); }
                }
            }
            return result;
        }

        // The per-package Windows alias tracks Store upgrades. Check the actual process
        // before any of its code is allowed to run, including in the launch preflight.
        internal static int StartVerified(bool preflight)
        {
            if(!File.Exists(Alias) || (File.GetAttributes(Alias) & FileAttributes.ReparsePoint)==0)
                throw new InvalidOperationException("Недоступен системный псевдоним chatgpt-desktop.exe");
            var si=new Startup(); si.size=Marshal.SizeOf(si);
            Created pi;
            var cmd=new StringBuilder("\""+Alias+"\" --do-not-de-elevate");
            if(!CreateProcessW(Alias,cmd,IntPtr.Zero,IntPtr.Zero,false,4,IntPtr.Zero,Environment.SystemDirectory,ref si,out pi))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            bool resumed=false;
            try {
                if(!FromStore(pi.process)) throw new InvalidOperationException("Отсутствует пакет OpenAI.Codex");
                if(!IsChatImage(pi.process)) throw new InvalidOperationException("Не совпадает путь приложения OpenAI");
                if(!Elevated(pi.process)) throw new InvalidOperationException("Windows не предоставила права администратора");
                if(!preflight) {
                    if(ResumeThread(pi.thread)==UInt32.MaxValue) throw new Win32Exception(Marshal.GetLastWin32Error());
                    resumed=true;
                }
                return pi.pid;
            } finally {
                // Only discard the unstarted process we just created. Never touch an existing instance.
                if(!resumed) { TerminateProcess(pi.process,0); WaitForSingleObject(pi.process,2000); }
                CloseHandle(pi.thread); CloseHandle(pi.process);
            }
        }
    }

    internal sealed class ChatPolicy
    {
        DateTime? absent;
        DateTime nextAttempt=DateTime.MinValue;
        DateTime lastAlive=DateTime.MinValue;
        int attempts;
        public string Detail="";
        public bool ShouldLaunch(DateTime utc,bool enabled,bool alive,bool unknown,StoreState store=null)
        {
            if(alive && !unknown) lastAlive=utc;
            if(!enabled || unknown || alive) {
                absent=null; Detail="";
                if(!enabled || alive) { attempts=0; nextAttempt=DateTime.MinValue; }
                return false;
            }
            if(store!=null && store.Hold(utc)) {
                absent=null; attempts=0; nextAttempt=DateTime.MinValue;
                Detail=store.Installing?"Windows обновляет ChatGPT":"Ждём запуска до "+store.ReadyAt.ToLocalTime().ToString("HH:mm:ss");
                return false;
            }
            if(!absent.HasValue || absent.Value>utc) absent=utc;
            bool afterUpdate=store!=null && store.Ended!=DateTime.MinValue && store.ReadyAt>lastAlive
                && utc>=store.ReadyAt && utc-store.ReadyAt<TimeSpan.FromMinutes(1);
            int delay=store!=null && store.Unavailable?120:30;
            if(!afterUpdate && (utc-absent.Value).TotalSeconds<delay) {
                Detail=delay==120?"Журнал недоступен. Ждём 2 минуты":"Ждём повторной проверки";
                return false;
            }
            if(utc<nextAttempt) { Detail="Повторная проверка в "+nextAttempt.ToLocalTime().ToString("HH:mm:ss"); return false; }
            nextAttempt=utc.AddSeconds(new int[] {60,120,300,600}[Math.Min(attempts++,3)]);
            Detail="Запуск приложения";
            return true;
        }
    }
}
