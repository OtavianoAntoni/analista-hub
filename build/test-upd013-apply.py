#!/usr/bin/env python3
"""Prova do UPD-013 — o script de troca de pasta não destrói uma instalação em uso.

Incidente de 16/12/2026 (2.5.1-beta -> 2.5.3): o app saiu, uma segunda instância ressuscitou no
meio (atalho/bandeja/vigia), o `move` da pasta falhou, o script caía num robocopy SRC->DST por cima
da pasta viva, e o robocopy parou no meio (Acesso negado) — a instalação ficou com metade de cada
versão e todo start dava XamlParseException. O rollback também falhou pelo mesmo motivo.

Agora: (1) o app grava `aplicando.lock` e não relança/abre durante a troca; (2) o script só toca na
pasta se o rename atômico de DST passar — pasta em uso = espera e, persistindo, ABORTA intacta.

Este teste usa o script REAL gerado pelo app (`--update-script`), com os caminhos trocados para um
sandbox e o `start` do app novo substituído por um comentário (o sandbox não abre interface).

Casos:
  1. invariantes do script: sem robocopy/copyway, lock apagado antes de abrir o app novo,
     aborto limpo (exit 4) quando a pasta não renomeia;
  2. pasta travada (arquivo aberto dentro do destino) -> exit 4, log "pasta em uso", destino
     INTACTO (antigo presente, novo ausente), sem .old e sem lock;
  3. pasta livre -> exit 0, troca feita (novo presente, antigo só no backup que é removido),
     .old/apronte/upd removidos, lock removido.

Uso: python build/test-upd013-apply.py [--exe <AnalistaHub.exe>]
"""
from __future__ import annotations

import argparse
import os
import shutil
import subprocess
import sys
import tempfile
import time

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DEFAULT_EXE = os.path.join(REPO, "src", "AnalistaHub", "bin", "Debug",
                           "net8.0-windows10.0.19041.0", "win-x64", "AnalistaHub.exe")
falhas = 0


def ok(cond: bool, msg: str, extra: str = "") -> None:
    global falhas
    if cond:
        print(f"OK    {msg}" + (f" — {extra}" if extra else ""))
    else:
        falhas += 1
        print(f"FALHA {msg}" + (f" — {extra}" if extra else ""))


def gerar_script(exe: str, payload: str, install: str) -> str:
    env = dict(os.environ, ANALISTAHUB_TESTE="1")
    r = subprocess.run([exe, "--update-script", payload, install], capture_output=True, text=True,
                       encoding="utf-8", errors="replace", env=env)
    if r.returncode != 0 or "@echo off" not in r.stdout:
        raise SystemExit("--update-script falhou: " + (r.stdout + r.stderr)[:400])
    return r.stdout.replace("\r\n", "\n")


def preparar(base: str, nome: str, caminho_exe: str) -> str:
    raiz = os.path.join(base, nome)
    upd = os.path.join(raiz, "upd")
    payload = os.path.join(upd, "payload")
    dest = os.path.join(raiz, "AnalistaHub")
    os.makedirs(payload)
    os.makedirs(dest)
    open(os.path.join(dest, "antigo.txt"), "w").write("antigo")
    open(os.path.join(payload, "novo.txt"), "w").write("novo")
    open(os.path.join(payload, "AnalistaHub.exe"), "w").write("fixture")
    open(os.path.join(dest, "AnalistaHub.exe"), "w").write("fixture-antiga")

    s = gerar_script(caminho_exe, payload, dest)
    trocas = {
        "SRC": payload, "DST": dest, "EXE": os.path.join(dest, "AnalistaHub.exe"),
        "LOG": os.path.join(raiz, "apply.log"), "UPD": upd, "LOCK": os.path.join(raiz, "aplicando.lock"),
    }
    linhas = []
    for linha in s.split("\n"):
        for var, val in trocas.items():
            if linha.startswith(f'set "{var}='):
                linha = f'set "{var}={val}"'
        if linha.startswith('set "PID='):
            linha = 'set "PID=999999"'            # PID inexistente: pula a espera do agendador
        if linha.startswith('start "" /d "%DST%" "%EXE%"'):
            linha = "rem [sandbox] o app novo nao e aberto aqui"
        if linha.startswith("if %N% GEQ 60 goto busy"):
            linha = "if %N% GEQ 3 goto busy"      # 3 tentativas (~4 s) em vez de 60
        linhas.append(linha)
    script = os.path.join(raiz, "apply-sandbox.cmd")
    with open(script, "w", encoding="ascii", newline="\r\n") as f:
        f.write("\n".join(linhas))
    return script


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--exe", default=DEFAULT_EXE)
    args = ap.parse_args()
    exe = os.path.abspath(args.exe)
    if not os.path.exists(exe):
        print("exe nao encontrado: " + exe)
        return 2

    base = tempfile.mkdtemp(prefix="hub-upd013-")
    try:
        # ---- caso 1: invariantes do texto gerado
        bruto = gerar_script(exe, os.path.join(base, "x", "payload"), os.path.join(base, "x", "AnalistaHub"))
        ok("copyway" not in bruto and "ROBOCOPY" not in bruto.upper(),
           "script nao tem mais o robocopy por cima da pasta viva")
        ok(":trymove" in bruto and "goto busy" in bruto, "script espera o rename (portao) e tem aborto")
        i_lock = bruto.find('del /q "%LOCK%"')
        i_start = bruto.find('start "" /d')
        ok(i_lock > 0 and i_start > i_lock, "lock e apagado ANTES de abrir o app novo")
        ok(bruto.count('del /q "%LOCK%"') >= 4 and 'exit /b 4' in bruto,
           "lock apagado em todos os caminhos (ok, rollback, falha, aborto)")

        # ---- caso 2: pasta travada (arquivo aberto dentro do destino)
        s2 = preparar(base, "travada", exe)
        raiz2 = os.path.dirname(s2)
        dest2 = os.path.join(raiz2, "AnalistaHub")
        trava = open(os.path.join(dest2, "antigo.txt"), "rb")
        r = subprocess.run(["cmd.exe", "/c", s2], capture_output=True, text=True, timeout=180)
        log2 = open(os.path.join(raiz2, "apply.log"), encoding="utf-8", errors="replace").read()
        ok(r.returncode == 4, "pasta travada: exit 4 (abortou)", f"exit={r.returncode}")
        ok("pasta em uso" in log2, "pasta travada: log registra o aborto")
        ok(os.path.exists(os.path.join(dest2, "antigo.txt")) and not os.path.exists(os.path.join(dest2, "novo.txt")),
           "pasta travada: destino INTACTO (antigo sim, novo nao)")
        ok(not os.path.exists(dest2 + ".old"), "pasta travada: sem pasta .old sobrando")
        ok(not os.path.exists(os.path.join(raiz2, "aplicando.lock")), "pasta travada: lock removido")
        trava.close()

        # ---- caso 3: pasta livre
        s3 = preparar(base, "livre", exe)
        raiz3 = os.path.dirname(s3)
        dest3 = os.path.join(raiz3, "AnalistaHub")
        r = subprocess.run(["cmd.exe", "/c", s3], capture_output=True, text=True, timeout=180)
        log3 = open(os.path.join(raiz3, "apply.log"), encoding="utf-8", errors="replace").read()
        ok(r.returncode == 0, "pasta livre: exit 0", f"exit={r.returncode}")
        ok("atualizacao concluida" in log3, "pasta livre: log registra a conclusao")
        ok(os.path.exists(os.path.join(dest3, "novo.txt")) and not os.path.exists(os.path.join(dest3, "antigo.txt")),
           "pasta livre: destino virou a versao nova")
        ok(not os.path.exists(dest3 + ".old"), "pasta livre: backup .old removido no sucesso")
        ok(not os.path.exists(os.path.join(raiz3, "upd")), "pasta livre: pasta do pacote removida")
        ok(not os.path.exists(os.path.join(raiz3, "aplicando.lock")), "pasta livre: lock removido")

        print()
        print("todos os casos passaram" if falhas == 0 else f"{falhas} caso(s) falharam")
        return 0 if falhas == 0 else 1
    finally:
        time.sleep(0.5)
        shutil.rmtree(base, ignore_errors=True)


if __name__ == "__main__":
    sys.exit(main())
