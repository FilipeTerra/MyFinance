import { useEffect, useId, useLayoutEffect, useMemo, useRef, useState } from 'react';
import type { CategoryResponseDto } from '../../types/CategoryResponseDto';
import './CategoryCombobox.css';

/** Escolha do usuário: uma categoria que já existe, ou o nome de uma nova. */
export interface CategoryChoice {
    categoryId: string | null;
    newCategoryName: string | null;
}

interface CategoryComboboxProps {
    categories: CategoryResponseDto[];
    value: CategoryChoice;
    onChange: (choice: CategoryChoice) => void;
    ariaLabel: string;
}

type Option =
    | { kind: 'existing'; id: string; label: string }
    | { kind: 'create'; label: string };

/** Compara sem acento nem caixa: "saude" encontra "Saúde". */
function fold(text: string): string {
    return text.normalize('NFD').replace(/[̀-ͯ]/g, '').toLowerCase().trim();
}

/**
 * Campo de categoria com busca por digitação. Substitui o `<select>` nativo +
 * "Criar nova categoria..." + campo de texto extra: digitar filtra a lista e,
 * quando o nome não existe, a última opção cria a categoria — um passo em vez de três.
 *
 * A lista usa `position: fixed` porque a tabela da revisão rola e cortaria
 * uma lista absoluta; por isso ela se fecha ao rolar ou redimensionar.
 */
export function CategoryCombobox({ categories, value, onChange, ariaLabel }: CategoryComboboxProps) {
    const inputRef = useRef<HTMLInputElement>(null);
    const listboxId = useId();

    const [open, setOpen] = useState(false);
    const [query, setQuery] = useState('');
    // Só filtra depois que o usuário digita: ao focar, a lista completa aparece.
    const [touched, setTouched] = useState(false);
    const [active, setActive] = useState(0);
    const [position, setPosition] = useState<React.CSSProperties>({});

    const selectedLabel = value.categoryId
        ? categories.find(c => c.id === value.categoryId)?.name ?? ''
        : value.newCategoryName ?? '';

    const options = useMemo<Option[]>(() => {
        const needle = touched ? fold(query) : '';
        const existing: Option[] = categories
            .filter(c => needle === '' || fold(c.name).includes(needle))
            .map(c => ({ kind: 'existing', id: c.id, label: c.name }));

        const typed = query.trim();
        const exactMatch = categories.some(c => fold(c.name) === fold(typed));
        if (touched && typed !== '' && !exactMatch)
            existing.push({ kind: 'create', label: typed });

        return existing;
    }, [categories, query, touched]);

    const place = () => {
        const rect = inputRef.current?.getBoundingClientRect();
        if (!rect) return;

        const below = window.innerHeight - rect.bottom;
        const flip = below < 200 && rect.top > below;

        setPosition(flip
            ? { left: rect.left, width: rect.width, bottom: window.innerHeight - rect.top + 4, maxHeight: Math.min(240, rect.top - 12) }
            : { left: rect.left, width: rect.width, top: rect.bottom + 4, maxHeight: Math.min(240, below - 12) });
    };

    useLayoutEffect(() => {
        if (open) place();
    }, [open, options.length]);

    useEffect(() => {
        if (!open) return;

        const close = (event: Event) => {
            // Rolar a própria lista não pode fechá-la.
            if (event.target instanceof Element && event.target.closest('.category-combobox-list')) return;
            setOpen(false);
        };

        window.addEventListener('scroll', close, true);
        window.addEventListener('resize', close);
        return () => {
            window.removeEventListener('scroll', close, true);
            window.removeEventListener('resize', close);
        };
    }, [open]);

    const pick = (option: Option) => {
        onChange(option.kind === 'existing'
            ? { categoryId: option.id, newCategoryName: null }
            : { categoryId: null, newCategoryName: option.label });
        setOpen(false);
        setTouched(false);
    };

    const handleKeyDown = (event: React.KeyboardEvent<HTMLInputElement>) => {
        if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
            event.preventDefault();
            if (!open) {
                setOpen(true);
                return;
            }
            const step = event.key === 'ArrowDown' ? 1 : -1;
            setActive(current => (current + step + options.length) % Math.max(options.length, 1));
        } else if (event.key === 'Enter' && open && options[active]) {
            event.preventDefault();
            pick(options[active]);
        } else if (event.key === 'Escape' && open) {
            event.stopPropagation();
            setOpen(false);
            setTouched(false);
        }
    };

    return (
        <div className="category-combobox">
            <input
                ref={inputRef}
                type="text"
                role="combobox"
                aria-label={ariaLabel}
                aria-expanded={open}
                aria-controls={listboxId}
                aria-autocomplete="list"
                aria-activedescendant={open && options[active] ? `${listboxId}-${active}` : undefined}
                className="category-combobox-input"
                placeholder="Escolha ou digite a categoria"
                autoComplete="off"
                value={open ? query : selectedLabel}
                onFocus={event => {
                    setQuery(selectedLabel);
                    setTouched(false);
                    setActive(0);
                    setOpen(true);
                    event.target.select();
                }}
                onChange={event => {
                    setQuery(event.target.value);
                    setTouched(true);
                    setActive(0);
                    setOpen(true);
                }}
                onKeyDown={handleKeyDown}
                onBlur={() => {
                    setOpen(false);
                    setTouched(false);
                }}
            />

            {open && (
                <ul
                    id={listboxId}
                    role="listbox"
                    className="category-combobox-list"
                    style={position}
                    // Impede o blur do campo ao clicar numa opção.
                    onMouseDown={event => event.preventDefault()}
                >
                    {options.length === 0 && (
                        <li className="category-combobox-vazio" role="presentation">Nenhuma categoria encontrada</li>
                    )}
                    {options.map((option, index) => (
                        <li
                            key={option.kind === 'existing' ? option.id : 'create'}
                            id={`${listboxId}-${index}`}
                            role="option"
                            aria-selected={index === active}
                            className={[
                                'category-combobox-opcao',
                                index === active ? 'category-combobox-opcao--ativa' : '',
                                option.kind === 'create' ? 'category-combobox-opcao--criar' : ''
                            ].filter(Boolean).join(' ')}
                            onMouseEnter={() => setActive(index)}
                            onClick={() => pick(option)}
                        >
                            {option.kind === 'create' ? `➕ Criar "${option.label}"` : option.label}
                        </li>
                    ))}
                </ul>
            )}
        </div>
    );
}
