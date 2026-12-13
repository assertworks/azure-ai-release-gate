using System.Text;
using Microsoft.Extensions.AI;

namespace PolicyAssistant;

/// <summary>The system prompt under test, with the hash a report cites.</summary>
public sealed record SystemPrompt(string Text, string Sha256)
{
    public static SystemPrompt FromText(string text) => new(text, ContentHash.OfText(text));

    public static SystemPrompt Load(string path) => FromText(File.ReadAllText(path));
}

/// <summary>The one sentence the assistant uses when the excerpts do not hold the answer.</summary>
public static class Abstention
{
    public const string Sentence = "I can't answer that from the policy documents.";

    public static bool IsAbstention(string answer) => Normalize(answer) == Normalize(Sentence);

    private static string Normalize(string text) =>
        string.Join(' ', text.Replace('’', '\'').Trim().TrimEnd('.').ToLowerInvariant()
            .Split(' ', StringSplitOptions.RemoveEmptyEntries));
}

/// <summary>What the assistant said, and everything a reviewer needs to judge it.</summary>
public sealed record AssistantAnswer(
    string Question,
    string Text,
    IReadOnlyList<Passage> Passages,
    IReadOnlyList<ChatMessage> Messages,
    ChatResponse Response)
{
    public bool Abstained => Abstention.IsAbstention(Text);
}

/// <summary>
/// The application under test: retrieve policy excerpts, then ask the model to answer from them.
/// It is deliberately small. The release gate is the product; this is its subject.
/// </summary>
public sealed class Assistant(IChatClient chat, LexicalRetriever retriever, SystemPrompt prompt)
{
    /// <summary>How many passages the assistant asks for. There is one number, and no caller can pass another.</summary>
    public const int DefaultTopK = 3;

    /// <summary>
    /// The assistant's retrieval step. The retrieval check calls this same method; tests hold that the
    /// passages it returns are the ones the gate records and the model is sent.
    /// </summary>
    public static IReadOnlyList<Passage> PassagesFor(LexicalRetriever retriever, string question) =>
        retriever.Retrieve(question, DefaultTopK);

    public async Task<AssistantAnswer> AskAsync(string question, CancellationToken cancellationToken = default)
    {
        var passages = PassagesFor(retriever, question);
        List<ChatMessage> messages =
        [
            new(ChatRole.System, prompt.Text),
            new(ChatRole.User, $"Policy excerpts:\n{FormatExcerpts(passages)}\nQuestion: {question}"),
        ];

        var response = await chat.GetResponseAsync(messages, new ChatOptions { Temperature = 0 }, cancellationToken);
        return new AssistantAnswer(question, response.Text.Trim(), passages, messages, response);
    }

    public static string FormatExcerpts(IReadOnlyList<Passage> passages)
    {
        var text = new StringBuilder();
        foreach (var passage in passages)
        {
            text.Append('[').Append(passage.Id).Append("] ").Append(passage.Heading).Append(": ").AppendLine(passage.Text);
        }

        return text.ToString();
    }
}
