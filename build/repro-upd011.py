#!/usr/bin/env python3
"""Reprodução do UPD-011: o laço de download do instalador (build/installer/AnalistaHub.nsi).

Replica EXATAMENTE o comando do NSIS:

    curl.exe -sS -L -C - --max-time 8 --connect-timeout 15 -o <ZipPath> <Url>

com a mesma condição de parada (break em curl==0 && tamanho>0) e a mesma checagem
final (tamanho != esperado => aborta).

Uso: python build/repro-upd011.py <url> <tamanho_esperado> [<rotulo>]
"""
from __future__ import annotations

import os
import subprocess
import sys
import time

SYSDIR = os.environ.get("SystemRoot", r"C:\Windows") + r"\System32"
CURL = os.path.join(SYSDIR, "curl.exe")
TMP = os.path.join(os.environ.get("LOCALAPPDATA", os.path.expanduser("~")), "Temp")


def tamanho(p: str) -> int:
    try:
        return os.path.getsize(p)
    except OSError:
        return 0


def main() -> int:
    url = sys.argv[1]
    esperado = int(sys.argv[2])
    rotulo = sys.argv[3] if len(sys.argv) > 3 else "repro"
    zip_path = os.path.join(TMP, f"upd011-{rotulo}.zip")
    if os.path.exists(zip_path):
        os.remove(zip_path)

    transit = {0, 28, 33, 56}
    n = 0
    ultimo = 0
    t0 = time.time()
    while True:
        n += 1
        cmd = [CURL, "-sS", "-L", "-C", "-", "--max-time", "8",
               "--connect-timeout", "15", "-o", zip_path, url]
        p = subprocess.run(cmd, capture_output=True, text=True, errors="replace")
        code = p.returncode
        sz = tamanho(zip_path)
        print(f"#{n:03d} curl={code} tamanho={sz} delta={sz - ultimo:+d} "
              f"({sz / 1048576:.1f}/{esperado / 1048576:.1f} MB) "
              f"t={time.time() - t0:.0f}s {p.stderr.strip()[:200]}")
        ultimo = sz

        if code == 0 and sz > 0:
            break
        if code not in transit:
            print(f"ABORTA: curl devolveu {code} (fora dos transitórios 0/28/33/56)")
            break
        if n > 900:
            print("ABORTA: tempo esgotado no download")
            break
        time.sleep(0.12)

    final = tamanho(zip_path)
    print(f"FINAL: obtido={final} esperado={esperado} "
          f"({'OK' if final == esperado else 'DIVERGENTE - instalador aborta'})")
    print(f"arquivo: {zip_path}")
    return 0 if final == esperado else 1


if __name__ == "__main__":
    raise SystemExit(main())
