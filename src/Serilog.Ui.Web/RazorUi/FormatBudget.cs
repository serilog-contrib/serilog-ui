namespace Serilog.Ui.Web.RazorUi;

/// <summary>
/// What is left to format on a page. Every token is an element with its own markup, so formatting multiplies the
/// size of the logs, and nothing else limits a page of 100 large ones. What no longer fits is shown as plain text.
/// </summary>
/// <param name="characters">The number of formatted characters.</param>
/// <param name="tokens">The number of tokens.</param>
internal sealed class FormatBudget(int characters = FormatBudget.PageCharacters, int tokens = FormatBudget.PageTokens)
{
    // 100 logs with 50 KB each
    internal const int PageCharacters = 5_000_000;

    // Twice what 100 logs with 2 KB of properties and 40 lines of stack trace each take.
    // Rendering allocates about 0.6 KB per token, so this is about 120 MB for the largest page.
    internal const int PageTokens = 200_000;

    /// <summary>
    /// Gets the number of characters that are left.
    /// </summary>
    public int Characters { get; private set; } = characters;

    /// <summary>
    /// Gets the number of tokens that are left.
    /// </summary>
    public int Tokens { get; private set; } = tokens;

    /// <summary>
    /// Takes from the budget, or leaves it as it is when there is not enough left.
    /// </summary>
    /// <returns>Whether there was enough left.</returns>
    public bool TrySpend(int characters, int tokens)
    {
        if (characters > Characters || tokens > Tokens) return false;

        Characters -= characters;
        Tokens -= tokens;

        return true;
    }

    /// <summary>
    /// Gives back what was spent on something that is not shown after all.
    /// </summary>
    public void Refund(int characters, int tokens)
    {
        Characters += characters;
        Tokens += tokens;
    }
}
