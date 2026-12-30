using System;
using System.Threading;

namespace Guardian
{
    // The UI timer owns scheduling. Windows callbacks only increment counters.
    internal sealed class VpnSchedule
    {
        internal DateTime Next { get; private set; }
        internal int Checks { get; private set; }
        internal int Interval { get; private set; }
        internal string Reason { get; private set; }
        DateTime started, nextSignal;
        int generation, observed;
        bool requested;
        internal int Changes { get { return Volatile.Read(ref generation); } }
        internal bool Pending { get { return Changes!=observed; } }

        internal VpnSchedule(DateTime now)
        {
            // Let the first process and Store scan run before starting WireSock.
            Next=now.AddSeconds(5);
            Reason="startup";
        }
        internal void NetworkChanged() { Interlocked.Increment(ref generation); }
        internal void Request() { requested=true; }
        internal bool Due(DateTime utc)
        {
            return requested || (Pending && utc>=nextSignal) || utc>=Next;
        }
        internal bool Begin(DateTime utc)
        {
            int current=Changes;
            bool changed=current!=observed;
            observed=current;
            if(changed) nextSignal=utc.AddSeconds(5);
            bool force=requested || changed;
            Reason=requested?"manual":changed?"network":Checks==0?"startup":Interval==60?"periodic":"retry";
            requested=false;
            started=utc;
            Checks++;
            return force;
        }
        internal static bool Healthy(WireStatus s)
        {
            return s!=null && s.Known && s.ServiceUp && s.Link && s.Connected && s.Managed &&
                s.Locked && s.SafeConfig && !s.Transitional && s.Internet && s.OpenAi;
        }
        internal void Complete(DateTime utc,WireStatus s,bool promptRetry)
        {
            Interval=Healthy(s)?60:promptRetry?5:10;
            // Keep the normal period independent of command latency. Give failures
            // a real pause, even when a command itself took longer than ten seconds.
            Next=Interval==60 && started.AddSeconds(60)>utc ? started.AddSeconds(60) : utc.AddSeconds(Interval);
        }
        internal DateTime StaggerChat(DateTime due)
        {
            if(Interval==60 && Math.Abs((Next-due).TotalSeconds)<4) return Next.AddSeconds(5);
            return due;
        }
    }

    // A slot is only consumed after a successful write. Ordinary timer values and
    // counters never make the same health snapshot look like a state change.
    internal sealed class ReportSchedule
    {
        string previous;
        DateTime written;
        internal int Writes { get; private set; }
        internal bool Overdue(DateTime utc) { return (utc-written).TotalSeconds>=75 || utc<written; }
        internal bool Due(DateTime utc,string key,bool vpnFinished,bool force)
        {
            return force || previous!=key || Overdue(utc) || (vpnFinished && (utc-written).TotalSeconds>=55);
        }
        internal void Saved(DateTime utc,string key)
        {
            previous=key;
            written=utc;
            Writes++;
        }
    }
}
