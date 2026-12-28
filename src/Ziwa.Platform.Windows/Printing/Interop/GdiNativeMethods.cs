using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Ziwa.Platform.Windows.Printing;

[SupportedOSPlatform("windows")]
internal static class GdiNativeMethods
{
    public const uint PrinterEnumLocal = 0x00000002;
    public const uint PrinterEnumConnections = 0x00000004;

    public const uint PrinterStatusPaused = 0x00000001;
    public const uint PrinterStatusError = 0x00000002;
    public const uint PrinterStatusPaperJam = 0x00000008;
    public const uint PrinterStatusPaperOut = 0x00000010;
    public const uint PrinterStatusOffline = 0x00000080;
    public const uint PrinterStatusPrinting = 0x00000400;

    public const uint DmOutBuffer = 0x00000002;
    public const uint DmInBuffer = 0x00000008;
    public const uint DmOrientation = 0x00000001;
    public const uint DmCopies = 0x00000100;
    public const short DmOrientPortrait = 1;
    public const short DmOrientLandscape = 2;

    public const int DmFieldsOffset = 72;
    public const int DmOrientationOffset = 76;
    public const int DmCopiesOffset = 86;

    public const int HorzRes = 8;
    public const int VertRes = 10;
    public const int LogPixelsX = 88;
    public const int LogPixelsY = 90;
    public const int PhysicalWidth = 110;
    public const int PhysicalHeight = 111;
    public const int PhysicalOffsetX = 112;
    public const int PhysicalOffsetY = 113;

    public const uint BiRgb = 0;
    public const uint DibRgbColors = 0;
    public const uint SrcCopy = 0x00CC0020;
    public const uint JobControlCancel = 3;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct PRINTER_INFO_2W
    {
        public IntPtr pServerName;
        public IntPtr pPrinterName;
        public IntPtr pShareName;
        public IntPtr pPortName;
        public IntPtr pDriverName;
        public IntPtr pComment;
        public IntPtr pLocation;
        public IntPtr pDevMode;
        public IntPtr pSepFile;
        public IntPtr pPrintProcessor;
        public IntPtr pDatatype;
        public IntPtr pParameters;
        public IntPtr pSecurityDescriptor;
        public uint Attributes;
        public uint Priority;
        public uint DefaultPriority;
        public uint StartTime;
        public uint UntilTime;
        public uint Status;
        public uint cJobs;
        public uint AveragePPM;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct DOCINFOW
    {
        public int cbSize;
        public string? lpszDocName;
        public string? lpszOutput;
        public string? lpszDatatype;
        public uint fwType;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetDefaultPrinterW([Out] char[]? pszBuffer, ref int pcchBuffer);

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool EnumPrintersW(
        uint Flags,
        string? Name,
        uint Level,
        IntPtr pPrinterEnum,
        uint cbBuf,
        out uint pcbNeeded,
        out uint pcReturned);

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool OpenPrinterW(
        string pPrinterName,
        out SafePrinterHandle phPrinter,
        IntPtr pDefault);

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern int DocumentPropertiesW(
        IntPtr hwnd,
        SafePrinterHandle hPrinter,
        string pDeviceName,
        IntPtr pDevModeOutput,
        IntPtr pDevModeInput,
        uint fMode);

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetJobW(
        SafePrinterHandle hPrinter,
        uint JobId,
        uint Level,
        IntPtr pJob,
        uint Command);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern SafeGdiDcHandle CreateDCW(
        string? pwszDriver,
        string pwszDevice,
        string? pszPort,
        IntPtr pdm);

    [DllImport("gdi32.dll", SetLastError = true)]
    public static extern int GetDeviceCaps(SafeGdiDcHandle hdc, int index);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern int StartDocW(SafeGdiDcHandle hdc, ref DOCINFOW lpdi);

    [DllImport("gdi32.dll", SetLastError = true)]
    public static extern int EndDoc(SafeGdiDcHandle hdc);

    [DllImport("gdi32.dll", SetLastError = true)]
    public static extern int AbortDoc(SafeGdiDcHandle hdc);

    [DllImport("gdi32.dll", SetLastError = true)]
    public static extern int StartPage(SafeGdiDcHandle hdc);

    [DllImport("gdi32.dll", SetLastError = true)]
    public static extern int EndPage(SafeGdiDcHandle hdc);

    [DllImport("gdi32.dll", SetLastError = true)]
    public static extern int StretchDIBits(
        SafeGdiDcHandle hdc,
        int xDest,
        int yDest,
        int DestWidth,
        int DestHeight,
        int xSrc,
        int ySrc,
        int SrcWidth,
        int SrcHeight,
        IntPtr lpBits,
        ref BITMAPINFOHEADER lpbmi,
        uint iUsage,
        uint rop);
}
