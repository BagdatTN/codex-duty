using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace Guardian
{
    internal static class ChatWatchTests
    {
        static int count;

        static void Assert(bool condition, string message)
        {
            count++;
            if (!condition) throw new InvalidOperationException(message);
        }

        static Process Fixture(int milliseconds)
        {
            var info = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location,
                "--chat-watch-fixture " + milliseconds)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)
            };
            return Process.Start(info);
        }

        static ChatStatus Status(Process process)
        {
            if (process == null) return new ChatStatus { Unknown = true };
            try
            {
                if (process.HasExited) return new ChatStatus { Unknown = true };
                return new ChatStatus
                {
                    Pid = process.Id,
                    Started = process.StartTime,
                    Admin = true,
                    Packaged = true
                };
            }
            catch (InvalidOperationException) { return new ChatStatus { Unknown = true }; }
            catch (ArgumentException) { return new ChatStatus { Unknown = true }; }
        }

        static void KillFixture(Process process)
        {
            if (process == null) return;
            try
            {
                if (!process.HasExited) process.Kill();
                process.WaitForExit(3000);
            }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        }

        static bool WaitUntil(WaitHandle signal, int milliseconds)
        {
            return signal.WaitOne(milliseconds);
        }

        public static int Main(string[] args)
        {
            if (args.Length == 2 && args[0] == "--chat-watch-fixture")
            {
                int delay;
                if (Int32.TryParse(args[1], out delay)) Thread.Sleep(delay);
                return 0;
            }

            Process first = null;
            Process second = null;
            try
            {
                first = Fixture(12000);
                second = Fixture(18000);
                Process target = first;
                int notifications = 0;
                var exited = new ManualResetEvent(false);
                try
                {
                    using (var watch = new ChatWatch(delegate
                    {
                        Interlocked.Increment(ref notifications);
                        exited.Set();
                    }, delegate { return Status(target); }))
                    {
                        ChatStatus observed = watch.Inspect(true);
                        Assert(observed.Pid == first.Id && observed.Admin && observed.Packaged && !observed.Unknown,
                            "initial verified full scan");
                        Assert(watch.FullChecks == 1 && watch.FastChecks == 0, "first request is full");

                        observed = watch.Inspect(false);
                        Assert(observed.Pid == first.Id && watch.FullChecks == 1 && watch.FastChecks == 1,
                            "routine request uses held process handle");

                        var unattachable = Status(first);
                        unattachable.Started = unattachable.Started.AddSeconds(-1);
                        using (var retry = new ChatWatch(delegate { }, delegate { return unattachable; }))
                        {
                            Assert(retry.Inspect(false).Alive && retry.Inspect(false).Alive &&
                                retry.FullChecks == 2 && retry.FastChecks == 0,
                                "process identity mismatch falls back to full inspection");
                        }

                        target = second;
                        observed = watch.Inspect(true);
                        Assert(observed.Pid == second.Id && watch.FullChecks == 2,
                            "forced full scan replaces process identity");
                        Assert(watch.Inspect(false).Pid == second.Id && watch.FullChecks == 2,
                            "replacement is watched through its retained handle");

                        KillFixture(first);
                        Assert(!exited.WaitOne(250), "exit from a superseded process is ignored");
                        Assert(watch.Inspect(false).Pid == second.Id, "stale exit leaves replacement intact");

                        KillFixture(second);
                        Assert(WaitUntil(exited, 3500), "process exit notification arrives promptly");
                        Assert(SpinWait.SpinUntil(delegate { return watch.Inspect(false).Pid == 0; }, 2500),
                            "dead process is cleared on next check");
                        Assert(Volatile.Read(ref notifications) == 1, "one exit notification");

                        target = null;
                        observed = watch.Inspect(false);
                        Assert(observed.Unknown && watch.FullChecks == 4,
                            "unverified result falls back to full inspection");
                    }
                    KillFixture(first);
                    KillFixture(second);
                }
                finally { exited.Dispose(); }

                var accepted = new ManualResetEvent(false);
                var release = new ManualResetEvent(false);
                var duringDispose = Fixture(18000);
                try
                {
                    ChatStatus delayed = Status(duringDispose);
                    using (var watch = new ChatWatch(delegate { accepted.Set(); }, delegate
                    {
                        accepted.Set();
                        release.WaitOne(4000);
                        return delayed;
                    }))
                    {
                        accepted.Reset();
                        Task<ChatStatus> pending = Task.Run(delegate { return watch.Inspect(true); });
                        Assert(accepted.WaitOne(2000), "controlled full scan started");
                        watch.Dispose();
                        release.Set();
                        Assert(pending.Wait(4000) && pending.Result.Unknown,
                            "dispose racing a full scan cannot install a watch");
                        accepted.Reset();
                        KillFixture(duringDispose);
                        Assert(!accepted.WaitOne(250), "disposed watch does not deliver callbacks");
                    }
                }
                finally
                {
                    release.Set();
                    accepted.Dispose();
                    release.Dispose();
                    KillFixture(duringDispose);
                    if (duringDispose != null) duringDispose.Dispose();
                }

                Console.WriteLine("PASS: {0} process watcher checks", count);
                return 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex.GetType().Name + ": " + ex.Message);
                return 1;
            }
            finally
            {
                KillFixture(first);
                KillFixture(second);
                if (first != null) first.Dispose();
                if (second != null) second.Dispose();
            }
        }
    }
}
