using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace D365ERDiffTool.Views;

/// <summary>
/// The blink phase of the text caret.
/// <para>
/// A caret that does not blink reads as a drawing rather than as a cursor, and in a pane full of
/// XML angle brackets a static one-pixel bar is genuinely easy to lose. The period comes from the
/// user's own Windows setting rather than a guess, and the phase resets to visible whenever the
/// caret moves — the same courtesy every text editor extends, so the cursor is never invisible at
/// the moment you look for it.
/// </para>
/// </summary>
public sealed class TextCaret
{
    [DllImport("user32.dll")]
    private static extern uint GetCaretBlinkTime();

    /// <summary>Windows' own default, used when the setting is unavailable.</summary>
    private const int FallbackBlinkMilliseconds = 530;

    /// <summary>GetCaretBlinkTime answers this when the user has turned blinking off.</summary>
    private const uint BlinkDisabled = uint.MaxValue;

    private readonly DispatcherTimer _timer;
    private readonly Action<bool> _onPhaseChanged;

    public TextCaret(Action<bool> onPhaseChanged)
    {
        _onPhaseChanged = onPhaseChanged;

        var period = Period();

        _timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = period };
        _timer.Tick += (_, _) =>
        {
            IsVisible = !IsVisible;
            _onPhaseChanged(IsVisible);
        };

        // A zero period means the user asked for a steady cursor; leave the timer stopped.
        Blinks = period > TimeSpan.Zero;
    }

    public bool Blinks { get; }

    public bool IsVisible { get; private set; } = true;

    private static TimeSpan Period()
    {
        try
        {
            var milliseconds = GetCaretBlinkTime();

            return milliseconds is 0 or BlinkDisabled
                ? TimeSpan.Zero
                : TimeSpan.FromMilliseconds(milliseconds);
        }
        catch (Exception)
        {
            return TimeSpan.FromMilliseconds(FallbackBlinkMilliseconds);
        }
    }

    /// <summary>Shows the caret and starts the cycle over. Called on focus and on every move.</summary>
    public void Restart()
    {
        Show();

        if (!Blinks) return;

        _timer.Stop();
        _timer.Start();
    }

    /// <summary>Stops blinking and hides the caret — the panes no longer have the keyboard.</summary>
    public void Stop()
    {
        _timer.Stop();

        if (!IsVisible) return;

        IsVisible = false;
        _onPhaseChanged(false);
    }

    private void Show()
    {
        if (IsVisible) return;

        IsVisible = true;
        _onPhaseChanged(true);
    }
}
