namespace AmadeusStandalone;

// Her ears and her window. Her ears are always on (EarsService in AmadeusMic.cs, EarsListener in AmadeusEars.cs), and
// nothing in her window shows the microphone: no badge, no button, no key (the user's wish, 2026-12-15). What's
// left here: review mode putting what she heard into the input line, and whether she's thinking (listening waits).
public sealed partial class SpriteStage
{
    /// <summary>"Review" mode: what she heard goes into the input line, for you to check and send with Enter.</summary>
    public void SetDraft(string text) => Post(() =>
    {
        if (_input is null) return;
        _input.Text = _input.Text.Length > 0 ? _input.Text.TrimEnd() + " " + text : text;
        _input.CaretIndex = _input.Text.Length;
        FocusInput(activate: false);
    });

    /// <summary>She's working on a reply (the "..."): listening waits.</summary>
    public bool IsThinking => _thinking;
}
