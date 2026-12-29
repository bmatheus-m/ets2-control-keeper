using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Ets2ControlKeeper.App.Services;

/// <summary>Aplica a barra de título escura do Windows 10/11 na janela principal.</summary>
internal static class WindowTheme
{
    private const int DwmwaUseImmersiveDarkModeLegacy = 19;
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaBorderColor = 34;
    private const int DwmwaCaptionColor = 35;
    private const int DwmwaTextColor = 36;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    public static void ApplyDarkTitleBar(Window window)
    {
        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        try
        {
            int enabled = 1;
            if (DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref enabled, sizeof(int)) != 0)
            {
                DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkModeLegacy, ref enabled, sizeof(int));
            }

            // Cores em COLORREF (0x00BBGGRR) iguais às do cabeçalho/borda do tema.
            int caption = 0x001D1612; // #12161D
            int text = 0x00F8F4F1;    // #F1F4F8
            int border = 0x0040332A;  // #2A3340
            DwmSetWindowAttribute(hwnd, DwmwaCaptionColor, ref caption, sizeof(int));
            DwmSetWindowAttribute(hwnd, DwmwaTextColor, ref text, sizeof(int));
            DwmSetWindowAttribute(hwnd, DwmwaBorderColor, ref border, sizeof(int));
        }
        catch (DllNotFoundException)
        {
            // Sem dwmapi: mantém a barra de título padrão.
        }
        catch (EntryPointNotFoundException)
        {
            // Versão antiga do Windows: mantém a barra de título padrão.
        }
    }
}
