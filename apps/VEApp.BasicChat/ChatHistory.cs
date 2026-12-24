namespace VoiceEngine.Chat;

// Shared, GUI-independent history. Versions change only when visible content changes.
internal sealed class ChatHistory
{
    internal const int Limit = 100;
    readonly List<(string Role, string Text)> entries = new();
    internal int Count => entries.Count;
    internal long Version { get; private set; }
    internal (string Role, string Text) this[int index] => entries[index];
    internal IEnumerable<(string Role, string Text)> Entries => entries;

    // Returns whether the oldest entry was removed. The presenter can discard
    // exactly that bubble, preserving already loaded images in all other bubbles.
    internal bool Add(string role, string text)
    {
        entries.Add((role, text));
        bool trimmed = entries.Count > Limit;
        if (trimmed) entries.RemoveAt(0);
        Version++;
        return trimmed;
    }

    internal void Update(int index, string role, string text)
    {
        if (entries[index] == (role, text)) return;
        entries[index] = (role, text);
        Version++;
    }

    internal void Clear()
    {
        if (entries.Count == 0) return;
        entries.Clear();
        Version++;
    }
}
