using System.Text.Json.Serialization;

namespace MyFinance.Application.Dtos.StatementImport;

/// <summary>
/// De onde veio a categoria (ou a sugestão) de uma linha do extrato. A tela de
/// revisão usa isto para dizer ao usuário o quanto confiar — uma regra que ele
/// mesmo confirmou vale mais do que um palpite da IA.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CategorySource
{
    /// <summary>Nenhuma pista: o usuário classifica na revisão.</summary>
    None,

    /// <summary>Regra aprendida de uma classificação que o usuário já confirmou.</summary>
    Rule,

    /// <summary>Histórico de lançamentos com a mesma descrição.</summary>
    History,

    /// <summary>Histórico do mesmo comerciante, ignorando praça e código.</summary>
    Merchant,

    /// <summary>Descrição parecida com lançamentos antigos do usuário.</summary>
    Similar,

    /// <summary>Categoria que veio no próprio arquivo do banco.</summary>
    File,

    /// <summary>Palavra-chave conhecida de um comerciante comum.</summary>
    Keyword,

    /// <summary>Palpite do agente de IA.</summary>
    Ai
}
