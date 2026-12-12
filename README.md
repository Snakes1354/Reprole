# Reprole

Reprole is a Windows app for running several Roblox accounts at the same time.

- **Multi-instance:** open as many Roblox clients as you like at the same time.
- **Account manager:** save your accounts and launch any of them in one click, without logging in again.
- **Add via Roblox login:** log in through the normal Roblox login page inside Reprole. You don't need to copy cookies.
- **Join a game:** send the selected accounts into a game, a specific server, or a private server.
- **Avatars and Robux:** see each account's avatar and Robux balance. Logins are checked when Reprole starts.
- **Search, nicknames and ordering:** find accounts quickly and keep them in the order you want.
- **Performance mode:** the Roblox window you're using runs at full speed, and the others are turned down to cut lag.
- **Window tools:** each Roblox window is named after its account, windows can be tiled in a grid, and clients you aren't using are muted.
- **Auto-relaunch:** if a client crashes, Reprole reopens it in the same game.
- **Online status:** see whether each account is offline, online, or in a game, and which one.
- **Backups:** export your accounts to a password-protected file to move them to another PC.

## Download

1. Go to the [latest release](https://github.com/snakes1354/reprole/releases/latest).
2. Download **Reprole.exe** and run it. You don't need to install anything else.

Windows SmartScreen may warn you because the app isn't signed. Click **More info → Run anyway**.
Reprole updates itself: when a new version comes out it downloads it in the background and installs it when you close Reprole (or click **Restart now** in the banner). The old version is kept as `Reprole.exe.bak`. You can turn this off in **Settings**.

## How to use it

1. **Close every Roblox window**, then start Reprole. The dot next to **Multi-instance** turns green.
2. Click **Add via Roblox login** and log in. The window closes by itself and the account appears in the list.
   Repeat this for each account. Each login uses its own private browser session, so adding one account doesn't log out another.
3. Select one or more accounts (Ctrl/Shift-click) and click **Launch**, or double-click an account.
   When you launch several accounts, Reprole waits a few seconds between each client.
4. To go straight into a game, paste a Place ID or game link into the **Game** box at the bottom,
   select the accounts, and click **Join with selected**. Games you've joined appear in the box's drop-down list.
5. Keep Reprole open while you play. Multi-instance only works while Reprole is running.

### What the Game box accepts

| You paste | It joins |
| --- | --- |
| `606849621` or `https://www.roblox.com/games/606849621/...` | Any server of that game |
| A game link, plus a **Server ID** (JobId) in the box beside it | That exact server |
| `https://www.roblox.com/games/...?privateServerLinkCode=...` | That private server |
| `https://www.roblox.com/share?code=...&type=Server` | The private server the share link points to |

**Send accounts to the same server as another one:** right-click an account that's in a game and choose
**Use this account's server**. Reprole fills in the Game and Server ID boxes with that server, so you can select
other accounts and click **Join with selected**. This needs Online status turned on.

### Other buttons

| Button | What it does |
| --- | --- |
| Add via cookie | Adds an account from a pasted `.ROBLOSECURITY` cookie. |
| Set nickname | Gives an account a name of your choice in the list. |
| Check login | Checks that the saved logins still work. |
| Remove | Removes an account from Reprole (the Roblox account itself is not deleted). |
| Close all Roblox | Closes every running Roblox client. |
| Settings | Set the wait between launches, turn the startup login check on or off, and export or import backups. |

Right-click an account for more: copy username, open profile, move up or down.

### Roblox windows

- **Window names:** every Roblox window launched from Reprole is titled with its account name (for example `MainAlt - Roblox`),
  so you can tell them apart in the taskbar and with Alt+Tab.
- **Arrange in grid** tiles all Roblox windows to fill your screen. **Arrange small** makes each one 640×400 and tiles them from the top-left.
- **Mute background clients:** while two or more clients are running, only the one you last clicked plays sound.
- **Auto-relaunch:** if a client crashes, Reprole reopens it for the same account in the same game after 5 seconds.
  It doesn't relaunch clients you close yourself, and it relaunches each account at most 3 times every 10 minutes.
  Being disconnected from a server (error 277, etc.) isn't a crash, because the client stays open.
- Right-click an account and choose **Close this account's client** to close just that one.

Each option can be turned off in **Settings**. These only work for clients launched from the current Reprole session.

### Online status

The **Online** column shows each account's status, refreshed every 30 seconds:
blue = online, green = in a game (with the game's name), orange = in Roblox Studio, grey = offline.

### Reducing lag

Every Roblox client is a full copy of the game, so running several uses a lot of CPU and RAM.
While two or more clients are running, Reprole turns down the ones you aren't using. The window
you last clicked runs at full speed. The header shows how many clients are running, how much RAM they use,
and how many are turned down.

It uses standard Windows settings only (the same ones Task Manager can change). Roblox itself isn't modified.
You can change the options in **Settings → Performance**:

| Option | Default | Effect |
| --- | --- | --- |
| Lower their CPU priority | On | Background clients get CPU time only after the client you're using. |
| Windows efficiency mode | On | Windows runs background clients on power-saving settings. |
| Free up their memory | On | Every minute, frees memory that background clients aren't using. |
| Higher priority for the client I'm using | On | Gives your active client priority over other apps. |
| CPU limit for each | Off | A hard cap on each background client's CPU use. This is the strongest option; try 10–20 % on slower PCs. |

When Reprole closes, every client goes back to normal settings and any muted clients are unmuted.

For even less lag, in each background client open Roblox's in-game **Settings** and lower
**Graphics Quality** and **Maximum Frame Rate**.

### Moving to another PC

Saved accounts can only be opened on the PC that saved them. To move them, open **Settings → Export backup**,
choose a password, and copy the `.reprole` file to the other PC. There, open **Settings → Import backup**.
The backup is encrypted with AES-256, and only that password opens it.

## How it works

- **Multi-instance:** when Roblox starts, it creates a lock (`ROBLOX_singletonMutex` / `ROBLOX_singletonEvent`) that allows only one client at a time. Reprole creates and holds that lock first, so each new client starts alongside the others.
- **Launching:** Reprole uses the saved login to get a one-time authentication ticket from `auth.roblox.com`, then starts the Roblox player with it, the same way the website's Play button does.
- **Storage:** accounts are kept in `%APPDATA%\Reprole\accounts.dat`, encrypted with Windows DPAPI. Only your Windows user on this PC can decrypt the file.

## Security

A `.ROBLOSECURITY` cookie gives full access to an account. Never share it, your `accounts.dat` file, or a `.reprole` backup.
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
