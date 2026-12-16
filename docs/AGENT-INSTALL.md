# Installing the Vaultline office agent

The agent runs on one computer in the office, reports network health every 15 minutes
and carries out fixes the practice has approved. **Nobody types an admin password into
Vaultline.** The practice's own admin installs the agent once; after that it works
under its own service identity.

## 1. Add the office in the portal
Offices > Add office. Copy the token shown. It is shown once; rotate it if it is lost.

## 2. Monitor only (no admin rights needed)
```powershell
$env:AIIT_AGENT_TOKEN = "<token>"
aiit agent --server https://<your portal> --no-fixes
```

## 3. With fixes
Safe fixes (DNS cache, router reconnect, temp files) work as a normal user:
```powershell
aiit agent --server https://<your portal> --token-file C:\ProgramData\Vaultline\token.txt
```

Fixes that need admin rights (virus scan, clock, printer queue, DNS servers) only run
when the practice's admin installs the agent as a Windows service running as
LocalSystem and adds `--allow-elevated-fixes`:
```powershell
sc.exe create VaultlineAgent binPath= "\"C:\Program Files\Vaultline\aiit.exe\" agent --server https://<your portal> --token-file C:\ProgramData\Vaultline\token.txt --allow-elevated-fixes" start= auto
sc.exe start VaultlineAgent
```
Restrict `C:\ProgramData\Vaultline\token.txt` to Administrators and SYSTEM.

Each elevated fix still needs an IT approver's sign-off in the portal before it runs.
