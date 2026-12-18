namespace MyFinance.Application.Dtos.StatementImport;

/// <summary>Uma classificação passada do usuário, mostrada à IA como exemplo.</summary>
/// <param name="Description">Descrição antiga, já normalizada.</param>
/// <param name="CategoryName">Categoria que o usuário deu a ela.</param>
public sealed record CategoryExample(string Description, string CategoryName);

/// <summary>
/// Contexto que acompanha o pedido de sugestão de categoria à IA: como <em>este</em> usuário
/// já classificou descrições parecidas. Sem isso a IA só conhece os nomes das categorias e
/// erra as pessoais ("Casa", "Filhos", "Hobby").
/// </summary>
/// <param name="Examples">Por descrição a classificar, as classificações antigas mais parecidas.</param>
/// <param name="Kinds">Por descrição, "entrada" ou "saida" — um PIX recebido não é uma compra.</param>
public sealed record CategorySuggestionHints(
    IReadOnlyDictionary<string, IReadOnlyList<CategoryExample>> Examples,
    IReadOnlyDictionary<string, string> Kinds);
