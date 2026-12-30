using System;
using System.Diagnostics;
using System.Threading;

namespace Guardian
{
    // A short-lived process handle allows routine liveness checks without another WMI query.
    internal sealed class ChatWatch : IDisposable
    {
        static readonly TimeSpan FullCheckInterval = TimeSpan.FromMinutes(10);

        readonly object sync = new object();
        readonly object scanSync = new object();
        readonly Func<ChatStatus> inspect;
        readonly Action onExited;
        Process watched;
        EventHandler exitHandler;
        ChatStatus accepted;
        long nextFull;
        int generation;
        int disposed;
        int fullChecks;
        int fastChecks;
        bool exitNotified;

        internal ChatWatch(Action onExited)
            : this(onExited, Chat.Inspect)
        {
        }

        internal ChatWatch(Action onExited, Func<ChatStatus> inspect)
        {
            if (onExited == null) throw new ArgumentNullException("onExited");
            if (inspect == null) throw new ArgumentNullException("inspect");
            this.onExited = onExited;
            this.inspect = inspect;
        }

        internal int FullChecks { get { return Interlocked.CompareExchange(ref fullChecks, 0, 0); } }
        internal int FastChecks { get { return Interlocked.CompareExchange(ref fastChecks, 0, 0); } }

        internal ChatStatus Inspect(bool forceFull)
        {
            bool rescan = forceFull;
            Action fastExit = null;
            lock (sync)
            {
                if (Volatile.Read(ref disposed) != 0) return Unknown();
                Process current = watched;
                int currentGeneration = generation;
                if (!forceFull && current != null && Stopwatch.GetTimestamp() < nextFull)
                {
                    bool exited;
                    try { exited = current.WaitForExit(0); }
                    catch (InvalidOperationException) { exited = false; rescan = true; nextFull = 0; }
                    catch (System.ComponentModel.Win32Exception) { exited = false; rescan = true; nextFull = 0; }
                    Interlocked.Increment(ref fastChecks);
                    if (!rescan && !exited) return Copy(accepted);
                    if (!rescan && exited)
                    {
                        // A quick handle check can discover exit before its queued Exited event.
                        fastExit = RetireLocked(current, currentGeneration);
                    }
                }
            }
            if (fastExit != null) InvokeSafely(fastExit);

            lock (scanSync)
            {
                int startingGeneration;
                lock (sync)
                {
                    if (Volatile.Read(ref disposed) != 0) return Unknown();
                    startingGeneration = generation;
                }

                ChatStatus result = inspect();
                if (result == null) result = Unknown();
                Interlocked.Increment(ref fullChecks);
                Process candidate = OpenVerified(result);

                lock (sync)
                {
                    if (Volatile.Read(ref disposed) != 0 || generation != startingGeneration)
                    {
                        if (candidate != null) candidate.Dispose();
                        return Unknown();
                    }

                    ReplaceLocked(candidate, result);
                    nextFull = Stopwatch.GetTimestamp() +
                        (long)(FullCheckInterval.TotalSeconds * Stopwatch.Frequency);
                    return Copy(result);
                }
            }
        }

        static bool Verified(ChatStatus status)
        {
            return status != null && status.Alive && !status.Unknown && status.Admin && status.Packaged &&
                status.Started != DateTime.MinValue;
        }

        static Process OpenVerified(ChatStatus status)
        {
            if (!Verified(status)) return null;
            Process candidate = null;
            try
            {
                candidate = Process.GetProcessById(status.Pid);
                if (candidate.HasExited || candidate.StartTime.ToUniversalTime().Ticks !=
                    status.Started.ToUniversalTime().Ticks)
                {
                    candidate.Dispose();
                    return null;
                }
                return candidate;
            }
            catch (Exception ex)
            {
                if (!(ex is ArgumentException) && !(ex is InvalidOperationException) &&
                    !(ex is System.ComponentModel.Win32Exception) && !(ex is NotSupportedException)) throw;
                if (candidate != null) candidate.Dispose();
                return null;
            }
        }

        void ReplaceLocked(Process candidate, ChatStatus status)
        {
            RemoveWatchedLocked();
            accepted = Verified(status) ? Copy(status) : null;
            exitNotified = false;
            if (candidate == null) return;

            watched = candidate;
            int expected = ++generation;
            Process expectedProcess = candidate;
            exitHandler = delegate { ProcessExited(expectedProcess, expected); };
            try
            {
                candidate.Exited += exitHandler;
                candidate.EnableRaisingEvents = true;
                // Exit can occur between OpenVerified and EnableRaisingEvents.
                if (candidate.HasExited)
                    ThreadPool.QueueUserWorkItem(delegate { ProcessExited(expectedProcess, expected); });
            }
            catch (Exception ex)
            {
                if (!(ex is InvalidOperationException) && !(ex is System.ComponentModel.Win32Exception) &&
                    !(ex is NotSupportedException)) throw;
                RemoveWatchedLocked();
            }
        }

        void ProcessExited(Process process, int expectedGeneration)
        {
            Action signal;
            lock (sync) signal = RetireLocked(process, expectedGeneration);
            if (signal != null) InvokeSafely(signal);
        }

        Action RetireLocked(Process process, int expectedGeneration)
        {
            if (Volatile.Read(ref disposed) != 0 || watched != process || generation != expectedGeneration ||
                exitNotified) return null;
            exitNotified = true;
            generation++;
            RemoveWatchedLocked();
            return onExited;
        }

        void RemoveWatchedLocked()
        {
            Process old = watched;
            EventHandler handler = exitHandler;
            watched = null;
            exitHandler = null;
            if (old == null) return;
            if (handler != null)
            {
                try { old.Exited -= handler; }
                catch (ObjectDisposedException) { }
            }
            old.Dispose();
        }

        static ChatStatus Copy(ChatStatus value)
        {
            if (value == null) return Unknown();
            return new ChatStatus
            {
                Pid = value.Pid,
                Admin = value.Admin,
                Packaged = value.Packaged,
                Unknown = value.Unknown,
                Started = value.Started
            };
        }

        static ChatStatus Unknown() { return new ChatStatus { Unknown = true }; }

        static void InvokeSafely(Action callback)
        {
            try { callback(); }
            catch (Exception) { /* Keep Process.Exited handlers from terminating the runtime. */ }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            lock (sync)
            {
                generation++;
                RemoveWatchedLocked();
                accepted = null;
            }
        }
    }
}
