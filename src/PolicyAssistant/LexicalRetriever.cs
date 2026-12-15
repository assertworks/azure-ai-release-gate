namespace PolicyAssistant;

/// <summary>
/// The ranking steps of the retriever. Every step is on in the shipped retriever. A test switches
/// one off to seed a defect and see whether the retrieval check notices.
/// </summary>
internal sealed record RetrieverBehavior(
    bool FoldPlurals = true,
    bool IndexHeadings = true,
    bool RemoveStopWords = true,
    bool WeightByRarity = true,
    bool StrongestFirst = true,
    int? ReturnAtMost = null);

/// <summary>
/// In-memory BM25 retrieval over the corpus. Deterministic: the same question always
/// returns the same passages in the same order, so retrieval never adds noise to a gate run.
/// </summary>
public sealed class LexicalRetriever
{
    private const double K1 = 1.2;
    private const double B = 0.75;

    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "a", "an", "and", "any", "are", "at", "be", "by", "can", "do", "doe", "for", "from", "has", "have", "how",
        "i", "in", "into", "is", "it", "long", "many", "may", "much", "must", "my", "need", "needed", "of", "on",
        "or", "per", "that", "the", "thi", "to", "up", "what", "when", "which", "with",
    };

    private readonly List<(Passage Passage, Dictionary<string, int> Terms, int Length)> _index = [];
    private readonly Dictionary<string, double> _inverseDocumentFrequency = new(StringComparer.Ordinal);
    private readonly double _averageLength;

    private readonly RetrieverBehavior _behavior;

    public LexicalRetriever(Corpus corpus)
        : this(corpus, new RetrieverBehavior())
    {
    }

    internal LexicalRetriever(Corpus corpus, RetrieverBehavior behavior)
    {
        _behavior = behavior;
        var documentFrequency = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var passage in corpus.Passages)
        {
            var tokens = Tokenize(behavior.IndexHeadings ? $"{passage.Heading} {passage.Text}" : passage.Text).ToList();
            var terms = tokens.GroupBy(t => t, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
            _index.Add((passage, terms, tokens.Count));
            foreach (var term in terms.Keys)
            {
                documentFrequency[term] = documentFrequency.GetValueOrDefault(term) + 1;
            }
        }

        _averageLength = _index.Average(entry => (double)entry.Length);
        foreach (var (term, frequency) in documentFrequency)
        {
            _inverseDocumentFrequency[term] = Math.Log(1 + ((_index.Count - frequency + 0.5) / (frequency + 0.5)));
        }
    }

    public IReadOnlyList<Passage> Retrieve(string question, int topK)
    {
        var queryTerms = Tokenize(question).Distinct(StringComparer.Ordinal).ToList();
        var scored = _index.Select(entry => (entry.Passage, Score: Score(queryTerms, entry.Terms, entry.Length)));
        var ranked = _behavior.StrongestFirst
            ? scored.OrderByDescending(entry => entry.Score)
            : scored.OrderBy(entry => entry.Score);
        return ranked
            .ThenBy(scored => scored.Passage.Id, StringComparer.Ordinal)
            .Take(Math.Min(topK, _behavior.ReturnAtMost ?? topK))
            .Select(scored => scored.Passage)
            .ToList();
    }

    private double Score(List<string> queryTerms, Dictionary<string, int> terms, int length)
    {
        var score = 0.0;
        foreach (var term in queryTerms)
        {
            if (!terms.TryGetValue(term, out var frequency))
            {
                continue;
            }

            var normalized = frequency * (K1 + 1) / (frequency + (K1 * (1 - B + (B * length / _averageLength))));
            score += (_behavior.WeightByRarity ? _inverseDocumentFrequency[term] : 1.0) * normalized;
        }

        return score;
    }

    private IEnumerable<string> Tokenize(string text)
    {
        foreach (var raw in text.ToLowerInvariant().Split(
                     [' ', '\t', '\n', '\r', '.', ',', '?', '!', ':', ';', '(', ')', '\'', '"', '-', '/'],
                     StringSplitOptions.RemoveEmptyEntries))
        {
            // Crude plural folding: "days" and "day" must match.
            var token = _behavior.FoldPlurals && raw.Length > 3 && raw.EndsWith('s') ? raw[..^1] : raw;
            if (!_behavior.RemoveStopWords || !StopWords.Contains(token))
            {
                yield return token;
            }
        }
    }
}
