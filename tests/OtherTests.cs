using System;
using System.Linq;
using System.Text;
namespace Guardian
{
    class OtherTests
    {
        static int count;
        static void Assert(bool condition,string message) { count++; if(!condition) throw new Exception(message); }
        static void WireChecks()
        {
            const string primary="Домашний VPN";
            const string backup="Office-Backup (2)";
            Assert(!Wire.Enabled && !Wire.Allowed(primary),"VPN disabled by default");
            Assert(!Wire.Inspect().Known,"disabled VPN does not inspect WireSock");
            Wire.Configure(primary,"");
            Assert(Wire.Enabled && !Wire.HasBackup && Wire.First==primary && Wire.Second=="","single profile");
            Assert(Wire.Allowed(primary) && Wire.Other(primary)=="" && !Wire.Allowed(""),"no implicit backup");
            Wire.Configure(primary,backup);
            Assert(Wire.HasBackup && Wire.Other(primary)==backup && Wire.Other(backup)==primary,"selected backup");
            Assert(Wire.Other("unrelated")=="" && Wire.Label("unrelated")=="Другой профиль","unknown profile");
            Assert(Wire.ConnectArguments(primary)=="connect \"Домашний VPN\" -network-lock enabled -exit","quoted name");
            Assert(!Wire.Allowed(primary.ToUpperInvariant()),"profile matching is exact");
            foreach(var name in new[]{"a\"b","a\\b","a/b","-switch","a -exit","a\tb","a\nb"," a","a ","a\u202Eb",new string('a',65)})
                Assert(!Wire.ValidName(name),"invalid profile rejected");
            Assert(Wire.ValidName(new string('a',64)) && Wire.ValidName("A-Z_5.3 (test)"),"valid name boundaries");
            bool rejected=false;
            try { Wire.Configure(primary,primary.ToUpperInvariant()); }
            catch(ArgumentException) { rejected=true; }
            Assert(rejected && Wire.Second==backup,"reject case collision without changing settings");
            string list="Available profiles:\r\n - "+primary+"\r\n- "+backup+"\r\n- Foo\r\n- foo\r\n- Bad -exit\r\n- Trailing \r\n";
            Assert(Wire.ParseProfiles(list).SequenceEqual(new[]{primary,backup}),"profile list preserves exact names");
            foreach(var enc in new Encoding[]{new UTF8Encoding(true),Encoding.Unicode,Encoding.BigEndianUnicode}) {
                Assert(Wire.Decode(enc.GetPreamble().Concat(enc.GetBytes(list)).ToArray())==list,"CLI BOM decoding");
            }
            Assert(Wire.Decode(Encoding.Unicode.GetBytes(list))==list,"CLI BOM-less UTF-16");
            Assert(Wire.Decode(new UTF8Encoding(false).GetBytes(list))==list,"CLI BOM-less UTF-8");
            var s=new WireStatus();
            Assert(Wire.Parse("Подключено к серверу с использованием профиля "+primary+"\r\nСеть заблокирована (Kill Switch)",s) && s.Locked && s.Managed && s.Connected,"RU status");
            s=new WireStatus();
            Assert(Wire.Parse("Connected to server using profile "+backup+"\nNetwork is locked (Kill Switch)",s) && s.Locked && s.Managed && s.Connected,"EN status");
            s=new WireStatus();
            Assert(Wire.Parse("Connected to server using profile Test "+backup,s) && !s.Managed,"unmanaged profile");
            s=new WireStatus();
            Assert(Wire.Parse("Connected to server using profile "+primary+" ",s) && !s.Managed,"names with trailing whitespace do not match");
            s=new WireStatus();
            Assert(Wire.Parse("Нет подключения\r\nСеть заблокирована (Kill Switch)",s) && s.Locked && !s.Connected && !s.Transitional,"RU disconnected");
            s=new WireStatus();
            Assert(!Wire.LockedAfterDisconnect(s),"an unconfirmed stop cannot be used to reconnect");
            Assert(Wire.LockedAfterDisconnect(new WireStatus{Known=true,Locked=true}),"disconnect kept the network lock");
            Assert(!Wire.LockedAfterDisconnect(new WireStatus{Known=true}),"do not proceed after loss of lock");
            var live=new WireStatus{Known=true,Connected=true,Profile=primary,ServiceUp=true,Link=true,SafeConfig=true,Locked=true};
            Assert(Wire.CanProbe(live),"confirmed managed VPN permits probes");
            live.Locked=false;
            Assert(!Wire.CanProbe(live),"no probes without live lock");
            live.Locked=true; live.Connected=false;
            Assert(!Wire.CanProbe(live),"no probes while disconnected");
            live.Connected=true; live.Profile="Unmanaged";
            Assert(!Wire.CanProbe(live),"no probes on unknown profiles");
            Assert(Wire.Parse("Disconnected",s) && !s.Connected && s.Transitional,"transient not off");
            s=new WireStatus();
            Assert(Wire.Parse("Establishing connection using profile "+primary,s) && s.Transitional,"EN connection in progress");
            s=new WireStatus();
            Assert(!Wire.Parse("Connected to server using profile "+primary+"\nNot connected\nNetwork is locked (Kill Switch)",s) &&
                !s.Connected && !s.Locked,"ambiguous status fails closed");
            s=new WireStatus();
            Assert(!Wire.Parse("unexpected output",s),"unknown status");
            string partial="Connected to server using profile "+primary+"\nNetwork is locked (Kill Switch)";
            foreach(int code in new[]{-1,2}) {
                var failed=Wire.Interpret(new WireStatus{Profile=primary,Link=true,SafeConfig=true,ServiceUp=true},
                    new Wire.Result{Code=code,Text=partial},12000);
                Assert(!failed.Known && !failed.Connected && !failed.Locked && !Wire.CanProbe(failed),"discard partial CLI output");
                Assert(failed.TimedOut==(code==-1) && failed.StatusMs==12000,"distinguish timeout from CLI error");
            }
            Wire.Configure("","");
            Assert(!Wire.Enabled && !Wire.HasBackup && !Wire.Allowed(primary),"reset profiles");
        }
        static void Main()
        {
            var c=new ChatPolicy();
            DateTime t=DateTime.UtcNow;
            Assert(!c.ShouldLaunch(t,true,true,false),"do not touch healthy client");
            Assert(!c.ShouldLaunch(t,true,false,false),"first missing observation");
            Assert(!c.ShouldLaunch(t.AddSeconds(25),true,false,false),"grace");
            Assert(c.ShouldLaunch(t.AddSeconds(31),true,false,false),"restart on sustained absence");
            Assert(!c.ShouldLaunch(t.AddSeconds(60),true,false,false),"retry throttle");
            Assert(!c.ShouldLaunch(t.AddMinutes(2),false,false,false),"disable");
            Assert(!c.ShouldLaunch(t.AddMinutes(3),true,false,true),"unknown process");
            Assert(!c.ShouldLaunch(t.AddMinutes(4),true,false,false),"restart after unknown needs grace");
            Assert(!c.ShouldLaunch(t.AddMinutes(5),true,true,false),"update self-relaunched");
            WireChecks();
            var p=new VpnPolicy();
            for(int i=0;i<20;i++) Assert(p.Step(t.AddSeconds(i*30),true,true,true,false,false,false,false,false)==VpnAction.None,"offline physical media");
            for(int i=0;i<20;i++) Assert(p.Step(t.AddSeconds(i*30),true,true,true,true,true,false,true,false)==VpnAction.None,"single endpoint outage");
            p.Reset();
            Assert(p.Step(t,true,false,true,true,true,true,false,false)==VpnAction.None,"manual backup");
            Assert(p.Step(t.AddMinutes(2),true,false,true,true,true,true,false,false)==VpnAction.Reconnect,"reconnect only");
            Assert(p.Step(t.AddMinutes(4),true,false,true,true,true,true,false,false)==VpnAction.None,"failover disabled on backup");
            Assert(p.Step(t.AddMinutes(5),true,true,true,true,true,true,true,true)==VpnAction.None,"avoid switch if recovered");
            Console.WriteLine("PASS: "+count+" chat, profile, offline and failover checks");
        }
    }
}
