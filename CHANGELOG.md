# Changelog

**English** · [Español](CHANGELOG.es.md)

What each HKMultiplayer version added and fixed, newest first. Published versions have their zip, full release notes
in English and Spanish and their SHA256 on the [Releases](https://github.com/Yesid-Robayo/HKMultiplayerMOD/releases)
page. **All players need the same version**: two different versions can't play together.

When a new version is published, it is added at the top with the same content as the *What's new* section of its
release notes.

## 0.66.0 (not released yet)

- **Fixed: in the Trial of the Fool, sometimes no enemies came out after the two Soul Twisters** and the trial couldn't go on. It could
  happen when a player fell in an earlier wave. Reported on Discord.

## 0.65.0

- **New: the version for Hollow Knight 1.5.78 can be updated from the game.** The **Update** button changes only HKMultiplayer and leaves
  the Modding API and your other mods as they are. On 1.5.78, going from 0.64.0 to 0.65.0 still needs the installer; after
  that, the button is enough.
- **Fixed: after beating the Hollow Knight, your health wasn't shown and Focus left the knight stuck.** It happened when going back to the
  bench after the credits. Reported on Discord.
- **Fixed: sometimes the Hollow Knight didn't fall after breaking his chains.** It happened when two players broke different chains at
  nearly the same time. Reported on Discord.
- **Fixed: with a skin, your own Shade Cloak dash trail kept the game's look** while your partners saw it with the skin. Reported on Discord.
- **Fixed: following your partner into the Hornet Sentinel fight could drop you under the floor** and leave you trapped there. It
  happened if the fight started while you were still in the entrance shaft. Reported on Discord.

## 0.64.0

- **New: play with other mods, like Randomizer (experimental).** The Windows package also has a version for Hollow Knight 1.5.78.11833,
  the one most mods are made for. With Randomizer 4, what one player finds, everyone gets. It hasn't been tested between real PCs yet and
  may have bugs; the README explains how to install it. If you don't use other mods, nothing changes for you.
- **Fixed: skins took far too long to reach your partner when playing through Steam.** Steam was sending them much slower than it
  could. The host's world also arrives sooner when joining. If your internet is slow, the game still comes first and skins wait.
- **Back up your coop worlds from the installer.** The **Coop worlds** button backs up your worlds and restores the ones
  you tick without touching the rest. What you had is saved before restoring, and installing or updating makes a backup
  on its own if something changed.
- **The connection warning is no longer in the way at the center.** With a high ping, the yellow text stayed at the top center all the time.
  Now it shows at the bottom left, and smaller.
- **New: connection warnings can be hidden.** In *Pause › Multiplayer › Your knight › Connection warnings* each player chooses *All*,
  *Drops only* (without the high ping one) or *None*.
- **New: choose who to watch while you're down.** Left and right switch between partners who are still standing, even in other rooms.
  Your body stays where you fell and can be revived as always.
- **The text for reviving someone was cut off** if they had fallen next to the edge of the screen. Now it always fits.
- **Three or more players buying the same thing at once with "Shared items".** One of them could miss the refund. Now everyone but the
  one who pays gets their geo back.
- **Fixed: stag stations could charge two players.** If your partner paid while you had the question open, saying yes charged you too.
  Now the question closes and you keep your geo.
- **Fixed: two players using the same toll at the same moment** could both get stuck, with no question on screen. Now one of them gets
  the question and the other keeps moving. You can also use it right after your partner says no.
- **Less work for guests in boss fights.** Replaying some attacks, like Soul Tyrant's teleport, went over the whole room each time.
- **Your friends no longer see "Co-op (0) · None" on Steam** while you're joining or reconnecting.

## 0.63.0

- **Grimm and Nightmare King look the same on both screens.** When he switched targets, one of the players stopped seeing his
  bats, fire pillars, smoke and spikes, which still dealt damage, and he could switch in the middle of an attack. Now
  everyone sees and hears them, the spikes come up in the same place and he only switches between attacks. Reported on
  Discord.
- **Boss attacks missing on one of the screens.** One of the players could not see the shock Uumuu casts on a player, the fire
  trail of Nightmare King's dashes (which still burned), the flash of Grimm's bats or the dust from the dashes and jumps of
  Sly, Oro and Mato. Now everyone sees them.
- **Sheo's paint.** On one of the screens his drops vanished without a splash or a sound, and the room stayed unpainted. Now
  they splash and leave the same stains in the same color for everyone, also for players who come in later.
- **Traitor Lord's smoke.** Whoever loaded the room a bit later saw him wrapped in the dust from his entrance for the whole
  fight, and without his mist.
- **Boss sounds that never stopped.** Looping steps and scuttling, like Grimm's when he evades, kept playing for the rest of
  the fight on one of the screens.
- **Mato's health bar said "Oro".** In the fight against the two brothers, each bar now has its own name.
- **Uumuu's bombs.** When a jellyfish burst, its missile and explosion came out in different places on each screen, or it
  stayed still in the air. Now they come out at the same spot for everyone. Reported on Discord.
- **Sly no longer goes under the floor.** In his last phase, one of the players could see him go below the floor or behind a
  wall when he stopped. The same could happen with any very fast enemy. Reported on Discord.
- **Sly, Oro and Mato kept attacking a player who was already down.** After getting up for their next phase, if the player
  they were attacking went down, they kept going after them. Now they go for whoever is still standing.
- **Arriving at Pantheon bosses.** Whoever did not open the door could move, invisible, while their knight was still coming out
  of the dream, and the boss could already hit them. Now nobody moves or takes damage until they appear. Reported on Discord.
- **Your skin shows during that arrival too**, if it has CustomKnight's `DreamArrival.png` sheet.
- **Absolute Radiance's halo.** On one of the screens it was missing, and a white ball stayed stuck to her for the whole fight.
- **A fight could fail to start.** If someone loaded the room again right after entering (when respawning, for example) or with
  the fight already under way, some bosses never woke up. Seen with Winged Nosk.
- **"Shared items" gave the Pale Lurker's key twice.** It stayed on the ground for the other player and, when they picked it up
  too, both got another one. Now it disappears once someone picks it up. The same goes for charm notches found that way.
- **Joining a fight already under way.** Creatures the boss had already summoned, like Winged Nosk's balloons, did not show up
  for whoever arrived later. Now they see them and can hit them.
- **More boss effects missing on one of the screens.** The dust when Vengefly King and Winged Nosk skim the ground, the hits of Galien's
  scythe (dust, sound and shake), the sound of Elder Hu and the Oblobbles, and the smoke and dust of Brooding Mawlek's jumps.
- **Loose pieces in the room.** The Soul Warrior's sword and Grey Prince Zote's head could be seen lying around while they were
  still alive.
- **The camera in the False Knight and Failed Champion fights.** For a guest it stayed fixed on the center for the whole fight,
  so the edges of the arena were out of view. Now it follows them once the boss's entrance ends, also if they arrive later.
  Reported on Discord.
- **The False Knight and Failed Champion's maggot.** On one of the screens it could look misplaced, away from the body. Now it
  is in the same place for everyone. Reported on Discord.
- **The invisible wall in the second Hornet fight.** In Kingdom's Edge, whoever waited above while their partner fought ended up
  standing in mid-air and couldn't go down to help or revive them. Now they can get in; once inside, nobody leaves until the
  fight is over. Reported on Discord.
- **"Shared items" tells you what it does.** When you turn it on mid-game, a message explains that it counts what you pick up
  from that moment on, and how your friend can get what you already had. Reported on Discord.

## 0.62.0

- **Colosseum walls you could walk through.** Whoever entered or came back with a trial already started didn't have the
  side walls (nor the ceiling, in the first two trials): they couldn't see them and walked through them. Now they're
  there for everyone, and someone still outside can walk in even with the walls closed, but not back out. Reported on
  Discord.
- **Colosseum walls that passed over you.** On a guest's PC, a stutter or lost data right as the walls came in could make
  a wall jump over your knight and leave you outside. Now it always pushes you, as in the original game.
- **Achievements for finishing the game.** After the credits you went straight back to your bench, skipping the game
  completed screen, which is the one that gives Completion, the speed achievements and the Steel Soul ones, and unlocks
  Steel Soul mode. Now you see it before going back. If you already finished the game, finish it once more to get them.
  Reported on Discord.
- **Empty journal after the ending.** After the credits, the list of the Hunter's Journal could be blank until you
  restarted the game. Reported on Discord.
- **Radiance beams that stayed on.** If the Radiance passed from one PC to another in the middle of her beam attack (when a
  player went down or paused), one burst could stay on, dealing damage, together with the next ones. Now it carries on
  from where it was and turns off on time. Reported on Discord.
- **Radiance beams pointing differently on each screen.** In the eye beam bursts, one player saw the beams in one
  direction and their partner in another. Now they point the same way for everyone.
- **Pause menu locked during a fight.** If a boss's entrance scene passed from one PC to another halfway through, a player
  could be left unable to open the pause menu for the whole fight. Seen with the Absolute Radiance.
- **Fewer false antivirus warnings with the installer.** Several antivirus programs mistook it for a dangerous program.
  It's lighter now and does the same as before. Some may still warn about a new version by mistake.

## 0.61.0

- **New: anyone can host the world when the usual host isn't around.** While you play as a guest, the mod keeps a
  copy of the world on your PC. If your host can't play, open "Host": the copy is in your list as "Copy of" and their name, and
  you host it like any other world, with your own character and everyone else's. When the usual host comes back and
  joins you, they get their character and everything you played, and next time they host it with all of it. If each of
  you kept playing on your own, both sides are combined when you meet again: whatever anyone did stays done. The host
  can turn it off with "World copy for guests". Suggested on Discord.
- **New: return to the last bench.** A button in the pause menu takes you to the last bench you rested at, without dying
  or losing geo. Only the player who presses it travels, and the others see a notice. It doesn't work in fights, dreams,
  the Colosseum, the White Palace or Godhome. It's off by default: the host turns it on with "Return to last bench" in the
  game settings. Suggested on Discord.
- **Fixed: the third trial of the Colosseum of Fools no longer gets stuck.** After the two Soul Twisters, the enemies
  of the next wave could stay hidden forever, leaving nobody to kill and the gates shut. Now they always come out, even
  if the player they were with goes down. Reported on Discord.
- **Fixed: typing in the chat no longer triggers game actions.** Sitting on a bench, typing the inventory key opened
  the inventory and the jump key made the Knight stand up. Now the game ignores every key while the chat is open.
  Reported on Discord.
- **Fixed: with "Shared items", buying something your partner just bought no longer costs geo.** If your shop was
  already open when your partner bought it, the shop still offered it and charged you again for something you already
  had. Now it isn't charged and a notice tells you why. And if you both buy the same thing at the same moment, only one
  of you pays. Reported on Discord.
- **Fixed: the Radiance no longer stands still forever in the middle of the fight.** If she switched from one player to
  the other just as she was getting ready to cast a spell, she asked for it twice and kept waiting for one that never
  came. Now she keeps attacking as usual. Reported on Discord.
- **Improved: no more stutter when joining.** The game froze for a moment when a partner reached your room, when someone
  joined the game, and when a skin arrived or changed. Now all of that is prepared ahead of time or little by little,
  and the game stays smooth.
- **Improved: saving no longer freezes the host's game.** With an advanced save, every save and every player joining
  could cause a stutter, longer when the disk was busy.

## 0.60.1

- **Fixed: in the Soul Tyrant dream, whoever is left outside can get in and whoever is inside can no longer walk
  out.** The entrance barrier took the wrong side as the arena: the player outside couldn't pass and the one inside
  walked out, so the group ended up split on both sides and nobody could revive the fallen player. Now the barrier
  lets players in, as with every other boss. Reported on Discord.
- **Fixed: the health bar of the Soul Tyrant's second phase shows its name.** It said "Soul Master".
- **Fixed: Markoth no longer freezes in mid-air or vanishes during the fight.** When he passed from one player to
  another, he could get stuck in his shield attack for good, or fly off out of the arena where nobody could see or hit
  him. Now he keeps attacking and stays in the arena on every screen. Reported on Discord.
- **Fixed: Galien and the other dream warriors no longer fly out of the arena when they pass from one player to
  another.** In the Pantheons, whoever took him over could see him leave the screen while the other could not find
  him. Reported on Discord.
- **Fixed: Galien's scythe in the Pantheons is the same for everyone.** Each player saw a different scythe that chased
  only them, and one of them might never see it. It already worked in his room in Deepnest.
- **Fixed: talking to the Nailsmith after getting the Pure Nail from the host no longer freezes the Knight.** If a
  character got the fourth nail upgrade with "Match the host's level" or "Shared items", the Nailsmith stayed in his hut
  and talking to him opened an empty dialogue box that never closed. Now he leaves his hut, as after his last upgrade;
  if you are already inside, he says goodbye when you talk to him and then leaves.
  Characters already in that state are fixed when they load the world. Reported on Discord.
- **Fixed: after buying the Pure Nail, the inventory cursor works again.** If a partner's nail upgrade arrived while
  you were buying yours, the nail ended up with one upgrade too many. The Nailsmith's dialogue froze, and the inventory
  showed no cursor or descriptions and drew the old nail. The nail now stops at the Pure Nail, and characters that
  already had the extra upgrade are fixed when they load the world. Reported on Discord.

## 0.60.0

- **Fixed: the Gruz Mother hurts everyone again with three or more players.** When she passed from one player to
  another before waking up, she could wake up unable to hurt anyone but the player moving her, and sometimes nobody at
  all. The same could happen to any enemy that hurts with a separate part. Now her hits land on every screen.
  Reported on Discord.
- **Fixed: the gates open at the end of the Gruz Mother fight.** When she died, one gate could vanish and the other
  stay closed for good, so nobody could leave the arena that way. Now both open when her babies are dead, as in the
  game, on every screen. Reported on Discord.
- **Fixed: the puffy Royal Waterways enemies hurt and take hits the same on every screen.** Once puffed up, on the
  screens of the players who weren't moving one, it was still small to the touch: it only hurt and took hits right
  in the middle, so it seemed to do no damage and needed many more hits. Now it's the same size for everyone.
  Reported on Discord.
- **Fixed: crossing a closed arena gate to help can no longer drop you into the floor.** When a partner outside
  crossed into an arena whose gate sits in a slot in the floor, they could fall into it. Now the slot is covered while
  they cross.
- **Fixed: Replay boss against the Gruz Mother brings you back through a normal door.** After the rematch everyone
  came back through a hidden passage under her arena, and the screen stayed black until you walked out of it. Now
  you come back through the side door of the room.

## 0.59.0

- **New: heal a partner with Focus.** A host setting (under *Falling and reviving*): hold Focus right next to a hurt
  partner and the mask goes to them instead of you. It costs the same soul as healing yourself and looks and sounds
  the same; your partner sees their mask fill and a notice. Keep holding and you go on healing them until they're full.
  To heal yourself, step away from them. It's off by default. A player asked for it.
- **Fixed: your partner no longer floats or sinks in the City of Tears lifts.** On a slow connection, whoever wasn't
  running the lift saw their partner floating in the middle of the cage on the way down, or stuck under the floor on
  the way up. Now they stand on the lift floor the whole ride, on both screens. Reported on Discord and GitHub.
- **Fixed: a partner's shade looks the same on every screen.** Before, each player saw the shade in a different place
  and attacking them: your hits didn't show on the owner's screen, sometimes something hit you that nobody else could
  see and, when you killed it, it suddenly vanished on their screen. Now one player moves the shade (its owner, if they
  are in the room) and everyone else sees it in the same place doing the same thing, with everyone's hits taking its
  health and its death in plain view. Reported on GitHub.
- **Fixed: Oro and Mato no longer get stuck halfway in the Pantheon of the Master.** If each player hit a different
  brother, when one fell the other could freeze forever waiting for his brother, and the fight never ended. Now both
  brothers always fight in step and the fight ends with their bow, as in the game. Reported on Discord.
- **Fixed: the Multiplayer menu no longer stutters with the waiting room open.** When hosting or joining from the
  title menu, the waiting room dropped the FPS a lot (to about 45 on a fast PC, lower on others). Now the menu runs as
  smoothly with the room open as without it. Reported on GitHub.
- **Fixed: a large skin no longer sends the ping through the roof while it arrives.** On a slow connection, a partner's
  skin (CustomKnight ones weigh up to 25 MB) filled the host's upload for minutes and everyone's ping went from 400 ms
  to over a second. Now the skin only uses the spare bandwidth: the ping stays almost the same and the skin takes as
  long as the connection allows. Reported on GitHub.
- **Fixed: in the Soul Tyrant dream you can now drop into the second phase to revive a partner.** If someone fell and
  the others were still up top when the boss broke the floor, the second-phase barriers wouldn't let them down, and
  the fallen player was left below where nobody could revive them. Now whoever is on top drops into the arena, as in
  the other fights. Reported on Discord.
- **Fixed: someone who falls on a spiky flipping platform can now be revived.** In Crystal Peak the body stayed on
  the platform, and whoever stepped up to revive them flipped it and got spiked. Now the body is left at the last safe
  spot, as when falling on spikes. Reported on Discord.
- **Fixed: the battle with the Soul Warrior guarding Shade Soul no longer ends by itself.** If a player died (with
  revive off) and came back to the room while the battle was on, their game counted it as won and ended it for
  everyone: the doors opened with the Warrior still alive and you could walk out. Now whoever comes back joins the
  battle as it is. Reported on Discord.
- **Fixed: the Pure Vessel no longer sinks into the floor and dies on its own.** In Godhome, when the boss passed from
  one player's game to the other's, it could fall through the floor: it vanished, came back with only its nail sticking
  out of the ground and died a moment later without anyone beating it. Now it stays on the floor for the whole fight.
  Reported on Discord.
- **Fixed: no more stutter from the mod when entering a room.** On entering a room (or when a pantheon boss
  appeared) the mod searched the whole room for doors, walls, grass and characters all at once, and on a slow PC that
  froze the game for a tenth of a second or more. Now the search is spread over a few frames and done once for
  everyone who needs it, so the game no longer stutters. The mod also no longer creates new memory every frame while
  you play, which made the game stop to clean it up more often, and the host no longer stutters every 30 seconds when
  a guest's character arrives to be saved: it's read and saved in the background. Reported on Discord.
- **Fixed: the "fallen" banner no longer covers the high ping warning.** Both were shown in the same spot at the top
  of the screen; now the connection warning moves down while the banner is shown.

## 0.58.0

- **New: replay a boss.** In the original room of a boss your group has already beaten (Hornet in Greenpath, the
  Mantis Lords, Soul Master...), the pause menu's *Multiplayer* page now has a **Replay boss** button, and anyone can
  press it, including whoever joined late and never got to fight that boss. It takes you to the Hall of Gods version
  of the boss, at normal difficulty (the Attuned level), and your partners in the same room who are free join you
  with a notice. Your game doesn't change: the boss stays defeated, it gives nothing and checks off no statue, and
  dying inside leaves no shade and costs no geo, as in the Hall of Gods. When it ends (or if you die) everyone goes
  back to the original room through the nearest door. Inside the rematch the pause menu has a **Leave the rematch**
  button that sends only you back to the original room (standing, without dying) while the others keep fighting.
  A player asked for it on Discord.

## 0.57.0

- **New: "Shared items".** A host setting (under *Game*) so that whatever one player picks up, everyone connected gets
  too: abilities and spells, charms and notches, keys, maps, relics, pale ore, rancid eggs, nail arts and upgrades, and
  mask and vessel fragments. The item also disappears from the other players' room, so nobody collects it twice. Geo
  and essence aren't shared, and whatever is spent (keys, ore) each player spends their own. It's off by default:
  without it, each player collects their own, as always. A player asked for it on Discord.
- **New: PvP.** Another host setting (under *Game*) so players can hurt each other at any time, without challenging
  each other to a duel. Each nail or spell hit takes one mask, and whoever drops to zero goes down (or dies, if
  "Revive" is off) as with an enemy. It doesn't count against someone who is down, paused, sitting on a bench, in a
  cutscene, going through a door or reviving someone. It's off by default. The friendly duel stays the same.
- **New: games of up to 8 players (experimental).** Up to 8 players now fit without the host having to do anything.
  More than 4 is experimental: the network, the menus and the difficulty were designed and tested mostly for 4, and
  when the fifth player joins everyone gets a notice. Anyone who prefers the old limit can lower it under *Options ›
  Players in your games*. The corner panel shows 3 partners (downed ones first, then those with the least health) and how many more there are below them, the pause menu's *Partners*
  page goes 3 at a time and the waiting room lists them two per line. From the fifth player on, each one adds half as
  much extra health to bosses and enemies (otherwise, with 8, a boss could have 22 times its health). On Steam, the game
  shows as "Co-op (N)", without the "/4".
- **Fixed: a duel could be lost to a hit the game ignored.** A hit that arrived during the invulnerability after
  another one counted as a defeat even though it took no health. Now it's ignored, as in the game.
- **Fixed: the False Knight kept running against the gate.** Mostly with 3 players, he sometimes slid to a wall of the
  arena and stayed there in his running animation, without attacking, until someone stunned him. It happened when
  control of the boss changed from one player to another mid-run, or when a player stayed outside the arena. Now he
  stops running and keeps fighting. A player reported it on Discord.
- **Fixed: Gruz Mother didn't wake up.** With several players she could stay asleep and invincible: hits and pogos did
  nothing and she blocked the way through the Forgotten Crossroads. Now she wakes up as soon as any player is next to
  her and hits her. A player reported it on Discord.
- **Fixed: the City gate locked out whoever arrived later.** If a player placed the City Crest and went in while their
  partner was in another room, the gate fell behind them: the partner found it closed, unable to place their crest
  (already used up) or get in. Now the gate stays open until every player in the game has gone through. A player
  reported it on Discord.

## 0.56.0

- **Fixed: Durandoos walking backwards and stuck in place.** In Greenpath, a Durandoo that passed from one player's game
  to the other's right as it turned around kept walking the wrong way, facing backwards, until it walked into the rock
  and stayed there walking on the spot. Now it keeps the direction it was facing, and turns at walls and other enemies
  as usual. The same applies to other enemies that turn around as they walk.
- **Fixed: the Vengefly King's health bar was called "Colosseum of Fools".** In Greenpath (the fight where Zote is
  rescued) the bar now shows his name.
- **Fixed: a partner stuck with the healing effect.** If you left the room while your partner was focusing, the white
  healing lines could stay over their head when you came back, even while they jumped and ran. Now they go away when
  the healing ends.
- **Fixed: the Knight kept running with the pause menu or the chat open.** If you opened the pause menu or the chat
  while running or dashing, the Knight kept sliding at the same speed: with the chat he could go through an exit into
  the next room, and with the pause menu he went past the exit without changing rooms and fell into the void forever.
  Now he stops in place, as in the game's own menus. If he is falling through an exit at the bottom of a room when you
  pause, the pause menu closes by itself and he reaches the next room.

## 0.55.0

- **Fixed: Grimm's flames stuck after defeating him.** In the Troupe quest the flame counter is shared by the world, and if a flame was counted twice it went past 3: the Grimmchild charm showed its three flames empty, the map showed none and nothing happened in the tent. The host now keeps the counter in line with the flames really collected in the current phase, and it also repairs worlds that already got stuck.
- **1.75× boss health**: new value for the *Boss health* option, between 1.5× and 2×.
- **Fixed: enemies alive for whoever walked in later.** If one player cleared a room alone, the partner who came in
  afterwards still saw those enemies: they hit them, couldn't be killed, and after a few seconds vanished mid-fight. Now
  whoever walks in finds the room as the other player left it.
- **Fixed: Hoppers frozen in place.** In Kingdom's Edge, a Hopper (and other enemies that wake up when you get close,
  like the flies there) could freeze for good right when you touched or hit it, if your partner had been near it
  before. Now it wakes up and keeps jumping. The same goes for the Gluttonous Husk in the City of Tears houses. Enemies
  waiting to land (like the Great Hopper mid-jump) can no longer get stuck when your partner's game passes them to yours.
- **Fixed: the City of Tears lift sank you into the floor.** If your partner rode a lift down onto you (for example
  after you dashed under it), it pushed you through the floor. Now it bumps into you and goes back up, as in the game,
  for both players.
- **Fixed: floors that wouldn't break with Desolate Dive.** In Kingdom's Edge, when both players dove at about the
  same time, the floor broke for one and stayed whole for the other. Your partner's dive also no longer makes those
  floors go soft under your feet for a moment.
- **Fixed: joining a Colosseum trial halfway.** Whoever walked into the arena after the trial had started (through the
  gate, or coming back after dying) didn't see the ceiling and walls where they had moved: they could climb through a
  ceiling that was solid for the other player, and the enemies their game moved went through it. Also, if they had left
  and came back, an enemy of the current wave could disappear for both and the wave never ended. Now they find the
  arena as it is.
- **Fixed: Sturdy Fools surviving the floor spikes** in the Colosseum when your partner's game was moving them.

## 0.54.0

- **New: update from the game.** When a new version comes out, Multiplayer shows **Update to …**: it always fetches
  the latest one, and only what changed (the mod, about 1.5 MB, and the Modding API if it changes), checks that it's
  signed by the mod and installs it for the next time you open the game. If the host has a newer version when you join,
  the message tells you. It never updates on its own, and if something fails (no connection, your antivirus blocks the
  download...) your version stays the same. You only need the installer if Steam updates Hollow Knight. This 0.54.0
  still installs with the full package; the next ones can be installed with the button.
- **Fixed: the second player couldn't get the Crystal Heart.** Once a partner had the Crystal Heart, the bridge in its
  room was already broken when the other player walked in, so they couldn't reach it. Now the bridge stays in place for
  whoever doesn't have it yet, and each player picks up their own Crystal Heart, like the King's Brand.
- **Fixed: Soul Twisters frozen in place.** In the Soul Sanctum, a Soul Twister could stop moving and attacking for
  good when the other player's PC took over moving it. Now it keeps teleporting and firing on every screen.
- **Fixed: Soul Master's orbiting orbs duplicated.** If the player whose PC moved Soul Master died while his orbs were
  spinning, those orbs stayed spinning forever and the next spin showed 8. Now they vanish for everyone and each spin
  has its 4 orbs.
- **Fixed: Brooding Mawlek asleep, invisible and hitting.** Sometimes Brooding Mawlek didn't wake up even with both
  players next to it: it stayed asleep, invisible, and hit whoever stood under it. Now it wakes up when a player walks
  in, and it doesn't hurt anyone while it waits for the others.
- **Fixed: an Oblobble stuck at the top of the Colosseum.** In the Trial of the Conqueror, if another player's PC
  took over an Oblobble while it was flying into the arena, it went back up and could stay stuck above the arena,
  where it couldn't be hit and the wave never ended. Now it finishes coming down from where it was. This also stops
  other enemies from repeating their attack when their PC changes.
- **Fixed: Crystal Peak crushers stopped halfway after pulling the lever.** For the second player, a crusher could stop
  down in the corridor instead of up in the ceiling: a dark block that was hard to see, that hit or blocked the way
  and that you could bounce on, while for the other player the path was clear. Now they all stop up top, the same for
  everyone.
- **Fixed: the Traitor Lord didn't show up.** If a player came back to his room (or arrived late) with the fight
  already started, walking into the arena restarted it for everyone: it waited again for mantises already beaten and
  the Traitor Lord never came out, or, if he was already fighting, the gates didn't open after beating him. Now whoever
  arrives joins the wave in progress.
- **Fixed: floor hatches that looked closed but let you through.** In arenas entered through a hatch in the floor, like
  the Traitor Lord's, you could drop through it and leave even while it was closed. Now it blocks you like in the base
  game.

## 0.53.4

- **Fixed: the world lost progress when a guest left the game.** Sometimes, when a guest went back to the main menu,
  part of the world's progress went back to how it was at the start and was saved like that: Sly's and Iselda's shops
  closed again, stag stations to open again, doors and bosses as if nothing had happened. It didn't happen every time,
  which made it hard to spot. It no longer happens, and a guest who leaves can't leave their character blank either.
- **Fixed: the second player couldn't get the King's Brand.** Once a partner had the King's Brand, the other player was
  thrown out of its room as soon as they walked in: the cave-in after picking it up played for them, without the brand,
  and the way back stayed blocked. Now each player picks up their own King's Brand, like any other item.

## 0.53.2

- **Fixed: stuck while talking to the Little Fool in the Colosseum when a partner started a trial.** If your partner
  accepted a trial while you were talking to the Little Fool (for example, paying him to unlock another one), the
  conversation was cut halfway: the box stayed on screen, with no HUD, and your knight couldn't move. Now the
  conversation goes on normally and the gate still opens. The same goes for any character you are talking to: what a
  partner does no longer cuts your conversation.
- **Colosseum trials are paid once for everyone.** If anyone pays the Little Fool for a trial, it is open for everyone:
  its board unlocks on the other players' screens too and they can accept it without paying again. What someone had
  already paid before this version counts for everyone too. Winning each trial and its reward are still each player's
  own.
- **"Unstuck" leaves the character ready to talk again.** When it closes a box left on screen, it also removes the
  character's name and you can talk to them again without leaving the room.

## 0.53.1

- **Fixed: empty yes/no frame on screen when a partner pays a toll.** When another player used a toll machine (like the
  bench in the Ancient Basin), you got the frame of the yes/no box, with no text, and it stayed on screen. Now only the
  player who pays sees the question; your knight no longer turns or looks up either.
- **"Unstuck" closes a box left on screen.** If a dialogue box or a yes/no question stays open with nothing closing
  it, *Unstuck* (Multiplayer panel in the pause menu, *Partners* page) closes it and gives you back control and pause,
  with no need to restart the game. If there is none, it takes you to the last safe ground, as always.

## 0.53.0

- **New: waiting room.** Picking a world in *Host a world* no longer loads it right away: a room opens where the host
  sees the code (hidden until *Show code*), their IP, who joined, everyone's ping and who is ready, and can change the
  game settings before starting. Friends join with the address and code (or through Steam) and press *I'm ready*. When
  the host presses *Start* (if someone isn't ready, it warns once and starts on the second press), the world loads and
  each guest gets it as soon as the host is playing. *Back* closes the room for the host and takes a guest out of it. If
  you join through Steam with the menu closed, the room opens by itself.
- **Joining later still works:** once the game has started you can still join with the same code; the room says it
  already started and you go straight into the host's world.
- **Tidier Multiplayer menu:** the Discord banner no longer covers *Back*. This PC's options (check for updates, revive
  volume and Steam games) move to their own *Options* page, next to *Report a problem*.
- **Simpler health bars:** the boss bar and the enemy bars are now a thin light line on a dark background, in the white
  of the masks, instead of red with a grey frame. The boss name uses the same white.
- **New: backups from the menu.** Every world in *Host a world* has a *Backups* button: the world's list of backups, and
  in each one who is there and what each character has (time, masks, vessels, nail, abilities, charms and geo), marking
  the one that had more than now. From there you restore **the whole world** or **just a friend's character**, without
  touching files. The current state is saved before restoring, so it can be undone.
- **No character gets lost:** if a friend arrives with less progress than they had saved (fewer masks, abilities, charms
  or less play time), the host first makes a rescue backup with the previous character and shows where it is.
- **More backups:** the last 10 times the world was opened are kept, plus one per day for the 10 days before. It used to
  be only the last 5, and opening the world several times in a row deleted the good one.
- **The world is saved when closing the game** also when the host plays alone. Before, everything since the last
  autosave (up to 2 minutes) was lost.
- The log says what each character has when joining and when saved, so a report shows when something was lost.
- Network protocol 6 (everyone needs the same version): room messages.

## 0.52.2

- **Vengeful Spirit for everyone:** once a player picked up the Ancestral Mound shaman's spell, she told everyone else
  they already had it and wouldn't give it to them. Now each player gets it on their own. Whoever was left without it
  gets it back when entering the world: the shaman summons it again.
- **Grimmchild no longer appears at the start:** every player who joined a world got the Grimmchild charm right away,
  before lighting the Nightmare Lantern. Whoever has it that way loses it when entering the world (if equipped, it's
  unequipped). It's still given to partners once someone receives it from Grimm.
- **Charm page:** a player who got Grimmchild from a partner, with no other charm, now sees the charm page in the
  inventory (also whoever already had it that way, when entering the world).

## 0.52.0

- **Cloak color:** every player can pick their cloak color in *Pause › Multiplayer › Your knight*, so the
  knights don't get mixed up in a fight. There are 15 colors, each with five shades from very dark to very light; in the
  menu every option is shown in its own color. Everyone sees it, you included, and the mask stays as in the game. If you
  wear a skin, the skin is shown. The README has a short guide to the cloak color and skins.
- **Reorganized pause Multiplayer menu:** more space between blocks, the same text size on every page and the lists
  (players, partners, settings) aligned to the left so they're easy to scan. Each setting is a button showing its value that changes when you press it, and the game
  settings are grouped (health and difficulty, falling and reviving, screen, map, travel and game). *Skin & sound* is now
  *Your knight*.
- **Friendly duel:** challenge a partner in your room from *Pause › Multiplayer › Partners* with their **Duel**
  button; they accept in the same place. During the duel each player's nail and spells take one mask from the other.
  Nobody goes down or dies: whoever would drop to zero loses, and when it ends everyone gets back the masks they lost.
  It also ends if you split up, if one of you goes down to something else or if either of you presses **End duel**. It
  isn't available in Godhome fights. While it lasts, a sign at the top of the screen says so (and so does a pending
  challenge, with the seconds left).
- **Chat opens with Enter**, like in most games, instead of T, which the game uses.
- **Warning when someone joins as a new character:** if a player joins a world that already has saved characters and
  starts from scratch (usually because they changed PC, reinstalled the game or deleted its data folder), the host sees a
  notice. Their old character is still saved in the world.
- **Out-of-sync detection:** while you play, every PC now quietly checks that the room looks the same for everyone
  (which enemies are alive, levers, walls, chests and the story progress). If something differs for a few seconds, the
  host writes which item it is in the log, so a problem can be tracked down from a report. It only writes to the log: it
  doesn't change your game or add anything on screen.
- **The log says if something from the game is missing:** on startup the mod checks that the game has everything it
  uses and, if something is missing (for example after a game update), writes its name to the log.
- **More reliable enemies when people switch rooms:** when control of an enemy changes hands several times in a row
  (people entering and leaving the room mid-fight), an old message arriving late can no longer hand the enemy back to
  someone who already left.

## 0.50.0

- **Report problems on Discord:** *Multiplayer › Report a problem* now takes you to the
  [Discord server](https://discord.gg/xAa9xr9P8h): the **Report on Discord** button opens the server and a folder with a
  clean copy of your log (no user folder, names, IPs or game codes), ready to attach to the form in `#bug-reports`. The
  server is in English.
- **Join the Discord** from the *Multiplayer* menu: help, people to play with and a ping when a new version is out.
- **The installer has a Join the Discord button** too, next to *What's new*.
- **Everything translated:** the texts from 0.48 and 0.49 (keys, doors, items, the party health option) now show in every language, and key and area names use the game's own official names.
- **Cleaned-up log:** tidier and easier to share in a report.

## 0.49.1

- **The tram no longer locks anyone up:** if you used a station's call box after a teammate had already called the tram,
  or a console inside it while they were riding or using it, your knight froze for good and you had to close the game.
  Now you get control back right away, and the call box stops offering itself once the tram is already at the station.
- **The tram comes and goes the same for everyone:** if a teammate rides away while you wait at the station, you see it
  close its door and leave, and you can call it back. If it arrives at your station, you see it pull in. And if you're
  inside when someone calls it from another station, you ride along.

## 0.49.0

- **Quests share one world, like in the game:** when someone rescues Bretta or Sly, they are rescued for everyone (her
  house and Sly's shop open for the whole group). When Quirrel, Cloth, Tiso, Zote, Cornifer or Hornet move or leave, they
  do it for everyone. Before, each player had to repeat it and saw a different world from their partners. What you had
  already done in an earlier version moves into the world when you join again.
- **The Delicate Flower is a group quest:** one player delivering it is enough; then each player talks to the mourner and
  gets their own reward.
- **You see what your partners are told:** when a partner in your room talks to a character, the conversation shows in a
  box at the bottom, page by page, without stopping you. Nobody misses the story. If you saw it, it counts as heard: when
  you talk to that character yourself, they don't repeat it and tell you what comes next. Whoever wasn't there hears it
  in full. Your choices (not paying, turning down the bank…) stay yours.
- Still per player: purchases, the bank, charms, nail upgrades (also the Nailsmith's fate, so nobody loses theirs),
  essence and the Seer's and the Grubfather's rewards.
- **Quirrel is where your partners see him:** when you walk into a room where a partner already found him, he stays
  there for you while that partner is inside. At Queen's Station whoever arrived second no longer saw him. And where
  Quirrel leaves once you get an ability (Mantis Claw in Greenpath and at the Station, Crystal Heart in Crystal Peak), he
  leaves as soon as anyone in the party has it, the same for everyone; before, one player saw him and the other didn't.
- **Hollow Knight, second time and later:** once he has broken free before, the fight starts by walking into his arena.
  It only started for whoever walked in: on the other PCs he stayed hanging, and for the one who walked in he vanished
  after the roar. Now it waits until everyone is inside and starts for everyone at once, like the other bosses.
- **Bosses no longer get easier when someone goes down:** a downed partner still counts for the extra health, so the
  others keep dealing the same damage per hit; the idea is to revive them and keep hitting together. Before, with two
  players and the default settings, the one left standing dealt 1.5× more.
- **New host option, "Same extra health for the whole party" (on by default):** every player counts, wherever they are,
  so boss and enemy health and the damage of each hit always stay the same. Turn it off to count only the partners in
  your room, as before.
- The settings table in the README said pause stopped the game by default; it doesn't since 0.47.0.
- **Pause no longer keeps you safe in older worlds:** in worlds created before 0.47.0, "Pause stops the game" had stayed
  on Yes even if the host never chose it, so pausing mid-fight still kept you safe. Those worlds now use the default (No);
  if the host wants pause to stop the game, they pick it again in the settings and it is kept.
- **HUD gone after changing rooms mid-conversation:** if the game took you to another room while you were talking to a
  character (going with the host, entering a dream or a Pantheon together), an empty dialogue frame stayed on screen and
  the HUD didn't come back. Now the box closes and the HUD, pause and control return.
- **Invisible and without HUD after being taken to another room:** if the game took you away while something in the
  room had you hidden (for example, caught in the Distant Village bench trap), you arrived invisible and without HUD. Now
  both come back as soon as you have control.
- **Distant Village bench trap:** after struggling, the others now see you hanging in the web of the den below, like you
  do, instead of you vanishing until you break free.
- **Xero:** when he dies on a partner's PC, his swords no longer leave an error in your log.
- **Wave arenas left halfway:** if you left an arena mid-fight (going with a partner, reloading the room) and came
  back without resting, a wave could wait forever for enemies that never showed up (in Queen's Gardens, for example).
  Now the arena starts over, like after dying.
- **Leaving a game is safer:** if the network is slow to shut down, it is no longer closed halfway while still in use.

## 0.48.0

- **Doors opened with a key now open for everyone:** when a partner places the City Crest, uses a Simple Key (Jiji's door,
  the City sewer hatch, the Pleasure House, the Junk Pit coffin), the Elegant Key or the Love Key, everyone in the room
  sees the door open like they do. Before, it only opened on their screen and the others still saw it closed until they
  left and came back.
- **The key is used up for everyone:** if a partner opens a door, your key for it is used too, as if you had used it. That
  way nobody ends up with spare keys. If you had no Simple Key, the next one you get is already used; a Crest, Elegant Key
  or Love Key you get after its door was opened is used straight away. A notice tells you what happened.
- **The City gate waits for everyone:** it slams shut behind you once everyone in the room has gone through, and at the
  same time on every screen. Before, it fell as soon as the first player passed and anyone left outside couldn't get in
  that way.

## 0.47.1

- **Enemies, shades and room changes back in order:** since 0.46.0, an enemy could sometimes freeze when the room's owner
  changed, what a guest did on entering another room reached the players in the previous room, and on joining you didn't
  see the shades that were already there. Everything in the game goes through a single ordered queue again; the network
  thread from 0.46.0 stays.
- **The connection copes better with a rare error:** a malformed packet can no longer corrupt later messages, and a
  one-off failure on the network thread no longer leaves the host open but refusing everyone.
- **The game code no longer shows on screen when you open the game** (it's still in *Pause › Multiplayer*, hidden until
  you reveal it), **and neither the code nor any IP goes into `ModLog.txt`**, which is what you attach to an issue.
- **A hit on a Crystal Hunter crystal during an owner change** is no longer lost.
- **Quick messages on a controller: now L3 or R3, then the right stick.** Just tilting the right stick no longer sends
  anything, so they don't go out by accident. You have 2 seconds to choose; pressing L3 or R3 again cancels. Keyboard is
  unchanged (1 to 4).

## 0.47.0

- **Online pause without invulnerability (default):** *Pause stops the game* now defaults to **No** in co-op: opening the
  pause menu no longer freezes time or protects you from enemies and bosses. If you fall or die while paused, the pause
  menu closes automatically so you aren't stuck behind it.
- **Game code & IP hidden by default:** in *Pause › Multiplayer*, both your IP and the game code are now hidden by default
  with buttons to show or hide them (*Copy code* still works without revealing the code on screen).
- **Crystal Hunter & Crystal Guardian:** Crystal Hunter's stuck crystals now sync properly across PCs and can be deflected
  or broken with nail strikes or spells by any player; Crystal Guardian's laser turrets no longer stay stuck when ownership
  changes.
- **Dream Nail dialogue softlock:** if another player breaks or disables the object you were reading with the Dream Nail
  (such as a grub jar), the dialogue closes cleanly and returns control instead of leaving you frozen and unable to pause.

## 0.46.0

- **Dedicated network thread** (#17, #29): packet encryption, acknowledgments, resends, keepalives, large transfers and
  sending now run on their own background thread instead of Unity's main thread. Long room loads, frame hiccups or
  Alt-Tab no longer freeze the connection or trigger false silence warnings, and the host has less work per frame.
- **4 independent reliable channels**: combat (hits, enemy health/events, revives, shades), world (sessions, room
  changes, switches, shared progress), social (chat, pings, map markers, skin metadata) and bulk transfers (world saves
  and skins) now travel on separate channels packed by priority. A lost skin or world chunk no longer delays hits,
  enemy deaths or room transitions.
- **Steam networking**: `SteamNetworkingMessages` now reads messages in batches of up to 64 per call directly from the
  network thread, reducing frame overhead when playing through Steam.

## 0.45.1

- **Markoth in the Pantheon** (#31): he no longer flies out of his arena when the other player takes him over, and
  reloading the room during a Pantheon no longer leaves you stuck after beating the boss (and the bindings are kept).
- **Hornet's needle**: it no longer looks stretched or shows its thread at the wrong time on the partner's PC, the thread
  no longer stays behind, and Hornet no longer freezes forever if she changes PC with the needle in the air.
- **Rematch after everyone falls**: when you come back to a boss room where everyone fell, the fight waits for the
  others to arrive (up to 60 s) instead of starting with the first one who walks in.
- **Gruz Mother**: she no longer ends up dealing no damage to anyone if she changes PC right as she wakes up.
- **Moss Knight**: you can pogo on it, and feel the recoil when you hit it, from the PC that isn't moving it too.
- **Match the host's level**: it now also gives the maps, the quill, pins and markers, keys and items (lantern, tram
  pass...), unbreakable fragile charms, Kingsoul or Void Heart, and essence.
- **Network drops** (#29): the connection waits up to 30 s (it was 20) before giving up, sends less while it's down and
  recovers faster when it comes back. Reconnecting no longer stutters while loading the partner's skin.

## 0.44.0

- **Pantheons together**: when a Pantheon starts, everyone goes through the entrance room (with the Godseeker's text) and
  nobody moves on to the first boss until the others are done with theirs. Before, the partner reached the first boss
  alone and fought without the other player.
- **Failed Champion in a Pantheon** (#28): beating it no longer sends the partner back to the Atrium; the Pantheon goes on
  for everyone.
- **Pantheon bosses the same on every PC**: the Mantis Lords show up when you arrive together; Uumuu's small jellyfish
  appear on every PC and popping them from any PC breaks its shield; Markoth's shield attacks on every PC and whoever
  arrives later sees it too; the winged Nosk transforms once everyone is in (a single Nosk, and nobody falls out of the
  arena), and Xero's swords keep attacking when another PC takes him over.
- **Short slashes**: the very quick attacks of some bosses (Hive Knight) now also hit the player who isn't moving the boss.
- **Short network drops** (#29): a short drop no longer kicks anyone out of the game; the connection waits up to 20 s and
  catches up when it comes back. A notice at the top center tells you when the ping is high or the connection is unstable,
  and "Connection restored" when it's back.
- **Report a problem, inside the game**: it shows the steps in the menu itself, with buttons to copy the log, open the
  GitHub *issue* with the version and a summary already filled in, and open the folder with a copy of the log without
  your personal data, to drag it in if the text doesn't fit.
- **Your partner's dash** (#30): it looks the same as on their screen. Before, it always left leaves and a white splash,
  even with no grass or water around.

## 0.43.0

- **macOS** (tested by the community): installer and package for Mac, contributed by
  [Liam Murray](https://github.com/Lermatroid). Mac and Windows players can play together.
- **Native Linux (experimental, not tested yet)**: package and installer for the Linux version of the game. With
  Proton, the Windows package keeps working.
- **Report a problem**: new button in the *Multiplayer* menu (main menu and pause). It opens the GitHub page to create
  an issue with the version and a summary of the log already filled in, and copies the full log (without your user
  folder, names, IPs or game codes) so you just paste it.
- **"Open worlds folder"** builds the folder path correctly on every system.
- **Hollow Knight ending**: sometimes the Hollow Knight vanished when killed and nothing happened, so the game
  couldn't be finished. Now his body always stays in the arena and can be absorbed with Focus for the ending.
- **Hornet in the last phase**: with Void Heart, Hornet now always shows up to hold the Hollow Knight, and when he
  breaks free she is thrown back and lies wounded on the ground, on every PC.
- **Reloading the Hollow Knight's room mid-fight**: there were two Hollow Knights, one still hanging from the chains
  and another one fighting. Now whoever enters with the fight already going sees it as it is.
- **Radiance platforms**: the guest could stand on them but they were invisible. Now they show on every PC.
- **Radiance ending**: the final scene could get stuck waiting forever. Now each player follows it on their own PC,
  can strike with their own button and everyone sees the ending.
- **Partner's map pins**: the host's pins no longer stay on the guest's screen after closing the map.
- **Quick messages with their own keys**: now keys **1** to **4** or the **right stick**, which the game doesn't use.
  Before, they were the quick map button plus a direction, and opening the map while moving sent them by accident.
  They can also be turned off in *Pause › Multiplayer › Skin & sound › Quick messages*.

## 0.42.1

- **Sealed Siblings ending**: with Void Heart, finishing off the Hollow Knight without using the dream nail took
  everyone into the Radiance fight. Now the fight ends as in single player, and only the dream nail leads to the
  Radiance.
- **Reviving in the Radiance fight**: a player who fell there went back to their bench, even with a partner in the
  fight. Now they stay down and the partner can revive them, as in any other dream.

## 0.42.0

The biggest version so far: it brings together everything done since 0.36.2 (0.37 to 0.41 were not released on their
own).

**Travelling and playing together**

- **Travel together**: the Dreamgate also takes the partners standing next to you, like the stag. The "Travel together
  by stag" setting is now called **"Travel together"**.
- **Hall of Gods statues together**: when someone picks a difficulty, the free partners enter the same fight, return to
  the statue at the end and the level is completed for everyone.
- **Respawn with the host** (new setting, on by default): if everyone goes down, you all respawn together at the host's
  bench.
- **Kick a player** (host only, from *Partners*, with confirmation).

**Talking to your partners**

- **Text chat**: **T** opens the chat (also while sitting on a bench); Enter sends and Esc cancels.
- **Quick messages**: holding the quick map button, each direction sends a message: "Over here!" marks your spot, "Get it!"
  marks the nearest enemy, "Help!" and "Wait!".
- **Shared map pins**: with "Shared map", each player's pins also show up on everyone else's map.
- **Partner's gear**: *Partners* shows their nail upgrade, notches and charms.
- **Dream Nail thoughts**: the thought someone reveals with the Dream Nail is seen by everyone in the room.

**Worlds and modes**

- **Steel Soul and Godseeker**: you pick the mode when creating a world. In Steel Soul, if everyone goes down at once,
  the world is lost.
- **Start a world from one of your saves**: *New world › From a save file* copies one of your 4 saves (the original is left
  untouched).
- **Match the host's level**: a guest sitting on a bench can bring their progress up to the host's from *Partners*, see
  first what they gain and undo it later. The host can forbid it with a setting.
- **World backups**: every time the host opens a world, a copy is saved (the last 5, in `Copias` inside the world's
  folder).

**What your partner does looks like the real game**

- Dream platforms also light up under your partners (they used to seem to float in the air).
- Water and acid splash as they pass; pigeons fly off, rubble gets pushed, mushrooms bounce and orange scuttlers run
  away from whoever is closest.
- Their Dreamgate shows where they placed it, and the trap bench in Distant Village shows them caught.
- More partner sounds: jump, footsteps, wall slide, falling and hard landing.
- Essence ghosts are per player, and Hive bees and Abyss siblings respect each player's own charm (Hiveblood, Void
  Heart).

**Enemies and bosses**

- **Enemies attack whoever hits them**: before, they went after the nearest player even while someone else was hitting
  them.
- **Bosses no longer switch players in the middle of an attack** (Hornet sometimes did).
- **Dream Soul Master's second phase** no longer stays frozen and invulnerable with 3 or 4 players.
- **Abyss shade siblings** die on every PC at once (on the others they stayed alive with 1 health).
- **If something doesn't match between PCs** (a world value, an object in a room, an enemy alive on only one of them),
  the mod notices and fixes it with the host's data, with a short notice.

**And more**

- **The mod in all 11 game languages**: French, German, Italian, Portuguese, Russian, Simplified and Traditional
  Chinese, Japanese and Korean, besides Spanish and English. It follows the game's language when you change it.
- **Summary when the game ends**: play time, bosses beaten, geo, times downed and deaths.
- **Steam presence**: your friends see that you're playing co-op and in which area.
- **The controller vibrates** when a partner goes down.
- New host settings: **"Partners on the map without compass"** (off by default) and **"Pause stops the game"** (on by
  default; with No, pausing in combat no longer keeps you safe).
- If a player gets lag, the `ModLog.txt` tells whether it's the mod or the PC. Troubleshooting guide in the README.

## 0.36.2

- **Spells dealing far too much damage to bosses**: a spell cast by a player whose PC wasn't the one running the boss
  could hit it several times in a row and take off a huge chunk of its health. Now each spell deals the same damage as
  in single player, whoever casts it.
- **Teleported away in the Pantheons**: after beating White Defender or Failed Champion in a Pantheon (also Lost Kin and
  Soul Tyrant, and in the Hall of Gods), everyone could be sent out of the Pantheon to a room of the world (such as
  the sleeping Dung Defender's), and White Defender didn't fade away. Now the Pantheon goes on to the next fight as
  normal.

## 0.36.1

- **Co-op worlds missing after a sudden shutdown**: if the PC turned off while saving (a power cut, for example), the
  world could disappear from the list even though its files were still there. Now it shows up again on its own, and
  worlds are saved so that a sudden shutdown can't damage them.
- **More detailed log of disconnections**: `ModLog.txt` now records when the connection goes quiet, when it comes back
  and why it drops, to help find the cause of disconnections.

## 0.36.0

- **Grey Prince Zote stuck mid-fight**: after a few hits he could freeze in place, in the air, and the fight couldn't be
  finished. Now he keeps fighting, in his dream and in Godhome.
- **Zotelings that didn't come out**: when Zote spat, sometimes no Zoteling came out, or it appeared somewhere else for
  one of the players. Now they come out of his mouth for everyone.

## 0.35.2

- **Recent games**: the Multiplayer menu remembers the last IP games you joined, and in *Join a world* a "Rejoin…"
  button takes you back without typing the address or the code (also with a controller). Each co-op world keeps its
  code: the host always opens it with the same one.
- **Colosseum spikes that didn't go down**: sometimes they stayed up for one player (mostly with the game paused, for
  example while downed) and they couldn't continue the trial. Now they go up and down the same for everyone.
- **The Trial of the Fool can be repeated**: the second time you entered the arena, the Soul Twisters that hid never
  came back and wave 22 never ended. Now they come back on every attempt.
- **Going back to a Colosseum trial**: whoever left mid-trial couldn't walk back in (the door led to the rest room).
  Now, if a teammate is in the arena, the entrance door leads there.
- **The arena gate on the guest's PC**: it had the arena on the wrong side, so the guest could walk out and not back
  in. Also, while someone crossed it, enemies could get out too. Now nobody walks out, latecomers get in and enemies
  stay inside.
- **Gulkas in Greenpath**: after the Massive Moss Charger fight, a Gulka's leaf could be missing for one player and its
  spit effect stuck on screen for the other. Now the room looks the same for everyone.

## 0.35.1

- **Downed players under the floor**: when dying on spikes or thorns (the platforming sections of Deepnest, Greenpath
  and Crystal Peak), the body sometimes ended up under the floor, where nobody could revive it. Now it stays where the
  game respawns you after a hazard.
- **Grub jars**: in some rooms they couldn't be broken and "Waiting for… to start the fight" appeared. Now they always
  break.

## 0.35.0

- **Enter the Colosseum of Fools together**: accepting a trial only opened the entrance gate for the player who
  accepted it, and everyone else had to use "Go to". Now it opens for everyone at the entrance, and for anyone who
  arrives later.
- **Arriving late to a Colosseum trial**: the closed arena gate can be crossed inward, like boss gates, but not outward.
- **Enemies stay inside the arena**: enemies could chase a player who was outside the arena up to the wall and stay
  there, where nobody could hit them (Colosseum level 3 couldn't be finished). Now an enemy never goes to a player it
  can't see.
- **The Soul Warrior no longer jumps between players** in the Colosseum: platforms don't count as walls between it and
  the players anymore.
- **Galien**: his scythe always goes with whoever moves Galien, so his attacks are the same for everyone.
- **Colosseum waves that never ended**: Soul Twisters that lost the player hid above the arena and never came back,
  so the wave waited forever (sometimes "no enemies appeared"). Now they keep reappearing while the trial lasts.
- **Gulkas**: the leaf covering them no longer disappears on one player's PC when they are killed.
- **Shardmites floating in the air**: when a far-away player's PC was moving one, it stayed asleep there even with the
  other player fighting right next to it, and a hit knocked it off its wall. Now it wakes up as soon as any player has
  it on screen, and the same goes for other enemies that wake up when the camera gets close.
- **Shared or own map**: new host setting, "Shared map" (on by default). With "No", each player has their own map and
  only sees where they have been. Switching back to "Yes" merges everyone's maps.
- **Sound while reviving**: holding Focus next to a body made no sound until the end. Now you hear the Focus charge,
  both the reviver and the downed player, and when it finishes both hear the Focus healing burst, louder than before
  (it couldn't be heard in a fight).
- **Revive volume**: new per-player setting, from *Off* to *400 %* (200 % by default), in *Pause › Multiplayer › Skin &
  sound* and in the Multiplayer menu. It also works with a controller.
- **Camera in normal rooms**: since 0.34.0, entering a room from its edge sometimes left the camera unlocked where the
  game locks it. Now it only stays unlocked for a player outside a closed arena.
- **No error when the host closes** while the guest is saving.

## 0.34.0

- **Revived players no longer get stuck in the ground**: a player revived during a boss fight could end up inside the
  floor. Now the body and the revived player always stay on top of the floor.
- **Sound when you are revived**: you hear the Focus healing sound, with a white flash and controller vibration.
- **No damage when a teammate defeats your Shade**: if your Shade was in another room, getting it back could hit you.
- **Hornet's needle comes back**: the needle could vanish in mid-air instead of returning to her.
- **Bosses don't freeze against a wall**: a boss could keep attacking a player who stayed outside its arena and get
  stuck against the wall. Now it fights the players who are inside.
- **Camera outside a boss arena**: a player who stayed outside when the arena closed got the camera stuck on the arena
  and couldn't see themselves. Now they keep seeing themselves and can walk through the gate to help.
- **Controller in the multiplayer menu**: every page can be used with a controller, and B or A leaves a text field. New
  "Paste address and code" button to join by IP without a keyboard, and with Steam, pressing A on a field opens Steam's
  on-screen keyboard.

## 0.33.1

- **Dream Warrior Essence for everyone**: when a Dream Warrior's ghost (Xero, Gorb, Marmu...) was absorbed, only the
  player who started the fight got the Essence. Now every player gets it, also players who are in another room.
- **Dream Warrior ghosts from any player**: talking to the ghost or hitting it with the Dream Nail from a player who
  didn't start the encounter froze that player's knight, and the fight didn't start. Now any player can do it.

## 0.33.0

- **Reviving in the Colosseum**: a player who went down on a platform stayed floating in the air when the platform
  retracted, and nobody could reach them. Now the body drops to the floor, or appears next to a standing player if the
  floor is covered in spikes. The same goes for any other ground that disappears under a body.
- **Crystal enemies stay on their walls**: the crystal bugs that fire lasers could come off their ledge and spin in the
  air when players were near them, firing in every direction.
- **Crystal shots no longer hang in the air**: the shots of the flying crystal enemies froze in mid-air on the other
  player's screen, still dealing damage, until they left the room. Now they fly and stick to the wall on every screen.
- **Enemy shots when someone pauses**: shots from the enemies of a player who opened the pause menu no longer stay
  frozen on the other players' screens.
- **Time in the ModLog**: each line of the mod now shows the time, which helps to compare the logs of two players.

## 0.32.1

- **Your own nail slashes with your skin**: with a skin, your nail slashes and nail arts showed the game's default look on
  your screen, while the other players already saw them with your skin. Now you see them with your skin too.

## 0.32.0

- **Mantis Lords no longer sit out an attack**: in the second phase, a Mantis Lord could stay hidden and still for a while
  when the fight moved from one PC to another, because the order for its next attack arrived right during the change.
  This happened more often when playing over the internet. Now the PC that takes the lord keeps that order and carries
  it out.
- **4× boss health**: new value for the *Boss health* option.

## 0.31.3

- **Bosses stunned less often with several players**: bosses that get stunned after a number of hits (Hornet, Broken
  Vessel, Lost Kin, Soul Master and Soul Tyrant, Dung Defender, The Collector, Hive Knight, Grimm, Grey Prince Zote, Sly,
  Sheo and the Hollow Knight) need as many times more hits as there are players in the room. With two, Hornet needs 20
  hits instead of 10; since they hit twice as fast, she gets stunned about as often as when playing alone. Damage and
  health don't change.
- **The skin's HUD in boss rooms too**: when going straight into a boss room, the skin's HUD (like Rick Knight's jar)
  wasn't applied for the whole fight and the default one showed. Now it's prepared while the room loads.
- The README has a GIF of two PCs fighting Hornet together and a Ko-fi link to support the project.

## 0.31.2

- **Uninstalling puts the whole game back as it was**: the Modding API's `TeamCherry.Localization.dll` stayed instead of
  the game's original one coming back (this happened with every installer version). If you already uninstalled an
  earlier version and the game without mods has problems: Steam › right-click Hollow Knight › Properties › Installed
  Files › Verify integrity.
- Spanish instructions in neutral Spanish.

## 0.31.1

Fixes to the Steam connection.

- **"Invite to Game" in the Steam friends list**: outside the game only "Invite to Watch" used to show up; now "Invite
  to Game" shows up while you host, and your friends see "Join Game". Also with "Invited only": there, Steam won't let
  in anyone who clicks "Join Game" without an invite. With "Invited only", the safe way to invite is *Pause ›
  Multiplayer › Invite Steam friends*.
- **Why you can't join**: if you can't join a Steam game, the reason is shown (invite-only, full or already closed)
  instead of a general error.
- When the host closes the game, the guest also leaves their Steam lobby.

## 0.31.0

**Play through Steam, no port forwarding.**

- **Steam lobby**: hosting opens a Steam lobby. Your friends see *Join Game* in their Steam friends list, or your game
  in *Multiplayer › Join a world* with a button to join, without typing an address or a code.
- **Invites**: *Pause › Multiplayer › Invite Steam friends* opens the Steam overlay to invite anyone (also from the
  Steam friends list). On accepting, the mod joins the game on its own; if the game was closed, Steam opens it, and if
  your friend is playing their normal game, they join when they go back to the main menu.
- **Who joins through Steam**: in *Multiplayer*, *Steam games*: **Friends** (any Steam friend), **Invited only**
  (private lobby: only people who get an invite can join) or **Nobody** (IP only).
- **Steam and IP at the same time**: in the same game some players join through Steam and others by IP. If the port
  can't be opened, the game still opens through Steam. Anyone without Steam keeps joining the host by IP.
- **Security**: the Steam connection is encrypted with the game code, just like by IP (Steam only carries the
  packets), and connections are only accepted from friends, lobby members or the host you're joining.
- Automatic reconnection also works through Steam, and the host checks the version before letting anyone in.

## 0.30.0

Every boss fight with several players, and the Pantheon of Hallownest to its ending.

- **Pantheon of Hallownest ending**: each player finishes the Radiance on their own PC. Everyone strikes the final
  blows with their own attack button and sees the ending cutscene when they finish theirs; the first one to finish
  used to take the others along. Partners' knights and names are hidden during the ending.
- **The Radiance's climb**: the abyss rises for everyone when anyone climbs, and every player respawns on the last
  platform passed instead of falling into the abyss again and again. Its rays, the rising shade and the platforms are
  seen on every PC, its orbs come out where they charge, and it no longer freezes in the air when it changes PC in
  the middle of a teleport.
- **Pure Vessel**: its name and its bubble attack appear for everyone, in the same places.
- **Pantheons**: the partners who go in with the player who starts a Pantheon no longer get a black screen, and a
  player who falls in a Pantheon is revived next to the group in the next boss's room.
- **NPCs, per player**: each player hears every conversation from the start (Zote no longer asks the second player
  why they keep bothering him), and a character who leaves after talking (Zote, Quirrel, Cloth, Tiso...) only leaves
  for the player who talked to them.
- **Health bars**: only the boss that is fighting has one (the six Watcher Knights showed six). The Vengefly King and
  Gruz Mother count as bosses: health bar, extra health and waiting for everyone.
- **Mantis Lords**: two players can challenge them at the same time. **Soul Master**: the fake orb vanishes for
  everyone, everyone falls to the lower floor and its orb comes out where it charges. **Hornet**: the Mothwing Cloak
  falls on every PC and the Dreamers' dream starts as soon as each player picks it up.
- **Enemies that only some PCs have** (a part of the room that didn't load on the room owner's PC) are run by one of
  those players instead of standing still until someone hits them. The **Menderbug** shows up for everyone if it
  shows up for anyone.
- **Installer**: it's now a single program, with no PowerShell underneath, and it has a new icon (a shade). It's the
  same file in every version, so Windows should warn less often over time when opening it. An install made with the
  previous installer is updated and uninstalled the same way.

## 0.29.0

The whole story with several players, from the first bosses to both Hollow Knight endings and the Radiance, plus the
Grimm Troupe, Grey Prince Zote, the Colosseum and a whole Pantheon.

- **Pantheons together**: when a player starts a Pantheon, everyone in the Atrium goes in with them, with the same
  bindings, and the group moves on to each boss together (also out of the rest room). They used to fight it alone.
- **Hollow Knight**: no longer freezes forever in Hornet's scene. Everyone sees the body being absorbed and the Black
  Egg opening, whoever does it. Anyone can use the dream nail to enter the Radiance, which no longer starts on its
  own.
- **Radiance**: it moves on to its next phase, and takes its final hit, from any player, not only the one whose PC runs
  it.
- **Room parts that need an ability** (the Traitor Lord fight, the False Knight's wall, the Abyss door, the Crystal
  Peak bridge...): they load if anyone in the group has the ability, so the room is the same for everyone.
- **Soul Master**: everyone sees the fake orb sequence and falls to the lower floor together; its first phase has a
  health bar.
- **Dream warriors** start for everyone, and **dreams** no longer leave partners standing without control on the way
  out.
- **Cloth** fights the Traitor Lord on every PC; Xero, Flukemarm and the Soul Master's body no longer get stuck on some
  PCs; a sleeping boss no longer keeps changing PC.

## 0.28.0

Games with 3 and 4 players.

- **Bosses**: a PC that was only watching no longer resumes a boss from an old state (it used to jump back to an
  earlier attack or phase).
- **Elevators, the Colosseum and the Mantis Lords**: when two players use them at the same time, every PC now agrees on
  who runs them (they used to stop for a third player).
- **Boss introductions**: with two at once, the knight stays still until both are over.
- **Quest NPCs**: when someone in another room changes a quest, the NPC is checked again.
- **Downed players**: a downed player no longer keeps following someone who is in a dream, a cutscene or Godhome.
- **Benches**: four players on the same bench, without ending up inside the wall.
- **Reviving**: with two players reviving at once, the notice no longer flickers and the one who finishes second gets
  their soul back.
- **Map**: each partner has their own color and their name.
- **Difficulty**: the extra health of enemies and bosses grows with each partner in the room (1.5× with two players is
  2× with three and 2.5× with four).
- **"Go to"**: several players going to the same partner at once appear in different spots.
- A new player no longer inherits what a player who left was controlling, and the host no longer loses data when it
  relays a lot.

## 0.27.0

- **Bosses no longer cut their attack when they switch player.** Each boss is run by the PC of the nearest player, and
  when the other player came closer the boss switched PC in the middle of an attack and started it again towards the
  other knight. Now it finishes the attack and switches between one attack and the next (at most 4 seconds later).

## 0.26.0

A full review of the mod: 172 problems found, all of them fixed or reviewed, and 16 more that turned up while checking
them.

- **Your partner**: the darkness of dark rooms opens around them; their Carefree Melody shield, Baldur Shell, Shade Dash
  recharge and their deaths on spikes, in acid and for real are now shown.
- **Enemies and bosses**: damage that isn't a nail hit (Flukenest, Spore Shroom, Defender's Crest) counts for everyone;
  bosses wait for everyone with no time limit; a boss that changes PC keeps fighting; each broken False Knight armor
  counts as a phase; summons and shots "over time" (Vengefly King, Hornet in Kingdom's Edge, Nosk, the Hollow Knight)
  happen on every PC.
- **Shared world**: the City of Tears bridge, the trams, toll machines, the White Palace elevator, the Colosseum and
  Radiance platforms and the Fog Canyon eggs work the same for everyone. Godhome statues, maximum soul and Millibelle's
  "theft" belong to each player.
- **Revive and session**: a downed player can no longer cast spells or dash; a guest who leaves to the main menu leaves
  the game; inside a Pantheon a guest's character is never saved without its charms; a boss encounter no longer freezes
  if the player running it goes down during the dialogue.
- **Interface and installer**: the partner HUD hides with the inventory and changes language; menus work with a
  controller; the installer handles a Steam update of the game and folders with `[ ]`.
- **Network and security**: the game code is stretched with PBKDF2 and the host doesn't answer anyone who doesn't know
  it; fake packets can no longer exhaust memory or kick a player.

## 0.25.0

Fixes from the third game between two PCs.

- **Garpedes** (Deepnest): they move along the same path at the same time for both players.
- **Mantis Lords, second phase**: the scythe no longer flies out of the arena first.
- **Darkness in Deepnest**: a player's view no longer goes black when their partner moves away.

## 0.24.1

Fixes from the second game between two PCs.

- **Mantis Lords**: when retrying the challenge the first Mantis Lord always appears; the challenge prompt no longer
  turns off too early; their trail no longer stays frozen.
- **Bretta and other quest NPCs** no longer disappear in front of a partner who is in the room.
- **Elevators** in Dirtmouth and the stag station: they move for both players.
- **Enemies come back** when resting at a bench and when dying, as in the normal game.
- The shade music stops when the partner's shade is killed, and a downed player's body wears their skin.

## 0.24.0

- **New**: abilities belong to each player; ride the stag together; benches for two; new guests see the opening
  cutscene; loot lands in the same place for everyone; partners on the map only with the Wayward Compass; "paused" in
  the HUD; new version notices in the game; `HKMultiplayer Setup.exe` installer with *What's new*.
- **Fixes from the first game between two PCs**: the False Knight dies completely and opens the gates; Elder Baldur shots, Gulka
  spit and Shrumal Ogre vomit on the other PC; no double attacks when an enemy changes PC; the Vengefly King no longer
  stays in the air; effects that stayed on screen; Greenpath grass, lifeblood cocoon and stag bell.

## 0.23.0

Fixes from the first game between two PCs.

- An error while handling a message no longer cuts the connection for the rest of the game.
- The False Knight appears again after *Reload room*.
- Tiktiks and Crawlids no longer jump around; Goams come out and hide at the same time for everyone.
- A skin's soul orb no longer flickers.

## 0.22.1

- Installer: the text of disabled buttons is readable (white).

## 0.22.0

- **Partners on the map**, red when they are down (host option).
- **Automatic reconnection** for guests, up to 12 attempts (*Esc* cancels it).
- **Bodies always reachable**: a player who dies over a pit, spikes or acid stays on the last safe ground.

## 0.21.2

- Geo rocks drop geo for everyone.
- Faster skins, saved in a cache (up to 256 MB).

## 0.21.1

- First public version.

## Before release (0.2.0 to 0.21.0)

Development versions, without a release.

- **0.21.0**: the mod in Spanish or English depending on the game, and a windowed installer.
- **0.20.x**: quest NPCs no longer desync or advance twice; bosses that change owner, the False Knight's head and dream
  bars.
- **0.19.0**: go to a partner and host settings.
- **0.18.x**: partner charm and companion effects; Grimm, Soul Tyrant, Hollow Knight, Radiance, Failed Champion, False
  Knight and Hive children.
- **0.16.0 to 0.17.0**: shared progress and the Golden Colosseum without getting stuck.
- **0.15.x**: the other player's effects; the whole Silver Colosseum.
- **0.14.x**: shared breakables and saved objects; the Colosseum no longer gets stuck between waves.
- **0.12.0 to 0.13.0**: shared boss dialogues and fights that wait for everyone.
- **0.9.0 to 0.11.0**: chests, animated hazards in sync and the Collector with his jars.
- **0.7.0 to 0.8.0**: Mantis Lords, enemy handover between PCs, joining in the middle of a fight and the Colosseum.
- **0.4.0 to 0.6.x**: bosses identical on both PCs (damage, arena, effects) and the Crystal Guardian with its beams.
- **0.3.0**: enemies attack both players.
- **0.2.0**: enemy hits and sounds on every PC.
