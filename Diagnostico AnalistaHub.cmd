@echo off
rem Diagnostico da instalacao do Analista Hub (patch 2.4.1 / PKG-003).
rem Duplo clique: coleta os dados da instalacao e abre um .txt na Area de Trabalho
rem para voce enviar a quem esta investigando. Nao altera nada e nao pede senha.
rem Opcoes, se rodar pelo prompt: -NoOpen   -Out <arquivo>
setlocal
set "PS=%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe"
if not exist "%PS%" set "PS=powershell.exe"
set "SCRIPT=%~dp0diagnostico-instalacao.ps1"
if not exist "%SCRIPT%" set "SCRIPT=%~dp0build\diagnostico-instalacao.ps1"
if not exist "%SCRIPT%" (
  echo [ERRO] diagnostico-instalacao.ps1 nao encontrado.
  echo Coloque os dois arquivos na MESMA pasta e clique de novo.
  echo.
  pause
  exit /b 2
)
"%PS%" -NoProfile -ExecutionPolicy Bypass -File "%SCRIPT%" %*
set "CODIGO=%ERRORLEVEL%"
echo.
if not "%CODIGO%"=="0" echo [ATENCAO] terminou com codigo %CODIGO% - leia as mensagens acima.
pause
