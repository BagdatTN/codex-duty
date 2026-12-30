using System;
namespace Guardian
{
    class ModeTests
    {
        static int count;
        static void Check(bool result,string reason) {
            count++;
            if(!result) throw new Exception(reason);
        }
        static void Reject(params string[] lines) {
            bool invalid=false;
            try { Installation.Configure(lines); } catch(Exception) { invalid=true; }
            Check(invalid && !Wire.Enabled,"invalid configuration must not allow VPN control");
        }
        static void Main() {
            Installation.Configure(new[]{"CodexOnly"});
            var c=new Engine(true);
            Check(!Wire.Enabled && !Wire.HasBackup && !c.Options.VpnAuto && !c.Options.Failover,"default settings");
            c.Options.VpnAuto=true; c.Options.Failover=true;
            Check(!c.VpnDue(DateTime.UtcNow),"old preferences cannot wake the network module");
            c.Manual("Work");
            Check(!c.Switching && !c.VpnBusy && c.Vpn==null,"unavailable manual switch");
            c.CheckSoon();
            c.Schedule.NetworkChanged();
            Check(!c.VpnDue(DateTime.UtcNow.AddMinutes(5)),"no scheduled checks after a network event in Codex-only mode");
            int probes=0;
            c.CheckVpn(null,()=>{probes++;return new WireStatus();},s=>probes++).GetAwaiter().GetResult();
            Check(probes==0 && c.Schedule.Checks==0 && c.Vpn==null,"no VPN or HTTP access in Codex-only mode");
            Wire.CheckSites(new WireStatus{Known=true,ServiceUp=true,Connected=true,SafeConfig=true,Link=true,Locked=true,Profile="Work"},
                true,url=>{probes++;return 200;});
            Check(probes==0,"routine probe cannot bypass the selected mode");
            Installation.Configure(new[]{"WireSock","Рабочий 1"});
            var single=new Engine(true);
            Check(Wire.Enabled && !Wire.HasBackup && !single.Options.Failover && single.Options.VpnAuto,"one profile");
            Check(single.Options.Primary=="Рабочий 1" && Wire.Other(single.Options.Primary)=="","no implicit backup");
            Check(!single.VpnDue(DateTime.UtcNow) && single.VpnDue(DateTime.UtcNow.AddSeconds(6)),"first scan is staggered");
            single.CheckSoon();
            Check(single.VpnDue(DateTime.UtcNow),"a manual check bypasses the startup delay");
            single.CheckVpn("Рабочий 1",()=>{probes++;return new WireStatus();},s=>probes++).GetAwaiter().GetResult();
            Check(probes==0 && !single.Switching,"single profile precludes a manual switch");
            Installation.Configure(new[]{"WireSock","Main","Backup"});
            var pair=new Engine(true);
            Check(pair.Options.Primary=="Main" && pair.Options.Failover,"pair order");
            pair.Options.SecondFirst=true;
            Check(pair.Options.Primary=="Backup" && Wire.Other(pair.Options.Primary)=="Main","reverse order");
            Reject("WireSock","Main","MAIN");
            Reject("WireSock","-exit");
            Reject("WireSock","A","B","C");
            Reject("WireSock","");
            Reject("WireSock","A","");
            Reject("CodexOnly","A");
            Reject("Unknown");
            Reject();
            Installation.Configure(new[]{"CodexOnly"});
            Check(!Wire.Allowed("Main") && !Wire.Enabled,"return to Codex-only clears all VPN access");
            Console.WriteLine("PASS: "+count+" installation and isolation checks");
        }
    }
}
