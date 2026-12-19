namespace D365TestCenter.Cli.UiAutomation;

/// <summary>
/// --browser-channel: which browser Playwright launches for ui-setup and run (BrowserAction).
/// Without the option the bundled Chromium starts as before. A channel starts an installed,
/// branded browser instead (BrowserTypeLaunchOptions.Channel), e.g. "msedge" where the
/// bundled Chromium cannot start on a machine.
/// </summary>
public static class BrowserChannel
{
    /// <summary>Channels Playwright accepts for Chromium-based branded browsers.</summary>
    public static readonly IReadOnlyList<string> Known =
    [
        "msedge", "msedge-beta", "msedge-dev", "msedge-canary",
        "chrome", "chrome-beta", "chrome-dev", "chrome-canary",
    ];

    /// <summary>
    /// Null or blank means the bundled Chromium (unchanged default). A known channel is returned
    /// in lower case; anything else is refused with a message naming the known channels.
    /// </summary>
    public static bool TryNormalize(string? value, out string? channel, out string? error)
    {
        channel = null;
        error = null;
        if (string.IsNullOrWhiteSpace(value)) return true;

        var v = value.Trim().ToLowerInvariant();
        if (Known.Contains(v))
        {
            channel = v;
            return true;
        }
        error = $"--browser-channel '{value}' ist unbekannt. Erlaubt: {string.Join(", ", Known)} " +
                "(ohne Angabe startet das mitgelieferte Chromium).";
        return false;
    }
}
