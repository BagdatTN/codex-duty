using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Collections.Generic;
using Microsoft.Win32;

namespace Guardian
{
    internal sealed class Settings
    {
        internal bool ChatAuto=true, VpnAuto=Wire.Enabled, Failover=Wire.HasBackup, SecondFirst=false;
        internal int Mark=3;
        internal Appearance Look=Appearance.System;
        internal DateTime PauseUntil=DateTime.MinValue;
        internal string Primary { get { return Wire.HasBackup && SecondFirst ? Wire.Second : Wire.First; } }
        internal bool Paused { get { return PauseUntil>DateTime.UtcNow; } }
        internal static Settings Read()
        {
            var s=new Settings();
            using(var key=Registry.CurrentUser.OpenSubKey(@"Software\CodexGuardian")) {
                if(key==null) return s;
                s.ChatAuto=Object.Equals(key.GetValue("ChatAuto",1),1);
                s.VpnAuto=Wire.Enabled && Object.Equals(key.GetValue("VpnAuto",1),1);
                s.Failover=Wire.HasBackup && Object.Equals(key.GetValue("Failover",1),1);
                s.SecondFirst=Wire.HasBackup && Object.Equals(key.GetValue("ProfileRevision"),Installation.Revision)
                    && Object.Equals(key.GetValue("SecondFirst",0),1);
                int preference;
                if(Int32.TryParse(Convert.ToString(key.GetValue("Appearance",0)),out preference) && preference>=0 && preference<=2)
                    s.Look=(Appearance)preference;
                int variant;
                if(Int32.TryParse(Convert.ToString(key.GetValue("Mark",3)),out variant) && variant>=0 && variant<Marks.Names.Length) s.Mark=variant;
                long ticks;
                if(Int64.TryParse(Convert.ToString(key.GetValue("PauseUntil",0)),out ticks) && ticks>DateTime.UtcNow.Ticks && ticks<=DateTime.UtcNow.AddDays(1).Ticks)
                    s.PauseUntil=new DateTime(ticks,DateTimeKind.Utc);
            }
            return s;
        }
        internal void Save()
        {
            using(var key=Registry.CurrentUser.CreateSubKey(@"Software\CodexGuardian")) {
                key.SetValue("ChatAuto",ChatAuto?1:0);
                if(Wire.Enabled) key.SetValue("VpnAuto",VpnAuto?1:0);
                if(Wire.HasBackup) {
                    key.SetValue("Failover",Failover?1:0);
                    key.SetValue("ProfileRevision",Installation.Revision,RegistryValueKind.QWord);
                    key.SetValue("SecondFirst",SecondFirst?1:0);
                }
                key.SetValue("Mark",Mark);
                key.SetValue("PauseUntil",PauseUntil.Ticks,RegistryValueKind.QWord);
            }
        }
    }

    internal sealed class Journal
    {
        readonly string file;
        internal readonly List<string> Lines=new List<string>();
        internal Journal(bool sample)
        {
            if(sample) return;
            file=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Data","events.log");
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                if(File.Exists(file)) Lines.AddRange(File.ReadAllLines(file,Encoding.UTF8).Reverse().Take(150).Select(DisplayEntry));
            } catch(IOException) {}
        }
        // Keep the original log intact when displaying entries written before the rename.
        static string DisplayEntry(string line)
        {
            return line.Replace("Guardian запущен","Дежурный заступил на пост")
                .Replace("Guardian остановлен","Дежурство завершено")
                .Replace("Ошибка Guardian","Ошибка программы");
        }
        internal void Add(string message)
        {
            string line=DateTime.Now.ToString("dd.MM  HH:mm:ss")+"   "+message.Replace('\n',' ').Replace('\r',' ');
            Lines.Insert(0,line);
            if(Lines.Count>150) Lines.RemoveAt(Lines.Count-1);
            if(file==null) return;
            try {
                if(File.Exists(file) && new FileInfo(file).Length>262144) {
                    if(File.Exists(file+".1")) File.Delete(file+".1");
                    File.Move(file,file+".1");
                }
                File.AppendAllText(file,line+Environment.NewLine,new UTF8Encoding(false));
            } catch(IOException) {} catch(UnauthorizedAccessException) {}
        }
    }

    internal sealed class Engine
    {
        internal Settings Options;
        internal readonly Journal Log;
        internal ChatStatus App;
        internal StoreState Store=new StoreState();
        internal bool Updating { get { return Store.Installing || (Store.Hold(DateTime.UtcNow) && (App==null || !App.Alive)); } }
        internal WireStatus Vpn;
        internal DateTime ChatAt,VpnAt;
        internal string ChatNote="", VpnNote="";
        internal bool ChatBusy,VpnBusy,Switching,Closing;
        internal int Recoveries;
        internal Action Changed=delegate {};
        internal Action<string> Alert=delegate {};
        internal readonly DateTime Born=DateTime.Now;
        readonly VpnPolicy vpnPolicy=new VpnPolicy();
        readonly ChatPolicy chatPolicy=new ChatPolicy();
        readonly StoreMonitor storeMonitor=new StoreMonitor();
        Guid loggedStart,loggedFinish;
        bool storeWarning;
        DateTime nextChat,nextVpn,serviceLost,serviceRetry,webDue,lastReport;
        string prevChat,prevVpn,lastServiceError;
        bool pendingStart,wasPaused;
        readonly bool sample;
        internal bool IsPreview { get { return sample; } }
        int revision;
        public Engine(bool preview)
        {
            sample=preview;
            Options=sample?new Settings():Settings.Read();
            wasPaused=Options.Paused;
            Log=new Journal(sample);
            Log.Add("Дежурный заступил на пост");
        }

        internal void Configure(string message)
        {
            revision++;
            if(!sample) Options.Save();
            Log.Add(message);
            wasPaused=Options.Paused;
            vpnPolicy.Reset();
            chatPolicy.ShouldLaunch(DateTime.UtcNow,false,false,false);
            ChatNote=VpnNote="";
            CheckSoon();
            Changed();
        }
        internal void ChooseAppearance(Appearance choice)
        {
            if(choice==Options.Look || !Enum.IsDefined(typeof(Appearance),choice)) return;
            if(!sample) using(var key=Registry.CurrentUser.CreateSubKey(@"Software\CodexGuardian"))
                key.SetValue("Appearance",(int)choice);
            Options.Look=choice;
        }
        internal void ChooseMark(int mark)
        {
            if(mark==Options.Mark || mark<0 || mark>=Marks.Names.Length) return;
            Options.Mark=mark;
            if(!sample) Options.Save();
            Log.Add("Значок · "+Marks.Names[mark]);
            Report(); Changed();
        }
        internal void Pause(int minutes)
        {
            Options.PauseUntil=minutes>0?DateTime.UtcNow.AddMinutes(minutes):DateTime.MinValue;
            Configure(minutes>0?"Восстановление приостановлено на "+minutes+" мин":"Автовосстановление возобновлено");
        }
        internal void CheckSoon() { nextChat=nextVpn=webDue=DateTime.MinValue; }
        internal void Tick()
        {
            if(sample || Closing) return;
            if(wasPaused && !Options.Paused) Pause(0);
            DateTime utc=DateTime.UtcNow;
            if(!ChatBusy && utc>=nextChat) InspectChat();
            if(VpnDue(utc)) InspectVpn(null);
            if((utc-lastReport).TotalSeconds>30) { Report(); lastReport=utc; }
        }
        internal bool VpnDue(DateTime utc) { return Wire.Enabled && !VpnBusy && utc>=nextVpn; }
        internal void Report()
        {
            if(sample) return;
            try {
                string path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Data","status.txt");
                var lines=new[]{"guardian="+Born.ToString("s"),"updated="+DateTime.Now.ToString("s"),
                    "mode="+Installation.Mode,"chatAt="+ChatAt.ToString("s"),"vpnAt="+(Wire.Enabled?VpnAt.ToString("s"):"disabled"),
                    "chat="+(App==null?"pending":App.Description),"chatPid="+(App==null?0:App.Pid),
                    "mark="+Marks.Names[Options.Mark],"storeLog="+(Store.Unavailable?"unavailable":"ok"),
                    "storeInstalling="+Store.Installing,"storeWaitUntil="+(Store.Hold(DateTime.UtcNow) && !Store.Installing?Store.ReadyAt.ToLocalTime().ToString("s"):""),
                    "vpn="+(!Wire.Enabled?"disabled":Vpn==null?"pending":Vpn.Country),"connected="+(Vpn!=null && Vpn.Connected),
                    "killSwitch="+(Vpn!=null && Vpn.Locked),"chatHttp="+(Vpn==null?0:Vpn.ChatCode),
                    "webHttp="+(Vpn==null?0:Vpn.WebCode),"paused="+Options.Paused,
                    "chatAuto="+Options.ChatAuto,"vpnAuto="+Options.VpnAuto,"failover="+Options.Failover,
                    "primary="+(Wire.Enabled?Wire.Label(Options.Primary):""),"recoveries="+Recoveries,
                    "chatNote="+ChatNote,"vpnNote="+VpnNote,"switching="+Switching};
                File.WriteAllLines(path,lines,Encoding.UTF8);
            } catch(IOException) {} catch(UnauthorizedAccessException) {}
        }
        void Note(ref string previous,string current)
        {
            if(previous!=current && current.Length>0) Log.Add(current);
            previous=current;
        }
        void ObserveStore(StoreState state,DateTime now)
        {
            Store=state;
            if(state.Unavailable!=storeWarning) {
                Log.Add(state.Unavailable?"Журнал установки Windows недоступен. Увеличено время ожидания":"Доступ к журналу установки восстановлен");
                storeWarning=state.Unavailable;
            }
            bool recent=state.Installing || (state.Ended!=DateTime.MinValue && now-state.Ended<TimeSpan.FromSeconds(90));
            if(recent && state.Started!=DateTime.MinValue && loggedStart!=state.Id) {
                loggedStart=state.Id;
                Log.Add("Windows начала обновление ChatGPT в "+state.Started.ToLocalTime().ToString("HH:mm:ss"));
            }
            if(recent && !state.Installing && loggedFinish!=state.Id) {
                loggedFinish=state.Id;
                string reason=state.Expired?"Нет подтверждения окончания за 30 минут":state.Failed?"Установка ChatGPT завершилась с ошибкой":"Обновление ChatGPT завершено";
                Log.Add(reason+" · ждём самостоятельного запуска до "+state.ReadyAt.ToLocalTime().ToString("HH:mm:ss"));
            }
            if(state.Hold(now)) nextChat=state.Next(now);
        }
        async void InspectChat()
        {
            ChatBusy=true;
            nextChat=DateTime.UtcNow.AddSeconds(30);
            try {
                var store=await Task.Run(()=>storeMonitor.Poll());
                var app=await Task.Run(()=>Chat.Inspect());
                if(Closing) return;
                App=app;
                ObserveStore(store,DateTime.UtcNow);
                ChatAt=DateTime.Now;
                bool active=Options.ChatAuto && !Options.Paused;
                string state=app.Unknown ? "Не удалось проверить ChatGPT" : app.Alive?"ChatGPT работает · "+app.Description:"ChatGPT закрыт";
                Note(ref prevChat,state);
                if(pendingStart && app.Alive && app.Admin && app.Packaged) {
                    Recoveries++; pendingStart=false; Log.Add("Запуск ChatGPT подтверждён"); Alert("ChatGPT снова работает с правами администратора");
                }
                bool launch=chatPolicy.ShouldLaunch(DateTime.UtcNow,active,app.Alive,app.Unknown,store);
                ChatNote=chatPolicy.Detail;
                if(!active) pendingStart=false;
                if(launch && !Closing && Options.ChatAuto && !Options.Paused) {
                    // Recheck immediately before launching in case a Store update already relaunched the app.
                    var latest=await Task.Run(()=>storeMonitor.Poll());
                    var check=await Task.Run(()=>Chat.Inspect());
                    if(Closing) return;
                    var now=DateTime.UtcNow;
                    ObserveStore(latest,now);
                    App=check;
                    if(latest.Hold(now) || (!store.Unavailable && latest.Unavailable)) {
                        chatPolicy.ShouldLaunch(now,false,false,false);
                        chatPolicy.ShouldLaunch(now,Options.ChatAuto && !Options.Paused,check.Alive,check.Unknown,latest);
                        ChatNote=chatPolicy.Detail;
                    } else if(!check.Alive && !check.Unknown && Options.ChatAuto && !Options.Paused) {
                        Log.Add("Восстанавливаем ChatGPT");
                        await Task.Run(()=>Chat.StartVerified(false));
                        pendingStart=true; nextChat=DateTime.UtcNow.AddSeconds(12);
                    } else { App=check; ChatNote=""; }
                }
            } catch(Exception ex) {
                ChatNote="Ошибка проверки или запуска";
                Note(ref prevChat,"ChatGPT · "+ex.Message);
            } finally { ChatBusy=false; if(!Closing) { Report(); Changed(); } }
        }
        internal void Manual(string target)
        {
            if(Wire.HasBackup && !VpnBusy && !Closing && Wire.Allowed(target)) {
                vpnPolicy.Reset(); InspectVpn(target);
            }
        }
        async Task<WireStatus> SampleNetwork(bool force)
        {
            var s=await Task.Run(()=>Wire.Inspect());
            if(!Wire.CanProbe(s)) {
                webDue=DateTime.MinValue;
                return s;
            }
            if(force || Vpn==null || s.Profile!=Vpn.Profile || !Wire.CanProbe(Vpn) || DateTime.UtcNow>=webDue) {
                await Task.Run(()=>Wire.CheckWeb(s));
                webDue=DateTime.UtcNow.AddSeconds(s.OpenAi && s.Connected ? 80:20);
            } else {
                s.Internet=Vpn.Internet; s.OpenAi=Vpn.OpenAi; s.ChatCode=Vpn.ChatCode; s.WebCode=Vpn.WebCode;
            }
            return s;
        }
        internal void RecordVpn(WireStatus s)
        {
            Vpn=s; VpnAt=DateTime.Now;
            string state=!s.ServiceUp?"Служба WireSock недоступна":!s.Link?"Нет сети Wi-Fi или Ethernet":
               !s.Known?"WireSock не сообщил состояние":!s.Connected?"VPN отключён":
               "VPN · "+s.Country+(s.Locked?" · Kill Switch включён":" · блокировка не подтверждена")+
               (!s.Internet?" · нет интернета":s.OpenAi?" · ChatGPT доступен":" · нет ответа ChatGPT");
            Note(ref prevVpn,state);
        }
        async void InspectVpn(string requested)
        {
            if(!Wire.Enabled) return;
            VpnBusy=true;
            nextVpn=DateTime.UtcNow.AddSeconds(30);
            int epoch=revision;
            WireStatus expected=null;
            try {
                if(requested==null) {
                    var s=await SampleNetwork(false);
                    if(Closing) return;
                    RecordVpn(s);
                    bool active=epoch==revision && Options.VpnAuto && !Options.Paused;
                    var utc=DateTime.UtcNow;
                    if(!s.ServiceUp && active && s.Managed && s.SafeConfig) {
                        if(serviceLost==DateTime.MinValue) serviceLost=utc;
                        if(utc>=serviceLost.AddMinutes(2) && utc>=serviceRetry) {
                            serviceRetry=utc.AddMinutes(10);
                            Log.Add("Пробуем запустить службу WireSock");
                            await Task.Run(()=>Wire.RestartStoppedService());
                            nextVpn=DateTime.UtcNow.AddSeconds(5);
                        }
                    } else { serviceLost=DateTime.MinValue; }
                    bool other=s.Profile!="" && !s.Managed;
                    bool allowed=active && s.ServiceUp && !s.Transitional && !other && s.SafeConfig && (!s.Connected || (s.Managed && s.Locked));
                    bool isBackup=Wire.HasBackup && s.Profile==Wire.Other(Options.Primary);
                    var action=vpnPolicy.Step(utc,allowed,Wire.HasBackup && Options.Failover,s.Known,s.Link,s.Connected,isBackup,s.Internet,s.OpenAi);
                    VpnNote=other?"Неизвестный профиль. Только наблюдение":!s.SafeConfig?"Проверьте настройки Kill Switch":
                       s.Connected && !s.Locked?"Блокировка сети не подтверждена":s.Notice.Length>0?s.Notice:vpnPolicy.Detail;
                    if(action==VpnAction.None || !allowed || !s.Known || Options.Paused || !Options.VpnAuto || Closing || revision!=epoch) return;
                    expected=s;
                    requested=action==VpnAction.SwitchToBackup ? Wire.Other(Options.Primary) :
                       action==VpnAction.ReturnToPrimary ? Options.Primary : s.Managed ? s.Profile : Options.Primary;
                    Log.Add("Восстановление VPN · "+Wire.Label(requested));
                } else Log.Add("Ручное переключение · "+Wire.Label(requested));
                if(!Wire.Allowed(requested)) return;
                Switching=true; Report(); VpnNote="Подключаем VPN · "+Wire.Label(requested);
                Changed();
                var progress=new Progress<string>(m=>{ if(!Closing) {Log.Add(m); VpnNote=m; Changed();}});
                await Task.Run(()=>Wire.Connect(requested,((IProgress<string>)progress).Report,expected));
                var after=await SampleNetwork(true);
                if(Closing) return;
                RecordVpn(after);
                VpnNote=after.Internet?"":"Ожидаем доступ к интернету";
                lastServiceError=null;
                Alert("VPN · "+after.Country+(after.OpenAi?" · ChatGPT доступен":" · проверяем доступ к ChatGPT"));
                nextVpn=DateTime.UtcNow.AddSeconds(25);
            } catch(Exception ex) {
                VpnNote="Сбой WireSock. Подробности в журнале";
                string error="WireSock · "+ex.Message;
                if(lastServiceError!=error) { Log.Add(error); lastServiceError=error; Alert("Проверьте WireSock. Подробности в журнале дежурства"); }
                if(Switching) { Vpn=null; webDue=DateTime.MinValue; }
                nextVpn=DateTime.UtcNow.AddSeconds(15);
            } finally {
                Switching=false; VpnBusy=false;
                if(!Closing) { Report(); Changed(); }
            }
        }
    }
}
