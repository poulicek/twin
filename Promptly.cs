namespace Twin;

// Questions to drives that may not answer: a network drive that is away keeps its caller waiting for many seconds. The window asks them all at once
// and goes on after a moment with what is known by then.
internal static class Promptly
{
    public const int Moment = 250;      // ms

    // One answer for each. late: no answer in time; failed: the question ended with an error.
    public static TOut[] Ask<TIn, TOut>(IReadOnlyList<TIn> items, Func<TIn, TOut> question, TOut late, TOut failed, int wait = Moment)
    {
        var asked = items.Select(i => Task.Factory.StartNew(() => { try { return question(i); } catch { return failed; } }, default, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();
        Task.WaitAll(asked, wait);
        return asked.Select(t => t.IsCompleted ? t.Result : late).ToArray();
    }
}
