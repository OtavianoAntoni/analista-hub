# Despeja os textos visiveis de uma instancia de TESTE via UI Automation.
#
# Por que existe: em monitor com DPI 125% a captura por PrintWindow volta BRANCA (a janela vive em
# -32000,-32000 e o DWM nao compoe o conteudo nesse contexto), mesmo com a pagina renderizada.
# A arvore de automacao prova o que esta na tela (texto, rotulos, estado) sem pixel, sem foco e
# sem clique. Complementa docs/MODO-DE-TESTE.md (captura por HWND).
#
# Uso:
#   powershell -ExecutionPolicy Bypass -File build\uia-dump.ps1 -Flags '--page','home'
#   powershell -ExecutionPolicy Bypass -File build\uia-dump.ps1 -Flags '--hud','mkt-serial'
#   ... -Exe <caminho> -Espera 8 -Filtro 'expira|Sem tabela|Credenciais'

param(
    [string[]]$Flags = @(),
    [string]$Exe = '',
    [int]$Espera = 7,
    [string]$Filtro = ''
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes

if (-not $Exe) {
    $Exe = Join-Path (Split-Path -Parent $PSScriptRoot) 'src\AnalistaHub\bin\Debug\net8.0-windows10.0.19041.0\win-x64\AnalistaHub.exe'
}
$env:ANALISTAHUB_TESTE = '1'

$codigo = @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
public static class EnumJanelas {
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr l);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    delegate bool EnumProc(IntPtr h, IntPtr l);
    public static List<IntPtr> DaProcess(uint alvo) {
        var r = new List<IntPtr>();
        EnumWindows((h, l) => { uint p; GetWindowThreadProcessId(h, out p); if (p == alvo) r.Add(h); return true; }, IntPtr.Zero);
        return r;
    }
}
'@
Add-Type -TypeDefinition $codigo

$proc = Start-Process -FilePath $Exe -ArgumentList $Flags -PassThru
Write-Host ('== instancia de teste: pid ' + $proc.Id + ' - flags: ' + ($Flags -join ' '))

Start-Sleep -Seconds $Espera

try {
    $cond = [System.Windows.Automation.Condition]::TrueCondition
    $vistos = New-Object System.Collections.Generic.List[string]

    foreach ($h in [EnumJanelas]::DaProcess([uint32]$proc.Id)) {
        $el = [System.Windows.Automation.AutomationElement]::FromHandle($h)
        if ($null -eq $el) { continue }
        foreach ($f in $el.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)) {
            $nome = $f.Current.Name
            if ($nome) { $vistos.Add($nome) }
        }
    }

    $unicos = @($vistos | Select-Object -Unique)
    if ($Filtro) { $unicos = @($unicos | Where-Object { $_ -match $Filtro }) }
    Write-Host ('== textos: ' + $unicos.Count + $(if ($Filtro) { ' - filtro: ' + $Filtro } else { '' }))
    $unicos | ForEach-Object { Write-Host ('  ' + $_) }
}
finally {
    Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
    Write-Host '== instancia de teste encerrada'
}
