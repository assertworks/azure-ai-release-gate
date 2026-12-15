using System.Security.Cryptography;
using System.Text;

namespace PolicyAssistant;

/// <summary>One retrievable section of a policy document.</summary>
public sealed record Passage(string Id, string Document, string Heading, string Text);

/// <summary>The policy documents the assistant is allowed to answer from.</summary>
public sealed class Corpus
{
    public Corpus(IReadOnlyList<Passage> passages)
    {
        if (passages.Count == 0)
        {
            throw new InvalidDataException("The corpus holds no passages.");
        }

        Passages = passages;
        Sha256 = ContentHash.OfText(string.Join('\n', passages.Select(p => $"{p.Id}\n{p.Heading}\n{p.Text}")));
    }

    public IReadOnlyList<Passage> Passages { get; }

    /// <summary>Identifies the corpus content in a report.</summary>
    public string Sha256 { get; }

    /// <summary>Reads every Markdown file in a directory; each "## " section becomes one passage.</summary>
    public static Corpus LoadFromDirectory(string directory)
    {
        var passages = new List<Passage>();
        foreach (var file in Directory.EnumerateFiles(directory, "*.md").Order(StringComparer.Ordinal))
        {
            var document = Path.GetFileNameWithoutExtension(file);
            string? heading = null;
            var body = new StringBuilder();

            void Flush()
            {
                if (heading is not null && body.Length > 0)
                {
                    passages.Add(new Passage($"{document}#{Slug(heading)}", document, heading, body.ToString().Trim()));
                }

                body.Clear();
            }

            foreach (var line in File.ReadLines(file))
            {
                if (line.StartsWith("## ", StringComparison.Ordinal))
                {
                    Flush();
                    heading = line[3..].Trim();
                }
                else if (heading is not null)
                {
                    body.Append(line).Append(' ');
                }
            }

            Flush();
        }

        return new Corpus(passages);
    }

    private static string Slug(string heading) =>
        string.Join('-', heading.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries));
}

/// <summary>SHA-256 content hashes, so a report can name exactly which prompt and dataset it judged.</summary>
public static class ContentHash
{
    public static string OfBytes(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    public static string OfText(string text) => OfBytes(Encoding.UTF8.GetBytes(text));
}
