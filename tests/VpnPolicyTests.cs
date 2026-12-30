using System;
using Guardian;

internal static class VpnPolicyTests
{
    private static int checks;
    private static DateTime t = new DateTime(2026, 12, 29, 12, 0, 0, DateTimeKind.Utc);

    private static void Equal(VpnAction expected, VpnAction actual, string name)
    {
        checks++;
        if (expected != actual) throw new Exception(name + ": expected " + expected + ", got " + actual);
    }

    private static void Equal(string expected, string actual, string name)
    {
        checks++;
        if (expected != actual) throw new Exception(name + ": expected '" + expected + "', got '" + actual + "'");
    }

    private static VpnAction Step(VpnPolicy p, bool enabled, bool failover, bool known, bool link,
        bool connected, bool backup, bool internet, bool openAi)
    {
        return p.Step(t, enabled, failover, known, link, connected, backup, internet, openAi);
    }

    private static void Advance(int seconds) { t = t.AddSeconds(seconds); }

    public static int Main()
    {
        VpnPolicy p = new VpnPolicy();
        Equal(VpnAction.None, Step(p, true, true, true, true, false, false, false, true), "start observes");
        Advance(60);
        Equal(VpnAction.None, Step(p, true, true, false, true, false, false, false, true), "unknown resets");
        Advance(180);
        Equal(VpnAction.None, Step(p, true, true, true, true, false, false, false, true), "fresh failure observation");
        Advance(120);
        Equal(VpnAction.Reconnect, Step(p, true, true, true, true, false, false, false, true), "reconnect after two minutes");
        Equal(VpnAction.None, Step(p, true, true, true, true, false, false, false, true), "no duplicate reconnect");
        Advance(90);
        Equal(VpnAction.SwitchToBackup, Step(p, true, true, true, true, false, false, false, true), "backup after reconnect timeout");
        Advance(89);
        Equal(VpnAction.None, Step(p, true, true, false, true, false, false, false, true), "unknown backup attempt waits");
        Advance(1);
        Equal(VpnAction.None, Step(p, true, true, false, true, false, false, false, true), "unknown state keeps rollback pending");
        Advance(30);
        Equal(VpnAction.ReturnToPrimary, Step(p, true, true, true, true, false, false, false, true), "known failed backup rolls back");
        Equal(VpnAction.None, Step(p, true, true, true, true, false, false, false, true), "backoff avoids loops");

        p.Reset();
        Equal(VpnAction.None, Step(p, true, true, true, true, true, false, true, false), "endpoint failure alone is ignored");
        Equal("OpenAI временно недоступен", p.Detail, "endpoint detail");
        p.Reset();
        Equal(VpnAction.None, Step(p, true, true, true, true, false, false, false, true), "backup scenario starts");
        Advance(120);
        Equal(VpnAction.Reconnect, Step(p, true, true, true, true, false, true, false, true), "backup retry");
        Advance(90);
        Equal(VpnAction.ReturnToPrimary, Step(p, true, true, true, true, false, true, false, true), "failed backup prefers primary");

        p.Reset();
        Equal(VpnAction.None, Step(p, true, true, true, true, false, false, false, true), "healthy backup scenario starts");
        Advance(120);
        Equal(VpnAction.Reconnect, Step(p, true, true, true, true, false, false, false, true), "healthy backup reconnect");
        Advance(90);
        Equal(VpnAction.SwitchToBackup, Step(p, true, true, true, true, false, false, false, true), "healthy backup switch");
        Equal(VpnAction.None, Step(p, true, true, true, true, true, false, true, true), "healthy primary is not backup success");
        Equal(VpnAction.None, Step(p, false, true, true, true, false, false, false, true), "pause resets");
        Console.WriteLine("PASS: " + checks + " VPN policy checks");
        return 0;
    }
}
