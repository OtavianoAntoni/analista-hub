"""Captura por HWND uma instância de TESTE do Analista Hub, sem roubar foco.

Uso:
    python build/capturar-teste.py <titulo> <saida.png> <espera_ms> [-- <flags do app>...]

Exemplo (bloqueio do CFG-007, com a frota do VSC vazia):
    python build/capturar-teste.py "Analista Hub (teste)" evidence/cfg007.png 2600 -- --page home --tool-hotkey vsc-log

Por que existe: a janela de teste roda fora da tela e a prova visual tem de sair por PrintWindow. Sem
este atalho, cada captura virava uma colagem de: encerrar a instância anterior (SEMPRE só a de
bin\\Debug — a do dono roda de dist e não pode ser tocada), subir com ANALISTAHUB_TESTE=1, esperar o
estado e capturar. Ver docs/MODO-DE-TESTE.md, regra 4 do AGENTS.md.
"""
import os
import subprocess
import sys
import time

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
EXE = os.path.join(REPO, r"src\AnalistaHub\bin\Debug\net8.0-windows10.0.19041.0\win-x64\AnalistaHub.exe")

# printwindow.py mora na skill desktop-ui-verification; caminho alternativo pela pasta do perfil.
PRINTWINDOW = os.path.join(
    os.environ.get("LOCALAPPDATA", ""),
    r"hermes\profiles\dev\skills\software-development\desktop-ui-verification\scripts\printwindow.py")


def encerrar_instancia_de_teste():
    """Mata só o processo cujo executável está sob bin\\Debug (a instância de teste).

    A instância do dono roda de dist\\AnalistaHub e NÃO pode ser encerrada por um teste.
    """
    ps = (
        "Get-CimInstance Win32_Process -Filter \"Name='AnalistaHub.exe'\" | "
        "Where-Object { $_.ExecutablePath -like '*\\bin\\Debug\\*' } | "
        "ForEach-Object { Stop-Process -Id $_.ProcessId -Force }"
    )
    subprocess.run(["powershell", "-NoProfile", "-Command", ps], capture_output=True)
    time.sleep(0.8)


def main():
    if "--" in sys.argv:
        corte = sys.argv.index("--")
        proprios, flags = sys.argv[1:corte], sys.argv[corte + 1:]
    else:
        proprios, flags = sys.argv[1:], []

    if len(proprios) < 3:
        print(__doc__)
        return 2

    titulo, saida, espera = proprios[0], proprios[1], int(proprios[2])

    if not os.path.exists(EXE):
        print("executável de teste não encontrado: " + EXE + " (compile em Debug antes)")
        return 2
    if not os.path.exists(PRINTWINDOW):
        print("printwindow.py não encontrado — rode a partir da skill desktop-ui-verification")
        return 2

    encerrar_instancia_de_teste()
    env = dict(os.environ, ANALISTAHUB_TESTE="1")
    proc = subprocess.Popen([EXE, *flags], env=env, close_fds=True,
                            creationflags=subprocess.DETACHED_PROCESS | subprocess.CREATE_NEW_PROCESS_GROUP)
    time.sleep(espera / 1000.0)

    destino = saida if os.path.isabs(saida) else os.path.join(REPO, saida)
    os.makedirs(os.path.dirname(destino) or REPO, exist_ok=True)
    r = subprocess.run([sys.executable, PRINTWINDOW, titulo, destino], capture_output=True, text=True)
    print(r.stdout.strip() or r.stderr.strip())
    print(f"pid={proc.pid} (encerre com: build/capturar-teste.py — a próxima captura já encerra)")
    return 0 if os.path.exists(destino) else 1


if __name__ == "__main__":
    sys.exit(main())
