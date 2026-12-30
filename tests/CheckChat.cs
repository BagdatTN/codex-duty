using System;
namespace Guardian {
    class CheckChat {
        static int Main() {
            try {
                var app=Chat.Inspect();
                Console.WriteLine("Current PID={0}, package={1}, elevated={2}, unknown={3}",app.Pid,app.Packaged,app.Admin,app.Unknown);
                int pid=Chat.StartVerified(true);
                Console.WriteLine("Preflight passed: verified suspended packaged ChatGPT with elevated token. Discarded test PID "+pid);
                var after=Chat.Inspect();
                return after.Pid==app.Pid && app.Pid!=pid ? 0 : 1;
            } catch(Exception e) { Console.WriteLine(e.Message); return 1; }
        }
    }
}
