#!/usr/bin/env python3
"""Prova do UPD-011 no aplicativo (Services/UpdateService.cs), em silencio.

Servidor HTTP em 127.0.0.1 (loopback e aceito por IsAllowedRemote) com dois cenarios:

  truncado — a primeira resposta anuncia o Content-Length inteiro e corta a conexao em ~40%;
             as seguintes atendem Range. Espera-se: o app retoma, fecha 100% e chega a ready.
  manifesto — o manifesto declara tamanho maior que o arquivo publicado (o caso de campo do
             2.4.3). Espera-se: failed com "Download interrompido em X/Y MB — ...".

Uso: python build/test-upd011-app.py [--exe <AnalistaHub.exe>]
"""
from __future__ import annotations

import argparse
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

LOCALAPPDATA = os.environ.get("LOCALAPPDATA", os.path.expanduser("~"))
DATA_DIR = os.path.join(LOCALAPPDATA, "AnalistaHub-teste")
WORK = os.path.join(LOCALAPPDATA, "Temp", "upd011-app")
PORT = 8898

estado = {"zip": b"", "sha": "", "size": 0, "modo": "", "requisicoes": []}


class Handler(http.server.BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"

    def log_message(self, *a):
        pass

    def do_GET(self):
        if self.path.startswith("/latest.json"):
            corpo = json.dumps({
                "schema": 1, "version": "9.9.9", "publishedAt": "2026-12-15T00:00:00Z",
                "notes": "teste upd-011",
                "assets": {"win-x64": {
                    "url": f"http://127.0.0.1:{PORT}/package.zip",
                    "sha256": estado["sha"],
                    "size": estado["size"] + (601397 if estado["modo"] == "manifesto" else 0)}},
            }, indent=2).encode()
            self.send_response(200)
            self.send_header("Content-Type", "application/json")
            self.send_header("Content-Length", str(len(corpo)))
            self.end_headers()
            self.wfile.write(corpo)
            return

        if not self.path.startswith("/package.zip"):
            self.send_response(404)
            self.send_header("Content-Length", "0")
            self.end_headers()
            return

        dados = estado["zip"]
        faixa = self.headers.get("Range")
        estado["requisicoes"].append(faixa or "sem-range")
        de = 0
        if faixa and faixa.startswith("bytes="):
            de = int(faixa[6:].split("-")[0] or 0)
            self.send_response(206)
            self.send_header("Content-Range", f"bytes {de}-{len(dados) - 1}/{len(dados)}")
        else:
            self.send_response(200)
        self.send_header("Content-Type", "application/octet-stream")
        self.send_header("Content-Length", str(len(dados) - de))
        self.end_headers()

        if estado["modo"] == "truncado" and de == 0:
            # anuncia o tamanho todo e corta a conexao no meio (truncamento de rede)
            self.wfile.write(dados[: max(1, int(len(dados) * 0.4))])
            self.wfile.flush()
            self.close_connection = True
            return
        self.wfile.write(dados[de:])


def rodar(exe: str, feed: str):
    env = dict(os.environ, ANALISTAHUB_TESTE="1", ANALISTAHUB_UPDATE_FEED=feed)
    p = subprocess.run([exe, "--update-flow"], capture_output=True, text=True, encoding="utf-8",
                       errors="replace", env=env, timeout=300)
    texto = (p.stdout or "") + (p.stderr or "")
    try:
        dados = json.loads(texto[texto.index("{"):])
    except Exception:
        dados = {}
    return p.returncode, dados, texto


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--exe", default="src/AnalistaHub/bin/Debug/net8.0-windows10.0.19041.0/win-x64/AnalistaHub.exe")
    args = ap.parse_args()
    exe = os.path.abspath(args.exe)

    shutil.rmtree(WORK, ignore_errors=True)
    os.makedirs(WORK, exist_ok=True)
    zip_path = os.path.join(WORK, "package.zip")
    with zipfile.ZipFile(zip_path, "w", zipfile.ZIP_DEFLATED) as z:
        z.write(exe, "AnalistaHub.exe")
        z.writestr("extra-bytes.bin", os.urandom(300_000))   # corpo grande o bastante pra cortar
    estado["zip"] = open(zip_path, "rb").read()
    estado["sha"] = hashlib.sha256(estado["zip"]).hexdigest()
    estado["size"] = len(estado["zip"])

    feed = os.path.join(WORK, "latest.json")

    def gravar_feed(modo: str) -> None:
        json.dump({
            "schema": 1, "version": "9.9.9", "publishedAt": "2026-12-15T00:00:00Z",
            "notes": "teste upd-011",
            "assets": {"win-x64": {
                "url": f"http://127.0.0.1:{PORT}/package.zip",
                "sha256": estado["sha"],
                "size": estado["size"] + (601397 if modo == "manifesto" else 0)}},
        }, open(feed, "w", encoding="utf-8"), indent=2)

    servidor = socketserver.ThreadingTCPServer(("127.0.0.1", PORT), Handler)
    servidor.allow_reuse_address = True
    servidor.daemon_threads = True
    threading.Thread(target=servidor.serve_forever, daemon=True).start()

    falhas = 0

    def caso(nome: str, modo: str, checa) -> None:
        nonlocal falhas
        estado["modo"] = modo
        estado["requisicoes"].clear()
        gravar_feed(modo)
        shutil.rmtree(os.path.join(DATA_DIR, "update"), ignore_errors=True)
        log = os.path.join(DATA_DIR, "hub.log")
        if os.path.exists(log):
            os.remove(log)
        codigo, dados, texto = rodar(exe, feed)
        ok, detalhe = checa(dados, log)
        print(("OK    " if ok else "FALHA ") + nome + " — " + detalhe)
        if not ok:
            falhas += 1
        print("      requisicoes:", estado["requisicoes"])
        if os.path.exists(log):
            for linha in open(log, encoding="utf-8", errors="replace").read().splitlines():
                if "download" in linha or "download falhou" in linha:
                    print("      log|", linha.strip()[:200])

    def checa_truncado(dados, log):
        linhas = open(log, encoding="utf-8", errors="replace").read() if os.path.exists(log) else ""
        estagios = dados.get("estagios") or []
        completou = f"bytes_no_arquivo={estado['size']} " in linhas
        ok = (completou and any(r.startswith("bytes=") for r in estado["requisicoes"])
              and "download falhou" not in linhas and "verifying" in estagios)
        return ok, f"download_completo={completou} estagios={estagios}"

    def checa_manifesto(dados, log):
        msg = str(dados.get("mensagem") or "")
        estagios = dados.get("estagios") or []
        linhas = open(log, encoding="utf-8", errors="replace").read() if os.path.exists(log) else ""
        ok = (dados.get("estagio") == "failed" and "Download interrompido em" in msg
              and "Content-Length=" in linhas and "Content-Encoding=" in linhas)
        return ok, f"estagio={dados.get('estagio')} mensagem={msg[:160]}"

    caso("truncado: retoma com Range e fecha 100%", "truncado", checa_truncado)
    caso("manifesto divergente: failed com mensagem e log completo", "manifesto", checa_manifesto)

    servidor.shutdown()
    print()
    print("todos os casos passaram" if falhas == 0 else f"{falhas} caso(s) falharam")
    return 0 if falhas == 0 else 1


if __name__ == "__main__":
    sys.exit(main())
