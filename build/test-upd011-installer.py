#!/usr/bin/env python3
"""Prova do UPD-011 no instalador (build/installer/AnalistaHub.nsi), em silencio.

Caso A (reread): o primeiro GET do latest.json devolve tamanho ERRADO (o do build do CI,
86453998 — o caso de campo) e os seguintes devolvem o manifesto certo. Espera-se que o
instalador releia o manifesto e instale.

Caso B (abort): o manifesto sempre diverge do arquivo publicado. Espera-se abortar com a
mensagem "Download interrompido em X/Y MB" no log e código de saída != 0.

Backup e restauracao: atalhos (Desktop, Menu Iniciar, Inicializar) e a chave HKCU de
desinstalacao do dono sao copiados antes e devolvidos no fim.

Uso: python build/test-upd011-installer.py <setup.exe> [reread|abort]
"""
from __future__ import annotations

import hashlib
import http.server
import json
import os
import shutil
import socketserver
import subprocess
import sys
import threading
import zipfile

TEMP = os.path.join(os.environ.get("LOCALAPPDATA", os.path.expanduser("~")), "Temp")
USER = os.environ.get("USERPROFILE", os.path.expanduser("~"))
INSTALL = os.path.join(TEMP, "ahub-upd011")
WORK = os.path.join(TEMP, "upd011-inst")
LOG = os.path.join(TEMP, "AnalistaHub-Setup.log")
REGKEY = r"HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\AnalistaHub"

ATALHOS = {
    "desktop": os.path.join(USER, "Desktop", "Analista Hub.lnk"),
    "startmenu": os.path.join(USER, "AppData", "Roaming", "Microsoft", "Windows",
                              "Start Menu", "Programs", "Analista Hub", "Analista Hub.lnk"),
    "startup": os.path.join(USER, "AppData", "Roaming", "Microsoft", "Windows",
                            "Start Menu", "Programs", "Startup", "Analista Hub.lnk"),
}

estado = {"get": 0, "manifesto": {}, "zip": b""}


class Handler(http.server.BaseHTTPRequestHandler):
    def log_message(self, *a):
        pass

    def do_GET(self):
        if self.path.startswith("/latest.json"):
            estado["get"] += 1
            usar_ruim = estado["get"] == 1 or estado.get("sempre_ruim")
            corpo = json.dumps(estado["manifesto_ruim" if usar_ruim else "manifesto"],
                               indent=2).encode()
            self.send_response(200)
            self.send_header("Content-Type", "application/json")
            self.send_header("Content-Length", str(len(corpo)))
            self.end_headers()
            self.wfile.write(corpo)
        elif self.path.startswith("/package.zip"):
            dados = estado["zip"]
            rng = self.headers.get("Range")
            if rng and rng.startswith("bytes="):
                de = int(rng[6:].split("-")[0] or 0)
                corpo = dados[de:]
                self.send_response(206)
                self.send_header("Content-Range", f"bytes {de}-{len(dados) - 1}/{len(dados)}")
            else:
                corpo = dados
                self.send_response(200)
            self.send_header("Content-Type", "application/octet-stream")
            self.send_header("Content-Length", str(len(corpo)))
            self.end_headers()
            self.wfile.write(corpo)
        else:
            self.send_response(404)
            self.end_headers()


def backup() -> str:
    pasta = os.path.join(WORK, "backup")
    os.makedirs(pasta, exist_ok=True)
    for nome, caminho in ATALHOS.items():
        if os.path.exists(caminho):
            shutil.copy2(caminho, os.path.join(pasta, nome + ".lnk"))
    subprocess.run(["reg", "export", REGKEY, os.path.join(pasta, "chave.reg"), "/y"],
                   capture_output=True)
    return pasta


def restore(pasta: str) -> None:
    for nome, caminho in ATALHOS.items():
        copia = os.path.join(pasta, nome + ".lnk")
        if os.path.exists(copia):
            os.makedirs(os.path.dirname(caminho), exist_ok=True)
            shutil.copy2(copia, caminho)
        elif os.path.exists(caminho):
            os.remove(caminho)
    chave = os.path.join(pasta, "chave.reg")
    if os.path.exists(chave):
        subprocess.run(["reg", "import", chave], capture_output=True)
    else:
        subprocess.run(["reg", "delete", REGKEY, "/f"], capture_output=True)


def main() -> int:
    setup = os.path.abspath(sys.argv[1])
    caso = sys.argv[2] if len(sys.argv) > 2 else "reread"

    if os.path.isdir(WORK):
        shutil.rmtree(WORK, ignore_errors=True)
    os.makedirs(WORK, exist_ok=True)
    shutil.rmtree(INSTALL, ignore_errors=True)
    if os.path.exists(LOG):
        os.remove(LOG)

    # zip falso: so precisa conter AnalistaHub.exe (o instalador confere a existencia)
    zip_path = os.path.join(WORK, "package.zip")
    falso_exe = os.path.join(os.environ.get("SystemRoot", r"C:\Windows"), "System32", "where.exe")
    with zipfile.ZipFile(zip_path, "w", zipfile.ZIP_DEFLATED) as z:
        z.write(falso_exe, "AnalistaHub.exe")
    dados = open(zip_path, "rb").read()
    estado["zip"] = dados
    sha = hashlib.sha256(dados).hexdigest()
    tamanho = len(dados)

    servidor = socketserver.TCPServer(("127.0.0.1", 8899), Handler)
    servidor.allow_reuse_address = True
    porta = servidor.server_address[1]
    threading.Thread(target=servidor.serve_forever, daemon=True).start()
    url = f"http://127.0.0.1:{porta}"

    estado["manifesto"] = {"schema": 1, "version": "9.9.9", "assets": {"win-x64": {
        "url": url + "/package.zip", "sha256": sha, "size": tamanho}}}
    if caso == "reread":
        # tamanho do build do CI (o do relato de campo) — o arquivo publicado e outro
        estado["manifesto_ruim"] = {"schema": 1, "version": "9.9.9", "assets": {"win-x64": {
            "url": url + "/package.zip", "sha256": sha, "size": tamanho + 601397}}}
    else:
        estado["manifesto_ruim"] = {"schema": 1, "version": "9.9.9", "assets": {"win-x64": {
            "url": url + "/package.zip", "sha256": "0" * 64, "size": tamanho + 601397}}}
        estado["sempre_ruim"] = True

    pasta_backup = backup()
    try:
        p = subprocess.run([setup, "/S", f"/D={INSTALL}"], capture_output=True, text=True,
                           timeout=180)
        saida = p.returncode
        existe = os.path.exists(os.path.join(INSTALL, "AnalistaHub.exe"))
        log = open(LOG, encoding="utf-8", errors="replace").read() if os.path.exists(LOG) else ""
        print(f"caso={caso} setup_exit={saida} instalado={existe} "
              f"manifesto_lido={estado['get']}x zip={tamanho}B")
        for linha in log.splitlines():
            if any(k in linha for k in ("download", "canal:", "SHA-256", "hash", "instalado:",
                                        "tamanho obtido")):
                print("  log|", linha.strip()[:300])
        ok = (existe if caso == "reread" else (not existe and saida != 0))
        print("RESULTADO:", "OK" if ok else "FALHOU")
        return 0 if ok else 1
    finally:
        servidor.shutdown()
        restore(pasta_backup)
        shutil.rmtree(INSTALL, ignore_errors=True)


if __name__ == "__main__":
    raise SystemExit(main())
