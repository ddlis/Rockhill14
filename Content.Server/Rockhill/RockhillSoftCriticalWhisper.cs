using System.Text;

namespace Content.Server.Rockhill;

/// <summary>Breath pauses for the conscious-critical whisper only. No truncation or chat routing.</summary>
internal static class RockhillSoftCriticalWhisper
{
    private const int ChunkCharacters = 14;
    private const int ChunkWords = 3;
    private const char Pause = '…';

    private static bool IsBoundary(char c) => c is '.' or ',' or '!' or '?' or ':' or ';' or Pause;

    internal static string Fragment(string plainText)
    {
        var words = plainText.Split((char[]?) null, StringSplitOptions.RemoveEmptyEntries);
        var text = new StringBuilder(plainText.Length + 8);
        var length = 0;
        var count = 0;

        void Break()
        {
            if (count == 0)
                return;
            text.Append(Pause);
            count = length = 0;
        }

        foreach (var word in words)
        {
            var end = word.Length;
            while (end > 0 && IsBoundary(word[end - 1]))
                end--;
            if (end == 0)
            {
                Break();
                continue;
            }

            if (count >= ChunkWords || count > 0 && length + 1 + end > ChunkCharacters)
                Break();

            if (text.Length > 0)
                text.Append(' ');
            text.Append(word, 0, end);
            length += end + (count > 0 ? 1 : 0);
            count++;

            if (end < word.Length)
                Break();
        }

        Break();
        return text.Length == 0 ? plainText : text.ToString();
    }
}
