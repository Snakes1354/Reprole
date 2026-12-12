# Reprole

Reprole is a Windows app for running several Roblox accounts at the same time.

- **Multi-instance:** open as many Roblox clients as you like at the same time.
- **Account manager:** save your accounts and launch any of them in one click, without logging in again.
- **Add via Roblox login:** log in through the normal Roblox login page inside Reprole. You don't need to copy cookies.

## Download

1. Open the **Actions** tab of this repository and pick the latest successful **Build** run.
2. Under **Artifacts**, download **Reprole-win-x64** and unzip it.
3. Run `Reprole.exe`. You don't need to install .NET.

Windows SmartScreen may warn you because the app isn't signed. Click **More info → Run anyway**.

## How to use it

1. **Close every Roblox window**, then start Reprole. The dot next to **Multi-instance** turns green.
2. Click **Add via Roblox login** and log in. The window closes by itself and the account appears in the list.
   Repeat this for each account. Each login uses its own private browser session, so adding one account doesn't log out another.
3. Select one or more accounts (Ctrl/Shift-click) and click **Launch**, or double-click an account.
   When you launch several accounts, Reprole waits a few seconds between each client.
4. Keep Reprole open while you play. Multi-instance only works while Reprole is running.

Other buttons:

| Button | What it does |
| --- | --- |
| Add via cookie | Adds an account from a pasted `.ROBLOSECURITY` cookie. |
| Set nickname | Gives an account a name of your choice in the list. |
| Check login | Checks that the saved logins still work. |
| Remove | Removes an account from Reprole (the Roblox account itself is not deleted). |
| Close all Roblox | Closes every running Roblox client. |

## How it works

- **Multi-instance:** when Roblox starts, it creates a lock (`ROBLOX_singletonMutex` / `ROBLOX_singletonEvent`) that allows only one client at a time. Reprole creates and holds that lock first, so each new client starts alongside the others.
- **Launching:** Reprole uses the saved login to get a one-time authentication ticket from `auth.roblox.com`, then starts the Roblox player with it, the same way the website's Play button does.
- **Storage:** accounts are kept in `%APPDATA%\Reprole\accounts.dat`, encrypted with Windows DPAPI. Only your Windows user on this PC can decrypt the file.

## Security

A `.ROBLOSECURITY` cookie gives full access to an account. Never share it or your `accounts.dat` file.
If you think a cookie has leaked, log out of all sessions on roblox.com (**Settings → Security → Log out of all other sessions**). That makes every saved cookie stop working.

## Building from source

You need the .NET 8 SDK on Windows:

```
dotnet publish src/Reprole/Reprole.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish
```

## Requirements

- Windows 10 or 11 (64-bit)
- Roblox installed
- Microsoft Edge WebView2 Runtime (built into Windows 11 and most Windows 10 PCs). It's only needed for **Add via Roblox login**.
