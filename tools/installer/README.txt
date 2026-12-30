HKMultiplayer @VERSION@ - co-op mod for Hollow Knight
=====================================================

One player hosts a coop world and their friends join with the host's address and the game code:
you share the world, see each other in real time and fight the same enemies and bosses together.

You need:
  - Hollow Knight 1.5.12620 on Windows (the current Steam version; the GOG one works too).
    This package is for the Windows version of the game: on a Mac, use the -macOS package.
    On Linux with Proton (Steam Play) it works too, in the game folder that Proton uses: run the
    installer with Wine (it needs Wine Mono, see the README on GitHub) or install by hand
    (section 2).
    The Xbox/Game Pass version is not tested and the installer doesn't look for it.
    To play with other mods, like Randomizer, there is an EXPERIMENTAL version for Hollow Knight
    1.5.78.11833 (Steam > Properties > Betas). It comes in this same package: the installer
    detects the game version and leaves your other mods in place. It may have bugs.
  - Every player must have the SAME version of HKMultiplayer and of Hollow Knight.

The mod uses the game's language (the same 11 languages as the game).

(Instrucciones en español: LEEME.txt)


1. INSTALL (with the installer)
-------------------------------

  1. Close Hollow Knight.
  2. Extract the whole .zip into any folder (right-click > Extract All). Don't run it from inside
     the .zip.
  3. Open the folder and double-click "HKMultiplayer Setup.exe".
  4. The installer opens. Check that the game folder is the right one (if it isn't found, click
     "Browse…") and click "Install".

The installer:
  - Looks for the game folder (Steam and the usual paths). If there are several, pick yours from
    the list. To find it by hand: in Steam, right-click Hollow Knight > Manage > Browse local
    files.
  - Backs up the game files it is going to change, in the "HKMultiplayer-backup" folder inside
    the game folder. Don't delete it: uninstalling needs it.
  - Installs the Modding API (which loads mods) and the mod.
  - Removes the old "HollowKnightCoop" mod if you had it: both use the network at the same time
    and can't be installed together.
  - Moves any other mods to the Mods\Disabled folder (mods built for another Modding API version
    can break the game); before installing it tells you which ones. Uninstalling puts them back.
    On Hollow Knight 1.5.78 it leaves them where they are.

Then open Hollow Knight from Steam: "Multiplayer" appears in the main menu.

Windows may warn you when opening "HKMultiplayer Setup.exe" ("Do you want to run this file?" or
"Windows protected your PC"): it happens with any unsigned file downloaded from the internet. Click
"Run" (or "More info" > "Run anyway"). The installer is open source: its code is on GitHub
(tools/installer/launcher). If you'd rather not use it, install by hand (section 2).

If Windows won't let the installer write to the game folder, right-click "HKMultiplayer Setup.exe"
and choose "Run as administrator".

To update to a new version of the mod, the easiest way is from the game: open "Multiplayer" and click
"Update to ...". It downloads only what changed, checks that it's signed by the mod and installs it for the
next time you open the game (you can turn the check off right there, in "Check for updates"). You only
need a new package if Steam updates Hollow Knight: then open the installer of the new package and click
"Update"; it keeps the game backup from the first install.

Is there a new version? The game tells you on the main menu, and the installer checks GitHub when it
opens: if there is one, a notice at the top links to its download, and "What's new" (bottom right)
shows what it brings. To play together, everyone needs the same version.


2. INSTALL BY HAND (without the installer)
------------------------------------------

If you'd rather not use the installer, or it doesn't work on your PC:

  1. Close Hollow Knight.
  2. Find the game folder: in Steam, right-click Hollow Knight > Manage > Browse local files.
     Inside it is hollow_knight_Data\Managed.
  3. Back up the whole hollow_knight_Data\Managed folder (for example, copy it to your desktop),
     so you can undo it.
  4. If there is a Managed\Mods folder, move any other mods out of it (especially
     "HollowKnightCoop", which can't be installed at the same time as this one).
  5. Copy the contents of the package's "files\hollow_knight_Data\Managed" folder into
     <game folder>\hollow_knight_Data\Managed. When Windows asks, choose "Replace the files in the
     destination".
     On Hollow Knight 1.5.78.11833, use the "files-1.5.78" folder instead and leave your other
     mods in place (step 4 is only for "HollowKnightCoop").
  6. Open the game: "Multiplayer" appears in the main menu.

If you already have the Modding API for this game version (for example from Lumafly or Scarab),
just copy the package's "files\hollow_knight_Data\Managed\Mods\HKMultiplayer" folder into
<game folder>\hollow_knight_Data\Managed\Mods.

Don't use the installer and Lumafly or Scarab on the same folder at the same time: if you switch
them to "vanilla" or change the Modding API there, they move the same files (Assembly-CSharp.dll
and Mods\Disabled) and uninstalling may not leave the game exactly as it was. If that happens,
Steam fixes it: Properties > Installed Files > Verify integrity.

To remove it by hand: delete the Managed\Mods\HKMultiplayer folder and restore your backup of
Managed (or in Steam: right-click Hollow Knight > Properties > Installed Files > Verify integrity
of game files).


3. HOST A WORLD (the one who invites)
-------------------------------------

  1. Main menu > Multiplayer. Type your name. The port is 26950 unless you change it.
  2. "Host a world" > "New world" (or pick one you already have) > "Create and host".
  3. Give your friends:
       - your address (IP),
       - the port (26950),
       - the game code shown on screen (like ABCD-EFGH).
     The code and the IP are also in Pause > Multiplayer, with a button to copy the code.

With Steam you don't need any of that: your Steam friends can join directly (section 4). To
invite someone: Pause > Multiplayer > "Invite Steam friends". Choose who can join through Steam
in Multiplayer > "Steam games": Friends, Invited only or Nobody.

Which address to give:
  - Same home (same network or wifi): the IP shown in Pause > Multiplayer (usually 192.168.x.x).
  - Over the internet: your public IP. Search "what is my IP" in your browser. You also need to
    open the port (section 5).


4. JOIN A WORLD (the guest)
---------------------------

Through Steam (no port forwarding):
  - Accept the host's invite or click "Join Game" in your Steam friends list. Also in
    Multiplayer > "Join a world" > "Join <friend's name>".
  - If the game is closed, Steam opens it and you join on your own. If you're playing your normal
    game, go back to the main menu and you join on your own.

By IP:
  1. Main menu > Multiplayer. Type your name and the same port as the host (26950).
  2. "Join a world": type the host's address and the game code > "Join".

In the same game some players can join through Steam and others by IP. Anyone without Steam
joins the host by IP (on the same network or over the internet).

Your character is saved in the host's world, on their PC. If you join that world again, you get
it back.


5. PLAYING OVER THE INTERNET BY IP: OPEN THE UDP PORT (host only)
-----------------------------------------------------------------

Through Steam you don't need this: this section is only for players joining by IP.

The game uses UDP port 26950 (or the one you set in Multiplayer > Port).

  a) Windows Firewall: the first time you host, Windows may ask whether Hollow Knight can use the
     network. Tick "Private networks" and "Public networks" and click "Allow".
  b) Router: open your router settings (usually http://192.168.1.1 or http://192.168.0.1; the
     user and password are on a sticker on the router) and look for "Port forwarding", "NAT" or
     "Virtual server". Create a rule:
       - Protocol: UDP
       - External and internal port: 26950
       - Device IP: your PC's local IP (the one in Pause > Multiplayer, 192.168.x.x)
     Save the changes.

If you can't change your router settings (or your provider doesn't allow it), use a virtual LAN
program such as Radmin VPN, ZeroTier or Tailscale: the guest joins with the IP that the program
gives the host.

On the same network (same home) you don't need to open anything.


6. WHERE WORLDS ARE SAVED
-------------------------

Coop worlds are saved only on the host's PC, in:

  C:\Users\<your user>\AppData\LocalLow\Team Cherry\Hollow Knight\HKMultiplayer\Mundos

(one folder per world, up to 4). The "Host a world" page has an "Open worlds folder" button. To
back up a world or move it to another PC, copy its folder.

Coop worlds are separate from the game's 4 normal save slots, which are not touched. Guests'
characters are saved inside the host's world.

In the installer, the "Coop worlds" button (with Hollow Knight closed):
  - "Back up now" copies all your worlds.
  - "Restore selected" brings back the worlds you tick in the chosen backup. The others are not
    touched, and what you had is backed up first.
  - "Open folder" opens the backups, in HKMultiplayer\Copias de mundos, next to the Mundos folder.
Installing or updating makes a backup on its own if a world changed. The backups you make are never
deleted; of the automatic and before-restore ones, the last 5 are kept.
From the console: /backup-worlds, /list-worlds and /restore-worlds <backup> [world|all].


7. CLOAK COLOR AND SKINS
------------------------

So that in a fight everyone knows which knight is theirs. In Pause > Multiplayer >
Your knight, press "Cloak color" to pick a color and "Shade" to make it darker or
lighter. Everyone sees it; the mask stays as in the game.

Skins: compatible with CustomKnight. Put each skin (a folder with Knight.png) in
  <game folder>\hollow_knight_Data\Managed\Mods\HKMultiplayer\Skins
and pick it with "Your skin" in the same menu. Other players see it even if they don't have it:
they get it automatically when they join (a large skin takes a few seconds the
first time; then it's kept in Mods\HKMultiplayer\SkinCache).


8. UNINSTALL
------------

Close the game, open "HKMultiplayer Setup.exe" (from the same package) and click "Uninstall". It
puts the game back as it was before installing: restores the original files, removes the Modding
API and the mod, and moves back the mods that were set aside and the old mod if you had it.

It doesn't delete your coop worlds, your saves or your skins.

If something is left broken, Steam fixes it: right-click Hollow Knight > Properties > Installed
Files > Verify integrity of game files.


9. TROUBLESHOOTING
------------------

  - The installer doesn't open: right-click "HKMultiplayer Setup.exe" > "Run as administrator",
    or install by hand (section 2).
  - "Multiplayer" doesn't appear in the menu: install again. If it still doesn't show up, check
    the Modding API log:
      C:\Users\<your user>\AppData\LocalLow\Team Cherry\Hollow Knight\ModLog.txt
  - The guest can't connect: check the address, the port and the code; that you both have the
    same mod version; and, over the internet, that the host opened the UDP port (section 5).
  - Lag or stutter: close whatever uses a lot of CPU or graphics card. If the ModLog.txt says "El
    juego estuvo parado" (the game was stopped), it was the PC; if it says "El mod tardó ... ms"
    (the mod took ... ms), send it in an issue.
  - Something differs on each PC (an enemy, a door): the mod checks this by itself every few
    seconds and fixes it with the host's data. If it keeps happening, send both ModLog.txt files.
  - If Steam updates Hollow Knight to another version, the mod may stop loading until a version of
    the mod for the new one is released. To go back to the game without mods: section 8.


10. LICENSE AND WARRANTY
------------------------

HKMultiplayer is licensed under the MIT License (LICENSE.txt). It is provided as is, WITHOUT ANY
WARRANTY: use it at your own risk and back up your saves before playing. It is an unofficial fan
project, not affiliated with Team Cherry. Third-party components and their licenses are listed in
THIRD_PARTY_NOTICES.txt.
