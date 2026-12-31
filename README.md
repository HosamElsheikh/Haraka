# Haraka (حركة)

A tiny Windows tray app for people who work from home, so a workday isn't eight hours in the chair: short guided
movement breaks every 30 minutes (an animated stick figure shows each move), a stronger workout at the end of the day
built on r/bodyweightfitness's **Recommended Routine**, progressions that follow how hard things feel, weather-aware
drink-water reminders, prayer times with the athan, morning and evening azkar, a daily Quran reading and the sunnah
prayers, and a daily routine around calls, screen sharing and games.

Every card Haraka shows (the athan, azkar, water, a stand-up, an app message) goes away by itself after 5 seconds
(10 for water);
the athan keeps playing (stop it from the prayer icon's menu). Each card also carries its own deadline, so it closes
even if the rest of the app stalls. Nothing piles up in Windows' notification centre.

A fourth tray icon (a sunset disc with a check mark) is the **after-work planner**: each evening planned around your
prayers, with dinner, the gym (a beginner's full-body A/B), football (Monday 8 PM by default), study in 50-minute
sessions, family time, the weekly shop, and League only when the next day is off. It also keeps shopping and to-do
lists, and counts food against a calorie and protein target worked out from your age, height, weight and goal plus the
exercise Haraka records. On a workday the icon appears once you press "Done for today" (on a day off, all day).
Left-click it to open the plan; the rest of the week is set under About me. Its cards (tonight's
plan, gym time, football in an hour, League time's up) follow the same rules as every other card.

Haraka was called StandUp before. On its first start it copies your settings, history and athan recording from
`%APPDATA%\StandUp` to `%APPDATA%\Haraka`, and moves the start-with-Windows entry to the new name.

## Updates

Every push to `main` that passes the tests becomes a [GitHub release](https://github.com/HosamElsheikh/Haraka/releases)
(`v1.0.<commit count>`). The installed copy (`%LOCALAPPDATA%\Haraka\Haraka.exe`) checks for a newer one a few times a
day (or tray → Haraka → Check for updates), downloads it, checks its SHA-256, and installs it at a quiet moment: no
break, azkar, call, game, athan or card on screen. It restarts in a second and keeps your settings, history and the
sit timer.

No file is renamed or overwritten under a running copy (a single-file exe reads its libraries from its own path while
it runs). The old copy starts the download where it is (`Haraka.new.exe`) and exits once that says it's alive. The new
copy then keeps a backup (`Haraka.old.exe`), copies itself over `Haraka.exe` and restarts from there.

Two safety nets: the new copy has to say it's alive within 30 seconds, or it's stopped and the old copy carries on;
and if the new version crashes in its first 10 minutes, the crash handler starts `Haraka.old.exe`, which puts itself
back the same way. Only a crash of the new version counts, never an error in the old copy while it exits. Either way
that version is never installed again on this PC (`skip-version.txt` next to the exe), and a small card says "Update
undone". Every step is written to `%APPDATA%\Haraka\haraka.log`.

To try an update without a release: `Haraka.exe --test-update <other Haraka.exe> [crash]` (run as the installed
copy) installs that exe at once; with `crash` the new copy crashes after 5 seconds, which tests the rollback.

**Code signing (optional).** Add two repository secrets, `SIGNING_CERT_PFX_BASE64` (your code-signing .pfx, base64:
`[Convert]::ToBase64String([IO.File]::ReadAllBytes("cert.pfx"))`) and `SIGNING_CERT_PASSWORD`, and CI signs every
release with an RFC 3161 timestamp. A signed copy only installs updates signed with the same certificate; unsigned
copies keep updating as before.

## Build (needs the .NET 10 SDK on Windows)

Quickest: double-click **`Publish.cmd`** (next to `Haraka.sln`). It builds the exe, stops the running Haraka, copies
the new one to `%LOCALAPPDATA%\Haraka` and starts it; your settings and history stay as they are. By hand:

    dotnet publish src/Haraka/Haraka.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish

Copy `publish\Haraka.exe` somewhere permanent (e.g. `%LOCALAPPDATA%\Haraka\`), then run it once.
On first run it registers itself to start with Windows (HKCU Run key, no admin needed).
It also adds a Start menu shortcut (`%APPDATA%\Microsoft\Windows\Start Menu\Programs\Haraka.lnk`), so it shows up
in Windows Search; opening it from there while it's already running opens its settings window.
If you move the exe later, toggle "Start with Windows" off and on from the tray menu.

The exe is self-contained: it carries its own .NET, so nothing needs to be installed and removing a .NET runtime can't break it.
The installed copy in `%LOCALAPPDATA%\Haraka` also takes over the start-with-Windows entry, so the copy that updates itself is the one that starts.

Tests: `dotnet test Haraka.sln`. Besides unit tests, `DaySimulatorTests` run whole days second by second on the real
engine with a fake clock and fake calls, games and screen sharing (cards never reach the screen, no sound plays). GitHub Actions (`.github/workflows/ci.yml`) builds, tests and publishes the exe on
every push and pull request; the exe is attached to each run as an artifact.

## Language

Settings → **App → Language** (or tray menu → **Haraka → Language**): Automatic (follows Windows' display language), English or العربية. Haraka restarts in the
new language. Arabic lays the windows and menus out right to left.

Every text the app shows goes through `L.T("…")` / `L.F("…", values)` with the English as the key, and
`src/Haraka/Lang/ar.json` holds the Arabic. A test fails if a text has no translation, if the `{0}` placeholders
differ, or if the file keeps translations nobody uses (it writes the missing ones to `%TEMP%\haraka-missing-ar.json`).
To add a language: a `Lang/xx.json`, an `EmbeddedResource` line in the csproj and an entry in `L.Languages`.

## Settings

Tray menu → **Haraka → Settings…** opens one window with a page per feature: **Features** (a master switch for each:
exercise breaks, daily routine, water, athan, azkar, Quran and sunnah, after-game breaks), **Workday**, **Breaks** (and
your equipment), **Water**, **Prayer** (with Quran and sunnah), **Calls and games**, **App** (sound, language, start
with Windows) and **Sync**. Changes apply at once. A feature switched off shows no cards, and its tray icon goes away when nothing
on it is on. The first start opens a short setup instead (your hours, your equipment, what you want, your city);
**Run the setup again** is on the App page.

`%APPDATA%\Haraka\settings.json`, grouped by feature (Breaks, Workday, Training, Water, Location, Prayers, Azkar,
Faith, Routine, Games, Detect, App, State) and versioned. Older flat files are upgraded on start, with the original kept as
`settings.json.v2.bak`. Tray menu → **Haraka → Share settings** exports your preferences to a file a friend can import; the
export never includes your location, calendar link, athan file, levels or history, and importing keeps yours.

## More than one PC

Settings → **Sync**: pick the same OneDrive account (or any folder your cloud app syncs), or paste the folder's path or its
OneDrive for work address (sharing links hold only a code, so those don't work), and save the same password on
each PC. Once a minute, and when Haraka closes, the PCs' progress becomes one:

- **adds up:** water, breaks, workouts, walks, study minutes, Quran pages, food
- **the latest change counts:** exercise levels, Quran page, azkar and Duha done, "rest today", "done for today", tasks, the
  planner's profile and week
- **stays on each PC:** equipment, office mode, location, sounds, window size, the sit timer, which features are on

Each PC writes only its own file (`Haraka/haraka-<id>.sync`) and reads the others', so they never overwrite each other and
it works offline. The files are encrypted with your password (AES-256-GCM, PBKDF2 key); the password itself is kept
readable only by your Windows account. Before the first sync, `settings.json` and `history.json` are copied to
`*.before-sync.bak`. Forgot the password? Set a new one on every PC.

## Behaviour

- Lives in the tray as **three icons**, each with its own menu: **workouts** (the logo: breaks, levels, equipment,
  after games, daily routine, workday hours), **water** (a drop: today's water, goal, reminder hours, city) and
  **prayer and azkar** (a crescent: prayer times, athan, azkar). Pause, Exit and the **Haraka** submenu (sound,
  share settings, language, start with Windows) are in all three. Left-click an icon for a small status card, each led by one big line:
  the **logo** shows when the next break comes and what kind it is ("light", "strength"), with "Break now" and today's
  breaks, active minutes and water (in a call: how long you've been in it and when the stand-up card comes); the
  **drop** shows today's water ("750 of 1,750 ml") with the glass, when the next glass is due, "Drank a glass" and the
  weather (feels-like, humidity); the **crescent** shows the next prayer's time, with the countdown under it (the
  countdown takes over in the last 15 minutes), the iftar countdown while fasting, and "Today's times" for the whole
  day (also in its right-click menu). The prayer icon's tooltip has the countdown too. Windows may put
  new icons in the hidden-icons area (^): drag them next to the clock to keep them in view.
- Buttons use three colours everywhere: **mint** for the way forward (Next, Done, Save), at the end of the row
  (right in English, left in Arabic); **periwinkle** for "not now" (Snooze, Back, Later); **red** for leaving
  without finishing (Skip break, Close, Cancel, Not today).
- 1-minute heads-up card before each break (it goes when the break starts).
- The break window stays on top but does **not** steal keyboard focus, so you can't
  accidentally dismiss it by pressing Enter mid-sentence.
- A short time away, locked or asleep still counts as sitting. Away for 30+ minutes (no keyboard/mouse, or the PC
  asleep) counts as a break: the sit timer starts over when you're back.
- A call hides the azkar reader and a break you're in the middle of; they come back where you left off right
  after you hang up. Water cards still come during that call.
- Water, azkar and Quran reminders don't wait for an exercise: they come at their own times, just never over the
  exercise window. Azkar and Quran leave you the first 2 minutes after Haraka starts to sign in.
- Snooze 5 min (twice in a row max), Skip, or "Pause for 1 hour" for meetings.
- **Calls** (any app, or Teams only): no exercise window while you're in one (see [Meetings](#meetings)).
- **Presenting or sharing your screen**: nothing pops up at all (see [Meetings](#meetings)).
- Exercises that work one side at a time (stretches, bird dog, side planks...) give you a **6-second switch pause**
  between the sides: a "Switch sides" screen with a countdown, the figure already in the other-side position, and a chime.
- Settings live in `%APPDATA%\Haraka\settings.json`.

## Your day

Breaks depend on the time of day, so the hard work lands late in the afternoon (when strength and power
naturally peak) and the rest of the day stays light enough that you're never sweaty before a meeting.
Set your hours in the tray menu → **Workday starts at** / **Workday ends at** (default 8:30 AM – 4:30 PM).

| When (default times)  | Break              | What you do                                                                 | Length   |
|-----------------------|--------------------|-----------------------------------------------------------------------------|----------|
| Start → 3:00 PM       | Move break         | 45 s exercise snack (every 3rd: mobility) + lower-back and hamstring stretch; every 4th break: a kegel set + one stretch | ~3 min |
| 3:00 PM → finish      | Strength break     | one strength set (rows / squat / hinge, rotating) + one core set + the two stretches | ~4 min |
| 4:00 PM (once a day)  | End-of-day workout | the Recommended Routine warm-up, 2 rounds of rows + squat, a hinge set, a push-up set, two core sets (of five), a cool-down stretch | ~14 min |

The end-of-day workout fires at its time (30 min before you finish) regardless of the sit timer, at most once a
day; you can also start it from the tray menu. Every exercise starts with a short "get ready" pause that shows the
move. Exercises are never dropped to fit; leftover break time goes to a walk.

### The end-of-day workout (Recommended Routine, adapted to what you own)

1. **Warm-up** (30 s each): shoulder band warm-up (or arm circles without a band), squat sky reaches, GMB wrist
   prep, dead bugs, + arch hangs (pull-up bar) and support hold (dip bars) when you have them, then an easier
   squat and an easier hinge (one rung below your working level, ~10 easy reps).
2. **Strength pairs**: rows + squat, twice through (pull-ups replace rows once you have a bar), then a hinge set
   (+ dips when you have bars) and a push-up set.
3. **Core**: two of anti-extension (plank family), extension (back-extension family), anti-rotation
   (side plank / Pallof press), sit-ups and leg raises, rotating. The strength breaks use the same five plus dead bugs.
4. **Cool-down**: one lower-back or hamstring stretch.

## Progressions ("how did it feel?")

After each break, every exercise that's on a progression gets three buttons: **Really easy**, **Okay**, **Hard**.
Each progression is a ladder of variants (Recommended Routine style), and each rung has three dose targets,
mirroring the routine's "start at 3×5, move up at 3×8":

- reps: **5 slow reps → 6–7 → 8**, then the next rung (holds: **20 s → 30 s → 40 s**)
- **Really easy** → next dose straight away
- **Okay** → two good days in a row → next dose; from the top dose, the next rung
- **Hard** → the first time: stay put; two hard days in a row (or a hard day right after moving up) → one step back
- only one rating per exercise per day counts (the most cautious one), and it takes effect the next time
- a new rung waits a few days after the last one (a week for kegels, which take months)

Autoregulation research finds that adjusting to how sets feel works about as well as fixed progressions, but
single ratings are noisy, so the app is slow to go up and quick to come down.
See or change your levels any time in the tray menu → **My levels**.

| Ladder | Rungs (easiest → hardest); *italic* = needs equipment |
|---|---|
| Squat | Assisted squat (door frame) → Squats → Split squat → *Bulgarian split squat* → Beginner / Intermediate / Advanced shrimp squat |
| Hinge | Romanian deadlift → Single-leg Romanian deadlift → *Banded Nordic curl negatives → Banded Nordic curls → Nordic curl negatives → Nordic curls* |
| Rows | Door-frame rows → Deep door-frame rows → One-arm door-frame rows |
| Pull-up | *Scapular pulls → Arch hangs → Pull-up negatives → Pull-ups* |
| Dip | *Chair dips (stable chair) → Support hold → Negative dips → Dips* |
| Push-up | Incline push-ups (hands on a desk) → Knee push-ups → Push-ups → *Decline push-ups (feet on a stable chair)* |
| Sit-up | Crunches → Sit-ups → Overhead sit-ups → V-ups |
| Leg raise | Bent-knee leg lifts → Lying leg raises → Flutter kicks → *Hanging knee raises → Hanging leg raises* |
| Anti-extension | Plank → Long-lever plank → *Kneeling ab wheel rollouts* |
| Anti-rotation | Side plank (knees) → Side plank → *Banded Pallof press* |
| Extension | Prone leg lifts → Arch body hold → *Reverse hyperextension* |
| Kegels | 5 × 3 s → 10 × 3 s → 8 × 5 s → 10 × 5 s → 10 × 7 s → 10 × 10 s → standing 10 × 10 s (each + quick squeezes) |

Nordic curls cause heavy soreness, so they only appear in the end-of-day workout, at most every third day.

Every set says what to aim for under its title. A hold runs exactly as long as it says ("hold 20 s" is a 20-second
set; two-sided holds that long on each side). Moves done for reps show a count ("8 slow reps"), off the ladders too
(squat sky reaches, dead bugs, calf raises…). Long instructions shrink to fit the window instead of being cut off.

## Meetings

While you're in a call, Haraka never opens the exercise window: the
real break waits until the meeting is over, plus a minute to hang up. If a break is due and you've been in the call for
45 minutes or more, a small **"Stand up for a minute"** card shows in the corner meanwhile (like the water reminder, no sound; Done / Later). The 1-minute balloon is skipped, the water card
loses its sound, the athan plays quietly and only its opening "الله أكبر الله أكبر", and azkar wait. Not typing during a meeting doesn't count as being away.
"Take a break now" in the tray menu still works whenever you ask for it.

How it knows: Windows records which apps are using the microphone and camera (the data behind the privacy indicator).
Call apps (Teams, Zoom, Google Meet in a browser, Slack, Discord, WhatsApp…) hold the microphone for the whole call, even
while you're muted. So "an app that is running is using the microphone or camera" means a call; Settings → **Calls and
games → A call is** narrows it to Microsoft Teams only. Nothing leaves the PC and no sign-in is needed. Limits: a meeting where you never join audio and have no camera (e.g. a view-only webinar) isn't detected; use
"Pause for 1 hour" then. Check it yourself: `Haraka.exe --meeting-check out.txt` while in a call.

**Presenting.** While you present or share your screen, nothing appears at all, as in a game: no cards, no break window;
the athan plays its short, quiet version. Haraka counts as presenting: an app in full screen or Windows' presentation
mode (PowerPoint slide show, a full-screen video call), and the sharing bars of Teams, Zoom, Meet and browsers
("You're sharing your screen", "is sharing your screen"…). Cards that fell due come right after. Switch it off in
Settings → Calls and games. `Haraka.exe --share-check out.txt` shows what it sees.

**Audio-only calls:** 45 minutes into a call with your camera off, a card suggests standing or pacing while you
listen ("Standing" restarts the sit timer). It comes once per call, and the "Stand up for a minute" card says the same
when the camera is off.

## After games

Haraka watches for the game itself: the programs in Settings → **Calls and games → Game programs** (by default
`League of Legends`, whose `League of Legends.exe` runs from the loading screen to the end of a match while the Riot
client stays open between games), and, if you tick it, any game running full screen. While a game is on, nothing appears at all: no cards, no break
window, no heads-up before a prayer, and the athan plays the short, quiet meeting version with no card. About 20
seconds after the game closes (so a crash and reconnect is still the same game), the after-game break opens: about
4 to 5 minutes of one shoulder or neck move, wrist prep, one set of squats or push-ups at your level, a lower-back
and a hamstring stretch. Snooze it and it comes back after the snooze time, but never during a game; queue straight
into the next game and it waits for that one's end. Games shorter than 10 minutes (remakes) are skipped.
If a game starts while a break or the azkar reader is open, it steps aside with its progress kept (the exercise step
and its seconds, the zikr you were on and its count) and comes back with a chime right after the game, where you left
it. A break you were in the middle of then counts as the after-game break.
Tray menu → **After games** turns it off, changes the minimum length or starts the break by hand.

## Daily routine

The exercise breaks are the core. Around them, tray menu → **Daily routine** covers the rest of a working-from-home day
(each one can be switched off):

- **Workdays.** No break or routine reminders on your days off (water, prayer and azkar continue every day). Automatic
  from your country (Egypt and the Gulf: Sunday to Thursday; elsewhere Monday to Friday), or tick the days yourself.
- **Lunch** (default 1:00 PM): "step away from the screen for 20 minutes". "Going now" pauses breaks for 30 minutes.
  About 20 minutes later, once you're back at the PC, comes **a walk after lunch**: 10–15 minutes of walking blunts the
  blood-sugar rise after eating, with a weather tip (too hot, cold, or nice out).
- **Eye rest (20-20-20):** after 20 minutes of continuous screen time, look about 6 m away for 20 seconds. Not during
  meetings, and not if a break is about to start; any break or minute away from the PC resets the clock.
- **Weekly desk check:** once a week, mid-morning: screen height and distance, elbows, wrists, feet, back, light.
- **End-of-day wrap-up** at your end time: today's breaks, active minutes, water and workout; on the last workday of the
  week the week's totals; and an evening-walk tip for the weather and sunset. "Done for today" stops the exercise, water
  and routine reminders until tomorrow (prayer and azkar continue). "Working late" brings a **"Still working?"** nudge 45
  minutes later (at most three times).
- **Prayer heads-up** (tray → Prayer times and azkar → Heads-up before prayers): "Dhuhr in 10 minutes", so you can wrap up
  a call. On Fridays Dhuhr is shown as Jumu'ah, with its own lead time (default 30 minutes). An exercise break also
  waits when a prayer is less than 10 minutes away: you'll be up for the prayer anyway.
- **Ramadan mode** (automatic from the Umm al-Qura calendar, or On / Off by hand when your local start differs): no
  water reminders while fasting (Fajr to Maghrib) and a rehydration card 20 minutes after iftar; light breaks only
  (mobility and stretches); the end-of-day workout is offered 90 minutes after iftar instead; no lunch reminder; the
  tray shows the time left to iftar.
- **Calendar (free/busy).** Publish your calendar as free/busy only (Outlook on the web → Settings → Calendar → Shared
  calendars → Publish a calendar → "Can view when I'm busy" → copy the ICS link) and paste the link in **Set calendar
  link…**. Only busy blocks are read, no titles or attendees; it is fetched every 15 minutes and the link stays in your
  settings file. If a meeting would start before your next break is over, the break is taken now while there's room;
  and 5–15 minutes before an hour or more of back-to-back meetings, a card offers your break now. Recurring meetings,
  cancelled and moved instances and time zones are handled.

## My week

Tray menu → **My week**: today, the last 7 days and the 7 days before, side by side. It shows active minutes (time
actually spent on exercises), breaks taken and skipped, stand-ups, walks, average water, workouts and how many
progression levels you climbed. **Open My week…** (or Haraka → My week…) shows the last 14 days as four small bar
charts (active minutes, exercise breaks, water, Quran pages) with each one's 7-day average; hover a bar for that day,
or switch to the table for the same numbers. Kept in `%APPDATA%\Haraka\history.json` (about a year).

## Prayer times, athan and azkar

The **prayer and azkar** tray icon (the crescent).

- **Prayer times** are calculated on the PC from the location the water reminders found (or the city you typed there), no
  web service needed. The method is picked from your country (Egypt → Egyptian General Authority, Kuwait, Saudi Arabia,
  Pakistan/India, North America, otherwise Muslim World League) or choose one yourself. Checked against Aladhan for Cairo.
  Asr uses the standard shadow length. Always compare with your local mosque or Awqaf calendar.
- **Athan** at each prayer time: a small card in the corner and the sound (switch it off, or per prayer, in the menu). It is
  announced once per prayer, only when the app is running at that time. "Stop athan" ends it.
  **The athan recording (Omar Hisham Al Arabi) is built into the exe** from `src/Haraka/Athan/athan.mp3` and unpacked to
  `%APPDATA%\Haraka\athan.mp3` the first time, so a new PC has it straight away. A recording you choose with "Choose athan
  recording…" (mp3 / wav / wma / m4a) still comes first. The recording isn't ours to share: it's in this repo only because
  the repo is private. Delete `Athan/athan.mp3` before making the code public or giving the exe to anyone (the build then
  leaves it out, and a soft bell chime plays until a recording is chosen).
  **In a meeting** (or while paused) the athan plays quietly and only its opening "الله أكبر الله أكبر": the first 10
  seconds at 25% volume, fading out. Tune both under "Athan in meetings" (each choice plays a test).
  `Haraka.exe --athan-check out.txt` checks your recording without playing it.
- **Azkar** (أذكار الصباح والمساء): the full morning (31) and evening (30) lists from
  [islambook.com/ar/azkr/1](https://www.islambook.com/ar/azkr/1) and [/2](https://www.islambook.com/ar/azkr/2), word for word
  (Quran verses in Uthmani script with verse numbers, counts, virtue notes), in the site's font for both Quran and duas:
  **KFGQPC HAFS Uthmanic Script v3.0** (King Fahd Glorious Quran Printing Complex), built into the exe. The self-test checks
  the text against checksums taken from the site. Click the text (or press Space) each time you say a dhikr: a ring counts
  down, a chime plays at zero and the next one comes up; right-click starts a count over. A small card offers them, every day: the **morning azkar
  after Fajr** (from 20 minutes after it, time to pray, until Dhuhr) and the **evening azkar after Asr** (from 20
  minutes after it, until the end of the day), the first time you're at the PC in that window. The menu shows today's
  times. Until your location (and so the prayer times) is known, the morning set is offered before 4 PM and the evening
  set after it. If an exercise break is about to start, the card comes right after it instead of interrupting it; during
  a game it waits for the game to end; and a break waits while the reader is open. "Read now" opens a reader, one dhikr at a time; "Later" asks again in 20
  minutes; the card goes by itself after a minute if you don't answer, and asks again half an hour later; ignored
  three times means not again that day.
- **The athan card** goes away by itself after a minute and a half; the athan carries on. "Stop athan" is on the card
  and in the crescent menu while it plays. The card notes the sunnah prayers of that prayer (2 before Fajr, 4 before and 2
  after Dhuhr, 2 after Maghrib and Isha).
- **Quran and sunnah** (crescent menu → Quran and sunnah, or Settings → Prayer): a daily reading of 1 to 20 pages (a
  juz'), offered 20 minutes after the prayer you choose (default Fajr) and keeping your place in the Madani mushaf
  (604 pages, counting each khatma); **Duha**, offered from halfway between sunrise and Dhuhr until 15 minutes before
  Dhuhr; and a **wind-down** before your bedtime (never before Isha): witr, the sleep azkar, screens away. Each is offered
  at most three times a day and fades if ignored; My week counts them.

## Equipment plan

Tick what you own in the tray menu → **My equipment**; new exercises join your ladders straight away.
Suggested buying order (from the research; prices are rough):

1. **Resistance bands + door anchor** (~$25–60): long loop bands (light ~0.5", medium ~0.75", heavier ~1.25") or a
   tube set with handles. Unlocks the shoulder band warm-up, Pallof press and banded Nordic curls; fits in a desk
   drawer. Anchor on the hinge side of a solid door and pull in the direction that closes it.
2. **Exercise mat** (~$15–35): comfort for floor work, kneeling Nordics and ab wheel.
3. **Doorway pull-up bar** (~$25–60): measure the door width and molding first; solid, flat molding only.
   Unlocks scapular pulls, arch hangs, pull-up negatives, pull-ups.
4. **Nordic curl door strap** (~$15–35), or hook your heels under a heavy sofa: unlocks Nordic curls.
5. **Gymnastic rings** (~$25–50): ring rows later (not in the app yet).
6. **Dip station or tall parallettes** (~$40–150): support holds, negative dips, dips. Never use a chair on wheels.
7. **Ab wheel** (~$10–30, double wheel to start): kneeling rollouts.

## Water reminders

A small blue card in the corner of the screen with its own water-drop sound (three droplets and a few bubbles,
nothing like the exercise chimes) reminds you to drink **every day** between 8:00 and 23:00 (the **water** tray icon
→ **Remind me from / Until**): workdays, weekends and evenings alike, and also after "Done for today" (that only
stops the work reminders). About once an hour a small amount while you're at the PC, a glass after the end-of-day
workout and, on hot workdays, a glass before you head out. "Drank it" logs it, "Remind me later" asks again in 10
minutes. It waits while a break window is open, during a game (a reminder that falls due mid-game comes right after
it) or while you're away, and stays off while fasting in Ramadan.

How much (conservative, for an indoor desk job):

- **Baseline**: EFSA's adequate intake is 2.0 L (women) / 2.5 L (men) of total water a day, about 80% from drinks
  (≈ 1.8 L); the reminder window gets its share of ~16 waking hours → **~1.7 L for 8:00–23:00** (~900 ml for 8 hours).
- **Heat**, by the day's highest feels-like temperature (US National Weather Service heat-index bands):
  ≥ 26.7 °C **+250 ml**, ≥ 32.2 °C **+500 ml**, ≥ 39.4 °C **+750 ml** (plus an electrolyte tip). Mostly for the
  commute: offices are cooled, and outdoor weather doesn't describe indoor air (OSHA).
- **Cold or dry air** (< 5 °C feels-like or < 30% humidity): **+125 ml**; warm drinks such as tea count too.
- **After the workout**: **+250 ml** (NHS: drink extra after sweating).
- **Caps**: at most 250 ml per hour overall and 500 ml in any hour; missed amounts are never piled up.
  (CDC/NIOSH's 1.4 L/hour limit is for hot outdoor work; drinking far beyond need can lower blood sodium.)
- Tea and coffee count (NHS). If a doctor has told you to limit fluids, follow that and switch the reminders off.

The weather comes from your connection's approximate location (ipwho.is, falling back to freeipapi.com and
GeoJS; looked up at most once a day) or a city you type (the water tray icon → **Set my city…**, useful on a
VPN), and Open-Meteo for the forecast (refreshed hourly). You can also set a fixed daily goal (1–2.5 L).
Weather data by [Open-Meteo.com](https://open-meteo.com/) (CC BY 4.0).

## Why these durations

- **Every 30 min**: in a Columbia University trial, breaking up sitting every 30 minutes was what helped blood
  sugar and blood pressure; every 60 minutes did little.
- **45 s snacks / sets**: "exercise snack" studies use bouts of about 20–60 s, repeated through the day; 45 s fits
  a set of 5–8 slow reps, the Recommended Routine's rep range.
- **Stretches**: ACSM recommends 10–30 s holds. Holds are 30 s; one-sided stretches are 60 s (30 s per side).
- **Kegels** (NHS, North Bristol NHS physiotherapy, Mayo Clinic): slow squeezes held a few seconds with full
  relaxation between, building to ten 10-second holds plus quick squeezes, about 3 sets a day; months to see results.

## Sounds

A chime plays when the break starts, at each new exercise, when the switch-sides pause starts and when side 2 starts, and when the
break ends. Pick a theme from the tray menu → **Haraka → Notification sound** (Chimes, Bells, Marimba, Soft, Arcade,
Windows, Off). The water reminder has its own water-drop sound with its own on/off switch.

## Files

The app is in `src/Haraka`, the tests in `tests/Haraka.Tests`.

- `Core/Moment.cs` – one snapshot of "now" per tick (time, idle, workday, call, presenting, Ramadan, prayers, weather…)
  that every feature reads
- `Core/Attention.cs` – the arbiter: each tick every feature says which card it wants; the arbiter shows them by
  priority (Urgent, Important, Nudge, Ambient), keeps cards away from breaks, calls, games and presentations, makes
  every card expire on its own, and shows app messages as small fading cards
- `Core/Engine.cs` – the app without its tray icons: features, arbiter and the once-a-second tick
- `Core/Clock.cs` – the clock everything reads (`Clock.Use(new FakeClock(…))` in tests); `Core/Probe.cs` – what Windows
  tells us (idle time, calls, games, presenting), with a `FakeProbe` for tests
- Each feature only sees its slice of the settings (`IBreakSettings`, `IWaterSettings`, `IPrayerSettings`…)
- `Core/Feature.cs` – the feature contract (`Tick`, `AddMenu`, `Status`) and the menu builder; `Core/L.cs` – translations
- Features: `BreakCoach.cs` (sit timer and breaks), `Water.cs` (WaterCoach), `Prayer.cs` (PrayerCoach),
  `Azkar.cs` (AzkarCoach), `FaithCoach.cs` (Quran reading, Duha, wind-down), `DayCoach.cs` (workdays, Ramadan, daily
  routine), `GameCoach.cs` (after-game breaks)
- `SettingsForm.cs` – the settings window and the first-run setup; `WeekForm.cs` – the My week charts
- `Sync/` – one progress on all your PCs: `Progress.cs` (what is shared), `SyncDoc.cs` (merging and encryption), `SyncCoach.cs` (the rounds)
- `Updater.cs` – updates, the alive check and rollback; `Signature.cs` – Authenticode checks
- `TrayApp.cs` – the shell around the Engine: the three tray icons and menus; `Core/Tones.cs` – button colours; `Settings.cs` – settings, upgrade,
  export/import
- `BreakForm.cs` – the break window and the "how did it feel?" screen
- `Progression.cs` – progression ladders, rating rules and the break planner
- `Exercises.cs` – the built-in exercises, helpers and the exercise catalog
- `Moves/*.cs` – the Recommended Routine exercises (warm-up, squat, hinge, rows, pull-up, dip, core, kegels)
- `StickFigure.cs` / `SideFigure.cs` – front- and side-view figures and props (door frame, bars, band, chair…)
- `Water.cs`, `WaterToast.cs`, `Weather.cs` – water targets, the reminder card, location and weather
- `Meetings.cs` – call detection (any app or Teams); `Prayer.cs` – prayer times, athan player; `Azkar.cs` – azkar text, reader, schedule;
  `InfoToast.cs` – the small corner cards (prayer, azkar, stand-up, routine)
- `DayCoach.cs` – workdays, Ramadan and the daily routine cards; `CalendarFeed.cs` – free/busy calendar (ICS) reader;
  `History.cs` – the per-day record behind the wrap-up and My week
- `Gear.cs` – equipment list; `Sounds.cs` – synthesized sounds; `Native.cs` – startup registration and idle time

Developer switches: `--preview <folder> [name]` renders exercises to PNG contact sheets, `--plan <file> [gear]`
lists what each break contains, `--settings-upgrade <in> <out>` upgrades a settings file without touching it,
`--break-preview <folder> [kind]`, `--water-preview <folder>`, `--toast-preview <folder>` and `--azkar-preview <folder>`
render the windows, `--water-sound <file.wav>` saves the water sound, `--prayer-times <file> [lat lon [method]]` writes
today's prayer times, `--meeting-check <file>` says whether a call is detected, `--share-check <file>` whether you're presenting or sharing, `--athan-check <file>` checks
your athan recording, `--smoke <file>` starts the tray app briefly (never saving anything) and lists every menu, and
`--crash-test` starts Haraka and crashes it on purpose after 5 seconds, to check the crash log and the restart.

**If Haraka crashes** it writes what happened to `%APPDATA%\Haraka\crash.log`, starts itself again and says so in a
notification. After three crashes within ten minutes it stops restarting, so it can't loop. `%APPDATA%\Haraka\haraka.log`
has one line each time Haraka starts or stops, and why (Exit, a restart, Windows signing out or shutting down), for
when the tray icons are missing. "Start with Windows" is also what Task Manager → Startup apps shows as **Haraka**;
switching it off there shows as off in the menu, and turning it on in the menu turns it on there too.
Put `--lang ar` (or `--lang en`) first to run any of them in that language, e.g. `--lang ar --toast-preview out`.
