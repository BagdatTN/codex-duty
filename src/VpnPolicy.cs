using System;

namespace Guardian
{
    internal enum VpnAction
    {
        None,
        Reconnect,
        SwitchToBackup,
        ReturnToPrimary
    }

    internal sealed class VpnPolicy
    {
        private enum Phase { Observing, ReconnectWait, ReconnectAttempt, BackupAttempt, Backoff }

        private static readonly TimeSpan FailureDelay = TimeSpan.FromMinutes(2);
        private static readonly TimeSpan AttemptDelay = TimeSpan.FromSeconds(90);
        private static readonly TimeSpan BackoffDelay = TimeSpan.FromMinutes(10);
        private Phase phase;
        private DateTime sinceUtc;

        public string Detail { get; private set; }

        public VpnPolicy()
        {
            Reset();
        }

        // A network notification can invalidate a decision before a command is issued.
        internal VpnPolicy Copy()
        {
            return new VpnPolicy { phase=this.phase, sinceUtc=this.sinceUtc, Detail=this.Detail };
        }

        public void Reset()
        {
            phase = Phase.Observing;
            sinceUtc = DateTime.MinValue;
            Detail = String.Empty;
        }

        public VpnAction Step(DateTime utc, bool enabled, bool failover, bool statusKnown,
            bool linkUp, bool tunnelConnected, bool isBackup, bool internetOk, bool openAiOk)
        {
            if (!enabled)
            {
                Reset();
                return VpnAction.None;
            }

            if (!statusKnown || !linkUp)
            {
                if (phase == Phase.BackupAttempt && utc >= sinceUtc && utc - sinceUtc < BackoffDelay)
                {
                    Detail = "Ожидаем подтверждение от WireSock";
                    return VpnAction.None;
                }
                if (phase == Phase.Backoff && utc - sinceUtc < BackoffDelay) return VpnAction.None;
                phase = Phase.Observing;
                sinceUtc = DateTime.MinValue;
                Detail = !linkUp ? "Нет физического подключения" : "Статус VPN неизвестен";
                return VpnAction.None;
            }

            // A single endpoint outage (including OpenAI) is not evidence that the tunnel failed.
            bool broken = !internetOk || !tunnelConnected;
            if (!broken)
            {
                if (phase == Phase.BackupAttempt && isBackup)
                {
                    phase = Phase.Backoff;
                    sinceUtc = utc;
                }
                else if (phase != Phase.Backoff)
                {
                    phase = Phase.Observing;
                    sinceUtc = DateTime.MinValue;
                }
                Detail = openAiOk ? String.Empty : "OpenAI временно недоступен";
                return VpnAction.None;
            }

            if (phase == Phase.Backoff)
            {
                if (utc < sinceUtc || utc - sinceUtc < BackoffDelay)
                {
                    Detail = "Ожидание перед следующей попыткой";
                    return VpnAction.None;
                }
                phase = Phase.Observing;
                sinceUtc = DateTime.MinValue;
            }

            if (phase == Phase.Observing)
            {
                phase = Phase.ReconnectWait;
                sinceUtc = utc;
                Detail = "Проверяем соединение";
                return VpnAction.None;
            }

            if (utc < sinceUtc) return VpnAction.None;

            if (phase == Phase.ReconnectWait)
            {
                if (utc - sinceUtc < FailureDelay)
                {
                    Detail = "Нестабильное подключение";
                    return VpnAction.None;
                }
                phase = Phase.ReconnectAttempt;
                sinceUtc = utc;
                Detail = "Переподключаем VPN";
                return VpnAction.Reconnect;
            }

            if (phase == Phase.ReconnectAttempt)
            {
                if (utc - sinceUtc < AttemptDelay)
                {
                    Detail = "Ожидаем восстановления VPN";
                    return VpnAction.None;
                }
                if (isBackup && failover)
                {
                    phase = Phase.Backoff;
                    sinceUtc = utc;
                    Detail = "Возвращаемся к основному VPN";
                    return VpnAction.ReturnToPrimary;
                }
                if (failover)
                {
                    phase = Phase.BackupAttempt;
                    sinceUtc = utc;
                    Detail = "Переключаемся на резервный VPN";
                    return VpnAction.SwitchToBackup;
                }
                phase = Phase.Backoff;
                sinceUtc = utc;
                Detail = "Ожидание перед следующей попыткой";
                return VpnAction.None;
            }

            if (phase == Phase.BackupAttempt)
            {
                if (isBackup && tunnelConnected && internetOk)
                {
                    phase = Phase.Backoff;
                    sinceUtc = utc;
                    Detail = String.Empty;
                    return VpnAction.None;
                }
                if (utc - sinceUtc >= AttemptDelay)
                {
                    phase = Phase.Backoff;
                    sinceUtc = utc;
                    Detail = "Возвращаемся к основному VPN";
                    return VpnAction.ReturnToPrimary;
                }
            }
            return VpnAction.None;
        }
    }
}
