using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Linq;

namespace Guardian
{
    internal sealed class Deployment
    {
        internal readonly Guid Key;
        internal readonly DateTime Time;
        internal readonly int EventId;
        internal bool Start { get { return EventId==603 || EventId==607; } }
        internal Deployment(Guid id,DateTime utc,int eventId) { Key=id; Time=utc; EventId=eventId; }

        // Match the family or the complete package, never CodexPrimaryRuntime or another publisher.
        static bool Matches(string name)
        {
            if(String.Equals(name,Chat.Family,StringComparison.OrdinalIgnoreCase)) return true;
            if(String.IsNullOrEmpty(name)) return false;
            var fields=name.Split('_');
            Version version;
            return fields.Length==5 && String.Equals(fields[0],"OpenAI.Codex",StringComparison.OrdinalIgnoreCase)
                && Version.TryParse(fields[1],out version) && String.Equals(fields[4],"2p2nqsd0c76g0",StringComparison.OrdinalIgnoreCase);
        }
        internal static Deployment Parse(int id,Guid key,DateTime utc,int operation,string package)
        {
            if(key==Guid.Empty || !Matches(package)) return null;
            // 20: register by family. 6: register package. Skip stage, destage, removal and volume changes.
            if(id==603 && (operation==20 || operation==6) || id==607 && operation==6 ||
                (id==400 || id==401) && (operation==6 || operation==20) || id==404)
                return new Deployment(key,utc,id);
            return null;
        }
    }

    internal sealed class StoreState
    {
        internal static readonly TimeSpan Maximum=TimeSpan.FromMinutes(30);
        internal static readonly TimeSpan Grace=TimeSpan.FromMinutes(1);
        internal DateTime Started,Ended;
        internal Guid Id;
        internal bool Failed,Unavailable,Expired;
        internal bool Installing { get { return Started!=DateTime.MinValue && Ended==DateTime.MinValue; } }
        internal DateTime ReadyAt { get { return Ended==DateTime.MinValue?DateTime.MinValue:Ended+Grace; } }
        internal bool Hold(DateTime utc) { return Installing || utc<ReadyAt; }
        internal DateTime Next(DateTime utc)
        {
            if(Installing) return utc.AddSeconds(4);
            if(utc<ReadyAt) return ReadyAt<utc.AddSeconds(8)?ReadyAt:utc.AddSeconds(8);
            return utc.AddSeconds(30);
        }
        internal static StoreState From(IEnumerable<Deployment> entries,DateTime now)
        {
            var transactions=new Dictionary<Guid,StoreState>();
            foreach(var d in entries) {
                if(d==null || d.Time>now) continue;
                StoreState item;
                if(!transactions.TryGetValue(d.Key,out item)) {
                    // Generic error 404 may refer to package staging. It needs a matching registration start.
                    if(d.EventId==404) continue;
                    item=new StoreState{Id=d.Key};
                    transactions.Add(d.Key,item);
                }
                if(d.Start) {
                    if(item.Started==DateTime.MinValue || item.Started>d.Time) item.Started=d.Time;
                } else if(d.EventId!=404 || item.Ended==DateTime.MinValue) {
                    item.Ended=d.Time; item.Failed=d.EventId!=400;
                }
            }
            foreach(var item in transactions.Values) {
                if(item.Installing && now-item.Started>=Maximum) {
                    item.Expired=true; item.Ended=item.Started+Maximum;
                }
            }
            // An unrelated completion never releases a still-open installation.
            return transactions.Values.Where(s=>s.Installing).OrderByDescending(s=>s.Started).FirstOrDefault()
                ??transactions.Values.OrderByDescending(s=>s.Ended).FirstOrDefault()??new StoreState();
        }
    }

    internal sealed class StoreMonitor
    {
        internal const string Channel="Microsoft-Windows-AppXDeploymentServer/Operational";
        StoreState last=new StoreState();
        static string Stamp(DateTime t) { return t.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ",CultureInfo.InvariantCulture); }
        internal static List<Deployment> Read(DateTime from,DateTime until)
        {
            string xpath="*[System[(EventID=603 or EventID=607 or EventID=400 or EventID=401 or EventID=404) and TimeCreated[@SystemTime >= '"+
                Stamp(from)+"' and @SystemTime <= '"+Stamp(until)+"']]]";
            var events=new List<Deployment>();
            var query=new EventLogQuery(Channel,PathType.LogName,xpath);
            using(var reader=new EventLogReader(query)) {
                for(;;) {
                    using(var row=reader.ReadEvent()) {
                        if(row==null) break;
                        if(!row.ActivityId.HasValue || !row.TimeCreated.HasValue) continue;
                        var props=row.Properties;
                        if(props.Count<2) continue;
                        int op=0;
                        if(row.Id!=404 && !Int32.TryParse(Convert.ToString(props[0].Value,CultureInfo.InvariantCulture),out op)) continue;
                        var item=Deployment.Parse(row.Id,row.ActivityId.Value,row.TimeCreated.Value.ToUniversalTime(),op,props[1].Value as string);
                        if(item!=null) events.Add(item);
                    }
                }
            }
            return events;
        }
        internal StoreState Poll()
        {
            DateTime now=DateTime.UtcNow;
            try {
                using(var channel=new EventLogConfiguration(Channel)) {
                    if(!channel.IsEnabled) return UnavailableAt(now);
                }
                var rows=Read(now-StoreState.Maximum-TimeSpan.FromMinutes(2),now);
                var observed=StoreState.From(rows,now);
                if(last.Installing && last.Started+StoreState.Maximum>now &&
                   !rows.Any(d=>d.Key==last.Id)) return UnavailableAt(now);
                last=observed;
                return observed;
            } catch(EventLogException) { return UnavailableAt(now); }
              catch(UnauthorizedAccessException) { return UnavailableAt(now); }
              catch(System.Security.SecurityException) { return UnavailableAt(now); }
        }
        StoreState UnavailableAt(DateTime utc)
        {
            if(last.Installing && utc>=last.Started+StoreState.Maximum) {
                last=new StoreState{Started=last.Started,Id=last.Id,Ended=last.Started+StoreState.Maximum,Expired=true};
            }
            return new StoreState{Id=last.Id,Started=last.Started,Ended=last.Ended,Expired=last.Expired,Failed=last.Failed,Unavailable=true};
        }
    }
}
