#!/usr/bin/env python3
"""Prova do UPD-006 na build 2.4.3 (backport seletivo do 2.5.1-beta).

Roda o fluxo de atualizacao INTEIRO, sem interface, contra um canal em pasta
(ANALISTAHUB_UPDATE_FEED aponta para o latest.json), na pasta de dados de teste
(ANALISTAHUB_TESTE=1). Nada da instalacao do analista e tocado.

Casos:
  1. AutoInstallUpdate ligado (padrao)  -> estagios passam por verifying e a instalacao
     automatica e disparada; rodando de pasta de build ela e recusada com motivo
     (Failed com mensagem/versao/canal preservados — nunca preso em 100%).
  2. AutoInstallUpdate desligado        -> para em "ready" e NAO instala.

Uso: python build/test-update-flow.py [--exe <caminho do AnalistaHub.exe>]
"""
from __future__ import annotations

import argparse
import hashlib
import json
import os
import shutil
import subprocess
import sys
import zipfile

LOCALAPPDATA = os.environ.get("LOCALAPPDATA", os.path.expanduser("~"))
DATA_DIR = os.path.join(LOCALAPPDATA, "AnalistaHub-teste")
SETTINGS = os.path.join(DATA_DIR, "settings.json")
WORK = os.path.join(LOCALAPPDATA, "Temp", "hub-canal-teste")

falhas = 0


def checar(nome: str, ok: bool, detalhe: str = "") -> None:
    global falhas
    if not ok:
        falhas += 1
    print(("OK    " if ok else "FALHA ") + nome + ((" — " + detalhe) if detalhe else ""))


def rodar(exe: str, *args: str, env_extra: dict | None = None):
    env = dict(os.environ)
    env["ANALISTAHUB_TESTE"] = "1"
    env["ANALISTAHUB_UPDATE_FEED"] = os.path.join(WORK, "latest.json")
    if env_extra:
        env.update(env_extra)
    p = subprocess.run([exe, *args], capture_output=True, text=True, encoding="utf-8",
                       errors="replace", env=env, timeout=300)
    texto = (p.stdout or "") + (p.stderr or "")
    try:
        inicio = texto.index("{")
        dados = json.loads(texto[inicio:])
    except Exception:
        dados = {}
    return p.returncode, dados, texto


def preparar_canal(exe: str) -> str:
    if os.path.isdir(WORK):
        shutil.rmtree(WORK, ignore_errors=True)
    os.makedirs(WORK, exist_ok=True)

    zip_path = os.path.join(WORK, "pacote.zip")
    with zipfile.ZipFile(zip_path, "w", zipfile.ZIP_DEFLATED) as z:
        z.write(exe, "AnalistaHub.exe")
    sha = hashlib.sha256(open(zip_path, "rb").read()).hexdigest()

    latest = {
        "schema": 1,
        "version": "9.9.9",
        "publishedAt": "2026-12-08T00:00:00Z",
        "notes": "pacote de teste do build/test-update-flow.py",
        "assets": {
            "win-x64": {
                "url": zip_path.replace("\\", "/"),
                "sha256": sha,
                "size": os.path.getsize(zip_path),
            }
        },
    }
    with open(os.path.join(WORK, "latest.json"), "w", encoding="utf-8") as f:
        json.dump(latest, f, ensure_ascii=False, indent=2)
    return sha


def ajustar_auto_install(ligado: bool) -> None:
    dados = {}
    if os.path.isfile(SETTINGS):
        try:
            dados = json.load(open(SETTINGS, encoding="utf-8-sig"))
        except Exception:
            dados = {}
    dados["AutoInstallUpdate"] = ligado
    os.makedirs(DATA_DIR, exist_ok=True)
    json.dump(dados, open(SETTINGS, "w", encoding="utf-8"), ensure_ascii=False, indent=2)


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--exe", default="src/AnalistaHub/bin/Debug/net8.0-windows10.0.19041.0/win-x64/AnalistaHub.exe")
    args = ap.parse_args()
    exe = os.path.abspath(args.exe)
    if not os.path.isfile(exe):
        print("exe nao encontrado: " + exe)
        return 2

    preparar_canal(exe)

    # ---------------------------------------------------------------- 1. ligado
    ajustar_auto_install(True)
    codigo, dados, texto = rodar(exe, "--update-flow")
    estagios = dados.get("estagios") or []
    print("estagios (auto=ligado): " + " -> ".join(estagios))

    checar("passou por downloading", "downloading" in estagios, str(estagios))
    checar("passou por verifying (etapa nova do UPD-006)", "verifying" in estagios, str(estagios))
    checar("chegou a ready", "ready" in estagios, str(estagios))
    checar("a instalacao automatica foi disparada", "installing" in estagios, str(estagios))
    checar("de pasta de build a instalacao vira failed com motivo",
          dados.get("estagio") == "failed" and bool(dados.get("mensagem")),
          str(dados.get("estagio")) + " · " + str(dados.get("mensagem"))[:160])
    checar("falha preserva versao (nao fica preso em 100%)",
          bool(dados.get("versao")), str(dados.get("versao")))

    # ---------------------------------------------------------------- 2. desligado
    ajustar_auto_install(False)
    codigo, dados2, _ = rodar(exe, "--update-flow")
    estagios2 = dados2.get("estagios") or []
    print("estagios (auto=desligado): " + " -> ".join(estagios2))
    checar("com o interruptor desligado para em ready", dados2.get("estagio") == "ready",
          str(dados2.get("estagio")))
    checar("com o interruptor desligado NAO instala", "installing" not in estagios2, str(estagios2))
    ajustar_auto_install(True)

    # ---------------------------------------------------------------- 3. log
    log = os.path.join(DATA_DIR, "hub.log")
    linhas = ""
    if os.path.isfile(log):
        linhas = open(log, encoding="utf-8-sig", errors="replace").read()
    checar("hub.log registra a transicao para verifying", "→ Verifying" in linhas or "-> Verifying" in linhas)
    checar("hub.log registra o disparo da instalacao automatica",
          "disparando instalação automática" in linhas)

    print()
    print("todos os casos passaram" if falhas == 0 else f"{falhas} caso(s) falharam")
    return 0 if falhas == 0 else 1


if __name__ == "__main__":
    sys.exit(main())
