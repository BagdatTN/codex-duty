using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.ServiceProcess;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;

namespace Guardian
{
    internal sealed class WireStatus
    {
        public bool Known, Connected, Locked, SafeConfig, Link, ServiceUp, Internet, OpenAi, Transitional;
        public string Profile="", Source="", Notice="";
        public int ChatCode, WebCode;
        public bool TimedOut, WebSkipped;
        public long StatusMs;
        public bool Managed { get { return Wire.Allowed(Profile); } }
        public string Country { get { return Wire.Label(Profile); } }
    }

    internal static class Wire
    {
        internal const int StatusSeconds=12;
        internal const string Service="WireSockConnectService";
        const string UnknownProfile="?";
        static volatile string[] selected=new[]{"",""};
        static readonly string Root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
             "WireSock Foundation","WireSock Secure Connect");
        static readonly string Cli=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
             "WireSock Secure Connect","command-line","wiresock-connect-cli.exe");
        internal static string First { get { return selected[0]; } }
        internal static string Second { get { return selected[1]; } }
        internal static bool Enabled { get { return First.Length>0; } }
        internal static bool HasBackup { get { return Second.Length>0; } }

        internal static bool ValidName(string name)
        {
            if(String.IsNullOrEmpty(name) || name.Length>64 || name!=name.Trim() ||
                name[0]=='-' || name.Contains(" -")) return false;
            return name.All(c=>Char.IsLetterOrDigit(c) ||
                Char.GetUnicodeCategory(c)==System.Globalization.UnicodeCategory.NonSpacingMark ||
                Char.GetUnicodeCategory(c)==System.Globalization.UnicodeCategory.SpacingCombiningMark ||
                " _.-()".IndexOf(c)>=0);
        }
        internal static void Configure(string primary,string backup)
        {
            primary=primary??"";
            backup=backup??"";
            if((primary.Length>0 && !ValidName(primary)) ||
               (backup.Length>0 && (primary.Length==0 || !ValidName(backup) ||
                String.Equals(primary,backup,StringComparison.OrdinalIgnoreCase))))
                throw new ArgumentException("Некорректные имена профилей WireSock");
            selected=new[]{primary,backup};
        }
        public static string Label(string profile)
        {
            return Allowed(profile) ? profile : String.IsNullOrEmpty(profile) ? "Нет подключения" : "Другой профиль";
        }
        public static bool Allowed(string p)
        {
            var profiles=selected;
            return !String.IsNullOrEmpty(p) && (p==profiles[0] || p==profiles[1]);
        }
        public static string Other(string p)
        {
            var profiles=selected;
            if(profiles[1].Length==0) return "";
            return p==profiles[0] ? profiles[1] : p==profiles[1] ? profiles[0] : "";
        }
        static string RecognizedProfile(string value)
        {
            return Allowed(value) ? value : UnknownProfile;
        }
        public static bool PhysicalLink()
        {
            foreach(var nic in NetworkInterface.GetAllNetworkInterfaces()) {
                if(nic.OperationalStatus!=OperationalStatus.Up) continue;
                if(nic.NetworkInterfaceType!=NetworkInterfaceType.Wireless80211 &&
                   nic.NetworkInterfaceType!=NetworkInterfaceType.Ethernet &&
                   nic.NetworkInterfaceType!=NetworkInterfaceType.GigabitEthernet) continue;
                if(nic.GetIPProperties().GatewayAddresses.Count>0) return true;
            }
            return false;
        }
        static bool Running()
        {
            try { using(var svc=new ServiceController(Service)) return svc.Status==ServiceControllerStatus.Running; }
            catch(InvalidOperationException) { return false; }
        }
        internal static void RestartStoppedService()
        {
            if(!Enabled) return;
            using(var svc=new ServiceController(Service)) {
                if(svc.Status!=ServiceControllerStatus.Stopped) return;
                svc.Start();
                svc.WaitForStatus(ServiceControllerStatus.Running,TimeSpan.FromSeconds(15));
            }
        }
        static void ReadConfig(WireStatus status)
        {
            string active="";
            bool enabled=false, preserve=false;
            var options=new XmlReaderSettings { DtdProcessing=DtdProcessing.Prohibit, XmlResolver=null, MaxCharactersInDocument=1048576 };
            using(var file=new FileStream(Path.Combine(Root,"wiresock.config"),FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            using(var r=XmlReader.Create(file,options)) {
                while(r.Read()) {
                    if(r.NodeType!=XmlNodeType.Element) continue;
                    switch(r.LocalName) {
                    case "ActiveConfig": active=r.ReadString(); break;
                    case "EnableKillSwitch": enabled=String.Equals(r.ReadString(),"true",StringComparison.OrdinalIgnoreCase); break;
                    case "KillSwitchPreserveLock": preserve=String.Equals(r.ReadString(),"true",StringComparison.OrdinalIgnoreCase); break;
                    }
                }
            }
            status.SafeConfig=enabled && preserve;
            status.Profile=active=="" ? "" : RecognizedProfile(active);
        }
        internal sealed class Result { public string Text=""; public int Code; }
        static Result Run(string args,int timeoutSeconds)
        {
            var psi=new ProcessStartInfo(Cli,args) {
                UseShellExecute=false, CreateNoWindow=true, RedirectStandardOutput=true, RedirectStandardError=true,
                StandardOutputEncoding=Encoding.UTF8, StandardErrorEncoding=Encoding.UTF8, WorkingDirectory=Path.GetDirectoryName(Cli)
            };
            using(var buffer=new MemoryStream())
            using(var process=new Process {StartInfo=psi}) {
                process.Start();
                var stdout=process.StandardOutput.BaseStream.CopyToAsync(buffer);
                var stderr=process.StandardError.ReadToEndAsync();
                if(!process.WaitForExit(timeoutSeconds*1000)) {
                    try { process.Kill(); process.WaitForExit(1500); } catch(InvalidOperationException) {}
                    // A partial response cannot confirm the tunnel or its network lock.
                    return new Result { Code=-1 };
                }
                if(!Task.WaitAll(new Task[]{stdout,stderr},1500)) return new Result {Code=-1};
                return new Result{ Code=process.ExitCode, Text=Decode(buffer.ToArray()) };
            }
        }
        internal static string Decode(byte[] data)
        {
            if(data.Length>=2 && data[0]==0xFF && data[1]==0xFE)
                return new UnicodeEncoding(false,true,true).GetString(data,2,data.Length-2);
            if(data.Length>=2 && data[0]==0xFE && data[1]==0xFF)
                return new UnicodeEncoding(true,true,true).GetString(data,2,data.Length-2);
            // Some WireSock versions write UTF-16 to stdout without a BOM.
            if(data.Length%2==0 && Array.IndexOf(data,(byte)0)>=0) {
                int even=0,odd=0;
                for(int i=0;i<data.Length;i+=2) {
                    if(data[i]==0) even++;
                    if(data[i+1]==0) odd++;
                }
                if(even!=odd) return new UnicodeEncoding(even>odd,false,true).GetString(data);
            }
            try { return new UTF8Encoding(false,true).GetString(data).TrimStart('\uFEFF'); }
            catch(DecoderFallbackException) {
                return Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage).GetString(data);
            }
        }
        internal static string[] ParseProfiles(string text)
        {
            var names=text.Split(new[]{'\n','\r'},StringSplitOptions.RemoveEmptyEntries)
                .Select(line=>line.TrimStart(' ','\t'))
                .Where(line=>line.StartsWith("- ",StringComparison.Ordinal))
                .Select(line=>line.Substring(2))
                .Where(ValidName);
            // Case-ambiguous names are unsuitable even when the CLI lists both spellings.
            return names.GroupBy(name=>name,StringComparer.OrdinalIgnoreCase)
                .Where(group=>group.Count()==1).Select(group=>group.First()).ToArray();
        }
        internal static string[] Profiles()
        {
            if(!File.Exists(Cli)) throw new InvalidOperationException("WireSock Secure Connect CLI is missing from Program Files.");
            var result=Run("list",6);
            if(result.Code!=0) throw new InvalidOperationException("WireSock CLI could not list profiles.");
            return ParseProfiles(result.Text);
        }
        static bool Prefix(string line,params string[] variants)
        {
            foreach(string prefix in variants) if(line.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
        public static bool Parse(string text,WireStatus s)
        {
            var lines=text.Split(new[]{'\n','\r'},StringSplitOptions.RemoveEmptyEntries);
            int states=0;
            foreach(string l in lines) {
                var line=l.TrimStart(' ','\t');
                string[] connected={"Connected to server using profile ","Подключено к серверу с использованием профиля "};
                var heading=connected.FirstOrDefault(x=>line.StartsWith(x,StringComparison.OrdinalIgnoreCase));
                if(heading!=null) {
                    s.Connected=true; states++;
                    string value=line.Substring(heading.Length);
                    s.Profile=RecognizedProfile(value);
                } else if(Prefix(line,"Not connected","Нет подключения","Активное соединение не найдено","Не подключено","Не подключен","Подключение отсутствует","Соединение отсутствует","Нет соединения","Не установлено подключение")) {
                    states++; s.Connected=false;
                } else if(Prefix(line,"Connecting to","Establishing connection","Disconnecting from","Disconnected","Подключение к серверу","Отключение от","Отключен","Выполняется подключение","Выполняется отключение","Устанавливается соединение")) {
                    states++; s.Connected=false; s.Transitional=true;
                }
                if(Prefix(line,"Network is locked","Сеть заблокирована")) s.Locked=true;
            }
            s.Known=states==1;
            if(!s.Known) { s.Connected=false; s.Transitional=false; s.Locked=false; }
            return s.Known;
        }
        public static WireStatus Inspect()
        {
            if(!Enabled) return new WireStatus();
            var s=new WireStatus { ServiceUp=Running(), Link=PhysicalLink() };
            try { ReadConfig(s); } catch(Exception) { s.Notice="Не удалось прочитать настройки WireSock"; }
            if(!s.ServiceUp) { s.Notice="Служба WireSock остановлена"; return s; }
            var timer=Stopwatch.StartNew();
            var value=Run("status",StatusSeconds);
            return Interpret(s,value,timer.ElapsedMilliseconds);
        }
        internal static WireStatus Interpret(WireStatus s,Result value,long elapsed)
        {
            s.StatusMs=elapsed;
            if(value.Code==-1) {
                s.Source="timeout"; s.TimedOut=true;
                s.Notice="WireSock не ответил за "+Math.Max(1,(int)Math.Round(elapsed/1000.0))+" с";
            } else if(value.Code==0 && Parse(value.Text,s)) {
                s.Source="CLI";
            } else {
                s.Source="unknown";
                s.Notice="Ответ WireSock не распознан (код "+value.Code+")";
            }
            return s;
        }

        static int Probe(string url)
        {
            try {
                var req=(HttpWebRequest)WebRequest.Create(url);
                req.Timeout=5300; req.ReadWriteTimeout=5300; req.Method="HEAD"; req.AllowAutoRedirect=false;
                req.Proxy=null; req.KeepAlive=false; req.UserAgent="CodexDuty"; req.UseDefaultCredentials=false;
                using(var r=(HttpWebResponse)req.GetResponse()) return (int)r.StatusCode;
            } catch(WebException ex) {
                using(var r=ex.Response as HttpWebResponse) { return r==null ? 0 : (int)r.StatusCode; }
            } catch(Exception) { return 0; }
        }
        internal static bool CanProbe(WireStatus s)
        {
            return Enabled && s.Known && s.Connected && !s.Transitional && s.Managed &&
                s.Locked && s.SafeConfig && s.Link && s.ServiceUp;
        }
        internal static bool LockedAfterDisconnect(WireStatus s)
        {
            return s.Known && !s.Connected && !s.Transitional && s.Locked;
        }
        public static void CheckWeb(WireStatus s)
        {
            CheckSites(s,false,Probe);
        }
        internal static void CheckRoutine(WireStatus s)
        {
            CheckSites(s,true,Probe);
        }
        internal static void CheckSites(WireStatus s,bool routine,Func<string,int> probe)
        {
            if(!CanProbe(s)) return;
            ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
            var chat=Task.Run(()=>probe("https://chatgpt.com/robots.txt"));
            // A prompt successful ChatGPT response proves both checks. Start the
            // fallback in parallel on a slow response, or straight away on errors.
            if(routine && chat.Wait(1000) && chat.Result>=200 && chat.Result<400) {
                s.ChatCode=chat.Result;
                s.WebSkipped=true;
                s.WebCode=0;
                s.Internet=s.OpenAi=true;
                return;
            }
            var web=Task.Run(()=>probe("https://www.microsoft.com/"));
            Task.WaitAll(new Task[]{chat,web},routine?15000:16000);
            s.ChatCode=chat.Status==TaskStatus.RanToCompletion ? chat.Result : 0;
            s.WebCode=web.Status==TaskStatus.RanToCompletion ? web.Result : 0;
            s.OpenAi=s.ChatCode>=200 && s.ChatCode<400;
            // HTTP errors still prove a working TLS path. Never flip a VPN on an isolated service outage.
            s.Internet=s.ChatCode>0 || s.WebCode>0;
        }
        internal static string ConnectArguments(string target)
        {
            if(!Allowed(target)) throw new InvalidOperationException("Неизвестный профиль VPN");
            return "connect \""+target+"\" -network-lock enabled -exit";
        }
        public static void Connect(string target,Action<string> progress,WireStatus expected=null,Func<bool> networkChanged=null)
        {
            string arguments=ConnectArguments(target);
            if(expected!=null && networkChanged!=null && networkChanged()) throw new OperationCanceledException();
            if(expected!=null && expected.Connected) {
                var now=Inspect();
                CheckWeb(now);
                if(now.Internet) { progress("Интернет восстановился. VPN оставлен без изменений"); return; }
            }
            var names=Profiles();
            if(!names.Contains(target))
                throw new InvalidOperationException("Профиль не найден в WireSock");
            var before=Inspect();
            if(!before.ServiceUp || !before.Link || !before.SafeConfig || !before.Known || before.Transitional ||
                (before.Profile!="" && !before.Managed))
                throw new InvalidOperationException("Переключение отменено. Проверьте WireSock, сеть и настройки Kill Switch");
            if(expected!=null && (expected.Profile!=before.Profile || expected.Connected!=before.Connected)) {
                progress("Состояние VPN изменилось. Проверим заново"); return;
            }
            if(before.Connected && !before.Locked)
                throw new InvalidOperationException("Kill Switch не подтверждён. Подключение оставлено без изменений");
            // Do not begin recovery using a stale observation. Once disconnected, finish the reconnect.
            if(expected!=null && networkChanged!=null && networkChanged()) throw new OperationCanceledException();
            if(before.Connected) {
                progress("Отключаем текущий туннель с сохранением Kill Switch");
                // WireSock 3.x can return 2 even on a successful disconnect. Inspect actual state.
                Run("disconnect",12);
                Thread.Sleep(900);
                bool down=false;
                for(int i=0;i<6;i++) {
                    var r=Run("status",4);
                    var sample=new WireStatus();
                    if(r.Code==0 && Parse(r.Text,sample) && LockedAfterDisconnect(sample)) { down=true; break; }
                    Thread.Sleep(650);
                }
                if(!down) throw new InvalidOperationException("WireSock не подтвердил отключение с сохранением блокировки. Проверьте Kill Switch");
            }
            progress("Подключаем VPN · "+Label(target));
            var response=Run(arguments,32);
            Thread.Sleep(1200);
            WireStatus check=Inspect();
            if(!check.Connected || check.Profile!=target || !check.Locked)
                throw new InvalidOperationException("WireSock не подтвердил подключение и Kill Switch (код "+response.Code+")");
            progress("Туннель установлен · "+Label(target)+" · Kill Switch включён");
        }
    }
}
