# Reprole

Reprole is a Windows app for running several Roblox accounts at the same time.

- **Multi-instance:** open as many Roblox clients as you like at the same time.
- **Account manager:** save your accounts and launch any of them in one click, without logging in again.
- **Add via Roblox login:** log in through the normal Roblox login page inside Reprole. You don't need to copy cookies.
- **Easy joining:** search for games by name, keep favourites as one-click buttons, or just copy a game link. Reprole fills it in.
- **Server browser and same server:** pick a server by player count and ping, or put all your accounts in one server.
- **Join a user and friends online:** see which friends of your accounts are playing, and join them or anyone by username.
- **Account groups:** save sets of accounts (like "Farm alts") and launch a whole group in one go.
- **Low graphics for alts:** chosen accounts launch with Roblox's lowest graphics, so they lag your PC less. Or pick a graphics level from 1 to 10 for each account.
- **Server hop, rejoin and follow main:** move accounts to a different server, rejoin the exact same one, or have alts follow your main wherever it goes.
- **Per-account frame rate and pin on top:** give your main 144 or 240 FPS while alts stay low, and keep a window above the rest.
- **Avatars and Robux:** see each account's avatar (hover for a bigger picture) and Robux balance. Logins are checked when Reprole starts.
- **Launch order and stop:** number accounts so a multi-launch always opens them in that order, and stop a long launch part-way.
- **Undo remove:** removed accounts can be put back from **♻ Recently removed** for 30 days.
- **Search, nicknames and ordering:** find accounts quickly and keep them in the order you want.
- **Performance mode:** the Roblox window you're using runs at full speed, and the others are turned down to cut lag.
- **Window tools:** each Roblox window is named after its account and shows a name tag, windows are tiled side by side after launching, and clients you aren't using are muted.
- **Auto-relaunch and auto-rejoin:** if a client crashes, freezes or gets disconnected, Reprole reopens it in the same game.
- **Anti-AFK:** stops Roblox kicking idle accounts after 20 minutes.
- **Auto-minimize (optional):** when you switch to a client, the others are minimized so they use less GPU.
- **Ban check:** shows which accounts are banned or terminated, and warns before you launch them.
- **Totals:** a bar with total Robux, how many accounts are online or in a game, and today's playtime.
- **Playtime:** see how long each account has been playing this session, today, and overall.
- **Notes and colour tags:** label accounts so you can tell them apart at a glance.
- **Live previews:** watch every Roblox window at once in one small window, and click one to switch to it.
- **Getting started guide** on first start (and in Settings), plus a choice of **highlight colours**.
- **Dark mode** and a **glass theme**, an **activity log**, and **Discord notifications** for crashes, disconnects and expired logins.
- **Online status:** see whether each account is offline, online, or in a game, and which one.
- **Backups:** export your accounts to a password-protected file to move them to another PC.
- **Auto-update:** new versions download and install themselves, and your Roblox clients stay open. A **What's new** window shows what changed.
- **Automatic backups:** a copy of your saved accounts every day for the last 7 days, to undo mistakes.
- **Restore last session:** after a PC restart, reopen the accounts that were playing in one click.
- **Restart all and outage warning:** restart every client in one click, and auto-relaunch waits while Roblox is down.

## Download

1. Go to the [latest release](https://github.com/snakes1354/reprole/releases/latest).
2. Download **Reprole.exe** and run it. You don't need to install anything else.

Windows SmartScreen may warn you because the app isn't signed. Click **More info → Run anyway**.
Keep Reprole.exe in a folder you own, like Desktop, Documents or Downloads, so it can update itself.

## How to use it

1. **Close every Roblox window**, then start Reprole. The dot next to **Multi-instance** turns green.
2. Click **Add via Roblox login** and log in. The window closes by itself and the account appears in the list.
   Reprole then offers to add another straight away, so you can add all your accounts in one go.
   Each login uses its own private browser session, so adding one account doesn't log out another.
3. Select one or more accounts (Ctrl/Shift-click) and click **Launch**, or double-click an account.
   When you launch several accounts, Reprole opens each one as soon as the previous client's window is up (or waits a fixed time, if you turn that off in **Settings → Launching**). Click **■ Stop launching** to cancel the ones still waiting.
   While it's launching, Reprole's taskbar button fills up like a progress bar (red if one fails), so you can follow it from another window.
   Launching more than 6 accounts at once asks first, in case it was a misclick (**Settings → Launching → Ask before launching more than**).
   To always open them in the same order (for example, main first), give them a **launch order** number in **Edit details**.
4. To go straight into a game, see **Joining a game** below.
5. Keep Reprole open while you play. Multi-instance only works while Reprole is running.

### Joining a game

There are several quick ways:

- **Search by name:** click **🔍 Find game** (or type a name like `adopt me` in the Game box and press Enter).
  Pick a game from the results and click **Join**.
- **Favourites:** click **☆** in search results, or next to the Game box, to add a game to the favourites bar.
  After that, one click on its button joins it. Drag favourites to change their order. Right-click one to
  **Move left**, **Move right**, **Sort all by most joined** (Reprole counts each time you join a favourite) or remove it.
- **Import Roblox favourites:** right-click an account (or the **☆** next to the Game box) → **Import Roblox favourites…**
  lists the games that account favourited on Roblox. Tick the ones you want and click **Add**; the newest 15 are ticked for you,
  and games already on the bar are greyed out. With several accounts selected, their favourites are combined.
- **Copy a link:** copy a game link from your browser, then switch to Reprole. It's filled in for you, so just press **Enter**.
  You can also drag a link onto the window.
- **Recent games** are in the Game box's drop-down list and at the top of **Find game**.

Reprole sends the accounts selected in the list. If none are selected, it asks which accounts to send and remembers your choice for next time.

### Servers and "Same server"

- **☷ Servers** (next to Find game) lists the public servers of the game in the Game box, with players, free slots, ping and FPS.
  Pick one and click **Join this server**, or **Use server ID** to put it in the Server ID box.
- Tick **Same server** (next to Join) to put every account that joins together into one server.
  Reprole picks a server with room for all of them, preferring low ping.
  If no server has enough room, it launches the first account, then sends the rest into the server it lands in.

### Joining a friend or any user

Click **👥 Friends / join a user**:

- **Friends online** lists the friends of your accounts who are online, which game they're in, and which of your accounts they're friends with. Click **Join** to go into their game. The list updates every minute.
- **Join a user:** type any username (or paste a profile link) and press **Join**.

Shortcuts from the account list: right-click accounts → **Join a player…** asks for a username and sends just those accounts
into that player's server, and **Join a friend…** opens the friends list for that account with **Only in a game** ticked;
clicking **Join** there sends that account in without asking which accounts to use.

You can also type `@username`, or paste a profile link like `roblox.com/users/123/profile`, into the Game box.
Joining someone only works if their Roblox privacy settings let your accounts join them. For most people that means your accounts need to be their friends.

### Rejoin, server hop and following your main

Right-click accounts that are in a game:

- **Join server of ▸:** pick one of your other accounts that's in a game; the selected accounts join that exact server (they leave their current server first).
- **Rejoin same server:** closes the client and joins the exact same server again (handy if it's glitched or lagging).
- **Server hop:** moves the selected accounts together to a different public server of the same game, with room for all of them. Hop again for another one.
- **Main account / Follow main account:** right-click your main and tick **Main account** (it gets a **MAIN** badge). Then tick **Follow main account** on your alts (they get a **⇢**).
  Every 10 seconds Reprole checks where your main is. When it moves to a new server (even if you joined from the website or your phone), the followers are moved into that server, and followers that aren't open are launched.

Reprole knows an account's server from its client's log, or from Roblox's online status.

### Server column

The **Server** column shows which server each account is in: the start of the server ID, its player count (like `12/20`), and how many of your accounts are in it.
Accounts in the same server share a coloured dot, so you can see at a glance who's together. Hover for the full server ID and the names. Right-click → **Copy server ID** to paste it in the Server ID box and send other accounts there.
"Hidden" means the account is in a game but Roblox doesn't say which server.

### Account groups

Select accounts, right-click, and choose **Groups → New group with selected…**. Use the same menu to add accounts to, or remove them from, existing groups.
Pick a group in the drop-down next to the search box. That shows only that group and selects all of it, so **Launch selected** or **Join** sends the whole group. The **✕** beside it deletes the group (the accounts are kept).

### Hidden accounts

Right-click accounts you rarely use → **Hide from the list**. They move to a collapsed section: click **▾ Show N hidden accounts**
under the list to see them (they have a grey **HIDDEN** badge). A search still finds them. Hidden accounts aren't picked when you
select a whole group or press Ctrl+A, unless they're shown. Right-click → **Show in the list again** brings one back.

### Low graphics for alts

Right-click accounts and tick **Low graphics (alt)**. They get a **LOW** badge and launch with Roblox's lowest graphics quality, plus a frame rate cap (30 FPS by default; change it in **Settings → Performance**).

**Graphics level:** right-click accounts → **Graphics level** to pick a Roblox graphics level from 1 (lowest) to 10 (best) that they launch with, for example 10 for your main and 3 for alts. They get a teal **GFX** badge with the level. **Don't change** keeps your own setting. Picking a level turns off **Low graphics (alt)** for those accounts; low graphics always means level 1 plus the alt frame rate cap.

**Frame rate cap:** right-click accounts → **Frame rate cap** to launch them at 60, 120, 144 or 240 FPS (for example your main), shown as a purple badge. Low-graphics alts use the alt cap from Settings instead.

Roblox keeps one graphics settings file for all clients, so Reprole sets low graphics just before an alt starts. Then it puts your own settings back, so your main account looks normal. When you launch a mix, your normal accounts open first and the alts after them. If you change graphics inside an alt's Roblox window, that alt keeps the change until it closes.

### What the Game box accepts

| You type or paste | It joins |
| --- | --- |
| A game name, like `adopt me` | Opens search results for that name |
| `606849621` or `https://www.roblox.com/games/606849621/...` | Any server of that game |
| A game link, plus a **Server ID** (JobId) in the box beside it | That exact server |
| `@username` or `https://www.roblox.com/users/123/profile` | The game that user is in |
| `https://www.roblox.com/games/...?privateServerLinkCode=...` | That private server |
| `https://www.roblox.com/share?code=...&type=Server` | The private server the share link points to |

### Other buttons

| Button | What it does |
| --- | --- |
| **🔑 Re-login expired…** | Opens the Roblox login for every account whose login expired, one after another, with the username filled in |
| **🤝 Friend my accounts…** | Makes your accounts (the selected ones, or all) friends with each other: one sends the request and the other accepts. Roblox sometimes asks for a captcha; those pairs are listed so you can do them on roblox.com |
| **♻ Recently removed…** | Puts back accounts you removed in the last 30 days, with their login. **Delete forever** erases them straight away |
| **🧽 Clean Roblox files…** | Frees disk space: deletes Roblox log files older than a day (each client writes its own, so they pile up), leftover update downloads and the web cache. It shows how much it will free first. The cache is only cleaned while no Roblox windows are open |
| **🧹 Clean up…** | Finds accounts whose login has expired or that are banned and removes the ones you tick |
| Add via cookie | Adds an account from a pasted `.ROBLOSECURITY` cookie. |
| Import cookies from file | Adds many accounts at once from a text file with one cookie per line (`user:pass:cookie` lines work too). |
| Edit details | Sets an account's nickname, note, colour tag and launch order. Notes are shown under the name and are searchable. Select several accounts to give them the same note or colour, or to number them 1, 2, 3… in list order. |
| Check login | Checks that the saved logins still work. |
| Remove | Removes an account from Reprole (the Roblox account itself is not deleted). It stays in **♻ Recently removed** for 30 days. |
| Close all Roblox | Closes every running Roblox client. |
| Activity log | Shows what happened and when: launches, crashes, disconnects, relaunches, expired logins and errors. Also saved to `%APPDATA%\Reprole\activity.log`. |
| Settings | Everything you can change, in tabs: Appearance, Launching, Windows, Anti-AFK, Performance, Notifications, Updates, Security and Backup. It reopens on the tab you last used. |

**Glass theme:** Settings → Appearance → Theme → **Glass (Windows 11)** makes Reprole's windows see-through and frosted, so your desktop shows through blurred. Light or dark follows your Windows setting. Menus and drop-downs stay solid so they're easy to read. It needs Windows 11; on Windows 10 Reprole keeps the normal look.

Right-click an account for more: **Log in again** (when its login has expired), copy username, open profile, move up or down.
Double-clicking an account whose login has expired offers to log in again. The username is filled in for you.

### Roblox windows

- **Window names:** every Roblox window launched from Reprole is titled with its account name and the game it's in (for example `MainAlt - Adopt Me! - Roblox`),
  so you can tell them apart in the taskbar and with Alt+Tab.
- **Name tags:** a small label with the account's name sits in the top-left corner of each Roblox window, so you can tell them apart even in full screen. It ignores the mouse, so clicks go straight to the game.
- **Auto-arrange:** after you launch accounts, Reprole waits for their windows to open and tiles all Roblox windows side by side (when 2 or more are open), as if you'd clicked **Arrange in grid**.
- **Show window:** right-click an account and choose **Show window**, or double-click an account that's already running, to bring its Roblox window to the front (restoring it if it's minimized).
- **🖼 Live previews** opens a window with a small live picture of every Roblox window opened from Reprole. Click one to switch to that client. Minimized windows show as "Minimized" until you click them. Tick **Keep on top** to keep the previews above the Roblox windows while you play.
- **⟳ Restart all clients** closes every Roblox client opened from Reprole and opens each one again in the game it was in (the same game, not necessarily the same server). Handy when clients get laggy after hours of play.
- **Arrange in grid** tiles all Roblox windows to fill your screen. **Arrange small** makes each one 640×400 and tiles them from the top-left.
- **Mute background clients:** while two or more clients are running, only the one you last clicked plays sound.
- **Auto-relaunch:** if a client crashes, Reprole reopens it for the same account in the same game after 5 seconds.
- **Crash details:** when a client crashes, the activity log says why if it can tell (out of memory, the graphics driver,
  Roblox's anti-cheat, ended by another program, …) with a tip. It works this out from the exit code, the end of the
  client's Roblox log and how much memory was free. Only these short descriptions are logged or sent to Discord, never log lines.
  It doesn't relaunch clients you close yourself.
- **Auto-rejoin:** if a client gets disconnected or kicked (error 277, 279, etc.), Reprole closes it and joins the same game again.
  Disconnects are detected by reading Roblox's log files in `%LOCALAPPDATA%\Roblox\logs`. Leaving a game yourself or teleporting doesn't count.
- **Stuck joining:** if a client sent into a game still hasn't joined a server after 3 minutes (stuck on Roblox's starting or "joining" screen), Reprole closes it and tries again.
  Choose the time (2 to 10 minutes) or turn it off in **Settings → Windows**. It's worked out from Roblox's log files or the account's online status.
- **Frozen clients:** if a Roblox window shows "Not responding" for 1 minute, Reprole closes it and joins the same game again.
  Choose the time (30 seconds to 5 minutes) or turn it off in **Settings → Windows**. Short freezes while a big game loads don't count.
- Each account is relaunched at most 3 times every 10 minutes, so a broken game can't loop forever.
- **Roblox outages:** before relaunching, Reprole checks that Roblox's servers are answering. If Roblox (or your internet) is down, a yellow banner says so,
  and the relaunches wait. Reprole checks again every minute and relaunches them by itself once it's back. It only checks whether Roblox's servers answer, so an outage of just the game servers can still go unnoticed.
- Right-click an account and choose **Close this account's client** to close just that one.
- **Restore last session:** if your PC restarts (or shuts down) while accounts are playing, Reprole offers to reopen them next time, each back in the game it was in. Untick any you don't want. Turn it off in **Settings → Launching**.

Each option can be turned off in **Settings**. These work for clients launched from Reprole. If you close and reopen Reprole,
it recognises clients that are still open and keeps tracking them.

### Playtime

The **Playtime** column shows the current session (▶) and today's total. Hover over it to see the overall total.
Playtime counts time with a client open from Reprole.

### Discord notifications

In **Settings → Notifications**, paste a webhook link from your Discord server
(channel settings → **Integrations** → **Webhooks** → **Copy Webhook URL**) and click **Send test**.
Reprole then posts a message when a client crashes or is relaunched, gets disconnected, or a saved login expires.
Each type can be turned on or off. Messages include the account's name but never its login.

### Anti-AFK

Roblox disconnects players who don't press anything for 20 minutes. Reprole presses a key (Space by default)
in each client that's been left alone for about 10 minutes. Each client has its own timer, which restarts whenever
you use that client, and the exact time is slightly random. The window you're playing in is never touched.
The header shows when the next press is due.

In **Settings → Anti-AFK** you can change the interval, the key (Space to jump, or Right arrow to turn the camera), and the method:

- **Quiet** (default) sends the key straight to each window, without switching windows.
- **Reliable** briefly brings each idle window to the front, presses the key, and switches back. It waits while you're typing.
  Use this if idle clients still get kicked with Quiet.

### Auto-minimize

Off unless you turn it on in **Settings → Windows**. While two or more clients are running, switching to one minimizes the others.
A minimized client stops drawing, so it uses far less GPU, but only the client you're using stays on screen.
To play several accounts side by side, leave it off. **Arrange in grid** turns it off and brings minimized windows back.

### Ban check

When logins are checked (on startup, or **Check login**), Reprole also checks for bans. Banned accounts get a red **BANNED** label.
Hover over it to see the ban and when it ends. Reprole asks before launching them.
Terminated accounts are labelled *Terminated* instead of *Login expired*.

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

### Regular login checks

Reprole checks every account's login and ban status when it starts, and again every 6 hours in the background (**Settings → Launching → Check logins and bans every**).
If a login has expired or an account was banned since the last check, a red alert appears at the top with **Show them**, and Reprole's taskbar button flashes. Discord is told too, if notifications are set up.

### Pin on top

Right-click an account → **Pin window on top** keeps its Roblox window above every other window (📌). Pinned windows are never auto-minimized.

### Updates

Reprole checks for a new version when it starts and every 30 minutes after that. The version you have is shown in the window title. When it finds one, it:

1. waits for any launch in progress to finish,
2. downloads the new Reprole.exe and checks it against the SHA-256 fingerprint published with the release (it won't install a file that doesn't match),
3. swaps it in and restarts itself.

Your Roblox clients keep running throughout, and the new version picks them up again.

If a download drops, it retries. If GitHub can't be reached, the reason goes in the activity log and Reprole tries again in 30 minutes. **Settings → Updates → Check for updates now** checks and installs straight away.

To be asked first instead, turn off **Settings → Updates → Install updates automatically**. A banner will then show **Update now** when a version is out.

If the update can't be installed (for example, Reprole.exe is in a folder like Program Files that Windows won't let it change), the banner offers **Download manually**.

After an update, a **What's new** window lists what changed. You can open it again from **Settings → Updates → What's new**.

Versions before 1.7.0 can't update themselves, so download 1.7.0 once by hand. After that, updates install on their own.

### Moving to another PC

Saved accounts can only be opened on the PC that saved them. To move them, open **Settings → Backup → Export backup**,
choose a password, and copy the `.reprole` file to the other PC. There, open **Settings → Backup → Import backup**.
The backup is encrypted with AES-256, and only that password opens it.

### Automatic backups

Every day it runs, Reprole keeps a copy of your saved accounts in `%APPDATA%\Reprole\Backups` (the last 7 days).
To go back to one, open **Settings → Backup → Restore automatic backup…** and pick a day. Reprole restarts with your accounts as they were then;
your Roblox clients keep running. Your accounts from just before the restore are kept as a backup too, so you can undo it.
These copies only open on this PC and are encrypted exactly like your saved accounts, with your master password too if you set one.

## How it works

- **Multi-instance:** when Roblox starts, it creates a named lock (`ROBLOX_singletonEvent`, and `ROBLOX_singletonMutex` in older versions)
  that allows only one client at a time: a new client that finds it tells the old one to close. Reprole does two things:
  it takes those names first so Roblox can't create the lock, and it closes the lock inside every running client
  (like Process Explorer's "Close Handle"). It does this before each launch and keeps checking in the background, so clients you open from the website are covered too.
- **Launching:** Reprole uses the saved login to get a one-time authentication ticket from `auth.roblox.com`, then starts the Roblox player with it, the same way the website's Play button does.
- **Storage:** accounts are kept in `%APPDATA%\Reprole\accounts.dat`, encrypted with Windows DPAPI, so only your Windows user on this PC can decrypt the file. With a master password, they're also encrypted with AES-256-GCM using a key made from your password (PBKDF2-SHA256, 600,000 rounds).

## Troubleshooting multi-instance

The dot next to **Multi-instance** (top right) shows its state:

| Dot | Meaning |
| --- | --- |
| Green | On: open as many clients as you like. |
| Orange | Turning on: Reprole is removing the lock from Roblox windows that were open before it started. It normally turns green within a few seconds. |
| Grey | Off: each new client closes the previous one. Tick the box to turn it on. |

Things to know:

- **Several clients open, but only one stays on screen:** that was **auto-minimize**, which minimized every client except the one you clicked.
  Since 1.15.1 it's off; make sure **Settings → Windows → Minimize the other clients when I switch to one** is unticked, then click **Arrange in grid**.
- **Roblox windows opened before Reprole** are fine: Reprole removes their lock too.
- **Keep Reprole open while you play.** Closing Reprole doesn't close your clients, but new ones opened afterwards will close the old ones.
- If a client closes by itself right after you open another one, Reprole tells you in the status bar and the **Activity log**.
  That means Roblox still enforced one client at a time, usually because a Roblox update changed how it does that. Check for a newer Reprole.
  `%APPDATA%\Reprole\multiinstance.log` lists the lock objects Reprole saw in each client. Send that file when reporting the problem.
- The Microsoft Store version of Roblox isn't supported. Install Roblox from roblox.com.
- Other multi-instance tools (for example Bloxstrap's multi-instance setting) can run alongside Reprole.

## Security

**Reprole never sees or stores your Roblox passwords.** When you use **Add via Roblox login**, you type your password into Roblox's own login page. Reprole only keeps the login cookie Roblox gives back.
A `.ROBLOSECURITY` cookie gives full access to an account, though, so Reprole protects it:

- **Master password (recommended):** **Settings → Security → Set master password**. Your saved logins are then encrypted with a key made from your password, so nobody can open them without it. That includes other programs running on your Windows account, which could otherwise read them. You type it when Reprole starts.
  After 5 wrong tries, Reprole makes you wait before trying again. **If you forget it, the accounts can't be recovered.** You'd add them again (or import a backup), so keep a backup too.
- **Lock:** with a master password, the **🔒 Lock** button hides Reprole until the password is typed. **Settings → Security → Lock Reprole after** does it automatically when you're away. Roblox windows, anti-AFK, auto-relaunch and updates keep working while it's locked.
- **Sign out everywhere else:** if you think someone has an account's login, right-click it and choose **Sign out everywhere else…**. Every other copy of the login (including a stolen one) stops working, and Reprole gets a fresh one.
- **Login window:** the built-in Roblox login doesn't save or autofill passwords and only opens roblox.com pages. Its temporary browser data, including its copy of the login, is wiped right after you log in.
- **Pasting cookies:** **Add via cookie** hides what you paste and clears it from the clipboard. After **Import cookies from file**, Reprole offers to wipe and delete that file, since it has your logins in plain text.
- **Backups** are encrypted with AES-256-GCM and your backup password (600,000 PBKDF2 rounds).
- **Automatic daily backups** are copies of your encrypted accounts file, so they're protected the same way. When you set a master password, older copies made without one are deleted.
- **Removed accounts** stay in **♻ Recently removed** (encrypted like the others) for 30 days so you can undo a mistake, then they're erased. To erase one sooner, use **Delete forever** there.
- Logs, Discord notifications and the activity log never contain logins.

Never share a cookie, your `accounts.dat` file, or a `.reprole` backup.

## Building from source

You need the .NET 8 SDK on Windows:

```
dotnet publish src/Reprole/Reprole.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish
```

## Requirements

- Windows 10 or 11 (64-bit)
- Roblox installed
- Microsoft Edge WebView2 Runtime (built into Windows 11 and most Windows 10 PCs). It's only needed for **Add via Roblox login**.
