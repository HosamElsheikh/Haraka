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

/// <summary>
/// The one place that decides what may appear on screen, and when. Every feature asks <see cref="May"/> before showing
/// a card and registers it with <see cref="Track{T}"/>; the exercise window and the azkar reader register as
/// exclusive windows. The rules:
/// <list type="bullet">
/// <item>During a game, nothing at all: not even urgent cards (the athan plays short and quiet, without a card).</item>
/// <item>Urgent cards always show otherwise (prayer times don't move).</item>
/// <item>Nothing else while the exercise window or the azkar reader is open, or while reminders are paused.</item>
/// <item>In a Teams meeting only cards meant for meetings (water without sound, "stand up", the athan).</item>
/// <item>In the minute before an exercise break, no Important or Ambient card (they come after the break).</item>
/// <item>Ambient cards only when the corner is empty.</item>
/// </list>
/// When a break starts, every card except the urgent ones steps aside (<see cref="ClearForBreak"/>).
/// </summary>
public sealed class Attention
{
    readonly List<(Form Card, Priority Priority)> _cards = new();
    Form? _exclusive;

    /// <summary>The exercise window or the azkar reader is open.</summary>
    public bool ExclusiveOpen => _exclusive is { IsDisposed: false };

    /// <summary>True while cards are being closed because a break is starting (so a card can ask to come back later).</summary>
    public bool ClosingForBreak { get; private set; }

    public int CardCount => _cards.Count(c => !c.Card.IsDisposed);

    /// <summary>May a card of this priority appear now? meetingCard: the card is meant for meetings too.</summary>
    public bool May(Priority p, Moment m, bool meetingCard = false)
    {
        if (m.InGame) return false;
        if (p == Priority.Urgent) return true;
        if (ExclusiveOpen || m.BreakOpen || m.Paused) return false;
        if (m.Meeting && !meetingCard) return false;
        if (m.BreakSoon && p is Priority.Important or Priority.Ambient) return false;
        if (p == Priority.Ambient && CardCount > 0) return false;
        return true;
    }

    /// <summary>Registers a card (it unregisters itself when it closes).</summary>
    public T Track<T>(T card, Priority p) where T : Form
    {
        _cards.Add((card, p));
        card.FormClosed += (_, _) => _cards.RemoveAll(c => ReferenceEquals(c.Card, card));
        return card;
    }

    /// <summary>The exercise window or the azkar reader: nothing but urgent cards while it is open.</summary>
    public void Exclusive(Form window)
    {
        _exclusive = window;
        window.FormClosed += (_, _) => { if (ReferenceEquals(_exclusive, window)) _exclusive = null; };
    }

    /// <summary>A break is starting: every card except the urgent ones closes (each feature asks again later).</summary>
    public void ClearForBreak() => CloseCards(p => p != Priority.Urgent, forBreak: true);

    /// <summary>"Done for today" or exit: close the cards that belong to the workday (urgent ones stay).</summary>
    public void ClearNonUrgent() => CloseCards(p => p != Priority.Urgent, forBreak: false);

    void CloseCards(Func<Priority, bool> which, bool forBreak)
    {
        ClosingForBreak = forBreak;
        try
        {
            foreach (var (card, p) in _cards.ToList())
                if (which(p) && !card.IsDisposed) card.Close();
        }
        finally { ClosingForBreak = false; }
    }
}
