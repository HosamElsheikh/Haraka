namespace Haraka;

/// <summary>How much a card may interrupt you.</summary>
public enum Priority
{
    /// <summary>Background nudges (eye rest, desk check): only when nothing else is on screen or about to be.</summary>
    Ambient,
    /// <summary>Small, quick cards (water, a walk, stand up on a call).</summary>
    Nudge,
    /// <summary>Cards worth a moment of your attention (azkar, lunch, wrap-up): never right before a break.</summary>
    Important,
    /// <summary>Tied to a time that won't wait (the athan and its heads-up): always shown.</summary>
    Urgent,
}

/// <summary>A card a feature would like on screen.</summary>
public sealed class CardRequest
{
    /// <summary>One card per key at a time (e.g. "water", "azkar", "day").</summary>
    public required string Key { get; init; }
    public required Priority Priority { get; init; }
    /// <summary>Builds the card when it is its turn (so it shows the numbers of that moment).</summary>
    public required Func<Form> Create { get; init; }
    /// <summary>Meant for meetings too (water without sound, "stand up", "stand while you listen").</summary>
    public bool MeetingCard { get; init; }
    /// <summary>How long the card stays before it goes away by itself, unanswered. Never more than <see cref="Cap"/>.</summary>
    public TimeSpan Lifetime { get; init; } = Attention.MaxLifetime;
    /// <summary>The longest this card may stay; only a card that needs longer than the rest (water) raises it.</summary>
    public TimeSpan Cap { get; init; } = Attention.MaxLifetime;
    /// <summary>The card is on screen: hook its answer, count it as shown.</summary>
    public Action<Form>? Shown { get; init; }
}

/// <summary>A card that can fade away by itself (unanswered).</summary>
public interface IExpiring
{
    void Expire();

    /// <summary>
    /// A safety net of the card's own: it fades away this long after it appeared whatever happens elsewhere (should the
    /// once-a-second loop that normally expires it ever stall, the card still never stays on screen).
    /// </summary>
    void ExpireAfter(TimeSpan limit);
}

/// <summary>
/// The one place that decides what appears on screen, when, and for how long. Each second every feature says which card
/// it would like to show (<see cref="Want"/>); once they all have, <see cref="Tick"/> picks among them by priority
/// (not by which feature happened to run first), shows what the rules allow, and makes every card go away by itself
/// when its time is up. The rules:
/// <list type="bullet">
/// <item>During a game or while presenting / sharing your screen, nothing at all (the athan plays short and quiet).</item>
/// <item>Urgent cards always show otherwise (prayer times don't move).</item>
/// <item>Nothing else while the exercise window or the azkar reader is on screen, or while reminders are paused. One that
/// a call hid doesn't count: the call may last hours, and water must not wait for an exercise you can't do yet.</item>
/// <item>In the first moments after Haraka starts, no Important or Ambient card: you're still signing in and would miss it.</item>
/// <item>In a call only cards meant for calls.</item>
/// <item>In the minute before an exercise break, no Important or Ambient card (they come after the break).</item>
/// <item>Ambient cards only when the corner is empty.</item>
/// </list>
/// A wish lasts one tick: a feature that still wants its card asks again next second, so nothing stale ever shows.
/// App messages ("Settings imported", "Haraka updated") are <see cref="Notice"/>s: small cards that wait for a calm
/// moment and fade after a few seconds, instead of Windows notifications that pile up in the notification centre.
/// </summary>
public sealed class Attention
{
    sealed class Live(Form card, CardRequest request, DateTime shownAt)
    {
        public Form Card { get; } = card;
        public CardRequest Request { get; } = request;
        public DateTime ShownAt { get; } = shownAt;
        public bool Expiring { get; set; }
    }

    /// <summary>Every card goes after this, answered or not, unless it raises its own <see cref="CardRequest.Cap"/> (the athan keeps playing after its card goes).</summary>
    public static readonly TimeSpan MaxLifetime = TimeSpan.FromSeconds(5);

    /// <summary>How long a card stays, unanswered (its own lifetime, capped).</summary>
    internal static TimeSpan LifetimeOf(CardRequest r) => r.Lifetime < r.Cap ? r.Lifetime : r.Cap;

    /// <summary>The card's own last-resort deadline: its stay plus a little slack for the loop.</summary>
    internal static TimeSpan DeadlineOf(CardRequest r) => LifetimeOf(r) + TimeSpan.FromSeconds(2);

    readonly List<Live> _cards = new();
    readonly List<CardRequest> _wishes = new();
    readonly List<(string Title, string Body, DateTime At)> _notices = new();
    Form? _exclusive;
    bool _exclusiveAside;   // a call or a game hid it; it comes back afterwards

    /// <summary>Tests and the day simulator: cards get a window but never appear on screen.</summary>
    public bool Headless { get; init; }

    /// <summary>The exercise window or the azkar reader is open (on screen, or hidden until a call or a game ends).</summary>
    public bool ExclusiveOpen => _exclusive is { IsDisposed: false };

    /// <summary>It is open and really on screen.</summary>
    bool ExclusiveOnScreen => ExclusiveOpen && !_exclusiveAside;

    /// <summary>The exercise window or the azkar reader steps aside for a call or a game (true), or is back (false).</summary>
    public void SetAside(Form window, bool aside)
    {
        if (ReferenceEquals(_exclusive, window)) _exclusiveAside = aside;
    }

    /// <summary>True while cards are being closed because a break is starting (so a card can ask to come back later).</summary>
    public bool ClosingForBreak { get; private set; }

    public int CardCount => _cards.Count(c => !c.Card.IsDisposed);

    /// <summary>A card with this key is on screen.</summary>
    public bool Showing(string key) => _cards.Any(c => c.Request.Key == key && !c.Card.IsDisposed);

    /// <summary>The cards on screen, by key (tests, the day simulator).</summary>
    public IEnumerable<string> Keys => _cards.Where(c => !c.Card.IsDisposed).Select(c => c.Request.Key);

    /// <summary>May a card of this priority appear now? meetingCard: the card is meant for meetings too.</summary>
    public bool May(Priority p, Moment m, bool meetingCard = false)
    {
        if (m.Hidden) return false;
        if (p == Priority.Urgent) return true;
        if (ExclusiveOnScreen || m.BreakOpen || m.Paused) return false;
        if (m.Meeting && !meetingCard) return false;
        if ((m.BreakSoon || m.Starting) && p is Priority.Important or Priority.Ambient) return false;
        if (p == Priority.Ambient && CardCount > 0) return false;
        return true;
    }

    /// <summary>This feature would like this card on screen now (decided at the end of the tick).</summary>
    public void Want(CardRequest r)
    {
        _wishes.RemoveAll(w => w.Key == r.Key);
        _wishes.Add(r);
    }

    /// <summary>Shows a card straight away, whatever the rules: you asked for it (a menu item, a test).</summary>
    public Form Show(CardRequest r)
    {
        foreach (var old in _cards.Where(c => c.Request.Key == r.Key && !c.Card.IsDisposed).ToList()) old.Card.Close();
        return Open(r);
    }

    /// <summary>Closes the card with this key, as if it were ignored (tests, "Done for today").</summary>
    public void Close(string key)
    {
        foreach (var c in _cards.Where(c => c.Request.Key == key && !c.Card.IsDisposed).ToList()) c.Card.Close();
    }

    /// <summary>A message from the app itself: a small card at the next calm moment, gone after a few seconds.</summary>
    public void Notice(string title, string body)
    {
        _notices.RemoveAll(n => n.Title == title && n.Body == body);
        _notices.Add((title, body, Clock.Now));
    }

    /// <summary>Messages waiting for a calm moment (tests).</summary>
    internal int NoticesWaiting => _notices.Count;

    /// <summary>
    /// Once a second, after every feature has said what it wants: cards whose time is up go away, then the waiting cards
    /// are shown, most important first, as far as the rules allow.
    /// </summary>
    public void Tick(Moment m)
    {
        ExpireCards(Clock.Now);
        // Stable sort: equal priorities keep the order they were asked in.
        foreach (var r in _wishes.OrderByDescending(w => w.Priority).ToList())
            if (!Showing(r.Key) && May(r.Priority, m, r.MeetingCard)) Open(r);
        _wishes.Clear();

        _notices.RemoveAll(n => Clock.Now - n.At > TimeSpan.FromMinutes(30) || n.At > Clock.Now);   // stale: drop it
        if (_notices.Count > 0 && !Showing("notice") && May(Priority.Nudge, m, meetingCard: true))
        {
            var (title, body, _) = _notices[0];
            _notices.RemoveAt(0);
            Open(NoticeCard(title, body));
        }
    }

    internal static CardRequest NoticeCard(string title, string body) => new()
    {
        Key = "notice",
        Priority = Priority.Nudge,
        MeetingCard = true,
        Lifetime = TimeSpan.FromSeconds(10),
        Create = () => new InfoToast(InfoToast.Mint, title, body, "", new[] { L.T("OK") }, InfoToast.Logo(AppIcon.Kind.Workouts)),
    };

    Form Open(CardRequest r)
    {
        var card = r.Create();
        var live = new Live(card, r, Clock.Now);
        _cards.Add(live);
        card.FormClosed += (_, _) => _cards.Remove(live);
        r.Shown?.Invoke(card);
        if (card is IExpiring own) own.ExpireAfter(DeadlineOf(r));
        if (Headless) _ = card.Handle;   // a real window (so closing it raises FormClosed), never on screen
        else card.Show();
        return card;
    }

    /// <summary>Every card goes away by itself once its time is up.</summary>
    void ExpireCards(DateTime now)
    {
        foreach (var c in _cards.ToList())
        {
            if (c.Card.IsDisposed || c.Expiring) continue;
            var age = now - c.ShownAt;
            if (age < TimeSpan.Zero) age = TimeSpan.Zero;
            if (age < LifetimeOf(c.Request)) continue;
            c.Expiring = true;
            if (!Headless && c.Card is IExpiring e) e.Expire();   // fades out, unanswered
            else c.Card.Close();
        }
    }

    /// <summary>The exercise window or the azkar reader: nothing but urgent cards while it is open.</summary>
    public void Exclusive(Form window)
    {
        _exclusive = window;
        _exclusiveAside = false;
        window.FormClosed += (_, _) => { if (ReferenceEquals(_exclusive, window)) _exclusive = null; };
    }

    /// <summary>A break is starting: every card except the urgent ones closes (each feature asks again later).</summary>
    public void ClearForBreak() => CloseCards(p => p != Priority.Urgent, forBreak: true);

    /// <summary>"Done for today" or exit: close the cards that belong to the workday (urgent ones stay).</summary>
    public void ClearNonUrgent() => CloseCards(p => p != Priority.Urgent, forBreak: false);

    /// <summary>Exit: every card goes.</summary>
    public void CloseAll() => CloseCards(_ => true, forBreak: false);

    void CloseCards(Func<Priority, bool> which, bool forBreak)
    {
        ClosingForBreak = forBreak;
        try
        {
            foreach (var c in _cards.ToList())
                if (which(c.Request.Priority) && !c.Card.IsDisposed) c.Card.Close();
        }
        finally { ClosingForBreak = false; }
    }
}
