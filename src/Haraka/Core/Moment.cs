namespace Haraka;

/// <summary>
/// What the app knows about "now", worked out once per second by the tray app and handed to every feature, so they
/// all see the same picture (and none has to ask Teams, the clock or the prayer times on its own).
/// </summary>
public sealed record Moment(
    DateTime Now,
    TimeSpan Idle,              // since your last keyboard / mouse input
    bool Workday,               // one of your workdays (tray → Daily routine → Workdays)
    bool DayClosed,             // you pressed "Done for today"
    bool Paused,                // "Pause for 1 hour"
    bool Meeting,               // in a call (Teams, or any app using the mic / camera)
    bool CameraOn,
    DateTime MeetingStarted,
    bool MeetingJustEnded,      // within a minute of hanging up
    bool Ramadan,
    bool Fasting,               // a fast day (Ramadan or fasting mode), between Fajr and Maghrib
    PrayerDay? Prayers,         // today's prayer times (null until your location is known)
    WeatherNow? Weather,
    bool BreakOpen,             // the exercise window is on screen
    bool BreakSoon,             // an exercise break is about to open (or the end-of-day workout is), and nothing holds it back
    bool InGame = false,        // a game is running: nothing may pop up
    bool Presenting = false,    // full screen, presentation mode or sharing your screen: nothing may pop up
    string CallApp = "",        // the app you're in a call with ("Zoom", "Microsoft Teams"...)
    bool Starting = false)      // Haraka (usually Windows too) only just started: you're not looking yet
{
    public string Today => Now.ToString("yyyy-MM-dd");
    public int Minutes => Now.Hour * 60 + Now.Minute;

    /// <summary>At the PC: typed or moved the mouse in the last minute, or in a meeting (present without typing).</summary>
    public bool AtDesk => Idle < TimeSpan.FromSeconds(60) || Meeting;

    /// <summary>Meetings, games, presenting and "Pause for 1 hour" all mean: keep it down (a short, quiet athan).</summary>
    public bool Quiet => Meeting || Paused || InGame || Presenting;

    /// <summary>A game or a presentation: nothing at all on screen, not even the athan card.</summary>
    public bool Hidden => InGame || Presenting;
}
