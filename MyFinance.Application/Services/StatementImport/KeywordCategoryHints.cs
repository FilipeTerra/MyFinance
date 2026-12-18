using System.Globalization;
using System.Text;

namespace MyFinance.Application.Services.StatementImport;

/// <summary>
/// Dicionário de comerciantes brasileiros muito comuns, para quem ainda não tem histórico
/// (o "cold start"). Nunca cria categoria: só vale se o usuário <em>já tem</em> uma
/// categoria com um dos nomes candidatos, e sempre como sugestão.
/// </summary>
public static class KeywordCategoryHints
{
    /// <param name="Phrases">Termos (já normalizados) que identificam o comerciante na descrição.</param>
    /// <param name="CategoryNames">Nomes de categoria que o usuário poderia ter, do mais ao menos específico.</param>
    private sealed record Hint(string[] Phrases, string[] CategoryNames);

    // A ordem importa: a primeira dica que casa vence. "UBER EATS" precisa vir antes de "UBER".
    private static readonly Hint[] Hints =
    {
        new(new[] { "IFOOD", "IFD", "RAPPI", "UBER EATS", "ZE DELIVERY", "AIQFOME" },
            new[] { "Delivery", "Alimentação", "Restaurante", "Restaurantes", "Comida", "Lanches" }),

        new(new[] { "UBER", "UBERRIDES", "99POP", "99 TAXI", "99 APP", "CABIFY", "SEM PARAR", "CONECTCAR" },
            new[] { "Transporte", "Transportes", "Uber", "Mobilidade", "Locomoção" }),

        new(new[] { "POSTO", "SHELL", "IPIRANGA", "PETROBRAS" },
            new[] { "Combustível", "Combustivel", "Gasolina", "Carro", "Veículo", "Automóvel", "Transporte" }),

        new(new[] { "DROGASIL", "DROGA RAIA", "RAIA", "PAGUE MENOS", "DROGARIA", "FARMACIA", "PACHECO", "ULTRAFARMA", "PANVEL" },
            new[] { "Farmácia", "Saúde", "Medicamentos", "Remédios" }),

        new(new[] { "NETFLIX", "SPOTIFY", "DISNEY", "HBO MAX", "PRIME VIDEO", "AMAZON PRIME", "YOUTUBE", "DEEZER", "GLOBOPLAY", "PARAMOUNT" },
            new[] { "Assinaturas", "Streaming", "Entretenimento", "Lazer" }),

        new(new[] { "SUPERMERCADO", "MERCADO", "ASSAI", "ATACADAO", "PAO DE ACUCAR", "HORTIFRUTI", "SACOLAO" },
            new[] { "Supermercado", "Mercado", "Alimentação", "Compras" }),

        new(new[] { "VIVO", "CLARO", "TIM", "OI FIBRA" },
            new[] { "Telefone", "Telefonia", "Internet", "Contas" }),
    };

    /// <summary>
    /// Devolve o id da categoria que o usuário tem e que combina com o comerciante da
    /// descrição, ou <c>null</c> se nenhuma dica casa ou ele não tem categoria correspondente.
    /// </summary>
    /// <param name="descriptionKey">Descrição já normalizada (<see cref="StatementTextNormalizer.Normalize"/>).</param>
    /// <param name="categoryIdsByName">Categorias do usuário, por nome.</param>
    public static Guid? Resolve(string descriptionKey, IReadOnlyDictionary<string, Guid> categoryIdsByName)
    {
        if (descriptionKey.Length == 0 || categoryIdsByName.Count == 0)
            return null;

        // Casa por palavra inteira: " MERCADO " não pode casar dentro de "MERCADOLIVRE".
        var padded = $" {descriptionKey} ";

        var folded = categoryIdsByName
            .GroupBy(c => Fold(c.Key))
            .ToDictionary(g => g.Key, g => g.First().Value);

        foreach (var hint in Hints)
        {
            if (!hint.Phrases.Any(phrase => padded.Contains($" {phrase} ", StringComparison.Ordinal)))
                continue;

            // Dica que casou mas sem categoria correspondente: segue para as próximas,
            // que podem ter outro comerciante na mesma descrição.
            foreach (var name in hint.CategoryNames)
            {
                if (folded.TryGetValue(Fold(name), out var categoryId))
                    return categoryId;
            }
        }

        return null;
    }

    private static string Fold(string text)
    {
        var decomposed = text.Trim().Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);

        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                builder.Append(char.ToLowerInvariant(c));
        }

        return builder.ToString();
    }
}
