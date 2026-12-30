using System;
using System.Threading;
using System.Threading.Tasks;

namespace Guardian
{
    internal static class ScheduleTests
    {
        static int tests;
        static void Check(bool ok,string label)
        {
            tests++;
            if(!ok) throw new InvalidOperationException(label);
        }
        static WireStatus Healthy()
        {
            return new WireStatus { Profile=Wire.First,Known=true,Connected=true,ServiceUp=true,SafeConfig=true,
                Locked=true,Link=true,Internet=true,OpenAi=true,Source="CLI",ChatCode=200,WebCode=200 };
        }
        static void Cadence()
        {
            var t=new DateTime(2026,1,1,0,0,0,DateTimeKind.Utc);
            var s=new VpnSchedule(t);
            Check(!s.Due(t) && s.Due(t.AddSeconds(5)),"offset at startup");
            t=t.AddSeconds(5);
            Check(!s.Begin(t) && s.Reason=="startup","first probe");
            s.Complete(t.AddSeconds(3),Healthy(),false);
            Check(!s.Due(t.AddSeconds(59)) && s.Due(t.AddSeconds(60)) && s.Interval==60,"stable once a minute");
            Check(s.StaggerChat(t.AddSeconds(61))==t.AddSeconds(65),"separate ordinary checks");
            Check(s.StaggerChat(t.AddSeconds(30))==t.AddSeconds(30),"leave unrelated scan alone");
            t=t.AddSeconds(9);
            for(int i=0;i<20;i++) s.NetworkChanged();
            Check(s.Due(t) && s.Begin(t) && !s.Pending && s.Changes==20 && s.Checks==2,"event burst coalesced");
            s.NetworkChanged();
            s.Complete(t.AddSeconds(1),Healthy(),false);
            Check(s.Pending && !s.Due(t.AddSeconds(2)) && s.Due(t.AddSeconds(5)),"change during probe retained");
            t=t.AddSeconds(5);
            Check(s.Begin(t) && s.Reason=="network","repeat refresh after link settles");
            s.Complete(t.AddSeconds(12),new WireStatus { TimedOut=true },true);
            Check(!s.Due(t.AddSeconds(16)) && s.Due(t.AddSeconds(17)),"first timeout waits 5 s from completion");
            t=t.AddSeconds(17);
            s.Begin(t);
            s.Complete(t.AddSeconds(12),new WireStatus { TimedOut=true },false);
            Check(!s.Due(t.AddSeconds(21)) && s.Due(t.AddSeconds(22)),"repeated timeout does not spin");
            s.Request();
            Check(s.Due(t.AddSeconds(13)) && s.Begin(t.AddSeconds(13)) && s.Reason=="manual","manual check takes precedence");
            foreach(Action<WireStatus> fault in new Action<WireStatus>[] {
                a=>a.Known=false, a=>a.Connected=false, a=>a.Locked=false, a=>a.Link=false, a=>a.Internet=false,
                a=>a.OpenAi=false, a=>a.ServiceUp=false, a=>a.SafeConfig=false, a=>a.Transitional=true, a=>a.Profile="other"
            }) {
                var broken=Healthy(); fault(broken);
                s.Complete(t,broken,false);
                Check(s.Interval==10 && s.Next==t.AddSeconds(10),"failed observation is never stable");
            }
            s.Begin(t); s.Complete(t.AddSeconds(1),Healthy(),false);
            Check(!s.Due(t.AddSeconds(59)) && s.Due(t.AddSeconds(60)),"normal cadence restored");
        }
        static void Reporting()
        {
            DateTime t=DateTime.UtcNow;
            var r=new ReportSchedule();
            Check(r.Due(t,"healthy",false,false),"write initial state");
            r.Saved(t,"healthy");
            Check(!r.Due(t.AddSeconds(30),"healthy",false,false),"skip unchanged chat check");
            Check(!r.Due(t.AddSeconds(10),"healthy",true,false),"skip duplicate VPN status");
            Check(r.Due(t.AddSeconds(3),"failed",false,false),"report failures immediately");
            Check(r.Due(t.AddSeconds(1),"healthy",false,true),"manual report");
            Check(r.Due(t.AddSeconds(60),"healthy",true,false),"periodic heartbeat");
            Check(!r.Overdue(t.AddSeconds(74)) && r.Overdue(t.AddSeconds(75)),"allow stalled probe diagnostics");
            Check(r.Due(t.AddSeconds(-1),"healthy",false,false),"clock adjustment");
            Check(r.Writes==1,"failed writes never advance the schedule");
        }
        static async Task Deadline()
        {
            var reader=new StatusReader();
            int starts=0;
            using(var started=new ManualResetEventSlim())
            using(var release=new ManualResetEventSlim()) {
                Func<WireStatus> slow=()=>{
                    Interlocked.Increment(ref starts);started.Set();release.Wait(6000);return Healthy();
                };
                var first=reader.Read(slow,150);
                Check(started.Wait(3000),"local status worker started");
                var timeout=await first;
                Check(timeout.TimedOut && !timeout.Known && timeout.Source=="deadline","bound complete observation");
                var again=await reader.Read(slow,150);
                Check(again.TimedOut && starts==1,"stuck worker never overlaps another observation");
                release.Set();
                var next=new WireStatus{Source="fresh"};
                WireStatus observed=null;
                for(int i=0;i<100 && observed!=next;i++) {
                    await Task.Delay(20);
                    observed=await reader.Read(()=>next,2000);
                }
                Check(observed==next,"discard late output and obtain a new result");
            }
        }
        static async Task NetworkRace()
        {
            using(var e=new Engine(true))
            using(var wait=new ManualResetEventSlim()) {
                int web=0, probes=0;
                Action<WireStatus> check=s=>{web++;};
                Func<WireStatus> probe=()=>{Interlocked.Increment(ref probes); return Healthy();};
                await e.CheckVpn(null,probe,check);
                var last=e.Vpn;
                Check(web==1 && probes==1 && e.Schedule.Interval==60,"first complete observation");
                e.Schedule.NetworkChanged();
                var blocked=e.CheckVpn(null,()=>{wait.Wait(8000);return probe();},check);
                Check(e.VpnBusy && !blocked.IsCompleted,"slow probe runs off thread");
                e.Schedule.NetworkChanged();
                await e.CheckVpn(null,probe,check);
                wait.Set(); await blocked;
                Check(e.Vpn!=last && !e.Vpn.Known && e.NetworkSettling && web==1 && probes==2 && e.Schedule.Pending && !e.Switching,
                    "stale result discarded without HTTP, overlap, or recovery");
                await e.CheckVpn(null,probe,check);
                Check(web==2 && probes==3 && !e.Schedule.Pending && e.Schedule.Interval==60,
                    "new network bypasses cached reachability");
                await e.CheckVpn(null,()=>new WireStatus { Source="timeout",TimedOut=true },check);
                Check(e.Schedule.Interval==5 && !e.Vpn.Known && web==2,"timeout cannot reuse a stale result");
                await e.CheckVpn(null,()=>new WireStatus { Source="timeout",TimedOut=true },check);
                Check(e.Schedule.Interval==10 && !e.Vpn.Known && web==2,"retry bounded");
                await e.CheckVpn(null,probe,check);
                Check(web==3 && e.Schedule.Interval==60 && !e.Switching,"recovered after timeout");
            }
        }
        public static void Main()
        {
            Installation.Configure(new[]{"WireSock","Main","Backup"});
            Cadence(); Reporting(); Deadline().GetAwaiter().GetResult(); NetworkRace().GetAwaiter().GetResult();
            int calls=0;
            var up=Healthy();
            Wire.CheckSites(up,true,url=>{Interlocked.Increment(ref calls);return 200;});
            Check(up.WebSkipped && up.OpenAi && up.Internet && calls==1,"one normal request");
            var partial=Healthy();
            Wire.CheckSites(partial,true,url=>{Interlocked.Increment(ref calls);return url.Contains("chatgpt.com")?0:200;});
            Check(!partial.WebSkipped && !partial.OpenAi && partial.Internet && calls==3,"fallback distinguishes endpoint outage");
            var down=Healthy();
            Wire.CheckSites(down,true,url=>{Interlocked.Increment(ref calls);return 0;});
            Check(!down.WebSkipped && !down.OpenAi && !down.Internet && calls==5,"both sites failed");
            var full=Healthy();
            Wire.CheckSites(full,false,url=>{Interlocked.Increment(ref calls);return 200;});
            Check(!full.WebSkipped && full.OpenAi && full.WebCode==200 && calls==7,"full recheck retains both sites");
            var utc=DateTime.UtcNow;
            var previous=new VpnPolicy();
            previous.Step(utc,true,true,true,true,false,false,false,false);
            var decision=previous.Copy();
            Check(decision.Step(utc.AddMinutes(2),true,true,true,true,false,false,false,false)==VpnAction.Reconnect,
                "a pending recovery decision is isolated");
            Check(previous.Step(utc.AddMinutes(4),true,true,true,true,false,false,false,false)==VpnAction.Reconnect,
                "discarding a stale decision cannot skip directly to failover");
            Console.WriteLine("PASS: {0} scheduling, network event and write suppression checks",tests);
        }
    }
}
