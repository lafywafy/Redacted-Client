# Microsoft login for Minecraft Java Edition

1. In [Microsoft Entra](https://entra.microsoft.com/), create or select an app registration for Redacted Client that supports personal Microsoft accounts. Copy the Application (client) ID. Leave client secrets out of the desktop app.
2. Under Authentication, add the Mobile and desktop applications platform. Register the redirect URI `http://localhost`. [MSAL opens the system browser and selects an available local port](https://learn.microsoft.com/en-us/entra/msal/dotnet/acquiring-tokens/using-web-browsers).
3. Ensure the registration can access Xbox Live and the [Minecraft Java services](https://minecraft.wiki/w/Microsoft_authentication). Microsoft sign-in alone does not guarantee Minecraft API access. A 403 can indicate missing application approval.
4. From this folder, run the following in PowerShell, replacing the placeholder with your public ID.

```powershell
$env:REDACTED_CLIENT_ID = "your-application-client-id"
dotnet run
```

For launches from Explorer, set REDACTED_CLIENT_ID in Windows user environment variables and restart the launcher from a process that has picked up the change.

Select **Log in with Microsoft** and choose a personal account with an Xbox profile and Java Edition access. Verify that the Java username appears. **Sign out** clears the local session. Browser cookies remain under browser control. Sessions refresh while the app runs and are discarded on exit.

Run `dotnet run --project ../AuthChecks` for offline checks. These use simulated HTTP responses and cannot verify live API permissions or the browser redirect.
