using MyFinance.Application.Dtos.StatementImport;

namespace MyFinance.Application.Dtos
{
    public class AiTransactionResponseDto
    {
        public DateTime Date { get; set; }
        public string Description { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        public Guid AccountId { get; set; }
        public Guid? CategoryId { get; set; } // Nulo se for sugestão
        public string? SuggestedCategoryName { get; set; }
        public bool IsSuggestion { get; set; }

        /// <summary>
        /// Id da categoria sugerida quando ela já existe para o usuário. Permite à tela
        /// pré-selecionar a categoria em vez de tratá-la como "nova" — só é nulo quando
        /// a sugestão é um nome que o usuário ainda não tem.
        /// </summary>
        public Guid? SuggestedCategoryId { get; set; }

        /// <summary>De onde veio a categoria ou a sugestão desta linha.</summary>
        public CategorySource Source { get; set; } = CategorySource.None;

        /// <summary>
        /// Descrição normalizada (a mesma chave das regras aprendidas). Vai para a tela
        /// para que ela agrupe lançamentos equivalentes sem reimplementar a normalização.
        /// </summary>
        public string DescriptionKey { get; set; } = string.Empty;

        /// <summary>
        /// Verdadeiro quando um lançamento igual já existe na conta. A transação
        /// continua na lista: a tela de revisão a mostra desmarcada, e cabe ao
        /// usuário decidir se é reimportação ou uma compra repetida de verdade.
        /// </summary>
        public bool IsDuplicate { get; set; }

        /// <summary>
        /// Arquivo de origem, quando a transação veio de uma importação em lote.
        /// Sempre preenchido — a tela decide se mostra, com base em quantos
        /// arquivos distintos vieram no resultado.
        /// </summary>
        public string? SourceFileName { get; set; }

        /// <summary>Número desta parcela, quando o extrato informou o parcelamento.</summary>
        public int? InstallmentNumber { get; set; }

        /// <summary>Total de parcelas da compra, quando o extrato informou o parcelamento.</summary>
        public int? InstallmentTotal { get; set; }
    }
}