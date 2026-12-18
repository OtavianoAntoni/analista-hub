using System.Runtime.InteropServices;
using System.Text;
using Microsoft.UI.Xaml;

namespace AnalistaHub.Services;

/// <summary>
/// OTDR-002 — arquivos e pastas arrastados do Explorer para dentro de uma janela do HUB.
///
/// Por que Win32 e não o Drop do WinUI: no log de 16/12 e 18/12 o arrasto do Explorer pelo caminho
/// do Windows App SDK estourou <c>COMException 0x80040064 (DV_E_FORMATETC)</c> em
/// <c>DataPackageView.GetStorageItemsAsync</c> — a janela recebia o arrasto e não abria nada.
///
/// Aqui o arrasto é atendido por um <c>IDropTarget</c> OLE registrado na janela:
/// <list type="bullet">
/// <item><c>DragEnter/DragOver</c> respondem <c>DROPEFFECT_COPY</c> quando há <c>CF_HDROP</c> — é o
/// que dá o cursor de cópia (sem isto o Explorer mostra "proibido");</item>
/// <item><c>Drop</c> lê os caminhos direto do <c>CF_HDROP</c> com <c>DragQueryFile</c>;</item>
/// <item><c>DragLeave</c> avisa a janela para apagar o destaque.</item>
/// </list>
/// O <c>WM_DROPFILES</c> (<c>DragAcceptFiles</c>) fica ligado como reserva: é o caminho clássico do
/// shell e não custa nada; quem chegar primeiro carrega e o chamador deduplica os caminhos.
/// </summary>
public sealed class FileDrop
{
    private const uint SubclasseId = 3;   // 1 atalho global · 2 bandeja · 0xACC tema
    private const int CF_HDROP = 15;
    private const uint TYMED_HGLOBAL = 1;
    private const uint DROPEFFECT_COPY = 1;

    private readonly IntPtr _hwnd;
    private readonly Action<List<string>> _aoSoltar;
    private readonly Action<bool>? _aoArrastar;
    private readonly UIntPtr _id;
    private readonly AlvoDrop _alvo;
    private readonly List<IntPtr> _alvos = new();
    private Native.SubclassProc? _proc;   // campo: um delegate solto seria coletado pelo GC
    private bool _ligado;

    public FileDrop(Window window, Action<List<string>> aoSoltar, Action<bool>? aoArrastar = null)
    {
        _aoSoltar = aoSoltar;
        _aoArrastar = aoArrastar;
        _id = (UIntPtr)SubclasseId;
        _hwnd = UiKit.Hwnd(window);
        _alvo = new AlvoDrop(this);

        try { OleInitialize(IntPtr.Zero); } catch { }
        RegistrarAlvos();
        window.Activated += (_, _) => RegistrarAlvos();   // os filhos do WinUI nascem depois do ctor

        _proc = WndProc;
        Native.DragAcceptFiles(_hwnd, true);   // reserva: WS_EX_ACCEPTFILES + WM_DROPFILES
        if (!Native.SetWindowSubclass(_hwnd, _proc, _id, IntPtr.Zero))
        {
            AppPaths.Log("FileDrop: SetWindowSubclass falhou — o caminho WM_DROPFILES fica fora");
            _proc = null;
        }
        _ligado = true;
        AppPaths.Log($"FileDrop: ligado no hwnd=0x{_hwnd.ToInt64():X} (IDropTarget + WM_DROPFILES)");
    }

    /// <summary>
    /// Registra o alvo na janela e nos filhos do WinUI. Os filhos são obrigatórios: dentro da área
    /// cliente o Explorer cai no <c>DesktopChildSiteBridge</c>/<c>InputSiteWindowClass</c>, e o OLE
    /// só enxerga o alvo registrado no HWND que está sob o cursor — sem isso o cursor vira
    /// "proibido" assim que o arrasto entra no conteúdo (só a moldura mostrava o de cópia).
    /// </summary>
    private void RegistrarAlvos()
    {
        var janelas = new List<IntPtr> { _hwnd };
        EnumChildWindows(_hwnd, (h, _) => { janelas.Add(h); return true; }, IntPtr.Zero);

        var novos = 0;
        foreach (var h in janelas)
        {
            if (_alvos.Contains(h)) continue;
            var hr = RegisterDragDrop(h, _alvo);
            if (hr == 0)
            {
                _alvos.Add(h);
                novos++;
            }
            else if (hr != unchecked((int)0x80040101))   // DRAGDROP_E_ALREADYREGISTERED
                AppPaths.Log($"FileDrop: RegisterDragDrop hwnd=0x{h.ToInt64():X} hr=0x{hr:X8}");
        }
        if (novos > 0) AppPaths.Log($"FileDrop: alvo OLE registrado em {_alvos.Count} janela(s) ({novos} nova(s))");
    }

    /// <summary>Desliga o arrasto e devolve a janela ao estado anterior (chamar no Closed).</summary>
    public void Desligar()
    {
        if (!_ligado) return;
        _ligado = false;
        try
        {
            foreach (var h in _alvos) RevokeDragDrop(h);
            _alvos.Clear();
            Native.DragAcceptFiles(_hwnd, false);
            if (_proc is not null) Native.RemoveWindowSubclass(_hwnd, _proc, _id);
        }
        catch (Exception ex) { AppPaths.Log("FileDrop.Desligar: " + ex.Message); }
        finally { _proc = null; }
    }

    private void AvisarArrasto(bool sobre)
    {
        try { _aoArrastar?.Invoke(sobre); } catch { }
    }

    private static List<string> LerHdrop(IntPtr hdrop)
    {
        var caminhos = new List<string>();
        var total = Native.DragQueryFile(hdrop, 0xFFFFFFFF, null, 0);
        for (uint i = 0; i < total; i++)
        {
            var tamanho = Native.DragQueryFile(hdrop, i, null, 0);
            if (tamanho == 0) continue;
            var sb = new StringBuilder((int)tamanho + 1);
            if (Native.DragQueryFile(hdrop, i, sb, (uint)sb.Capacity) > 0) caminhos.Add(sb.ToString());
        }
        return caminhos;
    }

    private IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, UIntPtr id, IntPtr data)
    {
        if (msg == Native.WM_DROPFILES)
        {
            List<string> caminhos;
            try { caminhos = LerHdrop(wParam); }
            catch (Exception ex)
            {
                AppPaths.Log("FileDrop.leitura: " + ex);
                caminhos = new List<string>();
            }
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

    // ------------------------------------------------------------------ IDropTarget (cursor + drop)

    /// <summary>
    /// Alvo OLE da janela. Só lê <c>CF_HDROP</c> (é o que o Explorer põe no arrasto de arquivos);
    /// qualquer outro arrasto é recusado com <c>DROPEFFECT_NONE</c>.
    /// </summary>
    [ComVisible(true)]
    [ClassInterface(ClassInterfaceType.None)]
    private sealed class AlvoDrop : IDropTarget
    {
        private readonly FileDrop _dono;
        private bool _aceitando;

        public AlvoDrop(FileDrop dono) => _dono = dono;

        public int DragEnter([MarshalAs(UnmanagedType.Interface)] IDataObject data, uint keyState, POINTL pt, ref uint effect)
        {
            var fmt = FormatHdrop;
            _aceitando = data is not null && data.QueryGetData(ref fmt) == 0;
            effect = _aceitando ? DROPEFFECT_COPY : 0;
            _dono.AvisarArrasto(_aceitando);
            return 0;
        }

        public int DragOver(uint keyState, POINTL pt, ref uint effect)
        {
            effect = _aceitando ? DROPEFFECT_COPY : 0;
            return 0;
        }

        public int DragLeave()
        {
            _aceitando = false;
            _dono.AvisarArrasto(false);
            return 0;
        }

        public int Drop([MarshalAs(UnmanagedType.Interface)] IDataObject data, uint keyState, POINTL pt, ref uint effect)
        {
            _aceitando = false;
            _dono.AvisarArrasto(false);
            effect = 0;

            var caminhos = new List<string>();
            var fmt = FormatHdrop;
            if (data is not null && data.GetData(ref fmt, out var medio) == 0)
            {
                try { caminhos = LerHdrop(medio.hGlobal); }
                catch (Exception ex) { AppPaths.Log("FileDrop.Drop: " + ex.Message); }
                finally { ReleaseStgMedium(ref medio); }
            }

            AppPaths.Log($"FileDrop: {caminhos.Count} caminho(s) recebido(s) por IDropTarget");
            if (caminhos.Count > 0)
            {
                effect = DROPEFFECT_COPY;
                try { _dono._aoSoltar(caminhos); }
                catch (Exception ex) { AppPaths.Log("FileDrop.aoSoltar: " + ex); }
            }
            return 0;
        }

        private static FORMATETC FormatHdrop => new()
        {
            cfFormat = (ushort)CF_HDROP,
            ptd = IntPtr.Zero,
            dwAspect = 1,     // DVASPECT_CONTENT
            lindex = -1,
            tymed = TYMED_HGLOBAL
        };
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINTL
    {
        public int x;
        public int y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FORMATETC
    {
        public ushort cfFormat;
        public IntPtr ptd;
        public uint dwAspect;
        public int lindex;
        public uint tymed;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct STGMEDIUM
    {
        public uint tymed;
        public IntPtr hGlobal;
        public IntPtr pUnkForRelease;
    }

    [ComImport, ComVisible(true), Guid("00000122-0000-0000-C000-000000000046"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDropTarget
    {
        [PreserveSig] int DragEnter([MarshalAs(UnmanagedType.Interface)] IDataObject data, uint keyState, POINTL pt, ref uint effect);
        [PreserveSig] int DragOver(uint keyState, POINTL pt, ref uint effect);
        [PreserveSig] int DragLeave();
        [PreserveSig] int Drop([MarshalAs(UnmanagedType.Interface)] IDataObject data, uint keyState, POINTL pt, ref uint effect);
    }

    [ComImport, ComVisible(true), Guid("0000010e-0000-0000-C000-000000000046"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDataObject
    {
        [PreserveSig] int GetData(ref FORMATETC formatetc, out STGMEDIUM medium);
        [PreserveSig] int GetDataHere(ref FORMATETC formatetc, ref STGMEDIUM medium);
        [PreserveSig] int QueryGetData(ref FORMATETC formatetc);
    }

    [DllImport("ole32.dll")] private static extern int RegisterDragDrop(IntPtr hwnd, IDropTarget target);
    [DllImport("ole32.dll")] private static extern int RevokeDragDrop(IntPtr hwnd);
    [DllImport("ole32.dll")] private static extern int OleInitialize(IntPtr reserved);
    [DllImport("ole32.dll")] private static extern void ReleaseStgMedium(ref STGMEDIUM medium);

    private delegate bool EnumProc(IntPtr hwnd, IntPtr lparam);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr pai, EnumProc cb, IntPtr lparam);
}
