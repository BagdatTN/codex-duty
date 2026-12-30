using System;
using System.IO;
using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Threading;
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

    // The status command has its own timeout. Also bound waits outside that command
    // (service lookup, network adapters, process creation) without piling up workers.
    internal sealed class StatusReader
    {
        Task<WireStatus> worker;
        readonly Stopwatch elapsed=new Stopwatch();
        internal async Task<WireStatus> Read(Func<WireStatus> inspect,int budgetMs)
        {
            if(worker!=null && !worker.IsCompleted) return Late();
            elapsed.Restart();
            var current=worker=Task.Run(inspect);
            if(await Task.WhenAny(current,Task.Delay(budgetMs))==current) return await current;
            ObserveLateResult(current);
            return Late();
        }
        async static void ObserveLateResult(Task<WireStatus> pending)
        {
            try { await pending.ConfigureAwait(false); }
            catch(Exception) { /* The timed-out observation has already been discarded. */ }
        }
        WireStatus Late()
        {
            return new WireStatus { TimedOut=true, Source="deadline",StatusMs=elapsed.ElapsedMilliseconds,
                Notice="Затянулась локальная проверка WireSock" };
        }
    }

    internal sealed class Engine : IDisposable
    {
        internal Settings Options;
        internal readonly Journal Log;
        internal ChatStatus App;
        internal StoreState Store=new StoreState();
        internal bool Updating { get { return Store.Installing || (Store.Hold(DateTime.UtcNow) && (App==null || !App.Alive)); } }
        internal WireStatus Vpn;
        internal DateTime ChatAt,VpnAt,LastVpnConfirmed;
        internal bool RetryVpn;
        internal bool NetworkSettling { get { return Vpn!=null && Vpn.Source=="network"; } }
        internal bool Rechecking { get { return (RetryVpn || NetworkSettling) && App!=null && App.Alive && !App.Unknown && App.Admin && App.Packaged; } }
        readonly StatusReader statusReader=new StatusReader();
        readonly Stopwatch uiClock=Stopwatch.StartNew(), vpnClock=new Stopwatch(), chatClock=new Stopwatch();
        long lastPulse,maxGap;
        internal bool CheckingWeb;
        internal int BusySeconds { get { return (int)(VpnBusy?vpnClock:chatClock).Elapsed.TotalSeconds; } }
        internal string BusyLabel { get { return Switching?"Смена VPN":VpnBusy?(CheckingWeb?"Сайты":"WireSock"):"ChatGPT"; } }
        internal string ChatNote="", VpnNote="";
        internal bool ChatBusy,VpnBusy,Switching,Closing;
        internal int Recoveries;
        internal Action Changed=delegate {};
        internal Action<string> Alert=delegate {};
        internal readonly DateTime Born=DateTime.Now;
        VpnPolicy vpnPolicy=new VpnPolicy();
        readonly ChatPolicy chatPolicy=new ChatPolicy();
        readonly StoreMonitor storeMonitor=new StoreMonitor();
        readonly ChatWatch chatWatch;
        readonly ReportSchedule reports=new ReportSchedule();
        internal readonly VpnSchedule Schedule=new VpnSchedule(DateTime.UtcNow);
        int exitSignal, observedExits;
        bool forceChat,addressWatch,availabilityWatch;
        Guid loggedStart,loggedFinish;
        bool storeWarning;
        DateTime nextChat,serviceLost,serviceRetry,webDue;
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
            if(!sample) {
                chatWatch=new ChatWatch(()=>Interlocked.Increment(ref exitSignal));
                if(!Wire.Enabled) return;
                try {
                    NetworkChange.NetworkAddressChanged+=OnAddress;
                    addressWatch=true;
                    NetworkChange.NetworkAvailabilityChanged+=OnAvailability;
                    availabilityWatch=true;
                } catch(Exception) { Log.Add("Сетевые уведомления Windows ограничены · плановые проверки продолжаются"); }
            }
        }
        void OnAddress(object sender,EventArgs e) { Schedule.NetworkChanged(); }
        void OnAvailability(object sender,NetworkAvailabilityEventArgs e) { Schedule.NetworkChanged(); }
        public void Dispose()
        {
            if(Closing) return;
            Closing=true;
            if(addressWatch) NetworkChange.NetworkAddressChanged-=OnAddress;
            if(availabilityWatch) NetworkChange.NetworkAvailabilityChanged-=OnAvailability;
            if(chatWatch!=null) chatWatch.Dispose();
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
            Report();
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
        internal void CheckSoon()
        {
            forceChat=true;
            if(Wire.Enabled) Schedule.Request();
        }
        internal void Tick()
        {
            if(sample || Closing) return;
            long pulse=uiClock.ElapsedMilliseconds;
            long gap=pulse-lastPulse;
            lastPulse=pulse;
            maxGap=Math.Max(gap,maxGap);
            if(gap>5000) Log.Add("Пауза между обновлениями интерфейса · "+(gap/1000)+" с"+
                (VpnBusy || ChatBusy?" · "+BusyLabel:""));
            if(wasPaused && !Options.Paused) Pause(0);
            DateTime utc=DateTime.UtcNow;
            int exits=Volatile.Read(ref exitSignal);
            bool urgent=forceChat || exits!=observedExits;
            if(!ChatBusy && (urgent || utc>=nextChat)) {
                observedExits=exits;
                forceChat=false;
                InspectChat(urgent);
            }
            if(VpnDue(utc)) InspectVpn(null);
            if(reports.Overdue(utc) && (reports.Writes!=0 || pulse>=75000)) Report();
        }
        internal bool VpnDue(DateTime utc) { return Wire.Enabled && !VpnBusy && Schedule.Due(utc); }
        internal void Report(bool heartbeat=false,bool force=false)
        {
            if(sample) return;
            try {
                string path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Data","status.txt");
                var utc=DateTime.UtcNow;
                var fields=new[]{"mode="+Installation.Mode,"chat="+(App==null?"pending":App.Description),"chatPid="+(App==null?0:App.Pid),
                    "appearance="+Options.Look,"theme="+(Theme.Dark?"Dark":"Light"),
                    "mark="+Marks.Names[Options.Mark],"storeLog="+(Store.Unavailable?"unavailable":"ok"),
                    "storeInstalling="+Store.Installing,"storeWaitUntil="+(Store.Hold(DateTime.UtcNow) && !Store.Installing?Store.ReadyAt.ToLocalTime().ToString("s"):""),
                    "vpn="+(!Wire.Enabled?"disabled":Vpn==null?"pending":Vpn.Known?Vpn.Country:"unknown"),"vpnKnown="+(Vpn!=null && Vpn.Known),
                    "vpnSource="+(Vpn==null?"":Vpn.Source),"vpnRetry="+RetryVpn,
                    "connected="+(Vpn==null || !Vpn.Known?"unknown":Vpn.Connected.ToString()),
                    "killSwitch="+(Vpn==null || !Vpn.Known?"unknown":Vpn.Locked.ToString()),"chatHttp="+(Vpn==null?0:Vpn.ChatCode),
                    "webHttp="+(Vpn==null?"0":Vpn.WebSkipped?"skipped":Vpn.WebCode.ToString()),"paused="+Options.Paused,
                    "chatAuto="+Options.ChatAuto,"vpnAuto="+Options.VpnAuto,"failover="+Options.Failover,
                    "primary="+(Wire.Enabled?Wire.Label(Options.Primary):""),"recoveries="+Recoveries,
                    "chatNote="+ChatNote,"vpnNote="+VpnNote,"switching="+Switching};
                string key=String.Join("\n",fields);
                if(!reports.Due(utc,key,heartbeat,force)) return;
                var timing=new[]{"guardian="+Born.ToString("s"),"updated="+utc.ToLocalTime().ToString("s"),
                    "chatAt="+ChatAt.ToString("s"),"vpnAt="+(Wire.Enabled?VpnAt.ToString("s"):"disabled"),
                    "chatFullChecks="+chatWatch.FullChecks,"chatFastChecks="+chatWatch.FastChecks,"chatExits="+observedExits,
                    "vpnStatusMs="+(Vpn==null?0:Vpn.StatusMs),"vpnStage="+(VpnBusy?BusyLabel:"idle"),
                    "vpnLastConfirmed="+(LastVpnConfirmed.Year>1?LastVpnConfirmed.ToString("s"):""),
                    "vpnNext="+(Wire.Enabled?Schedule.Next.ToLocalTime().ToString("s"):"disabled"),"vpnIntervalSec="+Schedule.Interval,
                    "vpnReason="+(Wire.Enabled?Schedule.Reason:"disabled"),"vpnChecks="+Schedule.Checks,"networkChanges="+Schedule.Changes,
                    "networkEvents="+(addressWatch && availabilityWatch),
                    "uiMaxIntervalMs="+maxGap,"reportWrites="+(reports.Writes+1)};
                File.WriteAllLines(path,timing.Concat(fields),Encoding.UTF8);
                reports.Saved(utc,key);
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
        async void InspectChat(bool forceFull)
        {
            ChatBusy=true; chatClock.Restart();
            nextChat=DateTime.UtcNow.AddSeconds(30);
            try {
                var store=await Task.Run(()=>storeMonitor.Poll());
                if(Closing) return;
                var app=await Task.Run(()=>chatWatch.Inspect(forceFull));
                if(Closing) return;
                App=app;
                ObserveStore(store,DateTime.UtcNow);
                ChatAt=DateTime.Now;
                if(!store.Hold(DateTime.UtcNow)) {
                    if(app.Alive && app.Packaged && app.Admin && !app.Unknown)
                        nextChat=Schedule.StaggerChat(nextChat);
                    else nextChat=DateTime.UtcNow.AddSeconds(30);
                }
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
                    if(Closing) return;
                    var check=await Task.Run(()=>chatWatch.Inspect(true));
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
            } finally { chatClock.Stop(); ChatBusy=false; if(!Closing) { Report(!Wire.Enabled,forceFull); Changed(); } }
        }
        internal void Manual(string target)
        {
            if(Wire.HasBackup && !VpnBusy && !Closing && Wire.Allowed(target)) {
                vpnPolicy.Reset(); InspectVpn(target);
            }
        }
        async Task<WireStatus> SampleNetwork(bool force,Func<WireStatus> inspect,Action<WireStatus> web)
        {
            var s=await statusReader.Read(inspect,(Wire.StatusSeconds+5)*1000);
            if(Closing || (!Switching && Schedule.Pending)) return s;
            if(!Wire.CanProbe(s)) { webDue=DateTime.MinValue; return s; }
            if(force || Vpn==null || s.Profile!=Vpn.Profile || !Wire.CanProbe(Vpn) || DateTime.UtcNow>=webDue) {
                CheckingWeb=true;
                try { await Task.Run(()=>web(s)); }
                finally { CheckingWeb=false; }
                webDue=DateTime.UtcNow.AddSeconds(VpnSchedule.Healthy(s)?50:4);
            } else {
                s.Internet=Vpn.Internet; s.OpenAi=Vpn.OpenAi; s.ChatCode=Vpn.ChatCode; s.WebCode=Vpn.WebCode; s.WebSkipped=Vpn.WebSkipped;
            }
            return s;
        }
        internal void RecordVpn(WireStatus s)
        {
            // One prompt retry after a missing reply. Never let an old status drive recovery.
            bool firstMiss=s.TimedOut && (Vpn==null || !Vpn.TimedOut);
            RetryVpn=firstMiss && !Switching && s.Link && s.ServiceUp && s.SafeConfig && s.Managed &&
                (Vpn==null || (Vpn.Known && Vpn.Connected && Vpn.Locked && Vpn.SafeConfig && Vpn.OpenAi &&
                 Vpn.Profile==s.Profile && DateTime.Now-LastVpnConfirmed<TimeSpan.FromSeconds(90)));
            if(s.Known && s.StatusMs>=7000 && (Vpn==null || !Vpn.Known || Vpn.StatusMs<7000))
                Log.Add("WireSock ответил с задержкой · "+Math.Round(s.StatusMs/1000.0,1)+" с");
            Vpn=s; VpnAt=DateTime.Now;
            if(s.Known) LastVpnConfirmed=VpnAt;
            string state=s.TimedOut?s.Notice+(firstMiss && !Switching?" · повтор через 5 с":" · статус VPN неизвестен"):
               !s.ServiceUp?"Служба WireSock недоступна":!s.Link?"Нет сети Wi-Fi или Ethernet":
               !s.Known?s.Notice:!s.Connected?"VPN отключён":!s.Managed?"Другой профиль · только наблюдение":
               !s.SafeConfig || !s.Locked?"VPN · блокировка сети не подтверждена":
               "VPN · "+s.Country+(s.Locked?" · Kill Switch включён":" · блокировка не подтверждена")+
               (!s.Internet?" · нет интернета":s.OpenAi?" · ChatGPT доступен":" · нет ответа ChatGPT");
            Note(ref prevVpn,state);
        }
        async void InspectVpn(string requested)
        {
            if(sample || !Wire.Enabled) return;
            await CheckVpn(requested,Wire.Inspect,s=>{
                if(!Switching && Schedule.Reason=="periodic" && Wire.CanProbe(s))
                    Wire.CheckRoutine(s);
                else Wire.CheckWeb(s);
            });
        }
        internal async Task CheckVpn(string requested,Func<WireStatus> inspect,Action<WireStatus> web)
        {
            if(!Wire.Enabled || VpnBusy || Closing || (requested!=null && (sample || !Wire.HasBackup || !Wire.Allowed(requested)))) return;
            VpnBusy=true; vpnClock.Restart();
            bool force=Schedule.Begin(DateTime.UtcNow);
            bool promptRetry=false;
            WireStatus outcome=null;
            int epoch=revision;
            WireStatus expected=null;
            var priorPolicy=vpnPolicy;
            try {
                if(requested==null) {
                    var s=await SampleNetwork(force,inspect,web);
                    // Do not recover a tunnel using a result collected across a network change.
                    if(Closing || Schedule.Pending) return;
                    outcome=s;
                    promptRetry=s.TimedOut && (Vpn==null || !Vpn.TimedOut);
                    RecordVpn(s);
                    bool active=!sample && epoch==revision && Options.VpnAuto && !Options.Paused;
                    var utc=DateTime.UtcNow;
                    if(!s.ServiceUp && active && s.Managed && s.SafeConfig) {
                        if(serviceLost==DateTime.MinValue) serviceLost=utc;
                        if(utc>=serviceLost.AddMinutes(2) && utc>=serviceRetry && !Schedule.Pending) {
                            bool attempted=false;
                            try {
                                await Task.Run(()=>{
                                    if(Schedule.Pending || epoch!=Volatile.Read(ref revision)) return;
                                    attempted=true;
                                    Wire.RestartStoppedService();
                                });
                            } finally {
                                // A canceled observation must not consume the service retry window.
                                if(attempted) serviceRetry=DateTime.UtcNow.AddMinutes(10);
                            }
                            if(!attempted) return;
                            Log.Add("Проверили запуск службы WireSock");
                            promptRetry=true;
                        }
                    } else { serviceLost=DateTime.MinValue; }
                    bool other=s.Profile!="" && !s.Managed;
                    bool allowed=active && s.ServiceUp && !s.Transitional && !other && s.SafeConfig && (!s.Connected || (s.Managed && s.Locked));
                    bool isBackup=Wire.HasBackup && s.Profile==Wire.Other(Options.Primary);
                    if(Schedule.Pending || Closing || epoch!=revision) return;
                    var decision=priorPolicy.Copy();
                    var action=decision.Step(utc,allowed,Wire.HasBackup && Options.Failover,s.Known,s.Link,s.Connected,isBackup,s.Internet,s.OpenAi);
                    if(Schedule.Pending) return;
                    vpnPolicy=decision;
                    VpnNote=s.TimedOut?s.Notice:other?"Неизвестный профиль. Только наблюдение":!s.SafeConfig?"Проверьте настройки Kill Switch":
                       s.Connected && !s.Locked?"Блокировка сети не подтверждена":s.Notice.Length>0?s.Notice:vpnPolicy.Detail;
                    if(action==VpnAction.None || !allowed || !s.Known || Options.Paused || !Options.VpnAuto || Closing || revision!=epoch) return;
                    expected=s;
                    requested=action==VpnAction.SwitchToBackup ? Wire.Other(Options.Primary) :
                       action==VpnAction.ReturnToPrimary ? Options.Primary : s.Managed ? s.Profile : Options.Primary;
                    Log.Add("Восстановление VPN · "+Wire.Label(requested));
                } else Log.Add("Ручное переключение · "+Wire.Label(requested));
                if(!Wire.Allowed(requested)) return;
                Switching=true; VpnNote="Подключаем VPN · "+Wire.Label(requested);
                Report(); Changed();
                var progress=new Progress<string>(m=>{ if(!Closing) {Log.Add(m); VpnNote=m; Changed();}});
                await Task.Run(()=>Wire.Connect(requested,((IProgress<string>)progress).Report,expected,()=>Schedule.Pending));
                var after=await SampleNetwork(true,inspect,web);
                if(Closing) return;
                outcome=after;
                RecordVpn(after);
                VpnNote=!after.Known?after.Notice:after.Internet?"":"Ожидаем доступ к интернету";
                lastServiceError=null;
                Alert(after.Known?"VPN · "+after.Country+(after.OpenAi?" · ChatGPT доступен":" · проверяем доступ к ChatGPT"):"Ожидаем подтверждение от WireSock");
            } catch(Exception ex) {
                if(ex is OperationCanceledException && expected!=null && Schedule.Pending) {
                    if(revision==epoch) vpnPolicy=priorPolicy;
                    return;
                }
                RetryVpn=false;
                VpnNote="Сбой WireSock. Подробности в журнале";
                string error="WireSock · "+ex.Message;
                if(lastServiceError!=error) { Log.Add(error); lastServiceError=error; Alert("Проверьте WireSock. Подробности в журнале дежурства"); }
                Vpn=new WireStatus { Source="error", Notice=VpnNote };
                outcome=Vpn;
                webDue=DateTime.MinValue;
            } finally {
                if(Schedule.Pending && !Closing) {
                    // A busy network can invalidate several consecutive probes. Never
                    // leave an old green status on screen while waiting for a fresh one.
                    RetryVpn=false;
                    webDue=DateTime.MinValue;
                    VpnNote="Сеть изменилась · уточняю статус VPN";
                    Vpn=new WireStatus { Source="network", Notice=VpnNote };
                    outcome=null;
                }
                Schedule.Complete(DateTime.UtcNow,outcome,promptRetry);
                vpnClock.Stop(); Switching=false; VpnBusy=false;
                if(!Closing) { Report(true,force); Changed(); }
            }
        }
    }
}
