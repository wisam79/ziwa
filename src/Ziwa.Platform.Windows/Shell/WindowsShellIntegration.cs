using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Ziwa.Platform.Windows.Shell;

[SupportedOSPlatform("windows")]
public static class WindowsShellIntegration
{
    public const string AppUserModelId = "ZiwaStudio.Desktop.App";

    private const uint ShcneAssocChanged = 0x08000000;
    private const uint ShcnfIdList = 0x0000;

    public static bool TrySetAppUserModelId(string appUserModelId = AppUserModelId)
    {
        if (string.IsNullOrWhiteSpace(appUserModelId))
        {
            return false;
        }

        try
        {
            int hr = SetCurrentProcessExplicitAppUserModelID(appUserModelId.Trim());
            return hr >= 0;
        }
        catch
        {
            return false;
        }
    }

    public static void NotifyFileAssociationsChanged()
    {
        try
        {
            SHChangeNotify(ShcneAssocChanged, ShcnfIdList, IntPtr.Zero, IntPtr.Zero);
        }
        catch
        {
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);

    [DllImport("shell32.dll", PreserveSig = true)]
    private static extern void SHChangeNotify(uint wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);
}
