using System;
using System.Linq;
using System.Text;

namespace Guardian
{
    class CheckWire
    {
        static int Fail(string message,int code)
        {
            Console.Error.WriteLine(message);
            return code;
        }

        static int Main(string[] args)
        {
            Console.OutputEncoding=new UTF8Encoding(false);
            try {
                if(args.Length>2 || args.Any(name=>!Wire.ValidName(name)))
                    return Fail("Expected one valid WireSock profile name and an optional backup name.",2);
                if(args.Length>0) Wire.Configure(args[0],args.Length==2 ? args[1] : "");
                var names=Wire.Profiles();
                if(args.Length==0) {
                    if(names.Length==0) return Fail("No supported WireSock profile names found.",3);
                    foreach(string name in names) Console.WriteLine(name);
                    return 0;
                }
                if(!args.All(name=>names.Contains(name)))
                    return Fail("A selected profile is missing from the WireSock CLI list or its name is ambiguous.",3);
                var state=Wire.Inspect();
                if(!state.ServiceUp || !state.Known || state.Transitional)
                    return Fail("WireSock must be running and report a stable connection state.",4);
                if(!state.SafeConfig || (state.Connected && !state.Locked))
                    return Fail("Enable Kill Switch and Keep network blocked when VPN disconnects in WireSock.",4);
                if((state.Connected || state.Profile!="") && !state.Managed)
                    return Fail("Select the currently connected WireSock profile or change it yourself in WireSock.",4);
                return 0;
            } catch(ArgumentException) {
                return Fail("The selected WireSock profiles must have distinct, valid names.",2);
            } catch(Exception) {
                return Fail("Cannot verify WireSock Secure Connect. Check the standard installation and its services.",4);
            }
        }
    }
}
