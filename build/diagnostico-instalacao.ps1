# Diagnostico da instalacao do Analista Hub (patch 2.4.1, PKG-003 / fase F0).
#
# Duplo clique pelo "Diagnostico Analista Hub.cmd" ao lado da pasta build.
# Coleta, sem alterar nada:
#   - pasta e versao instaladas (registro de desinstalacao HKCU/HKLM);
#   - conteudo de <instalacao>\tools e de %LOCALAPPDATA%\AnalistaHub\tools;
#   - status de assinatura (Authenticode) de cada .ps1 das duas pastas;
#   - saida do gate: AnalistaHub.exe --check-tools (exit code + JSON);
#   - ultimas linhas do log do instalador (%TEMP%\AnalistaHub-Setup.log);
#   - avisos automaticos: manifesto sem script, script sem manifesto, pasta do usuario
#     sombreando a instalada.
#
# Nao le config.local.json, cofre nem credencial: nada de senha/IP sai neste arquivo.
#
# Uso: powershell -ExecutionPolicy Bypass -File build\diagnostico-instalacao.ps1 [-Out <arquivo>] [-NoOpen]

param(
    [string]$Out = '',
    [switch]$NoOpen
)

$ErrorActionPreference = 'Continue'
$linhas = New-Object System.Collections.Generic.List[string]

function Add-Linha([string]$texto = '') {
    $script:linhas.Add($texto)
    Write-Host $texto
}

function Secao([string]$titulo) {
    Add-Linha ''
    Add-Linha ('=== ' + $titulo + ' ===')
}

# ------------------------------------------------------------------ cabecalho
Secao 'coleta'
Add-Linha ('data        : ' + (Get-Date).ToString('yyyy-MM-dd HH:mm:ss'))
Add-Linha ('maquina     : ' + $env:COMPUTERNAME)
Add-Linha ('usuario     : ' + $env:USERNAME)
Add-Linha ('windows     : ' + [System.Environment]::OSVersion.VersionString)
Add-Linha ('powershell  : ' + $PSVersionTable.PSVersion.ToString())

# ------------------------------------------------------------------ instalacao
$chaves = @()
foreach ($raiz in @('HKCU:', 'HKLM:')) {
    $chave = $raiz + '\Software\Microsoft\Windows\CurrentVersion\Uninstall\AnalistaHub'
    if (Test-Path $chave) {
        $p = Get-ItemProperty $chave
        $chaves += [pscustomobject]@{
            Raiz      = $raiz
            Versao    = $p.DisplayVersion
            Pasta     = $p.InstallLocation
            Desinstal = $p.UninstallString
        }
    }
}

Secao 'registro de instalacao'
if ($chaves.Count -eq 0) {
    Add-Linha 'nenhuma chave de desinstalacao encontrada (HKCU/HKLM) - instalacao pode ser portatil'
} else {
    foreach ($c in $chaves) {
        Add-Linha ($c.Raiz + '  versao=' + $c.Versao + '  pasta=' + $c.Pasta)
    }
}

$exe = ''
$candidatos = @()
foreach ($c in $chaves) { if ($c.Pasta) { $candidatos += (Join-Path $c.Pasta 'AnalistaHub.exe') } }
$candidatos += (Join-Path $env:LOCALAPPDATA 'Programs\Analista Hub\AnalistaHub.exe')
$candidatos += (Join-Path $env:ProgramFiles 'Analista Hub\AnalistaHub.exe')
$candidatos += (Join-Path (Split-Path -Parent $PSScriptRoot) 'dist\AnalistaHub\AnalistaHub.exe')

Secao 'executavel'
foreach ($c in $candidatos) {
    if (-not $c) { continue }
    if (Test-Path -LiteralPath $c) {
        Add-Linha ('encontrado  : ' + $c)
        if (-not $exe) { $exe = $c }
    } else {
        Add-Linha ('ausente     : ' + $c)
    }
}

if ($exe) {
    $vi = (Get-Item -LiteralPath $exe).VersionInfo
    Add-Linha ('versao exe  : ' + $vi.ProductVersion + ' / arquivo ' + $vi.FileVersion)
} else {
    Add-Linha 'ATENCAO: nenhum AnalistaHub.exe encontrado nos caminhos conhecidos'
}

$instTools = if ($exe) { Join-Path (Split-Path -Parent $exe) 'tools' } else { '' }
$userTools = Join-Path $env:LOCALAPPDATA 'AnalistaHub\tools'

# ------------------------------------------------------------------ pastas tools
function Listar-Pasta([string]$pasta, [string]$rotulo) {
    Secao ('pasta tools: ' + $rotulo)
    Add-Linha ('caminho: ' + $pasta)
    if (-not $pasta) { Add-Linha '(caminho desconhecido)'; return }
    if (-not (Test-Path -LiteralPath $pasta)) { Add-Linha '(pasta NAO existe)'; return }
    $itens = @(Get-ChildItem -LiteralPath $pasta -File | Sort-Object Name)
    if ($itens.Count -eq 0) { Add-Linha '(pasta vazia)'; return }
    foreach ($i in $itens) {
        $nome = $i.Name
        while ($nome.Length -lt 30) { $nome = $nome + ' ' }
        Add-Linha ('  ' + $nome + ' ' + $i.Length + ' bytes  ' + $i.LastWriteTime.ToString('yyyy-MM-dd HH:mm'))
    }
}

function Listar-Assinaturas([string]$pasta, [string]$rotulo) {
    Secao ('assinatura dos .ps1: ' + $rotulo)
    if (-not $pasta -or -not (Test-Path -LiteralPath $pasta)) { Add-Linha '(pasta ausente)'; return }
    $ps1 = @(Get-ChildItem -LiteralPath $pasta -Filter *.ps1 -File | Sort-Object Name)
    if ($ps1.Count -eq 0) { Add-Linha '(nenhum .ps1 na pasta)'; return }
    foreach ($f in $ps1) {
        $s = Get-AuthenticodeSignature -LiteralPath $f.FullName
        Add-Linha ('  ' + $f.Name + ' -> Status=' + $s.Status + ' | ' + $s.StatusMessage)
    }
}

Listar-Pasta $instTools 'instalada (junto do executavel)'
Listar-Pasta $userTools 'do usuario (%LOCALAPPDATA%\AnalistaHub\tools)'

# settings.json: so a chave da pasta de ferramentas (o resto e preferencia do usuario)
$settings = Join-Path $env:LOCALAPPDATA 'AnalistaHub\settings.json'
Secao 'settings.json (apenas toolsFolder)'
if (Test-Path -LiteralPath $settings) {
    try {
        $j = Get-Content -LiteralPath $settings -Raw | ConvertFrom-Json
        if ($j.toolsFolder) { Add-Linha ('toolsFolder = ' + $j.toolsFolder) }
        else { Add-Linha 'toolsFolder = (vazio - usa o padrao)' }
    } catch {
        Add-Linha ('nao consegui ler settings.json: ' + $_.Exception.Message)
    }
} else {
    Add-Linha '(sem settings.json - primeira execucao ou nunca abriu)'
}

Listar-Assinaturas $instTools 'instalada'
Listar-Assinaturas $userTools 'do usuario'

# ------------------------------------------------------------------ gate
Secao 'gate: AnalistaHub.exe --check-tools'
if (-not $exe) {
    Add-Linha '(sem executavel - gate nao executado)'
} else {
    $saidaTmp = Join-Path $env:TEMP ('hub-check-' + [guid]::NewGuid().ToString('N') + '.json')
    $errTmp = $saidaTmp + '.err'
    $proc = Start-Process -FilePath $exe -ArgumentList '--check-tools' -NoNewWindow -Wait -PassThru `
        -RedirectStandardOutput $saidaTmp -RedirectStandardError $errTmp
    Add-Linha ('exit code: ' + $proc.ExitCode)

    $texto = ''
    if (Test-Path -LiteralPath $saidaTmp) { $texto = Get-Content -LiteralPath $saidaTmp -Raw }
    if (-not $texto) {
        $reserva = Join-Path $env:LOCALAPPDATA 'AnalistaHub\cli-last.json'
        if (Test-Path -LiteralPath $reserva) {
            $texto = Get-Content -LiteralPath $reserva -Raw
            Add-Linha '(stdout vazio - usei a reserva %LOCALAPPDATA%\AnalistaHub\cli-last.json)'
        }
    }
    if (Test-Path -LiteralPath $errTmp) {
        $erro = Get-Content -LiteralPath $errTmp -Raw
        if ($erro) { Add-Linha 'stderr:'; Add-Linha $erro }
    }
    if ($texto) { Add-Linha 'saida:'; Add-Linha $texto } else { Add-Linha '(sem saida)' }
    Remove-Item -LiteralPath $saidaTmp, $errTmp -Force -ErrorAction SilentlyContinue
}

# ------------------------------------------------------------------ log do instalador
Secao 'log do instalador (%TEMP%\AnalistaHub-Setup.log, ultimas 80 linhas)'
$logSetup = Join-Path $env:TEMP 'AnalistaHub-Setup.log'
if (Test-Path -LiteralPath $logSetup) {
    Get-Content -LiteralPath $logSetup -Tail 80 | ForEach-Object { Add-Linha $_ }
} else {
    Add-Linha '(sem log - instalador nao rodou nesta sessao de usuario, ou %TEMP% limpo)'
}

# ------------------------------------------------------------------ avisos
Secao 'avisos automaticos'
$avisos = New-Object System.Collections.Generic.List[string]

function Normalizar([string]$nome) {
    return ($nome.ToLowerInvariant() -replace '_', '-')
}

function Conferir-Pasta([string]$pasta, [string]$rotulo) {
    if (-not $pasta -or -not (Test-Path -LiteralPath $pasta)) { return }
    $manif = @(Get-ChildItem -LiteralPath $pasta -Filter *.json -File)
    $declarados = New-Object System.Collections.Generic.List[string]
    foreach ($m in $manif) {
        $alvo = ''
        try { $alvo = (Get-Content -LiteralPath $m.FullName -Raw | ConvertFrom-Json).script } catch { }
        if (-not $alvo) { continue }
        $declarados.Add((Normalizar ([System.IO.Path]::GetFileNameWithoutExtension($alvo))))
        $caminho = Join-Path $pasta $alvo
        if (-not (Test-Path -LiteralPath $caminho)) {
            $avisos.Add('[' + $rotulo + '] manifesto ' + $m.Name + ' aponta "' + $alvo + '", que NAO existe nesta pasta')
        }
    }
    # Script orfao = nenhum manifesto desta pasta o declara. Comparacao normalizada porque o
    # projeto usa id com hifen e arquivo com underscore (mac-vendor.json -> mac_vendor.ps1).
    foreach ($s in @(Get-ChildItem -LiteralPath $pasta -Filter *.ps1 -File)) {
        $base = Normalizar $s.BaseName
        if (-not $declarados.Contains($base)) {
            $avisos.Add('[' + $rotulo + '] script ' + $s.Name + ' nao e declarado por nenhum manifesto desta pasta')
        }
    }
}

Conferir-Pasta $instTools 'instalada'
Conferir-Pasta $userTools 'usuario'

# sombreamento: mesmo id nas duas pastas = a do usuario manda (ToolCatalog.cs)
if ($instTools -and (Test-Path -LiteralPath $instTools) -and (Test-Path -LiteralPath $userTools)) {
    foreach ($mu in @(Get-ChildItem -LiteralPath $userTools -Filter *.json -File)) {
        $g = Join-Path $instTools $mu.Name
        if (Test-Path -LiteralPath $g) {
            $avisos.Add('[sombreamento] ' + $mu.Name + ' existe na pasta do usuario E na instalada - a do usuario prevalece')
        }
    }
}

if ($avisos.Count -eq 0) {
    Add-Linha 'nenhum problema estrutural encontrado nas pastas tools'
} else {
    foreach ($a in $avisos) { Add-Linha ('* ' + $a) }
}

# ------------------------------------------------------------------ saida
if (-not $Out) {
    $desktop = [Environment]::GetFolderPath('Desktop')
    if (-not $desktop) { $desktop = $env:TEMP }
    $Out = Join-Path $desktop ('AnalistaHub-diagnostico-' + (Get-Date).ToString('yyyyMMdd-HHmm') + '.txt')
}

try {
    $utf8 = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllLines($Out, $linhas, $utf8)
    Write-Host ''
    Write-Host ('relatorio salvo em: ' + $Out)
    if (-not $NoOpen) {
        Start-Process notepad.exe -ArgumentList ('"' + $Out + '"')
    }
    exit 0
} catch {
    Write-Host ('nao consegui gravar o relatorio: ' + $_.Exception.Message)
    exit 1
}
