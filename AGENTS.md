# Installing Codex Duty for a user

Follow this workflow when a user sends the repository link and asks for installation. Reply in their language. A request to read or review the repository alone is not an installation request.

## Start with the choice

Ask **before running the installer or inspecting VPN profiles**. If the user already chose a mode, honor it. For Russian users, ask this in one message and wait for the answer.

> Какой режим установить?
>
> 1. **Только Codex** — следить за приложением и запускать его после закрытия или обновления. Подходит для любого VPN и без него.
> 2. **Codex + WireSock** — дополнительно восстанавливать VPN. Нужен WireSock Secure Connect с одним или двумя вашими профилями. При переподключении связь может прерваться.
>
> Оба варианта создают задание Windows с правами администратора. При восстановлении Codex тоже запускается с этими правами.

If the user declines elevation or is unsure, explain the requirement. Do not change UAC, machine policy, credentials, Windows sign-in, power settings or antivirus exclusions. Only install on the requested computer in the intended user's interactive session. If the agent is remote or sandboxed, explain that local installation requires the agent running on that Windows machine.

## Get a clean source tree

- Use the official project `https://github.com/BagdatTN/codex-duty`. Clone to a fresh folder inside the user's private workspace. A source ZIP from this repository is also fine after extraction and review. Do not overwrite an existing working tree. Record the commit or release used.
- Read `install.ps1`, `tools/InstallCommon.ps1` and `build.ps1`, inspect the source you are about to run and check for unexpected local changes. Never pipe a remote script to an elevated shell. Use Windows 11 x64 with .NET Framework 4.8, 64-bit Windows PowerShell 5.1 or PowerShell 7. Stop if the environment forbids running the code. If only the default Windows client policy is Restricted on a personal machine, see the [local session option](docs/install.md#подготовка) for a reviewed Git clone. Respect organization policies.
- Confirm the compatible Store desktop app is installed for this user. The current integration targets the `OpenAI.Codex_2p2nqsd0c76g0` family, `ChatGPT.exe` and the `chatgpt-desktop.exe` app execution alias. Do not substitute another executable, disable identity checks or close Codex to test it.
- A prior installation can be updated in place. Check for a VPN change already in progress. Before updating a running VPN-enabled installation ask the user to pause recovery and let any switch finish. If they paused, remind them to resume after verification.

## Mode 1 — Codex only

Do not discover VPN profiles, run WireSock, change VPN settings or probe websites. The compiler builds the optional adapter but the installed program does not activate it. In an elevated shell in the reviewed checkout use:

```powershell
.\install.ps1 -Mode CodexOnly -CheckOnly
# Continue only on success.
.\install.ps1 -Mode CodexOnly
```

## Mode 2 — Codex and WireSock

1. Explain that the program can reconnect and switch profiles automatically after installation. Confirm this is wanted. If the person uses a different VPN client, offer Codex-only or let them set up [WireSock Secure Connect](https://wiresock.net/wiresock-secure-connect/download) separately. Never silently replace a VPN, import private configurations, install drivers or change network security settings.
2. Require the standard Program Files installation, **Kill Switch** and **Keep network blocked when VPN disconnects**. If missing, give the official link and explain the requirements. Do not turn these settings on yourself as part of this install. The user's provider supplies the profile. Do not request keys, endpoints, tokens, exports or `.conf` files.
3. Run `.\build.ps1 -Check` and then `.\dist\CheckWire.exe` without arguments. This is a local, read-only list of supported names. Use UTF-8 for its output. Keep names local, never print the raw VPN configuration or CLI status. Ask the user which existing name to use as the primary and, optionally, which distinct name to use as backup. Never choose by location, list order or guesswork. Include the currently connected profile. With a single profile, omit `BackupProfile` entirely.
4. Pass exact validated names as separate PowerShell parameters. Use a hashtable and pass it directly to the script. Here `$primary` and `$backup` are example variables to populate from the user's choice, not literal profile names.

```powershell
$options = @{ Mode = 'WireSock'; PrimaryProfile = $primary }
if ($backup) { $options.BackupProfile = $backup }
.\install.ps1 @options -CheckOnly
# Continue only on success.
.\install.ps1 @options
```

If discovery, language support, lock checks or preflight fail, explain the specific issue and offer Codex-only. Wait for the user's choice. Never connect, disconnect or simulate a network failure as an installation test. The user may depend on this connection for the current session.

## Verify and hand off

Each installer run rebuilds from source and runs synthetic tests. The live compatibility check creates a suspended child, verifies its package, image and elevated token, and discards only that test child before it runs. The `-CheckOnly` path writes build outputs but does not deploy, schedule a task, start Codex or switch profiles.

- Check one `CodexDuty.exe` from `%ProgramFiles%\Дежурный по Codex`, its Start menu shortcut and the running `Дежурный по Codex` task. Expect an interactive highest-privilege task with an at-logon trigger and one-minute retry. A running process may cause a duplicate trigger to be skipped.
- Read only the relevant fields of `Data\status.txt` locally. Confirm a fresh `updated`, `chatAt` and the chosen `mode`. For `CodexOnly` expect `vpnAt=disabled` and `vpnAuto=False`. For `WireSock` confirm a fresh `vpnAt` and report connection, lock and any warning separately. Check `chatAuto`, `paused` and the running app's actual privileges. Existing preferences may pause automatic actions. A successful install does not guarantee a healthy connection, account sign-in or resumption of a previous task.
- For 1.4 and later, allow about a minute between unchanged status snapshots. `chatFastChecks` counts checks on the verified process handle. `chatFullChecks` counts process scans. In WireSock mode, `vpnKnown=False` means the state is unconfirmed, and `webHttp=skipped` means a prompt successful ChatGPT response made the fallback request unnecessary. Never infer disconnection from a missing reply. `networkEvents=False` is expected in Codex-only mode.
- Tell the user the result in plain language, how to open the blue robot, pause it before intentionally closing Codex, change the mode by reinstalling and remove it with `.\uninstall.ps1`. Do not post logs, machine identities, screenshots of real profiles or secrets to GitHub.

## Development

Use C# 5 and the .NET Framework x64 compiler. `.\build.ps1 -Check` runs deterministic tests and renders synthetic previews in `dist`. It does not access WireSock or the Store event log. Keep diagnostics, generated binaries, local configuration and logs out of version control. Do not add private test fixtures or run live network changes for a build.
