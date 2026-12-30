using System;
using System.IO;
using System.Text;

namespace Guardian
{
    // An explicit install-time choice. Registry preferences can never enable an absent module.
    internal static class Installation
    {
        internal static string Mode { get { return Wire.Enabled ? "WireSock" : "CodexOnly"; } }
        internal static long Revision { get; private set; }
        internal static void Load()
        {
            string file=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"duty.mode");
            if(new FileInfo(file).Length>1024 || (File.GetAttributes(file) & FileAttributes.ReparsePoint)!=0)
                throw new InvalidDataException();
            Configure(File.ReadAllLines(file,new UTF8Encoding(false,true)));
            Revision=File.GetLastWriteTimeUtc(file).Ticks;
        }
        internal static void Configure(string[] lines)
        {
            Wire.Configure("","");
            if(lines.Length==1 && lines[0]=="CodexOnly") return;
            if((lines.Length==2 || lines.Length==3) && lines[0]=="WireSock" &&
                Wire.ValidName(lines[1]) && (lines.Length==2 || Wire.ValidName(lines[2]))) {
                Wire.Configure(lines[1],lines.Length==3?lines[2]:"");
                return;
            }
            throw new InvalidDataException("Invalid installation mode or VPN profile.");
        }
    }
}
