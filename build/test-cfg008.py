#!/usr/bin/env python3
"""Prova do CFG-008 (visibilidade por ferramenta) sem interface.

Usa o CLI do próprio executável (ANALISTAHUB_TESTE=1 → pasta de teste):
  --tool-visibility <id> on|off   mesmo serviço do toggle do menu lateral
  --tool-status                   estado único (bolinha): OFF > config incompleta > OK
  --check-tools                   avisos de configuração local

Casos:
  1. desligar mac-vendor → tool-status traz saude=off e motivo "Ferramenta desativada";
  2. a chave fica gravada em config.local.json (hub.tools.desativadas);
  3. desligar mkt-serial → os avisos de configuração local dela somem do --check-tools;
  4. ligar de novo → estado volta a não ser off e a chave sai do config.local.json;
  5. estado final: todas ligadas (a chave some com a lista vazia).

Uso: python build/test-cfg008.py
"""
from __future__ import annotations

import json
import os
import subprocess
import sys

LOCALAPPDATA = os.environ.get("LOCALAPPDATA", os.path.expanduser("~"))
DATA = os.path.join(LOCALAPPDATA, "AnalistaHub-teste")
CONFIG = os.path.join(DATA, "config.local.json")
EXE = os.path.abspath("src/AnalistaHub/bin/Debug/net8.0-windows10.0.19041.0/win-x64/AnalistaHub.exe")
CHAVE = "hub.tools.desativadas"
falhas = 0


def checar(nome: str, ok: bool, detalhe: str = "") -> None:
    global falhas
    if not ok:
        falhas += 1
    print(("OK    " if ok else "FALHA ") + nome + ((" — " + detalhe) if detalhe else ""))


def rodar(*args: str) -> str:
    env = dict(os.environ, ANALISTAHUB_TESTE="1")
    p = subprocess.run([EXE, *args], capture_output=True, env=env, timeout=180)
    return (p.stdout or b"").decode("utf-8", "replace") + (p.stderr or b"").decode("utf-8", "replace")


def json_de(texto: str):
    i = texto.find("{")
    return json.loads(texto[i:]) if i >= 0 else {}


def status() -> dict:
    d = json_de(rodar("--tool-status"))
    linhas = d.get("ferramentas") or d.get("tools") or []
    return {t["id"]: t for t in linhas}


def avisos() -> list:
    return json_de(rodar("--check-tools")).get("avisos") or []


def chave() -> str:
    if not os.path.isfile(CONFIG):
        return ""
    return json.load(open(CONFIG, encoding="utf-8")).get(CHAVE, "")


def main() -> int:
    if not os.path.isfile(EXE):
        print("exe não encontrado: " + EXE)
        return 2

    for t in ("mkt-serial", "mac-vendor", "consulta-sse"):
        rodar("--tool-visibility", t, "on")

    # 1 — desligar
    rodar("--tool-visibility", "mac-vendor", "off")
    st = status()
    checar("OFF: estado da ferramenta vira 'off'", st.get("mac-vendor", {}).get("saude") == "off",
           str(st.get("mac-vendor", {}).get("saude")))
    checar("OFF: motivo escrito", "desativada" in str(st.get("mac-vendor", {}).get("motivo", "")).lower(),
           str(st.get("mac-vendor", {}).get("motivo")))

    # 2 — persistência
    checar("OFF: grava hub.tools.desativadas em config.local.json", "mac-vendor" in chave(), chave())

    # 3 — avisos de config local não são cobrados
    antes = avisos()
    rodar("--tool-visibility", "mkt-serial", "off")
    depois = avisos()
    chaves_mkt = [a for a in depois if "mkt-serial" in a]
    checar("OFF: chave de config da ferramenta desligada não é cobrada", not chaves_mkt,
           f"avisos mkt-serial={len(chaves_mkt)} (antes {len([a for a in antes if 'mkt-serial' in a])})")

    # 4 — ligar de volta
    rodar("--tool-visibility", "mac-vendor", "on")
    rodar("--tool-visibility", "mkt-serial", "on")
    st = status()
    checar("ON: estado deixa de ser 'off'", st.get("mac-vendor", {}).get("saude") != "off",
           str(st.get("mac-vendor", {}).get("saude")))

    # 5 — lista vazia remove a chave
    checar("ON: chave sai do config.local.json", chave() == "", repr(chave()))

    print()
    print("todos os casos passaram" if falhas == 0 else f"{falhas} caso(s) falharam")
    return 0 if falhas == 0 else 1


if __name__ == "__main__":
    sys.exit(main())
