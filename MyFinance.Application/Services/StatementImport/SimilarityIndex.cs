namespace MyFinance.Application.Services.StatementImport;

/// <summary>Uma descrição do histórico do usuário que se parece com a consultada.</summary>
/// <param name="DescriptionKey">Chave normalizada da descrição antiga.</param>
/// <param name="CategoryId">Categoria que o usuário deu a ela.</param>
/// <param name="Similarity">Similaridade de 0 a 1 com a descrição consultada.</param>
/// <param name="Weight">Peso da evidência: quantas vezes e quão recentemente foi usada.</param>
public sealed record SimilarNeighbor(string DescriptionKey, Guid CategoryId, double Similarity, double Weight);

/// <summary>
/// Índice das descrições que o usuário já classificou, para achar as mais parecidas
/// com uma descrição nova. A similaridade é o cosseno entre conjuntos de trigramas de
/// caracteres: tolera espaço a mais ou a menos ("SMARTFIT" × "SMART FIT"), sufixo de
/// filial e erro de digitação — o que a busca exata e o prefixo do comerciante não pegam.
/// É determinístico, não depende da IA e explica o resultado (a descrição antiga que casou).
/// </summary>
public sealed class SimilarityIndex
{
    private sealed record Entry(string Key, Guid CategoryId, double Weight, int TrigramCount);

    private readonly List<Entry> _entries = new();

    // Trigrama → posições das entradas que o contêm. Evita comparar a consulta com o
    // histórico inteiro: só entram na conta as entradas que compartilham algum trigrama.
    private readonly Dictionary<string, List<int>> _postings = new(StringComparer.Ordinal);

    private SimilarityIndex() { }

    /// <summary>Índice vazio, para quem ainda não tem histórico.</summary>
    public static SimilarityIndex Empty { get; } = new();

    /// <summary>Quantas descrições distintas (descrição + categoria) o índice conhece.</summary>
    public int Count => _entries.Count;

    /// <summary>
    /// Monta o índice. Entradas com a mesma descrição e categoria somam o peso, e chaves
    /// vazias são ignoradas.
    /// </summary>
    public static SimilarityIndex Build(IEnumerable<(string Key, Guid CategoryId, double Weight)> items)
    {
        var index = new SimilarityIndex();

        var merged = items
            .Where(i => i.Key.Length > 0)
            .GroupBy(i => (i.Key, i.CategoryId))
            .Select(g => (g.Key.Key, g.Key.CategoryId, Weight: g.Sum(i => i.Weight)));

        foreach (var (key, categoryId, weight) in merged)
        {
            var grams = Trigrams(key);
            var position = index._entries.Count;
            index._entries.Add(new Entry(key, categoryId, weight, grams.Count));

            foreach (var gram in grams)
            {
                if (!index._postings.TryGetValue(gram, out var list))
                    index._postings[gram] = list = new List<int>();
                list.Add(position);
            }
        }

        return index;
    }

    /// <summary>
    /// As até <paramref name="k"/> descrições mais parecidas com <paramref name="descriptionKey"/>,
    /// da mais para a menos parecida, desconsiderando as abaixo de <paramref name="minSimilarity"/>.
    /// A ordem é estável (desempate pela chave e pela categoria) para o resultado não variar entre chamadas.
    /// </summary>
    public IReadOnlyList<SimilarNeighbor> Nearest(string descriptionKey, int k, double minSimilarity)
    {
        if (_entries.Count == 0 || k <= 0 || descriptionKey.Length == 0)
            return Array.Empty<SimilarNeighbor>();

        var queryGrams = Trigrams(descriptionKey);
        var shared = new Dictionary<int, int>();

        foreach (var gram in queryGrams)
        {
            if (!_postings.TryGetValue(gram, out var positions))
                continue;

            foreach (var position in positions)
                shared[position] = shared.GetValueOrDefault(position) + 1;
        }

        return shared
            .Select(pair =>
            {
                var entry = _entries[pair.Key];
                var similarity = pair.Value / Math.Sqrt((double)queryGrams.Count * entry.TrigramCount);
                return new SimilarNeighbor(entry.Key, entry.CategoryId, similarity, entry.Weight);
            })
            .Where(n => n.Similarity >= minSimilarity)
            .OrderByDescending(n => n.Similarity)
            .ThenBy(n => n.DescriptionKey, StringComparer.Ordinal)
            .ThenBy(n => n.CategoryId)
            .Take(k)
            .ToList();
    }

    /// <summary>Trigramas de caracteres da chave, com espaço nas pontas para valorizar início e fim de palavra.</summary>
    private static HashSet<string> Trigrams(string key)
    {
        var padded = $" {key} ";
        var grams = new HashSet<string>(StringComparer.Ordinal);

        for (var i = 0; i <= padded.Length - 3; i++)
            grams.Add(padded.Substring(i, 3));

        return grams;
    }
}
