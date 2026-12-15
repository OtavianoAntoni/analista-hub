# Confere a coerencia de uma release publicada (UPD-011).
#
# A release tem quatro pecas que precisam contar a MESMA historia:
#   zip + latest.json do release + <zip>.sha256 + latest.json da branch do canal (e o Setup).
# O v2.4.3 saiu com o zip reenviado a mao: o manifesto e o .sha256 ficaram do build do CI.
#
# Uso:
#   powershell -ExecutionPolicy Bypass -File build\check-release.ps1 -Tag v2.4.3
#   powershell -ExecutionPolicy Bypass -File build\check-release.ps1 -Tag v2.4.3 -Branch main -Repo dono/repo
param(
    [Parameter(Mandatory = $true)][string]$Tag,
    [string]$Repo = 'OtavianoAntoni/analista-hub',
    [string]$Branch = ''
)

$ErrorActionPreference = 'Stop'

$gh = Get-Command gh.exe -ErrorAction SilentlyContinue
if (-not $gh) { $gh = Get-Command gh -ErrorAction SilentlyContinue }
if (-not $gh) {
    $p = Join-Path $env:ProgramFiles 'GitHub CLI\gh.exe'
    if (Test-Path $p) { $gh = Get-Item $p }
}
if (-not $gh) { throw 'gh (GitHub CLI) nao encontrado' }
$ghExe = if ($gh -is [System.IO.FileInfo]) { $gh.FullName } else { $gh.Source }

if (-not $Branch) { $Branch = if ($Tag -match '-(beta|rc)\.') { 'beta' } else { 'main' } }

$falhas = 0
function Checar([string]$nome, [bool]$ok, [string]$detalhe) {
    if (-not $ok) { $script:falhas++; Write-Host ("FALHA {0} - {1}" -f $nome, $detalhe) }
    else { Write-Host ("ok    {0} - {1}" -f $nome, $detalhe) }
}

$rel = (& $ghExe api "repos/$Repo/releases/tags/$Tag") | ConvertFrom-Json
$assets = @{}
foreach ($a in $rel.assets) { $assets[$a.name] = $a }

$zipNome = @($assets.Keys | Where-Object { $_ -like 'AnalistaHub-*-win-x64.zip' })[0]
$setupNome = @($assets.Keys | Where-Object { $_ -like 'AnalistaHub-Setup-*.exe' })[0]
if (-not $zipNome -or -not $assets.ContainsKey('latest.json')) { throw "release $Tag sem zip ou sem latest.json" }

$zip = $assets[$zipNome]
$zipSha = ($zip.digest -replace '^sha256:', '')

$tmp = Join-Path $env:TEMP ("check-release-" + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Force -Path $tmp | Out-Null
try {
    & $ghExe release download $Tag --repo $Repo --pattern 'latest.json' -D $tmp 2>$null | Out-Null
    $relManifest = Get-Content (Join-Path $tmp 'latest.json') -Raw | ConvertFrom-Json
    $asset = $relManifest.assets.'win-x64'

    Checar 'latest.json do release aponta para o zip' ($asset.url -like "*$zipNome") $asset.url
    Checar 'sha256 do manifesto = digest do zip' ($asset.sha256 -eq $zipSha) "$($asset.sha256) x $zipSha"
    Checar 'tamanho do manifesto = tamanho do zip' ("$($asset.size)" -eq "$($zip.size)") "$($asset.size) x $($zip.size)"

    $shaAsset = $assets["$zipNome.sha256"]
    if ($shaAsset) {
        & $ghExe release download $Tag --repo $Repo --pattern "$zipNome.sha256" -D $tmp 2>$null | Out-Null
        $sidecar = (Get-Content (Join-Path $tmp "$zipNome.sha256") -Raw).Trim()
        Checar "lado a lado $zipNome.sha256" ($sidecar -like "$zipSha*") $sidecar
    }
    else { Checar "lado a lado $zipNome.sha256" $false 'ausente na release' }

    if ($setupNome) {
        $setupSha = ($assets[$setupNome].digest -replace '^sha256:', '')
        $sSide = $assets["$setupNome.sha256"]
        if ($sSide) {
            & $ghExe release download $Tag --repo $Repo --pattern "$setupNome.sha256" -D $tmp 2>$null | Out-Null
            $sTxt = (Get-Content (Join-Path $tmp "$setupNome.sha256") -Raw).Trim()
            Checar "lado a lado $setupNome.sha256" ($sTxt -like "$setupSha*") $sTxt
        }
        else { Checar "lado a lado $setupNome.sha256" $false 'ausente na release' }
    }

    # manifesto da branch do canal (canal "Branch de atualizacao" le /raw/<branch>/latest.json)
    $conteudo = (& $ghExe api "repos/$Repo/contents/latest.json?ref=$Branch") | ConvertFrom-Json
    $limpo = $conteudo.content -replace '\s', ''
    $texto = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($limpo))
    $branchManifest = $texto | ConvertFrom-Json
    $bAsset = $branchManifest.assets.'win-x64'
    Checar "manifesto da branch $Branch" ($bAsset.sha256 -eq $zipSha -and "$($bAsset.size)" -eq "$($zip.size)") `
        "branch=$($bAsset.sha256.Substring(0,16))/$($bAsset.size) release=$($zipSha.Substring(0,16))/$($zip.size)"
}
finally { Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue }

Write-Host ''
if ($falhas -eq 0) { Write-Host "release $Tag coerente" }
else { Write-Host "$falhas peca(s) fora de sincronia na release $Tag" }
exit $(if ($falhas -eq 0) { 0 } else { 1 })
