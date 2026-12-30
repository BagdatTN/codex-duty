using System;
using System.Linq;
using System.Collections.Generic;

namespace Guardian
{
    class StoreTests
    {
        static int checks;
        static readonly string Full="OpenAI.Codex_1.0.0.0_x64__2p2nqsd0c76g0";
        static void Check(bool value,string reason)
        {
            checks++;
            if(!value) throw new Exception("Store test failed: "+reason);
        }
        static void CheckWindow(IEnumerable<Deployment> events,DateTime end)
        {
            var policy=new ChatPolicy();
            DateTime before=end.AddMilliseconds(-1);
            var active=StoreState.From(events,before);
            Check(active.Installing,"installing until the registration completes");
            Check(!policy.ShouldLaunch(before,true,false,false,active),"never interfere with open install");
            var finished=StoreState.From(events,end);
            Check(!finished.Installing && !finished.Failed && finished.Ended==end,"complete time");
            Check(finished.ReadyAt==end.AddMinutes(1),"wait exactly sixty seconds from the Windows event");
            Check(!policy.ShouldLaunch(end.AddSeconds(31),true,false,false,finished),"early after normal restart grace");
            Check(!policy.ShouldLaunch(end.AddMilliseconds(59999),true,false,false,finished),"not one millisecond early");
            Check(finished.Next(end.AddSeconds(58))==end.AddSeconds(60),"next check targets exact deadline");
            Check(policy.ShouldLaunch(end.AddSeconds(60),true,false,false,finished),"trigger once at deadline");
            Check(!policy.ShouldLaunch(end.AddSeconds(64),true,false,false,finished),"suppress repeat");
            var self=new ChatPolicy();
            Check(!self.ShouldLaunch(end.AddSeconds(6),true,false,false,finished),"still waiting");
            Check(!self.ShouldLaunch(end.AddSeconds(37),true,true,false,finished),"app came back by itself");
            Check(!self.ShouldLaunch(end.AddSeconds(60),true,true,false,finished),"no duplicate at t+60");
            Check(!self.ShouldLaunch(end.AddSeconds(67),true,false,false,finished),"new subsequent closure has normal grace");
            Check(!new ChatPolicy().ShouldLaunch(end.AddSeconds(60),true,false,true,finished),"unknown process state");
            Check(!new ChatPolicy().ShouldLaunch(end.AddSeconds(60),false,false,false,finished),"paused or disabled");
        }
        static int Main(string[] args)
        {
            var t=new DateTime(2025,1,1,10,0,0,DateTimeKind.Utc);
            var key=Guid.NewGuid(); var other=Guid.NewGuid();
            var start=Deployment.Parse(603,key,t,20,Chat.Family);
            var specific=Deployment.Parse(607,key,t.AddSeconds(2),6,Full);
            var finish=Deployment.Parse(400,key,t.AddSeconds(120),6,Full);
            var sample=new[]{start,specific,finish};
            CheckWindow(sample,finish.Time);
            Check(Deployment.Parse(603,key,t,2,Full)==null,"staging start excluded");
            Check(Deployment.Parse(400,key,t,5,Full)==null,"destage ignored");
            Check(Deployment.Parse(607,key,t,6,Full.Replace("Codex_","CodexPrimaryRuntime_"))==null,"runtime update ignored");
            Check(Deployment.Parse(400,key,t,6,Full.Replace("2p2nqsd0c76g0","unrelated"))==null,"other publisher ignored");
            Check(Deployment.Parse(603,key,t,20,"Other.App_2p2nqsd0c76g0")==null,"other family ignored");
            Check(StoreState.From(new[]{start,Deployment.Parse(400,other,t.AddSeconds(4),6,Full)},t.AddSeconds(90)).Installing,"correlate registration IDs");
            Check(StoreState.From(new[]{specific},t.AddMinutes(2)).Installing,"restore from 607 without 603");
            Check(StoreState.From(new[]{finish},finish.Time.AddSeconds(48)).Hold(finish.Time.AddSeconds(48)),"recover deadline after Guardian restart");
            Check(StoreState.From(new[]{start,Deployment.Parse(401,key,t.AddSeconds(10),6,Full)},t.AddSeconds(11)).Failed,"failed registration");
            Check(StoreState.From(new[]{start,Deployment.Parse(404,key,t.AddSeconds(3),0,Full)},t.AddSeconds(5)).Failed,"generic error with matching start");
            Check(!StoreState.From(new[]{Deployment.Parse(404,key,t.AddSeconds(10),0,Full)},t.AddSeconds(11)).Hold(t.AddSeconds(11)),"unrelated generic failure");
            var lost=StoreState.From(new[]{start},t.AddMinutes(30));
            Check(lost.Expired && lost.Hold(t.AddMinutes(30)) && !lost.Hold(t.AddMinutes(31)),"bounded wait for lost completion");
            var offline=new ChatPolicy(); var unavailable=new StoreState{Unavailable=true};
            Check(!offline.ShouldLaunch(t,true,false,false,unavailable),"no logs, first observation");
            Check(!offline.ShouldLaunch(t.AddSeconds(90),true,false,false,unavailable),"fallback waits");
            Check(offline.ShouldLaunch(t.AddMinutes(2),true,false,false,unavailable),"bounded fallback");
            if(args.Length==0) {
                Console.WriteLine("PASS: "+checks+" synthetic Store and relaunch checks");
                return 0;
            }
            if(args.Length!=1 || args[0]!="--replay-local") return 2;
            var actual=StoreMonitor.Read(DateTime.UtcNow.AddDays(-14),DateTime.UtcNow);
            int replayed=0, failures=0;
            foreach(var group in actual.GroupBy(e=>e.Key)) {
                var a=group.FirstOrDefault(e=>e.Start);
                var b=group.LastOrDefault(e=>e.EventId==400);
                if(a==null) continue;
                if(b!=null && b.Time>a.Time) {
                    CheckWindow(group,b.Time);
                    Console.WriteLine("Replay {0:dd.MM HH:mm:ss.fff} -> {1:HH:mm:ss.fff} -> {2:HH:mm:ss.fff}",a.Time.ToLocalTime(),b.Time.ToLocalTime(),b.Time.AddSeconds(60).ToLocalTime());
                    replayed++;
                } else if(group.Any(e=>e.EventId==401)) {
                    var failed=StoreState.From(group,group.Max(e=>e.Time));
                    Check(failed.Failed && !failed.Installing,"historical failure handling");
                    failures++;
                }
            }
            var now=new StoreMonitor().Poll();
            Check(!now.Unavailable,"live Windows deployment log readable");
            Console.WriteLine("PASS: {0} store checks, {1} historical successes, {2} historical failures. Latest installing={3}",checks,replayed,failures,now.Installing);
            return 0;
        }
    }
}
