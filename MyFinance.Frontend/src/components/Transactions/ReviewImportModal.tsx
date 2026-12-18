// src/components/Transactions/ReviewImportModal.tsx
import React, { useState, useEffect } from 'react';
import type {
    BatchLineError,
    CategorySource,
    SaveBatchTransactionRequestDto,
    StatementImportResultDto,
} from '../../types/AiIntegration';
import type { CategoryResponseDto } from '../../types/CategoryResponseDto';
import { Modal } from '../Shared/ui/Modal';
import { CategoryCombobox, type CategoryChoice } from '../Categories/CategoryCombobox';
import './ReviewImportModal.css';

interface ReviewImportModalProps {
    isOpen: boolean;
    onClose: () => void;
    importResult: StatementImportResultDto;
    categories: CategoryResponseDto[];
    /** Devolve os erros por linha do lote; lista vazia significa que salvou. */
    onConfirm: (finalTransactions: SaveBatchTransactionRequestDto[]) => Promise<BatchLineError[]>;
}

/**
 * De onde veio a categoria da linha. 'Manual' é o usuário escolhendo na própria linha;
 * 'Propagated' é a categoria copiada de outra linha igual — por isso pode ser
 * sobrescrita por uma escolha posterior, ao contrário de 'Manual'.
 */
type RowOrigin = CategorySource | 'Manual' | 'Propagated';

/**
 * Situação exibida na coluna Status. 'defined' cobre a categoria que o usuário escolheu
 * (ou que o próprio arquivo informou): já está resolvida, mas não veio do histórico.
 */
type RowStatus = 'duplicate' | 'undefined' | 'suggested' | 'history' | 'defined';
type RowFilter = 'all' | 'defined' | 'pending';

interface EditableTransaction extends SaveBatchTransactionRequestDto {
    // Só as linhas marcadas vão para o lote. Duplicatas chegam desmarcadas.
    selected: boolean;
    isDuplicate: boolean;
    sourceFileName: string | null;
    descriptionKey: string;
    origin: RowOrigin;
    // A categoria da linha ainda é um palpite que o usuário não confirmou.
    suggested: boolean;
}

interface PropagationNotice {
    count: number;
    // Estado anterior das linhas alteradas, para o "desfazer".
    previous: Array<[number, EditableTransaction]>;
}

/** Dica (title) da sugestão, para quem quiser saber de onde ela veio. */
const SUGGESTION_HINTS: Partial<Record<RowOrigin, string>> = {
    Merchant: 'Mesmo comerciante de lançamentos anteriores',
    Similar: 'Descrição parecida com lançamentos anteriores',
    Keyword: 'Comerciante conhecido',
    File: 'Categoria informada pelo extrato',
    Ai: 'Palpite da IA',
};

// Quando a descrição já traz "(Parcela 2 de 6)", repetir a informação abaixo só polui a linha.
const MARCADOR_DE_PARCELA = /parcela\s+\d+\s+de\s+\d+/i;

const hasCategory = (tx: EditableTransaction) =>
    tx.isNewCategory ? !!tx.newCategoryName?.trim() : !!tx.categoryId;

const statusOf = (tx: EditableTransaction): RowStatus => {
    if (tx.isDuplicate) return 'duplicate';
    if (!hasCategory(tx)) return 'undefined';
    if (tx.suggested) return 'suggested';
    return tx.origin === 'Rule' || tx.origin === 'History' ? 'history' : 'defined';
};

/** "Definidos" são os já resolvidos; "Pendentes" é tudo o que ainda pede atenção. */
const matchesFilter = (status: RowStatus, filter: RowFilter) =>
    filter === 'all'
    || (filter === 'defined' ? status === 'history' || status === 'defined' : status !== 'history' && status !== 'defined');

const fieldsFromChoice = (choice: CategoryChoice) =>
    choice.categoryId
        ? { categoryId: choice.categoryId, isNewCategory: false, newCategoryName: null }
        : { categoryId: null, isNewCategory: true, newCategoryName: choice.newCategoryName };

export const ReviewImportModal: React.FC<ReviewImportModalProps> = ({
    isOpen,
    onClose,
    importResult,
    categories,
    onConfirm
}) => {
    const [editableTransactions, setEditableTransactions] = useState<EditableTransaction[]>([]);
    // Erro que o servidor apontou, por posição na tabela desta tela.
    const [errosPorLinha, setErrosPorLinha] = useState<Record<number, string>>({});
    const [salvando, setSalvando] = useState(false);
    const [filtro, setFiltro] = useState<RowFilter>('all');
    const [propagacao, setPropagacao] = useState<PropagationNotice | null>(null);
    const aiTransactions = importResult.transactions;

    const selecionadas = editableTransactions.filter(tx => tx.selected);
    // Sem categoria entre o que vai ser salvo — linha desmarcada sem categoria não impede nada.
    const semCategoria = selecionadas.filter(tx => !hasCategory(tx)).length;
    const sugeridas = selecionadas.filter(tx => statusOf(tx) === 'suggested').length;
    const definidos = editableTransactions.filter(tx => matchesFilter(statusOf(tx), 'defined')).length;
    const pendentes = editableTransactions.length - definidos;
    const todasSelecionadas = editableTransactions.length > 0
        && selecionadas.length === editableTransactions.length;
    // Com um arquivo só, a tela fica exatamente como sempre foi — o resumo por
    // arquivo e o nome de origem em cada linha só aparecem quando fazem diferença.
    const multiplosArquivos = importResult.files.length > 1;

    useEffect(() => {
        if (aiTransactions && aiTransactions.length > 0) {
            const initialData: EditableTransaction[] = aiTransactions.map(tx => {
                // Sugestão de categoria que o usuário já tem vira escolha pré-selecionada;
                // só um nome inédito precisa ser criado ao salvar.
                const suggestsExisting = tx.isSuggestion && !!tx.suggestedCategoryId;
                const suggestsNew = tx.isSuggestion && !tx.suggestedCategoryId && !!tx.suggestedCategoryName;

                return {
                    date: tx.date,
                    description: tx.description,
                    amount: tx.amount,
                    accountId: tx.accountId,
                    categoryId: tx.categoryId ?? (suggestsExisting ? tx.suggestedCategoryId : null),
                    newCategoryName: suggestsNew ? tx.suggestedCategoryName : null,
                    isNewCategory: suggestsNew,
                    installmentNumber: tx.installmentNumber,
                    installmentTotal: tx.installmentTotal,
                    selected: !tx.isDuplicate,
                    isDuplicate: tx.isDuplicate,
                    sourceFileName: tx.sourceFileName,
                    descriptionKey: tx.descriptionKey,
                    origin: tx.source ?? 'None',
                    suggested: tx.isSuggestion
                };
            });
            setEditableTransactions(initialData);
        }
    }, [aiTransactions]);

    /** Mexer na linha apaga o erro dela: o aviso antigo já não vale mais. */
    const limparErro = (index: number) => {
        setErrosPorLinha(atual => {
            if (!(index in atual)) return atual;
            const resto = { ...atual };
            delete resto[index];
            return resto;
        });
    };

    /**
     * Aplica a escolha à linha e a propaga para as outras com a mesma descrição que
     * ainda não foram decididas (sem categoria, sugeridas ou copiadas de outra) —
     * classificar "UBER *TRIP" uma vez resolve as oito. Linhas que vieram de regra,
     * histórico ou que o usuário escolheu à mão nunca são sobrescritas.
     */
    const handleCategoryChange = (index: number, choice: CategoryChoice) => {
        const alvo = editableTransactions[index];
        const campos = fieldsFromChoice(choice);
        const anteriores: Array<[number, EditableTransaction]> = [];

        const atualizadas = editableTransactions.map((tx, i) => {
            if (i === index)
                return { ...tx, ...campos, origin: 'Manual' as const, suggested: false };

            // Sem chave (vazia ou ausente, se a API for mais antiga) não há como afirmar que
            // duas linhas são iguais — `undefined === undefined` as juntaria todas.
            const mesmaDescricao = !!alvo.descriptionKey && tx.descriptionKey === alvo.descriptionKey;
            const decidida = hasCategory(tx) && !tx.suggested && tx.origin !== 'Propagated';
            if (!mesmaDescricao || tx.origin === 'Manual' || decidida) return tx;

            anteriores.push([i, tx]);
            return { ...tx, ...campos, origin: 'Propagated' as const, suggested: false };
        });

        setEditableTransactions(atualizadas);
        setPropagacao(anteriores.length > 0 ? { count: anteriores.length, previous: anteriores } : null);
        limparErro(index);
    };

    const desfazerPropagacao = () => {
        if (!propagacao) return;
        const porIndice = new Map(propagacao.previous);
        setEditableTransactions(atuais => atuais.map((tx, i) => porIndice.get(i) ?? tx));
        setPropagacao(null);
    };

    const aceitarSugestoes = () => {
        setEditableTransactions(atuais => atuais.map(tx =>
            tx.selected && statusOf(tx) === 'suggested' ? { ...tx, suggested: false } : tx));
        setPropagacao(null);
    };

    const handleSelectionChange = (index: number, selected: boolean) => {
        setEditableTransactions(atuais => atuais.map((tx, i) => i === index ? { ...tx, selected } : tx));
        limparErro(index);
    };

    const handleSelectAll = (selected: boolean) => {
        setEditableTransactions(editableTransactions.map(tx => ({ ...tx, selected })));
    };

    const canSubmit = !salvando && selecionadas.length > 0 && semCategoria === 0;

    const handleConfirm = async () => {
        // O índice que o servidor devolve é da lista ENVIADA — só as marcadas.
        // Sem guardar esta correspondência, o erro apareceria na linha errada.
        const indicesOriginais: number[] = [];
        const payload: SaveBatchTransactionRequestDto[] = [];

        editableTransactions.forEach((tx, index) => {
            if (!tx.selected) return;

            indicesOriginais.push(index);
            payload.push({
                date: new Date(tx.date).toISOString(),
                description: tx.description,
                amount: tx.amount,
                accountId: tx.accountId,
                categoryId: !tx.isNewCategory ? tx.categoryId : null,
                newCategoryName: tx.isNewCategory ? tx.newCategoryName : null,
                isNewCategory: tx.isNewCategory,
                installmentNumber: tx.installmentNumber,
                installmentTotal: tx.installmentTotal
            });
        });

        setSalvando(true);
        try {
            const erros = await onConfirm(payload);

            const porLinha: Record<number, string> = {};
            erros.forEach(erro => {
                const indiceOriginal = indicesOriginais[erro.index];
                if (indiceOriginal !== undefined) porLinha[indiceOriginal] = erro.message;
            });
            setErrosPorLinha(porLinha);
        } finally {
            setSalvando(false);
        }
    };

    const renderStatus = (tx: EditableTransaction, erro: string | undefined) => {
        if (erro) return <span className="review-erro-linha">⛔ {erro}</span>;

        switch (statusOf(tx)) {
            case 'duplicate':
                return <span className="badge badge-duplicate">🔁 Já importada</span>;
            case 'undefined':
                return <span className="badge badge-pending">⚠️ Indefinido</span>;
            case 'suggested': {
                const dica = [
                    SUGGESTION_HINTS[tx.origin],
                    tx.isNewCategory ? 'a categoria será criada ao salvar' : null
                ].filter(Boolean).join(' — ');
                return <span className="badge badge-new" title={dica || undefined}>💡 Sugestão</span>;
            }
            case 'history':
                return <span className="badge badge-ok">🕘 Histórico</span>;
            default:
                return <span className="badge badge-ok">✅ Definida</span>;
        }
    };

    if (!isOpen) return null;

    const visiveis = editableTransactions
        .map((tx, index) => ({ tx, index }))
        .filter(({ tx }) => matchesFilter(statusOf(tx), filtro));

    return (
        <Modal
            onFechar={onClose}
            titulo={importResult.aiUsed ? '✨ Revisão da importação' : 'Revisão da importação'}
            tamanho="xl"
            corpoRolavel
            className="review-modal-content"
            rodape={
                <>
                    <button onClick={onClose} className="btn-secondary">Cancelar</button>
                    <button
                        onClick={handleConfirm}
                        className="btn-primary"
                        disabled={!canSubmit}
                    >
                        {salvando ? 'Salvando...' : `Confirmar e Salvar (${selecionadas.length})`}
                    </button>
                </>
            }
        >
                    <p className="modal-subtitle">
                        {importResult.parserUsed
                            ? `Arquivo lido por: ${importResult.parserUsed}. `
                            : ''}
                        Revise as categorias antes de salvar. Ao escolher uma categoria, as linhas
                        iguais ainda sem decisão recebem a mesma.
                    </p>

                    {multiplosArquivos && (
                        <ul className="review-arquivos-resumo">
                            {importResult.files.map(arquivo => (
                                <li key={arquivo.fileName}>
                                    {arquivo.success ? '✅' : '⛔'} <strong>{arquivo.fileName}</strong>
                                    {arquivo.success
                                        ? ` — ${arquivo.transactionCount} transaç${arquivo.transactionCount === 1 ? 'ão' : 'ões'}`
                                        : ` — ${arquivo.message ?? 'não foi possível ler'}`}
                                </li>
                            ))}
                        </ul>
                    )}

                    {importResult.aiUnavailable && (
                        <p className="modal-aviso" role="status">
                            ⚠️ O agente de IA está indisponível. As transações foram lidas normalmente e
                            classificadas pelo que você já registrou antes
                            {semCategoria > 0
                                ? `; ${semCategoria} ainda precisa(m) de categoria.`
                                : '.'}
                        </p>
                    )}

                    {!importResult.aiUnavailable && importResult.warnings.map(warning => (
                        <p key={warning} className="modal-aviso" role="status">⚠️ {warning}</p>
                    ))}

                    {importResult.duplicateCount > 0 && (
                        <p className="modal-aviso" role="status">
                            🔁 {importResult.duplicateCount} lançamento(s) já existem nesta conta e vieram
                            desmarcados. Se alguma dessas compras aconteceu de novo, marque a linha para importá-la.
                        </p>
                    )}

                    {/* Fica fora do cabeçalho da tabela de propósito: no celular o
                        `<thead>` vira sr-only, e um "marcar todos" escondido lá
                        dentro sumiria justo onde marcar em lote é mais trabalhoso. */}
                    <div className="review-barra-selecao">
                        <span className="review-contagem">
                            <strong>{selecionadas.length}</strong> de {editableTransactions.length} selecionados
                        </span>
                        <button
                            type="button"
                            className="review-btn-selecionar"
                            onClick={() => handleSelectAll(!todasSelecionadas)}
                        >
                            {todasSelecionadas ? 'Desmarcar todos' : 'Marcar todos'}
                        </button>
                    </div>

                    <div className="review-filtros" role="group" aria-label="Filtrar lançamentos">
                        {([
                            ['all', `Todos (${editableTransactions.length})`],
                            ['defined', `Definidos (${definidos})`],
                            ['pending', `Pendentes (${pendentes})`],
                        ] as Array<[RowFilter, string]>).map(([valor, rotulo]) => (
                            <button
                                key={valor}
                                type="button"
                                className="review-chip"
                                aria-pressed={filtro === valor}
                                onClick={() => setFiltro(valor)}
                            >
                                {rotulo}
                            </button>
                        ))}

                        {sugeridas > 0 && (
                            <button type="button" className="review-btn-selecionar review-btn-aceitar" onClick={aceitarSugestoes}>
                                ✓ Aceitar {sugeridas} sugest{sugeridas === 1 ? 'ão' : 'ões'}
                            </button>
                        )}
                    </div>

                    {propagacao && (
                        <div className="review-propagacao" role="status">
                            <span>
                                Aplicado a mais {propagacao.count} lançamento{propagacao.count === 1 ? '' : 's'} igual
                                {propagacao.count === 1 ? '' : 'is'}.
                            </span>
                            <button type="button" className="review-propagacao-acao" onClick={desfazerPropagacao}>
                                Desfazer
                            </button>
                            <button
                                type="button"
                                className="review-propagacao-acao"
                                onClick={() => setPropagacao(null)}
                                aria-label="Dispensar aviso"
                            >
                                ×
                            </button>
                        </div>
                    )}

                    <div className="table-container">
                        {/* Os `role` explícitos não são redundantes: no celular o CSS
                            troca o `display` de table/tr/td para virar cartões, e isso
                            apaga a semântica implícita de tabela. Sem eles, um leitor
                            de tela perderia a relação entre cada valor e sua coluna. */}
                        <table className="transactions-table" role="table">
                            <thead className="transactions-table-head" role="rowgroup">
                                <tr role="row">
                                    <th role="columnheader" scope="col" className="select-column">Importar</th>
                                    <th role="columnheader" scope="col">Data</th>
                                    <th role="columnheader" scope="col">Descrição</th>
                                    <th role="columnheader" scope="col">Valor</th>
                                    <th role="columnheader" scope="col" className="category-column">Categoria</th>
                                    <th role="columnheader" scope="col" className="status-column">Status</th>
                                </tr>
                            </thead>
                            <tbody role="rowgroup">
                                {visiveis.length === 0 && (
                                    <tr role="row">
                                        <td role="cell" colSpan={6} className="review-vazio">
                                            Nenhum lançamento neste filtro.
                                        </td>
                                    </tr>
                                )}
                                {visiveis.map(({ tx, index }) => {
                                    const erro = errosPorLinha[index];

                                    return (
                                        <tr
                                            key={index}
                                            role="row"
                                            className={[
                                                matchesFilter(statusOf(tx), 'defined') ? 'row-confirmed' : 'row-suggestion',
                                                tx.isDuplicate ? 'row-duplicate' : '',
                                                tx.selected ? '' : 'row-unselected',
                                                erro ? 'row-error' : ''
                                            ].filter(Boolean).join(' ')}
                                        >
                                            <td role="cell" className="select-cell">
                                                {/* O <label> é o alvo de toque: dar padding ao próprio
                                                    checkbox não aumenta a área clicável dele. */}
                                                <label className="select-toque">
                                                    <input
                                                        type="checkbox"
                                                        checked={tx.selected}
                                                        onChange={(e) => handleSelectionChange(index, e.target.checked)}
                                                        aria-label={`Importar ${tx.description}`}
                                                    />
                                                </label>
                                            </td>
                                            <td role="cell" className="date-cell">{new Date(tx.date).toLocaleDateString('pt-BR')}</td>
                                            <td role="cell" className="desc-cell" title={tx.description}>
                                                {tx.description}
                                                {tx.installmentTotal && !MARCADOR_DE_PARCELA.test(tx.description) && (
                                                    <span className="desc-cell-origem">
                                                        Parcela {tx.installmentNumber} de {tx.installmentTotal}
                                                    </span>
                                                )}
                                                {multiplosArquivos && tx.sourceFileName && (
                                                    <span className="desc-cell-origem">{tx.sourceFileName}</span>
                                                )}
                                            </td>
                                            <td role="cell" className={tx.amount >= 0 ? 'amount-cell text-success' : 'amount-cell text-danger'}>
                                                {new Intl.NumberFormat('pt-BR', { style: 'currency', currency: 'BRL' }).format(tx.amount)}
                                            </td>
                                            <td role="cell" className="category-cell">
                                                <CategoryCombobox
                                                    categories={categories}
                                                    value={{ categoryId: tx.categoryId, newCategoryName: tx.newCategoryName }}
                                                    onChange={choice => handleCategoryChange(index, choice)}
                                                    ariaLabel={`Categoria de ${tx.description}`}
                                                />
                                            </td>
                                            <td role="cell" className="status-cell">
                                                {renderStatus(tx, erro)}
                                            </td>
                                        </tr>
                                    );
                                })}
                            </tbody>
                        </table>
                    </div>
        </Modal>
    );
};
