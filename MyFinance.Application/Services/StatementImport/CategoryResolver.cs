using MyFinance.Application.Dtos;
using MyFinance.Application.Dtos.StatementImport;

namespace MyFinance.Application.Services.StatementImport;

/// <summary>
/// Atribui categoria às linhas do extrato sem consultar serviço nenhum, na ordem
/// do mais confiável para o menos: regra que o usuário confirmou, histórico dele,
/// o que o próprio documento informa, descrições parecidas e comerciantes conhecidos. O que não se resolve fica em
/// branco de propósito — chutar categoria errada custa mais ao usuário do que
/// deixá-lo escolher na tela de revisão.
/// </summary>
public static class CategoryResolver
{
    public static List<AiTransactionResponseDto> Resolve(
        IReadOnlyList<ParsedStatementEntry> entries,
        Guid accountId,
        CategoryResolutionContext context)
    {
        var results = new List<AiTransactionResponseDto>(entries.Count);

        foreach (var entry in entries)
        {
            var dto = new AiTransactionResponseDto
            {
                Date = entry.Date,
                Description = entry.Description,
                Amount = entry.Amount,
                AccountId = accountId,
                InstallmentNumber = entry.InstallmentNumber,
                InstallmentTotal = entry.InstallmentTotal
            };

            Apply(dto, entry, context);
            results.Add(dto);
        }

        return results;
    }

    private static void Apply(
        AiTransactionResponseDto dto, ParsedStatementEntry entry, CategoryResolutionContext context)
    {
        var key = StatementTextNormalizer.Normalize(entry.Description);
        dto.DescriptionKey = key;

        // 1. Regra aprendida: o usuário já disse explicitamente onde isso entra.
        if (key.Length > 0 && context.RulesByDescriptionKey.TryGetValue(key, out var ruleCategoryId))
        {
            dto.CategoryId = ruleCategoryId;
            dto.Source = CategorySource.Rule;
            return;
        }

        // 2. Histórico com a mesma descrição: igualmente confiável, só não foi
        // confirmado por uma importação.
        if (key.Length > 0 && context.HistoryByDescriptionKey.TryGetValue(key, out var historyCategoryId))
        {
            dto.CategoryId = historyCategoryId;
            dto.Source = CategorySource.History;
            return;
        }

        // 3. Mesmo comerciante em outra praça ou com outro código: só sugere,
        // porque "CARREFOUR" pode ser tanto supermercado quanto posto.
        var merchant = StatementTextNormalizer.MerchantToken(entry.Description);
        if (merchant.Length > 0 && context.HistoryByMerchantToken.TryGetValue(merchant, out var merchantCategoryId))
        {
            Suggest(dto, merchantCategoryId, CategorySource.Merchant, context);
            return;
        }

        // 4. Categoria que veio no próprio arquivo (o CSV do Inter traz uma). Quando
        // ela já existe para o usuário, é atribuída. Quando é um nome que ele não tem,
        // vira só um plano B: antes de propor criar categoria nova, vale tentar o que
        // ele próprio já classificou.
        var fileCategoryName = entry.FileCategoryName?.Trim();
        if (!string.IsNullOrEmpty(fileCategoryName)
            && context.CategoryIdsByName.TryGetValue(fileCategoryName, out var fileCategoryId))
        {
            dto.CategoryId = fileCategoryId;
            dto.Source = CategorySource.File;
            return;
        }

        // 5. Descrição parecida com algo que o usuário já classificou (erro de digitação,
        // espaço a mais, filial diferente). Parecido não é igual: só sugere.
        var similar = SimilarDescriptionMatcher.Suggest(context.Similarity, key);
        if (similar is not null)
        {
            Suggest(dto, similar.CategoryId, CategorySource.Similar, context);
            return;
        }

        // 6. Comerciante famoso e o usuário tem uma categoria para ele.
        var hinted = KeywordCategoryHints.Resolve(key, context.CategoryIdsByName);
        if (hinted is not null)
        {
            Suggest(dto, hinted.Value, CategorySource.Keyword, context);
            return;
        }

        if (!string.IsNullOrEmpty(fileCategoryName))
        {
            dto.SuggestedCategoryName = entry.FileCategoryName;
            dto.IsSuggestion = true;
            dto.Source = CategorySource.File;
            return;
        }

        // 7. Sem pista alguma: o usuário classifica na revisão.
        dto.CategoryId = null;
        dto.SuggestedCategoryName = null;
        dto.IsSuggestion = false;
        dto.Source = CategorySource.None;
    }

    private static void Suggest(
        AiTransactionResponseDto dto, Guid categoryId, CategorySource source, CategoryResolutionContext context)
    {
        dto.SuggestedCategoryName = context.CategoryNamesById[categoryId];
        dto.SuggestedCategoryId = categoryId;
        dto.IsSuggestion = true;
        dto.Source = source;
    }

    /// <summary>Linhas que continuam sem categoria e sem sugestão após a cadeia determinística.</summary>
    public static List<AiTransactionResponseDto> Unresolved(IEnumerable<AiTransactionResponseDto> transactions) =>
        transactions
            .Where(t => t.CategoryId is null && string.IsNullOrWhiteSpace(t.SuggestedCategoryName))
            .ToList();
}
