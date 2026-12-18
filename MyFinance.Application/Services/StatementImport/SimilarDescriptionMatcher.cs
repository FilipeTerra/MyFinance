namespace MyFinance.Application.Services.StatementImport;

/// <summary>Categoria sugerida por parecença, com a descrição antiga que a justifica.</summary>
/// <param name="CategoryId">Categoria vencedora entre as descrições parecidas.</param>
/// <param name="Similarity">Similaridade da descrição mais próxima que votou nessa categoria.</param>
/// <param name="MatchedKey">Essa descrição mais próxima (chave normalizada).</param>
public sealed record SimilarMatch(Guid CategoryId, double Similarity, string MatchedKey);

/// <summary>
/// Sugere categoria olhando as descrições mais parecidas que o usuário já classificou
/// (k vizinhos mais próximos). Existe para o que o casamento exato e o token do comerciante
/// não alcançam; por isso só gera <em>sugestão</em> — parecido não é igual.
/// </summary>
public static class SimilarDescriptionMatcher
{
    /// <summary>Quantos vizinhos votam.</summary>
    public const int NeighborCount = 5;

    /// <summary>Abaixo disto uma descrição nem entra na votação.</summary>
    public const double MinNeighborSimilarity = 0.55;

    /// <summary>O vizinho mais próximo precisa passar disto, senão não há sugestão.</summary>
    public const double MinBestSimilarity = 0.75;

    /// <summary>Fatia mínima dos votos que a categoria vencedora precisa ter.</summary>
    public const double MinVoteShare = 0.6;

    /// <summary>
    /// Piso para uma descrição antiga servir de exemplo à IA. É mais baixo que o da sugestão
    /// direta: um exemplo fraco ainda orienta o modelo, e ele sabe pesá-lo; já uma sugestão
    /// fraca iria direto para a tela como se fosse confiável.
    /// </summary>
    public const double MinExampleSimilarity = 0.4;

    /// <summary>As descrições antigas mais parecidas, para servirem de exemplo à IA.</summary>
    public static IReadOnlyList<SimilarNeighbor> Examples(SimilarityIndex index, string descriptionKey) =>
        index.Nearest(descriptionKey, NeighborCount, MinExampleSimilarity);

    /// <summary>
    /// Devolve a categoria vencedora, ou <c>null</c> quando nada se parece o bastante ou
    /// os vizinhos discordam demais — nesse caso é melhor deixar em branco.
    /// </summary>
    public static SimilarMatch? Suggest(SimilarityIndex index, string descriptionKey)
    {
        var neighbors = index.Nearest(descriptionKey, NeighborCount, MinNeighborSimilarity);
        if (neighbors.Count == 0 || neighbors[0].Similarity < MinBestSimilarity)
            return null;

        var votes = neighbors
            .GroupBy(n => n.CategoryId)
            .Select(g => new
            {
                CategoryId = g.Key,
                Votes = g.Sum(n => n.Similarity),
                Best = g.First() // a lista já vem da mais para a menos parecida
            })
            .OrderByDescending(v => v.Votes)
            .ThenByDescending(v => v.Best.Weight)
            .ThenBy(v => v.CategoryId)
            .ToList();

        var winner = votes[0];
        if (winner.Votes / votes.Sum(v => v.Votes) < MinVoteShare)
            return null;

        return new SimilarMatch(winner.CategoryId, winner.Best.Similarity, winner.Best.DescriptionKey);
    }
}
