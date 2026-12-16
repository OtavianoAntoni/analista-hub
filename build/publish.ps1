# Publica o Analista Hub como pasta portátil (self-contained, sem administrador).
# Uso:  powershell -ExecutionPolicy Bypass -File build\publish.ps1
param(
    [string]$Configuration = 'Release',
    [string]$Out = 'dist\AnalistaHub',
    [string]$Version = '',
    # CI: os scripts das ferramentas não estão no repositório, então o gate só valida a estrutura
    [switch]$SkipScripts
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src\AnalistaHub\AnalistaHub.csproj'
# Out pode vir relativo (dist\AnalistaHub) ou absoluto (CI, outro script chamando)
$outDir = if ([System.IO.Path]::IsPathRooted($Out)) { $Out } else { Join-Path $root $Out }

$dotnet = Join-Path $env:USERPROFILE '.dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }

Write-Host "== dotnet: $dotnet"
& $dotnet --version

Write-Host "== publicando em $outDir"
$versionArg = @()
if ($Version) { $versionArg = @("-p:Version=$Version"); Write-Host "== versão: $Version" }
& $dotnet publish $project -c $Configuration -r win-x64 --self-contained true -o $outDir @versionArg
if ($LASTEXITCODE -ne 0) { throw "publish falhou (exit $LASTEXITCODE)" }

# ATENÇÃO: o publish do WinUI 3 não copia os recursos XAML compilados (.xbf) nem o .pri do app.
# Sem eles o executável abre e morre com "XamlParseException: XAML parsing failed".
# Copiamos os artefatos gerados pelo build normal.
$bin = Join-Path $root "src\AnalistaHub\bin\$Configuration\net8.0-windows10.0.19041.0\win-x64"
if (-not (Test-Path $bin)) { throw "build não encontrado em $bin" }

$artifacts = Get-ChildItem $bin -Recurse -File | Where-Object {
    $_.Extension -in @('.xbf') -or $_.Name -eq 'AnalistaHub.pri'
}
foreach ($file in $artifacts)
{
    $relative = $file.FullName.Substring($bin.Length).TrimStart('\')
    $destino = Join-Path $outDir $relative
    New-Item -ItemType Directory -Force -Path (Split-Path $destino) | Out-Null
    Copy-Item $file.FullName $destino -Force
}
Write-Host "== recursos XAML copiados: $($artifacts.Count)"

# Enxuga as pastas de idioma: o app é pt-BR, mantém só pt-BR, en-US e pt-PT.
# (nomes de cultura variam: pt-BR, az-Latn-AZ, zh-Hans-CN — o filtro cobre todos)
$keep = @('pt-BR', 'en-US', 'pt-PT')
Get-ChildItem $outDir -Directory |
    Where-Object { $_.Name -match '^[a-z]{2,3}(-[A-Za-z]{2,4}){0,2}$' -and $keep -notcontains $_.Name } |
    ForEach-Object { Remove-Item $_.FullName -Recurse -Force -ErrorAction SilentlyContinue }

# símbolos de depuração não vão para a máquina do usuário
Get-ChildItem $outDir -Filter *.pdb -File | Remove-Item -Force -ErrorAction SilentlyContinue

# lançadores de duplo-clique (copiados do repositório, CRLF preservado)
$launcherDir = Join-Path $root 'launcher'
if (Test-Path $launcherDir)
{
    Get-ChildItem $launcherDir -File | ForEach-Object {
        Copy-Item $_.FullName (Join-Path $outDir $_.Name) -Force
        Write-Host "== lançador: $($_.Name)"
    }
}

# Patch log vai dentro do pacote: quem extrai o zip lê o que mudou sem abrir o repositório.
$patchSrc = Join-Path $root 'PATCHLOG.md'
if (Test-Path $patchSrc)
{
    Copy-Item $patchSrc (Join-Path $outDir 'PATCHLOG.md') -Force
    Write-Host "== PATCHLOG.md incluído no pacote"
}

# UPD-003: o resumo para o usuário final, exibido sozinho no 1º início após atualizar. Vai junto
# porque o app lê o arquivo ao lado do executável (PatchNotes.PublicSectionFor).
$publicSrc = Join-Path $root 'CHANGELOG_PUBLIC.md'
if (Test-Path $publicSrc)
{
    Copy-Item $publicSrc (Join-Path $outDir 'CHANGELOG_PUBLIC.md') -Force
    Write-Host "== CHANGELOG_PUBLIC.md incluído no pacote"
}
else
{
    Write-Host "== AVISO: CHANGELOG_PUBLIC.md ausente — o aviso de 'o que mudou' cairá no PATCHLOG técnico"
}

# Higiene do pacote: artefatos de runtime que o app cria em tools/ (cache de token = JWT de sessão,
# cache de OUI, logs, backups) NUNCA podem viajar no zip do release. Se o build copiou algum da
# pasta de origem, sai aqui — antes da contagem.
$toolsDir = Join-Path $outDir 'tools'
if (Test-Path $toolsDir)
{
    $lixo = Get-ChildItem $toolsDir -File | Where-Object {
        $_.Name -match '(?i)token.*\.json$' -or $_.Name -match '(?i)_cache\.json$' -or
        $_.Extension -in @('.log', '.bak') -or $_.Name -match '(?i)\.bak'
    }
    foreach ($f in $lixo)
    {
        Remove-Item $f.FullName -Force
        Write-Host "== removido artefato de runtime: tools\$($f.Name)"
    }
}

# Contagem só depois de tudo que entra no pacote (lançador, PATCHLOG, limpeza): o número impresso
# tem de bater com o que o usuário vê ao extrair.
$totalMb = [math]::Round(((Get-ChildItem $outDir -Recurse -File | Measure-Object Length -Sum).Sum / 1MB), 1)
$files = (Get-ChildItem $outDir -Recurse -File | Measure-Object).Count
Write-Host "== pronto: $files arquivos, $totalMb MB em $outDir"

# PKG-001: o ícone do programa tem de estar EMBUTIDO no PE. Sem <ApplicationIcon> o Explorer mostra
# o ícone genérico mesmo que a janela use Assets/app.ico em runtime — e o release sai errado sem
# ninguém notar. Roda antes do gate de catálogo.
Write-Host "== icone do executavel (PKG-001)"
& powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'build\check-icon.ps1') `
    -Exe (Join-Path $outDir 'AnalistaHub.exe') -Icon (Join-Path $root 'src\AnalistaHub\Assets\app.ico')
if ($LASTEXITCODE -ne 0) { throw "icone do executavel nao confere — publicacao bloqueada" }

# Gate permanente: nenhuma publicação passa com ferramenta fora das regras
# (manifesto inválido, script ausente, credencial sem campo, resíduo de "trigger"). Ver docs/REGRAS-DE-FERRAMENTA.md
Write-Host "== gate de catálogo (docs/REGRAS-DE-FERRAMENTA.md)"
$gateScript = Join-Path $root 'build\check-tools.ps1'
$gateExe = Join-Path $outDir 'AnalistaHub.exe'
$gateArgs = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $gateScript, '-Exe', $gateExe)
if ($SkipScripts) { $gateArgs += '-SkipScripts' }
& powershell.exe @gateArgs
if ($LASTEXITCODE -ne 0) { throw "gate de catálogo falhou — publicação bloqueada" }

# UPD-007: o pacote tem de sair com o canal de atualização de verdade. A 2.5.0-beta foi publicada a
# partir de um build anterior ao 2.4.2 e chegou sem a selecao de canal — o beta nao trocava de canal e
# ninguem viu antes do zip. O proprio exe responde: --update-channels existe em quem tem
# UpdateService/EffectiveBranch/TrySetChannel compilados.
Write-Host "== canal de atualizacao (UPD-007)"
$canalTmp = Join-Path $env:TEMP ('hub-canal-' + [guid]::NewGuid().ToString('N') + '.json')
$procCanal = Start-Process -FilePath $gateExe -ArgumentList @('--update-channels') -NoNewWindow -Wait -PassThru `
    -RedirectStandardOutput $canalTmp -RedirectStandardError ($canalTmp + '.err')
$canalTexto = if (Test-Path $canalTmp) { Get-Content $canalTmp -Raw } else { '' }
Remove-Item $canalTmp, ($canalTmp + '.err') -Force -ErrorAction SilentlyContinue

if ($procCanal.ExitCode -ne 0 -or -not ($canalTexto -match '"canais"')) {
    throw "canal de atualizacao ausente no binario publicado (UPD-007) — o pacote sairia sem selecao de canal"
}
Write-Host "== canal de atualizacao ok"
