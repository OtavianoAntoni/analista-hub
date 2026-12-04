#!/usr/bin/env python3
"""Prova do canal de atualização (UPD-004 / UPD-005 / UPD-002) sem tocar na instalação do analista.

Roda o AnalistaHub.exe em modo CLI (--set-channel, --update-channels, --check-update,
--download-update) contra um servidor HTTP local que imita GitHub e GitLab. Usa a pasta de dados
de teste (ANALISTAHUB_TESTE=1 -> %LOCALAPPDATA%\\AnalistaHub-teste), nunca a do dono.

Cobre, um por um, os itens de aceite do patch 2.4.2:
  1. trocar canal grava settings.json E config.local.json (updater.channel)
  2. a busca imediata usa o canal novo; depois de um processo novo (reinício) continua usando
  3. config.local antigo (updater.branch: main) NÃO sequestra mais a escolha da tela
  4. canal propaga para GitHub e GitLab, com fallback quando o primário falha
  5. versão do beta é oferecida; pré-release vale no beta e é recusada no main
  6. canal com versão anterior não rebaixa sozinho (rebaixamento = true, atualizacao = false)
  7. trocar de canal descarta pacote baixado e pendência do canal anterior
  8. 404 traz a URL completa consultada

Uso:
  python build/test-canal-update.py [--exe <caminho do AnalistaHub.exe>]

Saída: uma linha por caso (OK/FALHA) e código de saída 1 se algo falhar.
"""
from __future__ import annotations

import argparse
import hashlib
import http.server
import json
import os
import shutil
import socket
import subprocess
import sys
import tempfile
import threading
import zipfile

RAIZ = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
PADRAO_EXE = os.path.join(
    RAIZ, "src", "AnalistaHub", "bin", "Debug", "net8.0-windows10.0.19041.0", "win-x64", "AnalistaHub.exe"
)

LOCALAPPDATA = os.environ.get("LOCALAPPDATA", os.path.expanduser("~"))
DATA_DIR = os.path.join(LOCALAPPDATA, "AnalistaHub-teste")
SETTINGS = os.path.join(DATA_DIR, "settings.json")
CONFIG_LOCAL = os.path.join(DATA_DIR, "config.local.json")

falhas: list[str] = []


def ok(nome: str, detalhe: str = "") -> None:
    print(f"OK    {nome}" + (f" — {detalhe}" if detalhe else ""))


def falhou(nome: str, detalhe: str) -> None:
    falhas.append(nome)
    print(f"FALHA {nome} — {detalhe}")


def checar(nome: str, condicao: bool, detalhe: str = "") -> bool:
    if condicao:
        ok(nome, detalhe)
    else:
        falhou(nome, detalhe or "condição falsa")
    return condicao


def rodar(exe: str, *args: str, timeout: int = 120) -> tuple[int, dict | list | None, str]:
    env = dict(os.environ)
    env["ANALISTAHUB_TESTE"] = "1"
    for remover in ("ANALISTAHUB_UPDATE_CHANNELS", "ANALISTAHUB_UPDATE_FEED"):
        env.pop(remover, None)

    proc = subprocess.run([exe, *args], capture_output=True, text=True, errors="replace",
                          env=env, timeout=timeout)
    saida = (proc.stdout or "") + (proc.stderr or "")
    dados = None
    ini = saida.find("{")
    ini_l = saida.find("[")
    corte = min([p for p in (ini, ini_l) if p >= 0], default=-1)
    if corte >= 0:
        try:
            dados = json.loads(saida[corte:])
        except Exception:
            dados = None
    return proc.returncode, dados, saida


def ler_json(caminho: str) -> dict:
    try:
        with open(caminho, encoding="utf-8-sig") as fh:
            return json.load(fh)
    except Exception:
        return {}


def preparar_dados() -> None:
    if os.path.isdir(DATA_DIR):
        shutil.rmtree(DATA_DIR, ignore_errors=True)
    os.makedirs(DATA_DIR, exist_ok=True)


class Servidor:
    """Servidor HTTP local servindo uma pasta (imita os caminhos de GitHub e GitLab)."""

    def __init__(self, raiz: str):
        self.raiz = raiz

        class Handler(http.server.SimpleHTTPRequestHandler):
            def __init__(self_, *a, **kw):
                super().__init__(*a, directory=raiz, **kw)

            def log_message(self_, *a):  # silêncio
                pass

        self.httpd = http.server.ThreadingHTTPServer(("127.0.0.1", 0), Handler)
        self.porta = self.httpd.server_address[1]
        self.thread = threading.Thread(target=self.httpd.serve_forever, daemon=True)

    def __enter__(self):
        self.thread.start()
        return self

    def __exit__(self, *exc):
        self.httpd.shutdown()
        self.httpd.server_close()

    def url(self, caminho: str) -> str:
        return f"http://127.0.0.1:{self.porta}/{caminho.lstrip('/')}"


def escrever(caminho: str, conteudo: str) -> None:
    os.makedirs(os.path.dirname(caminho), exist_ok=True)
    with open(caminho, "w", encoding="utf-8") as fh:
        fh.write(conteudo)


def manifesto(versao: str, url_pacote: str, sha: str, tamanho: int) -> str:
    return json.dumps({
        "schema": 1,
        "version": versao,
        "notes": f"teste {versao}",
        "assets": {"win-x64": {"url": url_pacote, "sha256": sha, "size": tamanho}},
    }, indent=2)


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--exe", default=PADRAO_EXE)
    ap.add_argument("--manter", action="store_true", help="não apaga a pasta de teste ao terminar")
    args = ap.parse_args()

    exe = os.path.abspath(args.exe)
    if not os.path.isfile(exe):
        print(f"exe não encontrado: {exe}")
        return 2

    print(f"exe: {exe}")
    print(f"dados de teste: {DATA_DIR}\n")

    codigo, versao_json, saida = rodar(exe, "--version")
    instalada = (versao_json or {}).get("version")
    if not instalada:
        print("não consegui ler --version:", saida[:400])
        return 2
    print(f"versão instalada: {instalada}\n")

    preparar_dados()

    # ---------------------------------------------------------------- 1. troca grava nos dois
    codigo, dados, saida = rodar(exe, "--set-channel", "beta")
    checar("set-channel beta sai com 0", codigo == 0, saida.strip()[:300])

    # 1b. mesma sessão: a resposta do próprio --set-channel já traz as URLs do canal novo
    #     (é o que a tela faz: grava e passa a valer sem reiniciar)
    canais_mesma_sessao = json.dumps((dados or {}).get("canais") or [])
    checar("canal novo vale na mesma sessão, sem reiniciar",
           "/raw/beta/latest.json" in canais_mesma_sessao, canais_mesma_sessao[:300])

    settings = ler_json(SETTINGS)
    config = ler_json(CONFIG_LOCAL)
    checar("settings.json guarda UpdateBranch=beta",
           str(settings.get("UpdateBranch", "")).lower() == "beta", str(settings.get("UpdateBranch")))
    checar("config.local.json guarda updater.channel=beta",
           str(config.get("updater.channel", "")).lower() == "beta", str(config.get("updater.channel")))

    # ---------------------------------------------------------------- 2. persistência (processo novo)
    codigo, dados, saida = rodar(exe, "--update-channels")
    dados = dados or {}
    checar("processo novo mantém canal beta", str(dados.get("canal", "")).lower() == "beta", saida.strip()[:300])
    urls = {c.get("provedor"): c.get("manifesto", "") for c in (dados.get("canais") or [])}
    checar("GitHub consulta o path da branch beta",
           "/raw/beta/latest.json" in urls.get("GitHub", ""), urls.get("GitHub", ""))
    checar("GitLab consulta o path da branch beta (UPD-002)",
           "/-/raw/beta/latest.json" in urls.get("GitLab", ""), urls.get("GitLab", ""))

    # ---------------------------------------------------------------- 3. config.local legado não sequestra
    config["updater.branch"] = "main"
    escrever(CONFIG_LOCAL, json.dumps(config, indent=2))
    codigo, dados, saida = rodar(exe, "--update-channels")
    checar("updater.branch legado não derruba a escolha da tela",
           str((dados or {}).get("canal", "")).lower() == "beta", saida.strip()[:400])

    # ---------------------------------------------------------------- 4..8 rede local
    with tempfile.TemporaryDirectory() as tmp:
        with Servidor(tmp) as srv:
            escrever(CONFIG_LOCAL, json.dumps({
                "updater.channel": "beta",
                "updater.github-repo": srv.url("gh"),
                "updater.gitlab-repo": srv.url("gl"),
            }, indent=2))
            rodar(exe, "--set-channel", "beta")

            # 4a. nenhum manifesto publicado: 404 nas DUAS URLs completas
            codigo, dados, saida = rodar(exe, "--check-update")
            mensagem = (dados or {}).get("erro") or (dados or {}).get("mensagem") or ""
            checar("404 nos dois provedores falha com ok=false", codigo == 1 and not (dados or {}).get("ok"), str(codigo))
            checar("mensagem de 404 traz a URL do GitHub",
                   srv.url("gh/raw/beta/latest.json") in mensagem, mensagem[:400])
            checar("mensagem de 404 traz a URL do GitLab (fallback tentado)",
                   srv.url("gl/-/raw/beta/latest.json") in mensagem, mensagem[:400])

            # 4b. fallback: só o GitLab publica -> resolve por lá, com o canal propagado
            escrever(os.path.join(tmp, "gl", "-", "raw", "beta", "latest.json"),
                     manifesto("99.0.0", srv.url("gl/-/raw/beta/pacote.zip"), "0" * 64, 10))
            codigo, dados, saida = rodar(exe, "--check-update")
            dados = dados or {}
            checar("fallback resolve pelo GitLab quando o GitHub 404a",
                   dados.get("ok") is True and "GitLab" in str(dados.get("canal", "")),
                   f"canal={dados.get('canal')} ok={dados.get('ok')}")
            checar("versão do canal beta é oferecida",
                   bool(dados.get("atualizacao")) and dados.get("ultima") == "99.0.0",
                   f"atualizacao={dados.get('atualizacao')} ultima={dados.get('ultima')}")

            # 5. pré-release: aceita no beta
            escrever(os.path.join(tmp, "gl", "-", "raw", "beta", "latest.json"),
                     manifesto("99.0.0-beta.1", srv.url("gl/-/raw/beta/pacote.zip"), "0" * 64, 10))
            codigo, dados, saida = rodar(exe, "--check-update")
            checar("pré-release é oferecida no canal beta",
                   bool((dados or {}).get("atualizacao")), saida.strip()[:300])

            # 6. downgrade: canal main com versão anterior
            escrever(os.path.join(tmp, "gh", "releases", "latest", "download", "latest.json"),
                     manifesto("0.0.1", srv.url("gh/pacote.zip"), "0" * 64, 10))
            escrever(os.path.join(tmp, "gl", "-", "releases", "permalink", "latest", "downloads", "latest.json"),
                     manifesto("0.0.1", srv.url("gl/pacote.zip"), "0" * 64, 10))
            rodar(exe, "--set-channel", "main")
            codigo, dados, saida = rodar(exe, "--check-update")
            dados = dados or {}
            checar("canal main com versão anterior é marcado como rebaixamento",
                   dados.get("rebaixamento") is True and dados.get("atualizacao") is False,
                   f"rebaixamento={dados.get('rebaixamento')} atualizacao={dados.get('atualizacao')}")

            # 6b. pré-release no main é recusada
            escrever(os.path.join(tmp, "gh", "releases", "latest", "download", "latest.json"),
                     manifesto("99.0.0-beta.1", srv.url("gh/pacote.zip"), "0" * 64, 10))
            escrever(os.path.join(tmp, "gl", "-", "releases", "permalink", "latest", "downloads", "latest.json"),
                     manifesto("99.0.0-beta.1", srv.url("gl/pacote.zip"), "0" * 64, 10))
            codigo, dados, saida = rodar(exe, "--check-update")
            mensagem = (dados or {}).get("erro") or ""
            checar("pré-release é recusada no canal main",
                   codigo == 1 and "pré-release" in mensagem, mensagem[:300])

            # 7. higiene: pacote do canal anterior é descartado na troca
            zip_teste = os.path.join(tmp, "pacote.zip")
            with zipfile.ZipFile(zip_teste, "w") as zf:
                zf.writestr("AnalistaHub.exe", b"conteudo de teste")
            with open(zip_teste, "rb") as fh:
                conteudo = fh.read()
            sha = hashlib.sha256(conteudo).hexdigest()
            tamanho = len(conteudo)

            escrever(os.path.join(tmp, "gh", "releases", "latest", "download", "latest.json"),
                     manifesto("99.0.0", srv.url("gh/pacote.zip"), sha, tamanho))
            escrever(os.path.join(tmp, "gl", "-", "releases", "permalink", "latest", "downloads", "latest.json"),
                     manifesto("99.0.0", srv.url("gl/pacote.zip"), sha, tamanho))
            shutil.copyfile(zip_teste, os.path.join(tmp, "gh", "pacote.zip"))
            shutil.copyfile(zip_teste, os.path.join(tmp, "gl", "pacote.zip"))

            codigo, dados, saida = rodar(exe, "--download-update")
            dados = dados or {}
            checar("download confere SHA-256 e extrai o pacote",
                   codigo == 0 and dados.get("ok") is True, saida.strip()[:400])

            settings_antes = ler_json(SETTINGS)
            pendente_antes = str(settings_antes.get("PendingUpdateVersion", ""))
            update_dir = os.path.join(DATA_DIR, "update")

            codigo, dados, saida = rodar(exe, "--set-channel", "beta")
            settings_depois = ler_json(SETTINGS)
            checar("troca de canal descarta a pendência do canal anterior",
                   str(settings_depois.get("PendingUpdateVersion", "")) == "" and pendente_antes != "",
                   f"antes='{pendente_antes}' depois='{settings_depois.get('PendingUpdateVersion')}'")
            restos = os.listdir(update_dir) if os.path.isdir(update_dir) else []
            checar("troca de canal apaga o pacote baixado", restos == [], str(restos))

    # ---------------------------------------------------------------- 8. canal inválido não é aceito
    codigo, dados, saida = rodar(exe, "--set-channel", "../../etc")
    checar("canal inválido é recusado", codigo == 1, saida.strip()[:200])

    if not args.manter:
        shutil.rmtree(DATA_DIR, ignore_errors=True)

    print()
    if falhas:
        print(f"{len(falhas)} caso(s) falharam: " + ", ".join(falhas))
        return 1
    print("todos os casos passaram")
    return 0


if __name__ == "__main__":
    sys.exit(main())
