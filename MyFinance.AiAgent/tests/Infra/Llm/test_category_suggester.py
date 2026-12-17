"""
test_category_suggester.py — o sugerente de categorias recebe, opcionalmente, como o
usuário já classificou descrições parecidas (few-shot). O contrato precisa continuar
retrocompatível: sem exemplos, o pedido ao modelo é exatamente o de antes, e a
saída do modelo nunca pode inventar categoria fora da lista do usuário.
"""
import json
from types import SimpleNamespace

import pytest

from src.Infra.Llm import category_suggester
from src.Infra.Llm.category_suggester import CategorySuggester


class FakeLlm:
    """Registra o que foi enviado e devolve uma resposta pronta."""

    def __init__(self, answer: dict):
        self.answer = answer
        self.sent_payloads: list[dict] = []

    def invoke(self, messages):
        self.sent_payloads.append(json.loads(messages[-1].content))
        return SimpleNamespace(content=json.dumps(self.answer))


@pytest.fixture
def make_suggester(monkeypatch):
    def _make(answer: dict) -> tuple[CategorySuggester, FakeLlm]:
        llm = FakeLlm(answer)
        monkeypatch.setattr(category_suggester, "get_chat_llm", lambda *a, **k: llm)
        return CategorySuggester(), llm

    return _make


def test_sem_exemplos_o_pedido_e_o_de_sempre(make_suggester):
    suggester, llm = make_suggester({"sugestoes": {"POSTO X": "Transporte"}})

    result = suggester.suggest(["POSTO X"], ["Transporte"])

    assert result == {"POSTO X": "Transporte"}
    payload = llm.sent_payloads[0]
    assert payload == {"lancamentos": ["POSTO X"], "categorias": ["Transporte"]}


def test_exemplos_e_tipos_vao_no_prompt(make_suggester):
    suggester, llm = make_suggester({"sugestoes": {"ACADEMIA BODY TECH": "Saúde"}})

    suggester.suggest(
        ["ACADEMIA BODY TECH"],
        ["Saúde", "Lazer"],
        examples={"ACADEMIA BODY TECH": [{"description": "BODY TECH FITNESS CLUB", "category": "Saúde"}]},
        kinds={"ACADEMIA BODY TECH": "saida"},
    )

    payload = llm.sent_payloads[0]
    assert payload["exemplos_do_usuario"] == {
        "ACADEMIA BODY TECH": [{"descricao": "BODY TECH FITNESS CLUB", "categoria": "Saúde"}]
    }
    assert payload["tipos"] == {"ACADEMIA BODY TECH": "saida"}


def test_so_o_contexto_do_lote_atual_e_enviado(make_suggester):
    suggester, llm = make_suggester({"sugestoes": {}})
    suggester.batch_size = 1

    suggester.suggest(
        ["A", "B"],
        ["Saúde"],
        examples={
            "A": [{"description": "A ANTIGA", "category": "Saúde"}],
            "B": [{"description": "B ANTIGA", "category": "Saúde"}],
        },
    )

    assert list(llm.sent_payloads[0]["exemplos_do_usuario"]) == ["A"]
    assert list(llm.sent_payloads[1]["exemplos_do_usuario"]) == ["B"]


def test_categoria_inventada_pelo_modelo_e_descartada(make_suggester):
    suggester, _ = make_suggester({"sugestoes": {"ACADEMIA": "Categoria Que Nao Existe"}})

    result = suggester.suggest(
        ["ACADEMIA"], ["Saúde"], examples={"ACADEMIA": [{"description": "X", "category": "Saúde"}]}
    )

    assert result == {}


def test_nome_da_categoria_volta_com_a_grafia_do_usuario(make_suggester):
    suggester, _ = make_suggester({"sugestoes": {"ACADEMIA": "saúde"}})

    assert suggester.suggest(["ACADEMIA"], ["Saúde"]) == {"ACADEMIA": "Saúde"}
