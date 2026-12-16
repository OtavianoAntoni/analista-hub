# Publica uma versão ja publicada no GitHub tambem no espelho GitLab: sobe o zip e o manifesto
# no package registry e cria o release com "direct asset links" — o endereco que o app usa no
# fallback (/-/releases/permalink/latest/downloads/latest.json).
#
# Por que existe: esse passo era manual no ENTREGA.md e ja tinha sido esquecido — o espelho ficou
# em 2.4.0 enquanto o canal GitHub publicava 2.4.1. Com um comando, deixa de depender de memoria.
#
# Uso:
#   $env:GITLAB_TOKEN = 'glpat-...'          # token com scope api e role Developer no projeto
#   powershell -ExecutionPolicy Bypass -File build\gitlab-release.ps1 -Version 2.4.2
#
#   -Version 2.4.2      versao a espelhar (precisa estar publicada no canal GitHub)
#   -Token ...          alternativa ao GITLAB_TOKEN
#   -DryRun             mostra o plano e nao escreve nada no GitLab
#   -Project ...        caminho do projeto no GitLab (padrao: otavianoantoni/analista-hub)
#   -ChannelRepo ...    repositorio do canal primario (padrao: GitHub oficial)
#
# O token nunca e impresso. O zip baixado do GitHub tem o SHA-256 conferido contra o manifesto
# antes de qualquer upload.

param(
    [Parameter(Mandatory = $true)][string]$Version,
    [string]$Token = $env:GITLAB_TOKEN,
    [string]$Project = 'otavianoantoni/analista-hub',
    [string]$ChannelRepo = 'https://github.com/OtavianoAntoni/analista-hub',
    [string]$Ref = '',
    [switch]$DryRun
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$versao = $Version.Trim().TrimStart('v', 'V')
if ($versao -notmatch '^\d+\.\d+\.\d+$') {
    throw "versao invalida: '$Version' — use 2.4.2 (este script espelha o canal estavel)"
}

$api = 'https://gitlab.com/api/v4'
$web = 'https://gitlab.com'
$zipNome = "AnalistaHub-$versao-win-x64.zip"

if (-not $Token -and -not $DryRun) {
    throw 'informe o token: -Token ou variavel de ambiente GITLAB_TOKEN (scope api, role Developer)'
}

function Invoke-GitLab {
    param(
        [string]$Uri,
        [string]$Metodo = 'GET',
        [byte[]]$Corpo = $null,
        [string]$ContentType = $null,
        [int]$Timeout = 1800
    )
    $params = @{
        Uri                = $Uri
        Method             = $Metodo
        Headers            = @{ 'PRIVATE-TOKEN' = $Token }
        TimeoutSec         = $Timeout
        UseBasicParsing    = $true
    }
    if ($null -ne $Corpo) { $params['Body'] = $Corpo }
    if ($ContentType) { $params['ContentType'] = $ContentType }
    return Invoke-RestMethod @params
}

# ---------------------------------------------------------------- 1. projeto e manifesto
$projetoUrl = [uri]::EscapeDataString($Project)
$projeto = Invoke-GitLab -Uri "$api/projects/$projetoUrl" -Timeout 120
Write-Host "[ok] projeto $($projeto.id) — visibilidade $($projeto.visibility)"

# O manifesto do GitHub e UTF-8 sem BOM; o Invoke-RestMethod do PowerShell 5.1 decodifica a resposta
# como Latin-1 quando o Content-Type nao traz charset, e os acentos viravam "CorreÃ§Ã£o" no manifesto
# do GitLab (visto no v2.5.4). Baixa os bytes e decodifica como UTF-8 na mao.
$respManifesto = Invoke-WebRequest -Uri "$ChannelRepo/releases/latest/download/latest.json" -UseBasicParsing -TimeoutSec 300
$textoManifesto = [System.Text.Encoding]::UTF8.GetString($respManifesto.RawContentStream.ToArray())
$manifestoGh = $textoManifesto | ConvertFrom-Json
if ($manifestoGh.version.TrimStart('v', 'V') -ne $versao) {
    throw "o canal publica $($manifestoGh.version), nao $versao — publique a versao no GitHub antes de espelhar"
}
$asset = $manifestoGh.assets.'win-x64'
$shaEsperado = $asset.sha256.ToLowerInvariant()
$tamanho = [int64]$asset.size
Write-Host "[ok] manifesto GitHub: $versao · $tamanho bytes · sha256 $($shaEsperado.Substring(0,12))..."

# ---------------------------------------------------------------- 2. pacote: baixar e conferir
$tmp = Join-Path $env:TEMP ("gitlab-release-" + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Path $tmp -Force | Out-Null
$zipLocal = Join-Path $tmp $zipNome

try {
    Write-Host "[..] baixando $($asset.url)"
    Invoke-WebRequest -Uri $asset.url -OutFile $zipLocal -UseBasicParsing -TimeoutSec 1800
    $shaLocal = (Get-FileHash -Path $zipLocal -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($shaLocal -ne $shaEsperado) {
        throw "SHA-256 nao confere: baixado $($shaLocal.Substring(0,12))... x manifesto $($shaEsperado.Substring(0,12))..."
    }
    $bytesLocal = (Get-Item $zipLocal).Length
    if ($bytesLocal -ne $tamanho) { throw "tamanho nao confere: $bytesLocal x $tamanho" }
    Write-Host "[ok] pacote conferido: sha256 $($shaLocal.Substring(0,12))... · $bytesLocal bytes"

    # ------------------------------------------------------------ 3. manifesto do GitLab
    $zipPermalink = "$web/$Project/-/releases/permalink/latest/downloads/$zipNome"
    $manifesto = [ordered]@{
        schema      = if ($manifestoGh.schema) { $manifestoGh.schema } else { 1 }
        version     = $versao
        publishedAt = $manifestoGh.publishedAt
        notes       = if ($manifestoGh.notes) { $manifestoGh.notes } else { "Analista Hub $versao" }
        assets      = [ordered]@{
            'win-x64' = [ordered]@{ url = $zipPermalink; sha256 = $shaLocal; size = $tamanho }
        }
    }
    $jsonLocal = Join-Path $tmp 'latest.json'
    [System.IO.File]::WriteAllText($jsonLocal, ($manifesto | ConvertTo-Json -Depth 6), [System.Text.UTF8Encoding]::new($false))
    Write-Host "[ok] manifesto do GitLab gerado (asset -> $zipPermalink)"

    if ($DryRun) {
        Write-Host ''
        Write-Host 'DRY RUN — nada foi escrito no GitLab. O que seria feito:'
        Write-Host "  PUT $api/projects/$($projeto.id)/packages/generic/analista-hub/$versao/$zipNome"
        Write-Host "  PUT $api/projects/$($projeto.id)/packages/generic/analista-hub/$versao/latest.json"
        Write-Host "  POST $api/projects/$($projeto.id)/releases (tag v$versao, 2 direct asset links)"
        return
    }

    # ------------------------------------------------------------ 4. package registry
    $pacote = "$api/projects/$($projeto.id)/packages/generic/analista-hub/$versao"
    foreach ($par in @(@{ Arquivo = $zipLocal; Tipo = 'application/zip' },
                       @{ Arquivo = $jsonLocal; Tipo = 'application/json' })) {
        $nome = Split-Path $par.Arquivo -Leaf
        $corpo = [System.IO.File]::ReadAllBytes($par.Arquivo)
        Invoke-GitLab -Uri "$pacote/$nome" -Metodo 'PUT' -Corpo $corpo -ContentType $par.Tipo | Out-Null
        Write-Host "[ok] upload $nome ($([math]::Round($corpo.Length / 1MB, 1)) MB)"
    }

    # ------------------------------------------------------------ 5. release com asset links
    # A tag `vX.Y.Z` precisa existir no GitLab: se nao existir, cria apontando para -Ref (o commit
    # do release que o workflow passa) ou, sem -Ref, para a branch main. Sem isso a API responde
    # {"message":"Ref is not specified"} quando o GitLab nunca viu a tag (aconteceu no v2.5.4).
    $tagNome = "v$versao"
    $tagExiste = $true
    try { Invoke-GitLab -Uri "$api/projects/$($projeto.id)/repository/tags/$tagNome" | Out-Null }
    catch { $tagExiste = $false }
    if (-not $tagExiste) {
        if ($DryRun) {
            Write-Host "[dry] criaria a tag $tagNome em $(if ($Ref) { $Ref } else { 'main' })"
        }
        else {
            $tagRef = if ($Ref) { $Ref } else { 'main' }
            $corpoTag = [System.Text.Encoding]::UTF8.GetBytes(([ordered]@{ tag_name = $tagNome; ref = $tagRef } | ConvertTo-Json))
            Invoke-GitLab -Uri "$api/projects/$($projeto.id)/repository/tags" -Metodo 'POST' -Corpo $corpoTag -ContentType 'application/json' | Out-Null
            Write-Host "[ok] tag $tagNome criada no GitLab em $tagRef"
        }
    }

    $corpoRelease = [ordered]@{
        name        = "Analista Hub $versao"
        tag_name    = $tagNome
        description = $manifesto.notes
        assets      = [ordered]@{
            links = @(
                [ordered]@{ name = 'latest.json'; url = "$pacote/latest.json"; link_type = 'package'; direct_asset_path = '/latest.json' },
                [ordered]@{ name = $zipNome; url = "$pacote/$zipNome"; link_type = 'package'; direct_asset_path = "/$zipNome" }
            )
        }
    }
    $bytesRelease = [System.Text.Encoding]::UTF8.GetBytes(($corpoRelease | ConvertTo-Json -Depth 8))
    try {
        Invoke-GitLab -Uri "$api/projects/$($projeto.id)/releases" -Metodo 'POST' -Corpo $bytesRelease -ContentType 'application/json' | Out-Null
        Write-Host "[ok] release v$versao criado"
    }
    catch {
        $codigo = $_.Exception.Response.StatusCode.value__
        if ($codigo -ne 409) { throw }
        Invoke-GitLab -Uri "$api/projects/$($projeto.id)/releases/v$versao" -Metodo 'PUT' -Corpo $bytesRelease -ContentType 'application/json' | Out-Null
        Write-Host "[ok] release v$versao atualizado (ja existia)"
    }

    # ------------------------------------------------------------ 6. verificacao publica
    $permalink = "$web/$Project/-/releases/permalink/latest/downloads/latest.json"
    $publicado = Invoke-RestMethod -Uri $permalink -TimeoutSec 300
    Write-Host "[ok] permalink/latest -> versao $($publicado.version) · asset $($publicado.assets.'win-x64'.url)"

    $resposta = Invoke-WebRequest -Uri "$web/$Project/-/releases/v$versao/downloads/$zipNome" -Method Head -UseBasicParsing -MaximumRedirection 5 -TimeoutSec 300
    Write-Host "[ok] zip pelo permalink: HTTP $($resposta.StatusCode) · $($resposta.Headers['Content-Length']) bytes"

    if ($publicado.version.TrimStart('v', 'V') -ne $versao) {
        throw "o permalink do GitLab nao aponta para $versao"
    }
    Write-Host ''
    Write-Host "espelho GitLab publicado: $versao"
}
finally {
    Remove-Item -Path $tmp -Recurse -Force -ErrorAction SilentlyContinue
}
