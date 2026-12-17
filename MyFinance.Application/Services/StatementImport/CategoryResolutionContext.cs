using MyFinance.Application.Dtos.StatementImport;
using MyFinance.Domain.Entities;

namespace MyFinance.Application.Services.StatementImport;

/// <summary>
/// Tudo o que o usuário já nos ensinou sobre suas categorias, carregado uma única
/// vez por importação e indexado pela chave normalizada da descrição.
/// </summary>
public sealed class CategoryResolutionContext
{
    private CategoryResolutionContext(
        IReadOnlyDictionary<string, Guid> rulesByDescriptionKey,
        IReadOnlyDictionary<string, Guid> historyByDescriptionKey,
        IReadOnlyDictionary<string, Guid> historyByMerchantToken,
        IReadOnlyDictionary<string, Guid> categoryIdsByName,
        IReadOnlyDictionary<Guid, string> categoryNamesById,
        SimilarityIndex similarity)
    {
        RulesByDescriptionKey = rulesByDescriptionKey;
        HistoryByDescriptionKey = historyByDescriptionKey;
        HistoryByMerchantToken = historyByMerchantToken;
        CategoryIdsByName = categoryIdsByName;
        CategoryNamesById = categoryNamesById;
        Similarity = similarity;
    }

    /// <summary>Regras confirmadas pelo usuário — a fonte mais confiável.</summary>
    public IReadOnlyDictionary<string, Guid> RulesByDescriptionKey { get; }

    /// <summary>Categoria mais usada para cada descrição já lançada.</summary>
    public IReadOnlyDictionary<string, Guid> HistoryByDescriptionKey { get; }

    /// <summary>Categoria mais usada para cada comerciante, ignorando praça e código.</summary>
    public IReadOnlyDictionary<string, Guid> HistoryByMerchantToken { get; }

    public IReadOnlyDictionary<string, Guid> CategoryIdsByName { get; }

    public IReadOnlyDictionary<Guid, string> CategoryNamesById { get; }

    /// <summary>Descrições já classificadas pelo usuário, para achar as parecidas com uma nova.</summary>
    public SimilarityIndex Similarity { get; }

    /// <summary>Em quantos dias o peso de um uso do histórico cai pela metade.</summary>
    private const double HistoryHalfLifeDays = 180;

    /// <summary>
    /// Peso de uma regra confirmada no índice de similaridade: o usuário disse
    /// explicitamente, então vale mais que um lançamento qualquer do histórico.
    /// </summary>
    private const double RuleWeight = 3;

    /// <param name="now">Referência para a recência do histórico; só os testes precisam passá-la.</param>
    public static CategoryResolutionContext Build(
        IEnumerable<Category> categories,
        IEnumerable<CategoryRule> rules,
        IEnumerable<DescriptionCategoryCount> history,
        DateTime? now = null)
    {
        var reference = now ?? DateTime.UtcNow;

        var categoryList = categories.ToList();
        var namesById = categoryList
            .GroupBy(c => c.Id)
            .ToDictionary(g => g.Key, g => g.First().Name);

        var idsByName = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        foreach (var category in categoryList)
            idsByName.TryAdd(category.Name.Trim(), category.Id);

        // Regra apontando para categoria já excluída não serve para nada — e
        // aplicá-la geraria transação com categoria inexistente.
        var ruleMap = new Dictionary<string, Guid>(StringComparer.Ordinal);
        foreach (var rule in rules.Where(r => namesById.ContainsKey(r.CategoryId)))
            ruleMap[rule.DescriptionKey] = rule.CategoryId;

        var weighted = history
            .Where(h => namesById.ContainsKey(h.CategoryId))
            .Select(h => new WeightedHistory(h.Description, h.CategoryId, h.Count * RecencyWeight(h.LastUsed, reference)))
            .ToList();

        var similarity = SimilarityIndex.Build(
            weighted
                .Select(h => (StatementTextNormalizer.Normalize(h.Description), h.CategoryId, h.Weight))
                .Concat(ruleMap.Select(r => (r.Key, r.Value, RuleWeight))));

        return new CategoryResolutionContext(
            ruleMap,
            MostFrequentBy(weighted, h => StatementTextNormalizer.Normalize(h.Description)),
            MostFrequentBy(weighted, h => StatementTextNormalizer.MerchantToken(h.Description)),
            idsByName,
            namesById,
            similarity);
    }

    private sealed record WeightedHistory(string Description, Guid CategoryId, double Weight);

    /// <summary>
    /// Decaimento exponencial: um uso de 6 meses atrás vale metade de um de hoje. Sem isto,
    /// quem reclassificou um comerciante continuaria vendo a categoria antiga vencer só
    /// por ter mais lançamentos acumulados.
    /// </summary>
    private static double RecencyWeight(DateTime? lastUsed, DateTime reference)
    {
        if (lastUsed is null)
            return 1;

        var ageDays = Math.Max(0, (reference - lastUsed.Value).TotalDays);
        return Math.Pow(0.5, ageDays / HistoryHalfLifeDays);
    }

    /// <summary>
    /// Agrupa o histórico pela chave escolhida e fica com a categoria de maior peso
    /// (frequência ponderada pela recência).
    /// Empate é desfeito pelo Guid, só para o resultado não variar entre chamadas.
    /// </summary>
    private static Dictionary<string, Guid> MostFrequentBy(
        IReadOnlyList<WeightedHistory> history,
        Func<WeightedHistory, string> keySelector)
    {
        return history
            .Select(h => (Key: keySelector(h), h.CategoryId, h.Weight))
            .Where(x => x.Key.Length > 0)
            .GroupBy(x => x.Key, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => group
                    .GroupBy(x => x.CategoryId)
                    .OrderByDescending(byCategory => byCategory.Sum(x => x.Weight))
                    .ThenBy(byCategory => byCategory.Key)
                    .First()
                    .Key,
                StringComparer.Ordinal);
    }
}
