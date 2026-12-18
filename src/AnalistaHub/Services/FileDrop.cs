using System.Text;
using Microsoft.UI.Xaml;

namespace AnalistaHub.Services;

/// <summary>
/// OTDR-002 — arquivos e pastas arrastados do Explorer para dentro de uma janela do HUB.
///
/// Por que Win32 (CF_HDROP) e não o Drop do WinUI: no log de 16/12 e 18/12 o arrasto do Explorer
/// pelo caminho do Windows App SDK estourou <c>COMException 0x80040064 (DV_E_FORMATETC)</c> em
/// <c>DataPackageView.GetStorageItemsAsync</c> — a janela recebia o arrasto e não abria nada.
/// Aqui o mesmo arrasto chega como <c>WM_DROPFILES</c>: <c>DragQueryFile</c> devolve os caminhos na
/// hora, dentro da própria mensagem, sem depender do pacote de dados do WinRT.
///
/// Quem recebe os caminhos é chamado na thread da interface (o WndProc roda nela). O chamador deve
/// deduplicar: a janela do OTDR mantém o conjunto de arquivos já lidos.
/// </summary>
public sealed class FileDrop
{
    private const uint SubclasseId = 3;   // 1 atalho global · 2 bandeja · 0xACC tema

    private readonly IntPtr _hwnd;
    private readonly Action<List<string>> _aoSoltar;
    private readonly UIntPtr _id;
    private Native.SubclassProc? _proc;   // campo: um delegate solto seria coletado pelo GC
    private bool _ligado;

    public FileDrop(Window window, Action<List<string>> aoSoltar)
    {
        _aoSoltar = aoSoltar;
        _id = (UIntPtr)SubclasseId;
        _hwnd = UiKit.Hwnd(window);

        _proc = WndProc;
        Native.DragAcceptFiles(_hwnd, true);   // liga WS_EX_ACCEPTFILES
        if (!Native.SetWindowSubclass(_hwnd, _proc, _id, IntPtr.Zero))
        {
            AppPaths.Log("FileDrop: SetWindowSubclass falhou — arrastar arquivos não vai funcionar");
            return;
        }
        _ligado = true;
        AppPaths.Log($"FileDrop: ligado no hwnd=0x{_hwnd.ToInt64():X}");
    }

    /// <summary>Desliga o arrasto e devolve a janela ao estado anterior (chamar no Closed).</summary>
    public void Desligar()
    {
        if (!_ligado) return;
        _ligado = false;
        try
        {
            Native.DragAcceptFiles(_hwnd, false);
            if (_proc is not null) Native.RemoveWindowSubclass(_hwnd, _proc, _id);
        }
        catch (Exception ex) { AppPaths.Log("FileDrop.Desligar: " + ex.Message); }
        finally { _proc = null; }
    }

    private IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, UIntPtr id, IntPtr data)
    {
        if (msg == Native.WM_DROPFILES)
        {
            var caminhos = new List<string>();
            try
            {
                var total = Native.DragQueryFile(wParam, 0xFFFFFFFF, null, 0);   // contagem
                for (uint i = 0; i < total; i++)
                {
                    var tamanho = Native.DragQueryFile(wParam, i, null, 0);
                    if (tamanho == 0) continue;
                    var sb = new StringBuilder((int)tamanho + 1);
                    if (Native.DragQueryFile(wParam, i, sb, (uint)sb.Capacity) > 0)
                        caminhos.Add(sb.ToString());
                }
            }
            catch (Exception ex) { AppPaths.Log("FileDrop.leitura: " + ex); }
            finally { Native.DragFinish(wParam); }

            AppPaths.Log($"FileDrop: {caminhos.Count} caminho(s) recebido(s) por WM_DROPFILES");
            if (caminhos.Count > 0)
            {
                try { _aoSoltar(caminhos); }
                catch (Exception ex) { AppPaths.Log("FileDrop.aoSoltar: " + ex); }
            }
            return IntPtr.Zero;
        }
        return Native.DefSubclassProc(hWnd, msg, wParam, lParam);
    }
}
