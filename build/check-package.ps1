# Gate de PACOTE: o zip do release tem de conter, para cada manifesto, o script que ele declara.
#
# Por que existe (PKG-003, patch 2.4.1): o gate de catálogo (build/check-tools.ps1) roda sobre a
# PASTA publicada, antes de zipar. Ele nunca vê o zip. E o instalador só conferia o AnalistaHub.exe
# depois de extrair — então um pacote sem os .ps1 passava por tudo e quebrava na máquina do analista
# ("Script da ferramenta não encontrado"). Este gate fecha essa lacuna: lê o zip final, como o
# instalador fará, e falha o build antes de publicar o asset.
#
# Uso:
#   powershell -ExecutionPolicy Bypass -File build\check-package.ps1 -Zip dist\release\AnalistaHub-2.4.1-win-x64.zip
#   exit 0 = pacote íntegro · exit 1 = problemas (lista completa) · exit 2 = zip inexistente/ilegível
#
# Regras:
#   • para cada tools\*.json: se declara "script", exige tools\<script> no zip;
#     se declara "dataset", exige o arquivo da base;
#     se declara kind "panel" (janela é código do app), não exige script nem base;
#   • AnalistaHub.exe na raiz;
#   • .ps1 sem manifesto é AVISO (script órfão), não problema — a regra cobra o par manifesto→script.

param(
    [Parameter(Mandatory = $true)][string]$Zip
)

$ErrorActionPreference = 'Stop'

function Falhar([string]$mensagem) {
    Write-Host "PROBLEMA: $mensagem"
    $script:problemas++
}

if (-not (Test-Path -LiteralPath $Zip)) {
    Write-Host "PROBLEMA: zip não encontrado: $Zip"
    exit 2
}

Add-Type -AssemblyName System.IO.Compression.FileSystem
try {
    $arquivo = [System.IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $Zip).Path)
} catch {
    Write-Host "PROBLEMA: não consegui abrir o zip: $($_.Exception.Message)"
    exit 2
}

$problemas = 0
$avisos = 0
$itens = @{}

try {
    # índice: caminho normalizado (barra) -> entrada
    foreach ($e in $arquivo.Entries) {
        $caminho = $e.FullName -replace '\\', '/'
        $itens[$caminho.ToLowerInvariant()] = $e
    }

    Write-Host "== pacote: $Zip ($($arquivo.Entries.Count) entradas)"

    # o executável é o mínimo para o app existir
    if (-not $itens.ContainsKey('analistahub.exe')) { Falhar 'AnalistaHub.exe ausente na raiz do zip' }

    $manifests = @($arquivo.Entries | Where-Object {
        ($_.FullName -replace '\\', '/') -match '^tools/[^/]+\.json$'
    })

    if ($manifests.Count -eq 0) { Falhar 'nenhum manifesto em tools/*.json' }

    $declarados = @{}   # nome de arquivo (minúsculo) -> manifesto que o declarou

    foreach ($m in $manifests) {
        $nome = ($m.FullName -replace '\\', '/')
        $texto = ''
        $leitor = New-Object System.IO.StreamReader($m.Open())
        try { $texto = $leitor.ReadToEnd() } finally { $leitor.Dispose() }

        $json = $null
        try { $json = $texto | ConvertFrom-Json } catch {
            Falhar "$nome não é JSON válido: $($_.Exception.Message)"
            continue
        }

        $id = if ($json.id) { $json.id } else { [System.IO.Path]::GetFileNameWithoutExtension($nome) }

        if ($json.kind -eq 'dataset') {
            if (-not $json.dataset) { Falhar "$nome (id=$id) é dataset e não declara ""dataset""" }
            else {
                $declarado = ($json.dataset -replace '\\', '/').TrimStart('/')
                # caminho relativo à pasta do manifesto (regra do projeto) ou relativo à raiz
                $candidatos = @(('tools/' + $declarado), $declarado)
                $achado = $candidatos | Where-Object { $itens.ContainsKey($_.ToLowerInvariant()) } | Select-Object -First 1
                if (-not $achado) { Falhar "$nome (id=$id) aponta base ausente no zip: $declarado" }
                else { Write-Host "   ok: $nome -> $achado (base de consulta)" }
            }
            continue
        }

        # Ferramenta cuja janela é código do app (kind "panel", R2 de REGRAS-DE-FERRAMENTA.md):
        # não tem script .ps1 nem base para conferir. Antes o gate só conhecia "dataset" e reprovava
        # o vsc-log — o primeiro build da 2.5 falhou por isso, com o pacote correto.
        if ($json.kind -eq 'panel') {
            Write-Host "   ok: $nome -> janela do app (kind panel, sem script)"
            continue
        }

        if (-not $json.script) { Falhar "$nome (id=$id) não declara ""script""" ; continue }

        $script = [System.IO.Path]::GetFileName(($json.script -replace '\\', '/'))
        $alvo = $itens[('tools/' + $script).ToLowerInvariant()]
        $declarados[$script.ToLowerInvariant()] = $nome

        if (-not $alvo) {
            Falhar "manifesto $nome (id=$id) aponta ""$($json.script)"", que NÃO está no zip (esperado tools/$script)"
        } elseif ($alvo.Length -le 0) {
            Falhar "tools/$script está vazio no zip (0 byte)"
        } else {
            Write-Host "   ok: $nome -> tools/$script ($($alvo.Length) bytes)"
        }
    }

    # script sem manifesto: não quebra nada hoje, mas costuma ser ferramenta esquecida no catálogo
    foreach ($e in $arquivo.Entries) {
        $caminho = ($e.FullName -replace '\\', '/')
        if ($caminho -notmatch '^tools/[^/]+\.ps1$') { continue }
        $nome = [System.IO.Path]::GetFileName($caminho)
        if (-not $declarados.ContainsKey($nome.ToLowerInvariant())) {
            Write-Host "AVISO: tools/$nome não é declarado por nenhum manifesto"
            $avisos++
        }
    }
}
finally {
    $arquivo.Dispose()
}

if ($problemas -gt 0) {
    Write-Host "== PACOTE REPROVADO: $problemas problema(s), $avisos aviso(s)"
    exit 1
}

Write-Host "== pacote ok: $avisos aviso(s)"
exit 0
