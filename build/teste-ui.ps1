# Sobe uma instância de TESTE do Analista Hub e captura a janela SEM roubar foco.
# Regra 4 do AGENTS.md / docs/MODO-DE-TESTE.md.
#
# Uso:
#   powershell -ExecutionPolicy Bypass -File build\teste-ui.ps1 -Pagina settings
#   powershell -ExecutionPolicy Bypass -File build\teste-ui.ps1 -Pagina mac-vendor -Captura C:\temp\mv.png
#   powershell -ExecutionPolicy Bypass -File build\teste-ui.ps1 -Pagina settings -Flags '--extras','on'
#   ... -Manter        # não encerra a instância (para inspecionar/abrir o modo de teste no olho)
#
# O que ele garante:
#   • ANALISTAHUB_TESTE=1  -> dados em %LOCALAPPDATA%\AnalistaHub-teste, mutex de teste, sem hotkey/bandeja
#   • a janela nasce fora da tela (-32000,-32000) e recebe o título "Analista Hub (teste)"
#   • a captura é por PrintWindow(hwnd) — imune a z-order e a foco
#   • a instância é encerrada no fim (salvo -Manter)

param(
    [string]$Pagina = 'home',
    [string]$Captura = '',
    [string]$Exe = '',
    [int]$Espera = 6,
    [string[]]$Flags = @(),
    [switch]$Manter
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

if (-not $Exe) {
    $candidatos = @(
        (Join-Path $root 'src\AnalistaHub\bin\Debug\net8.0-windows10.0.19041.0\win-x64\AnalistaHub.exe'),
        (Join-Path $root 'src\AnalistaHub\bin\Release\net8.0-windows10.0.19041.0\win-x64\AnalistaHub.exe'),
        (Join-Path $root 'dist\AnalistaHub\AnalistaHub.exe')
    )
    $Exe = $candidatos | Where-Object { Test-Path $_ } | Select-Object -First 1
}
if (-not $Exe -or -not (Test-Path $Exe)) { throw 'AnalistaHub.exe não encontrado — compile antes (dotnet build -c Debug).' }

Add-Type -AssemblyName System.Drawing
Add-Type -ReferencedAssemblies 'System.Drawing' -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

public static class CapturaJanela
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr FindWindow(string classe, string titulo);

    [DllImport("user32.dll")]
    static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);

    [DllImport("user32.dll")]
    static extern bool GetWindowRect(IntPtr hwnd, out RECT r);

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    public static int AcharJanela(string titulo)
    {
        return (int)FindWindow(null, titulo);
    }

    public static string Salvar(string titulo, string destino, uint flags)
    {
        IntPtr hwnd = FindWindow(null, titulo);
        if (hwnd == IntPtr.Zero) throw new Exception("janela nao encontrada: " + titulo);

        RECT r;
        GetWindowRect(hwnd, out r);
        int w = r.Right - r.Left;
        int h = r.Bottom - r.Top;
        if (w <= 0 || h <= 0) throw new Exception("janela sem area: " + w + "x" + h);

        using (var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(bmp))
            {
                IntPtr hdc = g.GetHdc();
                bool ok;
                try { ok = PrintWindow(hwnd, hdc, flags); }
                finally { g.ReleaseHdc(hdc); }
                if (!ok) throw new Exception("PrintWindow devolveu false");
            }
            bmp.Save(destino, ImageFormat.Png);
            return w + "x" + h + " cores=" + ContarCores(bmp);
        }
    }

    static int ContarCores(Bitmap bmp)
    {
        var cores = new HashSet<int>();
        var dados = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height),
            ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            int tamanho = dados.Stride * bmp.Height;
            var buf = new byte[tamanho];
            Marshal.Copy(dados.Scan0, buf, 0, tamanho);
            for (int i = 0; i + 3 < tamanho; i += 4)
                cores.Add(buf[i] | (buf[i + 1] << 8) | (buf[i + 2] << 16));
        }
        finally { bmp.UnlockBits(dados); }
        return cores.Count;
    }
}
'@

$titulo = 'Analista Hub (teste)'
if (-not $Captura) { $Captura = Join-Path $env:TEMP ("hub-teste-" + ($Pagina -replace '[^\w-]', '_') + ".png") }

# `-Flags --extras,on` chamado de outro processo chega como UMA string ("--extras,on"): separa aqui.
$flagsLista = @($Flags | ForEach-Object { $_ -split ',' } | Where-Object { $_ -ne '' })

Write-Host "== exe: $Exe"
Write-Host "== modo de teste (ANALISTAHUB_TESTE=1) · pagina=$Pagina · flags=$($flagsLista -join ' ')"
$env:ANALISTAHUB_TESTE = '1'

$argumentos = @('--page', $Pagina) + $flagsLista
$proc = Start-Process -FilePath $Exe -ArgumentList $argumentos -PassThru
Write-Host "== instância de teste: pid $($proc.Id)"

try {
    $limite = (Get-Date).AddSeconds($Espera + 15)
    while ((Get-Date) -lt $limite) {
        Start-Sleep -Milliseconds 500
        if ([CapturaJanela]::AcharJanela($titulo) -ne 0) { break }
    }

    Start-Sleep -Seconds 2   # segundo frame: PrintWindow pode pegar frame intermediário
    $medida = [CapturaJanela]::Salvar($titulo, $Captura, 2)
    Write-Host "== printwindow: $medida"
    Write-Host "== imagem: $Captura"
    Write-Host '   (cores <= 3 = branco/vazio · centenas = renderizado)'
}
finally {
    if ($Manter) {
        Write-Host "== instância mantida aberta (pid $($proc.Id)) — encerre com: Stop-Process -Id $($proc.Id) -Force"
    } else {
        try { Stop-Process -Id $proc.Id -Force -ErrorAction Stop; Write-Host '== instância de teste encerrada' }
        catch { Write-Host "== instância já não estava rodando" }
    }
}
