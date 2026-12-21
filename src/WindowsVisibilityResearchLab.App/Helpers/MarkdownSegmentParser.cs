using System.Text.RegularExpressions;

namespace WindowsVisibilityResearchLab.App.Helpers;

public sealed class MessageSegment
{
    public bool IsCodeBlock { get; init; }
    public string Language { get; init; } = string.Empty;
    public string Text { get; init; } = string.Empty;
}

public static partial class MarkdownSegmentParser
{
    [GeneratedRegex(@"```([a-zA-Z0-9_\-+#.]*)\r?\n([\s\S]*?)```", RegexOptions.Compiled)]
    private static partial Regex CodeFenceRegex();

    public static List<MessageSegment> Parse(string? markdown)
    {
        var segments = new List<MessageSegment>();
        if (string.IsNullOrEmpty(markdown))
        {
            return segments;
        }

        int lastIndex = 0;
        foreach (Match match in CodeFenceRegex().Matches(markdown))
        {
            if (match.Index > lastIndex)
            {
                var plain = markdown[lastIndex..match.Index].Trim();
                if (!string.IsNullOrEmpty(plain))
                {
                    segments.Add(new MessageSegment { IsCodeBlock = false, Text = plain });
                }
            }

            segments.Add(new MessageSegment
            {
                IsCodeBlock = true,
                Language = string.IsNullOrWhiteSpace(match.Groups[1].Value) ? "code" : match.Groups[1].Value,
                Text = match.Groups[2].Value.TrimEnd('\r', '\n')
            });

            lastIndex = match.Index + match.Length;
        }

        if (lastIndex < markdown.Length)
        {
            var tail = markdown[lastIndex..].Trim();
            if (!string.IsNullOrEmpty(tail))
            {
                segments.Add(new MessageSegment { IsCodeBlock = false, Text = tail });
            }
        }

        if (segments.Count == 0 && !string.IsNullOrWhiteSpace(markdown))
        {
            segments.Add(new MessageSegment { IsCodeBlock = false, Text = markdown });
        }

        return segments;
    }
}
