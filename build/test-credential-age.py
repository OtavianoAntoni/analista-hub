#!/usr/bin/env python3
"""Prova do AUTH-001 (expiracao de credencial) sem UI e sem tocar nos dados do analista.

Usa a pasta de dados de teste (ANALISTAHUB_TESTE=1) e o diagnostico --tool-status, que le a MESMA
fonte que a bolinha do Inicio e da busca rapida (ToolStatusService + CredentialAge).

Casos:
  1. credencial nova (carimbo agora)            -> sem aviso, 150 dias restantes
  2. carimbo de 140 dias atras                  -> em aviso (<= 21 dias), aviso com o texto completo
  3. carimbo de 152 dias atras                  -> vencida, saude=expired, execucao BLOQUEADA
  4. relogio da maquina atrasado (high-water no futuro) -> NAO devolve dias

Uso: python build/test-credential-age.py [--exe <caminho>]
"""
from __future__ import annotations

import argparse
import json
import os
import subprocess
import sys
from datetime import datetime, timedelta

LOCALAPPDATA = os.environ.get("LOCALAPPDATA", os.path.expanduser("~"))
DATA_DIR = os.path.join(LOCALAPPDATA, "AnalistaHub-teste")
SETTINGS = os.path.join(DATA_DIR, "settings.json")
TOOL = "mkt-serial"

falhas = 0


def checar(nome: str, ok: bool, detalhe: str = "") -> None:
    global falhas
    if not ok:
        falhas += 1
    print(("OK    " if ok else "FALHA ") + nome + ((" — " + detalhe) if detalhe else ""))


def rodar(exe: str, *args: str, stdin: str | None = None):
    env = dict(os.environ)
    env["ANALISTAHUB_TESTE"] = "1"
    p = subprocess.run([exe, *args], capture_output=True, text=True, encoding="utf-8",
                       errors="replace", env=env, input=stdin, timeout=180)
    texto = (p.stdout or "") + (p.stderr or "")
    try:
        dados = json.loads(texto[texto.index("{"):])
    except Exception:
        dados = {}
    return p.returncode, dados, texto


def carimbar(dias_atras: int, high_water_dias: int = 0) -> None:
    dados = {}
    if os.path.isfile(SETTINGS):
        try:
            dados = json.load(open(SETTINGS, encoding="utf-8-sig"))
        except Exception:
            dados = {}
    dados.setdefault("CredentialSavedAt", {})[TOOL] = (
        datetime.now() - timedelta(days=dias_atras)).isoformat()
    dados["ClockHighWaterUtc"] = (datetime.now() + timedelta(days=high_water_dias)).isoformat()
    os.makedirs(DATA_DIR, exist_ok=True)
    json.dump(dados, open(SETTINGS, "w", encoding="utf-8"), ensure_ascii=False, indent=2)


def status(exe: str) -> dict:
    codigo, dados, texto = rodar(exe, "--tool-status", TOOL)
    if not dados.get("ferramentas"):
        print(texto[:400])
        return {}
    return dados["ferramentas"][0]


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--exe", default="src/AnalistaHub/bin/Debug/net8.0-windows10.0.19041.0/win-x64/AnalistaHub.exe")
    args = ap.parse_args()
    exe = os.path.abspath(args.exe)
    if not os.path.isfile(exe):
        print("exe nao encontrado: " + exe)
        return 2

    # credencial de teste (entra pelo STDIN, nunca por argumento de linha de comando)
    codigo, dados, texto = rodar(exe, "--set-cred", TOOL, "user", stdin="teste-credential-age\n")
    checar("credencial de teste gravada", dados.get("ok") is not None, texto.strip()[:200])

    # ---------------------------------------------------------------- 1. nova
    carimbar(0)
    s = status(exe)
    cred = s.get("credencial") or {}
    checar("credor nova: 150 dias restantes", cred.get("dias_restantes") == 150, str(cred.get("dias_restantes")))
    checar("credencial nova: sem aviso", s.get("aviso") is None, str(s.get("aviso")))
    checar("credencial nova: saude local (falta a senha)", s.get("saude") == "local", str(s.get("saude")))

    # ---------------------------------------------------------------- 2. em aviso
    carimbar(140)
    s = status(exe)
    cred = s.get("credencial") or {}
    checar("140 dias: 10 dias restantes", cred.get("dias_restantes") == 10, str(cred.get("dias_restantes")))
    checar("140 dias: em_aviso", cred.get("em_aviso") is True, str(cred))
    aviso = s.get("aviso") or ""
    checar("aviso traz o texto completo combinado",
          "desautenticar" in aviso and "próxima autenticação" in aviso and "10 dias" in aviso,
          aviso[:200])

    # ---------------------------------------------------------------- 3. vencida
    carimbar(152)
    s = status(exe)
    cred = s.get("credencial") or {}
    checar("152 dias: vencida", cred.get("vencida") is True, str(cred))
    checar("credencial vencida tem saude propria", s.get("saude") == "expired", str(s.get("saude")))
    checar("motivo diz que venceu", "vencida" in (s.get("motivo") or "").lower(), str(s.get("motivo")))

    codigo, dados, texto = rodar(exe, "--test", TOOL, "10.0.0.1")
    checar("execucao bloqueada com credencial vencida",
          dados.get("ok") is False and "vencida" in texto.lower(), texto.strip()[:200])

    # ---------------------------------------------------------------- 4. relogio atrasado
    carimbar(140, high_water_dias=15)   # maquina "voltou" 15 dias
    s = status(exe)
    cred = s.get("credencial") or {}
    checar("relogio atrasado NAO devolve dias", cred.get("dias_restantes") == 0,
          "dias_restantes=" + str(cred.get("dias_restantes")))

    # limpa o carimbo para nao deixar credencial de teste vencida na pasta de teste
    carimbar(0)
    print()
    print("todos os casos passaram" if falhas == 0 else f"{falhas} caso(s) falharam")
    return 0 if falhas == 0 else 1


if __name__ == "__main__":
    sys.exit(main())
